using System.Text.Json;
using System.Text.Json.Serialization;
using AVAERD.Model;

namespace AVAERD.Diagram;

/// <summary>How much of each table a box shows.</summary>
public enum Detail
{
    /// <summary>Every column.</summary>
    AllColumns,

    /// <summary>Primary and foreign key columns only.</summary>
    KeysOnly,

    /// <summary>The table's name only.</summary>
    NameOnly
}

public readonly record struct Pt(double X, double Y);

public readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
    public bool Intersects(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public Box Inflate(double d) => new(X - d, Y - d, W + 2 * d, H + 2 * d);

    public static Box Union(IEnumerable<Box> boxes)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var b in boxes)
        {
            x0 = Math.Min(x0, b.X); y0 = Math.Min(y0, b.Y);
            x1 = Math.Max(x1, b.Right); y1 = Math.Max(y1, b.Bottom);
        }
        return x0 > x1 ? new Box(0, 0, 0, 0) : new Box(x0, y0, x1 - x0, y1 - y0);
    }
}

/// <summary>
/// A diagram of a schema: where each table's box is, which tables are hidden, and what the boxes show. The
/// schema is kept with it, so a saved diagram opens without the database. Sizes come from <see cref="Metrics"/>,
/// the same for the window, SVG and PNG.
/// </summary>
/// <summary>What a key mark is coloured as: a declared key, a declared foreign key, or implied.</summary>
public enum KeyKind { Primary, Foreign, Implied }

public sealed class ErdDiagram
{
    public Schema Schema { get; set; } = new();
    public Dictionary<string, Pt> Positions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Hidden { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Detail Detail { get; set; } = Detail.AllColumns;
    public bool ShowTypes { get; set; } = true;

    /// <summary>Show each table's approximate row count (from the database's statistics) in its header.</summary>
    public bool ShowRowCounts { get; set; } = true;

    /// <summary>
    /// Draw the relationships the database implies but doesn't declare (found from column names: MEMBERID refers to
    /// MEMBER.ID), dashed and in their own colour, as well as the declared ones. The window starts with them off.
    /// </summary>
    public bool ShowLikely { get; set; } = true;

    /// <summary>
    /// Implied relationships the person reviewed and turned down. They're taken out of <see cref="Schema"/>'s
    /// relationships, so nothing draws, exports or joins on them, and kept here so a review can bring them back and a
    /// refresh, which finds them again, can leave them out again.
    /// </summary>
    public List<Relationship> Rejected { get; set; } = [];

    /// <summary>A relationship's identity across reads of the schema: its tables and columns, ignoring case.</summary>
    public static string KeyOf(Relationship r) =>
        $"{r.FromTable}({string.Join(",", r.FromColumns)})->{r.ToTable}({string.Join(",", r.ToColumns)})".ToLowerInvariant();

    /// <summary>Every implied relationship, kept or turned down, in a steady order: what a review lists.</summary>
    public List<Relationship> ImpliedCandidates() =>
        Schema.Relationships.Where(r => r.Inferred).Concat(Rejected)
            .OrderBy(r => r.FromTable, StringComparer.OrdinalIgnoreCase).ThenBy(r => string.Join(",", r.FromColumns), StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The implied relationships still kept, as the ones to turn into real foreign keys.</summary>
    public List<Relationship> AcceptedImplied() =>
        ImpliedCandidates().Where(r => !Rejected.Any(x => KeyOf(x) == KeyOf(r))).ToList();

    /// <summary>Keeps the implied relationships in <paramref name="keep"/> (by <see cref="KeyOf"/>) and turns down the rest.</summary>
    public void Review(IEnumerable<string> keep)
    {
        var keys = new HashSet<string>(keep);
        var all = ImpliedCandidates();
        Schema.Relationships.RemoveAll(r => r.Inferred);
        Schema.Relationships.AddRange(all.Where(r => keys.Contains(KeyOf(r))));
        Rejected = all.Where(r => !keys.Contains(KeyOf(r))).ToList();
    }

    /// <summary>
    /// Takes the turned-down relationships out of the schema. After a fresh read (<paramref name="forget"/>) it also
    /// forgets those the schema no longer implies; a saved file's schema has them out already, so it mustn't.
    /// </summary>
    private void DropRejected(bool forget)
    {
        if (forget)
        {
            var found = Schema.Relationships.Where(r => r.Inferred).Select(KeyOf).ToHashSet();
            Rejected = Rejected.Where(r => found.Contains(KeyOf(r))).ToList();
        }
        var gone = Rejected.Select(KeyOf).ToHashSet();
        Schema.Relationships.RemoveAll(r => r.Inferred && gone.Contains(KeyOf(r)));
    }

    /// <summary>The colour implied relationships are drawn in: a window preference, not saved with the diagram.</summary>
    public string ImpliedColour { get; set; } = Scene.LikelyLine;

    public ErdDiagram() { }

    public ErdDiagram(Schema schema)
    {
        Schema = schema;
        AutoLayout.Arrange(this);
    }

    /// <summary>
    /// The table list's filter, while it has text: only the tables it lists are drawn, laid out and exported. Window
    /// state, not saved, and it unticks nothing, so clearing it brings the others back where they were.
    /// </summary>
    public TableFilter? Filter { get; set; }

    public bool IsVisible(string table) =>
        !Hidden.Contains(table) && Schema.Find(table) is { } t && (Filter == null || Filter.Matches(t));

    public IEnumerable<Table> VisibleTables =>
        Schema.Tables.Where(t => !Hidden.Contains(t.FullName) && (Filter == null || Filter.Matches(t)));

    public IEnumerable<Relationship> VisibleRelationships =>
        Schema.Relationships.Where(r => (ShowLikely || !r.Inferred) && IsVisible(r.FromTable) && IsVisible(r.ToTable));

    /// <summary>The relationships that count while drawing: declared ones, and implied ones while they're shown.</summary>
    private IEnumerable<Relationship> Counted => Schema.Relationships.Where(r => ShowLikely || !r.Inferred);

    /// <summary>
    /// The parent end of the counted relationships into a table: the columns other tables refer to. Usually its
    /// primary key, but an implied relationship may point at a column that isn't declared a key (tblMemberMain.ID).
    /// </summary>
    public HashSet<string> ReferencedColumns(string fullName) =>
        Counted.Where(r => r.ToTable.Equals(fullName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(r => r.ToColumns).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each key column's mark and what kind of key it is: PK, FK, PF (both), UK (a declared unique key another table
    /// refers to) or IK (a column an implied relationship refers to that isn't declared a key). Other columns aren't in it.
    /// </summary>
    public Dictionary<string, (string Mark, KeyKind Kind)> KeyMarks(Table t)
    {
        var fks = Schema.ForeignKeyColumns(t.FullName, ShowLikely);
        var declared = Schema.ForeignKeyColumns(t.FullName, includeInferred: false);
        var referenced = ReferencedColumns(t.FullName);
        var marks = new Dictionary<string, (string, KeyKind)>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in t.Columns)
        {
            var fk = fks.Contains(c.Name);
            if (c.PrimaryKey) marks[c.Name] = (fk ? "PF" : "PK", KeyKind.Primary);
            else if (fk) marks[c.Name] = ("FK", declared.Contains(c.Name) ? KeyKind.Foreign : KeyKind.Implied);
            else if (referenced.Contains(c.Name))
                marks[c.Name] = t.IsUnique([c.Name]) ? ("UK", KeyKind.Primary) : ("IK", KeyKind.Implied);
        }
        return marks;
    }

    /// <summary>The columns a box lists, in table order: in Keys Only, every column that has a mark, so both ends of each line show.</summary>
    public IReadOnlyList<Column> ShownColumns(Table t)
    {
        if (Detail == Detail.NameOnly) return [];
        if (Detail == Detail.AllColumns) return t.Columns;
        var marks = KeyMarks(t);
        return t.Columns.Where(c => marks.ContainsKey(c.Name)).ToList();
    }

    /// <summary>The box a table is drawn in.</summary>
    public Box BoxOf(Table t)
    {
        var p = Positions.TryGetValue(t.FullName, out var at) ? at : new Pt(0, 0);
        var (w, h) = Metrics.Size(this, t);
        return new Box(p.X, p.Y, w, h);
    }

    /// <summary>The table whose box is at a point (the one drawn last, on top), or null.</summary>
    public Table? HitTest(double x, double y) => VisibleTables.LastOrDefault(t => BoxOf(t).Contains(x, y));

    /// <summary>The table at a point, and the column whose row it's on (null on the header or below the rows).</summary>
    public (Table Table, Column? Column)? ItemAt(double x, double y)
    {
        if (HitTest(x, y) is not { } t) return null;
        var box = BoxOf(t);
        var row = (int)Math.Floor((y - box.Y - Metrics.HeaderHeight) / Metrics.RowHeight);
        var columns = ShownColumns(t);
        return (t, y >= box.Y + Metrics.HeaderHeight && row >= 0 && row < columns.Count ? columns[row] : null);
    }

    public Box Bounds => Box.Union(VisibleTables.Select(BoxOf));

    /// <summary>Puts tables that have no position yet (new in a refreshed schema) to the right of the others.</summary>
    public void PlaceNewTables()
    {
        var missing = Schema.Tables.Where(t => !Positions.ContainsKey(t.FullName)).ToList();
        if (missing.Count == 0) return;
        var placed = Schema.Tables.Where(t => Positions.ContainsKey(t.FullName)).Select(BoxOf).ToList();
        var x = placed.Count > 0 ? Box.Union(placed).Right + Metrics.ColumnGap : 0;
        var y = 0.0;
        foreach (var t in missing)
        {
            Positions[t.FullName] = new Pt(x, y);
            y += Metrics.Size(this, t).H + Metrics.RowGap;
        }
    }

    /// <summary>Takes a re-read schema, keeping positions and hidden tables for the tables that are still there.</summary>
    public void Refresh(Schema schema)
    {
        Schema = schema;
        foreach (var gone in Positions.Keys.Where(k => schema.Find(k) == null).ToList()) Positions.Remove(gone);
        Hidden.RemoveWhere(h => schema.Find(h) == null);
        DropRejected(forget: true);
        PlaceNewTables();
    }

    // ---------- Files ----------

    public const string Extension = ".erd";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>What's saved: the diagram, plus the engine and connection (without its password) to refresh from.</summary>
    private sealed class FileShape
    {
        public int Version { get; set; } = 1;
        public string Engine { get; set; } = "";
        public string Connection { get; set; } = "";
        public Schema Schema { get; set; } = new();
        public Dictionary<string, Pt> Positions { get; set; } = [];
        public List<string> Hidden { get; set; } = [];
        public Detail Detail { get; set; }
        public bool ShowTypes { get; set; } = true;
        public bool ShowRowCounts { get; set; } = true;
        public bool ShowLikely { get; set; } = true;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Relationship>? Rejected { get; set; }
    }

    public string ToJson(DbEngine? engine = null, string? connectionString = null) => JsonSerializer.Serialize(new FileShape
    {
        Engine = engine is { } e ? Db.DisplayName(e) : Schema.Engine,
        Connection = connectionString is { Length: > 0 } cs ? Db.WithoutPassword(cs) : "",
        Schema = Schema,
        Positions = Positions.ToDictionary(p => p.Key, p => new Pt(Math.Round(p.Value.X), Math.Round(p.Value.Y))),
        Hidden = Hidden.Order().ToList(),
        Detail = Detail,
        ShowTypes = ShowTypes,
        ShowRowCounts = ShowRowCounts,
        ShowLikely = ShowLikely,
        Rejected = Rejected.Count > 0 ? Rejected : null
    }, Json);

    /// <summary>A diagram from a saved file, and the connection it was saved with (no password; empty if none).</summary>
    public static (ErdDiagram Diagram, string Connection) FromJson(string json)
    {
        var f = JsonSerializer.Deserialize<FileShape>(json, Json) ?? throw new InvalidDataException("The file is empty.");
        if (f.Version > 1) throw new InvalidDataException("This diagram was saved by a newer AVAERD.");
        var d = new ErdDiagram
        {
            Schema = f.Schema,
            Positions = new Dictionary<string, Pt>(f.Positions, StringComparer.OrdinalIgnoreCase),
            Hidden = new HashSet<string>(f.Hidden, StringComparer.OrdinalIgnoreCase),
            Detail = f.Detail,
            ShowTypes = f.ShowTypes,
            ShowRowCounts = f.ShowRowCounts,
            ShowLikely = f.ShowLikely,
            Rejected = f.Rejected ?? []
        };
        d.DropRejected(forget: false);
        d.PlaceNewTables();
        return (d, f.Connection);
    }

    /// <summary>A copy of the parts a person changes (positions, hidden tables, options, reviewed relationships), for undo.</summary>
    public DiagramState Snapshot() => new(
        new(Positions, StringComparer.OrdinalIgnoreCase), new(Hidden, StringComparer.OrdinalIgnoreCase), Detail, ShowTypes, ShowLikely,
        [.. Schema.Relationships], [.. Rejected], ShowRowCounts);

    public void Restore(DiagramState s)
    {
        Positions = new(s.Positions, StringComparer.OrdinalIgnoreCase);
        Hidden = new(s.Hidden, StringComparer.OrdinalIgnoreCase);
        Detail = s.Detail;
        ShowTypes = s.ShowTypes;
        ShowLikely = s.ShowLikely;
        Schema.Relationships = [.. s.Relationships];
        Rejected = [.. s.Rejected];
        ShowRowCounts = s.ShowRowCounts;
    }
}

/// <summary>What undo puts back: see <see cref="ErdDiagram.Snapshot"/>.</summary>
public sealed record DiagramState(
    Dictionary<string, Pt> Positions, HashSet<string> Hidden, Detail Detail, bool ShowTypes, bool ShowLikely,
    List<Relationship> Relationships, List<Relationship> Rejected, bool ShowRowCounts = true);
