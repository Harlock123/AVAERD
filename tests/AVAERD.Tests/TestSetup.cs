using System.Runtime.CompilerServices;

namespace AVAERD.Tests;

internal static class TestSetup
{
    /// <summary>Keeps tests out of the person's own settings, and off the desktop's light-or-dark setting.</summary>
    [ModuleInitializer]
    internal static void Init()
    {
        Settings.Folder = Directory.CreateTempSubdirectory("avaerd-settings-").FullName;
        AppTheme.SystemPrefersDark = () => null;
    }
}
