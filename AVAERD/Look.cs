using Avalonia.Media;

namespace AVAERD;

/// <summary>
/// The colours and fonts the window is drawn in. The brushes are changed in place when the theme changes
/// (<see cref="AppTheme.Apply"/>), so everything drawn with them follows; they start in the AVA apps' dark look. Copied from AVASyntheticPatients: change both.
/// </summary>
internal static class Look
{
    public static readonly SolidColorBrush Window = new();
    public static readonly SolidColorBrush Bar = new();
    public static readonly SolidColorBrush Border = new();
    public static readonly SolidColorBrush Heading = new();
    public static readonly SolidColorBrush Text = new();
    public static readonly SolidColorBrush Dim = new();
    public static readonly SolidColorBrush Accent = new();
    public static readonly SolidColorBrush Value = new();
    public static readonly SolidColorBrush Separator = new();
    public static readonly SolidColorBrush Highlight = new();
    public static readonly SolidColorBrush HighlightText = new();
    public static readonly SolidColorBrush Error = new();
    public static readonly SolidColorBrush Warning = new();
    public static readonly SolidColorBrush Sheet = new();
    public static readonly SolidColorBrush Link = new();
    public static readonly SolidColorBrush Server = new();
    public static readonly SolidColorBrush Good = new();
    public static readonly SolidColorBrush Band = new();
    public static readonly SolidColorBrush Card = new();

    /// <summary>A fixed-width face, with fallbacks on every platform.</summary>
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Courier New, monospace");

    public const double FontSize = 13;
    public const double SmallestFont = 8;
    public const double BiggestFont = 28;

    static Look() => Use(Palette.Dark);

    /// <summary>Recolours every brush from a palette.</summary>
    public static void Use(Palette p)
    {
        Window.Color = p.Window;
        Bar.Color = p.Bar;
        Border.Color = p.Border;
        Heading.Color = p.Heading;
        Text.Color = p.Text;
        Dim.Color = p.Dim;
        Accent.Color = p.Accent;
        Value.Color = p.Value;
        Separator.Color = p.Separator;
        Highlight.Color = p.Highlight;
        HighlightText.Color = p.HighlightText;
        Error.Color = p.Error;
        Warning.Color = p.Warning;
        Sheet.Color = p.Sheet;
        Link.Color = p.Link;
        Server.Color = p.Server;
        Good.Color = p.Good;
        Band.Color = p.Band;
        Card.Color = p.Card;
    }
}
