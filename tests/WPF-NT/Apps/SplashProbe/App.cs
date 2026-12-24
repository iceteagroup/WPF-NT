using System.Windows;
namespace SplashProbe;
public class App : Application
{
    // The Main that PresentationBuildTasks generates for a SplashScreen item.
    [STAThread]
    public static void Main() { SplashScreen splashScreen = new SplashScreen("splash.png"); splashScreen.Show(true); App app = new App(); app.Run(); }

    // Runs before the constructor of Application: the splash screen is up, the application is not created yet.
    private readonly int _pause = Pause("SPLASH-ONLY");
    private static int Pause(string phase) { Console.WriteLine(phase); Console.Out.Flush(); Thread.Sleep(3000); return 0; }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Pause("APPLICATION-CREATED");
        new Window { Width = 200, Height = 100, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual }.Show();
        Pause("WINDOW-SHOWN");
        Shutdown();
    }
}
