using Avalonia;

namespace AVAERD;

internal static class Program
{
    // Don't use any Avalonia, third-party APIs or SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static int Main(string[] args)
    {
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
