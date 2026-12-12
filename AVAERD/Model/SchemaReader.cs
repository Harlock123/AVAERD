using System.Data.Common;

namespace AVAERD.Model;

/// <summary>
/// Reads a whole database's structure in a handful of catalogue queries: tables and views, columns, primary and
/// unique keys, and foreign keys (composite ones kept together, in column order). Never reads rows.
/// </summary>
public static class SchemaReader
{
    public static Schema Read(DbEngine engine, string connectionString)
    {
        using var conn = Db.Open(engine, connectionString);
        var schema = new Schema { Engine = Db.DisplayName(engine), Source = Db.Describe(engine, connectionString) };
        switch (engine)
        {
            case DbEngine.Sqlite: ReadSqlite(conn, schema); break;
            case DbEngine.PostgreSql: ReadPostgres(conn, schema); break;
            default: ReadSqlServer(conn, schema); break;
        }
        schema.Tables.Sort((a, b) => string.Compare(a.FullName, b.FullName, StringComparison.OrdinalIgnoreCase));
        // Keys the database never declared, guessed from column names; drawn dashed, and they can be hidden.
        schema.Relationships.AddRange(Inference.LikelyRelationships(schema));
        return schema;
    }

    /// <summary>Notes a unique key (columns already read); a primary key marks its columns too.</summary>
    private static void AddKey(Table t, List<string> columns, bool primary)
    {
        if (columns.Count == 0) return;
        if (!t.IsUnique(columns)) t.UniqueKeys.Add(columns);
        if (primary)
            foreach (var c in columns)
                if (t.Column(c) is { } col) col.PrimaryKey = true;
    }

    // ---------- SQLite ----------

    private static void ReadSqlite(DbConnection conn, Schema schema)
    {
        foreach (var row in Rows(conn, "SELECT name, type = 'view' FROM sqlite_master WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' ORDER BY name"))
            schema.Tables.Add(new Table { Schema = "main", Name = (string)row[0], IsView = Convert.ToBoolean(row[1]) });

        // Row counts from ANALYZE's statistics, if it has been run: the first number of each row is the table's size.
        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (Rows(conn, "SELECT 1 FROM sqlite_master WHERE name = 'sqlite_stat1'").Count > 0)
            foreach (var row in Rows(conn, "SELECT tbl, stat FROM sqlite_stat1"))
                if (row[0] is string tbl && row[1] is string stat && long.TryParse(stat.Split(' ')[0], out var n))
                    counts[tbl] = Math.Max(n, counts.GetValueOrDefault(tbl));

        foreach (var t in schema.Tables)
        {
            var pk = new List<(long Order, string Name)>();
            foreach (var row in Rows(conn, "SELECT name, type, \"notnull\", pk FROM pragma_table_info($t) ORDER BY cid", ("$t", t.Name)))
            {
                var name = (string)row[0];
                var order = Convert.ToInt64(row[3]);
                // SQLite lets a primary key column be NULL unless it says NOT NULL, but an INTEGER PRIMARY KEY never is.
                t.Columns.Add(new Column { Name = name, Type = row[1] as string ?? "", Nullable = Convert.ToInt64(row[2]) == 0 && order == 0 });
                if (order > 0) pk.Add((order, name));
            }
            var pkColumns = pk.OrderBy(p => p.Order).Select(p => p.Name).ToList();
            AddKey(t, pkColumns, primary: true);
            if (Rows(conn, "SELECT sql FROM sqlite_master WHERE name = $t", ("$t", t.Name)).FirstOrDefault()?[0] is string sql)
                SqliteComments.Apply(t, sql);
            if (t.IsView) continue;

            t.RowCount = counts.TryGetValue(t.Name, out var count) ? count : null;
            t.Indexes = [];
            foreach (var row in Rows(conn, "SELECT name, \"unique\", origin, partial FROM pragma_index_list($t) ORDER BY name", ("$t", t.Name)))
            {
                var index = new TableIndex
                {
                    Name = (string)row[0],
                    Unique = Convert.ToInt64(row[1]) == 1,
                    Primary = (string)row[2] == "pk",
                    Partial = Convert.ToInt64(row[3]) == 1,
                    Columns = Rows(conn, "SELECT name FROM pragma_index_info($i) ORDER BY seqno", ("$i", (string)row[0])).Select(r => r[0] as string ?? "(expression)").ToList()
                };
                t.Indexes.Add(index);
                if (index.Unique && !index.Partial) AddKey(t, index.Columns.Where(n => n != "(expression)").ToList(), primary: false);
            }
            // A rowid table's INTEGER PRIMARY KEY is the rowid itself: no index is listed, but it's the quickest lookup of all.
            if (pkColumns.Count > 0 && !t.Indexes.Any(i => i.Primary))
                t.Indexes.Insert(0, new TableIndex { Name = "PRIMARY KEY", Columns = pkColumns, Unique = true, Primary = true });

            foreach (var fk in Rows(conn, "SELECT id, seq, \"table\", \"from\", \"to\" FROM pragma_foreign_key_list($t) ORDER BY id, seq", ("$t", t.Name))
                         .GroupBy(r => Convert.ToInt64(r[0])))
            {
                var parent = (string)fk.First()[2];
                var from = fk.Select(r => (string)r[3]).ToList();
                var to = fk.Select(r => r[4] as string).ToList();
                if (to.Any(c => c == null))
                    // A key with no column names refers to the parent's primary key.
                    to = Rows(conn, "SELECT name FROM pragma_table_info($t) WHERE pk > 0 ORDER BY pk", ("$t", parent)).Select(r => (string?)r[0]).ToList();
                schema.Relationships.Add(new Relationship
                {
                    Name = $"fk_{t.Name}_{fk.Key}",
                    FromTable = t.FullName,
                    FromColumns = from,
                    ToTable = $"main.{schema.Tables.FirstOrDefault(x => x.Name.Equals(parent, StringComparison.OrdinalIgnoreCase))?.Name ?? parent}",
                    ToColumns = to.Select(c => c ?? "").ToList()
                });
            }
        }
    }

    // ---------- PostgreSQL ----------

    private const string PgUserSchemas = "NOT IN ('pg_catalog', 'information_schema') AND {0} NOT LIKE 'pg_toast%' AND {0} NOT LIKE 'pg_temp%'";

    private static void ReadPostgres(DbConnection conn, Schema schema)
    {
        var byName = new Dictionary<string, Table>(StringComparer.Ordinal);
        foreach (var row in Rows(conn,
                     "SELECT table_schema, table_name, table_type = 'VIEW' FROM information_schema.tables " +
                     $"WHERE table_schema {string.Format(PgUserSchemas, "table_schema")} AND table_type IN ('BASE TABLE', 'VIEW')"))
        {
            var t = new Table { Schema = (string)row[0], Name = (string)row[1], IsView = Convert.ToBoolean(row[2]) };
            schema.Tables.Add(t);
            byName[t.FullName] = t;
        }

        foreach (var row in Rows(conn,
                     "SELECT table_schema, table_name, column_name, " +
                     "CASE WHEN data_type = 'USER-DEFINED' THEN udt_name WHEN data_type = 'ARRAY' THEN udt_name ELSE data_type END, " +
                     "character_maximum_length, numeric_precision, numeric_scale, is_nullable = 'YES' " +
                     $"FROM information_schema.columns WHERE table_schema {string.Format(PgUserSchemas, "table_schema")} " +
                     "ORDER BY table_schema, table_name, ordinal_position"))
        {
            if (!byName.TryGetValue($"{row[0]}.{row[1]}", out var t)) continue;
            var type = (string)row[3];
            if (row[4] is not DBNull) type += $"({row[4]})";
            else if (type == "numeric" && row[5] is not DBNull) type += row[6] is DBNull or 0 ? $"({row[5]})" : $"({row[5]}, {row[6]})";
            t.Columns.Add(new Column { Name = (string)row[2], Type = type, Nullable = Convert.ToBoolean(row[7]) });
        }

        foreach (var key in Rows(conn,
                         "SELECT n.nspname, t.relname, i.indexrelid::text, i.indisprimary, a.attname, k.ord " +
                         "FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace " +
                         "CROSS JOIN LATERAL unnest(i.indkey::int2[]) WITH ORDINALITY AS k(attnum, ord) " +
                         "JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum " +
                         $"WHERE i.indisunique AND i.indpred IS NULL AND n.nspname {string.Format(PgUserSchemas, "n.nspname")} " +
                         "ORDER BY 1, 2, 3, 6")
                     .GroupBy(r => (Table: $"{r[0]}.{r[1]}", Index: (string)r[2])))
            if (byName.TryGetValue(key.Key.Table, out var t))
                AddKey(t, key.Select(r => (string)r[4]).ToList(), Convert.ToBoolean(key.First()[3]));

        foreach (var t in schema.Tables.Where(t => !t.IsView)) t.Indexes = [];
        foreach (var index in Rows(conn,
                         "SELECT n.nspname, t.relname, ic.relname, i.indisunique, i.indisprimary, i.indpred IS NOT NULL, COALESCE(a.attname, '(expression)'), k.ord " +
                         "FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace " +
                         "JOIN pg_class ic ON ic.oid = i.indexrelid " +
                         "CROSS JOIN LATERAL unnest(i.indkey::int2[]) WITH ORDINALITY AS k(attnum, ord) " +
                         "LEFT JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum AND k.attnum > 0 " +
                         $"WHERE k.ord <= i.indnkeyatts AND n.nspname {string.Format(PgUserSchemas, "n.nspname")} " +
                         "ORDER BY 1, 2, 3, 8")
                     .GroupBy(r => (Table: $"{r[0]}.{r[1]}", Index: (string)r[2])))
            if (byName.TryGetValue(index.Key.Table, out var t) && t.Indexes != null)
                t.Indexes.Add(new TableIndex
                {
                    Name = index.Key.Index,
                    Unique = Convert.ToBoolean(index.First()[3]),
                    Primary = Convert.ToBoolean(index.First()[4]),
                    Partial = Convert.ToBoolean(index.First()[5]),
                    Columns = index.Select(r => (string)r[6]).ToList()
                });

        // reltuples is the planner's estimate; -1 (PostgreSQL 14 on) means never vacuumed or analysed.
        foreach (var row in Rows(conn,
                     "SELECT n.nspname, c.relname, c.reltuples::bigint FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace " +
                     $"WHERE c.relkind IN ('r', 'p') AND n.nspname {string.Format(PgUserSchemas, "n.nspname")}"))
            if (byName.TryGetValue($"{row[0]}.{row[1]}", out var t) && Convert.ToInt64(row[2]) is var n and >= 0)
                t.RowCount = n;

        foreach (var row in Rows(conn,
                     "SELECT n.nspname, c.relname, a.attname, d.description FROM pg_description d " +
                     "JOIN pg_class c ON c.oid = d.objoid JOIN pg_namespace n ON n.oid = c.relnamespace " +
                     "LEFT JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = d.objsubid AND d.objsubid > 0 " +
                     $"WHERE d.classoid = 'pg_class'::regclass AND (d.objsubid = 0 OR a.attname IS NOT NULL) AND n.nspname {string.Format(PgUserSchemas, "n.nspname")}"))
            Describe(byName, $"{row[0]}.{row[1]}", row[2] as string, row[3] as string);

        foreach (var fk in Rows(conn,
                         "SELECT c.conname, ns.nspname, cl.relname, a.attname, rns.nspname, rcl.relname, ra.attname, k.ord " +
                         "FROM pg_constraint c " +
                         "JOIN pg_class cl ON cl.oid = c.conrelid JOIN pg_namespace ns ON ns.oid = cl.relnamespace " +
                         "JOIN pg_class rcl ON rcl.oid = c.confrelid JOIN pg_namespace rns ON rns.oid = rcl.relnamespace " +
                         "CROSS JOIN LATERAL unnest(c.conkey, c.confkey) WITH ORDINALITY AS k(col, refcol, ord) " +
                         "JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.col " +
                         "JOIN pg_attribute ra ON ra.attrelid = c.confrelid AND ra.attnum = k.refcol " +
                         $"WHERE c.contype = 'f' AND ns.nspname {string.Format(PgUserSchemas, "ns.nspname")} " +
                         "ORDER BY 2, 3, 1, 8")
                     .GroupBy(r => (Schema: (string)r[1], Table: (string)r[2], Name: (string)r[0])))
        {
            var first = fk.First();
            schema.Relationships.Add(new Relationship
            {
                Name = fk.Key.Name,
                FromTable = $"{fk.Key.Schema}.{fk.Key.Table}",
                FromColumns = fk.Select(r => (string)r[3]).ToList(),
                ToTable = $"{first[4]}.{first[5]}",
                ToColumns = fk.Select(r => (string)r[6]).ToList()
            });
        }
    }

    // ---------- SQL Server ----------

    private static void ReadSqlServer(DbConnection conn, Schema schema)
    {
        var byName = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Rows(conn,
                     "SELECT s.name, o.name, CAST(CASE WHEN o.type = 'V' THEN 1 ELSE 0 END AS bit) FROM sys.objects o " +
                     "JOIN sys.schemas s ON s.schema_id = o.schema_id WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0"))
        {
            var t = new Table { Schema = (string)row[0], Name = (string)row[1], IsView = Convert.ToBoolean(row[2]) };
            schema.Tables.Add(t);
            byName[t.FullName] = t;
        }

        foreach (var row in Rows(conn,
                     "SELECT SCHEMA_NAME(o.schema_id), o.name, c.name, TYPE_NAME(c.user_type_id), c.max_length, c.precision, c.scale, c.is_nullable " +
                     "FROM sys.columns c JOIN sys.objects o ON o.object_id = c.object_id " +
                     "WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 ORDER BY 1, 2, c.column_id"))
        {
            if (!byName.TryGetValue($"{row[0]}.{row[1]}", out var t)) continue;
            t.Columns.Add(new Column { Name = (string)row[2], Type = SqlServerType((string)row[3], Convert.ToInt32(row[4]), Convert.ToInt32(row[5]), Convert.ToInt32(row[6])), Nullable = Convert.ToBoolean(row[7]) });
        }

        foreach (var key in Rows(conn,
                         "SELECT SCHEMA_NAME(t.schema_id), t.name, i.index_id, i.is_primary_key, c.name, ic.key_ordinal " +
                         "FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id " +
                         "JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 " +
                         "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
                         "WHERE i.is_unique = 1 AND i.has_filter = 0 AND t.is_ms_shipped = 0 ORDER BY 1, 2, 3, 6")
                     .GroupBy(r => (Table: $"{r[0]}.{r[1]}", Index: Convert.ToInt32(r[2]))))
            if (byName.TryGetValue(key.Key.Table, out var t))
                AddKey(t, key.Select(r => (string)r[4]).ToList(), Convert.ToBoolean(key.First()[3]));

        foreach (var t in schema.Tables.Where(t => !t.IsView)) t.Indexes = [];
        foreach (var index in Rows(conn,
                         "SELECT SCHEMA_NAME(t.schema_id), t.name, i.name, i.is_unique, i.is_primary_key, i.has_filter, c.name, ic.key_ordinal " +
                         "FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id " +
                         "JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 AND ic.key_ordinal > 0 " +
                         "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
                         "WHERE i.type > 0 AND i.is_hypothetical = 0 AND t.is_ms_shipped = 0 ORDER BY 1, 2, 3, 8")
                     .GroupBy(r => (Table: $"{r[0]}.{r[1]}", Index: (string)r[2])))
            if (byName.TryGetValue(index.Key.Table, out var t) && t.Indexes != null)
                t.Indexes.Add(new TableIndex
                {
                    Name = index.Key.Index,
                    Unique = Convert.ToBoolean(index.First()[3]),
                    Primary = Convert.ToBoolean(index.First()[4]),
                    Partial = Convert.ToBoolean(index.First()[5]),
                    Columns = index.Select(r => (string)r[6]).ToList()
                });

        // The heap or clustered index's partitions hold each row once.
        foreach (var row in Rows(conn,
                     "SELECT SCHEMA_NAME(t.schema_id), t.name, SUM(p.rows) FROM sys.partitions p JOIN sys.tables t ON t.object_id = p.object_id " +
                     "WHERE p.index_id IN (0, 1) AND t.is_ms_shipped = 0 GROUP BY t.schema_id, t.name"))
            if (byName.TryGetValue($"{row[0]}.{row[1]}", out var t))
                t.RowCount = Convert.ToInt64(row[2]);

        foreach (var row in Rows(conn,
                     "SELECT SCHEMA_NAME(o.schema_id), o.name, c.name, CAST(ep.value AS nvarchar(max)) FROM sys.extended_properties ep " +
                     "JOIN sys.objects o ON o.object_id = ep.major_id " +
                     "LEFT JOIN sys.columns c ON c.object_id = ep.major_id AND c.column_id = ep.minor_id AND ep.minor_id > 0 " +
                     "WHERE ep.class = 1 AND ep.name = 'MS_Description' AND (ep.minor_id = 0 OR c.name IS NOT NULL) AND o.type IN ('U', 'V') AND o.is_ms_shipped = 0"))
            Describe(byName, $"{row[0]}.{row[1]}", row[2] as string, row[3] as string);

        foreach (var fk in Rows(conn,
                         "SELECT fk.name, SCHEMA_NAME(pt.schema_id), pt.name, pc.name, SCHEMA_NAME(rt.schema_id), rt.name, rc.name, fkc.constraint_column_id " +
                         "FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id " +
                         "JOIN sys.tables pt ON pt.object_id = fkc.parent_object_id " +
                         "JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id " +
                         "JOIN sys.tables rt ON rt.object_id = fkc.referenced_object_id " +
                         "JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id " +
                         "ORDER BY 2, 3, 1, 8")
                     .GroupBy(r => (Schema: (string)r[1], Table: (string)r[2], Name: (string)r[0])))
        {
            var first = fk.First();
            schema.Relationships.Add(new Relationship
            {
                Name = fk.Key.Name,
                FromTable = $"{fk.Key.Schema}.{fk.Key.Table}",
                FromColumns = fk.Select(r => (string)r[3]).ToList(),
                ToTable = $"{first[4]}.{first[5]}",
                ToColumns = fk.Select(r => (string)r[6]).ToList()
            });
        }
    }

    /// <summary>Sets a table's description (no column) or a column's, from a catalogue's comments.</summary>
    private static void Describe(Dictionary<string, Table> byName, string table, string? column, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !byName.TryGetValue(table, out var t)) return;
        if (column == null) t.Description = text.Trim();
        else if (t.Column(column) is { } c) c.Description = text.Trim();
    }

    /// <summary>A SQL Server type as people write it: nvarchar(50), varchar(max), decimal(10, 2).</summary>
    internal static string SqlServerType(string type, int maxLength, int precision, int scale) => type.ToLowerInvariant() switch
    {
        "nvarchar" or "nchar" => $"{type}({(maxLength < 0 ? "max" : (maxLength / 2).ToString())})",
        "varchar" or "char" or "varbinary" or "binary" => $"{type}({(maxLength < 0 ? "max" : maxLength.ToString())})",
        "decimal" or "numeric" => $"{type}({precision}, {scale})",
        "datetime2" or "time" or "datetimeoffset" when scale != 7 => $"{type}({scale})",
        _ => type
    };

    private static List<object[]> Rows(DbConnection conn, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = Db.CommandTimeoutSeconds;
        foreach (var (name, value) in parameters) Db.AddParameter(cmd, name, value);
        var rows = new List<object[]>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(values);
        }
        return rows;
    }
}
