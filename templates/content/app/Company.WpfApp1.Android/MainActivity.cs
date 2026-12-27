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
        // The application then starts as on the desktop and shows its main window. Do not call Run: the activity runs it.
        var app = new App();
        app.InitializeComponent();
    }
}
