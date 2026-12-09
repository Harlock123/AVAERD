using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AVAERD.Model;

namespace AVAERD;

/// <summary>Small dialogs built in code: a message, and a question with up to three answers.</summary>
public static class Dialogs
{
    public static Task MessageAsync(Window owner, string title, string text) => AskAsync(owner, title, text, "OK");

    /// <summary>Returns the index of the answer chosen, or -1 if the window was closed.</summary>
    public static async Task<int> AskAsync(Window owner, string title, string text, params string[] answers)
    {
        var result = -1;
        var window = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
        for (var i = 0; i < answers.Length; i++)
        {
            var index = i;
            var b = new Button { Content = answers[i], MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = i == 0, IsCancel = i == answers.Length - 1 };
            b.Click += (_, _) =>
            {
                result = index;
                window.Close();
            };
            buttons.Children.Add(b);
        }
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 },
                buttons
            }
        };
        await window.ShowDialog(owner);
        return result;
    }
}

/// <summary>Database › Find a Join Path: how two tables join, as steps and as SQL to paste.</summary>
public sealed class JoinPathWindow : Window
{
    private readonly Schema _schema;
    private readonly ComboBox _from = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _to = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _likely = new() { Content = "Use implied relationships (not declared) too", IsChecked = true };
    private readonly TextBox _result = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        Height = 220,
        FontFamily = new FontFamily(Diagram.Metrics.FontFamily),
        FontSize = 12
    };

    public JoinPathWindow(Schema schema, string? from, string? to = null)
    {
        _schema = schema;
        Title = "Find a Join Path";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var names = schema.Tables.Select(t => t.FullName).ToList();
        _from.ItemsSource = names;
        _to.ItemsSource = names;
        _from.SelectedItem = from != null && names.Contains(from, StringComparer.OrdinalIgnoreCase) ? names.First(n => n.Equals(from, StringComparison.OrdinalIgnoreCase)) : names.FirstOrDefault();
        if (to != null && names.FirstOrDefault(n => n.Equals(to, StringComparison.OrdinalIgnoreCase)) is { } toName) _to.SelectedItem = toName;
        _from.SelectionChanged += (_, _) => Update();
        _to.SelectionChanged += (_, _) => Update();
        _likely.IsCheckedChanged += (_, _) => Update();

        var copy = new Button { Content = "Copy SQL" };
        copy.Click += async (_, _) =>
        {
            if (Clipboard != null && _result.Text is { Length: > 0 } text) await Clipboard.SetTextAsync(text);
        };
        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        AddRow(grid, 0, "From:", _from);
        AddRow(grid, 1, "To:", _to);
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "The shortest chain of relationships between two tables, in either direction, and the joins it makes.", TextWrapping = TextWrapping.Wrap },
                grid,
                _likely,
                _result,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { copy, close } }
            }
        };
        Update();
    }

    private static void AddRow(Grid grid, int row, string label, Control control)
    {
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
        Grid.SetRow(l, row);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, 1);
        control.Margin = new Thickness(0, 2);
        grid.Children.Add(l);
        grid.Children.Add(control);
    }

    private void Update()
    {
        if (_from.SelectedItem is not string from || _to.SelectedItem is not string to)
        {
            _result.Text = "";
            return;
        }
        var path = JoinPath.Find(_schema, from, to, _likely.IsChecked == true);
        _result.Text = path switch
        {
            null => $"Nothing joins {from} to {to}{(_likely.IsChecked == true ? "" : " through declared keys; try the implied relationships too")}.",
            [] => "That's the same table.",
            _ => $"-- {path.Count} join{(path.Count == 1 ? "" : "s")}: {from} → {string.Join(" → ", path.Select(p => p.Table))}\n" + JoinPath.Sql(_schema, from, path)
        };
    }
}
