// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WpfNt.Platform;
using WpfNt.Platform.Remote;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The core of the remote backend (WpfNt.Platform.Remote, docs/REMOTE.md), without a browser: frames applied as the
/// page applies them end equal to what WPF presented, a small change sends only its tiles; a session over a WebSocket
/// (the page's hello and screen, the page's state given again to a page that connects again, its text indices); and the
/// round trip of a window: the page's pointer, key and text events reach the window's client at its own coordinates,
/// and what the window presents reaches the page as a frame.
/// </summary>
public sealed class RemoteBackendTests : ModernTest
{
    // A picture as WPF presents it: premultiplied BGRA, opaque.
    private static byte[] Picture(int width, int height, int seed)
    {
        byte[] image = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = ((y * width) + x) * 4;
                bool solid = x < 70 && y < 70;
                image[i] = (byte)(solid ? 30 : (x * 3) + seed);
                image[i + 1] = (byte)(solid ? 140 : (y * 5) + seed);
                image[i + 2] = (byte)(solid ? 200 : (x ^ y) + seed);
                image[i + 3] = 255;
            }
        }

        return image;
    }

    // What the page shows of a BGRA picture: RGBA.
    private static byte[] Rgba(byte[] bgra)
    {
        byte[] rgba = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }

        return rgba;
    }

    private static unsafe void Present(RemoteFrames frames, int id, byte[] image, int width, int height, System.Drawing.Rectangle dirty)
    {
        dirty = RemoteFrames.Tiles(dirty, width, height);
        fixed (byte* p = image)
        {
            frames.Present(id, width, height, dirty, (nint)(p + (((dirty.Y * width) + dirty.X) * 4)), width * 4, bgra: true);
        }
    }

    // Applies the frames that come (as the page does) until none comes for a moment; returns how many.
    private static int Settle(BlockingCollection<byte[]> sent, RemoteFrames frames, byte[] image)
    {
        int count = 0;
        while (sent.TryTake(out byte[] message, 400))
        {
            RemoteFrames.Apply(message, image);
            frames.OnAcknowledged();
            count++;
        }

        return count;
    }

    [Test]
    public void Frames_ThePageEndsWithWhatWpfPresented_ASmallChangeSendsLittle()
    {
        var sent = new BlockingCollection<byte[]>();
        using var frames = new RemoteFrames((connection, message) => sent.TryAdd(message));
        frames.SetClientSize(1, 150, 100);
        frames.OnConnected(1);
        byte[] page = new byte[150 * 100 * 4];

        byte[] picture = Picture(150, 100, 0);
        Present(frames, 1, picture, 150, 100, new System.Drawing.Rectangle(0, 0, 150, 100));
        True(Settle(sent, frames, page) > 0, "a first frame");
        True(Rgba(picture).AsSpan().SequenceEqual(page), "the page shows the picture");

        long before = frames.BytesSent;
        for (int y = 80; y < 84; y++)
        {
            for (int x = 120; x < 140; x++)
            {
                picture[(((y * 150) + x) * 4) + 1] = 7;
            }
        }

        Present(frames, 1, picture, 150, 100, new System.Drawing.Rectangle(120, 80, 20, 4));
        Equal(1, Settle(sent, frames, page));
        True(Rgba(picture).AsSpan().SequenceEqual(page), "the page shows the change");
        True(frames.BytesSent - before is > 0 and < 2000, $"{frames.BytesSent - before} bytes for a small change");

        // What the page already has sends nothing.
        Present(frames, 1, picture, 150, 100, new System.Drawing.Rectangle(0, 0, 150, 100));
        Equal(0, Settle(sent, frames, page));
    }

    [Test]
    public void Frames_TransparentWindowsGetStraightAlpha()
    {
        var sent = new BlockingCollection<byte[]>();
        using var frames = new RemoteFrames((connection, message) => sent.TryAdd(message));
        frames.SetClientSize(1, 64, 64);
        frames.OnConnected(1);
        byte[] picture = new byte[64 * 64 * 4];
        for (int i = 0; i < picture.Length; i += 4)
        {
            // Half-transparent red, premultiplied: B 0, G 0, R 100, A 128.
            picture[i + 2] = 100;
            picture[i + 3] = 128;
        }

        unsafe
        {
            fixed (byte* p = picture)
            {
                frames.Present(1, 64, 64, new System.Drawing.Rectangle(0, 0, 64, 64), (nint)p, 64 * 4, bgra: true, transparent: true);
            }
        }

        byte[] page = new byte[64 * 64 * 4];
        Settle(sent, frames, page);
        Equal(199, (int)page[0]);
        Equal(0, (int)page[1]);
        Equal(128, (int)page[3]);
    }

    // The kinds of the operations of the frames that come, applied as the page applies them (the indexed flag kept).
    private static List<byte> SettleKinds(BlockingCollection<byte[]> sent, RemoteFrames frames, byte[] image)
    {
        var kinds = new List<byte>();
        while (sent.TryTake(out byte[] message, 400))
        {
            kinds.AddRange(RemoteFrames.Kinds(RemoteFrames.Operations(message)));
            RemoteFrames.Apply(message, image);
            frames.OnAcknowledged();
        }

        return kinds;
    }

    // A picture whose rows are all unlike each other (a list or a grid as far as a scroll is concerned): BGRA, opaque.
    private static byte[] Rows(int width, int height, int first)
    {
        byte[] image = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int row = y + first;
            for (int x = 0; x < width; x++)
            {
                int i = ((y * width) + x) * 4;
                image[i] = (byte)((x / 8 * 37) + row);
                image[i + 1] = (byte)(row * 7);
                image[i + 2] = (byte)(row >> 3);
                image[i + 3] = 255;
            }
        }

        return image;
    }

    [Test]
    public void Frames_EveryOperationRoundTrips_SolidXorRawIndexedAndCopy()
    {
        var sent = new BlockingCollection<byte[]>();
        using var frames = new RemoteFrames((connection, message) => sent.TryAdd(message));
        frames.SetClientSize(1, 150, 100);
        frames.OnConnected(1);
        byte[] page = new byte[150 * 100 * 4];

        // The first frame: the plain corner is one color; the gradient has more than 256 colors per tile, so it is not
        // indexed (XOR-ed with the page's empty canvas, which is as simple as the tile itself).
        byte[] picture = Picture(150, 100, 0);
        Present(frames, 1, picture, 150, 100, new System.Drawing.Rectangle(0, 0, 150, 100));
        List<byte> kinds = SettleKinds(sent, frames, page);
        True(kinds.Contains(RemoteFrames.OpSolid), string.Join(",", kinds));
        True(kinds.Contains(RemoteFrames.OpXor), string.Join(",", kinds));
        True(Rgba(picture).AsSpan().SequenceEqual(page), "the first frame");

        // A small change of a tile: XOR-ed with what the page has, which has two colors, so indexed.
        for (int y = 80; y < 84; y++)
        {
            for (int x = 10; x < 40; x++)
            {
                picture[(((y * 150) + x) * 4) + 1] = 7;
            }
        }

        Present(frames, 1, picture, 150, 100, new System.Drawing.Rectangle(10, 80, 30, 4));
        kinds = SettleKinds(sent, frames, page);
        Equal($"{RemoteFrames.OpXor | RemoteFrames.OpIndexed}", string.Join(",", kinds));
        True(Rgba(picture).AsSpan().SequenceEqual(page), "the XOR-ed tile");

        // A tile of new content with few colors (text on a background): raw and indexed.
        for (int y = 64; y < 100; y++)
        {
            for (int x = 64; x < 128; x++)
            {
                int i = ((y * 150) + x) * 4;
                byte v = (byte)(((x / 4) + (y / 3)) % 3 * 100);
                (picture[i], picture[i + 1], picture[i + 2]) = (v, v, 255);
            }
        }

        Present(frames, 1, picture, 150, 100, new System.Drawing.Rectangle(64, 64, 64, 36));
        kinds = SettleKinds(sent, frames, page);
        True(kinds.Contains(RemoteFrames.OpRaw | RemoteFrames.OpIndexed), string.Join(",", kinds));
        True(Rgba(picture).AsSpan().SequenceEqual(page), "the indexed raw tile");

        // A scroll: rows that moved are copied from what the page has, only the rows that came in are pixels.
        var scrolled = new BlockingCollection<byte[]>();
        using var list = new RemoteFrames((connection, message) => scrolled.TryAdd(message));
        list.SetClientSize(2, 128, 256);
        list.OnConnected(1);
        byte[] shown = new byte[128 * 256 * 4];
        Present(list, 2, Rows(128, 256, 0), 128, 256, new System.Drawing.Rectangle(0, 0, 128, 256));
        SettleKinds(scrolled, list, shown);
        long before = list.BytesSent;
        byte[] moved = Rows(128, 256, 30);
        Present(list, 2, moved, 128, 256, new System.Drawing.Rectangle(0, 0, 128, 256));
        kinds = SettleKinds(scrolled, list, shown);
        True(kinds.Contains(RemoteFrames.OpCopy), string.Join(",", kinds));
        True(Rgba(moved).AsSpan().SequenceEqual(shown), "the page shows the scrolled rows");
        True(list.BytesSent - before < 2000, $"{list.BytesSent - before} bytes for a scroll of 30 rows");
    }

    [Test]
    public void Frames_AResizedWindowReachesThePageAfterItsSetBounds_NeverBlack()
    {
        // The host clears the shadow and queues setBounds under the send lock (RemoteHost.Call); frames are checked and
        // queued under it too. The window was drawn at its new size before the setBounds (the encoder waits for the
        // client's size): a frame of it sent between the shadow's reset and the setBounds reached the page first, which
        // dropped it for its size, then cleared its copy, and the window stayed black (a dialog fitted to a phone's page).
        var stream = new BlockingCollection<object>();
        object sendLock = new();
        using var frames = new RemoteFrames((connection, message) => stream.TryAdd(message), sendLock);
        frames.SetClientSize(1, 128, 64);
        frames.OnConnected(1);

        // The page: a setBounds of a new size clears its copy; a frame of another size than its copy is dropped.
        int width = 128, height = 64;
        byte[] page = new byte[width * height * 4];
        void Drain(int wait)
        {
            while (stream.TryTake(out object item, wait))
            {
                if (item is System.Drawing.Size size)
                {
                    if (size.Width != width || size.Height != height)
                    {
                        (width, height) = (size.Width, size.Height);
                        page = new byte[width * height * 4];
                    }
                }
                else if (item is byte[] message)
                {
                    int w = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(8));
                    int h = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(10));
                    if (w == width && h == height)
                    {
                        RemoteFrames.Apply(message, page);
                    }

                    frames.OnAcknowledged();
                }
            }
        }

        Present(frames, 1, Picture(128, 64, 0), 128, 64, new System.Drawing.Rectangle(0, 0, 128, 64));
        Drain(400);
        for (int i = 1; i <= 4; i++)
        {
            int w = 128 + (i * 64);
            byte[] picture = Picture(w, 64, i * 9);
            Present(frames, 1, picture, w, 64, new System.Drawing.Rectangle(0, 0, w, 64));
            lock (sendLock)
            {
                frames.SetClientSize(1, w, 64);

                // The encoder has every tile of the new size to send now: nothing goes before the setBounds.
                Thread.Sleep(150);
                True(stream.Count == 0, $"a frame went before the setBounds of {w}x64");
                stream.Add(new System.Drawing.Size(w, 64));
            }

            Drain(400);
            Equal(w, width);
            True(Rgba(picture).AsSpan().SequenceEqual(page), $"the page shows the window at {w}x64");
        }
    }

    [Test]
    public void Frames_AtMostThreeWaitForTheClient_DamageMeanwhileIsMerged()
    {
        var sent = new BlockingCollection<byte[]>();
        using var frames = new RemoteFrames((connection, message) => sent.TryAdd(message));
        frames.SetClientSize(1, 128, 64);
        frames.OnConnected(1);
        byte[] page = new byte[128 * 64 * 4];
        var held = new List<byte[]>();
        byte[] picture = null;
        for (int version = 0; version < 10; version++)
        {
            picture = Picture(128, 64, version * 11);
            Present(frames, 1, picture, 128, 64, new System.Drawing.Rectangle(0, 0, 128, 64));
            if (held.Count < RemoteFrames.MaxInFlight)
            {
                // One frame per version until three wait for their acknowledgement.
                True(sent.TryTake(out byte[] message, 5000), $"frame {version}");
                held.Add(message);
            }
        }

        True(!sent.TryTake(out _, 500), "a fourth frame before an acknowledgement");
        Equal(RemoteFrames.MaxInFlight, frames.FramesSent);
        foreach (byte[] message in held)
        {
            RemoteFrames.Apply(message, page);
            frames.OnAcknowledged();
        }

        // The seven versions presented meanwhile are one frame: the latest pixels.
        Equal(1, Settle(sent, frames, page));
        True(Rgba(picture).AsSpan().SequenceEqual(page), "the page shows the latest version");
    }

    [Test]
    public void Frames_AClientThatConnectsAgainGetsTheShadowAndTheWaitingTiles()
    {
        var sent = new BlockingCollection<(int Connection, byte[] Message)>();
        using var frames = new RemoteFrames((connection, message) => sent.TryAdd((connection, message)));
        frames.SetClientSize(1, 200, 130);
        frames.OnConnected(1);
        byte[] first = new byte[200 * 130 * 4];
        byte[] picture = Picture(200, 130, 5);
        Present(frames, 1, picture, 200, 130, new System.Drawing.Rectangle(0, 0, 200, 130));
        while (sent.TryTake(out var item, 400))
        {
            RemoteFrames.Apply(item.Message, first);
            frames.OnAcknowledged();
        }

        Equal(0, frames.WaitingTiles(1));

        // The connection is lost; the window keeps drawing: those tiles wait (the rest of the picture is the shadow).
        frames.OnDisconnected();
        for (int y = 70; y < 90; y++)
        {
            for (int x = 130; x < 190; x++)
            {
                picture[((y * 200) + x) * 4] = 9;
            }
        }

        Present(frames, 1, picture, 200, 130, new System.Drawing.Rectangle(130, 70, 60, 20));
        True(!sent.TryTake(out _, 300), "nothing is sent without a client");
        Equal(1, frames.WaitingTiles(1));

        // A new page has nothing: it is sent every tile, the unchanged ones from the shadow, the changed ones as drawn.
        frames.OnConnected(2);
        byte[] second = new byte[200 * 130 * 4];
        int count = 0;
        while (sent.TryTake(out var item, 400))
        {
            Equal(2, item.Connection);
            RemoteFrames.Apply(item.Message, second);
            frames.OnAcknowledged();
            count++;
        }

        True(count > 0, "a frame for the new page");
        True(Rgba(picture).AsSpan().SequenceEqual(second), "the new page shows the current picture");
    }

    [Test]
    public void Session_ServeGivesSessionsASmallGen0BudgetUnlessOneIsSet()
    {
        var environment = new Dictionary<string, string>();
        RemoteSessionEnvironment.Apply(environment);
        Equal("0x400000", environment["DOTNET_GCgen0size"]);

        environment = new Dictionary<string, string> { ["DOTNET_GCgen0size"] = "0x1000000" };
        RemoteSessionEnvironment.Apply(environment);
        Equal("0x1000000", environment["DOTNET_GCgen0size"]);

        environment = new Dictionary<string, string> { ["COMPlus_GCgen0size"] = "0x800000" };
        RemoteSessionEnvironment.Apply(environment);
        True(!environment.ContainsKey("DOTNET_GCgen0size"), "the older name is kept as it is");
    }

    [Test]
    public void Serve_TakesConnectionsBelowItsFileHandleLimit()
    {
        // ulimit -n 256 and two applications of --max-sessions 3: 256 - 64 - 6 * 8.
        Equal(144, RemoteServeLimits.MaxConnections(256, 6));
        Equal(1024 - 64 - 160, RemoteServeLimits.MaxConnections(1024, 20));
        Equal(16, RemoteServeLimits.MaxConnections(64, 20));
        Equal(4096, RemoteServeLimits.MaxConnections(65536, 20));
        Equal(16, RemoteServeLimits.MaxConnections(1024, int.MaxValue));

        string[] limits =
        [
            "Limit                     Soft Limit           Hard Limit           Units     ",
            "Max cpu time              unlimited            unlimited            seconds   ",
            "Max open files            256                  524288               files     ",
        ];
        Equal(256, RemoteServeLimits.ParseMaxOpenFiles(limits));
        Equal(65536, RemoteServeLimits.ParseMaxOpenFiles(["Max open files            unlimited            unlimited            files     "]));
        Equal<int?>(null, RemoteServeLimits.ParseMaxOpenFiles(["Max open files            many"]));
        Equal<int?>(null, RemoteServeLimits.ParseMaxOpenFiles([]));
        True(RemoteServeLimits.FileHandleLimit() >= 16, "this process's limit");

        // A failed accept: 50 ms more per failure in a row, at most 5 s.
        Equal(50, RemoteServeLimits.AcceptPause(1));
        Equal(500, RemoteServeLimits.AcceptPause(10));
        Equal(5000, RemoteServeLimits.AcceptPause(1000));
        Equal(5000, RemoteServeLimits.AcceptPause(int.MaxValue));
        Equal(TimeSpan.FromSeconds(15), RemoteServeLimits.RequestTimeout);
        Equal(TimeSpan.FromSeconds(10), RemoteServeLimits.HelloTimeout);
    }

    /// <summary>A page's signed hello, as remote-key.js makes it: "{epoch}.{sequence}.{signature}\n{json}".</summary>
    private static byte[] SignedHello(System.Security.Cryptography.ECDsa key, string sid, long epoch = 1700000000000, long sequence = 1)
    {
        System.Security.Cryptography.ECParameters p = key.ExportParameters(false);
        static string Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string counter = $"{epoch}.{sequence}";
        byte[] signature = key.SignData(Encoding.ASCII.GetBytes($"{sid}.{counter}"), System.Security.Cryptography.HashAlgorithmName.SHA256);
        string json = $$"""{"t":"hello","v":1,"screen":[1280,800,1,0,0,0],"key":{"kty":"EC","crv":"P-256","x":"{{Url(p.Q.X)}}","y":"{{Url(p.Q.Y)}}"},"sid":"{{sid}}"}""";
        return Encoding.UTF8.GetBytes($"{counter}.{Url(signature)}\n{json}");
    }

    [Test]
    public void Serve_ChecksTheHelloAsTheApplicationDoes_AndTheApplicationTakesItForwarded()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        byte[] hello = SignedHello(key, "AAAAAAAAAAAAAAAAAAAAAA");
        byte[] unsigned = Encoding.UTF8.GetBytes("""{"t":"hello","v":1,"screen":[1280,800,1,0,0,0]}""");
        using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        byte[] forged = SignedHello(other, "AAAAAAAAAAAAAAAAAAAAAA");
        forged = [.. forged.TakeWhile(b => b != (byte)'\n'), .. hello.SkipWhile(b => b != (byte)'\n')];

        // serve's check binds nothing: the same hello passes it twice, and the application still binds its key.
        Equal<string>(null, RemoteServeLimits.CheckHello(hello, RemoteClientKeyPolicy.Required));
        Equal<string>(null, RemoteServeLimits.CheckHello(hello, RemoteClientKeyPolicy.Required));
        Equal(RemoteClientKeys.NeedsSecureConnection, RemoteServeLimits.CheckHello(unsigned, RemoteClientKeyPolicy.Required));
        Equal<string>(null, RemoteServeLimits.CheckHello(unsigned, RemoteClientKeyPolicy.Optional));
        Equal<string>(null, RemoteServeLimits.CheckHello(unsigned, RemoteClientKeyPolicy.Off));
        Equal(RemoteClientKeys.NotVerified, RemoteServeLimits.CheckHello(forged, RemoteClientKeyPolicy.Required));
        Equal(RemoteClientKeys.NotVerified, RemoteServeLimits.CheckHello(Encoding.UTF8.GetBytes("1234 no line end"), RemoteClientKeyPolicy.Required));

        // The hello serve checked, forwarded as the application's first message: the application accepts it as the page's.
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Required, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        page.SendAsync(hello, WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the application took the forwarded hello");
        True(host.ClientKeys.IsBound, "and bound the page's key");
        True(host.ScreenInfo().SequenceEqual([1280.0, 800, 1, 0, 0, 0]), "the page's screen");
        Close(page, serving);
    }

    [Test]
    public void Serve_ReadsAHelloOfAtMost64KB()
    {
        (WebSocket hostSide, WebSocket page) = Pair();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Send(page, "{\"t\":\"hello\"}");
        (WebSocketMessageType type, byte[] data) = RemoteServeLimits.ReceiveAsync(hostSide, RemoteServeLimits.HelloLimit, timeout.Token).GetAwaiter().GetResult();
        Equal(WebSocketMessageType.Text, type);
        Equal("{\"t\":\"hello\"}", Encoding.UTF8.GetString(data));

        Send(page, new string('x', RemoteServeLimits.HelloLimit + 1));
        bool refused = false;
        try
        {
            RemoteServeLimits.ReceiveAsync(hostSide, RemoteServeLimits.HelloLimit, timeout.Token).GetAwaiter().GetResult();
        }
        catch (WebSocketException)
        {
            refused = true;
        }

        True(refused, "a larger hello ends the connection");

        page.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).GetAwaiter().GetResult();
        (_, data) = RemoteServeLimits.ReceiveAsync(hostSide, RemoteServeLimits.HelloLimit, timeout.Token).GetAwaiter().GetResult();
        True(data is null, "a socket that closes has no hello");
    }

    [Test]
    public void Serve_APageWithoutAHelloInTimeIsClosedWith1008()
    {
        (WebSocket hostSide, WebSocket page) = Pair();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<WebSocketReceiveResult> pageReceive = page.ReceiveAsync(new byte[1024], timeout.Token);
        var hello = RemoteServeLimits.ReceiveHelloAsync(hostSide, TimeSpan.FromMilliseconds(200), timeout.Token).GetAwaiter().GetResult();
        True(hello is null, "no hello in time");
        WebSocketReceiveResult result = pageReceive.GetAwaiter().GetResult();
        Equal(WebSocketMessageType.Close, result.MessageType);
        Equal(WebSocketCloseStatus.PolicyViolation, result.CloseStatus);
        Equal(RemoteServeLimits.NoHello, result.CloseStatusDescription);

        // A hello in time is the page's first message.
        (WebSocket hostSide2, WebSocket page2) = Pair();
        Send(page2, "{\"t\":\"hello\",\"v\":1}");
        var hello2 = RemoteServeLimits.ReceiveHelloAsync(hostSide2, TimeSpan.FromSeconds(5), timeout.Token).GetAwaiter().GetResult();
        Equal(WebSocketMessageType.Text, hello2.Value.Type);
        Equal("{\"t\":\"hello\",\"v\":1}", Encoding.UTF8.GetString(hello2.Value.Data));
    }

    /// <summary>Two connected WebSockets over loopback: the host's side and the page's.</summary>
    private static (WebSocket Host, WebSocket Page) Pair()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var page = new TcpClient();
        Task connect = page.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        TcpClient host = listener.AcceptTcpClient();
        connect.GetAwaiter().GetResult();
        listener.Stop();
        return (WebSocket.CreateFromStream(host.GetStream(), new WebSocketCreationOptions { IsServer = true }),
            WebSocket.CreateFromStream(page.GetStream(), new WebSocketCreationOptions { IsServer = false }));
    }

    private static void Send(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();

    // The next messages of the host: the names of its calls, and the frames (binary) aside.
    private static List<string> Receive(WebSocket page, int calls, List<byte[]> frames = null, int framesWanted = 0)
    {
        var names = new List<string>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (names.Count < calls || (frames?.Count ?? 0) < framesWanted)
        {
            (WebSocketMessageType type, byte[] data) = RemoteConnection.ReceiveAsync(page, timeout.Token).GetAwaiter().GetResult();
            True(data is not null, "the host sent nothing more");
            if (type == WebSocketMessageType.Text)
            {
                using JsonDocument json = JsonDocument.Parse(data);
                names.Add(json.RootElement.GetProperty("c").GetString());
            }
            else
            {
                frames?.Add(data);
            }
        }

        return names;
    }

    private static void Close(WebSocket page, Task serving)
    {
        page.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).GetAwaiter().GetResult();
        True(serving.Wait(TimeSpan.FromSeconds(5)), "the host ended the connection");
    }

    [Test]
    public void Session_ThePageStateComesBack_ScreenAndTextsFromThePage()
    {
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Off, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        Send(page, """{"t":"hello","v":1,"screen":[1280,800,1,0,0,0],"locale":{"languages":["de-AT"],"timeZone":"Europe/Vienna","hourCycle":"h23"}}""");
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the page connected");
        True(host.ScreenInfo().SequenceEqual([1280.0, 800, 1, 0, 0, 0]), "the page's screen");
        Equal("de-AT", host.Locale?.Languages[0]);

        host.Call("createWindow", 1, 0, false, true, "Orders");
        host.Call("setBounds", 1, 0.0, 0.0, 320.0, 200.0, 320, 200);
        host.Call("setVisible", 1, true);
        host.Call("createWindow", 2, 1, true, false, "");
        host.Call("destroyWindow", 2);
        host.Call("playSystemSound", 0x30);
        Equal("createWindow,setBounds,setVisible,createWindow,destroyWindow,playSystemSound", string.Join(',', Receive(page, 6)));

        // Two batches of input wait together: the second one's text indices move past the first one's texts.
        Send(page, """{"t":"input","e":[5,0,0,0,0,0,0,0],"x":["a"]}""");
        Send(page, """{"t":"input","e":[5,0,0,0,0,0,0,0,7,1024,700,2,1,0,0,0],"x":["b"]}""");
        Thread.Sleep(200);
        double[] events = host.TakeEvents();
        string[] texts = host.TakeTexts();
        Equal(24, events.Length);
        Equal(1, (int)events[10]);
        Equal("b", texts[(int)events[10]]);
        True(host.ScreenInfo().SequenceEqual([1024.0, 700, 2, 1, 0, 0]), "the screen of the page's resize");

        // The page reloads: the new one gets the window that is left, in order, and no sound; its screen is a resize.
        Close(page, serving);
        (WebSocket hostSide2, WebSocket page2) = Pair();
        Task serving2 = host.ServeAsync(hostSide2, CancellationToken.None);
        Send(page2, """{"t":"hello","v":1,"screen":[800,600,1,0,0,1]}""");
        Equal("createWindow,setBounds,setVisible", string.Join(',', Receive(page2, 3)));
        Thread.Sleep(100);
        True(host.TakeEvents().SequenceEqual([7.0, 800, 600, 1, 0, 0, 1, 0]), "a resize with the new page's screen");
        Close(page2, serving2);
    }

    /// <summary>A window's client that records what the platform tells it.</summary>
    private sealed class Recorder : IPlatformWindowClient
    {
        public readonly List<string> Events = new();

        public void OnResized(PixelSize size, double scale) => Events.Add($"resized {size.Width}x{size.Height}@{scale}");

        public void OnMoved(PixelPoint position) => Events.Add($"moved {position.X},{position.Y}");

        public void OnExposed()
        {
        }

        public void OnActivated(bool active) => Events.Add($"activated {active}");

        public bool OnCloseRequested() => true;

        public void OnClosed() => Events.Add("closed");

        public void OnPointer(in PointerEvent e) => Events.Add($"pointer {e.Kind} {e.X},{e.Y} {e.Button} {e.ClickCount}");

        public void OnKey(in KeyEvent e) => Events.Add($"key {e.IsDown} {e.VirtualKey} {e.Modifiers}");

        public void OnTextInput(string text) => Events.Add($"text {text}");
    }

    [Test]
    public void Window_InputFromThePageReachesTheWindow_FramesReachThePage()
    {
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Off, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        Send(page, """{"t":"hello","v":1,"screen":[400,300,2,0,0,0]}""");
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the page connected");
        RemoteHost previous = RemoteInterop.Remote;
        try
        {
            var platform = new RemotePlatform(host);
            Equal(2.0, platform.Scale);
            Equal(new PixelRect(0, 0, 800, 600), platform.Screens.All[0].Bounds);

            // A system sound is a call of the page (wpf-nt.js playSystemSound: a short tone), as in the browser backend.
            True(platform.PlaySystemSound(PlatformSystemSound.Exclamation), "the sound was sent");
            Equal("playSystemSound", string.Join(',', Receive(page, 1)));

            // A floating dialog (not the page): 100x50 logical units at (40, 60), so 200x100 device pixels at (80, 120).
            var client = new Recorder();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Width = 100, Height = 50, Position = (40, 60), Decorated = false }, client);
            window.Show();
            Equal(new PixelSize(200, 100), window.ClientSize);
            Equal(new PixelPoint(80, 120), window.ScreenPosition);
            List<string> calls = Receive(page, 4);
            True(calls.Contains("createWindow") && calls.Contains("setBounds") && calls.Contains("setVisible"), string.Join(',', calls));

            // The page's events are CSS pixels of the page: a press at (50, 70) is (20, 20) in the window at scale 2.
            client.Events.Clear();
            Send(page, """{"t":"input","e":[1,0,50,70,-1,0,10,0, 1,1,50,70,0,0,20,0, 1,2,50,70,0,0,30,0, 4,1,65,0,4,0,0,0, 5,0,0,0,0,0,0,0],"x":["Ä"]}""");
            Thread.Sleep(200);
            True(platform.HasEvents, "the page's events wait for the loop");
            platform.ProcessEvents();
            string log = string.Join(" | ", client.Events);
            True(client.Events.Contains("pointer Move 20,20 None 0"), log);
            True(client.Events.Contains("pointer ButtonDown 20,20 Left 1"), log);
            True(client.Events.Contains("pointer ButtonUp 20,20 Left 1"), log);
            True(client.Events.Contains("key True 65 Shift"), log);
            True(client.Events.Contains("text Ä"), log);

            // What the window presents reaches the page as a frame of its surface size.
            byte[] picture = Picture(200, 100, 3);
            window.Surface.Present(picture, 200, 100, 200 * 4);
            var frames = new List<byte[]>();
            Receive(page, 0, frames, 1);
            byte[] shown = new byte[200 * 100 * 4];
            (_, int id, int width, int height) = RemoteFrames.Apply(frames[0], shown);
            Equal(200, width);
            Equal(100, height);
            True(Rgba(picture).AsSpan().SequenceEqual(shown), "the page shows what the window presented");

            window.Dispose();
            True(client.Events.Contains("closed"), "closed");
        }
        finally
        {
            RemoteInterop.Remote = previous;
            Close(page, serving);
        }
    }

    [Test]
    public void Window_ADraggedWindowDoesNotJump_PointsAreThePagesAndTheWindowIsWhereWpfPutIt()
    {
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Off, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        Send(page, """{"t":"hello","v":1,"screen":[400,300,2,0,0,0]}""");
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the page connected");
        RemoteHost previous = RemoteInterop.Remote;
        try
        {
            var platform = new RemotePlatform(host);
            var client = new Recorder();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Width = 100, Height = 50, Position = (40, 60), Decorated = false }, client);
            window.Show();
            Receive(page, 4);

            // A press at (50, 70), then WPF moves the window by 30, 20 (a DragMove), before the page shows it there.
            // WinForms-NT's page measures points from its canvas, so it needs the press origin; here the page's points
            // are CSS pixels of the page, converted with where the window is on the server: the move at (80, 90) is
            // (20, 20) in the moved window, wherever the page still shows it. The window the button went down in
            // keeps the pointer outside its old place too, until the release.
            client.Events.Clear();
            Send(page, """{"t":"input","e":[1,1,50,70,0,0,20,0],"x":[]}""");
            Thread.Sleep(150);
            platform.ProcessEvents();
            window.Move(70, 80);
            Equal(new PixelPoint(140, 160), window.ScreenPosition);
            Send(page, """{"t":"input","e":[1,0,80,90,-1,0,30,0, 1,0,200,200,-1,0,40,0, 1,2,80,90,0,0,50,0],"x":[]}""");
            Thread.Sleep(150);
            platform.ProcessEvents();
            string log = string.Join(" | ", client.Events);
            True(client.Events.Contains("pointer ButtonDown 20,20 Left 1"), log);
            True(client.Events.Contains("pointer Move 20,20 None 0"), log);
            True(client.Events.Contains("pointer Move 260,240 None 0"), log);
            True(client.Events.Contains("pointer ButtonUp 20,20 Left 1"), log);

            // The title bar the page draws moves the window in the page, without a round trip; the server is told.
            Send(page, """{"t":"input","e":[11,1,100,120,0,0,0,0],"x":[]}""");
            Thread.Sleep(150);
            platform.ProcessEvents();
            Equal(new PixelPoint(200, 240), window.ScreenPosition);
            window.Dispose();
        }
        finally
        {
            RemoteInterop.Remote = previous;
            Close(page, serving);
        }
    }
}
