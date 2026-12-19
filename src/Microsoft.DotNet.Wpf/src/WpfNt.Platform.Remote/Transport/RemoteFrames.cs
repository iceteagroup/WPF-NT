// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.Drawing;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Remote;

/// <summary>
///  The pixels of the remote backend (docs/REMOTE.md, "Frames"). <see cref="Present"/> (the UI thread) copies the changed
///  64×64 tiles of a window, as RGBA, into tiles that wait for the encoder (<see cref="Surface.Pending"/>); the encoder
///  thread compares each waiting tile with what the client has (the shadow) and sends what differs: nothing, one color,
///  or the tile XOR-ed with the client's (or as it is, when that is simpler; indexed when it has 256 colors or fewer),
///  all of a frame deflated together; rows that only moved (a scroll) are first copied from what the client has
///  (<see cref="EncodeScrolls"/>). The shadow is
///  the only whole image kept: a tile that is not waiting is what the shadow has, so the window's current picture is
///  the shadow with the waiting tiles over it. At most <see cref="MaxInFlight"/> frames wait for the client's
///  acknowledgement; damage made meanwhile is merged, so a slow link shows fewer frames instead of falling behind.
/// </summary>
internal sealed class RemoteFrames : IDisposable
{
    internal const int Tile = 64;
    internal const int MaxInFlight = 3;

    internal const byte OpSolid = 1;
    internal const byte OpXor = 2;
    internal const byte OpCopy = 3;
    internal const byte OpRaw = 4;

    // Set on OpRaw and OpXor: the pixels are a palette (a count less one, then that many RGBA colors) and an index per
    // pixel. A tile of a user interface has few colors (text on a background, anti-aliased): a third less after deflate.
    internal const byte OpIndexed = 0x80;

    // The scroll regions of the window as of this frame's pixels (ScrollRegion), for the page's local scrolling
    // (docs/REMOTE.md, "Local scrolling"): a count (u16), the sequence number of the last input event applied (u32,
    // RemotePlatform.AppliedInput), then per region its id (u32), its rectangle (u16 x4, device pixels of the surface),
    // its scroll position and largest position (i32 x4, device pixels), its flags (u8, RegionFlags), the device pixels a
    // wheel event scrolls (f32, 0: the wheel is not predicted), the deceleration of a fling (f32, logical units per
    // square millisecond) and the rectangles where something else takes the wheel or the finger (u16 count, u16 x4).
    internal const byte OpRegions = 5;

    /// <summary>
    ///  A scroll viewer the page may scroll ahead of the server (docs/REMOTE.md, "Local scrolling"): its visible
    ///  viewport, its scroll position and largest position (device pixels), its <see cref="RegionFlags"/>, the device
    ///  pixels one wheel event scrolls it (0: none), the deceleration of a fling of it (its PanningDeceleration), and the
    ///  parts of it where an element takes the wheel or the finger itself (a list, a text box, a slider), where the page
    ///  predicts nothing.
    /// </summary>
    internal readonly record struct ScrollRegion(int Id, Rectangle Bounds, Point Position, Point Max, RegionFlags Flags, float Wheel, float Deceleration, Rectangle[] Opaque)
    {
        public bool Equals(ScrollRegion other)
            => Id == other.Id && Bounds == other.Bounds && Position == other.Position && Max == other.Max && Flags == other.Flags
                && Wheel == other.Wheel && Deceleration == other.Deceleration && Opaque.AsSpan().SequenceEqual(other.Opaque);

        public override int GetHashCode() => HashCode.Combine(Id, Bounds, Position, Max, Flags, Wheel, Deceleration, Opaque.Length);
    }

    /// <summary>What a <see cref="ScrollRegion"/> does with a finger: the axes it pans, and whether a pan at its end goes on to the region around it.</summary>
    [Flags]
    internal enum RegionFlags : byte
    {
        None = 0,
        Horizontal = 1,
        Vertical = 2,
        ChainsHorizontally = 4,
        ChainsVertically = 8,
    }

    // A scroll is sent as a copy of the rows the client already has (OpCopy) when at least this many rows moved.
    private const int MinCopyRows = 24;

    private readonly object _lock = new();
    private readonly Dictionary<int, Surface> _surfaces = [];
    private readonly Func<int, byte[], bool> _send;
    private readonly object _sendLock;
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private int _inFlight;
    private uint _sequence;
    private bool _connected;
    private volatile bool _disposed;

    /// <param name="send">
    ///  Sends a frame message for a connection generation (false: that connection is gone). Called on the encoder thread.
    /// </param>
    /// <param name="sendLock">
    ///  The lock under which the client's size of a window changes (<see cref="SetClientSize"/>) and that size is sent
    ///  (setBounds): a frame is checked against the window's size and sent under it too, so the client never gets a
    ///  frame encoded against the cleared shadow before the setBounds that clears its copy.
    /// </param>
    internal RemoteFrames(Func<int, byte[], bool> send, object? sendLock = null)
    {
        _send = send;
        _sendLock = sendLock ?? new object();
        _thread = new Thread(Run) { IsBackground = true, Name = "WPF NT remote frames" };
        _thread.Start();
    }

    /// <summary>The connection generation frames are sent for (changes when a client connects).</summary>
    internal int Connection { get; private set; }

    /// <summary>Bytes sent in frames (for the measurements and the tests).</summary>
    internal long BytesSent { get; private set; }

    internal int FramesSent { get; private set; }

    /// <summary>
    ///  The lock of a window's frames: held across the <see cref="Present"/> calls of one frame (its dirty rectangles), so
    ///  that the encoder sends them together with the scroll regions given with the last (monitors are reentrant).
    /// </summary>
    internal object FrameLock(int id) => Get(id).Lock;

    /// <summary>The tiles of a window that wait to be sent (for the tests).</summary>
    internal int WaitingTiles(int id)
    {
        Surface surface = Get(id);
        lock (surface.Lock)
        {
            return surface.PendingCount;
        }
    }

    private sealed class Surface(int id)
    {
        public readonly int Id = id;
        public readonly object Lock = new();
        public int Width;           // the image the application drew
        public int Height;
        public byte[]?[] Pending = [];  // per tile of the image: its pixels (Tile × Tile, RGBA) until they are sent, or null
        public int PendingCount;
        public ScrollRegion[] Regions = [];   // as of the last present
        public long Applied;                  // the input applied as of the last present
        public bool RegionsChanged;           // not sent yet
        public int ClientWidth;     // the canvas of the client (setBounds), which the shadow mirrors
        public int ClientHeight;
        public byte[] Shadow = [];
        public int Generation;
    }

    // The buffers of waiting tiles, kept for the next ones (a few frames' worth).
    private readonly Stack<byte[]> _free = new();

    private byte[] Rent()
    {
        lock (_free)
        {
            return _free.Count > 0 ? _free.Pop() : new byte[Tile * Tile * 4];
        }
    }

    private void Return(byte[] tile)
    {
        lock (_free)
        {
            if (_free.Count < 128)
            {
                _free.Push(tile);
            }
        }
    }

    /// <summary>The tiles that hold <paramref name="rect"/> (within an image of this size): what <see cref="Present"/> takes.</summary>
    internal static Rectangle Tiles(Rectangle rect, int width, int height)
    {
        rect.Intersect(new Rectangle(0, 0, width, height));
        if (rect.IsEmpty)
        {
            return Rectangle.Empty;
        }

        return Rectangle.FromLTRB(
            rect.Left / Tile * Tile,
            rect.Top / Tile * Tile,
            Math.Min(width, (rect.Right + Tile - 1) / Tile * Tile),
            Math.Min(height, (rect.Bottom + Tile - 1) / Tile * Tile));
    }

    /// <summary>
    ///  The application drew: copies the tiles of <paramref name="rect"/> (whole tiles, see <see cref="Tiles"/>; all of
    ///  the image when its size changed) from <paramref name="pixels"/>, the pixel at the rectangle's top left, rows
    ///  <paramref name="stride"/> bytes apart, as RGBA (<paramref name="bgra"/>: converted from WPF's premultiplied BGRA;
    ///  <paramref name="transparent"/>: its alpha kept and divided out, else made opaque).
    /// </summary>
    /// <param name="regions">The window's scroll regions as of these pixels, and <paramref name="applied"/> the input they show (null: unchanged).</param>
    internal unsafe void Present(int id, int width, int height, Rectangle rect, nint pixels, int stride, bool bgra, bool transparent = false, ScrollRegion[]? regions = null, long applied = 0)
    {
        if (rect != Tiles(rect, width, height))
        {
            throw new ArgumentException("The rectangle is not made of whole tiles.", nameof(rect));
        }

        Surface surface = Get(id);
        lock (surface.Lock)
        {
            if (surface.Width != width || surface.Height != height)
            {
                if (rect != new Rectangle(0, 0, width, height))
                {
                    throw new ArgumentException("A new size is presented whole.", nameof(rect));
                }

                ReleaseLocked(surface);
                surface.Width = width;
                surface.Height = height;
                surface.Pending = new byte[]?[TilesX(width) * TilesY(height)];
            }

            if (regions is not null)
            {
                SetRegionsLocked(surface, regions, applied);
            }

            if (rect.IsEmpty)
            {
                if (surface.RegionsChanged)
                {
                    _signal.Set();
                }

                return;
            }

            int columns = TilesX(width);
            for (int ty = rect.Top / Tile; ty < TilesY(rect.Bottom); ty++)
            {
                for (int tx = rect.Left / Tile; tx < TilesX(rect.Right); tx++)
                {
                    int index = (ty * columns) + tx;
                    byte[]? tile = surface.Pending[index];
                    if (tile is null)
                    {
                        tile = surface.Pending[index] = Rent();
                        surface.PendingCount++;
                    }

                    int w = Math.Min(Tile, width - (tx * Tile));
                    int h = Math.Min(Tile, height - (ty * Tile));
                    byte* source = (byte*)pixels + (((ty * Tile) - rect.Top) * (long)stride) + (((tx * Tile) - rect.Left) * 4);
                    fixed (byte* target = tile)
                    {
                        for (int row = 0; row < h; row++)
                        {
                            uint* from = (uint*)(source + (row * (long)stride));
                            uint* to = (uint*)(target + (row * Tile * 4));
                            if (bgra)
                            {
                                ToRgba(from, to, w, transparent);
                            }
                            else
                            {
                                Buffer.MemoryCopy(from, to, w * 4, w * 4);
                            }
                        }
                    }
                }
            }
        }

        _signal.Set();
    }

    /// <summary>
    ///  The scroll regions of a window and the input applied (they go with its next frame when they changed). The window
    ///  gives them with its pixels (<see cref="Present"/>), so the positions are those of the pixels sent.
    /// </summary>
    internal void SetScrollRegions(int id, ScrollRegion[] regions, long applied = 0)
    {
        Surface surface = Get(id);
        lock (surface.Lock)
        {
            SetRegionsLocked(surface, regions, applied);
        }

        _signal.Set();
    }

    private static void SetRegionsLocked(Surface surface, ScrollRegion[] regions, long applied)
    {
        bool none = regions.Length == 0 && surface.Regions.Length == 0;
        if (none || (surface.Applied == applied && surface.Regions.AsSpan().SequenceEqual(regions)))
        {
            // Nothing the page predicts with (a window without regions needs no acknowledgement of its input).
            surface.Applied = applied;
            return;
        }

        surface.Regions = regions;
        surface.Applied = applied;
        surface.RegionsChanged = true;
    }

    private void ReleaseLocked(Surface surface)
    {
        for (int i = 0; i < surface.Pending.Length; i++)
        {
            if (surface.Pending[i] is { } tile)
            {
                Return(tile);
                surface.Pending[i] = null;
            }
        }

        surface.PendingCount = 0;
    }

    /// <summary>
    ///  The client's canvas of a window has this size (setBounds): a new size clears it, so the shadow is cleared too.
    ///  Called under the send lock, with the setBounds queued under it: the frames encoded against the cleared shadow
    ///  (every tile of the window, at its new size) reach the client after it, which clears its copy then.
    /// </summary>
    internal void SetClientSize(int id, int width, int height)
    {
        Surface surface = Get(id);
        lock (_sendLock)
        lock (surface.Lock)
        {
            if (surface.ClientWidth == width && surface.ClientHeight == height)
            {
                return;
            }

            ResetLocked(surface, width, height);
        }

        _signal.Set();
    }

    internal void Remove(int id)
    {
        lock (_lock)
        {
            _surfaces.Remove(id);
        }
    }

    /// <summary>A client connected (or reconnected): it has nothing, so every window is sent in full.</summary>
    internal void OnConnected(int connection)
    {
        Surface[] surfaces;
        lock (_lock)
        {
            Connection = connection;
            _connected = true;
            _inFlight = 0;
            surfaces = [.. _surfaces.Values];
        }

        foreach (Surface surface in surfaces)
        {
            lock (surface.Lock)
            {
                ResetLocked(surface, surface.ClientWidth, surface.ClientHeight);
            }
        }

        _signal.Set();
    }

    internal void OnDisconnected()
    {
        lock (_lock)
        {
            _connected = false;
        }
    }

    /// <summary>The client applied a frame.</summary>
    internal void OnAcknowledged()
    {
        lock (_lock)
        {
            _inFlight = Math.Max(0, _inFlight - 1);
        }

        _signal.Set();
    }

    private Surface Get(int id)
    {
        lock (_lock)
        {
            if (!_surfaces.TryGetValue(id, out Surface? surface))
            {
                surface = new Surface(id);
                _surfaces[id] = surface;
            }

            return surface;
        }
    }

    /// <summary>
    ///  The client's canvas is new (a new size, a new client): it has nothing, so every tile of the image waits to be
    ///  sent. The tiles that were not waiting are what the old shadow has (when it is the size of the image; when it is
    ///  not, the image changed size since and all of it is waiting already).
    /// </summary>
    private void ResetLocked(Surface surface, int clientWidth, int clientHeight)
    {
        if (surface.Width > 0 && surface.ClientWidth == surface.Width && surface.ClientHeight == surface.Height)
        {
            int columns = TilesX(surface.Width);
            int stride = surface.Width * 4;
            for (int index = 0; index < surface.Pending.Length; index++)
            {
                if (surface.Pending[index] is not null)
                {
                    continue;
                }

                byte[] tile = surface.Pending[index] = Rent();
                surface.PendingCount++;
                int x = index % columns * Tile;
                int y = index / columns * Tile;
                int w = Math.Min(Tile, surface.Width - x);
                int h = Math.Min(Tile, surface.Height - y);
                for (int row = 0; row < h; row++)
                {
                    surface.Shadow.AsSpan(((y + row) * stride) + (x * 4), w * 4).CopyTo(tile.AsSpan(row * Tile * 4));
                }
            }
        }

        if (surface.Shadow.Length == clientWidth * clientHeight * 4)
        {
            Array.Clear(surface.Shadow);
        }
        else
        {
            surface.Shadow = [];
            surface.Shadow = new byte[clientWidth * clientHeight * 4];
        }

        surface.ClientWidth = clientWidth;
        surface.ClientHeight = clientHeight;
        surface.Generation++;
        surface.RegionsChanged = surface.Regions.Length > 0;
    }

    private static int TilesX(int width) => (width + Tile - 1) / Tile;

    private static int TilesY(int height) => (height + Tile - 1) / Tile;

    /// <summary>A row of the window's current picture, in one column of tiles: the waiting tile's or the shadow's.</summary>
    private static Span<byte> Current(Surface surface, int x, int w, int y)
    {
        byte[]? tile = surface.Pending[((y / Tile) * TilesX(surface.Width)) + (x / Tile)];
        return tile is null
            ? surface.Shadow.AsSpan((((y * surface.Width) + x) * 4), w * 4)
            : tile.AsSpan((((y % Tile) * Tile) + (x % Tile)) * 4, w * 4);
    }

    private void Run()
    {
        while (!_disposed)
        {
            _signal.WaitOne(1000);
            while (!_disposed && TrySendOne())
            {
            }
        }
    }

    /// <summary>Encodes and sends one window's changes, if there is a window to send and room in flight.</summary>
    private bool TrySendOne()
    {
        Surface[] surfaces;
        int connection;
        lock (_lock)
        {
            if (!_connected || _inFlight >= MaxInFlight)
            {
                return false;
            }

            connection = Connection;
            surfaces = [.. _surfaces.Values];
        }

        foreach (Surface surface in surfaces)
        {
            byte[]? ops;
            double encodeMs;
            int generation;
            int width;
            int height;
            lock (surface.Lock)
            {
                // Nothing until the client's canvas has the size the application drew at (setBounds follows the resize).
                if ((surface.PendingCount == 0 && !surface.RegionsChanged) || surface.Width != surface.ClientWidth || surface.Height != surface.ClientHeight || surface.Width == 0)
                {
                    continue;
                }

                double start = RemotePlatform.StatsEnabled ? RemotePlatform.StatsNow : 0;
                ops = Encode(surface);
                encodeMs = RemotePlatform.StatsEnabled ? RemotePlatform.StatsNow - start : 0;
                generation = surface.Generation;
                width = surface.Width;
                height = surface.Height;
            }

            if (ops is null)
            {
                continue;
            }

            byte[] message;
            lock (_lock)
            {
                if (connection != Connection || !_connected)
                {
                    return false;
                }

                _sequence++;
                double start = RemotePlatform.StatsEnabled ? RemotePlatform.StatsNow : 0;
                message = Frame(_sequence, surface.Id, width, height, ops);
                _inFlight++;
                if (RemotePlatform.StatsEnabled)
                {
                    RemotePlatform.Stats(FormattableString.Invariant(
                        $"frame {_sequence} window {surface.Id} {Describe(ops)} ops={ops.Length} sent={message.Length} encode={encodeMs:F1}ms deflate={RemotePlatform.StatsNow - start:F1}ms inflight={_inFlight} {Memory()}"));
                }
            }

            // A window resized or a client reconnected meanwhile: its shadow was cleared and every tile marked again. Checked
            // and sent under the send lock, as a setBounds clears the shadow and is sent: a frame sent before that
            // setBounds has the old size (the client drops it), one sent after it was encoded against the cleared shadow.
            // (Checked here and sent later, a frame of the new size encoded at once could go before its setBounds: the
            // client dropped it for its size, then cleared its copy, and the window stayed black.)
            bool sent;
            lock (_sendLock)
            {
                bool current;
                lock (surface.Lock)
                {
                    current = surface.Generation == generation;
                }

                sent = current && _send(connection, message);
            }

            if (!sent)
            {
                OnAcknowledged();
                continue;
            }

            BytesSent += message.Length;
            FramesSent++;
            return true;
        }

        return false;
    }

    /// <summary>The operations for the waiting tiles of a surface (null: nothing differs), updating its shadow. Under its lock.</summary>
    private byte[]? Encode(Surface surface)
    {
        int columns = TilesX(surface.Width);
        int rows = TilesY(surface.Height);
        using MemoryStream ops = new();
        Span<byte> head = stackalloc byte[13];
        byte[] xor = new byte[Tile * Tile * 4];
        Dictionary<uint, byte> palette = new(256);
        byte[] indices = new byte[Tile * Tile];
        int stride = surface.Width * 4;
        EncodeScrolls(surface, columns, rows, ops);
        for (int index = 0; index < surface.Pending.Length; index++)
        {
            if (surface.Pending[index] is not { } tile)
            {
                continue;
            }

            surface.Pending[index] = null;
            surface.PendingCount--;
            int x = index % columns * Tile;
            int y = index / columns * Tile;
            int w = Math.Min(Tile, surface.Width - x);
            int h = Math.Min(Tile, surface.Height - y);
            Span<byte> Now(int row) => tile.AsSpan(row * Tile * 4, w * 4);
            Span<byte> Before(int row) => surface.Shadow.AsSpan(((y + row) * stride) + (x * 4), w * 4);
            bool same = true;
            for (int row = 0; row < h && same; row++)
            {
                same = Now(row).SequenceEqual(Before(row));
            }

            if (!same)
            {
                head[0] = Solid(tile, w, h, out uint color) ? OpSolid : OpXor;
                BinaryPrimitives.WriteUInt16LittleEndian(head[1..], (ushort)x);
                BinaryPrimitives.WriteUInt16LittleEndian(head[3..], (ushort)y);
                BinaryPrimitives.WriteUInt16LittleEndian(head[5..], (ushort)w);
                BinaryPrimitives.WriteUInt16LittleEndian(head[7..], (ushort)h);
                if (head[0] == OpSolid)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(head[9..], color);
                    ops.Write(head);
                }
                else
                {
                    // The tile XOR-ed with the client's, or as it is when that is simpler (new content, as a scroll
                    // brings in: the XOR of two unrelated pictures has the details of both). The simpler one has fewer
                    // pixels unlike the one before them, which is what deflate pays for.
                    int n = 0;
                    int rawChanges = 0;
                    int xorChanges = 0;
                    for (int row = 0; row < h; row++)
                    {
                        ReadOnlySpan<uint> now = MemoryMarshal.Cast<byte, uint>(Now(row));
                        ReadOnlySpan<uint> before = MemoryMarshal.Cast<byte, uint>(Before(row));
                        uint previousRaw = now[0];
                        uint previousXor = now[0] ^ before[0];
                        for (int i = 0; i < now.Length; i++)
                        {
                            uint pixel = now[i] ^ before[i];
                            rawChanges += now[i] != previousRaw ? 1 : 0;
                            xorChanges += pixel != previousXor ? 1 : 0;
                            previousRaw = now[i];
                            previousXor = pixel;
                            MemoryMarshal.Write(xor.AsSpan(n), in pixel);
                            n += 4;
                        }
                    }

                    if (rawChanges < xorChanges)
                    {
                        head[0] = OpRaw;
                        n = 0;
                        for (int row = 0; row < h; row++)
                        {
                            Now(row).CopyTo(xor.AsSpan(n));
                            n += w * 4;
                        }
                    }

                    WritePixels(ops, head[..9], MemoryMarshal.Cast<byte, uint>(xor.AsSpan(0, n)), palette, indices);
                }

                for (int row = 0; row < h; row++)
                {
                    Now(row).CopyTo(Before(row));
                }
            }

            Return(tile);
        }

        if (surface.RegionsChanged)
        {
            // After the pixels: the positions are those of the picture the page has once it applied them.
            surface.RegionsChanged = false;
            WriteRegions(ops, surface.Regions, surface.Applied);
        }

        return ops.Length == 0 ? null : ops.ToArray();
    }

    private static void WriteRegions(MemoryStream ops, ScrollRegion[] regions, long applied)
    {
        using BinaryWriter writer = new(ops, System.Text.Encoding.UTF8, leaveOpen: true);
        int count = Math.Min(regions.Length, ushort.MaxValue);
        writer.Write(OpRegions);
        writer.Write((ushort)count);
        writer.Write((uint)applied);
        foreach (ScrollRegion region in regions.AsSpan(0, count))
        {
            writer.Write((uint)region.Id);
            WriteRect(writer, region.Bounds);
            writer.Write(region.Position.X);
            writer.Write(region.Position.Y);
            writer.Write(region.Max.X);
            writer.Write(region.Max.Y);
            writer.Write((byte)region.Flags);
            writer.Write(region.Wheel);
            writer.Write(region.Deceleration);
            int opaque = Math.Min(region.Opaque.Length, ushort.MaxValue);
            writer.Write((ushort)opaque);
            foreach (Rectangle r in region.Opaque.AsSpan(0, opaque))
            {
                WriteRect(writer, r);
            }
        }

        static void WriteRect(BinaryWriter writer, Rectangle r)
        {
            writer.Write((ushort)Math.Clamp(r.X, 0, ushort.MaxValue));
            writer.Write((ushort)Math.Clamp(r.Y, 0, ushort.MaxValue));
            writer.Write((ushort)Math.Clamp(r.Width, 0, ushort.MaxValue));
            writer.Write((ushort)Math.Clamp(r.Height, 0, ushort.MaxValue));
        }
    }

    // The size of a region (without its opaque rectangles) in an OpRegions operation.
    private const int RegionSize = 4 + 8 + 16 + 1 + 4 + 4 + 2;

    /// <summary>The size of an OpRegions operation that starts at <paramref name="p"/>.</summary>
    private static int RegionsSize(ReadOnlySpan<byte> ops, int p)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(ops[(p + 1)..]);
        int q = p + 7;
        for (int i = 0; i < count; i++)
        {
            q += RegionSize;
            q += BinaryPrimitives.ReadUInt16LittleEndian(ops[(q - 2)..]) * 8;
        }

        return q - p;
    }

    /// <summary>The size of the operation that starts at <paramref name="p"/>.</summary>
    private static int OpSize(ReadOnlySpan<byte> ops, int p)
    {
        byte op = ops[p];
        int kind = op & ~OpIndexed;
        if (kind == OpRegions)
        {
            return RegionsSize(ops, p);
        }

        int w = BinaryPrimitives.ReadUInt16LittleEndian(ops[(p + 5)..]);
        int h = BinaryPrimitives.ReadUInt16LittleEndian(ops[(p + 7)..]);
        return 9 + (kind == OpSolid ? 4 : kind == OpCopy ? 2 : (op & OpIndexed) != 0 ? 1 + ((ops[p + 9] + 1) * 4) + (w * h) : w * h * 4);
    }

    /// <summary>The scroll regions of a frame's (inflated) operations and the input applied, if it has them (the tests).</summary>
    internal static ScrollRegion[]? Regions(ReadOnlySpan<byte> ops, out long applied)
    {
        applied = 0;
        for (int p = 0; p < ops.Length; p += OpSize(ops, p))
        {
            if (ops[p] != OpRegions)
            {
                continue;
            }

            int count = BinaryPrimitives.ReadUInt16LittleEndian(ops[(p + 1)..]);
            applied = BinaryPrimitives.ReadUInt32LittleEndian(ops[(p + 3)..]);
            var regions = new ScrollRegion[count];
            int q = p + 7;
            for (int i = 0; i < count; i++)
            {
                int id = (int)BinaryPrimitives.ReadUInt32LittleEndian(ops[q..]);
                Rectangle bounds = Rect(ops, q + 4);
                Point position = new(BinaryPrimitives.ReadInt32LittleEndian(ops[(q + 12)..]), BinaryPrimitives.ReadInt32LittleEndian(ops[(q + 16)..]));
                Point max = new(BinaryPrimitives.ReadInt32LittleEndian(ops[(q + 20)..]), BinaryPrimitives.ReadInt32LittleEndian(ops[(q + 24)..]));
                var flags = (RegionFlags)ops[q + 28];
                float wheel = BinaryPrimitives.ReadSingleLittleEndian(ops[(q + 29)..]);
                float deceleration = BinaryPrimitives.ReadSingleLittleEndian(ops[(q + 33)..]);
                int n = BinaryPrimitives.ReadUInt16LittleEndian(ops[(q + 37)..]);
                q += RegionSize;
                var opaque = new Rectangle[n];
                for (int k = 0; k < n; k++, q += 8)
                {
                    opaque[k] = Rect(ops, q);
                }

                regions[i] = new ScrollRegion(id, bounds, position, max, flags, wheel, deceleration, opaque);
            }

            return regions;
        }

        return null;

        static Rectangle Rect(ReadOnlySpan<byte> ops, int q) => new(
            BinaryPrimitives.ReadUInt16LittleEndian(ops[q..]), BinaryPrimitives.ReadUInt16LittleEndian(ops[(q + 2)..]),
            BinaryPrimitives.ReadUInt16LittleEndian(ops[(q + 4)..]), BinaryPrimitives.ReadUInt16LittleEndian(ops[(q + 6)..]));
    }

    /// <summary>
    ///  Writes a raw or XOR tile (<paramref name="head"/>: the kind, x, y, w, h) and its pixels: indexed
    ///  (<see cref="OpIndexed"/>) when they have at most 256 colors, as they are otherwise.
    /// </summary>
    private static void WritePixels(MemoryStream ops, Span<byte> head, ReadOnlySpan<uint> pixels, Dictionary<uint, byte> palette, byte[] indices)
    {
        palette.Clear();
        bool indexed = true;
        for (int i = 0; i < pixels.Length; i++)
        {
            if (!palette.TryGetValue(pixels[i], out byte index))
            {
                if (palette.Count == 256)
                {
                    indexed = false;
                    break;
                }

                index = (byte)palette.Count;
                palette.Add(pixels[i], index);
            }

            indices[i] = index;
        }

        if (!indexed)
        {
            ops.Write(head);
            ops.Write(MemoryMarshal.AsBytes(pixels));
            return;
        }

        head[0] |= OpIndexed;
        ops.Write(head);
        ops.WriteByte((byte)(palette.Count - 1));
        Span<byte> color = stackalloc byte[4];
        foreach (KeyValuePair<uint, byte> entry in palette)
        {
            // A Dictionary enumerates in insertion order while nothing was removed: the order of the indices.
            BinaryPrimitives.WriteUInt32LittleEndian(color, entry.Key);
            ops.Write(color);
        }

        ops.Write(indices, 0, pixels.Length);
    }

    /// <summary>
    ///  Scrolls: in each column of tiles with marked tiles, the rows that moved up or down since the client's picture
    ///  (a scrolled list, grid or page) are sent as a copy of what the client has (<see cref="OpCopy"/>: x, y, w, h,
    ///  then the row they come from), applied to the shadow at once, so the tiles that follow differ only where new
    ///  content came in. Neighbouring columns that moved alike are one copy.
    /// </summary>
    private static void EncodeScrolls(Surface surface, int columns, int rows, MemoryStream ops)
    {
        int stride = surface.Width * 4;
        (int X, int W, int Top, int Bottom, int From)? pending = null;
        Span<byte> head = stackalloc byte[11];
        for (int tx = 0; tx < columns; tx++)
        {
            int first = -1;
            int last = -1;
            for (int ty = 0; ty < rows; ty++)
            {
                if (surface.Pending[(ty * columns) + tx] is not null)
                {
                    first = first < 0 ? ty : first;
                    last = ty;
                }
            }

            (int X, int W, int Top, int Bottom, int From)? copy = null;
            if (first >= 0)
            {
                int x = tx * Tile;
                int w = Math.Min(Tile, surface.Width - x);
                int top = first * Tile;
                int bottom = Math.Min(surface.Height, (last + 1) * Tile);
                if (last - first >= 2 && FindScroll(surface, x, w, top, bottom) is { } found)
                {
                    copy = (x, w, found.Top, found.Bottom, found.From);
                }
            }

            if (pending is { } p && copy is { } c && p.X + p.W == c.X && p.Top == c.Top && p.Bottom == c.Bottom && p.From == c.From)
            {
                pending = (p.X, p.W + c.W, p.Top, p.Bottom, p.From);
                continue;
            }

            if (pending is { } done)
            {
                WriteCopy(surface, stride, ops, head, done);
            }

            pending = copy;
        }

        if (pending is { } rest)
        {
            WriteCopy(surface, stride, ops, head, rest);
        }
    }

    private static void WriteCopy(Surface surface, int stride, MemoryStream ops, Span<byte> head, (int X, int W, int Top, int Bottom, int From) copy)
    {
        head[0] = OpCopy;
        BinaryPrimitives.WriteUInt16LittleEndian(head[1..], (ushort)copy.X);
        BinaryPrimitives.WriteUInt16LittleEndian(head[3..], (ushort)copy.Top);
        BinaryPrimitives.WriteUInt16LittleEndian(head[5..], (ushort)copy.W);
        BinaryPrimitives.WriteUInt16LittleEndian(head[7..], (ushort)(copy.Bottom - copy.Top));
        BinaryPrimitives.WriteUInt16LittleEndian(head[9..], (ushort)copy.From);
        ops.Write(head);
        CopyRows(surface.Shadow, stride, copy.X, copy.W, copy.Top, copy.Bottom - copy.Top, copy.From);
    }

    /// <summary>Copies <paramref name="h"/> rows of a column from row <paramref name="from"/> to row <paramref name="y"/> (the client does the same).</summary>
    internal static void CopyRows(byte[] image, int stride, int x, int w, int y, int h, int from)
    {
        // Downwards from the top when the rows move up, from the bottom when they move down: no row is read after it was written.
        for (int i = 0; i < h; i++)
        {
            int row = from > y ? i : h - 1 - i;
            image.AsSpan(((from + row) * stride) + (x * 4), w * 4).CopyTo(image.AsSpan(((y + row) * stride) + (x * 4), w * 4));
        }
    }

    /// <summary>
    ///  The rows of a column, between <paramref name="top"/> and <paramref name="bottom"/>, that are rows of the shadow
    ///  moved by the same distance (the longest such run), or null. The distance is voted by the rows whose content is
    ///  unique in both pictures (plain backgrounds say nothing), then the run is checked row by row.
    /// </summary>
    private static (int Top, int Bottom, int From)? FindScroll(Surface surface, int x, int w, int top, int bottom)
    {
        int stride = surface.Width * 4;
        int height = surface.Height;
        Span<byte> Shadow(int y) => surface.Shadow.AsSpan((y * stride) + (x * 4), w * 4);
        Span<byte> Now(int y) => Current(surface, x, w, y);

        // The shadow's rows over the whole height (content scrolled in from anywhere above or below the marked tiles).
        Dictionary<int, int> shadow = new(height);
        for (int y = 0; y < height; y++)
        {
            HashCode hash = default;
            hash.AddBytes(Shadow(y));
            int key = hash.ToHashCode();
            shadow[key] = shadow.ContainsKey(key) ? -1 : y;
        }

        Dictionary<int, int> votes = [];
        int seen = -1;
        for (int y = top; y < bottom; y++)
        {
            HashCode hash = default;
            hash.AddBytes(Now(y));
            int key = hash.ToHashCode();
            if (key == seen)
            {
                continue;
            }

            seen = key;
            if (shadow.TryGetValue(key, out int from) && from >= 0 && from != y)
            {
                votes[from - y] = votes.GetValueOrDefault(from - y) + 1;
            }
        }

        if (votes.Count == 0)
        {
            return null;
        }

        int shift = votes.MaxBy(v => v.Value).Key;
        int bestTop = 0;
        int bestLength = 0;
        int runTop = -1;
        for (int y = top; y <= bottom; y++)
        {
            bool same = y < bottom && y + shift >= 0 && y + shift < height && Now(y).SequenceEqual(Shadow(y + shift));
            if (same && runTop < 0)
            {
                runTop = y;
            }
            else if (!same && runTop >= 0)
            {
                if (y - runTop > bestLength)
                {
                    bestTop = runTop;
                    bestLength = y - runTop;
                }

                runTop = -1;
            }
        }

        // Rows that were already alike need nothing; a run worth a copy differs from the shadow where it is now.
        if (bestLength < MinCopyRows)
        {
            return null;
        }

        int changed = 0;
        for (int y = bestTop; y < bestTop + bestLength && changed < MinCopyRows; y++)
        {
            if (!Now(y).SequenceEqual(Shadow(y)))
            {
                changed++;
            }
        }

        return changed < MinCopyRows ? null : (bestTop, bestTop + bestLength, bestTop + shift);
    }

    private static bool Solid(byte[] tile, int w, int h, out uint color)
    {
        color = MemoryMarshal.Read<uint>(tile);
        for (int row = 0; row < h; row++)
        {
            ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(tile.AsSpan(row * Tile * 4, w * 4));
            if (pixels.IndexOfAnyExcept(color) >= 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///  A frame message: sequence, window, the surface size (all little-endian u32/u16), then the operations deflated
    ///  (raw deflate: the client inflates with DecompressionStream("deflate-raw")).
    /// </summary>
    internal static byte[] Frame(uint sequence, int window, int width, int height, byte[] ops)
    {
        using MemoryStream message = new();
        Span<byte> head = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(head, sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(head[4..], (uint)window);
        BinaryPrimitives.WriteUInt16LittleEndian(head[8..], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(head[10..], (ushort)height);
        message.Write(head);
        using (DeflateStream deflate = new(message, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(ops);
        }

        return message.ToArray();
    }

    /// <summary>The managed memory, for the stats lines: the heap now, all allocated so far, what the GC held at its last collection, the collections by generation.</summary>
    private static string Memory()
    {
        GCMemoryInfo info = GC.GetGCMemoryInfo();
        return FormattableString.Invariant(
            $"managed={GC.GetTotalMemory(false) / 1048576.0:F1}MB allocated={GC.GetTotalAllocatedBytes() / 1048576.0:F1}MB committed@gc={info.TotalCommittedBytes / 1048576.0:F1}MB gcs={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
    }

    /// <summary>The kinds of a frame's (inflated) operations, the <see cref="OpIndexed"/> flag included.</summary>
    internal static List<byte> Kinds(ReadOnlySpan<byte> ops)
    {
        List<byte> kinds = [];
        int p = 0;
        while (p < ops.Length)
        {
            kinds.Add(ops[p]);
            p += OpSize(ops, p);
        }

        return kinds;
    }

    /// <summary>The operations of a frame by kind, for the stats lines: "solid 3 xor 12 (8 indexed) raw 4 (4 indexed) copy 1".</summary>
    internal static string Describe(byte[] ops)
    {
        List<byte> kinds = Kinds(ops);
        int Count(int kind, bool indexed = false) => kinds.Count(k => (k & ~OpIndexed) == kind && (!indexed || (k & OpIndexed) != 0));
        return FormattableString.Invariant(
            $"solid {Count(OpSolid)} xor {Count(OpXor)} ({Count(OpXor, true)} indexed) raw {Count(OpRaw)} ({Count(OpRaw, true)} indexed) copy {Count(OpCopy)} regions {Count(OpRegions)}");
    }

    /// <summary>Inflates the operations of a frame message (for the stats and the tests).</summary>
    internal static byte[] Operations(byte[] message)
    {
        using MemoryStream ops = new();
        using (DeflateStream inflate = new(new MemoryStream(message, 12, message.Length - 12), CompressionMode.Decompress))
        {
            inflate.CopyTo(ops);
        }

        return ops.ToArray();
    }

    /// <summary>Applies a frame message to an RGBA image (what the client does; for the tests).</summary>
    internal static (uint Sequence, int Window, int Width, int Height) Apply(byte[] message, byte[] image)
    {
        uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(message);
        int window = (int)BinaryPrimitives.ReadUInt32LittleEndian(message.AsSpan(4));
        int width = BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(8));
        int height = BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(10));
        byte[] data = Operations(message);
        int p = 0;
        while (p < data.Length)
        {
            byte op = data[p];
            if (op == OpRegions)
            {
                p += RegionsSize(data, p);
                continue;
            }

            int x = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 1));
            int y = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 3));
            int w = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 5));
            int h = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p + 7));
            p += 9;
            if (op == OpCopy)
            {
                CopyRows(image, width * 4, x, w, y, h, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(p)));
                p += 2;
                continue;
            }

            byte[] pixels = data;
            int start = p;
            if ((op & OpIndexed) != 0)
            {
                int count = data[p] + 1;
                pixels = new byte[w * h * 4];
                for (int i = 0; i < w * h; i++)
                {
                    data.AsSpan(p + 1 + (data[p + 1 + (count * 4) + i] * 4), 4).CopyTo(pixels.AsSpan(i * 4));
                }

                start = 0;
                p += 1 + (count * 4) + (w * h) - (w * h * 4); // the step below adds the RGBA size
                op &= unchecked((byte)~OpIndexed);
            }

            for (int row = 0; row < h; row++)
            {
                int offset = (((y + row) * width) + x) * 4;
                if (op == OpSolid)
                {
                    MemoryMarshal.Cast<byte, uint>(image.AsSpan(offset, w * 4)).Fill(MemoryMarshal.Read<uint>(data.AsSpan(p)));
                }
                else if (op == OpRaw)
                {
                    pixels.AsSpan(start + (row * w * 4), w * 4).CopyTo(image.AsSpan(offset, w * 4));
                }
                else
                {
                    for (int i = 0; i < w * 4; i++)
                    {
                        image[offset + i] ^= pixels[start + (row * w * 4) + i];
                    }
                }
            }

            p += op == OpSolid ? 4 : w * h * 4;
        }

        return (sequence, window, width, height);
    }

    /// <summary>
    ///  Premultiplied BGRA (WPF's frames, 0xAARRGGBB little-endian) to the canvas's RGBA (0xAABBGGRR): opaque (alpha 255),
    ///  or with straight alpha for a transparent window (a canvas holds straight alpha).
    /// </summary>
    internal static unsafe void ToRgba(uint* source, uint* target, int count, bool transparent)
    {
        for (int i = 0; i < count; i++)
        {
            uint v = source[i];
            uint a = transparent ? v >> 24 : 255;
            if (a == 255)
            {
                target[i] = (v & 0x0000FF00u) | ((v >> 16) & 0xFFu) | ((v & 0xFFu) << 16) | 0xFF000000u;
            }
            else if (a == 0)
            {
                target[i] = 0;
            }
            else
            {
                uint b = Math.Min(255u, ((v & 0xFFu) * 255u) / a), g = Math.Min(255u, (((v >> 8) & 0xFFu) * 255u) / a), r = Math.Min(255u, (((v >> 16) & 0xFFu) * 255u) / a);
                target[i] = (a << 24) | (b << 16) | (g << 8) | r;
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _signal.Set();
        _thread.Join(1000);
        _signal.Dispose();
    }
}
