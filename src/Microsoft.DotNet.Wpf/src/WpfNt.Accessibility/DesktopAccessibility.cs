// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Accessibility.AtSpi;
using WpfNt.Accessibility.Windows;
using WpfNt.Platform;

[assembly: WpfNtAccessibilityBridge(typeof(WpfNt.Accessibility.DesktopAccessibility))]

namespace WpfNt.Accessibility;

/// <summary>
/// Starts WPF NT's desktop accessibility (docs/ACCESSIBILITY.md) for backends without their own
/// (<see cref="PlatformAccessibility.EnsureDesktopBridge"/>): the AT-SPI2 bridge on Linux and other Unix desktops, UI
/// Automation providers for <c>WM_GETOBJECT</c> on Windows, NSAccessibility elements on macOS.
/// </summary>
internal sealed class DesktopAccessibility : IDesktopAccessibilityBridgeFactory
{
    /// <inheritdoc/>
    public IDisposable? Start()
    {
        if (OperatingSystem.IsWindows())
        {
            Win32Automation.Install();
            return null;
        }

        if (OperatingSystem.IsMacOS())
        {
            // NSAccessibility for the native macOS backend's windows (the SDL backend has none on macOS).
            return MacOS.MacAccessibilityBridge.Start();
        }

        if (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid() || OperatingSystem.IsBrowser())
        {
            return null;
        }

        var bridge = new AtSpiBridge();
        bridge.Start();
        return bridge;
    }
}
