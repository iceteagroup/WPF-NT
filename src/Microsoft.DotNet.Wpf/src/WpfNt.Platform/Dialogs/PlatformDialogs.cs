// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;

namespace WpfNt.Platform.Dialogs;

/// <summary>Selects the dialogs WPF uses outside Win32.</summary>
public static class PlatformDialogs
{
    /// <summary>
    /// Gets the dialogs of a platform: its own (<see cref="IPlatform.Dialogs"/>), else the XDG desktop portal on Linux
    /// and the BSDs, else null (WPF NT's own dialogs, drawn by WPF). <see cref="NativeUI.Dialogs"/> set to
    /// <see cref="NativeUIMode.Nt"/> (the <c>WpfNt.Dialogs</c> AppContext switch or the <c>WPFNT_DIALOGS</c> environment
    /// variable) selects WPF NT's own dialogs everywhere.
    /// </summary>
    public static IPlatformDialogs? For(IPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        if (NativeUI.Dialogs == NativeUIMode.Nt && platform.Dialogs is not HeadlessDialogs)
        {
            return null;
        }

        if (platform.Dialogs is { } dialogs)
        {
            return dialogs;
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
        {
            PortalDialogs portal = PortalDialogs.Shared;

            // The portal places its dialog over the owner (and makes it modal for it) when it knows the window: on X11
            // its window id. SDL's window ids are not X11 ones, so SDL windows give none.
            if (portal.ParentWindowIdentifier is null && string.Equals(platform.Name, "X11", StringComparison.Ordinal))
            {
                portal.ParentWindowIdentifier = window => window.Handle == IntPtr.Zero ? null : "x11:" + ((long)window.Handle).ToString("x", CultureInfo.InvariantCulture);
            }

            return portal;
        }

        return null;
    }
}
