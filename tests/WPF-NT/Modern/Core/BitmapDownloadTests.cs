// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfNt.Modern.Tests;

/// <summary>
/// An image from an http URI downloads to a temporary file before it is decoded. Outside Windows there is no WinInet
/// cache folder to put it in (the call threw DllNotFoundException for wininet.dll): the platform's temp folder is used.
/// </summary>
public sealed class BitmapDownloadTests : ModernTest
{
    [Test]
    public void AnImageFromAnHttpUriDownloadsAndDecodes()
    {
        var pixels = BitmapSource.Create(2, 3, 96, 96, PixelFormats.Bgra32, null, new byte[2 * 3 * 4], 2 * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        using var png = new MemoryStream();
        encoder.Save(png);
        byte[] bytes = png.ToArray();

        int port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            HttpListenerContext context = await listener.GetContextAsync();
            context.Response.ContentType = "image/png";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        });

        var image = new BitmapImage(new Uri($"http://127.0.0.1:{port}/image.png"));
        Exception failed = null;
        image.DownloadFailed += (_, e) => failed = e.ErrorException;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (image.IsDownloading && failed is null && watch.Elapsed < TimeSpan.FromSeconds(20))
        {
            DoEvents();
        }

        True(failed is null, failed?.ToString() ?? string.Empty);
        True(!image.IsDownloading, "the download did not end");
        Equal((2, 3), (image.PixelWidth, image.PixelHeight));
    }

    private static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }
}
