using AVAERD.Model;

namespace AVAERD.Diagram;

/// <summary>
/// What a relationship line means, in words: shown when the pointer rests on a line, and as the line's
/// <c>&lt;title&gt;</c> in the SVG export. <see cref="Columns"/> pairs each child column with the parent column it names.
/// </summary>
public sealed record LinkTip(string Heading, IReadOnlyList<string> Columns, string Kind, string Cardinality, string? Warning)
{
    public static LinkTip For(Schema s, Relationship r)
    {
        var child = s.Find(r.FromTable);
        var parent = s.Find(r.ToTable);
        var from = child != null ? Metrics.TitleText(child).Replace("  (view)", "") : r.FromTable;
        var to = parent != null ? Metrics.TitleText(parent).Replace("  (view)", "") : r.ToTable;

        var columns = r.FromColumns.Select((c, i) => $"{from}.{c}  →  {to}.{(i < r.ToColumns.Count ? r.ToColumns[i] : "?")}").ToList();

        var kind = r.Inferred
            ? "Implied: not declared in the database, matched from column names"
            : string.IsNullOrWhiteSpace(r.Name) ? "Foreign key declared in the database" : $"Foreign key {r.Name}, declared in the database";

        var keys = string.Join(", ", r.FromColumns);
        var cardinality = (s.IsOneToOne(r) ? $"One-to-one: each {to} row has at most one {from} row" : $"Many-to-one: each {to} row can have many {from} rows")
                          + (s.IsOptional(r) ? $"; {keys} may be empty" : $"; {keys} is required");

        // Implied keys are only guesses from names: say when the two ends' types don't agree.
        string? warning = null;
        if (r.Inferred && child != null && parent != null)
        {
            var differ = r.FromColumns.Zip(r.ToColumns)
                .Select(p => (Child: child.Column(p.First)?.Type ?? "", Parent: parent.Column(p.Second)?.Type ?? ""))
                .Where(p => p.Child.Length > 0 && p.Parent.Length > 0 && !p.Child.Equals(p.Parent, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (differ.Count > 0)
                warning = "Types differ: " + string.Join(", ", differ.Select(p => $"{p.Child} vs {p.Parent}"));
        }

        return new LinkTip($"{from}  →  {to}", columns, kind, cardinality, warning);
    }

    /// <summary>The tip as plain lines of text.</summary>
    public override string ToString() =>
        string.Join("\n", new[] { Heading }.Concat(Columns).Append(Kind).Append(Cardinality).Concat(Warning != null ? [Warning] : []));
}
