// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

extern alias sdm;

using System.Reflection;
using WpfNt.Platform;
using WpfNt.Platform.MacOS;
using WpfNt.Platform.MacOS.Native;
using ScreenCoordinateConverter = sdm::System.Drawing.ScreenCoordinateConverter;
using SdPoint = System.Drawing.Point;
using SdRectangle = System.Drawing.Rectangle;

namespace WpfNt.Modern.Tests;

/// <summary>
/// WPF NT's screen coordinates for System.Drawing (<see cref="PlatformScreenCoordinates"/>): SDM's
/// <c>ScreenCoordinateConverter</c>, installed with the platform, maps WPF NT's screen coordinates (device pixels, as
/// <c>PointToScreen</c> gives them) to SDM's where they differ (macOS: points), per monitor.
/// </summary>
public sealed class ScreenCoordinatesTests : ModernTest
{
    // A primary monitor at 150 % (2880 x 1620 device pixels: 1920 x 1080 in SDM's units) and one at 100 % to its left.
    private static Screen[] MixedScales() =>
    [
        new Screen(new PixelRect(0, 0, 2880, 1620), new PixelRect(0, 0, 2880, 1580), 1.5, true),
        new Screen(new PixelRect(-1920, 0, 1920, 1080), new PixelRect(-1920, 0, 1920, 1040), 1.0, false),
    ];

    [Test]
    public void ThePlatformsConverterIsInstalled_AndMapsPerMonitor()
    {
        try
        {
            Platform.ScreenCoordinates = MixedScales();
            PlatformServices.Use(Platform);
            ScreenCoordinateConverter converter = ScreenCoordinateConverter.Current;
            True(converter is PlatformScreenCoordinates);

            // PointToScreen's (1500, 900) on the 150 % monitor is (1000, 600) in SDM's units, and back.
            Equal(new SdPoint(1000, 600), converter.ToPlatform(new SdPoint(1500, 900)));
            Equal(new SdPoint(1500, 900), converter.ToHost(new SdPoint(1000, 600)));

            // A block keeps the scale of the monitor it starts on: 15 x 15 device pixels there are 10 x 10, 10 x 10 on the other.
            Equal(new SdRectangle(1000, 600, 10, 10), converter.ToPlatform(new SdRectangle(1500, 900, 15, 15)));
            Equal(new SdRectangle(1500, 900, 15, 15), converter.ToHost(new SdRectangle(1000, 600, 10, 10)));
            Equal(new SdRectangle(-1800, 50, 10, 10), converter.ToPlatform(new SdRectangle(-1800, 50, 10, 10)));
            Equal(new SdRectangle(-1800, 50, 10, 10), converter.ToHost(new SdRectangle(-1800, 50, 10, 10)));

            // Off every monitor: the nearest one's scale.
            Equal(new SdPoint(2000, 100), converter.ToPlatform(new SdPoint(3000, 150)));
        }
        finally
        {
            Reset();
        }
    }

    [Test]
    public void MacScreens_DevicePixelsBecomePoints()
    {
        // The macOS backend's screens (MacScreens.Build): a Retina primary of 1440 x 900 points, a 1920 x 1080 screen at
        // scale 1 above it. A point at (100, 50) points of the primary is (200, 100) in WPF NT's screen coordinates.
        var frames = new List<(NSRect, NSRect, double)>
        {
            (new NSRect(0, 0, 1440, 900), new NSRect(0, 60, 1440, 815), 2.0),
            (new NSRect(0, 900, 1920, 1080), new NSRect(0, 900, 1920, 1080), 1.0),
        };
        try
        {
            Platform.ScreenCoordinates = MacScreens.Build(frames, out _);
            PlatformServices.Use(Platform);
            ScreenCoordinateConverter converter = ScreenCoordinateConverter.Current;
            Equal(new SdPoint(100, 50), converter.ToPlatform(new SdPoint(200, 100)));
            Equal(new SdPoint(500, -1000), converter.ToPlatform(new SdPoint(500, -1000)));
            Equal(new SdRectangle(100, 50, 40, 20), converter.ToPlatform(new SdRectangle(200, 100, 80, 40)));
        }
        finally
        {
            Reset();
        }
    }

    [Test]
    public void WithoutMonitors_TheCoordinatesAreTheSame()
    {
        Platform.ScreenCoordinates = null;
        PlatformServices.Use(Platform);
        ScreenCoordinateConverter converter = ScreenCoordinateConverter.Current;
        True(converter is PlatformScreenCoordinates);
        Equal(new SdPoint(-20, 35), converter.ToPlatform(new SdPoint(-20, 35)));
        Equal(new SdPoint(-20, 35), converter.ToHost(new SdPoint(-20, 35)));
        Equal(new SdRectangle(1, 2, 3, 4), converter.ToPlatform(new SdRectangle(1, 2, 3, 4)));
    }

    [Test]
    public void TheApplicationsOwnConverterIsKept_AndAPlatformWithoutAMappingLeavesNone()
    {
        try
        {
            // A platform without IPlatformScreenCoordinates (Windows, X11, Wayland, the mobile ones) removes WPF NT's.
            PlatformScreenCoordinates.Install(DispatchProxy.Create<IPlatform, NoPlatform>());
            True(ScreenCoordinateConverter.Current is null);

            var own = new OwnConverter();
            ScreenCoordinateConverter.Current = own;
            PlatformServices.Use(Platform);
            True(ReferenceEquals(own, ScreenCoordinateConverter.Current));

            ScreenCoordinateConverter.Current = null;
            PlatformServices.Use(Platform);
            True(ScreenCoordinateConverter.Current is PlatformScreenCoordinates);
        }
        finally
        {
            Reset();
        }
    }

    // The test platform again, with WPF NT's converter and no mapping.
    private static void Reset()
    {
        Platform.ScreenCoordinates = null;
        ScreenCoordinateConverter.Current = null;
        PlatformServices.Use(Platform);
    }

    private sealed class OwnConverter : ScreenCoordinateConverter
    {
        public override SdPoint ToPlatform(SdPoint host) => host;

        public override SdPoint ToHost(SdPoint platform) => platform;
    }

    /// <summary>A platform that is never called (only chosen).</summary>
    public class NoPlatform : DispatchProxy
    {
        protected override object Invoke(MethodInfo targetMethod, object[] args) => throw new NotSupportedException(targetMethod?.Name);
    }
}
