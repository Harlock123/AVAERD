using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform.Storage;
using AVAERD.Diagram;
using AVAERD.Export;
using AVAERD.Model;

namespace AVAERD;

public partial class MainWindow : Window
{
    private ErdDiagram? _diagram;
    private readonly Settings _settings = Settings.Load();
    private DbEngine? _engine;
    private string _connection = "";
    private string? _path;
    private bool _dirty;
    private bool _fitPending;

    private readonly Stack<DiagramState> _undo = new();
    private readonly Stack<DiagramState> _redo = new();

    public MainWindow()
    {
        InitializeComponent();
        foreach (var (name, colour) in Settings.ImpliedColours)
        {
            var item = new MenuItem
            {
                Header = name, ToggleType = MenuItemToggleType.Radio, GroupName = "impliedColour", Tag = colour,
                IsChecked = colour.Equals(_settings.ImpliedColour, StringComparison.OrdinalIgnoreCase),
                Icon = new Avalonia.Controls.Shapes.Rectangle { Width = 14, Height = 4, Fill = new ImmutableSolidColorBrush(Color.Parse(colour)) },
            };
            item.Click += ImpliedColour_Click;
            mnuImpliedColour.Items.Add(item);
        }
        FillThemeMenu();
        Background = Look.Window;
        Foreground = Look.Text;
        mnuMain.Background = Look.Bar;
        bdrStatus.Background = Look.Bar;
        bdrStatus.BorderBrush = Look.Border;
        bdrTables.Background = Look.Bar;
        scrDetails.Background = Look.Bar;
        UseTheme(_settings.Theme);
        canvas.SelectionChanged += OnSelectionChanged;
        canvas.Editing += Checkpoint;
        canvas.Edited += () => MarkDirty();
        canvas.ZoomChanged += z => txtZoom.Text = $"{z:0}%";
        canvas.LayoutUpdated += (_, _) =>
        {
            if (!_fitPending || canvas.Bounds.Width < 10) return;
            _fitPending = false;
            canvas.ZoomToFit();
        };
        ShowDetails(null);
        UpdateTitle();
    }

    // ---------- Opening ----------

    private async void Connect_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionStringDialog(_engine ?? DbEngine.SqlServer);
        if (await dialog.ShowDialog<bool?>(this) == true && !string.IsNullOrWhiteSpace(dialog.ResultConnectionString))
            await LoadDatabaseAsync(dialog.ResultEngine, dialog.ResultConnectionString);
    }

    private async void OpenSqlite_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a SQLite Database",
            FileTypeFilter = [new FilePickerFileType("SQLite databases") { Patterns = ["*.db", "*.sqlite", "*.sqlite3", "*.db3"] }, FilePickerFileTypes.All]
        });
        if (files is [var f] && f.TryGetLocalPath() is { } path)
            await LoadDatabaseAsync(DbEngine.Sqlite, Db.SqliteFile(path));
    }

    private async void OpenDiagram_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a Diagram",
            FileTypeFilter = [new FilePickerFileType("AVAERD diagrams") { Patterns = ["*.erd"] }]
        });
        if (files is [var f] && f.TryGetLocalPath() is { } path)
            await OpenPathAsync(path);
    }

    /// <summary>Opens a saved diagram (.erd) or a SQLite database file.</summary>
    public async Task OpenPathAsync(string path)
    {
        if (Db.IsSqliteFile(path))
        {
            await LoadDatabaseAsync(DbEngine.Sqlite, Db.SqliteFile(path));
            return;
        }
        try
        {
            var (diagram, connection) = ErdDiagram.FromJson(await File.ReadAllTextAsync(path));
            _engine = diagram.Schema.Engine.Length > 0 ? Db.ParseEngine(diagram.Schema.Engine) : null;
            _connection = connection;
            _path = path;
            Show(diagram);
            Status($"Opened {Path.GetFileName(path)}: {Summary(diagram.Schema)}. Saved {diagram.Schema.ReadAt.ToLocalTime():g}; Database › Refresh Schema reads it again.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or ArgumentException)
        {
            await Dialogs.MessageAsync(this, "Couldn't open the diagram", ex.Message);
        }
    }

    private async Task LoadDatabaseAsync(DbEngine engine, string connection)
    {
        if (!await ConfirmDiscardAsync()) return;
        Status($"Reading the schema of {Db.Describe(engine, connection)}…");
        try
        {
            var schema = await Task.Run(() => SchemaReader.Read(engine, connection));
            _engine = engine;
            _connection = connection;
            _path = null;
            Show(new ErdDiagram(schema) { ShowLikely = false });
            Status($"{schema.Source}: {Summary(schema)}.{ImpliedHint(schema)}");
        }
        catch (Exception ex)
        {
            Status("Couldn't read the schema.");
            await Dialogs.MessageAsync(this, "Couldn't read the database", ex.Message);
        }
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        var connection = _connection;
        var engine = _engine ?? DbEngine.SqlServer;
        // A saved diagram keeps its connection without the password: ask for it again when it had one.
        if (connection.Length == 0 || NeedsPassword(engine, connection))
        {
            var dialog = new ConnectionStringDialog(engine);
            if (await dialog.ShowDialog<bool?>(this) != true || string.IsNullOrWhiteSpace(dialog.ResultConnectionString)) return;
            (engine, connection) = (dialog.ResultEngine, dialog.ResultConnectionString);
        }
        Status("Reading the schema again…");
        try
        {
            var schema = await Task.Run(() => SchemaReader.Read(engine, connection));
            var before = _diagram.Schema.Tables.Select(t => t.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Checkpoint();
            _diagram.Refresh(schema);
            _engine = engine;
            _connection = connection;
            var added = schema.Tables.Count(t => !before.Contains(t.FullName));
            var removed = before.Count(b => schema.Find(b) == null);
            Changed();
            Status($"Refreshed: {Summary(schema)}. {added} new, {removed} gone.");
        }
        catch (Exception ex)
        {
            Status("Couldn't read the schema.");
            await Dialogs.MessageAsync(this, "Couldn't read the database", ex.Message);
        }
    }

    private static bool NeedsPassword(DbEngine engine, string cs) => engine switch
    {
        DbEngine.Sqlite => false,
        DbEngine.SqlServer => !(cs.Contains("Integrated Security=True", StringComparison.OrdinalIgnoreCase) || cs.Contains("Trusted_Connection=True", StringComparison.OrdinalIgnoreCase)) &&
                              !cs.Contains("Password", StringComparison.OrdinalIgnoreCase),
        _ => !cs.Contains("Password", StringComparison.OrdinalIgnoreCase)
    };

    private void Show(ErdDiagram diagram)
    {
        _diagram = diagram;
        diagram.Filter = CurrentFilter();
        diagram.ImpliedColour = _settings.ImpliedColour;
        _undo.Clear();
        _redo.Clear();
        _dirty = false;
        canvas.Diagram = diagram;
        mnuAllColumns.IsChecked = diagram.Detail == Detail.AllColumns;
        mnuKeysOnly.IsChecked = diagram.Detail == Detail.KeysOnly;
        mnuNameOnly.IsChecked = diagram.Detail == Detail.NameOnly;
        mnuShowTypes.IsChecked = diagram.ShowTypes;
        mnuShowRowCounts.IsChecked = diagram.ShowRowCounts;
        mnuShowLikely.IsChecked = diagram.ShowLikely;
        UpdateImpliedMenus();
        FillTables();
        ShowDetails(null);
        UpdateTitle();
        _fitPending = true;
        canvas.InvalidateMeasure();
        if (canvas.Bounds.Width >= 10)
        {
            _fitPending = false;
            canvas.ZoomToFit();
        }
    }

    private static string Summary(Schema s) =>
        $"{Count(s.Tables.Count(t => !t.IsView), "table")}, {Count(s.Tables.Count(t => t.IsView), "view")}, {Count(s.Relationships.Count(r => !r.Inferred), "foreign key")}" +
        (s.Relationships.Any(r => r.Inferred) ? $", {Count(s.Relationships.Count(r => r.Inferred), "implied relationship")} not declared" : "");

    private string ImpliedHint(Schema s) =>
        _diagram is { ShowLikely: false } && s.Relationships.Any(r => r.Inferred) ? " View › Show Implied Relationships (Ctrl+I) draws them." : "";

    private static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    // ---------- Saving and exporting ----------

    private async void Save_Click(object? sender, RoutedEventArgs e) => await SaveAsync(_path);

    private async void SaveAs_Click(object? sender, RoutedEventArgs e) => await SaveAsync(null);

    private async Task<bool> SaveAsync(string? path)
    {
        if (_diagram == null) return false;
        path ??= await PickSaveAsync("Save the Diagram", "AVAERD diagram", "erd");
        if (path == null) return false;
        try
        {
            await File.WriteAllTextAsync(path, _diagram.ToJson(_engine, _connection));
            _path = path;
            _dirty = false;
            UpdateTitle();
            Status($"Saved {Path.GetFileName(path)} (the connection is saved without its password).");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.MessageAsync(this, "Couldn't save", ex.Message);
            return false;
        }
    }

    private async void ExportSvg_Click(object? sender, RoutedEventArgs e) =>
        await ExportAsync("SVG image", "svg", path => File.WriteAllText(path, SvgExport.Write(_diagram!)));

    private async void ExportPng_Click(object? sender, RoutedEventArgs e) =>
        await ExportAsync("PNG image", "png", path => SceneRenderer.SavePng(_diagram!, path));

    private async void ExportMermaid_Click(object? sender, RoutedEventArgs e) =>
        await ExportAsync("Mermaid diagram", "mmd", path => File.WriteAllText(path, MermaidExport.Write(_diagram!)));

    private async void ExportMarkdown_Click(object? sender, RoutedEventArgs e) =>
        await ExportAsync("Markdown", "md", path => File.WriteAllText(path, MarkdownExport.Write(_diagram!)));

    private async void CopyMermaid_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null || Clipboard == null) return;
        await Clipboard.SetTextAsync(MermaidExport.Write(_diagram));
        Status("Copied the visible tables as a Mermaid erDiagram.");
    }

    private async Task ExportAsync(string kind, string extension, Action<string> write)
    {
        if (_diagram == null) return;
        var path = await PickSaveAsync($"Export as {kind}", kind, extension);
        if (path == null) return;
        try
        {
            write(path);
            Status($"Exported {Path.GetFileName(path)} ({_diagram.VisibleTables.Count()} tables).");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Couldn't export", ex.Message);
        }
    }

    private async Task<string?> PickSaveAsync(string title, string kind, string extension)
    {
        var name = _path != null ? Path.GetFileNameWithoutExtension(_path) : SafeName(_diagram?.Schema.Source ?? "diagram");
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = $"{name}.{extension}",
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(kind) { Patterns = [$"*.{extension}"] }]
        });
        return file?.TryGetLocalPath();
    }

    private static string SafeName(string s)
    {
        var name = new string(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray()).Trim('_', '.');
        return name.Length == 0 ? "diagram" : name;
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!_dirty || _diagram == null) return true;
        var answer = await Dialogs.AskAsync(this, "Unsaved changes", "The diagram has changes that aren't saved. Save them first?", "Save", "Don't Save", "Cancel");
        return answer switch { 0 => await SaveAsync(_path), 1 => true, _ => false };
    }

    private bool _closingConfirmed;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closingConfirmed || !_dirty) return;
        e.Cancel = true;
        if (await ConfirmDiscardAsync())
        {
            _closingConfirmed = true;
            Close();
        }
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    // ---------- Changes and undo ----------

    private void Checkpoint()
    {
        if (_diagram == null) return;
        _undo.Push(_diagram.Snapshot());
        _redo.Clear();
    }

    private void MarkDirty()
    {
        _dirty = true;
        UpdateTitle();
    }

    /// <summary>After any change to the diagram: redraw, refill the list, and note the unsaved change.</summary>
    private void Changed()
    {
        UpdateImpliedMenus();
        canvas.Invalidate();
        FillTables();
        ShowDetails(canvas.Selected);
        MarkDirty();
    }

    private void Undo_Click(object? sender, RoutedEventArgs e) => Step(_undo, _redo, "Undid");

    private void Redo_Click(object? sender, RoutedEventArgs e) => Step(_redo, _undo, "Redid");

    private void Step(Stack<DiagramState> from, Stack<DiagramState> to, string verb)
    {
        if (_diagram == null || from.Count == 0) return;
        to.Push(_diagram.Snapshot());
        _diagram.Restore(from.Pop());
        mnuAllColumns.IsChecked = _diagram.Detail == Detail.AllColumns;
        mnuKeysOnly.IsChecked = _diagram.Detail == Detail.KeysOnly;
        mnuNameOnly.IsChecked = _diagram.Detail == Detail.NameOnly;
        mnuShowTypes.IsChecked = _diagram.ShowTypes;
        mnuShowRowCounts.IsChecked = _diagram.ShowRowCounts;
        mnuShowLikely.IsChecked = _diagram.ShowLikely;
        Changed();
        Status($"{verb} a change.");
    }

    private void UpdateTitle() =>
        Title = _diagram == null ? "AVAERD" : $"{(_path != null ? Path.GetFileName(_path) : _diagram.Schema.Source)}{(_dirty ? " •" : "")} — AVAERD";

    private void Status(string text) => txtStatus.Text = text;

    // ---------- View ----------

    private void Arrange_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        Checkpoint();
        AutoLayout.Arrange(_diagram);
        Changed();
        canvas.ZoomToFit();
    }

    private void ZoomFit_Click(object? sender, RoutedEventArgs e) => canvas.ZoomToFit();
    private void ZoomIn_Click(object? sender, RoutedEventArgs e) => canvas.ZoomBy(1.25);
    private void ZoomOut_Click(object? sender, RoutedEventArgs e) => canvas.ZoomBy(0.8);
    private void ZoomReset_Click(object? sender, RoutedEventArgs e) => canvas.ResetZoom();

    private void Detail_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null || sender is not MenuItem { Tag: string tag }) return;
        var detail = Enum.Parse<Detail>(tag);
        if (detail == _diagram.Detail) return;
        Checkpoint();
        _diagram.Detail = detail;
        // Boxes change height: lay out again so they don't overlap.
        AutoLayout.Arrange(_diagram);
        Changed();
        canvas.ZoomToFit();
    }

    private void ShowTypes_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        Checkpoint();
        _diagram.ShowTypes = mnuShowTypes.IsChecked;
        Changed();
    }

    private void ShowRowCounts_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        Checkpoint();
        _diagram.ShowRowCounts = mnuShowRowCounts.IsChecked;
        Changed();
    }

    private void ImpliedColour_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string colour }) return;
        _settings.ImpliedColour = colour;
        _settings.Save();
        foreach (var item in mnuImpliedColour.Items.OfType<MenuItem>()) item.IsChecked = Equals(item.Tag, colour);
        if (_diagram == null) return;
        _diagram.ImpliedColour = colour;
        canvas.Invalidate();
        ShowDetails(canvas.Selected);
        if (!_diagram.ShowLikely) Status("Implied relationships are hidden: View › Show Implied Relationships (Ctrl+I) draws them in this colour.");
    }

    private void ShowLikely_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        // A click on the menu has already ticked it; the Ctrl+I hot key hasn't.
        var show = mnuShowLikely.IsChecked;
        if (show == _diagram.ShowLikely) show = !show;
        Checkpoint();
        _diagram.ShowLikely = show;
        mnuShowLikely.IsChecked = show;
        Changed();
        var n = _diagram.VisibleRelationships.Count(r => r.Inferred);
        Status(show
            ? $"Showing {Count(n, "implied relationship")}, dashed in their own colour: columns named like another table's key that the database doesn't declare." +
              (_diagram.ImpliedCandidates().Count > 0 ? " Keep them all, or pick which to keep with View › Review Implied Relationships (Ctrl+Shift+I)." : "")
            : "Implied relationships hidden: only declared foreign keys are drawn.");
    }

    /// <summary>Review and Script work on implied relationships, so they're there only while those are shown.</summary>
    private void UpdateImpliedMenus()
    {
        var on = _diagram is { ShowLikely: true };
        mnuReviewImplied.IsEnabled = on && _diagram!.ImpliedCandidates().Count > 0;
        mnuScriptKeys.IsEnabled = on && _diagram!.AcceptedImplied().Count > 0;
    }

    private async void ReviewImplied_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram is not { ShowLikely: true } || _diagram.ImpliedCandidates().Count == 0) return;
        var review = new ReviewImpliedWindow(_diagram);
        await review.ShowDialog(this);
        if (review.Keep is not { } keep) return;
        var before = _diagram.Rejected.Select(ErdDiagram.KeyOf).ToHashSet();
        var after = _diagram.ImpliedCandidates().Select(ErdDiagram.KeyOf).Where(k => !keep.Contains(k)).ToHashSet();
        if (before.SetEquals(after))
        {
            Status("No change to the implied relationships.");
            return;
        }
        Checkpoint();
        _diagram.Review(keep);
        Changed();
        Status($"Keeping {Count(_diagram.AcceptedImplied().Count, "implied relationship")}; {Count(_diagram.Rejected.Count, "turned down")}, left out of the diagram, exports and scripts.");
    }

    private async void ScriptKeys_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram is not { ShowLikely: true }) return;
        var keys = _diagram.AcceptedImplied();
        if (keys.Count == 0) return;
        var name = _path != null ? Path.GetFileNameWithoutExtension(_path) : SafeName(_diagram.Schema.Source);
        await new KeyScriptWindow(_diagram.Schema, keys, $"{name}-implied-keys.sql").ShowDialog(this);
    }

    // ---------- The table list ----------

    private bool _filling;

    private void FillTables()
    {
        _filling = true;
        lstTables.Items.Clear();
        if (_diagram != null)
        {
            var filter = _diagram.Filter;
            foreach (var t in _diagram.Schema.Tables)
            {
                if (filter != null && !filter.Matches(t)) continue;
                var check = new CheckBox
                {
                    // A TextBlock, not a string: a string content treats "_" as an access key and hides it.
                    Content = new TextBlock { Text = (t.Schema is "main" or "dbo" or "public" ? t.Name : t.FullName) + (t.IsView ? " (view)" : "") },
                    IsChecked = !_diagram.Hidden.Contains(t.FullName),
                    Tag = t.FullName,
                    FontSize = 13,
                    Padding = new Thickness(4, 0),
                    MinHeight = 24,
                };
                check.IsCheckedChanged += TableCheck_Changed;
                lstTables.Items.Add(new ListBoxItem { Content = check, Tag = t.FullName, Padding = new Thickness(4, 1) });
            }
            var shown = _diagram.VisibleTables.Count();
            txtCounts.Text = filter != null
                ? $"{shown} of {_diagram.Schema.Tables.Count} shown: only listed tables are drawn while the filter has text. Arrange lays out just these."
                : $"{shown} of {_diagram.Schema.Tables.Count} shown. Drag tables to move them; drag the background to pan; the wheel zooms.";
            SelectInList(canvas.Selected);
        }
        _filling = false;
    }

    private void SelectInList(string? table)
    {
        var was = _filling;
        _filling = true;
        lstTables.SelectedItem = lstTables.Items.OfType<ListBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, table, StringComparison.OrdinalIgnoreCase));
        if (lstTables.SelectedItem != null) lstTables.ScrollIntoView(lstTables.SelectedItem);
        _filling = was;
    }

    private void TableCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_filling || _diagram == null || sender is not CheckBox { Tag: string table } check) return;
        Checkpoint();
        if (check.IsChecked == true) _diagram.Hidden.Remove(table);
        else _diagram.Hidden.Add(table);
        if (check.IsChecked != true && string.Equals(canvas.Selected, table, StringComparison.OrdinalIgnoreCase)) canvas.Selected = null;
        canvas.Invalidate();
        txtCounts.Text = $"{_diagram.VisibleTables.Count()} of {_diagram.Schema.Tables.Count} shown.";
        MarkDirty();
    }

    private TableFilter? CurrentFilter() => new TableFilter(txtFilter.Text) is { IsEmpty: false } f ? f : null;

    /// <summary>The filter decides what the diagram draws, as well as what the list lists.</summary>
    private void Filter_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_diagram == null)
        {
            FillTables();
            return;
        }
        _diagram.Filter = CurrentFilter();
        if (canvas.Selected != null && !_diagram.IsVisible(canvas.Selected)) canvas.Selected = null;
        FillTables();
        UpdateImpliedMenus();
        canvas.Invalidate();
        ShowDetails(canvas.Selected);
        canvas.ZoomToFit();
    }

    private void Find_Click(object? sender, RoutedEventArgs e)
    {
        txtFilter.Focus();
        txtFilter.SelectAll();
    }

    private void Tables_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_filling || _diagram == null || lstTables.SelectedItem is not ListBoxItem { Tag: string table }) return;
        if (_diagram.Hidden.Contains(table))
        {
            ShowDetails(table);
            return;
        }
        canvas.Selected = table;
        canvas.CenterOn(table);
    }

    private void SetHidden(Func<Table, bool> hide)
    {
        if (_diagram == null) return;
        Checkpoint();
        // While the filter has text, only the listed tables change; the others keep their ticks for when it's cleared.
        foreach (var t in _diagram.Schema.Tables.Where(t => _diagram.Filter == null || _diagram.Filter.Matches(t)))
            if (hide(t)) _diagram.Hidden.Add(t.FullName);
            else _diagram.Hidden.Remove(t.FullName);
        if (canvas.Selected != null && _diagram.Hidden.Contains(canvas.Selected)) canvas.Selected = null;
        Changed();
    }

    private void ShowAll_Click(object? sender, RoutedEventArgs e) => SetHidden(_ => false);

    private void HideAll_Click(object? sender, RoutedEventArgs e) => SetHidden(_ => true);

    private void OnlyNeighbours_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null || canvas.Selected is not { } selected)
        {
            Status("Select a table first: Only Neighbours shows it and the tables it joins to.");
            return;
        }
        // Its neighbours may not match the filter, so it gives way: this picks the tables itself.
        if (_diagram.Filter != null) txtFilter.Text = "";
        var keep = _diagram.Schema.RelationshipsOf(selected).Where(r => _diagram.ShowLikely || !r.Inferred)
            .SelectMany(r => new[] { r.FromTable, r.ToTable }).Append(selected).ToHashSet(StringComparer.OrdinalIgnoreCase);
        SetHidden(t => !keep.Contains(t.FullName));
        AutoLayout.Arrange(_diagram);
        canvas.Invalidate();
        canvas.ZoomToFit();
        canvas.Selected = selected;
    }

    // ---------- Details of the selected table ----------

    private void OnSelectionChanged(string? table)
    {
        ShowDetails(table);
        SelectInList(table);
    }

    private void ShowDetails(string? fullName)
    {
        pnlDetails.Children.Clear();
        var table = fullName != null ? _diagram?.Schema.Find(fullName) : null;
        if (_diagram == null || table == null)
        {
            pnlDetails.Children.Add(new TextBlock
            {
                Text = _diagram == null
                    ? "No diagram yet.\n\nFile › Connect to a Database reads SQL Server, PostgreSQL or SQLite. File › Open a SQLite File opens one directly (try samples/shop.db)."
                    : "Click a table to see its columns and relationships here.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75
            });
            return;
        }
        var s = _diagram.Schema;
        pnlDetails.Children.Add(new SelectableTextBlock { Text = table.FullName, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        pnlDetails.Children.Add(new TextBlock
        {
            Text = (table.IsView ? "View" : "Table") + $" · {table.Columns.Count} columns" + (table.RowCount is { } rows ? $" · about {rows:N0} rows" : "") +
                   (!table.IsView && !table.Columns.Any(c => c.PrimaryKey) ? " · no primary key" : ""),
            Opacity = 0.7,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        });
        if (table.Description is { Length: > 0 } about)
            pnlDetails.Children.Add(new SelectableTextBlock { Text = about, TextWrapping = TextWrapping.Wrap, FontSize = 13, FontStyle = FontStyle.Italic, Margin = new Thickness(0, 0, 0, 8) });

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        var marks = _diagram.KeyMarks(table);
        var row = 0;
        foreach (var c in table.Columns)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var mark = marks.TryGetValue(c.Name, out var m) ? m : ("", KeyKind.Primary);
            AddCell(grid, row, 0, mark.Item1, 11, mark.Item2 switch
            {
                KeyKind.Primary => Look.Value,
                KeyKind.Foreign => Look.Link,
                _ => new ImmutableSolidColorBrush(Color.Parse(_settings.ImpliedColour))
            }, FontWeight.Bold);
            AddCell(grid, row, 1, c.Name, 13, null, c.PrimaryKey ? FontWeight.SemiBold : FontWeight.Normal);
            AddCell(grid, row, 2, c.Type + (c.Nullable ? " null" : ""), 11, Look.Dim, FontWeight.Normal);
            row++;
            // The column's description, under its name.
            if (c.Description is { Length: > 0 } note)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var text = new SelectableTextBlock { Text = note, FontSize = 11, Foreground = Look.Dim, TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic, Margin = new Thickness(0, 0, 8, 3) };
                Grid.SetRow(text, row++);
                Grid.SetColumn(text, 1);
                Grid.SetColumnSpan(text, 2);
                grid.Children.Add(text);
            }
        }
        pnlDetails.Children.Add(grid);

        var unique = table.UniqueKeys.Where(k => !k.All(c => table.Column(c)?.PrimaryKey == true)).ToList();
        if (unique.Count > 0)
            pnlDetails.Children.Add(new TextBlock { Text = "Unique: " + string.Join("; ", unique.Select(k => string.Join(", ", k))), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });

        if (table.Indexes is { Count: > 0 } indexes)
        {
            pnlDetails.Children.Add(new TextBlock { Text = "Indexes", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
            foreach (var index in indexes)
                pnlDetails.Children.Add(new SelectableTextBlock
                {
                    Text = $"{index.Name}: {string.Join(", ", index.Columns)}" +
                           (index.Primary ? "  (primary key)" : index.Unique ? "  (unique)" : "") + (index.Partial ? "  (partial)" : ""),
                    FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 1, 0, 1)
                });
            pnlDetails.Children.Add(new Border { Height = 6 });
        }

        var outgoing = s.Relationships.Where(r => (_diagram.ShowLikely || !r.Inferred) && r.FromTable.Equals(table.FullName, StringComparison.OrdinalIgnoreCase)).ToList();
        var incoming = s.Relationships.Where(r => (_diagram.ShowLikely || !r.Inferred) && r.ToTable.Equals(table.FullName, StringComparison.OrdinalIgnoreCase)).ToList();
        AddRelationships("Refers to", outgoing, r => r.ToTable, r => $"{string.Join(", ", r.FromColumns)} → {Short(r.ToTable)}.{string.Join(", ", r.ToColumns)}");
        AddRelationships("Referred to by", incoming, r => r.FromTable, r => $"{Short(r.FromTable)}.{string.Join(", ", r.FromColumns)}{(s.IsOneToOne(r) ? "  (one-to-one)" : "")}");
        if (outgoing.Count + incoming.Count == 0)
            pnlDetails.Children.Add(new TextBlock { Text = _diagram.ShowLikely || !s.Relationships.Any(r => r.Inferred && (r.FromTable.Equals(table.FullName, StringComparison.OrdinalIgnoreCase) || r.ToTable.Equals(table.FullName, StringComparison.OrdinalIgnoreCase))) ? "No relationships, declared or implied." : "No declared relationships. View › Show Implied Relationships (Ctrl+I) shows the ones its column names imply.", Opacity = 0.7, FontSize = 12 });
    }

    private static string Short(string fullName) => fullName.Split('.', 2) is [var schema, var name] && schema is "main" or "dbo" or "public" ? name : fullName;

    private void AddRelationships(string heading, List<Relationship> list, Func<Relationship, string> target, Func<Relationship, string> text)
    {
        if (list.Count == 0) return;
        pnlDetails.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 2) });
        foreach (var r in list)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = text(r) + (r.Inferred ? "  (implied, not declared)" : ""), TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 3),
                Margin = new Thickness(0, 1),
                Background = Brushes.Transparent,
            };
            ToolTip.SetTip(button, r.Name + (r.Inferred ? "\nGuessed from the column's name; the database doesn't declare it." : ""));
            var to = target(r);
            button.Click += (_, _) =>
            {
                if (_diagram == null) return;
                if (_diagram.Hidden.Remove(to)) Changed();
                canvas.Selected = to;
                canvas.CenterOn(to);
            };
            pnlDetails.Children.Add(button);
        }
    }

    private static void AddCell(Grid grid, int row, int column, string text, double size, IBrush? brush, FontWeight weight)
    {
        var cell = new SelectableTextBlock { Text = text, FontSize = size, FontWeight = weight, Margin = new Thickness(0, 1, 8, 1), VerticalAlignment = VerticalAlignment.Center };
        if (brush != null) cell.Foreground = brush;
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
    }

    // ---------- Join paths and help ----------

    private HealthWindow? _health;
    private CompareWindow? _compare;

    /// <summary>Database › Check Schema Health: a window beside this one; clicking a finding shows its table.</summary>
    private void Health_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        _health?.Close();
        _health = new HealthWindow(_diagram, GoTo);
        _health.Closed += (_, _) => _health = null;
        _health.Show(this);
    }

    /// <summary>Shows a table: unhides it if need be, chooses it and scrolls it into view.</summary>
    private void GoTo(string table)
    {
        if (_diagram == null || _diagram.Schema.Find(table) is not { } t) return;
        if (!_diagram.IsVisible(t.FullName))
        {
            if (_diagram.Filter != null) txtFilter.Text = "";
            if (_diagram.Hidden.Remove(t.FullName)) Changed();
        }
        canvas.Selected = t.FullName;
        canvas.CenterOn(t.FullName);
    }

    private async void JoinPath_Click(object? sender, RoutedEventArgs e)
    {
        if (_diagram == null) return;
        await new JoinPathWindow(_diagram.Schema, canvas.Selected).ShowDialog(this);
    }

    /// <summary>
    /// Database › Compare Databases: pick two databases (independent of what's open), then show the differences in a
    /// window beside this one. The dialog reads both catalogues; the window exports to text, Markdown, PDF or Word.
    /// </summary>
    private async void Compare_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new CompareDialog();
        if (await dialog.ShowDialog<bool?>(this) != true || dialog.Result is not { } comparison) return;
        _compare?.Close();
        _compare = new CompareWindow(comparison);
        _compare.Closed += (_, _) => _compare = null;
        _compare.Show(this);
    }

    private async void Legend_Click(object? sender, RoutedEventArgs e) => await Dialogs.MessageAsync(this, "Reading the diagram", """
        Each box is a table (grey header: a view). PK marks primary key columns, FK foreign key columns, PF both; UK marks a unique key another table refers to, and IK (in the implied colour) a column an implied relationship refers to that the database doesn't declare a key. Keys Only lists every marked column, so both ends of each line show. Bold names are primary keys; italic names may be empty (NULL).

        Lines join a foreign key's row (the child, the "many" side) to the row it refers to (the parent):
          • A crow's foot at the child: many child rows per parent. A single bar instead: one-to-one.
          • The circle beside it: a parent may have none.
          • Two bars at the parent: every child row has exactly one parent.
          • A circle and a bar at the parent: the key may be empty, so a child may have no parent.

        Dashed coloured lines (green unless View › Implied Relationship Colour says otherwise) are implied relationships, which the database doesn't declare (often on purpose, so rows can be inserted in any order) but its column names do: MEMBERID, MemberId or member_id referring to MEMBER's key, when the types fit. Their FK marks are the same colour, and they keep it when their table is selected. View › Show Implied Relationships (Ctrl+I) switches them on and off; a saved diagram remembers the choice.

        Click a table to light up its relationships, drag to move it, and use the panel on the left to show and hide tables.
        """);

    private async void McpHelp_Click(object? sender, RoutedEventArgs e) => await Dialogs.MessageAsync(this, "AI agents (MCP)", """
        AVAERD is also an MCP server, so Claude Code, Claude Desktop or another agent can read a schema, explain it, find join paths and export diagrams:

            AVAERD --mcp [--root FOLDER]

        For Claude Code:  claude mcp add avaerd -- /path/to/AVAERD --mcp

        It reads structure only (tables, columns, keys), never rows, and writes files only inside the working folder.
        """);

    private async void About_Click(object? sender, RoutedEventArgs e) => await new AboutWindow(_settings.ImpliedColour).ShowDialog(this);
}
