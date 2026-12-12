using System.Text;

namespace AVAERD.Model;

/// <summary>Which side a thing is on, or whether it differs between the two.</summary>
public enum DiffKind
{
    /// <summary>Only in A (the left database): removed on the way to B.</summary>
    OnlyInA,

    /// <summary>Only in B (the right database): added on the way from A.</summary>
    OnlyInB,

    /// <summary>In both, but not the same.</summary>
    Changed
}

/// <summary>What kind of element a difference is about, roughly most to least structural.</summary>
public enum DiffArea
{
    Table,
    Column,
    PrimaryKey,
    UniqueKey,
    ForeignKey,
    Index,
    Description
}

/// <summary>
/// One difference between the two databases: where it is (<see cref="Table"/>, and <see cref="Column"/> when it's
/// about a column), what it is (<see cref="Area"/>, <see cref="Kind"/>), a sentence for people, and the two sides'
/// values when it's a change (null where the thing is missing on that side).
/// </summary>
public sealed record Difference(
    DiffArea Area,
    DiffKind Kind,
    string Table,
    string? Column,
    string Message,
    string? ValueA = null,
    string? ValueB = null)
{
    /// <summary>"orders" or "orders.total": where the difference is, for grouping and filtering.</summary>
    public string Where => Column is null ? Table : $"{Table}.{Column}";
}

/// <summary>What to look at when comparing. Row counts and inferred (guessed) relationships are never compared.</summary>
public sealed record CompareOptions
{
    /// <summary>Compare each table's indexes (name, columns, uniqueness).</summary>
    public bool Indexes { get; init; } = true;

    /// <summary>Compare table and column comments/descriptions.</summary>
    public bool Descriptions { get; init; } = true;
}

/// <summary>The outcome of a comparison: the two schemas, and every difference found.</summary>
public sealed class Comparison
{
    public required Schema A { get; init; }
    public required Schema B { get; init; }
    public required CompareOptions Options { get; init; }
    public required IReadOnlyList<Difference> Differences { get; init; }

    public DateTime RunAt { get; } = DateTime.UtcNow;

    public int OnlyInA => Differences.Count(d => d.Kind == DiffKind.OnlyInA);
    public int OnlyInB => Differences.Count(d => d.Kind == DiffKind.OnlyInB);
    public int Changed => Differences.Count(d => d.Kind == DiffKind.Changed);
    public bool Identical => Differences.Count == 0;

    /// <summary>A one-line summary of the counts.</summary>
    public string Summary => Identical
        ? "The two databases match: no structural differences found."
        : $"{Differences.Count} difference{(Differences.Count == 1 ? "" : "s")}: " +
          $"{OnlyInA} only in A, {OnlyInB} only in B, {Changed} changed.";
}

/// <summary>
/// Compares two <see cref="Schema"/>s element by element and lists the structural differences. "A" is the left
/// (reference) database and "B" the right; a thing in A but not B is <see cref="DiffKind.OnlyInA"/>. Only the
/// structure is compared: tables and views, columns (type, nullability, primary key), unique keys, declared
/// foreign keys, and — when asked — indexes and descriptions. Row counts and inferred relationships are ignored,
/// being volatile and guessed. Nothing here reads a row; it works entirely from schemas already read.
/// </summary>
public static class SchemaCompare
{
    public static Comparison Compare(Schema a, Schema b, CompareOptions? options = null)
    {
        options ??= new CompareOptions();
        var diffs = new List<Difference>();
        foreach (var (ta, tb) in MatchTables(a, b))
        {
            if (ta is null) { diffs.Add(TablePresence(tb!, DiffKind.OnlyInB)); continue; }
            if (tb is null) { diffs.Add(TablePresence(ta, DiffKind.OnlyInA)); continue; }
            CompareTable(a, b, ta, tb, options, diffs);
        }
        CompareForeignKeys(a, b, diffs);
        diffs.Sort(Order);
        return new Comparison { A = a, B = b, Options = options, Differences = diffs };
    }

    // ---------- tables ----------

    /// <summary>
    /// Pairs the tables of A and B. A table matches by its full "schema.name" first; failing that, by bare name
    /// when exactly one table on each side carries it, so dbo.Orders lines up with public.orders across engines.
    /// Returns every table once, with a null on the side where it's missing.
    /// </summary>
    private static IEnumerable<(Table? A, Table? B)> MatchTables(Schema a, Schema b)
    {
        var usedB = new HashSet<Table>();
        var byFull = b.Tables.ToLookup(t => t.FullName, StringComparer.OrdinalIgnoreCase);
        var byName = b.Tables.ToLookup(t => t.Name, StringComparer.OrdinalIgnoreCase);
        var aByName = a.Tables.ToLookup(t => t.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var ta in a.Tables)
        {
            var match = byFull[ta.FullName].FirstOrDefault(t => !usedB.Contains(t));
            if (match is null && aByName[ta.Name].Count() == 1 && byName[ta.Name].Count() == 1)
                match = byName[ta.Name].FirstOrDefault(t => !usedB.Contains(t));
            if (match is not null) usedB.Add(match);
            yield return (ta, match);
        }
        foreach (var tb in b.Tables.Where(t => !usedB.Contains(t)))
            yield return (null, tb);
    }

    private static Difference TablePresence(Table t, DiffKind kind)
    {
        var what = t.IsView ? "View" : "Table";
        var side = kind == DiffKind.OnlyInA ? "A" : "B";
        return new Difference(DiffArea.Table, kind, t.FullName, null,
            $"{what} \"{t.FullName}\" is only in {side} ({t.Columns.Count} column{(t.Columns.Count == 1 ? "" : "s")}).");
    }

    private static void CompareTable(Schema a, Schema b, Table ta, Table tb, CompareOptions o, List<Difference> diffs)
    {
        if (ta.IsView != tb.IsView)
            diffs.Add(new Difference(DiffArea.Table, DiffKind.Changed, ta.FullName, null,
                $"\"{ta.FullName}\" is a {(ta.IsView ? "view" : "table")} in A but a {(tb.IsView ? "view" : "table")} in B.",
                ta.IsView ? "view" : "table", tb.IsView ? "view" : "table"));

        CompareColumns(ta, tb, diffs);
        CompareUniqueKeys(ta, tb, diffs);
        if (o.Indexes) CompareIndexes(ta, tb, diffs);
        if (o.Descriptions) CompareDescriptions(ta, tb, diffs);
    }

    // ---------- columns ----------

    private static void CompareColumns(Table ta, Table tb, List<Difference> diffs)
    {
        foreach (var ca in ta.Columns)
        {
            var cb = tb.Column(ca.Name);
            if (cb is null)
            {
                diffs.Add(new Difference(DiffArea.Column, DiffKind.OnlyInA, ta.FullName, ca.Name,
                    $"Column \"{ca.Name}\" ({ca.Type}) is only in A.", Describe(ca), null));
                continue;
            }
            if (!ca.Type.Equals(cb.Type, StringComparison.OrdinalIgnoreCase))
                diffs.Add(new Difference(DiffArea.Column, DiffKind.Changed, ta.FullName, ca.Name,
                    $"Column \"{ca.Name}\" is {ca.Type} in A, {cb.Type} in B.", ca.Type, cb.Type));
            if (ca.Nullable != cb.Nullable)
                diffs.Add(new Difference(DiffArea.Column, DiffKind.Changed, ta.FullName, ca.Name,
                    $"Column \"{ca.Name}\" is {(ca.Nullable ? "nullable" : "NOT NULL")} in A, {(cb.Nullable ? "nullable" : "NOT NULL")} in B.",
                    ca.Nullable ? "NULL" : "NOT NULL", cb.Nullable ? "NULL" : "NOT NULL"));
            if (ca.PrimaryKey != cb.PrimaryKey)
                diffs.Add(new Difference(DiffArea.PrimaryKey, DiffKind.Changed, ta.FullName, ca.Name,
                    $"Column \"{ca.Name}\" is {(ca.PrimaryKey ? "part of the primary key" : "not a primary-key column")} in A, {(cb.PrimaryKey ? "part of it" : "not")} in B.",
                    ca.PrimaryKey ? "PK" : "—", cb.PrimaryKey ? "PK" : "—"));
        }
        foreach (var cb in tb.Columns.Where(c => ta.Column(c.Name) is null))
            diffs.Add(new Difference(DiffArea.Column, DiffKind.OnlyInB, ta.FullName, cb.Name,
                $"Column \"{cb.Name}\" ({cb.Type}) is only in B.", null, Describe(cb)));
    }

    private static string Describe(Column c) =>
        $"{c.Type}{(c.Nullable ? " NULL" : " NOT NULL")}{(c.PrimaryKey ? " PK" : "")}";

    // ---------- unique keys ----------

    private static void CompareUniqueKeys(Table ta, Table tb, List<Difference> diffs)
    {
        var inA = ta.UniqueKeys.Select(KeyText).ToList();
        var inB = tb.UniqueKeys.Select(KeyText).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var setA = inA.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var k in inA.Where(k => !inB.Contains(k)))
            diffs.Add(new Difference(DiffArea.UniqueKey, DiffKind.OnlyInA, ta.FullName, null,
                $"Unique key ({k}) on \"{ta.FullName}\" is only in A.", k, null));
        foreach (var k in tb.UniqueKeys.Select(KeyText).Where(k => !setA.Contains(k)))
            diffs.Add(new Difference(DiffArea.UniqueKey, DiffKind.OnlyInB, ta.FullName, null,
                $"Unique key ({k}) on \"{ta.FullName}\" is only in B.", null, k));
    }

    /// <summary>A key's columns, sorted so order doesn't count as a difference.</summary>
    private static string KeyText(IEnumerable<string> columns) =>
        string.Join(", ", columns.OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

    // ---------- indexes ----------

    private static void CompareIndexes(Table ta, Table tb, List<Difference> diffs)
    {
        if (ta.Indexes is null || tb.Indexes is null) return; // not read on one side: nothing reliable to say.
        foreach (var ia in ta.Indexes)
        {
            var ib = tb.Indexes.FirstOrDefault(x => x.Name.Equals(ia.Name, StringComparison.OrdinalIgnoreCase));
            if (ib is null)
            {
                diffs.Add(new Difference(DiffArea.Index, DiffKind.OnlyInA, ta.FullName, null,
                    $"Index \"{ia.Name}\" ({IndexText(ia)}) on \"{ta.FullName}\" is only in A.", IndexText(ia), null));
                continue;
            }
            if (!IndexText(ia).Equals(IndexText(ib), StringComparison.OrdinalIgnoreCase))
                diffs.Add(new Difference(DiffArea.Index, DiffKind.Changed, ta.FullName, null,
                    $"Index \"{ia.Name}\" on \"{ta.FullName}\" differs: {IndexText(ia)} in A, {IndexText(ib)} in B.",
                    IndexText(ia), IndexText(ib)));
        }
        foreach (var ib in tb.Indexes.Where(x => ta.Indexes.All(y => !y.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase))))
            diffs.Add(new Difference(DiffArea.Index, DiffKind.OnlyInB, ta.FullName, null,
                $"Index \"{ib.Name}\" ({IndexText(ib)}) on \"{ta.FullName}\" is only in B.", null, IndexText(ib)));
    }

    private static string IndexText(TableIndex i) =>
        $"{(i.Unique ? "unique on " : "on ")}{string.Join(", ", i.Columns)}{(i.Partial ? ", partial" : "")}";

    // ---------- descriptions ----------

    private static void CompareDescriptions(Table ta, Table tb, List<Difference> diffs)
    {
        Compare(ta.Description, tb.Description, null);
        foreach (var ca in ta.Columns)
            if (tb.Column(ca.Name) is { } cb) Compare(ca.Description, cb.Description, ca.Name);
        return;

        void Compare(string? da, string? db, string? column)
        {
            da = Blank(da); db = Blank(db);
            if (string.Equals(da, db, StringComparison.Ordinal)) return;
            var what = column is null ? $"\"{ta.FullName}\"" : $"column \"{column}\"";
            var (kind, msg) = (da, db) switch
            {
                (null, not null) => (DiffKind.OnlyInB, $"Description of {what} is only in B."),
                (not null, null) => (DiffKind.OnlyInA, $"Description of {what} is only in A."),
                _ => (DiffKind.Changed, $"Description of {what} differs between A and B.")
            };
            diffs.Add(new Difference(DiffArea.Description, kind, ta.FullName, column, msg, da, db));
        }

        static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    // ---------- foreign keys ----------

    /// <summary>
    /// Declared foreign keys only; inferred ones are guesses, not structure. A key is identified by child table,
    /// child columns, parent table and parent columns, so a rename of the constraint isn't itself a difference.
    /// </summary>
    private static void CompareForeignKeys(Schema a, Schema b, List<Difference> diffs)
    {
        var inA = a.Relationships.Where(r => !r.Inferred).ToDictionary(FkText, r => r, StringComparer.OrdinalIgnoreCase);
        var inB = b.Relationships.Where(r => !r.Inferred).ToDictionary(FkText, r => r, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, r) in inA.Where(kv => !inB.ContainsKey(kv.Key)))
            diffs.Add(new Difference(DiffArea.ForeignKey, DiffKind.OnlyInA, r.FromTable, null,
                $"Foreign key {FkText(r)} is only in A.", key, null));
        foreach (var (key, r) in inB.Where(kv => !inA.ContainsKey(kv.Key)))
            diffs.Add(new Difference(DiffArea.ForeignKey, DiffKind.OnlyInB, r.FromTable, null,
                $"Foreign key {FkText(r)} is only in B.", null, key));
    }

    private static string FkText(Relationship r) =>
        $"{r.FromTable}({string.Join(", ", r.FromColumns)}) -> {r.ToTable}({string.Join(", ", r.ToColumns)})";

    // ---------- ordering ----------

    /// <summary>Group differences by table, then by how structural they are, then by column.</summary>
    private static int Order(Difference x, Difference y)
    {
        var t = string.Compare(x.Table, y.Table, StringComparison.OrdinalIgnoreCase);
        if (t != 0) return t;
        if (x.Area != y.Area) return x.Area.CompareTo(y.Area);
        return string.Compare(x.Column, y.Column, StringComparison.OrdinalIgnoreCase);
    }
}
