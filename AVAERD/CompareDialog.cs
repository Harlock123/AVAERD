using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AVAERD.Model;

namespace AVAERD;

/// <summary>
/// Database › Compare Databases: pick two databases side by side — A on the left, B on the right, each any engine,
/// server or file — choose what to look at, and compare. On success its <see cref="Result"/> holds the comparison
/// and the dialog closes true; the window shows it. Reading a schema reads the catalogue only, never rows.
/// </summary>
public sealed class CompareDialog : Window
{
    private readonly ConnectionPanel _a = new("Database A (left)");
    private readonly ConnectionPanel _b = new("Database B (right)");
    private readonly CheckBox _indexes = new() { Content = "Compare indexes", IsChecked = true };
    private readonly CheckBox _descriptions = new() { Content = "Compare descriptions / comments", IsChecked = true };
    private readonly Button _compare = new() { Content = "Compare", MinWidth = 100, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _cancel = new() { Content = "Cancel", MinWidth = 88, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _status = new() { Foreground = Look.Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The comparison, once Compare has succeeded; null while the dialog is open or on Cancel.</summary>
    public Comparison? Result { get; private set; }

    public CompareDialog()
    {
        Title = "Compare Databases";
        Width = 820;
        SizeToContent = SizeToContent.Height;
        MinWidth = 680;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        var intro = new TextBlock
        {
            Text = "Compare the structure of two databases — on the same server or different ones. AVAERD reads each catalogue (never any rows) and lists every table, column, key, foreign key, index and description that differs.",
            TextWrapping = TextWrapping.Wrap, Foreground = Look.Dim, Margin = new(0, 0, 0, 10)
        };

        var panels = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        Grid.SetColumn(_a, 0);
        Grid.SetColumn(_b, 2);
        panels.Children.Add(_a);
        panels.Children.Add(_b);

        var options = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 20, Margin = new(0, 12, 0, 0),
            Children = { new TextBlock { Text = "Include:", Foreground = Look.Dim, VerticalAlignment = VerticalAlignment.Center }, _indexes, _descriptions }
        };

        var buttons = new DockPanel { Margin = new(0, 14, 0, 0) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(_compare);
        right.Children.Add(_cancel);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        buttons.Children.Add(_status);

        Content = new StackPanel
        {
            Margin = new(16),
            Children = { intro, panels, options, buttons }
        };

        _a.Changed += UpdateReady;
        _b.Changed += UpdateReady;
        _compare.Click += async (_, _) => await RunAsync();
        _cancel.Click += (_, _) => Close(false);
        UpdateReady();
    }

    private void UpdateReady() => _compare.IsEnabled = _a.IsReady && _b.IsReady;

    private async Task RunAsync()
    {
        if (!_a.IsReady) { Status("Fill in database A first.", error: true); return; }
        if (!_b.IsReady) { Status("Fill in database B first.", error: true); return; }

        _compare.IsEnabled = false;
        var options = new CompareOptions { Indexes = _indexes.IsChecked == true, Descriptions = _descriptions.IsChecked == true };
        try
        {
            Status("Reading database A…");
            var a = await ReadAsync(_a, "A");
            Status("Reading database B…");
            var b = await ReadAsync(_b, "B");
            Status("Comparing…");
            Result = await Task.Run(() => SchemaCompare.Compare(a, b, options));
            Close(true);
        }
        catch (ReadFailure ex)
        {
            (ex.Side == "A" ? _a : _b).SetStatus(ex.InnerException!.Message, error: true);
            Status($"Couldn't read database {ex.Side}.", error: true);
            _compare.IsEnabled = true;
        }
    }

    private static async Task<Schema> ReadAsync(ConnectionPanel panel, string side)
    {
        var engine = panel.Engine;
        var cs = panel.ConnectionString;
        try
        {
            return await Task.Run(() => SchemaReader.Read(engine, cs));
        }
        catch (Exception ex)
        {
            throw new ReadFailure(side, ex);
        }
    }

    private void Status(string text, bool error = false)
    {
        _status.Text = text;
        _status.Foreground = error ? Look.Warning : Look.Dim;
    }

    private sealed class ReadFailure(string side, Exception inner) : Exception(inner.Message, inner)
    {
        public string Side => side;
    }
}
