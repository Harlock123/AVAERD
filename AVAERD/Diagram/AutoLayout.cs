using AVAERD.Model;

namespace AVAERD.Diagram;

/// <summary>
/// Places every visible table so relationships read left to right: the tables that are referred to (lookups,
/// parents) on the left, the ones that refer to them to their right. Tables that join are laid out as a group in
/// columns (a simplified Sugiyama layout: layers by longest path, then ordered to keep lines short); groups are
/// packed in rows, biggest first, and tables with no relationships go in a grid at the end.
/// </summary>
public static class AutoLayout
{
    public static void Arrange(ErdDiagram d)
    {
        var tables = d.VisibleTables.ToList();
        var cmp = StringComparer.OrdinalIgnoreCase;
        // Implied relationships count whether they're shown or not, so switching them on doesn't need a new layout.
        var edges = d.Schema.Relationships
            .Where(r => d.IsVisible(r.FromTable) && d.IsVisible(r.ToTable) && !cmp.Equals(r.FromTable, r.ToTable)).ToList();
        var neighbours = tables.ToDictionary(t => t.FullName, _ => new HashSet<string>(cmp), cmp);
        foreach (var r in edges)
        {
            neighbours[r.FromTable].Add(r.ToTable);
            neighbours[r.ToTable].Add(r.FromTable);
        }

        // Connected groups, largest first; tables on their own are kept apart.
        var groups = new List<List<Table>>();
        var loners = new List<Table>();
        var seen = new HashSet<string>(cmp);
        foreach (var t in tables)
        {
            if (!seen.Add(t.FullName)) continue;
            var group = new List<Table>();
            var stack = new Stack<string>([t.FullName]);
            while (stack.Count > 0)
            {
                var at = stack.Pop();
                group.Add(d.Schema.Find(at)!);
                foreach (var n in neighbours[at])
                    if (seen.Add(n)) stack.Push(n);
            }
            if (group.Count == 1) loners.Add(group[0]);
            else groups.Add(group);
        }
        groups.Sort((a, b) => b.Count.CompareTo(a.Count));

        var blocks = groups.Select(g => LayOutGroup(d, g, edges)).ToList();
        if (loners.Count > 0) blocks.Add(Grid(d, loners));
        Pack(d, blocks);
    }

    /// <summary>A group's positions relative to its own top-left corner, and its size.</summary>
    private sealed record Block(Dictionary<string, Pt> At, double W, double H);

    private static Block LayOutGroup(ErdDiagram d, List<Table> group, List<Relationship> allEdges)
    {
        var cmp = StringComparer.OrdinalIgnoreCase;
        var names = group.Select(t => t.FullName).ToHashSet(cmp);
        var edges = allEdges.Where(r => names.Contains(r.FromTable)).ToList();
        var parents = names.ToDictionary(n => n, _ => new List<string>(), cmp);
        foreach (var r in edges) parents[r.FromTable].Add(r.ToTable);

        // Layer: one more than the deepest parent, so every parent is left of its children. A cycle's back edge is ignored.
        var layer = new Dictionary<string, int>(cmp);
        var onPath = new HashSet<string>(cmp);
        int Layer(string t)
        {
            if (layer.TryGetValue(t, out var l)) return l;
            if (!onPath.Add(t)) return -1;
            var deepest = parents[t].Select(Layer).DefaultIfEmpty(-1).Max();
            onPath.Remove(t);
            return layer[t] = deepest + 1;
        }
        foreach (var n in names.Order(cmp)) Layer(n);

        var columns = layer.GroupBy(p => p.Value).OrderBy(g => g.Key).Select(g => g.Select(p => p.Key).Order(cmp).ToList()).ToList();

        // Order each column by the mean position of its neighbours in the others, a few sweeps each way.
        var links = names.ToDictionary(n => n, _ => new List<string>(), cmp);
        foreach (var r in edges)
        {
            links[r.FromTable].Add(r.ToTable);
            links[r.ToTable].Add(r.FromTable);
        }
        var rank = new Dictionary<string, double>(cmp);
        void Rank()
        {
            foreach (var col in columns)
                for (var i = 0; i < col.Count; i++) rank[col[i]] = col.Count == 1 ? 0.5 : (double)i / (col.Count - 1);
        }
        Rank();
        for (var sweep = 0; sweep < 6; sweep++)
        {
            var order = sweep % 2 == 0 ? columns : Enumerable.Reverse(columns);
            foreach (var col in order)
            {
                var keyed = col.Select((t, i) => (t, key: links[t].Count == 0 ? rank[t] : links[t].Average(n => rank[n]), i)).ToList();
                col.Clear();
                col.AddRange(keyed.OrderBy(k => k.key).ThenBy(k => k.i).Select(k => k.t));
                Rank();
            }
        }

        var size = names.ToDictionary(n => n, n => Metrics.Size(d, d.Schema.Find(n)!), cmp);
        columns = Wrap(columns, size);

        // Place: columns left to right; in each, boxes top to bottom near their neighbours' middle, never overlapping.
        var at = new Dictionary<string, Pt>(cmp);
        var x = 0.0;
        var heights = columns.Select(c => c.Sum(t => size[t].H) + (c.Count - 1) * Metrics.RowGap).ToList();
        var tallest = heights.Max();
        for (var ci = 0; ci < columns.Count; ci++)
        {
            var col = columns[ci];
            var y = (tallest - heights[ci]) / 2;
            foreach (var t in col)
            {
                at[t] = new Pt(x, y);
                y += size[t].H + Metrics.RowGap;
            }
            x += col.Max(t => size[t].W) + Metrics.ColumnGap;
        }
        // Then pull each box towards the middle of the neighbours already placed, keeping the column's order.
        for (var pass = 0; pass < 2; pass++)
            foreach (var col in columns)
            {
                var floor = double.MinValue;
                var wanted = col.Select(t =>
                {
                    var placed = links[t].Where(n => at.ContainsKey(n)).ToList();
                    return placed.Count == 0 ? at[t].Y : placed.Average(n => at[n].Y + size[n].H / 2) - size[t].H / 2;
                }).ToList();
                for (var i = 0; i < col.Count; i++)
                {
                    var y = Math.Max(Math.Max(0, wanted[i]), floor);
                    at[col[i]] = at[col[i]] with { Y = y };
                    floor = y + size[col[i]].H + Metrics.RowGap;
                }
            }

        var top = at.Values.Min(p => p.Y);
        foreach (var k in at.Keys.ToList()) at[k] = at[k] with { Y = at[k].Y - top };
        var w = at.Max(p => p.Value.X + size[p.Key].W);
        var h = at.Max(p => p.Value.Y + size[p.Key].H);
        return new Block(at, w, h);
    }

    /// <summary>
    /// Splits any layer taller than a wide-screen page for the group's area into several columns side by side, in
    /// order, so fifty tables that all refer to one parent make a block of columns rather than one long strip.
    /// Parents stay left of their children: a layer's columns are all right of the layer before.
    /// </summary>
    private static List<List<string>> Wrap(List<List<string>> layers, Dictionary<string, (double W, double H)> size)
    {
        double Height(IEnumerable<string> col) => col.Sum(t => size[t].H + Metrics.RowGap) - Metrics.RowGap;
        var area = size.Values.Sum(s => (s.W + Metrics.ColumnGap) * (s.H + Metrics.RowGap));
        var limit = Math.Max(size.Values.Max(s => s.H), Math.Sqrt(area * 9 / 16));
        var result = new List<List<string>>();
        foreach (var layer in layers)
        {
            var total = Height(layer);
            var parts = (int)Math.Ceiling(total / limit);
            if (parts <= 1)
            {
                result.Add(layer);
                continue;
            }
            // Even columns: fill each to about its share of the layer's height.
            var share = total / parts;
            var current = new List<string>();
            foreach (var t in layer)
            {
                if (current.Count > 0 && Height(current) + Metrics.RowGap + size[t].H / 2 > share && result.Count(c => layer.Contains(c[0])) < parts - 1)
                {
                    result.Add(current);
                    current = [];
                }
                current.Add(t);
            }
            result.Add(current);
        }
        return result;
    }

    /// <summary>Tables with no relationships, in a grid of rows wider than it is tall.</summary>
    private static Block Grid(ErdDiagram d, List<Table> tables)
    {
        var at = new Dictionary<string, Pt>(StringComparer.OrdinalIgnoreCase);
        // Boxes are taller than they are wide, so about twice as many across as down makes a wide-screen grid.
        var perRow = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(tables.Count * 2.5)));
        double x = 0, y = 0, rowH = 0, w = 0;
        for (var i = 0; i < tables.Count; i++)
        {
            if (i > 0 && i % perRow == 0)
            {
                x = 0;
                y += rowH + Metrics.RowGap;
                rowH = 0;
            }
            var (tw, th) = Metrics.Size(d, tables[i]);
            at[tables[i].FullName] = new Pt(x, y);
            x += tw + Metrics.RowGap;
            w = Math.Max(w, x - Metrics.RowGap);
            rowH = Math.Max(rowH, th);
        }
        return new Block(at, w, y + rowH);
    }

    /// <summary>Puts the blocks in rows no wider than the widest block or a wide-screen page for their area.</summary>
    private static void Pack(ErdDiagram d, List<Block> blocks)
    {
        if (blocks.Count == 0) return;
        var area = blocks.Sum(b => (b.W + Metrics.ColumnGap) * (b.H + Metrics.ColumnGap));
        var limit = Math.Max(blocks.Max(b => b.W), Math.Sqrt(area * 16 / 9));
        double x = 0, y = 0, rowH = 0;
        foreach (var b in blocks)
        {
            if (x > 0 && x + b.W > limit)
            {
                x = 0;
                y += rowH + Metrics.ColumnGap;
                rowH = 0;
            }
            foreach (var (name, p) in b.At) d.Positions[name] = new Pt(Math.Round(x + p.X), Math.Round(y + p.Y));
            x += b.W + Metrics.ColumnGap;
            rowH = Math.Max(rowH, b.H);
        }
    }
}
