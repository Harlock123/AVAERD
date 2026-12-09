using System.Text.Json.Serialization;

namespace AVAERD.Model;

/// <summary>A column as the catalogue describes it.</summary>
public sealed class Column
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Nullable { get; set; }
    public bool PrimaryKey { get; set; }
}

/// <summary>A table or view, named "schema.name" (main.orders on SQLite, dbo.Orders, public.orders).</summary>
public sealed class Table
{
    public string Schema { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsView { get; set; }
    public List<Column> Columns { get; set; } = [];

    /// <summary>The column sets that are unique: the primary key and each unique constraint or index.</summary>
    public List<List<string>> UniqueKeys { get; set; } = [];

    [JsonIgnore] public string FullName => $"{Schema}.{Name}";

    public Column? Column(string name) => Columns.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether these columns, in any order, are the primary key or a unique key.</summary>
    public bool IsUnique(IReadOnlyCollection<string> columns) =>
        UniqueKeys.Any(k => k.Count == columns.Count && k.All(c => columns.Contains(c, StringComparer.OrdinalIgnoreCase)));

    public override string ToString() => FullName;
}

/// <summary>
/// A foreign key: <see cref="FromTable"/>'s columns (the child, the "many" side) refer to <see cref="ToTable"/>'s
/// (the parent, the "one" side). <see cref="Inferred"/> ones were guessed from column names, not declared.
/// </summary>
public sealed class Relationship
{
    public string Name { get; set; } = "";
    public string FromTable { get; set; } = "";
    public List<string> FromColumns { get; set; } = [];
    public string ToTable { get; set; } = "";
    public List<string> ToColumns { get; set; } = [];

    /// <summary>Guessed from names (see <see cref="Inference"/>), not declared in the database.</summary>
    public bool Inferred { get; set; }

    public override string ToString() =>
        $"{FromTable}({string.Join(", ", FromColumns)}) -> {ToTable}({string.Join(", ", ToColumns)})";
}

/// <summary>Everything read from one database: its tables and views and the foreign keys between them.</summary>
public sealed class Schema
{
    /// <summary>"SQL Server", "PostgreSQL" or "SQLite".</summary>
    public string Engine { get; set; } = "";

    /// <summary>Where it came from, for people: server and database, or the file. Never a password.</summary>
    public string Source { get; set; } = "";

    public DateTime ReadAt { get; set; } = DateTime.UtcNow;
    public List<Table> Tables { get; set; } = [];
    public List<Relationship> Relationships { get; set; } = [];

    /// <summary>A table by "schema.name", or by name alone when only one schema has it; null when there's none.</summary>
    public Table? Find(string name)
    {
        name = name.Trim();
        var exact = Tables.FirstOrDefault(t => t.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        var byName = Tables.Where(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>A table by name, or an error that says what there is.</summary>
    public Table Get(string name) => Find(name) ?? throw new ArgumentException(
        Tables.Count(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) > 1
            ? $"\"{name}\" is in more than one schema: write it as schema.table."
            : $"There's no table or view called \"{name}\".");

    /// <summary>The relationships that start or end at a table (both, for a self-reference).</summary>
    public IEnumerable<Relationship> RelationshipsOf(string fullName) =>
        Relationships.Where(r => r.FromTable.Equals(fullName, StringComparison.OrdinalIgnoreCase) || r.ToTable.Equals(fullName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the child's key may be empty: then a child row needn't have a parent.</summary>
    public bool IsOptional(Relationship r) =>
        Find(r.FromTable) is { } t && r.FromColumns.Any(c => t.Column(c)?.Nullable == true);

    /// <summary>Whether each parent has at most one child: the child's key columns are unique.</summary>
    public bool IsOneToOne(Relationship r) => Find(r.FromTable) is { } t && t.IsUnique(r.FromColumns);

    /// <summary>The column names in a table that are part of a foreign key.</summary>
    public HashSet<string> ForeignKeyColumns(string fullName, bool includeInferred = true) =>
        Relationships.Where(r => (includeInferred || !r.Inferred) && r.FromTable.Equals(fullName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(r => r.FromColumns).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
