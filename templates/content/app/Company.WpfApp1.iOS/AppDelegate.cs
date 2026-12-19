using Foundation;
using UIKit;
using WpfNt.Platform.iOS;

namespace Company.WpfApp1;

/// <summary>The iOS entry point: an application delegate that hosts the WPF application.</summary>
[Register("AppDelegate")]
public sealed class AppDelegate : WpfNtAppDelegate
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    protected override void OnStartWpf()
    {
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow();
        app.MainWindow = window;
        window.Show();
    }
}
