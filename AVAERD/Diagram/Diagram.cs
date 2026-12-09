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
public sealed class ErdDiagram
{
    public Schema Schema { get; set; } = new();
    public Dictionary<string, Pt> Positions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Hidden { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Detail Detail { get; set; } = Detail.AllColumns;
    public bool ShowTypes { get; set; } = true;

    /// <summary>
    /// Draw the relationships the database implies but doesn't declare (found from column names: MEMBERID refers to
    /// MEMBER.ID), dashed and in their own colour, as well as the declared ones. The window starts with them off.
    /// </summary>
    public bool ShowLikely { get; set; } = true;

    /// <summary>The colour implied relationships are drawn in: a window preference, not saved with the diagram.</summary>
    public string ImpliedColour { get; set; } = Scene.LikelyLine;

    public ErdDiagram() { }

    public ErdDiagram(Schema schema)
    {
        Schema = schema;
        AutoLayout.Arrange(this);
    }

    public bool IsVisible(string table) => !Hidden.Contains(table) && Schema.Find(table) != null;

    public IEnumerable<Table> VisibleTables => Schema.Tables.Where(t => !Hidden.Contains(t.FullName));

    public IEnumerable<Relationship> VisibleRelationships =>
        Schema.Relationships.Where(r => (ShowLikely || !r.Inferred) && IsVisible(r.FromTable) && IsVisible(r.ToTable));

    /// <summary>The columns a box lists, in table order.</summary>
    public IReadOnlyList<Column> ShownColumns(Table t)
    {
        if (Detail == Detail.NameOnly) return [];
        if (Detail == Detail.AllColumns) return t.Columns;
        var fks = Schema.ForeignKeyColumns(t.FullName, ShowLikely);
        return t.Columns.Where(c => c.PrimaryKey || fks.Contains(c.Name)).ToList();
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
        public bool ShowLikely { get; set; } = true;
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
        ShowLikely = ShowLikely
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
            ShowLikely = f.ShowLikely
        };
        d.PlaceNewTables();
        return (d, f.Connection);
    }

    /// <summary>A copy of the parts a person changes (positions, hidden tables, options), for undo.</summary>
    public (Dictionary<string, Pt>, HashSet<string>, Detail, bool, bool) Snapshot() =>
        (new(Positions, StringComparer.OrdinalIgnoreCase), new(Hidden, StringComparer.OrdinalIgnoreCase), Detail, ShowTypes, ShowLikely);

    public void Restore((Dictionary<string, Pt> Positions, HashSet<string> Hidden, Detail Detail, bool ShowTypes, bool ShowLikely) s)
    {
        Positions = new(s.Positions, StringComparer.OrdinalIgnoreCase);
        Hidden = new(s.Hidden, StringComparer.OrdinalIgnoreCase);
        Detail = s.Detail;
        ShowTypes = s.ShowTypes;
        ShowLikely = s.ShowLikely;
    }
}
