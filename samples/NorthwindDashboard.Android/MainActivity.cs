// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using Android.App;
using Android.Content.PM;
using WpfNt.Platform.Android;

namespace NorthwindDashboard;

/// <summary>
/// The dashboard on Android. Any orientation (phones portrait, tablets landscape): the main window fills the screen
/// inside the system bars and its width in logical units (dp) chooses the responsive profile (Phone up to 767, Tablet
/// up to 1199, Default), again on every rotation, which the activity handles itself (no restart).
/// </summary>
[Activity(Label = "Northwind", MainLauncher = true, Theme = "@android:style/Theme.Material.Light.NoActionBar",
    ScreenOrientation = ScreenOrientation.Unspecified, WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
        ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard)]
public sealed class MainActivity : WpfNtActivity
{
    // WPF's UI thread.
    protected override void OnStartWpf()
    {
        // The live app formats for en-US (dates, currency).
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;

        // No entry assembly on Android: relative pack URIs resolve against the application's assembly.
        System.Windows.Application.ResourceAssembly = typeof(App).Assembly;

        // Map tiles need the network; the emulator usually has none: the regions are drawn without tiles.
        App.OfflineMaps = Intent?.GetBooleanExtra("onlineMaps", false) != true;

        var app = new App();
        app.InitializeComponent();
        app.Activated += (s, e) => Android.Util.Log.Info("WpfNt", "Application.Activated");
        app.Deactivated += (s, e) => Android.Util.Log.Info("WpfNt", "Application.Deactivated");

        // A test page for touch (pinch and rotate), the clipboard and the soft keyboard: --es test touch.
        System.Windows.Window window;
        if (Intent?.GetStringExtra("test") == "touch")
        {
            window = new TouchTestWindow();
        }
        else if (Intent?.GetStringExtra("test") == "input")
        {
            // The input test page driven by eng/WPF-NT/android-input-test.sh: --es test input. Its media clips are
            // assets, copied to files (MediaPlayer opens paths).
            InputTestWindow.MediaFolder = CopyMediaAssets();
            window = new InputTestWindow(line => Android.Util.Log.Info("WpfNt", line));
        }
        else if (Intent?.GetStringExtra("test") == "nested")
        {
            // A list in a scrolling page, for Android's nested scrolling (the hand-over at the list's end): --es test nested.
            window = new NestedScrollTestWindow(line => Android.Util.Log.Info("WpfNt", line));
        }
        else if (Intent?.GetStringExtra("test") == "ink")
        {
            // A pen test page: InkCanvas with pressure, the eraser: --es test ink.
            window = new InkTestWindow();
        }
        else
        {
            var main = new MainWindow();
            if (Intent?.GetStringExtra("view") is string name && Enum.TryParse(name, true, out Data.DashboardArea area))
            {
                main.ShowView(area);
            }

            window = main;
        }

        app.MainWindow = window;
        window.Activated += (s, e) => Android.Util.Log.Info("WpfNt", "MainWindow.Activated");
        window.Deactivated += (s, e) => Android.Util.Log.Info("WpfNt", "MainWindow.Deactivated");
        window.Closed += (s, e) => Platform.RunOnMainThread(() => Platform.CurrentActivity?.Finish());
        window.Show();
    }

    // The test clips (tests/WPF-NT/Modern/Assets/Media, packaged as the assets Media/*) in the app's files folder.
    private string CopyMediaAssets()
    {
        string folder = System.IO.Path.Combine(FilesDir!.AbsolutePath, "Media");
        System.IO.Directory.CreateDirectory(folder);
        foreach (string name in new[] { "bars.mp4", "bars.webm", "tone.wav" })
        {
            try
            {
                using System.IO.Stream source = Assets!.Open("Media/" + name);
                using System.IO.FileStream target = System.IO.File.Create(System.IO.Path.Combine(folder, name));
                source.CopyTo(target);
            }
            catch (Java.IO.IOException e)
            {
                Android.Util.Log.Warn("WpfNt", $"media asset {name}: {e.Message}");
            }
        }

        return folder;
    }
}
