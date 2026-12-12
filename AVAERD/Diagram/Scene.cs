using AVAERD.Model;

namespace AVAERD.Diagram;

/// <summary>A shape to draw, in diagram units. Colours are "#rrggbb".</summary>
public abstract record Prim;

public sealed record RectPrim(Box Box, string? Fill, string? Stroke, double StrokeWidth = 1, double Radius = 0) : Prim;

/// <summary>Text with its baseline at <see cref="Y"/>; <see cref="Anchor"/> is "start", "middle" or "end".</summary>
public sealed record TextPrim(double X, double Y, string Text, string Color, double Size = Metrics.FontSize, bool Bold = false, string Anchor = "start", bool Italic = false) : Prim;

public sealed record LinePrim(IReadOnlyList<Pt> Points, string Stroke, double Width = 1.4, bool Dashed = false) : Prim;

public sealed record CirclePrim(Pt Center, double R, string Stroke, string Fill, double Width = 1.4) : Prim;

/// <summary>The shapes of one table or one relationship, with their bounds for culling and hit-testing.</summary>
public sealed record SceneGroup(string Key, Box Bounds, IReadOnlyList<Prim> Prims)
{
    /// <summary>What the group is, in words (a relationship's <see cref="LinkTip"/>); the SVG export's &lt;title&gt;.</summary>
    public string? Title { get; init; }
}

/// <summary>
/// The diagram as shapes: one group per relationship (drawn first, under the boxes), then one per table. The
/// window, the SVG export and the PNG export all draw this, so they look the same.
/// </summary>
public sealed class Scene
{
    public List<SceneGroup> Groups { get; } = [];
    public Box Bounds { get; private set; }

    /// <summary>Each relationship line's path, for finding the line under the pointer.</summary>
    public List<(Relationship Rel, IReadOnlyList<Pt> Path)> Links { get; } = [];

    public const string Paper = "#ffffff";
    /// <summary>Implied relationships (not declared, found from column names) and their FK marks.</summary>
    public const string LikelyLine = "#0b9e75";

    /// <summary>Header colours, one per schema in turn.</summary>
    private static readonly string[] SchemaColours = ["#2f6db5", "#2b8a3e", "#7048e8", "#c2255c", "#0c8599", "#e67700", "#5c7cfa", "#862e9c"];

    /// <summary>The shapes for a diagram, in <paramref name="colours"/> (the print look if not given).</summary>
    /// <remarks><paramref name="hover"/> is the line under the pointer, drawn lit up like a selected table's.</remarks>
    public static Scene Build(ErdDiagram d, string? selected = null, DiagramColours? colours = null, Relationship? hover = null)
    {
        var k = colours ?? DiagramColours.Print;
        var scene = new Scene();
        var cmp = StringComparer.OrdinalIgnoreCase;
        var schemas = d.Schema.Tables.Select(t => t.Schema).Distinct(cmp).Order(cmp).ToList();
        var related = selected == null
            ? new HashSet<string>(cmp)
            : d.Schema.RelationshipsOf(selected).SelectMany(r => new[] { r.FromTable, r.ToTable }).ToHashSet(cmp);

        var routes = Router.Route(d);
        foreach (var (r, path) in routes)
        {
            var hot = ReferenceEquals(r, hover) || selected != null && (cmp.Equals(r.FromTable, selected) || cmp.Equals(r.ToTable, selected));
            // Implied lines keep their own colour when lit up, so they still stand apart from declared ones.
            var colour = r.Inferred ? d.ImpliedColour : hot ? k.Selected : k.Line;
            var width = hot ? (r.Inferred ? 2.6 : 2.2) : r.Inferred ? 1.8 : 1.4;
            var prims = new List<Prim> { new LinePrim(path, colour, width, r.Inferred) };
            prims.AddRange(Ends(path, d.Schema.IsOneToOne(r), d.Schema.IsOptional(r), colour, width, k.Paper));
            scene.Groups.Add(new SceneGroup("rel:" + r.Name + ":" + r.FromTable, Box.Union(path.Select(p => new Box(p.X, p.Y, 0, 0))).Inflate(12), prims)
            {
                Title = LinkTip.For(d.Schema, r).ToString()
            });
            scene.Links.Add((r, path));
        }

        foreach (var t in d.VisibleTables)
        {
            var box = d.BoxOf(t);
            var isSelected = cmp.Equals(t.FullName, selected);
            var header = t.IsView ? k.ViewHeader : SchemaColours[Math.Max(0, schemas.FindIndex(s => cmp.Equals(s, t.Schema))) % SchemaColours.Length];
            var prims = new List<Prim>
            {
                // A soft shadow, the box, its header band and a square-off under the header's rounded top.
                new RectPrim(box with { X = box.X + 2, Y = box.Y + 3 }, k.Shadow, null, 0, 6),
                new RectPrim(box, k.Paper, null, 0, 6),
                new RectPrim(box with { H = Metrics.HeaderHeight }, header, null, 0, 6),
                new RectPrim(new Box(box.X, box.Y + Metrics.HeaderHeight - 6, box.W, 6), header, null),
                new TextPrim(box.X + Metrics.PadX, box.Y + Metrics.HeaderHeight / 2 + 4.5, Metrics.TitleText(t), "#ffffff", Metrics.TitleSize, Bold: true, Italic: t.IsView),
            };
            if (d.ShowRowCounts && Metrics.RowsText(t) is { Length: > 0 } rows)
                prims.Add(new TextPrim(box.Right - Metrics.PadX, box.Y + Metrics.HeaderHeight / 2 + 4, rows, "#ffffff", Metrics.RowsSize, Anchor: "end", Italic: true));
            var columns = d.ShownColumns(t);
            var marks = d.KeyMarks(t);
            for (var i = 0; i < columns.Count; i++)
            {
                var c = columns[i];
                var top = box.Y + Metrics.HeaderHeight + i * Metrics.RowHeight;
                var baseline = top + Metrics.RowHeight / 2 + 4;
                if (i % 2 == 1) prims.Add(new RectPrim(new Box(box.X + 1, top, box.W - 2, Metrics.RowHeight), k.RowStripe, null));
                if (marks.TryGetValue(c.Name, out var mark))
                    prims.Add(new TextPrim(box.X + Metrics.PadX, baseline, mark.Mark,
                        mark.Kind switch { KeyKind.Primary => k.PkMark, KeyKind.Foreign => k.FkMark, _ => d.ImpliedColour }, 9.5, Bold: true));
                prims.Add(new TextPrim(box.X + Metrics.PadX + Metrics.KeyMarkWidth, baseline, c.Name, k.Ink, Metrics.FontSize, Bold: c.PrimaryKey, Italic: c.Nullable && !c.PrimaryKey));
                if (d.ShowTypes)
                    prims.Add(new TextPrim(box.Right - Metrics.PadX, baseline, c.Type, k.Faint, 11, Anchor: "end"));
            }
            prims.Add(new RectPrim(box, null, isSelected ? k.Selected : related.Contains(t.FullName) ? k.Related : k.BoxStroke, isSelected ? 2.5 : 1, 6));
            scene.Groups.Add(new SceneGroup("table:" + t.FullName, box.Inflate(4), prims));
        }

        scene.Bounds = Box.Union(scene.Groups.Select(g => g.Bounds));
        return scene;
    }

    /// <summary>
    /// The relationship whose line passes within <paramref name="tolerance"/> of a point (the nearest), or null.
    /// Lines under a table's box don't count: the box is drawn over them.
    /// </summary>
    public Relationship? LinkAt(double x, double y, double tolerance)
    {
        if (Groups.Any(g => g.Key.StartsWith("table:", StringComparison.Ordinal) && g.Bounds.Inflate(-4).Contains(x, y))) return null;
        Relationship? best = null;
        var nearest = tolerance;
        foreach (var (rel, path) in Links)
            for (var i = 0; i + 1 < path.Count; i++)
            {
                var d = Distance(x, y, path[i], path[i + 1]);
                if (d <= nearest)
                {
                    nearest = d;
                    best = rel;
                }
            }
        return best;
    }

    private static double Distance(double x, double y, Pt a, Pt b)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var len2 = dx * dx + dy * dy;
        var t = len2 < 1e-9 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / len2, 0, 1);
        var (px, py) = (a.X + t * dx - x, a.Y + t * dy - y);
        return Math.Sqrt(px * px + py * py);
    }

    /// <summary>
    /// Crow's-foot ends. The child (path start) end is "many" (a crow's foot) or, for a one-to-one key, "one" (a
    /// bar), always with a circle for "or none". The parent (path end) end is "exactly one" (two bars), or "zero or
    /// one" (a circle and a bar) when the child's key may be empty.
    /// </summary>
    private static IEnumerable<Prim> Ends(IReadOnlyList<Pt> path, bool oneToOne, bool optional, string colour, double width, string paper)
    {
        if (path.Count < 2) yield break;
        // Child end: path[0] is on the child's box edge; the line leaves along path[0] -> path[1].
        var (cx, cy) = Unit(path[0], path[1]);
        var c0 = path[0];
        if (oneToOne)
            yield return Bar(c0, cx, cy, 9, colour, width);
        else
        {
            var tip = new Pt(c0.X + cx * 11, c0.Y + cy * 11);
            yield return new LinePrim([new Pt(c0.X - cy * 6, c0.Y + cx * 6), tip, new Pt(c0.X + cy * 6, c0.Y - cx * 6)], colour, width);
            yield return new LinePrim([c0, tip], colour, width);
        }
        yield return new CirclePrim(new Pt(c0.X + cx * 17, c0.Y + cy * 17), 4, colour, paper, width);

        // Parent end.
        var (px, py) = Unit(path[^1], path[^2]);
        var p0 = path[^1];
        yield return Bar(p0, px, py, 8, colour, width);
        if (optional)
            yield return new CirclePrim(new Pt(p0.X + px * 16, p0.Y + py * 16), 4, colour, paper, width);
        else
            yield return Bar(p0, px, py, 13, colour, width);
    }

    private static LinePrim Bar(Pt at, double ux, double uy, double distance, string colour, double width)
    {
        var m = new Pt(at.X + ux * distance, at.Y + uy * distance);
        return new LinePrim([new Pt(m.X - uy * 6, m.Y + ux * 6), new Pt(m.X + uy * 6, m.Y - ux * 6)], colour, width);
    }

    private static (double, double) Unit(Pt from, Pt to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        return len < 1e-9 ? (1, 0) : (dx / len, dy / len);
    }
}

/// <summary>
/// Lines for relationships: from the child's key row to the parent's key row, square-cornered. Boxes side by
/// side join edge to facing edge through a vertical run between them; boxes that overlap horizontally (one above
/// the other, or a table referring to itself) go out and back on the right.
/// </summary>
public static class Router
{
    private const double Stub = 24;

    public static List<(Relationship Rel, IReadOnlyList<Pt> Path)> Route(ErdDiagram d)
    {
        var result = new List<(Relationship, IReadOnlyList<Pt>)>();
        var cmp = StringComparer.OrdinalIgnoreCase;
        // Lines into the same gap are spread out so they don't run on top of each other.
        var lanes = new Dictionary<long, int>();
        foreach (var r in d.VisibleRelationships.OrderBy(r => r.FromTable, cmp).ThenBy(r => r.Name, cmp))
        {
            var child = d.Schema.Find(r.FromTable)!;
            var parent = d.Schema.Find(r.ToTable)!;
            var cb = d.BoxOf(child);
            var pb = d.BoxOf(parent);
            var cy = Metrics.RowCenterY(d, child, cb, r.FromColumns.FirstOrDefault() ?? "");
            var py = Metrics.RowCenterY(d, parent, pb, r.ToColumns.FirstOrDefault() ?? "");
            List<Pt> path;
            if (!cmp.Equals(r.FromTable, r.ToTable) && (pb.X >= cb.Right + 2 * Stub || cb.X >= pb.Right + 2 * Stub))
            {
                var parentRight = pb.X >= cb.Right;
                var cx = parentRight ? cb.Right : cb.X;
                var px = parentRight ? pb.X : pb.Right;
                var lo = Math.Min(cx, px) + Stub;
                var hi = Math.Max(cx, px) - Stub;
                // The vertical run can go anywhere in the gap: try beside the child, beside the parent and in the
                // middle, and take the one whose path crosses the fewest other boxes (beside the child on a tie,
                // since a layout's column gaps are clear). Lines sharing a gap get lanes of their own.
                var others = d.VisibleTables.Where(t => t != child && t != parent).Select(d.BoxOf).ToList();
                var dir = parentRight ? 1 : -1;
                var candidates = new[] { cx + dir * Stub, px - dir * Stub, (cx + px) / 2 };
                var best = candidates
                    .Select((x, i) => (x, i, cost: Crossings(others, cx, cy, x, py, px)))
                    .OrderBy(c => c.cost).ThenBy(c => c.i).First();
                var gapKey = (long)Math.Round(best.x / 8);
                var lane = lanes.TryGetValue(gapKey, out var n) ? n : 0;
                lanes[gapKey] = lane + 1;
                var mid = best.i switch
                {
                    0 => best.x + dir * lane * 8,
                    1 => best.x - dir * lane * 8,
                    _ => best.x + Offset(lane) * 8
                };
                mid = Math.Clamp(mid, lo, Math.Max(lo, hi));
                path = Math.Abs(cy - py) < 0.5
                    ? [new Pt(cx, cy), new Pt(px, py)]
                    : [new Pt(cx, cy), new Pt(mid, cy), new Pt(mid, py), new Pt(px, py)];
                if (best.cost > 0 && Detour(others, cx, cy, px, py, dir, lanes, best.cost) is { } detour)
                {
                    lanes[gapKey] = lane; // The plain route's lane wasn't used.
                    path = detour;
                }
            }
            else
            {
                var key = (long)Math.Round(Math.Max(cb.Right, pb.Right)) * -1;
                var lane = lanes.TryGetValue(key, out var n) ? n : 0;
                lanes[key] = lane + 1;
                var x = Math.Max(cb.Right, pb.Right) + Stub + lane * 8;
                if (Math.Abs(cy - py) < 0.5) py += 6; // A key on the same row as the one it names (rare): keep the loop visible.
                path = [new Pt(cb.Right, cy), new Pt(x, cy), new Pt(x, py), new Pt(pb.Right, py)];
            }
            result.Add((r, path));
        }
        return result;
    }

    /// <summary>
    /// A five-segment route for a line whose plain route runs through other boxes, as when a parent's children fill
    /// several columns: out into the gap beside the child, along a clear channel between rows of boxes, and into
    /// the gap beside the parent. Null when no channel crosses fewer boxes than the plain route.
    /// </summary>
    private static List<Pt>? Detour(List<Box> others, double cx, double cy, double px, double py, int dir, Dictionary<long, int> lanes, int plainCost)
    {
        var x1 = cx + dir * Stub;
        var x2 = px - dir * Stub;
        var (left, right) = (Math.Min(x1, x2), Math.Max(x1, x2));
        var between = others.Where(b => b.Right > left && b.X < right).ToList();
        if (between.Count == 0) return null;
        // Channels: the middle of the gap above and below each box in the way, and above and below them all.
        var ys = between.SelectMany(b => new[] { b.Y - Metrics.RowGap / 2, b.Bottom + Metrics.RowGap / 2 })
            .Append(between.Min(b => b.Y) - Metrics.RowGap / 2).Append(between.Max(b => b.Bottom) + Metrics.RowGap / 2)
            .Distinct().ToList();
        var best = ys
            .Select(y => (y, cost: Crossings(others, [new(cx, cy), new(x1, cy), new(x1, y), new(x2, y), new(x2, py), new(px, py)])))
            .Where(c => c.cost < plainCost)
            .OrderBy(c => c.cost).ThenBy(c => Math.Abs(c.y - cy) + Math.Abs(c.y - py))
            .Select(c => (double?)c.y).FirstOrDefault();
        if (best is not { } channel) return null;

        // Lanes: lines that share a gap or a channel sit a few pixels apart (and bundle once the gap is full).
        double Lane(long key, double step)
        {
            var n = lanes.TryGetValue(key, out var used) ? used : 0;
            lanes[key] = n + 1;
            return Offset(n % 7) * step;
        }
        var lx1 = x1 + dir * Math.Abs(Lane((long)Math.Round(x1 / 8), 6));
        var lx2 = x2 - dir * Math.Abs(Lane((long)Math.Round(x2 / 8), 6));
        var ly = channel + Lane(1_000_000_000L + (long)Math.Round(channel / 8), 4);
        return [new(cx, cy), new(lx1, cy), new(lx1, ly), new(lx2, ly), new(lx2, py), new(px, py)];
    }

    /// <summary>How many boxes a three-segment path (across at y1, down at x, across at y2) runs through.</summary>
    private static int Crossings(List<Box> boxes, double x1, double y1, double x, double y2, double x2) =>
        Crossings(boxes, [new(x1, y1), new(x, y1), new(x, y2), new(x2, y2)]);

    /// <summary>How many boxes a square-cornered path runs through.</summary>
    private static int Crossings(List<Box> boxes, IReadOnlyList<Pt> path)
    {
        var count = 0;
        foreach (var b in boxes)
            for (var i = 0; i + 1 < path.Count; i++)
            {
                var (a, c) = (path[i], path[i + 1]);
                var hit = Math.Abs(a.Y - c.Y) < 0.01
                    ? a.Y > b.Y - 2 && a.Y < b.Bottom + 2 && Math.Max(a.X, c.X) > b.X && Math.Min(a.X, c.X) < b.Right
                    : a.X > b.X - 2 && a.X < b.Right + 2 && Math.Max(a.Y, c.Y) > b.Y && Math.Min(a.Y, c.Y) < b.Bottom;
                if (hit)
                {
                    count++;
                    break;
                }
            }
        return count;
    }

    // 0, +1, -1, +2, -2…
    private static int Offset(int lane) => lane == 0 ? 0 : lane % 2 == 1 ? (lane + 1) / 2 : -(lane / 2);
}
