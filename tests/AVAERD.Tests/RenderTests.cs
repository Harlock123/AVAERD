using Avalonia;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using AVAERD.Diagram;

namespace AVAERD.Tests;

/// <summary>
/// The PNG export, drawn with Skia on Avalonia's headless platform, as the window draws. Set AVAERD_SHOTS to a
/// folder to keep the pictures.
/// </summary>
public class RenderTests
{
    /// <summary>
    /// One test, because Avalonia is set up once per process and its UI thread is the thread that set it up: the
    /// main window opens the sample database, then the PNG export draws each detail level.
    /// </summary>
    [Fact]
    public void WindowAndPngExport()
    {
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

        var window = new MainWindow();
        window.Show();
        var open = window.OpenPathAsync(SchemaTests.ShopDb);
        // Keep the dispatcher turning while the schema is read off the UI thread.
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!open.IsCompleted && DateTime.UtcNow < until)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(open.IsCompletedSuccessfully);
        Assert.Contains("shop.db", window.Title);
        // Selecting a table fills the details panel: its name, columns and both kinds of relationship.
        window.canvas.Selected = "main.orders";
        var details = window.pnlDetails;
        var texts = details.GetLogicalDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("main.orders", texts);
        Assert.Contains("Refers to", texts);
        Assert.Contains("Referred to by", texts);
        Assert.Contains(texts, t => t != null && t.StartsWith("customer_id → customers.customer_id"));
        // Implied relationships start hidden; the menu's hot key (Ctrl+I) shows them, in the panel too.
        Assert.False(window.mnuShowLikely.IsChecked);
        Assert.DoesNotContain(texts, t => t != null && t.Contains("audit_log.order_id"));
        window.mnuShowLikely.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Assert.True(window.mnuShowLikely.IsChecked);
        texts = details.GetLogicalDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains(texts, t => t != null && t.Contains("audit_log.order_id") && t.Contains("implied"));
        if (Environment.GetEnvironmentVariable("AVAERD_SHOTS") is { Length: > 0 } shots)
        {
            // The README's picture of the window: a wide window, fitted, with orders selected.
            window.Width = 1600;
            window.Height = 940;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.canvas.ZoomToFit();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame()?.Save(Path.Combine(Directory.CreateDirectory(shots).FullName, "window.png"));
        }
        window.Close();

        var folder = Environment.GetEnvironmentVariable("AVAERD_SHOTS") is { Length: > 0 } f ? Directory.CreateDirectory(f).FullName : Directory.CreateTempSubdirectory("avaerd-png-").FullName;
        foreach (var detail in Enum.GetValues<Detail>())
        {
            var d = new ErdDiagram(SchemaTests.Shop()) { Detail = detail };
            AutoLayout.Arrange(d);
            var path = Path.Combine(folder, $"shop-{detail}.png");
            SceneRenderer.SavePng(d, path, scale: 1.5);
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 10_000, $"{path} is only {bytes.Length} bytes");
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], bytes[..4]);
        }
        // A database that declares no keys, with its implied relationships drawn.
        var legacy = new ErdDiagram(SchemaTests.Legacy()) { ShowLikely = true };
        var implied = Path.Combine(folder, "legacy-implied.png");
        SceneRenderer.SavePng(legacy, implied, scale: 1.5);
        Assert.True(new FileInfo(implied).Length > 10_000);
        var wide = new ErdDiagram(SchemaTests.Wide()) { ShowLikely = true };
        SceneRenderer.SavePng(wide, Path.Combine(folder, "wide.png"), scale: 0.6);
    }
}
