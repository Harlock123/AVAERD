using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AVAERD.Diagram;
using AVAERD.Model;

namespace AVAERD;

/// <summary>
/// Help › About AVAERD: a live diagram of a small claims database, drawn by the same canvas as the window and in the
/// same theme (declared keys solid, implied relationships dashed), then what the app is and does.
/// </summary>
public sealed class AboutWindow : Window
{
    public const string Source = "https://github.com/Harlock123/AVAERD";
    public const string Guide = Source + "/blob/main/docs/manual/AVAERD-User-Guide.pdf";

    internal ErdCanvas Picture { get; }

    public AboutWindow(string impliedColour)
    {
        Title = "About AVAERD";
        Width = 760;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        Picture = new ErdCanvas
        {
            Height = 290,
            IsHitTestVisible = false,
            Colours = DiagramColours.From(AppTheme.Current),
            Diagram = new ErdDiagram(Sample()) { ShowLikely = true, ShowTypes = true, ImpliedColour = impliedColour }
        };
        Picture.Selected = "dbo.MEMBER";
        // Fitted once it has a size, and again if the size changes.
        Picture.LayoutUpdated += (_, _) =>
        {
            if (Picture.Bounds.Width > 10 && Picture.Tag == null)
            {
                Picture.Tag = "fitted";
                Picture.ZoomToFit();
            }
        };
        var caption = new Border
        {
            Background = Look.Card,
            BorderBrush = Look.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3),
            Margin = new Thickness(10),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Opacity = 0.92,
            Child = new TextBlock
            {
                FontSize = 11,
                Foreground = Look.Dim,
                Text = "Drawn live by AVAERD: solid lines are declared foreign keys, dashed ones relationships the column names imply."
            }
        };
        var banner = new Border
        {
            BorderBrush = Look.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Grid { Children = { Picture, caption } }
        };

        var version = typeof(AboutWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "AVAERD", FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Look.Heading },
                new Border
                {
                    Background = Look.Accent, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "v" + version, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Look.Window }
                }
            }
        };

        var chips = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (mark, text) in new[]
                 {
                     ("◆", "SQL Server · PostgreSQL · SQLite"),
                     ("⇢", "Implied relationships, reviewed"),
                     ("⌗", "Real keys scripted from them"),
                     ("⤳", "Join paths as SQL"),
                     ("✚", "Schema health checks"),
                     ("⇩", "SVG · PNG · Mermaid · Markdown"),
                     ("✦", "MCP tools for AI agents"),
                     ("◐", "Sixteen themes"),
                 })
            chips.Children.Add(new Border
            {
                Background = Look.Band,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 4),
                Margin = new Thickness(0, 0, 8, 8),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = mark, Foreground = Look.Accent, FontWeight = FontWeight.Bold, FontSize = 12 },
                        new TextBlock { Text = text, Foreground = Look.Text, FontSize = 12 }
                    }
                }
            });

        Button Link(string text, string url)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 5) };
            ToolTip.SetTip(b, url);
            b.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(url));
            return b;
        }
        var close = new Button { Content = "Close", MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true, IsCancel = true };
        close.Click += (_, _) => Close();
        var footer = new DockPanel
        {
            Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, [DockPanel.DockProperty] = Dock.Right, Children = { Link("Source on GitHub", Source), Link("User Guide (PDF)", Guide), close } },
                new TextBlock { Text = "MIT License · © 2026 Lonnie Watson", Foreground = Look.Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
            }
        };

        Content = new StackPanel
        {
            Children =
            {
                banner,
                new StackPanel
                {
                    Margin = new Thickness(24, 18, 24, 20),
                    Spacing = 10,
                    Children =
                    {
                        title,
                        new TextBlock
                        {
                            Text = "Live entity-relationship diagrams of SQL Server, PostgreSQL and SQLite databases.",
                            FontSize = 15, Foreground = Look.Accent, TextWrapping = TextWrapping.Wrap
                        },
                        new TextBlock
                        {
                            Text = "AVAERD reads a database's catalogue, never its rows, and draws its tables and keys in crow's-foot notation, " +
                                   "laid out for you. Where a database leaves its foreign keys undeclared, it finds the relationships the column " +
                                   "names imply, lets you review them, and can script them as real keys. Built in C# on .NET 10 and Avalonia.",
                            TextWrapping = TextWrapping.Wrap, Foreground = Look.Text, LineHeight = 20
                        },
                        chips,
                        footer
                    }
                }
            }
        };
    }

    /// <summary>A small claims database: two declared keys and three the names imply, one at a column that isn't a key.</summary>
    internal static Schema Sample()
    {
        static Column C(string name, string type, bool pk = false, bool nullable = false) => new() { Name = name, Type = type, PrimaryKey = pk, Nullable = nullable };
        static Table T(string name, string? key, params Column[] columns) =>
            new() { Schema = "dbo", Name = name, Columns = [.. columns], UniqueKeys = key == null ? [] : [[key]] };
        static Relationship R(string from, string fromColumn, string to, string toColumn, bool implied) =>
            new() { Name = $"{from}_{to}", FromTable = "dbo." + from, FromColumns = [fromColumn], ToTable = "dbo." + to, ToColumns = [toColumn], Inferred = implied };
        return new Schema
        {
            Engine = "SQL Server",
            Source = "About",
            Tables =
            [
                T("tblPlan", "PlanID", C("PlanID", "int", pk: true), C("PlanName", "varchar(60)")),
                T("MEMBER", "ID", C("ID", "int", pk: true), C("FIRSTNAME", "varchar(40)"), C("LASTNAME", "varchar(40)"), C("PlanID", "int")),
                T("MEMBER_ADDRESS", "ID", C("ID", "int", pk: true), C("MemberId", "int"), C("LINE1", "varchar(80)"), C("CITY", "varchar(40)", nullable: true)),
                T("PROVIDER", null, C("ProviderID", "int"), C("NAME", "varchar(80)")),
                T("CLAIM", "CLAIMID", C("CLAIMID", "int", pk: true), C("MEMBERID", "int"), C("ProviderID", "int"), C("PAID", "money", nullable: true)),
                T("PAYMENT", "PAYMENTID", C("PAYMENTID", "int", pk: true), C("CLAIMID", "int"), C("AMOUNT", "money")),
            ],
            Relationships =
            [
                R("MEMBER", "PlanID", "tblPlan", "PlanID", implied: false),
                R("PAYMENT", "CLAIMID", "CLAIM", "CLAIMID", implied: false),
                R("CLAIM", "MEMBERID", "MEMBER", "ID", implied: true),
                R("MEMBER_ADDRESS", "MemberId", "MEMBER", "ID", implied: true),
                R("CLAIM", "ProviderID", "PROVIDER", "ProviderID", implied: true),
            ]
        };
    }
}
