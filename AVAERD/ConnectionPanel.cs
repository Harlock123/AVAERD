using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Primitives;
using AVAERD.Model;

namespace AVAERD;

/// <summary>
/// One database's connection, chosen the way the Connect dialog does it but as a reusable panel: engine, server or
/// file, credentials and database, with Browse, a database list and a Test button. Used side by side in
/// <see cref="CompareDialog"/>. Builds the connection string through <see cref="Db.BuildConnectionString"/>, the
/// same as the dialog; it never stores it anywhere or saves a password.
/// </summary>
public sealed class ConnectionPanel : UserControl
{
    private readonly ComboBox _engine = new()
    {
        ItemsSource = new[] { "SQL Server", "PostgreSQL", "SQLite" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly TextBox _server = new() { Watermark = "server or host" };
    private readonly Button _browse = new() { Content = "Browse…", Margin = new(6, 0, 0, 0) };
    private readonly ComboBox _auth = new()
    {
        ItemsSource = new[] { "Windows Authentication", "SQL Server Authentication" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly TextBox _user = new() { Watermark = "username" };
    private readonly TextBox _password = new() { Watermark = "password", PasswordChar = '•' };
    private readonly ComboBox _database = new() { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _refresh = new() { Content = "List", Margin = new(6, 0, 0, 0) };
    private readonly Button _test = new() { Content = "Test" };
    private readonly TextBlock _status = new() { Foreground = Look.Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private readonly StackPanel _authRow;
    private readonly StackPanel _userRow;
    private readonly StackPanel _passwordRow;
    private readonly StackPanel _databaseRow;

    /// <summary>Raised whenever a field changes, so the dialog can re-enable Compare.</summary>
    public event Action? Changed;

    public ConnectionPanel(string title)
    {
        var heading = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15, Margin = new(0, 0, 0, 6) };

        _authRow = Row("Authentication:", _auth);
        _userRow = Row("Username:", _user);
        _passwordRow = Row("Password:", _password);
        _databaseRow = Row("Database:", WithButton(_database, _refresh));

        var panel = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                heading,
                Row("Engine:", _engine),
                Row("Server / File:", WithButton(_server, _browse)),
                _authRow,
                _userRow,
                _passwordRow,
                _databaseRow,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 2, 0, 0),
                    Children = { _test, _status }
                }
            }
        };
        Content = new Border
        {
            BorderBrush = Look.Border, BorderThickness = new(1), CornerRadius = new(4), Padding = new(12),
            Background = Look.Sheet, Child = panel
        };

        _engine.SelectionChanged += (_, _) => { ApplyEngine(); Notify(); };
        _auth.SelectionChanged += (_, _) => { ApplyEngine(); Notify(); };
        _server.TextChanged += (_, _) => Notify();
        _user.TextChanged += (_, _) => Notify();
        _password.TextChanged += (_, _) => Notify();
        // An editable ComboBox carries its typed value in Text and its picked value in SelectedItem.
        _database.PropertyChanged += (_, ev) =>
        {
            if (ev.Property == ComboBox.TextProperty || ev.Property == SelectingItemsControl.SelectedItemProperty) Notify();
        };
        _browse.Click += async (_, _) => await BrowseAsync();
        _refresh.Click += async (_, _) => await ListDatabasesAsync();
        _test.Click += async (_, _) => await TestAsync();

        ApplyEngine();
    }

    public DbEngine Engine => _engine.SelectedIndex switch { 1 => DbEngine.PostgreSql, 2 => DbEngine.Sqlite, _ => DbEngine.SqlServer };

    private bool IntegratedSecurity => Engine == DbEngine.SqlServer && _auth.SelectedIndex == 0;

    /// <summary>The connection string from the fields, or "" when there's no server or file yet.</summary>
    public string ConnectionString => Db.BuildConnectionString(
        Engine, _server.Text ?? "", _database.Text ?? "", _user.Text ?? "", _password.Text ?? "", IntegratedSecurity);

    public bool IsReady => !string.IsNullOrWhiteSpace(ConnectionString);

    public void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.Foreground = error ? Look.Warning : Look.Dim;
    }

    private void Notify()
    {
        _status.Text = "";
        Changed?.Invoke();
    }

    /// <summary>Shows only the fields the chosen engine uses.</summary>
    private void ApplyEngine()
    {
        var e = Engine;
        _browse.Content = e == DbEngine.Sqlite ? "Choose…" : "Browse…";
        _browse.IsVisible = e != DbEngine.PostgreSql;
        _server.Watermark = e switch { DbEngine.Sqlite => "database file", DbEngine.PostgreSql => "host or host:port", _ => "server name" };
        _authRow.IsVisible = e == DbEngine.SqlServer;
        var credentials = e == DbEngine.PostgreSql || (e == DbEngine.SqlServer && _auth.SelectedIndex == 1);
        _userRow.IsVisible = e != DbEngine.Sqlite;
        _passwordRow.IsVisible = e != DbEngine.Sqlite;
        _databaseRow.IsVisible = e != DbEngine.Sqlite;
        _user.IsEnabled = credentials;
        _password.IsEnabled = credentials;
    }

    private async Task BrowseAsync()
    {
        if (Engine != DbEngine.Sqlite) return; // SQL Server network browse lives in the Connect dialog; here, type the name.
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a SQLite Database",
            FileTypeFilter = [new FilePickerFileType("SQLite databases") { Patterns = ["*.db", "*.sqlite", "*.sqlite3", "*.db3"] }, FilePickerFileTypes.All]
        });
        if (files is [var f] && f.TryGetLocalPath() is { } path) { _server.Text = path; Notify(); }
    }

    private async Task ListDatabasesAsync()
    {
        if (Engine == DbEngine.Sqlite) return;
        if (!IsReady) { SetStatus("Enter the server first.", error: true); return; }
        SetStatus("Listing databases…");
        _refresh.IsEnabled = false;
        try
        {
            var engine = Engine;
            var cs = ConnectionString;
            var names = await Task.Run(() => Db.ListDatabases(engine, cs));
            _database.ItemsSource = names;
            SetStatus(names.Count > 0 ? $"{names.Count} database{(names.Count == 1 ? "" : "s")}." : "No databases found.");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, error: true);
        }
        finally { _refresh.IsEnabled = true; }
    }

    /// <summary>Tries the connection; true and a tick on success, the provider's message on failure.</summary>
    public async Task<bool> TestAsync()
    {
        if (!IsReady) { SetStatus("Nothing to test yet.", error: true); return false; }
        SetStatus("Testing…");
        _test.IsEnabled = false;
        try
        {
            var engine = Engine;
            var cs = ConnectionString;
            await Task.Run(() => Db.Test(engine, cs));
            SetStatus("Connected.");
            return true;
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, error: true);
            return false;
        }
        finally { _test.IsEnabled = true; }
    }

    // ---------- little layout helpers ----------

    private static StackPanel Row(string label, Control field) => new()
    {
        Spacing = 2,
        Children =
        {
            new TextBlock { Text = label, Foreground = Look.Dim, FontSize = 12 },
            field
        }
    };

    private static Control WithButton(Control field, Button button)
    {
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        DockPanel.SetDock(button, Dock.Right);
        return new DockPanel { LastChildFill = true, Children = { button, field } };
    }
}
