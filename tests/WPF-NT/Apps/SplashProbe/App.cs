using System.Windows;
namespace SplashProbe;
public class App : Application
{
    // The Main that PresentationBuildTasks generates for a SplashScreen item.
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0) SetProcessDpiAwarenessContext(-1); // the control: a process that stays unaware
        Log("MAIN"); SplashScreen splashScreen = new SplashScreen("splash.png"); splashScreen.Show(true); Log("SHOWN"); Thread.Sleep(2500); App app = new App(); app.Run();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(nint c);
    [System.Runtime.InteropServices.DllImport("shcore.dll")] private static extern int GetProcessDpiAwareness(nint p, out int a);
    private static void Log(string phase) { GetProcessDpiAwareness(0, out int a); bool core = AppDomain.CurrentDomain.GetAssemblies().Any(x => x.GetName().Name == "PresentationCore"); Console.WriteLine($"{phase} awareness={a} PresentationCore={core}"); Console.Out.Flush(); }

    // Runs before the constructor of Application: the splash screen is up, the application is not created yet.
    private readonly int _pause = Pause("SPLASH-ONLY");
    private static int Pause(string phase) { Log(phase); Thread.Sleep(3000); return 0; }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Pause("APPLICATION-CREATED");
        new Window { Width = 200, Height = 100, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }.Show();
        Pause("WINDOW-SHOWN");
        Shutdown();
    }
}
