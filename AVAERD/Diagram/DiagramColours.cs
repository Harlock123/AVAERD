using Avalonia.Media;

namespace AVAERD.Diagram;

/// <summary>
/// The colours a diagram is drawn in, as "#rrggbb". <see cref="Print"/> is the white-paper look that SVG and PNG
/// exports always use; the window draws in <see cref="From"/> the theme's palette, so a dark theme gets a dark
/// diagram. Header colours (one per schema) and implied lines' colour are the same in every theme.
/// </summary>
public sealed record DiagramColours(
    string Canvas, string Grid, string Paper, string Shadow, string RowStripe, string BoxStroke,
    string Ink, string Faint, string Line, string Selected, string Related, string PkMark, string FkMark, string ViewHeader)
{
    public static readonly DiagramColours Print = new(
        Canvas: "#f3f4f6", Grid: "#e5e7eb", Paper: "#ffffff", Shadow: "#e4e7eb", RowStripe: "#f5f7fa", BoxStroke: "#9aa5b1",
        Ink: "#1f2933", Faint: "#7b8794", Line: "#52606d", Selected: "#e8590c", Related: "#f08c00",
        PkMark: "#b7791f", FkMark: "#2f6db5", ViewHeader: "#616e7c");

    /// <summary>A theme's diagram: boxes in its card colour on its window colour, lines between its text and dim colours.</summary>
    public static DiagramColours From(Palette p) => new(
        Canvas: Hex(p.Window),
        Grid: Hex(Palette.Mix(p.Window, p.Dim, p.IsDark ? 0.12 : 0.15)),
        Paper: Hex(p.Card),
        Shadow: Hex(Palette.Mix(p.Window, Colors.Black, p.IsDark ? 0.35 : 0.08)),
        RowStripe: Hex(Palette.Mix(p.Card, p.Text, p.IsDark ? 0.05 : 0.035)),
        BoxStroke: Hex(p.Border),
        Ink: Hex(p.Text),
        Faint: Hex(p.Dim),
        Line: Hex(Palette.Mix(p.Dim, p.Text, 0.3)),
        Selected: Hex(p.Warning),
        Related: Hex(Palette.Mix(p.Warning, p.Card, 0.3)),
        PkMark: Hex(p.Value),
        FkMark: Hex(p.Link),
        ViewHeader: Hex(Palette.Mix(p.Dim, Colors.Black, 0.25)));

    private static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}
