// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using WpfNt.Platform.Interop;

namespace WpfNt.Platform;

/// <summary>
/// WPF NT's screen coordinates for System.Drawing: SDM's <see cref="ScreenCoordinateConverter"/>, installed when the
/// platform is chosen, so that SDM's APIs with screen coordinates (<c>Graphics.CopyFromScreen</c>) take WPF NT's
/// (<c>Visual.PointToScreen</c>): <c>CopyFromScreen(element.PointToScreen(point), ...)</c> copies what is at that point
/// without the caller converting.
/// </summary>
/// <remarks>
/// Only a platform whose units differ from SDM's gives its monitors (<see cref="IPlatformScreenCoordinates"/>): macOS
/// (WPF NT's device pixels are points times each screen's backing scale, SDM's are points). Windows and X11 need none
/// (both are the physical pixels of the desktop), Wayland has none (SDM's portal screenshot cannot be mapped to the
/// application's coordinates), Android, iOS, browsers and the remote backend have no screen SDM can capture. A converter
/// the application (or winforms-nt) installed itself is kept.
/// </remarks>
internal sealed class PlatformScreenCoordinates : ScreenCoordinateConverter
{
    private readonly IPlatformScreenCoordinates _platform;

    private PlatformScreenCoordinates(IPlatformScreenCoordinates platform) => _platform = platform;

    /// <summary>Installs the converter for <paramref name="platform"/>, or removes WPF NT's for a platform without one.</summary>
    internal static void Install(IPlatform? platform)
    {
        if (Current is not null and not PlatformScreenCoordinates)
        {
            // The application's own converter (or winforms-nt's).
            return;
        }

        Current = platform is IPlatformScreenCoordinates coordinates ? new PlatformScreenCoordinates(coordinates) : null;
    }

    /// <inheritdoc/>
    public override Point ToPlatform(Point host)
    {
        if (_platform.ScreenCoordinates is not { Count: > 0 } screens)
        {
            return host;
        }

        double scale = ScaleAt(screens, host);
        return new Point(Round(host.X / scale), Round(host.Y / scale));
    }

    /// <inheritdoc/>
    public override Point ToHost(Point platform)
    {
        if (_platform.ScreenCoordinates is not { Count: > 0 } screens)
        {
            return platform;
        }

        double scale = ScaleAt(InPlatformUnits(screens), platform);
        return new Point(Round(platform.X * scale), Round(platform.Y * scale));
    }

    /// <summary>The position through its monitor, the size at that monitor's scale (a block keeps the scale of the monitor it starts on).</summary>
    public override Rectangle ToPlatform(Rectangle host)
    {
        if (_platform.ScreenCoordinates is not { Count: > 0 } screens)
        {
            return host;
        }

        double scale = ScaleAt(screens, host.Location);
        return new Rectangle(Round(host.X / scale), Round(host.Y / scale), ScaledSize(host.Width / scale, host.Width), ScaledSize(host.Height / scale, host.Height));
    }

    /// <inheritdoc/>
    public override Rectangle ToHost(Rectangle platform)
    {
        if (_platform.ScreenCoordinates is not { Count: > 0 } screens)
        {
            return platform;
        }

        double scale = ScaleAt(InPlatformUnits(screens), platform.Location);
        return new Rectangle(Round(platform.X * scale), Round(platform.Y * scale), ScaledSize(platform.Width * scale, platform.Width), ScaledSize(platform.Height * scale, platform.Height));
    }

    // The scale of the monitor a point is on (MonitorFromPoint: the nearest when it is on none).
    private static double ScaleAt(IReadOnlyList<Screen> screens, Point point)
    {
        int index = Win32Handles.ScreenIndexFromMonitor(Win32Handles.MonitorFromRect(screens, point.X, point.Y, point.X, point.Y), screens);
        return index >= 0 && screens[index].Scale > 0 ? screens[index].Scale : 1.0;
    }

    // The monitors in SDM's units (with their scales), to find the one a point in SDM's units is on.
    private static Screen[] InPlatformUnits(IReadOnlyList<Screen> screens)
    {
        var result = new Screen[screens.Count];
        for (int i = 0; i < screens.Count; i++)
        {
            Screen s = screens[i];
            double k = s.Scale > 0 ? s.Scale : 1.0;
            var bounds = new PixelRect(Round(s.Bounds.X / k), Round(s.Bounds.Y / k), Round(s.Bounds.Width / k), Round(s.Bounds.Height / k));
            result[i] = s with { Bounds = bounds, WorkArea = bounds };
        }

        return result;
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    // A size that was not empty stays at least one unit.
    private static int ScaledSize(double scaled, int original) => original == 0 ? 0 : Math.Sign(original) * Math.Max(1, Math.Abs(Round(scaled)));
}

/// <summary>
/// Installs <see cref="PlatformScreenCoordinates"/> when the platform is chosen (<see cref="PlatformServices"/>), as soon
/// as SDM is loaded: WPF NT does not ship SDM itself (an application gets it with the Windows Forms add-on, or by
/// referencing SystemDrawing-NT), so nothing is loaded for an application that does not use it, and an SDM without
/// <c>ScreenCoordinateConverter</c> (before 4.2.0-preview.5) is ignored.
/// </summary>
internal static class SdmScreenCoordinates
{
    private const string SdmAssembly = "System.Drawing.Managed";
    private static readonly object s_lock = new();
    private static IPlatform? s_platform;
    private static bool s_listening;

    /// <summary>The platform was chosen: SDM's converter follows it.</summary>
    internal static void OnPlatformChosen(IPlatform platform)
    {
        lock (s_lock)
        {
            s_platform = platform;
            if (!s_listening)
            {
                s_listening = true;
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
        }

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (IsSdm(assembly))
            {
                TryInstall();
                return;
            }
        }
    }

    private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs e)
    {
        if (IsSdm(e.LoadedAssembly))
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            TryInstall();
        }
    }

    private static bool IsSdm(Assembly assembly) => assembly.FullName is { } name && name.StartsWith(SdmAssembly + ",", StringComparison.Ordinal);

    private static void TryInstall()
    {
        try
        {
            lock (s_lock)
            {
                Install(s_platform);
            }
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or TypeLoadException or MissingMemberException)
        {
            // An SDM without ScreenCoordinateConverter: its screen coordinates are the platform's.
        }
    }

    // Separate, so that a missing ScreenCoordinateConverter fails here and is caught by the caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Install(IPlatform? platform) => PlatformScreenCoordinates.Install(platform);
}
