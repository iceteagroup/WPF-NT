// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Devices;
using AColor = Android.Graphics.Color;

namespace WpfNt.Platform.Android;

// The device features (WpfNt.Devices.Device) and the status bar. The windows are drawn edge to edge (WpfNtActivity):
// by default the status bar is transparent over the main window's top edge, its icons dark or light after that edge's
// luminance (AndroidHostView). Device.StatusBar overrides the color (the bar's own background), the icons and the
// visibility.
public sealed partial class AndroidPlatform
{
    private AndroidDevice? _device;
    private System.Drawing.Color _statusBarColor = System.Drawing.Color.Empty;
    private StatusBarTextColor? _statusBarTextColor;
    private bool _statusBarVisible = true;

    /// <summary>Gets the native device features of Android (<c>WpfNt.Devices.Device</c>).</summary>
    public IPlatformDevice Device => DeviceFeatures;

    internal AndroidDevice DeviceFeatures => _device ??= new AndroidDevice(this);

    internal System.Drawing.Color StatusBarColor
    {
        get => _statusBarColor;
        set
        {
            _statusBarColor = value;
            ApplyStatusBar();
        }
    }

    /// <summary>The icons of the status bar: the application's choice, else after its color, else after the window's edge.</summary>
    internal StatusBarTextColor StatusBarTextColor
    {
        get => _statusBarTextColor ?? (StatusBarIconsDark(edgeIsLight: true) ? StatusBarTextColor.Black : StatusBarTextColor.White);
        set
        {
            _statusBarTextColor = value;
            ApplyStatusBar();
        }
    }

    internal bool StatusBarVisible
    {
        get => _statusBarVisible;
        set
        {
            _statusBarVisible = value;
            ApplyStatusBar();
        }
    }

    /// <summary>
    /// Whether the status bar's icons are dark (a light bar): <see cref="StatusBarTextColor"/> when the application set
    /// it, else the luminance of <see cref="StatusBarColor"/>, else <paramref name="edgeIsLight"/> (the window's edge).
    /// </summary>
    internal bool StatusBarIconsDark(bool edgeIsLight)
    {
        if (_statusBarTextColor is { } text)
        {
            return text == StatusBarTextColor.Black;
        }

        System.Drawing.Color color = _statusBarColor;
        return color.IsEmpty ? edgeIsLight : (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) > 150;
    }

    /// <summary>Applies the status bar settings to the activity's window (any thread; on the main thread).</summary>
    internal void ApplyStatusBar() => RunOnMainThread(() =>
    {
        if (CurrentActivity?.Window is not { } window)
        {
            return;
        }

        System.Drawing.Color color = _statusBarColor;
        window.SetStatusBarColor(color.IsEmpty ? AColor.Transparent : new AColor(color.R, color.G, color.B, color.A));
#pragma warning disable CS0618, CA1422 // System UI visibility flags: the API for Android 6 to 10, still honored after.
        var flags = (global::Android.Views.SystemUiFlags)(int)window.DecorView.SystemUiVisibility;
        flags = _statusBarVisible ? flags & ~global::Android.Views.SystemUiFlags.Fullscreen : flags | global::Android.Views.SystemUiFlags.Fullscreen;
        if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.M)
        {
            bool edgeIsLight = (flags & global::Android.Views.SystemUiFlags.LightStatusBar) != 0;
            flags = StatusBarIconsDark(edgeIsLight) ? flags | global::Android.Views.SystemUiFlags.LightStatusBar : flags & ~global::Android.Views.SystemUiFlags.LightStatusBar;
        }

        window.DecorView.SystemUiVisibility = (global::Android.Views.StatusBarVisibility)(int)flags;
#pragma warning restore CS0618, CA1422
        View.RequestApplyInsets();
    });
}

/// <summary>The status bar (<c>Device.StatusBar</c>).</summary>
internal sealed class AndroidStatusBar : IPlatformStatusBar
{
    private readonly AndroidPlatform _platform;

    internal AndroidStatusBar(AndroidPlatform platform) => _platform = platform;

    public System.Drawing.Color BackColor
    {
        get => _platform.StatusBarColor;
        set => _platform.StatusBarColor = value;
    }

    public StatusBarTextColor TextColor
    {
        get => _platform.StatusBarTextColor;
        set => _platform.StatusBarTextColor = value;
    }

    public bool Visible
    {
        get => _platform.StatusBarVisible;
        set => _platform.StatusBarVisible = value;
    }
}
