// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Android.App;
using WpfNt.Platform.Android;

namespace AndroidApp;

/// <summary>The Android activity hosting the WPF application (the Android backend's <see cref="WpfNtActivity"/>).</summary>
[Activity(Label = "WPF NT", MainLauncher = true, Theme = "@android:style/Theme.Material.Light.NoActionBar")]
public sealed class MainActivity : WpfNtActivity
{
    /// <inheritdoc />
    protected override void OnStartWpf()
    {
        // No entry assembly on Android: relative pack URIs resolve against the application's assembly.
        System.Windows.Application.ResourceAssembly = typeof(App).Assembly;
        var app = new App();
        app.InitializeComponent();
        app.Run(new MainWindow());
    }
}
