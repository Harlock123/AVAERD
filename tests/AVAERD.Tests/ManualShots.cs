using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AVAERD.Diagram;
using AVAERD.Model;

namespace AVAERD.Tests;

/// <summary>
/// The user guide's and README's pictures: the window in each state, every dialog, the themes and the exports.
/// Only with MANUAL_SHOTS=folder (docs/manual/build.sh sets it); otherwise it does nothing. Lives in RenderTests'
/// class because Avalonia.Headless is set up once, on the thread that ran it first.
/// </summary>
public sealed partial class RenderTests
{
    private static void Settle(int times = 30)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static void Shot(TopLevel w, string dir, string name)
    {
        Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Settle(5);
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(dir, name + ".png"));
    }

    /// <summary>Runs one of the window's private menu or button handlers, as a click would.</summary>
    private static void Click(MainWindow w, string handler, object? sender = null) =>
        typeof(MainWindow).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(w, [sender, new RoutedEventArgs()]);

    private static void Open(MainWindow w, string path)
    {
        // The pictures change the diagram; don't stop to ask whether to discard that.
        typeof(MainWindow).GetField("_dirty", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(w, false);
        var open = w.OpenPathAsync(path);
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!open.IsCompleted && DateTime.UtcNow < until) Settle(1);
        Assert.True(open.IsCompletedSuccessfully);
        Settle();
        w.canvas.ZoomToFit();
    }

    /// <summary>A dialog the window opened (the newest owned window), pictured and closed.</summary>
    private static void ShotDialog(MainWindow w, string dir, string name)
    {
        Settle();
        var dialog = w.OwnedWindows.Last();
        Shot(dialog, dir, name);
        dialog.Close();
        Settle();
    }

    private static void ManualShots()
    {
        if (Environment.GetEnvironmentVariable("MANUAL_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var w = new MainWindow { Width = 1600, Height = 940 };
        w.Show();
        try
        {
            w.UseTheme("Light");
            Shot(w, dir, "start");

            // The sample shop: the whole diagram, then orders chosen.
            Open(w, SchemaTests.ShopDb);
            Shot(w, dir, "window");
            w.canvas.Selected = "main.orders";
            Shot(w, dir, "selected");
            w.canvas.ResetZoom();
            w.canvas.CenterOn("main.orders");
            Shot(w, dir, "selected-close");
            // A described column: its description on hover, and in the details panel with the table's indexes.
            var ordersBox = w.canvas.Diagram!.BoxOf(w.canvas.Diagram.Schema.Get("orders"));
            w.MouseMove(w.canvas.TranslatePoint(w.canvas.ToView(new Pt(ordersBox.X + 60, ordersBox.Y + Metrics.HeaderHeight + 2.5 * Metrics.RowHeight)), w)!.Value);
            Settle();
            Assert.Equal("employee_id", w.canvas.HoveredItem?.Column?.Name);
            w.canvas.ShowTip();
            Shot(w, dir, "column-tip");
            w.MouseMove(new Avalonia.Point(5, 5));
            w.canvas.ZoomToFit();

            // Database › Check Schema Health on the shop: warnings first; choosing one shows its table.
            Click(w, "Health_Click");
            Settle();
            var health = w.OwnedWindows.OfType<HealthWindow>().Single();
            health.List.SelectedIndex = health.Findings.ToList().FindIndex(f => f.Code == "AV002");
            ShotDialog(w, dir, "health");
            w.canvas.Selected = "main.orders";

            // Database › Compare Databases: two versions of the shop, the differences grouped and badged.
            var compareA = AVAERD.Model.SchemaReader.Read(DbEngine.Sqlite, Db.SqliteFile(SchemaTests.ShopDb));
            var compareB = AVAERD.Model.SchemaReader.Read(DbEngine.Sqlite, Db.SqliteFile(SchemaTests.ShopDb));
            compareB.Source = "shop-v2.db";
            compareB.Get("orders").Columns.Add(new AVAERD.Model.Column { Name = "channel", Type = "TEXT" });
            compareB.Get("products").Columns.Add(new AVAERD.Model.Column { Name = "discontinued", Type = "INTEGER" });
            compareB.Get("customers").Column("email")!.Type = "VARCHAR(320)";
            compareB.Tables.RemoveAll(t => t.Name == "import_staging");
            var comparison = AVAERD.Model.SchemaCompare.Compare(compareA, compareB);
            var compareWindow = new CompareWindow(comparison) { Width = 940, Height = 560 };
            compareWindow.Show(w);
            Settle();
            Shot(compareWindow, dir, "compare");
            compareWindow.Close();

            // Levels of detail.
            Click(w, "Detail_Click", w.mnuKeysOnly);
            Shot(w, dir, "keys-only");
            Click(w, "Detail_Click", w.mnuNameOnly);
            Shot(w, dir, "names-only");
            Click(w, "Detail_Click", w.mnuAllColumns);
            w.mnuShowTypes.IsChecked = false;
            Click(w, "ShowTypes_Click");
            Shot(w, dir, "no-types");
            w.mnuShowTypes.IsChecked = true;
            Click(w, "ShowTypes_Click");

            // Finding tables, and only the neighbours of one.
            w.txtFilter.Text = "order*";
            Shot(w, dir, "filter");
            // The filter limits the diagram too: Arrange lays out just the listed tables.
            w.txtFilter.Text = "col:customer_id";
            Settle();
            var keep = w.canvas.Diagram!.Snapshot();
            Click(w, "Arrange_Click");
            Shot(w, dir, "filter-arranged");
            w.canvas.Diagram.Restore(keep);
            w.txtFilter.Text = "";
            Settle();
            w.canvas.Selected = "main.orders";
            Click(w, "OnlyNeighbours_Click");
            Shot(w, dir, "neighbours");
            Click(w, "ShowAll_Click");
            Click(w, "Arrange_Click");
            w.canvas.ZoomToFit();

            // Join paths.
            new JoinPathWindow(w.canvas.Diagram!.Schema, "main.shipment_items", "main.regions").ShowDialog(w);
            ShotDialog(w, dir, "join-path");

            // Connecting: each engine.
            foreach (var (engine, name) in new[] { (DbEngine.SqlServer, "connect-sqlserver"), (DbEngine.PostgreSql, "connect-postgres"), (DbEngine.Sqlite, "connect-sqlite") })
            {
                var c = new ConnectionStringDialog(engine);
                switch (engine)
                {
                    case DbEngine.SqlServer:
                        c.cboServer.Text = "sqlprod01";
                        c.cboAuth.SelectedIndex = 1;
                        c.txtUsername.Text = "erd_reader";
                        c.txtPassword.Text = "secret";
                        c.cboDatabase.Text = "Membership";
                        break;
                    case DbEngine.PostgreSql:
                        c.cboServer.Text = "localhost:5432";
                        c.txtUsername.Text = "postgres";
                        c.txtPassword.Text = "secret";
                        c.cboDatabase.Text = "shop";
                        break;
                    default:
                        c.cboServer.Text = "/home/me/data/shop.db";
                        c.txtConnectionString.Text = "Data Source=/home/me/data/shop.db;Mode=ReadOnly";
                        break;
                }
                c.ShowDialog<bool?>(w);
                ShotDialog(w, dir, name);
            }

            // Help.
            Click(w, "Legend_Click");
            ShotDialog(w, dir, "legend");
            Click(w, "McpHelp_Click");
            ShotDialog(w, dir, "mcp-help");
            Click(w, "About_Click");
            ShotDialog(w, dir, "about");

            // Themes.
            w.canvas.Selected = "main.orders";
            foreach (var theme in new[] { "Dark", "Nord", "Dracula", "Solarized Light", "High Contrast Dark" })
            {
                w.UseTheme(theme);
                Shot(w, dir, "theme-" + theme.ToLowerInvariant().Replace(' ', '-'));
            }
            w.UseTheme("Light");

            // A database that declares no keys: implied relationships off, on, and in another colour.
            Open(w, Path.Combine(AppContext.BaseDirectory, "legacy.db"));
            Shot(w, dir, "implied-off");
            Click(w, "ShowLikely_Click");
            w.canvas.Selected = "main.MEMBER";
            Shot(w, dir, "implied-on");
            w.canvas.ResetZoom();
            w.canvas.CenterOn("main.MEMBER");
            Shot(w, dir, "implied-close");
            // Resting the pointer on a line: lit up, with a tip saying which columns it joins.
            var tipped = Scene.Build(w.canvas.Diagram!).Links.First(l => l.Rel.Inferred && l.Rel.FromTable == "main.MEMBER_ADDRESS");
            // On the line's first leg, out from MEMBER_ADDRESS.MemberId: further on it shares a gap with others.
            var onLine = w.canvas.ToView(new Pt((tipped.Path[0].X + tipped.Path[1].X) / 2, tipped.Path[0].Y));
            w.MouseMove(w.canvas.TranslatePoint(onLine, w)!.Value);
            Settle();
            Assert.Same(tipped.Rel, w.canvas.Hovered);
            w.canvas.ShowTip();
            Shot(w, dir, "link-tip");
            w.MouseMove(new Avalonia.Point(5, 5));
            w.canvas.ZoomToFit();
            var purple = w.mnuImpliedColour.Items.OfType<MenuItem>().First(m => Equals(m.Tag, "#7c3aed"));
            Click(w, "ImpliedColour_Click", purple);
            Shot(w, dir, "implied-purple");
            Click(w, "ImpliedColour_Click", w.mnuImpliedColour.Items.OfType<MenuItem>().First());

            // Keys Only: both ends of every line, PROVIDER.ProviderID marked IK (an implied key).
            Click(w, "Detail_Click", w.mnuKeysOnly);
            w.canvas.Selected = "main.PROVIDER";
            Shot(w, dir, "implied-keys-only");
            Click(w, "Detail_Click", w.mnuAllColumns);

            // Reviewing them: one turned down; then the kept ones scripted as real keys, for SQL Server.
            Click(w, "ReviewImplied_Click");
            Settle();
            var review = (ReviewImpliedWindow)w.OwnedWindows.Last();
            review.Rows.Single(x => x.R.FromTable == "main.NOTE").Box.IsChecked = false;
            ShotDialog(w, dir, "review-implied");
            w.canvas.Diagram!.Review(w.canvas.Diagram.ImpliedCandidates().Where(r => r.FromTable != "main.NOTE").Select(ErdDiagram.KeyOf));
            // The same database as it would be on SQL Server, in dbo.
            var json = System.Text.Json.JsonSerializer.Serialize(w.canvas.Diagram.Schema);
            var server = System.Text.Json.JsonSerializer.Deserialize<Schema>(json)!;
            server.Engine = "SQL Server";
            server.Source = "CLAIMSDB on sqlprod01";
            foreach (var t in server.Tables) t.Schema = "dbo";
            foreach (var r in server.Relationships) (r.FromTable, r.ToTable) = ("dbo." + r.FromTable[5..], "dbo." + r.ToTable[5..]);
            _ = new KeyScriptWindow(server, server.Relationships.Where(r => r.Inferred).ToList(), "CLAIMSDB-implied-keys.sql").ShowDialog(w);
            ShotDialog(w, dir, "script-keys");

            // A big schema: tall layers wrap into columns, lines detour along the gaps.
            var wide = Path.Combine(Directory.CreateTempSubdirectory("avaerd-wide-").FullName, "membership.erd");
            File.WriteAllText(wide, new ErdDiagram(SchemaTests.Wide()) { ShowLikely = true }.ToJson());
            Open(w, wide);
            Shot(w, dir, "wide");

            // The PNG export, as the file comes out (the guide's cover and chapter 5).
            var shop = new ErdDiagram(SchemaTests.Shop());
            SceneRenderer.SavePng(shop, Path.Combine(dir, "export-png.png"), scale: 1.25);
        }
        finally
        {
            w.UseTheme(AppTheme.FollowSystem);
            w.Close();
        }
    }
}
