using Avalonia;

namespace AVAERD;

internal static class Program
{
    // Don't use any Avalonia, third-party APIs or SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static int Main(string[] args)
    {
        // Linux: put AVAERD in the app launcher, with its icon (or take it out); no window opens.
        if (DesktopEntry.IsCommand(args)) return DesktopEntry.Run(args[0].ToLowerInvariant(), Console.Out, Console.Error);
        // AVAERD --mcp: the MCP server for AI agents on stdio, with no window (see Mcp/ErdServer).
        if (args.Contains("--mcp", StringComparer.OrdinalIgnoreCase))
            return Mcp.ErdServer.RunStdio(args);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
