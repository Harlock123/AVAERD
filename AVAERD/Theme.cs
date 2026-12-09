using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace AVAERD;

/// <summary>
/// A theme's colours: the window, its panels, text and the colours things are picked out in. Separators, the
/// highlight behind found text and the band behind a chosen row are mixed from the others unless given.
/// </summary>
public sealed record Palette(
    string Name, bool IsDark,
    Color Window, Color Bar, Color Sheet, Color Card, Color Border,
    Color Text, Color Dim, Color Heading,
    Color Accent, Color Value, Color Link, Color Server, Color Good, Color Warning, Color Error)
{
    private Color? _separator, _highlight, _highlightText, _band;

    public Color Separator { get => _separator ?? Mix(Dim, Window, 0.15); init => _separator = value; }
    public Color Highlight { get => _highlight ?? Mix(Value, Window, IsDark ? 0.68 : 0.72); init => _highlight = value; }
    public Color HighlightText { get => _highlightText ?? (IsDark ? Mix(Value, Colors.White, 0.6) : Text); init => _highlightText = value; }
    public Color Band { get => _band ?? Mix(Accent, Window, IsDark ? 0.8 : 0.85); init => _band = value; }

    /// <summary><paramref name="share"/> of the way from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public static Color Mix(Color a, Color b, double share) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * share), (byte)Math.Round(a.G + (b.G - a.G) * share), (byte)Math.Round(a.B + (b.B - a.B) * share));

    /// <summary>WCAG's contrast ratio between two colours: 1 (none) to 21 (black on white).</summary>
    public static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double C(byte v) => v / 255.0 is var s && s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            return 0.2126 * C(c.R) + 0.7152 * C(c.G) + 0.0722 * C(c.B);
        }
        var (x, y) = (L(a), L(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static Palette Make(string name, bool dark, params string[] c)
    {
        var k = c.Select(Color.Parse).ToArray();
        return new Palette(name, dark, k[0], k[1], k[2], k[3], k[4], k[5], k[6], k[7], k[8], k[9], k[10], k[11], k[12], k[13], k[14]);
    }

    //                                              Window     Bar        Sheet      Card       Border     Text       Dim        Heading    Accent     Value      Link       Server     Good       Warning    Error
    public static readonly Palette Dark = Make("Dark", true, "#14161B", "#1B1E25", "#101217", "#1A1D24", "#2D323D", "#DDE1E8", "#7D8594", "#8C93A1", "#7FD1C7", "#F2D18B", "#8DB8FF", "#C3A6FF", "#8FD694", "#F2B66D", "#FF7A7A")
        with { Separator = Color.Parse("#6E7686"), Highlight = Color.Parse("#5A4A12"), HighlightText = Color.Parse("#FFF3C4"), Band = Color.Parse("#1E3A34") };

    public static readonly Palette Light = Make("Light", false, "#F6F7F9", "#ECEEF2", "#FFFFFF", "#FFFFFF", "#CDD2DB", "#1D2330", "#5F6778", "#555C6A", "#0F7F74", "#8A5C00", "#1F5FBF", "#7A4FC9", "#2E7D32", "#B45309", "#C62828");

    /// <summary>Every palette, dark ones first (Dark and Light lead their groups).</summary>
    public static readonly IReadOnlyList<Palette> All =
    [
        Dark,
        Make("Nord", true, "#2E3440", "#3B4252", "#272C36", "#353C4A", "#4C566A", "#ECEFF4", "#9AA3B5", "#B0B9C9", "#88C0D0", "#EBCB8B", "#81A1C1", "#B48EAD", "#A3BE8C", "#D08770", "#E07A84"),
        Make("Dracula", true, "#282A36", "#21222C", "#1E1F29", "#2F3142", "#44475A", "#F8F8F2", "#959CC7", "#A5ABCF", "#8BE9FD", "#F1FA8C", "#BD93F9", "#FF79C6", "#50FA7B", "#FFB86C", "#FF5555"),
        Make("Solarized Dark", true, "#002B36", "#073642", "#00212B", "#06323D", "#1F4E5A", "#C4CFCF", "#7D9399", "#93A1A1", "#2AA198", "#B58900", "#3B98DE", "#8B8FD9", "#859900", "#E0652E", "#E55B58"),
        Make("Monokai", true, "#272822", "#1E1F1C", "#1B1C18", "#31322B", "#49483E", "#F8F8F2", "#A0A08C", "#B4B49E", "#66D9EF", "#E6DB74", "#7FB2F0", "#AE81FF", "#A6E22E", "#FD971F", "#F92672"),
        Make("Gruvbox Dark", true, "#282828", "#32302F", "#1D2021", "#3C3836", "#504945", "#EBDBB2", "#A89984", "#BDAE93", "#8EC07C", "#FABD2F", "#83A598", "#D3869B", "#B8BB26", "#FE8019", "#FB4934"),
        Make("One Dark", true, "#282C34", "#21252B", "#1E2127", "#2C313A", "#3E4451", "#C8CDD5", "#8A909A", "#9DA5B4", "#56B6C2", "#E5C07B", "#61AFEF", "#C678DD", "#98C379", "#D19A66", "#E06C75"),
        Make("Tokyo Night", true, "#1A1B26", "#16161E", "#13131A", "#1F2335", "#292E42", "#C0CAF5", "#7F87B0", "#9AA5CE", "#7DCFFF", "#E0AF68", "#7AA2F7", "#BB9AF7", "#9ECE6A", "#FF9E64", "#F7768E"),
        Make("Catppuccin Mocha", true, "#1E1E2E", "#181825", "#11111B", "#252536", "#45475A", "#CDD6F4", "#9399B2", "#A6ADC8", "#94E2D5", "#F9E2AF", "#89B4FA", "#CBA6F7", "#A6E3A1", "#FAB387", "#F38BA8"),
        Make("High Contrast Dark", true, "#000000", "#0A0A0A", "#000000", "#101010", "#9A9A9A", "#FFFFFF", "#D6D6D6", "#FFFFFF", "#00FFFF", "#FFFF00", "#7CC0FF", "#FF8CFF", "#4CFF4C", "#FFB000", "#FF6B6B")
            with { Highlight = Color.Parse("#5C5C00"), HighlightText = Colors.White, Band = Color.Parse("#003A3A") },
        Light,
        Make("Solarized Light", false, "#FDF6E3", "#EEE8D5", "#FFFBEF", "#FFFCF3", "#D6CFB8", "#2F3D42", "#5D6E73", "#4E6268", "#1B7D76", "#7D5F00", "#1C68A6", "#5257A8", "#5A6B00", "#A63A0C", "#BE2A27"),
        Make("Gruvbox Light", false, "#FBF1C7", "#F2E5BC", "#F9F5D7", "#FDF7DC", "#D5C4A1", "#3C3836", "#6C6058", "#5E5650", "#3D7352", "#8F5D0A", "#076678", "#8F3F71", "#5F5B0A", "#A33603", "#9D0006"),
        Make("Catppuccin Latte", false, "#EFF1F5", "#E6E9EF", "#FFFFFF", "#F8F9FB", "#CCD0DA", "#3A3D54", "#5E6178", "#5C5F77", "#137C80", "#8A5E04", "#1E5FE0", "#7A2FD6", "#2E7A1E", "#B34A08", "#C80E36"),
        Make("Sepia", false, "#F4ECD8", "#EADFC6", "#FBF5E6", "#FBF6EA", "#D2C3A0", "#3E3222", "#685A45", "#5B4D38", "#2D6E66", "#7E5300", "#2B5C8A", "#6B4A8A", "#4C6B1F", "#9A4419", "#A52A2A"),
        Make("High Contrast Light", false, "#FFFFFF", "#F0F0F0", "#FFFFFF", "#FFFFFF", "#5A5A5A", "#000000", "#2E2E2E", "#000000", "#005A7A", "#5E4500", "#0037A6", "#5B1A9E", "#145A14", "#843800", "#A80000")
            with { Highlight = Color.Parse("#FFE76A"), HighlightText = Colors.Black, Band = Color.Parse("#CDEBF5") },
    ];

    public static Palette? Named(string name) => All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The theme the window is in: "System" (light or dark as the computer is set, and dark where it doesn't say), or a
/// palette by name. Changing it recolours <see cref="Look"/>'s brushes in place, sets Avalonia's light or dark
/// variant (so buttons, boxes and menus match) and its accent colour, and raises <see cref="Changed"/> for whatever
/// draws itself.
/// </summary>
public static class AppTheme
{
    public const string FollowSystem = "System";

    /// <summary>The choices, as the View › Theme menu lists them.</summary>
    public static IEnumerable<string> Choices => new[] { FollowSystem }.Concat(Palette.All.Select(p => p.Name));

    /// <summary>What was chosen ("System" or a palette's name).</summary>
    public static string Chosen { get; private set; } = FollowSystem;

    /// <summary>The palette in use now.</summary>
    public static Palette Current { get; private set; } = Palette.Dark;

    public static event Action? Changed;

    /// <summary>Whether the computer is set to dark (true), light (false), or doesn't say (null). Replaceable for tests.</summary>
    public static Func<bool?> SystemPrefersDark { get; set; } = AskTheSystem;

    private static bool _watching;

    /// <summary>Uses a theme by name ("System", "Dark", "Nord"…); a name it doesn't know is "System".</summary>
    public static void Apply(string? choice)
    {
        Chosen = choice is { } c && Palette.Named(c) is { } named ? named.Name : FollowSystem;
        Current = Chosen == FollowSystem ? SystemPrefersDark() == false ? Palette.Light : Palette.Dark : Palette.Named(Chosen)!;
        Look.Use(Current);
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = Current.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            var a = Current.Accent;
            app.Resources["SystemAccentColor"] = a;
            for (var i = 1; i <= 3; i++)
            {
                app.Resources[$"SystemAccentColorLight{i}"] = Palette.Mix(a, Colors.White, 0.15 * i);
                app.Resources[$"SystemAccentColorDark{i}"] = Palette.Mix(a, Colors.Black, 0.15 * i);
            }
            if (!_watching && app.PlatformSettings is { } settings)
            {
                _watching = true;
                settings.ColorValuesChanged += (_, _) => { if (Chosen == FollowSystem) Apply(FollowSystem); };
            }
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Windows and macOS say through Avalonia. On Linux it's the desktop portal's color-scheme (1 dark, 2 light, 0 no
    /// preference), asked with gdbus or busctl, then GNOME's setting; if none of them answers, it doesn't say.
    /// </summary>
    private static bool? AskTheSystem()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
            return Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant is { } v ? v == PlatformThemeVariant.Dark : null;
        const string Portal = "org.freedesktop.portal.Desktop";
        const string Path = "/org/freedesktop/portal/desktop";
        static bool? Scheme(string? output) =>
            output == null ? null
            : System.Text.RegularExpressions.Regex.Match(output, @"(?:uint32|u)\s+(\d)") is { Success: true } m
                ? m.Groups[1].Value switch { "1" => true, "2" => false, _ => null }
                : null;
        if (Scheme(Run("gdbus", "call", "--session", "--dest", Portal, "--object-path", Path, "--method", "org.freedesktop.portal.Settings.ReadOne", "org.freedesktop.appearance", "color-scheme")) is { } a) return a;
        if (Scheme(Run("busctl", "--user", "call", Portal, Path, "org.freedesktop.portal.Settings", "ReadOne", "ss", "org.freedesktop.appearance", "color-scheme")) is { } b) return b;
        if (Run("gsettings", "get", "org.gnome.desktop.interface", "color-scheme") is { } g)
        {
            if (g.Contains("prefer-dark", StringComparison.Ordinal)) return true;
            if (g.Contains("prefer-light", StringComparison.Ordinal)) return false;
        }
        if (Environment.GetEnvironmentVariable("GTK_THEME") is { Length: > 0 } gtk)
            return gtk.Contains(":dark", StringComparison.OrdinalIgnoreCase) || gtk.EndsWith("-dark", StringComparison.OrdinalIgnoreCase);
        return null;
    }

    /// <summary>A program's output, or null if it isn't there, fails or takes more than a second and a half.</summary>
    private static string? Run(string program, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info);
            if (p == null) return null;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(1500))
            {
                try { p.Kill(); } catch (InvalidOperationException) { }
                return null;
            }
            return p.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
