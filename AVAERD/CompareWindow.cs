using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AVAERD.Export;
using AVAERD.Model;

namespace AVAERD;

/// <summary>
/// The result of Database › Compare Databases: every structural difference between A and B, grouped by table, with
/// a badge for which side each is on. Filter by text, narrow to one side, and Copy (Markdown) or Save as text,
/// Markdown, PDF or Word. Not modal — it stays open beside the diagram.
/// </summary>
public sealed class CompareWindow : Window
{
    private readonly Comparison _comparison;
    private readonly ListBox _list = new();
    private readonly ComboBox _show = new() { ItemsSource = new[] { "Everything", "Only in A", "Only in B", "Changed" }, SelectedIndex = 0, Width = 150 };
    private readonly TextBox _filter = new() { Watermark = "Filter by table, column or text", Width = 260 };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly TextBlock _saved = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };

    public CompareWindow(Comparison comparison)
    {
        _comparison = comparison;
        Title = "Database Comparison";
        Width = 920;
        Height = 640;
        MinWidth = 600;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        var summary = new TextBlock
        {
            Text = comparison.Summary, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold
        };
        var sources = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, FontSize = 12,
            Text = $"A: {comparison.A.Source} [{comparison.A.Engine}]   ·   B: {comparison.B.Source} [{comparison.B.Engine}]"
        };
        var top = new StackPanel { Spacing = 8, Children = { summary, sources } };
        top.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _show, _filter, _count } });

        _show.SelectionChanged += (_, _) => Fill();
        _filter.TextChanged += (_, _) => Fill();

        Button Make(string text, Action act, bool isCancel = false)
        {
            var btn = new Button { Content = text, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = isCancel };
            btn.Click += (_, _) => act();
            return btn;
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

    /// <summary>What's shown, for tests.</summary>
    internal Comparison Comparison => _comparison;

    internal ListBox List => _list;

    internal new ComboBox Show => _show;

    private void Fill()
    {
        var f = _filter.Text?.Trim() ?? "";
        var shown = _comparison.Differences
            .Where(d => _show.SelectedIndex switch
            {
                1 => d.Kind == DiffKind.OnlyInA,
                2 => d.Kind == DiffKind.OnlyInB,
                3 => d.Kind == DiffKind.Changed,
                _ => true
            })
            .Where(d => f.Length == 0 || $"{d.Where} {d.Message}".Contains(f, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var rows = new List<Control>();
        string? table = null;
        foreach (var d in shown)
        {
            if (!string.Equals(table, d.Table, StringComparison.OrdinalIgnoreCase))
            {
                table = d.Table;
                rows.Add(new TextBlock { Text = table, FontWeight = FontWeight.Bold, Foreground = Look.Accent, Margin = new Thickness(2, rows.Count == 0 ? 2 : 10, 2, 2) });
            }
            rows.Add(Row(d));
        }
        _list.ItemsSource = rows;
        _count.Text = shown.Count < _comparison.Differences.Count ? $"{shown.Count} of {_comparison.Differences.Count} shown" : "";
    }

    private Control Row(Difference d)
    {
        var (fill, label) = d.Kind switch
        {
            DiffKind.OnlyInA => (Look.Warning, "A only"),
            DiffKind.OnlyInB => (Look.Link, "B only"),
            _ => (Look.Accent, "changed")
        };
        var badge = new Border
        {
            Background = fill, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0), Width = 64,
            Child = new TextBlock { Text = label, Foreground = Brushes.White, FontWeight = FontWeight.Bold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }
        };
        var text = new StackPanel
        {
            Spacing = 1,
            Children =
            {
                new TextBlock { Text = d.Message, TextWrapping = TextWrapping.Wrap },
                ValuesLine(d)
            }
        };
        DockPanel.SetDock(badge, Dock.Left);
        return new DockPanel { Tag = d, Margin = new Thickness(2, 3), Children = { badge, text } };
    }

    /// <summary>For a change, the two sides underneath; nothing for a one-sided difference.</summary>
    private static Control ValuesLine(Difference d)
    {
        if (d.Kind != DiffKind.Changed || (d.ValueA is null && d.ValueB is null))
            return new TextBlock { IsVisible = false };
        return new TextBlock
        {
            Text = $"A: {d.ValueA ?? "—"}      B: {d.ValueB ?? "—"}",
            FontSize = 12, Foreground = Look.Dim, FontFamily = Look.Mono, TextWrapping = TextWrapping.Wrap
        };
    }

    private async void Copy()
    {
        if (Clipboard is null) return;
        await Clipboard.SetTextAsync(CompareReport.Markdown(_comparison));
        _saved.Text = "Copied as Markdown.";
    }

    private async void Save()
    {
        var baseName = $"{Stem(_comparison.A.Source)}-vs-{Stem(_comparison.B.Source)}";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the Comparison",
            SuggestedFileName = baseName + ".md",
            DefaultExtension = "md",
            FileTypeChoices =
            [
                new FilePickerFileType("Markdown") { Patterns = ["*.md"] },
                new FilePickerFileType("Plain text") { Patterns = ["*.txt"] },
                new FilePickerFileType("PDF") { Patterns = ["*.pdf"] },
                new FilePickerFileType("Word document") { Patterns = ["*.docx"] }
            ]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".pdf": CompareReport.Pdf(_comparison, path); break;
                case ".docx": CompareReport.Docx(_comparison, path); break;
                case ".txt": await File.WriteAllTextAsync(path, CompareReport.PlainText(_comparison)); break;
                default: await File.WriteAllTextAsync(path, CompareReport.Markdown(_comparison)); break;
            }
            _saved.Text = $"Saved {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            _saved.Text = "Couldn't save: " + ex.Message;
        }
    }

    private static string Stem(string source)
    {
        var name = Path.GetFileNameWithoutExtension(source);
        if (string.IsNullOrWhiteSpace(name)) name = source;
        var cleaned = new string(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        return cleaned.Length == 0 ? "database" : cleaned;
    }
}
