using Avalonia;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using AVAERD.Diagram;

namespace AVAERD.Tests;

/// <summary>
/// The PNG export, drawn with Skia on Avalonia's headless platform, as the window draws. Set AVAERD_SHOTS to a
/// folder to keep the pictures.
/// </summary>
public sealed partial class RenderTests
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
        EveryWindow_WearsTheIcon(window.canvas.Diagram!);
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
        Assert.False(window.mnuReviewImplied.IsEnabled);               // reviewing and scripting wait for them
        Assert.False(window.mnuScriptKeys.IsEnabled);
        Assert.DoesNotContain(texts, t => t != null && t.Contains("audit_log.order_id"));
        window.mnuShowLikely.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        Assert.True(window.mnuShowLikely.IsChecked);
        Assert.True(window.mnuReviewImplied.IsEnabled);
        Assert.True(window.mnuScriptKeys.IsEnabled);
        texts = details.GetLogicalDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains(texts, t => t != null && t.Contains("audit_log.order_id") && t.Contains("implied"));
        // Resting the pointer on a line lights it up and tips which columns it joins; leaving it closes the tip.
        var (link, route) = Scene.Build(window.canvas.Diagram!).Links.Single(l => l.Rel.FromTable == "main.orders" && l.Rel.ToTable == "main.customers");
        window.canvas.HoverAt(window.canvas.ToView(new Pt((route[0].X + route[1].X) / 2, route[0].Y)));
        Assert.Same(link, window.canvas.Hovered);
        window.canvas.ShowTip();
        Assert.True(Avalonia.Controls.ToolTip.GetIsOpen(window.canvas));
        var tipTexts = ((Avalonia.Controls.Panel)Avalonia.Controls.ToolTip.GetTip(window.canvas)!).Children.OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
        Assert.Equal("orders  →  customers", tipTexts[0]);
        Assert.Contains("orders.customer_id  →  customers.customer_id", tipTexts);
        window.canvas.HoverAt(new Point(1, 1));
        Assert.Null(window.canvas.Hovered);
        Assert.False(Avalonia.Controls.ToolTip.GetIsOpen(window.canvas));
        // A column the database describes says so on hover; one it doesn't, doesn't.
        var ordersBox = window.canvas.Diagram!.BoxOf(window.canvas.Diagram.Schema.Get("orders"));
        Point Row(int i) => window.canvas.ToView(new Pt(ordersBox.X + 40, ordersBox.Y + Metrics.HeaderHeight + (i + 0.5) * Metrics.RowHeight));
        window.canvas.HoverAt(Row(2));
        Assert.Equal("employee_id", window.canvas.HoveredItem?.Column?.Name);
        window.canvas.ShowTip();
        tipTexts = ((Avalonia.Controls.Panel)Avalonia.Controls.ToolTip.GetTip(window.canvas)!).Children.OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
        Assert.Equal(["orders.employee_id", "INTEGER, may be empty", "Who took a phone order; empty for web orders."], tipTexts);
        window.canvas.HoverAt(Row(0));
        Assert.Null(window.canvas.HoveredItem);
        Assert.False(Avalonia.Controls.ToolTip.GetIsOpen(window.canvas));
        // Database › Check Schema Health: a window beside this one; choosing a finding shows its table.
        Click(window, "Health_Click");
        var health = window.OwnedWindows.OfType<HealthWindow>().Single();
        Assert.Contains(health.Findings, f => f.Code == "AV001");
        health.List.SelectedIndex = health.Findings.ToList().FindIndex(f => f.Table == "main.import_staging");
        Assert.Equal("main.import_staging", window.canvas.Selected);
        health.Show.SelectedIndex = 2;
        Assert.All(health.List.Items.OfType<Avalonia.Controls.Control>(), c => Assert.Equal(AVAERD.Model.Severity.Note, ((AVAERD.Model.Finding)c.Tag!).Severity));
        health.Close();
        // Database › Compare Databases: the window lists the differences, grouped, and narrows to one side.
        var left = SchemaTests.Shop();
        var right = SchemaTests.Shop();
        right.Tables.Remove(right.Get("import_staging"));            // only in A
        right.Get("orders").Column("status")!.Type = "INTEGER";      // changed
        var comparison = AVAERD.Model.SchemaCompare.Compare(left, right);
        Assert.False(comparison.Identical);
        var compareWindow = new CompareWindow(comparison);
        compareWindow.Show(window);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var rowControls = compareWindow.List.Items.OfType<Avalonia.Controls.Control>().ToList();
        Assert.Contains(rowControls, c => c.Tag is AVAERD.Model.Difference { Table: "main.import_staging", Kind: AVAERD.Model.DiffKind.OnlyInA });
        Assert.Contains(rowControls, c => c.Tag is AVAERD.Model.Difference { Column: "status", Kind: AVAERD.Model.DiffKind.Changed });
        compareWindow.Show.SelectedIndex = 3;                        // Changed only
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.All(compareWindow.List.Items.OfType<Avalonia.Controls.Control>().Where(c => c.Tag is AVAERD.Model.Difference),
            c => Assert.Equal(AVAERD.Model.DiffKind.Changed, ((AVAERD.Model.Difference)c.Tag!).Kind));
        compareWindow.Close();
        // The filter box limits the diagram, not just the list; clearing it brings the rest back.
        var all = window.canvas.Diagram!.VisibleTables.Count();
        window.txtFilter.Text = "customer";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(["customer_profiles", "customers"], window.canvas.Diagram.VisibleTables.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.Equal(2, window.lstTables.Items.Count);
        window.txtFilter.Text = "";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(all, window.canvas.Diagram.VisibleTables.Count());
        // View › Theme: System first and chosen by default (dark, since the test machine doesn't say), then every
        // palette; a choice recolours the window and the diagram, and is remembered.
        var themes = ((IEnumerable<object>)window.ThemeMenu.ItemsSource!).OfType<Avalonia.Controls.MenuItem>().ToList();
        Assert.Equal(Palette.All.Count + 1, themes.Count);
        Assert.True(themes.Single(m => (string?)m.Tag == AppTheme.FollowSystem).IsChecked);
        Assert.Equal(Palette.Dark.Window, ((Avalonia.Media.ISolidColorBrush)window.Background!).Color);
        var nord = Palette.Named("Nord")!;
        window.UseTheme("Nord");
        Assert.Equal(nord.Window, ((Avalonia.Media.ISolidColorBrush)window.Background!).Color);
        Assert.Equal(DiagramColours.From(nord), window.canvas.Colours);
        Assert.True(themes.Single(m => (string?)m.Tag == "Nord").IsChecked);
        Assert.Equal("Nord", Settings.Load().Theme);
        window.UseTheme("Light");
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, Avalonia.Application.Current!.RequestedThemeVariant);
        if (Environment.GetEnvironmentVariable("AVAERD_SHOTS") is { Length: > 0 } shotsByTheme)
            foreach (var theme in new[] { "Dark", "Light", "Nord", "Solarized Light" })
            {
                window.UseTheme(theme);
                window.Width = 1600;
                window.Height = 940;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.canvas.ZoomToFit();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame()?.Save(Path.Combine(Directory.CreateDirectory(shotsByTheme).FullName, $"window-{theme.Replace(' ', '-')}.png"));
            }
        window.UseTheme(AppTheme.FollowSystem);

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

        ManualShots();
    }
}
