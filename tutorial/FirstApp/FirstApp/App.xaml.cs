using System.Windows;

namespace FirstApp;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    public App()
    {
#if DEBUG
        // MCP: an AI agent (wpf-nt mcp) can inspect and drive the running app (desktop platforms).
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            EnableMcp();
#endif
    }
}
