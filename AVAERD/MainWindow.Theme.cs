using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AVAERD.Diagram;

namespace AVAERD;

/// <summary>
/// View › Theme: System, then the dark palettes, then the light ones; the choice is remembered. The same themes and
/// the same System default as AVASyntheticPatients (Theme.cs and Look.cs are copied from it).
/// </summary>
public partial class MainWindow
{
    /// <summary>The View › Theme submenu, a radio item per choice.</summary>
    public MenuItem ThemeMenu => mnuTheme;

    private void FillThemeMenu()
    {
        var items = new List<object>();
        MenuItem Choice(string name, string header)
        {
            var m = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, GroupName = "theme", Tag = name };
            m.Click += (_, _) => UseTheme(name);
            return m;
        }
        items.Add(Choice(AppTheme.FollowSystem, "_System (follows this computer)"));
        items.Add(new Separator());
        foreach (var p in Palette.All.Where(p => p.IsDark)) items.Add(Choice(p.Name, p.Name));
        items.Add(new Separator());
        foreach (var p in Palette.All.Where(p => !p.IsDark)) items.Add(Choice(p.Name, p.Name));
        mnuTheme.ItemsSource = items;
    }

    /// <summary>Uses a theme ("System" or a palette's name), remembers it, and redraws the diagram in it.</summary>
    public void UseTheme(string? name)
    {
        AppTheme.Apply(name);
        if (_settings.Theme != AppTheme.Chosen)
        {
            _settings.Theme = AppTheme.Chosen;
            _settings.Save();
        }
        foreach (var m in ((IEnumerable<object>)ThemeMenu.ItemsSource!).OfType<MenuItem>()) m.IsChecked = (string?)m.Tag == AppTheme.Chosen;
        canvas.Colours = DiagramColours.From(AppTheme.Current);
        ShowDetails(canvas.Selected);
        Redraw(this);
        foreach (var w in OwnedWindows) Redraw(w);
    }

    /// <summary>Custom-drawn controls don't notice their brushes changing colour: ask them to draw again.</summary>
    private static void Redraw(Visual root)
    {
        foreach (var v in root.GetVisualDescendants().Prepend(root)) v.InvalidateVisual();
    }
}
