// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using CoreAnimation;
using CoreGraphics;
using UIKit;
using WpfNt.Devices;
using Color = System.Drawing.Color;

namespace WpfNt.Platform.iOS;

// The device features (WpfNt.Devices.Device) and the status bar. The windows are drawn edge to edge: by default the
// status bar is over the main window's top edge, its text dark or light after that edge's luminance
// (WpfNtViewController). Device.StatusBar overrides the color (a strip layer over the top safe area inset), the text and
// the visibility.
public sealed partial class IosPlatform
{
    private readonly CALayer _statusBarLayer = new() { AnchorPoint = CGPoint.Empty };
    private Color _statusBarColor = Color.Empty;
    private StatusBarTextColor? _statusBarTextColor;
    private bool _statusBarVisible = true;
    private IosDevice? _device;

    /// <summary>Gets the native device features of iOS (<c>WpfNt.Devices.Device</c>).</summary>
    public IPlatformDevice Device => DeviceFeatures;

    internal IosDevice DeviceFeatures => _device ??= new IosDevice(this);

    /// <summary>The view controller the system sheets and pickers are presented from: the topmost presented one.</summary>
    internal UIViewController? PresentingController
    {
        get
        {
            UIViewController? controller = View.Window?.RootViewController;
            while (controller?.PresentedViewController is { IsBeingDismissed: false } presented)
            {
                controller = presented;
            }

            return controller;
        }
    }

    internal Color StatusBarColor
    {
        get => _statusBarColor;
        set
        {
            _statusBarColor = value;
            ApplyStatusBar();
        }
    }

    /// <summary>The status bar's text: the application's choice, else after its color, else after the window's edge.</summary>
    internal StatusBarTextColor StatusBarTextColor
    {
        get => _statusBarTextColor ?? (StatusBarTextDark(edgeIsLight: !_metricsDark) ? StatusBarTextColor.Black : StatusBarTextColor.White);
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

    // Whether the system is in dark mode, for the default text color when neither the application nor its color says.
    private bool _metricsDark => SystemSettings.PrefersDarkTheme;

    /// <summary>
    /// Whether the status bar's text is dark: <see cref="StatusBarTextColor"/> when the application set it, else the
    /// luminance of <see cref="StatusBarColor"/>, else <paramref name="edgeIsLight"/> (the window's top edge).
    /// </summary>
    internal bool StatusBarTextDark(bool edgeIsLight)
    {
        if (_statusBarTextColor is { } text)
        {
            return text == StatusBarTextColor.Black;
        }

        Color color = _statusBarColor;
        return color.IsEmpty ? edgeIsLight : (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) > 150;
    }

    /// <summary>Applies the status bar settings (any thread): the controller's style and visibility, and the strip.</summary>
    internal void ApplyStatusBar() => RunOnMainThread(() =>
    {
        if (View.Window?.RootViewController is WpfNtViewController controller)
        {
            controller.UpdateStatusBar();
        }

        CATransaction.Begin();
        CATransaction.DisableActions = true;
        try
        {
            Color color = _statusBarColor;
            if (color.IsEmpty || !_statusBarVisible)
            {
                _statusBarLayer.RemoveFromSuperLayer();
            }
            else
            {
                if (_statusBarLayer.SuperLayer != View.Layer)
                {
                    View.Layer.AddSublayer(_statusBarLayer);
                }

                _statusBarLayer.BackgroundColor = new CGColor(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
                _statusBarLayer.Frame = new CGRect(0, 0, View.Bounds.Width, View.SafeAreaInsets.Top);
            }
        }
        finally
        {
            CATransaction.Commit();
        }
    });
}

/// <summary>The status bar (<c>Device.StatusBar</c>).</summary>
internal sealed class IosStatusBar : IPlatformStatusBar
{
    private readonly IosPlatform _platform;

    internal IosStatusBar(IosPlatform platform) => _platform = platform;

    public Color BackColor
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
