using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace AVAERD;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            // AVAERD FILE: open a diagram (.erd) or a SQLite database straight away.
            if (desktop.Args is [var file, ..] && File.Exists(file))
                window.Opened += async (_, _) => await window.OpenPathAsync(file);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
