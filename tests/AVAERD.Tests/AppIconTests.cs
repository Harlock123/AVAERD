using Avalonia.Controls;
using AVAERD.Diagram;

namespace AVAERD.Tests;

/// <summary>The icon: in the program, and the Linux desktop entry (install-desktop).</summary>
public class AppIconTests
{
    [Fact]
    public void TheProgram_CarriesThePictureForTheDesktopEntry()
    {
        using var png = typeof(DesktopEntry).Assembly.GetManifestResourceStream("AppIcon.png");
        Assert.NotNull(png);
        var header = new byte[8];
        png.ReadExactly(header);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, header);
    }

    [Fact]
    public void TheEntry_RunsTheProgram_WithItsIcon_AndMatchesItsWindow()
    {
        var lines = DesktopEntry.Text("/opt/AVAERD/AVAERD", "/home/me/.local/share/icons/hicolor/512x512/apps/avaerd.png").Split('\n');
        Assert.Equal("[Desktop Entry]", lines[0]);
        Assert.Contains("Name=AVAERD", lines);
        Assert.Contains("Exec=\"/opt/AVAERD/AVAERD\" %F", lines);         // opens a diagram or SQLite file given
        Assert.Contains("TryExec=/opt/AVAERD/AVAERD", lines);
        Assert.Contains("Icon=/home/me/.local/share/icons/hicolor/512x512/apps/avaerd.png", lines);
        Assert.Contains("Categories=Development;Database;", lines);
        Assert.Contains("MimeType=application/vnd.sqlite3;", lines);
        Assert.Contains("StartupWMClass=AVAERD", lines);
    }

    [Theory]
    [InlineData("/opt/My Tools/AVAERD", "\"/opt/My Tools/AVAERD\"")]
    [InlineData("/opt/a\"b/AVAERD", "\"/opt/a\\\\\"b/AVAERD\"")]
    [InlineData("/opt/$HOME/AVAERD", "\"/opt/\\\\$HOME/AVAERD\"")]
    [InlineData("/opt/100%/AVAERD", "\"/opt/100%%/AVAERD\"")]
    public void Exec_QuotesThePath_AsTheSpecSays(string path, string expected) =>
        Assert.Equal(expected, DesktopEntry.Quote(path));

    [Fact]
    public void Install_WritesTheEntryAndIcon_AndUninstallTakesThemAway()
    {
        var home = Directory.CreateTempSubdirectory();
        try
        {
            var written = DesktopEntry.Install(home.FullName, "/opt/AVAERD/AVAERD", [1, 2, 3]);
            Assert.Equal([Path.Combine(home.FullName, "applications", "avaerd.desktop"),
                          Path.Combine(home.FullName, "icons", "hicolor", "512x512", "apps", "avaerd.png")], written);
            Assert.Contains("Icon=" + written[1], File.ReadAllText(written[0]));
            DesktopEntry.Install(home.FullName, "/elsewhere/AVAERD", [4]);       // after moving: replaced
            Assert.Contains("TryExec=/elsewhere/AVAERD", File.ReadAllText(written[0]));
            Assert.Equal(written, DesktopEntry.Uninstall(home.FullName));
            Assert.Empty(DesktopEntry.Uninstall(home.FullName));
        }
        finally { home.Delete(recursive: true); }
    }

    [Fact]
    public void TheCommands_AreRecognised_AndTheDataFolderIsXdgs()
    {
        Assert.True(DesktopEntry.IsCommand(["install-desktop"]));
        Assert.True(DesktopEntry.IsCommand(["UNINSTALL-DESKTOP"]));
        Assert.False(DesktopEntry.IsCommand(["--mcp"]));
        Assert.False(DesktopEntry.IsCommand(["samples/shop.db"]));
        Assert.False(DesktopEntry.IsCommand([]));
        Assert.Equal("/data", DesktopEntry.DataHome("/data", "/home/me"));
        Assert.Equal(Path.Combine("/home/me", ".local", "share"), DesktopEntry.DataHome(null, "/home/me"));
        Assert.Equal(Path.Combine("/home/me", ".local", "share"), DesktopEntry.DataHome("relative", "/home/me"));
    }
}

public sealed partial class RenderTests
{
    /// <summary>
    /// Every window type AVAERD has, made and shown (headless): App.axaml's style gives each the icon. Part of the one headless test
    /// (<see cref="WindowAndPngExport"/>), since Avalonia is set up once per process.
    /// </summary>
    private static void EveryWindow_WearsTheIcon(ErdDiagram diagram)
    {
        var schema = diagram.Schema;
        Window[] windows =
        [
            new MainWindow(), new ConnectionStringDialog(), new AboutWindow("#ff9e64"), new HealthWindow(diagram, _ => { }),
            new ReviewImpliedWindow(diagram), new KeyScriptWindow(schema, [], "keys.sql"), new JoinPathWindow(schema, null),
            new CompareDialog(), new CompareWindow(AVAERD.Model.SchemaCompare.Compare(schema, schema)),
            new Window(),                                                          // Dialogs' message boxes
        ];
        // A new window type must be in the list above.
        var types = typeof(MainWindow).Assembly.GetTypes().Where(t => typeof(Window).IsAssignableFrom(t) && !t.IsAbstract);
        Assert.All(types, t => Assert.Contains(windows, w => w.GetType() == t));
        foreach (var w in windows)
        {
            w.Show();                                                            // windows built in code are styled here
            Assert.True(w.Icon is not null, $"{w.GetType().Name} has no icon");
            w.Close();
        }
    }
}
