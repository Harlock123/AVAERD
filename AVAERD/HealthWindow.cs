using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AVAERD.Diagram;
using AVAERD.Model;

namespace AVAERD;

/// <summary>
/// Database › Check Schema Health: what <see cref="HealthCheck"/> finds, warnings first. Clicking a finding shows its
/// table in the diagram; the window stays open beside it (it isn't modal) while you look.
/// </summary>
public sealed class HealthWindow : Window
{
    private readonly ErdDiagram _diagram;
    private readonly List<Finding> _findings;
    private readonly ListBox _list = new();
    private readonly ComboBox _show = new() { ItemsSource = new[] { "Everything", "Warnings only", "Notes only" }, SelectedIndex = 0, Width = 160 };
    private readonly TextBox _filter = new() { Watermark = "Filter by table, column or code", Width = 240 };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly TextBlock _saved = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly Action<string> _goTo;

    public HealthWindow(ErdDiagram d, Action<string> goTo)
    {
        _diagram = d;
        _goTo = goTo;
        _findings = HealthCheck.Run(d.Schema, d.Schema.Relationships.Where(r => d.ShowLikely || !r.Inferred));
        Title = "Schema Health";
        Width = 860;
        Height = 600;
        MinWidth = 560;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        var warnings = _findings.Count(f => f.Severity == Severity.Warning);
        var summary = new TextBlock
        {
            Text = _findings.Count == 0
                ? "Nothing found: every table has a primary key, every key an index, and the names agree."
                : $"{warnings} warning{(warnings == 1 ? "" : "s")} and {_findings.Count - warnings} note{(_findings.Count - warnings == 1 ? "" : "s")} " +
                  $"in {d.Schema.Tables.Count(t => !t.IsView)} tables{(d.ShowLikely ? ", implied relationships included" : "")}. Click one to show its table.",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeight.SemiBold
        };
        var top = new StackPanel { Spacing = 8, Children = { summary } };
        if (d.Schema.Tables.Any(t => !t.IsView && t.Indexes == null))
            top.Children.Add(new TextBlock
            {
                Text = "This diagram was saved before AVAERD read indexes, so unindexed keys (AV002) aren't checked: Database › Refresh Schema (F5) reads them.",
                TextWrapping = TextWrapping.Wrap, Foreground = Look.Warning
            });
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _show, _filter, _count } });

        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is Control { Tag: Finding f }) _goTo(f.Table);
        };
        _show.SelectionChanged += (_, _) => Fill();
        _filter.TextChanged += (_, _) => Fill();

        Button Make(string text, Action act, bool isCancel = false)
        {
            var b = new Button { Content = text, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = isCancel };
            b.Click += (_, _) => act();
            return b;
        }
        var buttons = new DockPanel
        {
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, [DockPanel.DockProperty] = Dock.Right,
                    Children = { Make("Copy", Copy), Make("Save…", Save), Make("Close", Close, isCancel: true) }
                },
                _saved
            }
        };
        var frame = new Border
        {
            BorderBrush = Look.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Background = Look.Sheet,
            Child = _list
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        top.Margin = new Thickness(0, 0, 0, 10);
        buttons.Margin = new Thickness(0, 10, 0, 0);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, buttons, frame } };
        Fill();
    }

    /// <summary>What was found, for tests and screenshots.</summary>
    internal IReadOnlyList<Finding> Findings => _findings;

    internal ListBox List => _list;

    internal new ComboBox Show => _show;

    private void Fill()
    {
        var f = _filter.Text?.Trim() ?? "";
        var shown = _findings.Where(x => _show.SelectedIndex switch { 1 => x.Severity == Severity.Warning, 2 => x.Severity == Severity.Note, _ => true })
            .Where(x => f.Length == 0 || $"{x.Code} {x.Table}.{x.Column} {x.Message}".Contains(f, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _list.ItemsSource = shown.Select(Row).ToList();
        _count.Text = shown.Count < _findings.Count ? $"{shown.Count} of {_findings.Count} listed" : "";
    }

    private Control Row(Finding f)
    {
        var warning = f.Severity == Severity.Warning;
        var title = HealthCheck.Checks.First(c => c.Code == f.Code).Title;
        var badge = new Border
        {
            Background = warning ? Look.Warning : Look.Link, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0), Width = 64,
            Child = new TextBlock { Text = f.Code, Foreground = Brushes.White, FontWeight = FontWeight.Bold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }
        };
        // TextBlocks, not string content: names may hold "_".
        var text = new StackPanel
        {
            Spacing = 1,
            Children =
            {
                new TextBlock { Text = $"{Metrics.TitleText(_diagram.Schema.Find(f.Table) ?? new Table { Name = f.Table })}{(f.Column != null ? "." + f.Column : "")}  ·  {title}", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = f.Message, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.Dim }
            }
        };
        DockPanel.SetDock(badge, Dock.Left);
        return new DockPanel { Tag = f, Margin = new Thickness(2, 3), Children = { badge, text } };
    }

    private async void Copy()
    {
        if (Clipboard == null) return;
        await Clipboard.SetTextAsync(HealthCheck.Markdown(_diagram.Schema, _findings));
        _saved.Text = "Copied as Markdown.";
    }

    private async void Save()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the Health Report",
            SuggestedFileName = $"{Path.GetFileNameWithoutExtension(_diagram.Schema.Source)}-health.md",
            DefaultExtension = "md",
            FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }, FilePickerFileTypes.All]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            await File.WriteAllTextAsync(path, HealthCheck.Markdown(_diagram.Schema, _findings));
            _saved.Text = $"Saved {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            _saved.Text = "Couldn't save: " + ex.Message;
        }
    }
}
