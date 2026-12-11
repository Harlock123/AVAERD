using System.Text;
using System.Text.RegularExpressions;
using AVAERD.Model;
using SyntaxColorizer;
using SyntaxColorizer.Linting;

namespace AVAERD.Export;

/// <summary>How <see cref="KeyScript.Write"/> writes the keys.</summary>
/// <param name="CheckExisting">
/// Check the rows already there as each key is added (SQL Server WITH CHECK; PostgreSQL validates). Off, the keys go
/// on without looking at old rows (WITH NOCHECK, NOT VALID), which can't fail on data that breaks them.
/// </param>
/// <param name="Transaction">Wrap the script in a transaction, so it all goes in or none of it does.</param>
public sealed record KeyScriptOptions(bool CheckExisting = false, bool Transaction = true);

/// <summary>
/// A script that declares the implied relationships a person kept as real foreign keys: ALTER TABLE … ADD CONSTRAINT …
/// FOREIGN KEY for SQL Server and PostgreSQL, and the clauses to rebuild tables with for SQLite, which can't add a
/// key to a table that exists. Written, never run: AVAERD doesn't change databases.
/// </summary>
public static class KeyScript
{
    public static string Write(Schema schema, IReadOnlyList<Relationship> keys, KeyScriptOptions? options = null, DateTime? at = null)
    {
        options ??= new KeyScriptOptions();
        var engine = schema.Engine switch { "PostgreSQL" => DbEngine.PostgreSql, "SQLite" => DbEngine.Sqlite, _ => DbEngine.SqlServer };
        var sb = new StringBuilder();
        var source = string.IsNullOrEmpty(schema.Source) ? schema.Engine : schema.Source;
        sb.AppendLine($"-- Real foreign keys for {Plural(keys.Count, "relationship")} that {source} implies but doesn't declare.");
        sb.AppendLine($"-- Written by AVAERD on {(at ?? DateTime.Now):yyyy-MM-dd HH:mm} for {Db.DisplayName(engine)}. Read it before you run it.");

        if (keys.Count == 0)
        {
            sb.AppendLine("-- No implied relationships are kept, so there is nothing to declare.");
            return sb.ToString();
        }
        if (engine == DbEngine.Sqlite) return Sqlite(schema, keys, sb);

        var sqlServer = engine == DbEngine.SqlServer;
        var limit = sqlServer ? 128 : 63;
        string Q(string name) => sqlServer ? $"[{name.Replace("]", "]]")}]" : $"\"{name.Replace("\"", "\"\"")}\"";
        string T(Table t) => $"{Q(t.Schema)}.{Q(t.Name)}";
        string Cols(IEnumerable<string> cols) => string.Join(", ", cols.Select(Q));

        sb.AppendLine(options.CheckExisting
            ? "-- Each key checks the rows already in the table, so it fails if any row refers to a parent that isn't there."
            : sqlServer
                ? "-- WITH NOCHECK: existing rows aren't checked, new and changed ones are. SQL Server won't trust a key for query\n" +
                  "-- plans until it is checked: ALTER TABLE … WITH CHECK CHECK CONSTRAINT … once the data is clean."
                : "-- NOT VALID: existing rows aren't checked, new and changed ones are. ALTER TABLE … VALIDATE CONSTRAINT … checks\n" +
                  "-- them later, once the data is clean.");
        sb.AppendLine();
        if (options.Transaction) sb.AppendLine(sqlServer ? "SET XACT_ABORT ON;\nBEGIN TRANSACTION;\n" : "BEGIN;\n");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in keys)
        {
            var child = schema.Find(r.FromTable);
            var parent = schema.Find(r.ToTable);
            sb.AppendLine($"-- {Describe(r)}");
            if (child == null || parent == null)
            {
                sb.AppendLine($"-- Skipped: {(child == null ? r.FromTable : r.ToTable)} isn't in the schema any more.\n");
                continue;
            }

            // A foreign key has to point at a primary or unique key; the inference also accepts a column named ID.
            var target = $"{parent.FullName}({string.Join(",", r.ToColumns)})";
            if (!parent.IsUnique(r.ToColumns) && made.Add(target))
            {
                var uq = Name("UQ", parent.Name, null, r.ToColumns, names, limit);
                sb.AppendLine($"-- Check: {parent.Name}.{string.Join(", ", r.ToColumns)} isn't declared a key, so it gets a unique key to point at.");
                sb.AppendLine($"ALTER TABLE {T(parent)}\n    ADD CONSTRAINT {Q(uq)} UNIQUE ({Cols(r.ToColumns)});");
            }

            for (var i = 0; i < r.FromColumns.Count; i++)
            {
                var from = child.Column(r.FromColumns[i]);
                var to = parent.Column(r.ToColumns[i]);
                if (from != null && to != null && !Normal(from.Type).Equals(Normal(to.Type), StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"-- Check: {child.Name}.{from.Name} is {from.Type} but {parent.Name}.{to.Name} is {to.Type}; " +
                                  $"{(sqlServer ? "SQL Server needs the same type" : "the types must be comparable")} for a foreign key.");
            }

            var fk = Name("FK", child.Name, parent.Name, r.FromColumns, names, limit);
            var check = sqlServer ? (options.CheckExisting ? " WITH CHECK" : " WITH NOCHECK") : "";
            var valid = !sqlServer && !options.CheckExisting ? " NOT VALID" : "";
            sb.AppendLine($"ALTER TABLE {T(child)}{check}\n    ADD CONSTRAINT {Q(fk)} FOREIGN KEY ({Cols(r.FromColumns)})\n" +
                          $"    REFERENCES {T(parent)} ({Cols(r.ToColumns)}){valid};");
            sb.AppendLine();
        }

        if (options.Transaction) sb.AppendLine(sqlServer ? "COMMIT TRANSACTION;" : "COMMIT;");
        return sb.ToString();
    }

    /// <summary>SQLite can only declare a foreign key when a table is made, so this says what to make them with.</summary>
    private static string Sqlite(Schema schema, IReadOnlyList<Relationship> keys, StringBuilder sb)
    {
        sb.AppendLine("-- SQLite can't add a foreign key to a table that exists. Make each table below again with the clause shown:");
        sb.AppendLine("-- CREATE TABLE new_X (… the clause …), INSERT INTO new_X SELECT * FROM X, DROP TABLE X, then");
        sb.AppendLine("-- ALTER TABLE new_X RENAME TO X, and remake X's indexes and triggers (https://sqlite.org/lang_altertable.html).");
        sb.AppendLine("-- SQLite only enforces foreign keys while PRAGMA foreign_keys = ON.");
        static string Q(string name) => $"\"{name.Replace("\"", "\"\"")}\"";
        foreach (var group in keys.GroupBy(r => r.FromTable, StringComparer.OrdinalIgnoreCase))
        {
            var child = schema.Find(group.Key);
            sb.AppendLine();
            sb.AppendLine($"-- {child?.Name ?? group.Key}");
            foreach (var r in group)
            {
                var parent = schema.Find(r.ToTable);
                if (parent != null && !parent.IsUnique(r.ToColumns))
                    sb.AppendLine($"-- Check: {parent.Name}.{string.Join(", ", r.ToColumns)} isn't declared a key; SQLite needs a unique index on it.");
                sb.AppendLine($"--     FOREIGN KEY ({string.Join(", ", r.FromColumns.Select(Q))}) REFERENCES {Q(parent?.Name ?? r.ToTable)} ({string.Join(", ", r.ToColumns.Select(Q))})");
            }
        }
        return sb.ToString();
    }

    private static string Describe(Relationship r) =>
        $"{Short(r.FromTable)}.{string.Join(", ", r.FromColumns)} → {Short(r.ToTable)}.{string.Join(", ", r.ToColumns)}";

    private static string Short(string fullName) => fullName[(fullName.IndexOf('.') + 1)..];

    /// <summary>A constraint name: FK_child_parent, with the columns added when that's already taken, cut to the engine's limit.</summary>
    private static string Name(string kind, string table, string? other, IReadOnlyList<string> columns, HashSet<string> taken, int limit)
    {
        static string Clean(string s) => Regex.Replace(s, "[^A-Za-z0-9_]", "_");
        var name = Clean(other == null ? $"{kind}_{table}_{string.Join("_", columns)}" : $"{kind}_{table}_{other}");
        if (name.Length > limit) name = name[..limit];
        if (taken.Contains(name)) name = Clean($"{kind}_{table}_{other}_{string.Join("_", columns)}");
        if (name.Length > limit) name = name[..limit];
        var unique = name;
        for (var n = 2; taken.Contains(unique); n++) unique = $"{name[..Math.Min(name.Length, limit - 1 - n.ToString().Length)]}_{n}";
        taken.Add(unique);
        return unique;
    }

    private static string Normal(string type) => Regex.Replace(type, @"\s+", "");

    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
}

/// <summary>
/// Notes on a key script, as SyntaxColorizer lint hints: SyntaxColorizer's own SQL rules, and the things in this
/// script that can make it fail or leave keys untrusted.
/// </summary>
public static class KeyScriptLinter
{
    private static readonly (Regex Pattern, LintingSeverity Severity, string Code, Func<Match, string> Message)[] Rules =
    [
        (new(@"^-- Check: (.*)$", RegexOptions.Multiline), LintingSeverity.Warning, "ERD001", m => m.Groups[1].Value),
        (new(@"^-- Skipped: (.*)$", RegexOptions.Multiline), LintingSeverity.Warning, "ERD002", m => m.Groups[1].Value),
        (Code(@"\bADD CONSTRAINT \S+ UNIQUE\b"), LintingSeverity.Warning, "ERD003",
            _ => "Adds a unique key so the column can be referenced: it fails if the column holds the same value twice."),
        (Code(@"\bWITH NOCHECK\b|\bNOT VALID\b"), LintingSeverity.Information, "ERD004",
            _ => "Existing rows aren't checked: rows that break the key stay until they are found and fixed."),
        (Code(@"\bWITH CHECK\b(?! CHECK)"), LintingSeverity.Information, "ERD005",
            _ => "Checks every existing row: the statement fails if any row refers to a parent that isn't there."),
    ];

    /// <summary>A pattern that matches in statements only, not in a line that is a comment.</summary>
    private static Regex Code(string pattern) => new(@"(?<=^(?![ \t]*--)[^\n]*)(?:" + pattern + ")", RegexOptions.Multiline);

    public static List<LintingHint> Analyze(string text)
    {
        var hints = new List<LintingHint>();
        if (string.IsNullOrEmpty(text)) return hints;
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++) if (text[i] == '\n') starts.Add(i + 1);
        (int Line, int Column) At(int index)
        {
            var line = starts.BinarySearch(index);
            if (line < 0) line = ~line - 1;
            return (line + 1, index - starts[line] + 1);
        }

        foreach (var (pattern, severity, code, message) in Rules)
            foreach (Match m in pattern.Matches(text))
            {
                var (line, column) = At(m.Index);
                hints.Add(new LintingHint
                {
                    StartIndex = m.Index, Length = m.Length, Line = line, Column = column,
                    Message = message(m), Severity = severity, Code = code, Source = "AVAERD"
                });
            }
        if (LinterFactory.GetLinter(SyntaxLanguage.MsSql) is { } sql) hints.AddRange(sql.Analyze(text));

        // The same note on every statement says nothing new after the first: one note, naming the lines.
        return hints.GroupBy(h => (h.Code, h.Message))
            .Select(g =>
            {
                var first = g.OrderBy(h => h.Line).First();
                if (g.Count() > 1) first.Message += $" (lines {string.Join(", ", g.Select(h => h.Line).Order())})";
                return first;
            })
            .OrderBy(h => h.Line).ThenBy(h => h.Column).ToList();
    }
}
