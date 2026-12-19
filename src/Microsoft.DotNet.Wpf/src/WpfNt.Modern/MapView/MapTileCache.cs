// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls;

/// <summary>
/// The raster tiles of MapView: an LRU cache of decoded (frozen) bitmaps, filled asynchronously by an injectable
/// fetcher (<see cref="Fetch"/>; HttpClient by default) with at most six downloads at a time.
/// </summary>
internal sealed class MapTileCache
{
    private const int Capacity = 512;
    private const int MaxConcurrent = 6;
    private static HttpClient s_client;
    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<(string Url, BitmapSource Image)>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Url, BitmapSource Image)> _order = new();
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _throttle = new(MaxConcurrent);
    private readonly Dictionary<string, BitmapSource> _dark = new(StringComparer.Ordinal);

    internal static MapTileCache Shared { get; } = new();

    /// <summary>Downloads the bytes of a tile URL (replaceable: tests and offline applications inject their own).</summary>
    internal Func<string, CancellationToken, Task<byte[]>> Fetch { get; set; } = DefaultFetch;

    /// <summary>Raised (on a worker thread) when a tile finished loading (or failed).</summary>
    internal event Action<string> TileLoaded;

    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>The cached tile, or null (a download is started when the URL was never requested).</summary>
    internal BitmapSource Get(string url, out bool cached)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(url, out LinkedListNode<(string Url, BitmapSource Image)> node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                cached = true;
                return node.Value.Image;
            }

            cached = false;
            if (!_pending.Add(url))
            {
                return null;
            }
        }

        _ = LoadAsync(url);
        return null;
    }

    /// <summary>The dark variant of a cached tile (the web control's CSS filter applied to the pixels).</summary>
    internal BitmapSource GetDark(string url, BitmapSource light)
    {
        lock (_lock)
        {
            if (_dark.TryGetValue(url, out BitmapSource dark))
            {
                return dark;
            }
        }

        BitmapSource result = DarkFilter(light) ?? light;
        lock (_lock)
        {
            if (_dark.Count > Capacity)
            {
                _dark.Clear();
            }

            _dark[url] = result;
        }

        return result;
    }

    internal void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
            _order.Clear();
            _pending.Clear();
            _dark.Clear();
        }
    }

    private async Task LoadAsync(string url)
    {
        BitmapSource image = null;
        await _throttle.WaitAsync().ConfigureAwait(false);
        try
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
            byte[] data = await Fetch(url, timeout.Token).ConfigureAwait(false);
            image = Decode(data);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or ArgumentException or IOException or InvalidOperationException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException)
        {
            image = null;
        }
        finally
        {
            _throttle.Release();
        }

        lock (_lock)
        {
            _pending.Remove(url);
            if (_entries.ContainsKey(url))
            {
                return;
            }

            _entries[url] = _order.AddFirst((url, image));
            while (_entries.Count > Capacity && _order.Last is { } last)
            {
                _order.RemoveLast();
                _entries.Remove(last.Value.Url);
                _dark.Remove(last.Value.Url);
            }
        }

        TileLoaded?.Invoke(url);
    }

    /// <summary>Decodes PNG/JPEG bytes into a frozen bitmap (usable from any thread).</summary>
    private static BitmapSource Decode(byte[] data)
    {
        if (data is null || data.Length == 0)
        {
            return null;
        }

        using var stream = new MemoryStream(data);
        BitmapFrame frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource bgra = frame.Format == PixelFormats.Bgra32 || frame.Format == PixelFormats.Pbgra32 ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, height = bgra.PixelHeight, stride = width * 4;
        byte[] pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);
        BitmapSource copy = BitmapSource.Create(width, height, 96, 96, bgra.Format, null, pixels, stride);
        copy.Freeze();
        return copy;
    }

    /// <summary>
    /// The CSS filter "invert(1) hue-rotate(180deg) brightness(.85) saturate(.7)" of the web control's dark map style:
    /// lightness inversion keeping the hue, then saturation 0.7 and brightness 0.85: out = 0.85 * (1 + 0.7 c - 1.7 Y).
    /// </summary>
    internal static BitmapSource DarkFilter(BitmapSource source)
    {
        try
        {
            BitmapSource bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = bgra.PixelWidth, height = bgra.PixelHeight, stride = width * 4;
            byte[] p = new byte[stride * height];
            bgra.CopyPixels(p, stride, 0);
            for (int i = 0; i < p.Length; i += 4)
            {
                double b = p[i] / 255.0, g = p[i + 1] / 255.0, r = p[i + 2] / 255.0;
                double y = (0.299 * r) + (0.587 * g) + (0.114 * b);
                p[i] = Channel(b, y);
                p[i + 1] = Channel(g, y);
                p[i + 2] = Channel(r, y);
            }

            BitmapSource result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, p, stride);
            result.Freeze();
            return result;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        static byte Channel(double c, double y) => (byte)Math.Round(Math.Clamp(0.85 * (1 + (0.7 * c) - (1.7 * y)), 0, 1) * 255);
    }

    private static async Task<byte[]> DefaultFetch(string url, CancellationToken cancellationToken)
    {
        HttpClient client = s_client ??= CreateClient();
        return await client.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
    }

    private static HttpClient CreateClient()
    {
        HttpClient client = new();

        // The OpenStreetMap tile usage policy requires an identifying User-Agent.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WpfNt-MapView/1.0");
        return client;
    }
}
