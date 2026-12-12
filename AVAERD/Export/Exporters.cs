using System.Globalization;
using System.Security;
using System.Text;
using AVAERD.Diagram;
using AVAERD.Model;

namespace AVAERD.Export;

/// <summary>The diagram as an SVG file: the same <see cref="Scene"/> the window draws, as vector shapes.</summary>
public static class SvgExport
{
    public static string Write(ErdDiagram d, double margin = 24)
    {
        var scene = Scene.Build(d);
        var b = scene.Bounds;
        var ox = margin - b.X;
        var oy = margin - b.Y;
        var w = b.W + 2 * margin;
        var h = b.H + 2 * margin;
        var sb = new StringBuilder();
        sb.Append(Inv($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w:0}\" height=\"{h:0}\" viewBox=\"0 0 {w:0} {h:0}\">\n"));
        sb.Append($"<title>{Esc(d.Schema.Source.Length > 0 ? d.Schema.Source : "Entity relationship diagram")}</title>\n");
        sb.Append(Inv($"<rect width=\"{w:0}\" height=\"{h:0}\" fill=\"{Scene.Paper}\"/>\n"));
        sb.Append($"<g font-family=\"{Esc(Metrics.FontFamily)}\" transform=\"translate({N(ox)} {N(oy)})\">\n");
        foreach (var g in scene.Groups)
        {
            sb.Append($"<g data-key=\"{Esc(g.Key)}\">");
            if (g.Title != null) sb.Append($"<title>{Esc(g.Title)}</title>");
            foreach (var p in g.Prims) sb.Append(Prim(p));
            sb.Append("</g>\n");
        }
        sb.Append("</g>\n</svg>\n");
        return sb.ToString();
    }

    private static string Prim(Prim p) => p switch
    {
        RectPrim r => $"<rect x=\"{N(r.Box.X)}\" y=\"{N(r.Box.Y)}\" width=\"{N(r.Box.W)}\" height=\"{N(r.Box.H)}\"" +
                      (r.Radius > 0 ? $" rx=\"{N(r.Radius)}\"" : "") +
                      $" fill=\"{r.Fill ?? "none"}\"" +
                      (r.Stroke != null ? $" stroke=\"{r.Stroke}\" stroke-width=\"{N(r.StrokeWidth)}\"" : "") + "/>",
        TextPrim t => $"<text x=\"{N(t.X)}\" y=\"{N(t.Y)}\" font-size=\"{N(t.Size)}\" fill=\"{t.Color}\"" +
                      (t.Bold ? " font-weight=\"bold\"" : "") + (t.Italic ? " font-style=\"italic\"" : "") +
                      (t.Anchor != "start" ? $" text-anchor=\"{t.Anchor}\"" : "") + $">{Esc(t.Text)}</text>",
        LinePrim l => $"<polyline points=\"{string.Join(' ', l.Points.Select(q => $"{N(q.X)},{N(q.Y)}"))}\" fill=\"none\" stroke=\"{l.Stroke}\" stroke-width=\"{N(l.Width)}\"" +
                      (l.Dashed ? " stroke-dasharray=\"6 4\"" : "") + " stroke-linejoin=\"round\"/>",
        CirclePrim c => $"<circle cx=\"{N(c.Center.X)}\" cy=\"{N(c.Center.Y)}\" r=\"{N(c.R)}\" fill=\"{c.Fill}\" stroke=\"{c.Stroke}\" stroke-width=\"{N(c.Width)}\"/>",
        _ => ""
    };

    private static string N(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
    internal static string Esc(string s) => SecurityElement.Escape(s) ?? "";
}

/// <summary>
/// The diagram as a Mermaid <c>erDiagram</c>, which GitHub, GitLab, Azure DevOps and many wikis draw from text.
/// Only the visible tables and relationships are written.
/// </summary>
public static class MermaidExport
{
    public static string Write(ErdDiagram d)
    {
        var sb = new StringBuilder("erDiagram\n");
        foreach (var t in d.VisibleTables)
        {
            sb.Append($"    {Id(t)} {{\n");
            var fks = d.Schema.ForeignKeyColumns(t.FullName, d.ShowLikely);
            var marks = d.KeyMarks(t);
            foreach (var c in t.Columns)
            {
                var keys = new List<string>();
                if (c.PrimaryKey) keys.Add("PK");
                if (fks.Contains(c.Name)) keys.Add("FK");
                if (marks.TryGetValue(c.Name, out var m) && m.Mark == "UK") keys.Add("UK");
                var type = Word(c.Type.Length > 0 ? c.Type : "any");
                // Mermaid allows one quoted comment per attribute: the description if there is one, else "not null".
                var comment = c.Description is { Length: > 0 } about ? (c.Nullable ? "" : "not null; ") + about : c.Nullable ? null : "not null";
                sb.Append($"        {type} {Word(c.Name)}{(keys.Count > 0 ? " " + string.Join(", ", keys) : "")}{(comment != null ? $" \"{comment.Replace("\"", "'").ReplaceLineEndings(" ")}\"" : "")}\n");
            }
            sb.Append("    }\n");
        }
        foreach (var r in d.VisibleRelationships)
        {
            var parent = d.Schema.IsOptional(r) ? "|o" : "||";
            var child = d.Schema.IsOneToOne(r) ? "o|" : "o{";
            var line = r.Inferred ? ".." : "--";
            var label = r.Inferred ? "implied " + string.Join(", ", r.FromColumns) : string.Join(", ", r.FromColumns);
            sb.Append($"    {Id(d.Schema.Find(r.ToTable)!)} {parent}{line}{child} {Id(d.Schema.Find(r.FromTable)!)} : \"{label.Replace("\"", "'")}\"\n");
        }
        return sb.ToString();
    }

    private static string Id(Table t) => Word(t.Schema is "main" or "dbo" or "public" ? t.Name : $"{t.Schema}_{t.Name}");

    /// <summary>Mermaid names are letters, digits, hyphens and underscores.</summary>
    private static string Word(string s)
    {
        var w = System.Text.RegularExpressions.Regex.Replace(new string(s.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray()), "_{2,}", "_").Trim('_');
        return w.Length == 0 ? "_" : char.IsDigit(w[0]) ? "_" + w : w;
    }
}

/// <summary>A data dictionary in Markdown: every visible table's columns, keys and what refers to it.</summary>
public static class MarkdownExport
{
    public static string Write(ErdDiagram d)
    {
        var s = d.Schema;
        var tables = d.VisibleTables.ToList();
        var sb = new StringBuilder();
        sb.Append($"# Data dictionary: {s.Source}\n\n");
        sb.Append($"{s.Engine}, read {s.ReadAt.ToLocalTime():yyyy-MM-dd HH:mm}. {Plural(tables.Count(t => !t.IsView), "table")}, {Plural(tables.Count(t => t.IsView), "view")}, ");
        sb.Append(Plural(s.Relationships.Count(r => !r.Inferred), "foreign key"));
        var implied = s.Relationships.Count(r => r.Inferred);
        sb.Append(implied > 0 ? $" and {Plural(implied, "implied relationship")} that the database doesn't declare.\n\n" : ".\n\n");

        sb.Append("## Contents\n\n");
        foreach (var t in tables) sb.Append($"- [{t.FullName}](#{Anchor(t.FullName)}){(t.IsView ? " (view)" : "")}\n");
        sb.Append('\n');

        foreach (var t in tables)
        {
            sb.Append($"## {t.FullName}\n\n");
            if (t.Description is { Length: > 0 } about) sb.Append($"{about.ReplaceLineEndings(" ")}\n\n");
            if (t.IsView) sb.Append("A view.\n\n");
            else if (!t.Columns.Any(c => c.PrimaryKey)) sb.Append("**No primary key.**\n\n");
            if (t.RowCount is { } rows) sb.Append($"About {rows.ToString("N0", CultureInfo.InvariantCulture)} rows.\n\n");
            var described = t.Columns.Any(c => c.Description is { Length: > 0 });
            sb.Append(described
                ? "| Column | Type | Null | Key | References | Description |\n|---|---|---|---|---|---|\n"
                : "| Column | Type | Null | Key | References |\n|---|---|---|---|---|\n");
            var outgoing = s.Relationships.Where(r => r.FromTable.Equals(t.FullName, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var c in t.Columns)
            {
                var refs = outgoing.Where(r => r.FromColumns.Contains(c.Name, StringComparer.OrdinalIgnoreCase))
                    .Select(r => $"{r.ToTable}.{r.ToColumns[r.FromColumns.FindIndex(x => x.Equals(c.Name, StringComparison.OrdinalIgnoreCase))]}{(r.Inferred ? " (implied)" : "")}");
                var key = string.Join(", ", new[] { c.PrimaryKey ? "PK" : "", outgoing.Any(r => r.FromColumns.Contains(c.Name, StringComparer.OrdinalIgnoreCase)) ? "FK" : "" }.Where(k => k.Length > 0));
                sb.Append($"| {Cell(c.Name)} | {Cell(c.Type)} | {(c.Nullable ? "yes" : "no")} | {key} | {Cell(string.Join("; ", refs))} |" +
                          (described ? $" {Cell((c.Description ?? "").ReplaceLineEndings(" "))} |" : "") + "\n");
            }
            var unique = t.UniqueKeys.Where(k => !k.All(c => t.Column(c)?.PrimaryKey == true)).ToList();
            if (unique.Count > 0) sb.Append($"\nUnique: {string.Join("; ", unique.Select(k => string.Join(", ", k)))}.\n");
            if (t.Indexes is { Count: > 0 } indexes)
                sb.Append($"\nIndexes: {string.Join("; ", indexes.Select(i => $"{i.Name} ({string.Join(", ", i.Columns)}){(i.Primary ? " primary key" : i.Unique ? " unique" : "")}{(i.Partial ? " partial" : "")}"))}.\n");
            var incoming = s.Relationships.Where(r => r.ToTable.Equals(t.FullName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (incoming.Count > 0)
                sb.Append($"\nReferred to by: {string.Join("; ", incoming.Select(r => $"{r.FromTable} ({string.Join(", ", r.FromColumns)}){(r.Inferred ? " (implied)" : "")}"))}.\n");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static string Cell(string s) => s.Replace("|", "\\|");

    private static string Anchor(string s) => new string(s.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());

    private static string Plural(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";
}
