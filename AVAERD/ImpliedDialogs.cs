using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AVAERD.Diagram;
using AVAERD.Export;
using AVAERD.Model;
using SyntaxColorizer;
using SyntaxColorizer.Controls;
using SyntaxColorizer.Linting;
using SyntaxColorizer.Themes;

namespace AVAERD;

/// <summary>
/// View › Review Implied Relationships: every relationship the column names imply, ticked if it's kept. Untick the
/// ones that are wrong; <see cref="Keep"/> is the keys of the ticked ones, or null if the window was cancelled.
/// </summary>
public sealed class ReviewImpliedWindow : Window
{
    private readonly List<(Relationship R, CheckBox Box)> _rows = [];
    private readonly TextBox _filter = new() { Watermark = "Filter by table or column", Width = 260 };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };

    public HashSet<string>? Keep { get; private set; }

    public ReviewImpliedWindow(ErdDiagram d)
    {
        Title = "Review Implied Relationships";
        Width = 720;
        Height = 560;
        MinWidth = 520;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        var rejected = d.Rejected.Select(ErdDiagram.KeyOf).ToHashSet();
        var list = new StackPanel { Spacing = 2, Margin = new Thickness(4) };
        foreach (var r in d.ImpliedCandidates())
        {
            var box = new CheckBox
            {
                IsChecked = !rejected.Contains(ErdDiagram.KeyOf(r)),
                Tag = ErdDiagram.KeyOf(r),
                // TextBlocks, not strings: a string content treats "_" as an access key and hides it.
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = $"{Short(r.FromTable)}.{string.Join(", ", r.FromColumns)}  →  {Short(r.ToTable)}.{string.Join(", ", r.ToColumns)}", FontSize = 13 },
                        new TextBlock { Text = Types(d.Schema, r), FontSize = 11, Foreground = Look.Dim }
                    }
                }
            };
            box.IsCheckedChanged += (_, _) => Count();
            _rows.Add((r, box));
            list.Children.Add(box);
        }
        _filter.TextChanged += (_, _) => Filter();

        Button Make(string text, Action act, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = isDefault, IsCancel = isCancel };
            b.Click += (_, _) => act();
            return b;
        }
        void Tick(bool on) { foreach (var (_, box) in _rows.Where(x => x.Box.IsVisible)) box.IsChecked = on; }

        var top = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = "These relationships aren't declared: they're guessed from column names and types. Untick the ones that are wrong; " +
                           "they're left out of the diagram, exports and join paths, and out of Database › Script Real Keys from Implied. " +
                           "The diagram remembers what you choose.",
                    TextWrapping = TextWrapping.Wrap
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { _filter, Make("Tick All", () => Tick(true)), Make("Untick All", () => Tick(false)), _count }
                }
            }
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Children =
            {
                Make("Keep Ticked", () => { Keep = _rows.Where(x => x.Box.IsChecked == true).Select(x => (string)x.Box.Tag!).ToHashSet(); Close(); }, isDefault: true),
                Make("Cancel", Close, isCancel: true)
            }
        };
        var scroller = new Border
        {
            BorderBrush = Look.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Background = Look.Sheet,
            Child = new ScrollViewer { Content = list }
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        top.Margin = new Thickness(0, 0, 0, 10);
        buttons.Margin = new Thickness(0, 10, 0, 0);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, buttons, scroller } };
        Count();
    }

    /// <summary>The rows, for tests and screenshots: each relationship and its tick box.</summary>
    internal IReadOnlyList<(Relationship R, CheckBox Box)> Rows => _rows;

    internal TextBox FilterBox => _filter;

    private void Filter()
    {
        var f = _filter.Text?.Trim() ?? "";
        foreach (var (r, box) in _rows)
            box.IsVisible = f.Length == 0 || $"{r.FromTable}.{string.Join(",", r.FromColumns)} {r.ToTable}.{string.Join(",", r.ToColumns)}".Contains(f, StringComparison.OrdinalIgnoreCase);
        Count();
    }

    private void Count()
    {
        var kept = _rows.Count(x => x.Box.IsChecked == true);
        var shown = _rows.Count(x => x.Box.IsVisible);
        _count.Text = $"{kept} of {_rows.Count} kept" + (shown < _rows.Count ? $", {shown} listed" : "");
    }

    private static string Short(string fullName) => fullName[(fullName.IndexOf('.') + 1)..];

    private static string Types(Schema s, Relationship r)
    {
        var from = s.Find(r.FromTable);
        var to = s.Find(r.ToTable);
        var types = r.FromColumns.Select((c, i) => $"{from?.Column(c)?.Type ?? "?"} → {to?.Column(r.ToColumns[i])?.Type ?? "?"}");
        var key = to != null && to.IsUnique(r.ToColumns) ? "points at a key" : "points at a column that isn't declared a key";
        return $"{string.Join(", ", types)}; {key}";
    }
}

/// <summary>
/// Database › Script Real Keys from Implied: the kept implied relationships as ALTER TABLE statements, coloured by
/// SyntaxColorizer, with the linter's notes listed under the script, to read, copy or save. AVAERD never runs it.
/// </summary>
public sealed class KeyScriptWindow : Window
{
    private readonly Schema _schema;
    private readonly IReadOnlyList<Relationship> _keys;
    private readonly string _name;
    private readonly SyntaxHighlightingTextBox _editor;
    private readonly Border _paper;
    private readonly CheckBox _check = new() { Content = "Check existing rows (fails if any row has no parent)" };
    private readonly CheckBox _transaction = new() { Content = "Wrap in a transaction", IsChecked = true };
    private readonly ListBox _notes = new() { MaxHeight = 150, MinHeight = 60 };
    private readonly TextBlock _notesHeading = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _saved = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };

    public KeyScriptWindow(Schema schema, IReadOnlyList<Relationship> keys, string suggestedName)
    {
        _schema = schema;
        _keys = keys;
        _name = suggestedName;
        Title = "Script Real Keys from Implied";
        Width = 940;
        Height = 700;
        MinWidth = 600;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Window;

        var sqlite = schema.Engine == "SQLite";
        _editor = new SyntaxHighlightingTextBox
        {
            // The words first and the language after, as AVASvgMaker does: told the other way round, the highlighter
            // has nothing to colour yet.
            Text = Script(),
            Language = SyntaxLanguage.MsSql,
            ShowLineNumbers = true,
            FontFamily = Look.Mono,
            FontSize = 13
        };
        _editor.TextChanged += (_, _) => Lint();
        _paper = new Border { BorderBrush = Look.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _editor, ClipToBounds = true };
        Dress();
        void Redress() => Dispatcher.UIThread.Post(Dress);
        AppTheme.Changed += Redress;
        Closed += (_, _) => AppTheme.Changed -= Redress;

        _check.IsCheckedChanged += (_, _) => Rewrite();
        _transaction.IsCheckedChanged += (_, _) => Rewrite();
        _check.IsVisible = _transaction.IsVisible = !sqlite;
        _notes.SelectionChanged += (_, _) => GoTo();

        var copy = new Button { Content = "Copy", MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
        copy.Click += async (_, _) =>
        {
            if (Clipboard != null) await Clipboard.SetTextAsync(_editor.Text ?? "");
            _saved.Text = "Copied.";
        };
        var save = new Button { Content = "Save…", MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        save.Click += Save_Click;
        var close = new Button { Content = "Close", MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        close.Click += (_, _) => Close();

        var top = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 10),
            Children =
            {
                new TextBlock
                {
                    Text = sqlite
                        ? "SQLite can't add a foreign key to a table that exists, so this lists the clause to make each table again with."
                        : $"{Plural(keys.Count, "kept implied relationship")} as real foreign keys for {schema.Engine}. AVAERD doesn't run it: read it, then run it yourself. You can edit it here before you save it.",
                    TextWrapping = TextWrapping.Wrap
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _check, _transaction } }
            }
        };
        var bottom = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 10, 0, 0),
            Children =
            {
                _notesHeading,
                _notes,
                new DockPanel
                {
                    Margin = new Thickness(0, 4, 0, 0),
                    Children =
                    {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, [DockPanel.DockProperty] = Dock.Right, Children = { copy, save, close } },
                        _saved
                    }
                }
            }
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, bottom, _paper } };
        Lint();
    }

    internal SyntaxHighlightingTextBox Editor => _editor;
    internal CheckBox CheckExisting => _check;
    internal ListBox Notes => _notes;

    private string Script() => KeyScript.Write(_schema, _keys, new KeyScriptOptions(_check.IsChecked == true, _transaction.IsChecked == true));

    private void Rewrite()
    {
        _editor.Text = Script();
        Lint();
    }

    /// <summary>The script's colours follow the app's theme: the same family where SyntaxColorizer has it, else light or dark.</summary>
    private void Dress()
    {
        var p = AppTheme.Current;
        var theme = p.Name switch
        {
            "Nord" => BuiltInThemes.Nord,
            "Dracula" => BuiltInThemes.Dracula,
            "Solarized Dark" => BuiltInThemes.SolarizedDark,
            "Solarized Light" => BuiltInThemes.SolarizedLight,
            "Monokai" => BuiltInThemes.Monokai,
            "Gruvbox Dark" => BuiltInThemes.GruvboxDark,
            "Gruvbox Light" => BuiltInThemes.GruvboxLight,
            "One Dark" => BuiltInThemes.OneDark,
            _ => p.IsDark ? BuiltInThemes.GitHubDark : BuiltInThemes.GitHubLight
        };
        _editor.SyntaxTheme = theme;
        // The editor paints its words but not what they sit on.
        _paper.Background = theme.DefaultBackground;
    }

    private void Lint()
    {
        var hints = KeyScriptLinter.Analyze(_editor.Text ?? "");
        _editor.ClearLintingHints();
        foreach (var h in hints) _editor.AddLintingHint(h);
        _notes.Items.Clear();
        foreach (var h in hints)
        {
            var (mark, brush) = h.Severity switch
            {
                LintingSeverity.Error => ("✖", Look.Error),
                LintingSeverity.Warning => ("⚠", Look.Warning),
                _ => ("ℹ", Look.Link)
            };
            _notes.Items.Add(new ListBoxItem
            {
                Tag = h,
                Padding = new Thickness(6, 2),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children =
                    {
                        new TextBlock { Text = mark, Foreground = brush, FontWeight = FontWeight.Bold, Width = 14 },
                        new TextBlock { Text = $"Line {h.Line}", Foreground = Look.Dim, Width = 58 },
                        new TextBlock { Text = h.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 760 }
                    }
                }
            });
        }
        var warnings = hints.Count(h => h.Severity is LintingSeverity.Warning or LintingSeverity.Error);
        _notesHeading.Text = hints.Count == 0 ? "Notes: none." : $"Notes: {Plural(warnings, "warning")}, {Plural(hints.Count - warnings, "note")}. Click one to go to its line.";
    }

    private void GoTo()
    {
        if (_notes.SelectedItem is not ListBoxItem { Tag: LintingHint h }) return;
        _editor.ScrollToLine(h.Line);
        _editor.SelectionStart = h.StartIndex;
        _editor.SelectionEnd = h.EndIndex;
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the Script",
            SuggestedFileName = _name,
            DefaultExtension = "sql",
            FileTypeChoices = [new FilePickerFileType("SQL scripts") { Patterns = ["*.sql"] }, FilePickerFileTypes.All]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            await File.WriteAllTextAsync(path, _editor.Text ?? "");
            _saved.Text = $"Saved {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Couldn't Save", $"Couldn't save {path}:\n{ex.Message}");
        }
    }

    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
}
