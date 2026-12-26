// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Remote;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The server's side of the remote backend's local scrolling (docs/REMOTE.md, "Local scrolling"): the scroll regions a
/// window's frames carry (which scroll viewers, their viewports, positions, wheel steps, and where the page predicts
/// nothing), sent with the pixels when they or the input applied change; the state the UI thread captured at the
/// commit reaches the present of the pixels it made; the touch, wheel and fling events' sequence numbers are the input
/// applied.
/// </summary>
public sealed class RemoteScrollingTests : ModernTest
{
    private static unsafe void Present(RemoteFrames frames, int id, byte[] image, int width, int height, System.Drawing.Rectangle dirty, RemoteFrames.ScrollRegion[] regions, long applied)
    {
        dirty = RemoteFrames.Tiles(dirty, width, height);
        fixed (byte* p = image)
        {
            frames.Present(id, width, height, dirty, (nint)(p + (((dirty.Y * width) + dirty.X) * 4)), width * 4, bgra: true, regions: regions, applied: applied);
        }
    }

    private static RemoteFrames.ScrollRegion Region(int y, int max = 900) => new(
        7, new System.Drawing.Rectangle(0, 20, 128, 44), new System.Drawing.Point(0, y), new System.Drawing.Point(0, max),
        RemoteFrames.RegionFlags.Vertical | RemoteFrames.RegionFlags.ChainsVertically)
    {
        Wheel = 96,
        Deceleration = 0.001f,
        Opaque = [new System.Drawing.Rectangle(10, 30, 20, 10)],
    };

    /// <summary>The regions go with the pixels of the same present, once; a new input applied alone sends them again.</summary>
    [Test]
    public void Frames_TheRegionsGoWithThePixels_AndAgainWhenTheInputAppliedChanges()
    {
        var sent = new BlockingCollection<byte[]>();
        using var frames = new RemoteFrames((connection, message) => sent.TryAdd(message));
        frames.SetClientSize(1, 128, 64);
        frames.OnConnected(1);
        byte[] image = new byte[128 * 64 * 4];
        Array.Fill(image, (byte)200);
        Present(frames, 1, image, 128, 64, new System.Drawing.Rectangle(0, 0, 128, 64), [Region(0)], 5);
        True(sent.TryTake(out byte[] first, 5000), "a frame");
        frames.OnAcknowledged();
        RemoteFrames.ScrollRegion[] regions = RemoteFrames.Regions(RemoteFrames.Operations(first), out long applied);
        True(regions is { Length: 1 }, "the frame has the regions");
        Equal(Region(0), regions[0]);
        Equal(5L, applied);
        True(RemoteFrames.Kinds(RemoteFrames.Operations(first)).Contains(RemoteFrames.OpSolid), "and the pixels");

        // The same regions and input with new pixels: no regions.
        image[0] = 1;
        Present(frames, 1, image, 128, 64, new System.Drawing.Rectangle(0, 0, 10, 10), [Region(0)], 5);
        True(sent.TryTake(out byte[] second, 5000), "a frame");
        frames.OnAcknowledged();
        True(RemoteFrames.Regions(RemoteFrames.Operations(second), out _) is null, "no regions when nothing changed");

        // The input applied changed, the pixels did not (a wheel event at the end): a frame of the regions alone, so the
        // page knows its prediction was applied.
        frames.SetScrollRegions(1, [Region(0)], 9);
        True(sent.TryTake(out byte[] third, 5000), "a frame of the regions");
        frames.OnAcknowledged();
        RemoteFrames.Regions(RemoteFrames.Operations(third), out applied);
        Equal(9L, applied);
        Equal(1, RemoteFrames.Kinds(RemoteFrames.Operations(third)).Count);

        // A new position goes with the pixels that show it; the frame still applies as before.
        Present(frames, 1, image, 128, 64, new System.Drawing.Rectangle(0, 0, 128, 64), [Region(96)], 12);
        byte[] page = new byte[128 * 64 * 4];
        True(sent.TryTake(out byte[] fourth, 5000), "a frame");
        Equal(96, RemoteFrames.Regions(RemoteFrames.Operations(fourth), out _)[0].Position.Y);
        RemoteFrames.Apply(first, page);
        RemoteFrames.Apply(second, page);
        RemoteFrames.Apply(third, page);
        RemoteFrames.Apply(fourth, page);
        Equal(1, (int)page[2]);
        True(RemoteFrames.Describe(RemoteFrames.Operations(fourth)).Contains("regions 1", StringComparison.Ordinal), RemoteFrames.Describe(RemoteFrames.Operations(fourth)));
    }

    /// <summary>
    /// The regions of a window: a scroll viewer that scrolls by pixels, its viewport, position and largest position in
    /// device pixels, WPF's wheel step; a list inside it, its position in items; where a slider is, the page predicts nothing.
    /// </summary>
    [Test]
    public void Regions_APageWithAListAndASlider()
    {
        var rows = new StackPanel();
        rows.Children.Add(new Border { Height = 50 });
        var list = new ListBox { Height = 100 };
        for (int i = 0; i < 40; i++)
        {
            list.Items.Add($"Item {i}");
        }

        rows.Children.Add(list);
        var slider = new Slider { Height = 30, Maximum = 10 };
        rows.Children.Add(slider);
        for (int i = 0; i < 20; i++)
        {
            rows.Children.Add(new Border { Height = 40, Background = Brushes.LightGray, Margin = new Thickness(0, 0, 0, 2) });
        }

        var page = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningDeceleration = 0.002 };
        Host(page, 300, 300);
        double scale = Windowing.Scale;
        var root = (Visual)PresentationSource.FromVisual(page).RootVisual;
        int width = (int)Math.Round(300 * scale), height = (int)Math.Round(300 * scale);
        RemoteFrames.ScrollRegion[] regions = RemoteScrollRegions.Collect(root, scale, width, height);
        Equal(2, regions.Length);
        RemoteFrames.ScrollRegion region = regions[0];
        Equal(new System.Drawing.Rectangle(0, 0, width, height), region.Bounds);
        Equal(0, region.Position.Y);
        Equal((int)Math.Round(page.ScrollableHeight * scale), region.Max.Y);
        True(region.Flags.HasFlag(RemoteFrames.RegionFlags.Vertical) && !region.Flags.HasFlag(RemoteFrames.RegionFlags.Horizontal), region.Flags.ToString());
        True(region.Flags.HasFlag(RemoteFrames.RegionFlags.ChainsVertically), "chains");
        Near(48 * scale, region.Wheel, 1e-3);
        Near(0.002, region.Deceleration, 1e-6);
        RemoteFrames.ScrollRegion items = regions[1];
        True(Math.Abs(items.Bounds.Y - (50 * scale)) <= 3 * scale && Math.Abs(items.Bounds.Height - (100 * scale)) <= 5 * scale, "the list: " + items.Bounds);
        True(items.Flags.HasFlag(RemoteFrames.RegionFlags.Lines | RemoteFrames.RegionFlags.FloorsLines | RemoteFrames.RegionFlags.Vertical), items.Flags.ToString());
        Equal(RemoteFrames.WheelRule.WholeNotches, items.WheelRule);
        Equal((float)SystemParameters.WheelScrollLines, items.Wheel);
        Equal(0, items.Position.Y);
        True(items.Max.Y > 20 && items.Max.Y < 40 && items.Line > 10 * scale, $"in items: {items.Max.Y}, {items.Line}");
        True(region.Opaque.Any(r => Math.Abs(r.Y - (150 * scale)) <= 1 && Math.Abs(r.Height - (30 * scale)) <= 2), "the slider: " + string.Join(", ", region.Opaque));

        // Scrolled: the position, and the opaque parts move with the content (clipped to the viewport).
        page.ScrollToVerticalOffset(60);
        DoEvents();
        region = RemoteScrollRegions.Collect(root, scale, width, height)[0];
        Equal((int)Math.Round(60 * scale), region.Position.Y);
        items = RemoteScrollRegions.Collect(root, scale, width, height)[1];
        True(items.Bounds.Y == 0 && Math.Abs(items.Bounds.Height - (90 * scale)) <= 5 * scale, "the list, the page scrolled: " + items.Bounds);
        list.ScrollIntoView(list.Items[39]);
        DoEvents();
        items = RemoteScrollRegions.Collect(root, scale, width, height)[1];
        Equal(items.Max.Y, items.Position.Y);

        // A pan that does not go beyond the page (ScrollChaining), and a page that fits: no region of its own.
        WpfNt.Windows.Controls.ScrollChaining.SetIsVerticalScrollChainingEnabled(page, false);
        False(RemoteScrollRegions.Collect(root, scale, width, height)[0].Flags.HasFlag(RemoteFrames.RegionFlags.ChainsVertically), "contained");
        rows.Children.RemoveRange(2, rows.Children.Count - 2);
        list.Height = 30;
        DoEvents();
        regions = RemoteScrollRegions.Collect(root, scale, width, height);
        Equal(1, regions.Length);
        True(regions[0].Flags.HasFlag(RemoteFrames.RegionFlags.Lines), "the list alone");
    }

    /// <summary>
    /// What the UI thread captured when it committed a frame reaches the present of that frame's pixels, on the
    /// composition thread (the regions are those of the pixels, not of the UI thread's state at the time of the present).
    /// </summary>
    [Test]
    public void CompositionFrames_TheCommitsStateReachesThePresentOfItsPixels()
    {
        var rows = new StackPanel();
        for (int i = 0; i < 30; i++)
        {
            rows.Children.Add(new Border { Height = 40, Background = i % 2 == 0 ? Brushes.LightGray : Brushes.White });
        }

        var page = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        HeadlessWindow window = Host(page, 300, 300);
        Func<object> previous = CompositionFrames.Committing;
        CompositionFrames.Committing = () => page.VerticalOffset;
        try
        {
            foreach (double offset in new[] { 40.0, 120.0, 300.0 })
            {
                page.ScrollToVerticalOffset(offset);
                DoEvents();
                Equal(offset, (double)window.FrameState);
            }
        }
        finally
        {
            CompositionFrames.Committing = previous;
        }
    }

    /// <summary>The touch, wheel and fling events' sequence numbers (their last slot) are the input applied; a fling step without a fling is ignored.</summary>
    [Test]
    public void Platform_TheInputAppliedIsTheLastSequenceNumber()
    {
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Off, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        Send(page, """{"t":"hello","v":1,"screen":[400,300,2,0,0,1]}""");
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the page connected");
        RemoteHost previous = RemoteInterop.Remote;
        try
        {
            var platform = new RemotePlatform(host);
            Equal(0L, platform.AppliedInput);

            // A wheel event (seq 3), a finger down and up far from any window (4, 5), a fling step (6): nothing to apply it to.
            Send(page, """{"t":"input","e":[2,0,50,50,0,-1,0,3, 14,1,350,250,1,1,10,4, 14,2,350,250,1,1,20,5, 20,1,0,-12,0,0,0,6],"x":[]}""");
            Thread.Sleep(200);
            platform.ProcessEvents();
            Equal(6L, platform.AppliedInput);
            False(platform.TouchInput?.IsFlinging ?? false, "no fling");

            // Other events carry no sequence number: unchanged.
            Send(page, """{"t":"input","e":[1,0,10,10,-1,0,30,0],"x":[]}""");
            Thread.Sleep(200);
            platform.ProcessEvents();
            Equal(6L, platform.AppliedInput);
        }
        finally
        {
            RemoteInterop.Remote = previous;
            page.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).GetAwaiter().GetResult();
            True(serving.Wait(TimeSpan.FromSeconds(5)), "the host ended the connection");
        }
    }

    internal static (WebSocket Host, WebSocket Page) Pair()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var client = new System.Net.Sockets.TcpClient();
        client.Connect(IPAddress.Loopback, port);
        System.Net.Sockets.TcpClient server = listener.AcceptTcpClient();
        listener.Stop();
        WebSocket host = WebSocket.CreateFromStream(server.GetStream(), new WebSocketCreationOptions { IsServer = true });
        WebSocket page = WebSocket.CreateFromStream(client.GetStream(), new WebSocketCreationOptions { IsServer = false });
        return (host, page);
    }

    internal static void Send(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None).Wait();

    private static void False(bool condition, string message = "expected false") => True(!condition, message);
}
