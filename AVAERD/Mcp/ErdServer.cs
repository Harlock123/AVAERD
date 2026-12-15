using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using AVAERD.Diagram;
using AVAERD.Export;
using AVAERD.Model;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AVAERD.Mcp;

/// <summary>
/// <c>AVAERD --mcp</c>: the MCP server on stdio, with no window. An agent opens a database or a saved diagram, reads
/// its structure, finds join paths and exports diagrams. Nothing but the MCP stream goes to stdout.
/// </summary>
public static class ErdServer
{
    public const string Name = "AVAERD";

    public const string Usage = """
        AVAERD --mcp [--root FOLDER]
        AVAERD install-desktop | uninstall-desktop

          --mcp              Serve the Model Context Protocol on stdin and stdout for an AI agent, with no window.
          --root FOLDER      The working folder that file paths start from, and stay inside (default: the current folder).
          install-desktop    Linux: add AVAERD, with its icon, to the app launcher (~/.local/share/applications).
          uninstall-desktop  Linux: take it out again.
        """;

    public const string Instructions = """
        AVAERD draws entity-relationship diagrams of SQL Server, PostgreSQL and SQLite databases. You read a database's structure (tables, views, columns, primary and unique keys, foreign keys) through it, never its rows.

        Conventions:
        - Open something first: open_database (an engine and a connection string), or open_file (a SQLite database file or a saved .erd diagram, inside the working folder).
        - Tables are "schema.table": main.orders on SQLite, dbo.Orders on SQL Server, public.orders on PostgreSQL. Just the name works when only one schema has it.
        - Relationships run from the child (the table with the foreign key, the "many" side) to the parent it refers to. "Likely" relationships weren't declared in the database: they're guessed from column names (orders.customer_id and customers.customer_id), so say so when you rely on one.
        - Paths you give are relative to the working folder and stay inside it.

        A good way to work: open the database; schema_overview for the shape (the most-referred-to tables, tables without keys, likely missing keys); describe_table for the tables that matter; find_join_path to say how two tables join, with SQL; export_diagram to draw part or all of it (.svg, .mmd for Mermaid, .md for a data dictionary, .erd to open in the AVAERD window), or get_mermaid to show a diagram inline.
        """;

    public static int RunStdio(string[] args)
    {
        var root = Environment.CurrentDirectory;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--mcp":
                    break;
                case "--root" when i + 1 < args.Length:
                    root = Path.GetFullPath(args[++i]);
                    break;
                case "--help" or "-h":
                    Console.Error.WriteLine(Usage);
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown option {args[i]}.\n{Usage}");
                    return 2;
            }
        }
        if (!Directory.Exists(root))
        {
            Console.Error.WriteLine($"The working folder {root} doesn't exist.");
            return 2;
        }
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        try
        {
            RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), root, stop.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"The MCP server stopped: {e.Message}");
            return 1;
        }
    }

    public static async Task RunAsync(Stream input, Stream output, string root, CancellationToken cancel = default)
    {
        var transport = new StreamServerTransport(input, output, Name);
        await using var server = McpServer.Create(transport, Options(new ErdTools(root)));
        await server.RunAsync(cancel).ConfigureAwait(false);
    }

    public static McpServerOptions Options(ErdTools tools)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = Name,
                Version = typeof(ErdServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.1.0"
            },
            ServerInstructions = Instructions,
            ToolCollection = []
        };
        foreach (var method in typeof(ErdTools).GetMethods(BindingFlags.Public | BindingFlags.Instance))
            if (method.GetCustomAttribute<McpServerToolAttribute>() != null)
                options.ToolCollection.Add(McpServerTool.Create(method, tools));
        return options;
    }
}

/// <summary>The MCP tools. One instance per server: the open schema is its state.</summary>
public sealed class ErdTools(string root)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private ErdDiagram? _diagram;

    private ErdDiagram Open => _diagram ?? throw new InvalidOperationException("Nothing is open yet: call open_database or open_file first.");

    /// <summary>The working folder; paths stay inside it.</summary>
    public string Root { get; } = Path.GetFullPath(root);

    [McpServerTool(Name = "open_database")]
    [Description("Reads a database's structure (tables, views, columns, keys and foreign keys; never rows) and opens it. Replaces whatever was open.")]
    public async Task<string> OpenDatabase(
        [Description("SQL Server, PostgreSQL or SQLite.")] string engine,
        [Description("The ADO.NET connection string, e.g. \"Server=localhost;Database=Shop;Integrated Security=True;TrustServerCertificate=True\", \"Host=localhost;Database=shop;Username=me;Password=…\" or \"Data Source=shop.db\".")] string connection_string,
        CancellationToken cancel = default)
    {
        var (e, cs) = Connection(engine, connection_string);
        var schema = await Task.Run(() => SchemaReader.Read(e, cs), cancel).ConfigureAwait(false);
        _diagram = new ErdDiagram(schema);
        return Overview();
    }

    [McpServerTool(Name = "open_file")]
    [Description("Opens a SQLite database file or a saved AVAERD diagram (.erd) from the working folder.")]
    public async Task<string> OpenFile(
        [Description("The file, relative to the working folder.")] string path,
        CancellationToken cancel = default)
    {
        var full = InsideRoot(path, mustExist: true);
        if (Db.IsSqliteFile(full))
            _diagram = new ErdDiagram(await Task.Run(() => SchemaReader.Read(DbEngine.Sqlite, Db.SqliteFile(full)), cancel).ConfigureAwait(false));
        else
            _diagram = ErdDiagram.FromJson(await File.ReadAllTextAsync(full, cancel).ConfigureAwait(false)).Diagram;
        return Overview();
    }

    [McpServerTool(Name = "schema_overview", ReadOnly = true, Idempotent = true)]
    [Description("The open schema's shape: counts, the tables most referred to (the hubs), tables with no primary key, tables with no relationships, and the likely relationships the database doesn't declare.")]
    public string SchemaOverview() => Overview();

    [McpServerTool(Name = "list_tables", ReadOnly = true, Idempotent = true)]
    [Description("Tables and views, with their column counts and how many relationships each has. Optionally only those whose table or column names contain some text.")]
    public string ListTables(
        [Description("Only tables whose name, or one of whose columns' names, contains this (case doesn't matter). Default: all.")] string? filter = null)
    {
        var s = Open.Schema;
        var list = new JsonArray();
        foreach (var t in s.Tables)
        {
            if (!string.IsNullOrWhiteSpace(filter) && !t.FullName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !t.Columns.Any(c => c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(new JsonObject
            {
                ["table"] = t.FullName,
                ["kind"] = t.IsView ? "view" : "table",
                ["columns"] = t.Columns.Count,
                ["refers_to"] = s.Relationships.Count(r => Same(r.FromTable, t.FullName)),
                ["referred_to_by"] = s.Relationships.Count(r => Same(r.ToTable, t.FullName)),
                ["primary_key"] = new JsonArray(t.Columns.Where(c => c.PrimaryKey).Select(c => (JsonNode)c.Name).ToArray())
            });
        }
        return list.ToJsonString(Indented);
    }

    [McpServerTool(Name = "describe_table", ReadOnly = true, Idempotent = true)]
    [Description("One table's description, approximate row count (from statistics), columns (name, type, nullable, key, description), unique keys, indexes, and the relationships from it and to it (declared and likely), each with its columns.")]
    public string DescribeTable([Description("The table, as schema.table or just its name.")] string table)
    {
        var s = Open.Schema;
        var t = s.Get(table);
        var fks = s.ForeignKeyColumns(t.FullName);
        return new JsonObject
        {
            ["table"] = t.FullName,
            ["kind"] = t.IsView ? "view" : "table",
            ["description"] = t.Description,
            ["approximate_rows"] = t.RowCount,
            ["columns"] = new JsonArray(t.Columns.Select(c => (JsonNode)new JsonObject
            {
                ["name"] = c.Name,
                ["type"] = c.Type,
                ["nullable"] = c.Nullable,
                ["key"] = (c.PrimaryKey ? "PK " : "") + (fks.Contains(c.Name) ? "FK" : ""),
                ["description"] = c.Description
            }).ToArray()),
            ["unique_keys"] = new JsonArray(t.UniqueKeys.Select(k => (JsonNode)new JsonArray(k.Select(c => (JsonNode)c).ToArray())).ToArray()),
            ["indexes"] = t.Indexes == null ? null : new JsonArray(t.Indexes.Select(i => (JsonNode)new JsonObject
            {
                ["name"] = i.Name,
                ["columns"] = new JsonArray(i.Columns.Select(c => (JsonNode)c).ToArray()),
                ["unique"] = i.Unique,
                ["primary"] = i.Primary,
                ["partial"] = i.Partial
            }).ToArray()),
            ["refers_to"] = Rels(s, s.Relationships.Where(r => Same(r.FromTable, t.FullName))),
            ["referred_to_by"] = Rels(s, s.Relationships.Where(r => Same(r.ToTable, t.FullName)))
        }.ToJsonString(Indented);
    }

    [McpServerTool(Name = "check_health", ReadOnly = true, Idempotent = true)]
    [Description("Checks the open schema for problems: tables with no primary key, foreign keys with no index, keys whose type differs from the column they refer to, implied relationships to columns that aren't unique, duplicate indexes, nullable foreign keys, tables with no relationships, and one column name spelt several ways. Returns a Markdown report, warnings first, each finding with its code (AV001…), table and what to do.")]
    public string CheckHealth(
        [Description("Include likely relationships (guessed from names, not declared) in the checks. Default true.")] bool include_likely = true)
    {
        var s = Open.Schema;
        return HealthCheck.Markdown(s, HealthCheck.Run(s, s.Relationships.Where(r => include_likely || !r.Inferred)));
    }

    [McpServerTool(Name = "compare_databases")]
    [Description("Compares the structure of two databases (A and B; any engines, servers or SQLite files, never rows) and returns every difference as a Markdown report grouped by table, each marked A only, B only or changed: tables and views, columns (type, nullability, primary key), unique keys, declared foreign keys, and optionally indexes and descriptions. Row counts and likely (undeclared) relationships aren't compared. Doesn't change what's open. Optionally also saves the report into the working folder as .md, .txt, .pdf or .docx.")]
    public async Task<string> CompareDatabases(
        [Description("Database A's engine (the left, reference side): SQL Server, PostgreSQL or SQLite.")] string engine_a,
        [Description("Database A's ADO.NET connection string; for SQLite, \"Data Source=file.db\" with the file in the working folder.")] string connection_string_a,
        [Description("Database B's engine (the right side): SQL Server, PostgreSQL or SQLite.")] string engine_b,
        [Description("Database B's ADO.NET connection string; for SQLite, \"Data Source=file.db\" with the file in the working folder.")] string connection_string_b,
        [Description("Compare each table's indexes (name, columns, uniqueness). Default true; turn off when index names differ by environment.")] bool include_indexes = true,
        [Description("Compare table and column descriptions (comments). Default true.")] bool include_descriptions = true,
        [Description("Also save the report to this file in the working folder: .md, .txt, .pdf or .docx. Default: don't save.")] string? save_to = null,
        CancellationToken cancel = default)
    {
        var (ea, csa) = Connection(engine_a, connection_string_a);
        var (eb, csb) = Connection(engine_b, connection_string_b);
        var full = save_to is { Length: > 0 } ? InsideRoot(save_to, mustExist: false) : null;
        if (full != null && Path.GetExtension(full).ToLowerInvariant() is not (".md" or ".markdown" or ".txt" or ".pdf" or ".docx"))
            throw new ArgumentException("save_to must end in .md, .txt, .pdf or .docx.");
        var a = await Task.Run(() => SchemaReader.Read(ea, csa), cancel).ConfigureAwait(false);
        var b = await Task.Run(() => SchemaReader.Read(eb, csb), cancel).ConfigureAwait(false);
        var comparison = SchemaCompare.Compare(a, b, new CompareOptions { Indexes = include_indexes, Descriptions = include_descriptions });
        var report = CompareReport.Markdown(comparison);
        if (full == null) return report;
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        switch (Path.GetExtension(full).ToLowerInvariant())
        {
            case ".pdf": await Task.Run(() => CompareReport.Pdf(comparison, full), cancel).ConfigureAwait(false); break;
            case ".docx": await Task.Run(() => CompareReport.Docx(comparison, full), cancel).ConfigureAwait(false); break;
            case ".txt": await File.WriteAllTextAsync(full, CompareReport.PlainText(comparison), cancel).ConfigureAwait(false); break;
            default: await File.WriteAllTextAsync(full, report, cancel).ConfigureAwait(false); break;
        }
        return $"Saved {Path.GetRelativePath(Root, full)}.\n\n{report}";
    }

    [McpServerTool(Name = "list_relationships", ReadOnly = true, Idempotent = true)]
    [Description("Every relationship (or those touching one table): child table and columns, parent table and columns, the cardinality, and whether it's declared or likely.")]
    public string ListRelationships(
        [Description("Only relationships to or from this table. Default: all.")] string? table = null,
        [Description("Include likely relationships (guessed from names, not declared). Default true.")] bool include_likely = true)
    {
        var s = Open.Schema;
        IEnumerable<Relationship> list = s.Relationships.Where(r => include_likely || !r.Inferred);
        if (!string.IsNullOrWhiteSpace(table))
        {
            var t = s.Get(table).FullName;
            list = list.Where(r => Same(r.FromTable, t) || Same(r.ToTable, t));
        }
        return Rels(s, list).ToJsonString(Indented);
    }

    [McpServerTool(Name = "find_join_path", ReadOnly = true, Idempotent = true)]
    [Description("The shortest chain of relationships between two tables (in either direction) and the FROM ... JOIN ... SQL it makes, aliased t0, t1…, in the open database's dialect.")]
    public string FindJoinPath(
        [Description("The table to start from.")] string from_table,
        [Description("The table to reach.")] string to_table,
        [Description("Allow likely relationships (not declared) in the path. Default true.")] bool include_likely = true)
    {
        var s = Open.Schema;
        var from = s.Get(from_table).FullName;
        var to = s.Get(to_table).FullName;
        var path = JoinPath.Find(s, from, to, include_likely);
        if (path == null) return $"Nothing joins {from} to {to}{(include_likely ? "" : " through declared keys; try include_likely")}.";
        if (path.Count == 0) return "That's the same table.";
        return $"{from} → {string.Join(" → ", path.Select(p => p.Table))} ({path.Count} join{(path.Count == 1 ? "" : "s")}{(path.Any(p => p.Via.Inferred) ? ", using likely relationships the database doesn't declare" : "")})\n\n" +
               JoinPath.Sql(s, from, path);
    }

    [McpServerTool(Name = "get_mermaid", ReadOnly = true, Idempotent = true)]
    [Description("A Mermaid erDiagram of the schema or part of it, to show inline (GitHub, many chat clients and wikis draw it).")]
    public string GetMermaid(
        [Description("Only these tables. Default: all.")] string[]? tables = null,
        [Description("Also include the tables these tables join to directly. Default false.")] bool include_neighbours = false) =>
        MermaidExport.Write(Subset(tables, include_neighbours));

    [McpServerTool(Name = "export_diagram")]
    [Description("Writes the schema, or part of it, to a file in the working folder. The extension decides the format: .svg (an image of the diagram), .mmd (Mermaid), .md (a Markdown data dictionary), .erd (a diagram to open in the AVAERD window), or .png is not available here (use .svg).")]
    public async Task<string> ExportDiagram(
        [Description("The file to write, relative to the working folder: .svg, .mmd, .md or .erd.")] string path,
        [Description("Only these tables. Default: all.")] string[]? tables = null,
        [Description("Also include the tables these tables join to directly. Default false.")] bool include_neighbours = false,
        [Description("What each box shows: all_columns (default), keys_only or name_only.")] string detail = "all_columns",
        CancellationToken cancel = default)
    {
        var d = Subset(tables, include_neighbours);
        d.Detail = detail.Replace("_", "").ToLowerInvariant() switch
        {
            "keysonly" or "keys" => Detail.KeysOnly,
            "nameonly" or "names" or "name" => Detail.NameOnly,
            "allcolumns" or "all" => Detail.AllColumns,
            _ => throw new ArgumentException($"detail \"{detail}\" isn't all_columns, keys_only or name_only.")
        };
        AutoLayout.Arrange(d);
        var full = InsideRoot(path, mustExist: false);
        var text = Path.GetExtension(full).ToLowerInvariant() switch
        {
            ".svg" => SvgExport.Write(d),
            ".mmd" or ".mermaid" => MermaidExport.Write(d),
            ".md" or ".markdown" => MarkdownExport.Write(d),
            ".erd" => d.ToJson(),
            _ => throw new ArgumentException("The file must end in .svg, .mmd, .md or .erd.")
        };
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, text, cancel).ConfigureAwait(false);
        return $"Wrote {Path.GetRelativePath(Root, full)}: {d.VisibleTables.Count()} tables, {d.VisibleRelationships.Count()} relationships.";
    }

    // ---------- Helpers ----------

    private string Overview()
    {
        var s = Open.Schema;
        var hubs = s.Tables.Select(t => (t.FullName, In: s.Relationships.Count(r => Same(r.ToTable, t.FullName) && !Same(r.FromTable, t.FullName))))
            .Where(x => x.In > 0).OrderByDescending(x => x.In).ThenBy(x => x.FullName).Take(8);
        var connected = s.Relationships.SelectMany(r => new[] { r.FromTable, r.ToTable }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new JsonObject
        {
            ["source"] = s.Source,
            ["engine"] = s.Engine,
            ["tables"] = s.Tables.Count(t => !t.IsView),
            ["views"] = s.Tables.Count(t => t.IsView),
            ["foreign_keys"] = s.Relationships.Count(r => !r.Inferred),
            ["most_referred_to"] = new JsonArray(hubs.Select(h => (JsonNode)$"{h.FullName} ({h.In})").ToArray()),
            ["no_primary_key"] = new JsonArray(s.Tables.Where(t => !t.IsView && !t.Columns.Any(c => c.PrimaryKey)).Select(t => (JsonNode)t.FullName).ToArray()),
            ["no_relationships"] = new JsonArray(s.Tables.Where(t => !connected.Contains(t.FullName)).Select(t => (JsonNode)t.FullName).ToArray()),
            ["likely_relationships_not_declared"] = new JsonArray(s.Relationships.Where(r => r.Inferred).Select(r => (JsonNode)r.ToString()).ToArray())
        }.ToJsonString(Indented);
    }

    private static JsonArray Rels(Schema s, IEnumerable<Relationship> list) => new(list.Select(r => (JsonNode)new JsonObject
    {
        ["name"] = r.Name,
        ["child"] = r.FromTable,
        ["child_columns"] = new JsonArray(r.FromColumns.Select(c => (JsonNode)c).ToArray()),
        ["parent"] = r.ToTable,
        ["parent_columns"] = new JsonArray(r.ToColumns.Select(c => (JsonNode)c).ToArray()),
        ["cardinality"] = (s.IsOptional(r) ? "zero or one" : "exactly one") + " parent to " + (s.IsOneToOne(r) ? "zero or one child" : "zero or many children"),
        ["declared"] = !r.Inferred
    }).ToArray());

    /// <summary>A diagram of some tables (and their neighbours), or a copy of all of them.</summary>
    private ErdDiagram Subset(string[]? tables, bool neighbours)
    {
        var all = Open;
        var d = new ErdDiagram { Schema = all.Schema, Detail = all.Detail, ShowTypes = all.ShowTypes, ShowLikely = all.ShowLikely };
        if (tables is { Length: > 0 })
        {
            var named = tables.Select(t => all.Schema.Get(t).FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var keep = new HashSet<string>(named, StringComparer.OrdinalIgnoreCase);
            if (neighbours)
                foreach (var r in all.Schema.Relationships.Where(r => all.ShowLikely || !r.Inferred))
                    if (named.Contains(r.FromTable) || named.Contains(r.ToTable))
                    {
                        keep.Add(r.FromTable);
                        keep.Add(r.ToTable);
                    }
            foreach (var t in all.Schema.Tables.Where(t => !keep.Contains(t.FullName))) d.Hidden.Add(t.FullName);
        }
        AutoLayout.Arrange(d);
        return d;
    }

    /// <summary>
    /// An engine and connection string from a tool's arguments. A SQLite file must be inside the working folder and
    /// opens read-only, as everywhere else.
    /// </summary>
    private (DbEngine Engine, string ConnectionString) Connection(string engine, string connectionString)
    {
        var e = Db.ParseEngine(engine);
        if (e != DbEngine.Sqlite) return (e, connectionString);
        var file = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource;
        return (e, Db.SqliteFile(InsideRoot(file, mustExist: true)));
    }

    /// <summary>A path inside the working folder, or an error.</summary>
    internal string InsideRoot(string path, bool mustExist)
    {
        var full = Path.GetFullPath(Path.Combine(Root, path));
        var rel = Path.GetRelativePath(Root, full);
        if (rel == ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(rel))
            throw new ArgumentException($"\"{path}\" is outside the working folder ({Root}).");
        if (mustExist && !File.Exists(full)) throw new FileNotFoundException($"There's no file \"{path}\" in the working folder.");
        return full;
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
