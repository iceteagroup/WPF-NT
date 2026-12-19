using Android.App;
using WpfNt.Platform.Android;

namespace Company.WpfApp1;

/// <summary>The Android activity hosting the WPF application.</summary>
[Activity(Label = "Company.WpfApp1", MainLauncher = true, Theme = "@android:style/Theme.Material.Light.NoActionBar")]
public sealed class MainActivity : WpfNtActivity
{
    protected override void OnStartWpf()
    {
        // No entry assembly on Android: relative pack URIs resolve against the application's assembly.
        System.Windows.Application.ResourceAssembly = typeof(App).Assembly;
        var app = new App();
        app.InitializeComponent();
        app.StartupUri = null;       // the main window is shown here
        app.Run(new MainWindow());
    }
}
