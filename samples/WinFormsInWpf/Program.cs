// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.IO.Compression;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WinFormsInWpf;

/// <summary>
/// Runs the sample in a real window (SDL off Windows), or with <c>--snapshot FILE.png</c> renders it on the headless
/// platform, fills a few order lines through the Windows Forms controls and saves the window as a PNG.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;

        int index = Array.IndexOf(args, "--snapshot");
        string snapshot = index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        HeadlessPlatform headless = null;
        if (snapshot is not null)
        {
            headless = new HeadlessPlatform();
            WpfNt.Platform.PlatformServices.Use(headless);
        }
        else if (!OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("WPFNT_PLATFORM") is null)
        {
            WpfNt.Platform.PlatformServices.Use(new WpfNt.Platform.Sdl.SdlPlatform());
        }

        // Before any Windows Forms control exists: winforms-nt then draws through WPF NT.
        WindowsFormsHost.EnableWindowsFormsInterop();
        var app = new Application();
        if (snapshot is null)
        {
            return app.Run(new MainWindow());
        }

        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow { Left = 0, Top = 0 };
        window.Show();
        DoEvents(headless);

        // Drive the Windows Forms side like a user would.
        window.customers.SelectedIndex = 2;
        window.Orders.AddLine("Around the Horn", 0, 10, false);
        window.Orders.AddLine("Around the Horn", 5, 4, true);
        window.Orders.AddLine("Ernst Handel", 7, 12, false);
        window.Orders.AddLine("Ernst Handel", 2, 24, true);
        DoEvents(headless);

        HeadlessWindow frameWindow = headless.HeadlessWindows.Windows.First(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible);
        (byte[] pixels, int width, int height) = frameWindow.GetFrame() ?? throw new InvalidOperationException("no frame");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(snapshot)));
        WritePng(snapshot, pixels, width, height);
        Console.WriteLine($"snapshot -> {snapshot} ({width}x{height})");
        window.Close();
        return 0;
    }

    private static void DoEvents(HeadlessPlatform headless)
    {
        for (int i = 0; i < 40; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
    }

    // A minimal PNG writer (8-bit RGBA) for premultiplied BGRA frames.
    private static void WritePng(string path, byte[] bgra, int width, int height)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                int i = ((y * width) + x) * 4;
                byte a = bgra[i + 3];
                byte U(byte c) => a == 0 ? (byte)0 : (byte)Math.Min(255, ((c * 255) + (a / 2)) / a);
                raw.WriteByte(U(bgra[i + 2]));
                raw.WriteByte(U(bgra[i + 1]));
                raw.WriteByte(U(bgra[i]));
                raw.WriteByte(a);
            }
        }

        using FileStream file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteInt(header, 0, width);
        WriteInt(header, 4, height);
        header[8] = 8;
        header[9] = 6;
        Chunk(file, "IHDR", header);
        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(z);
        }

        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void WriteInt(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        WriteInt(length, 0, data.Length);
        stream.Write(length);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = Crc(typeBytes, 0xFFFFFFFF);
        crc = Crc(data, crc) ^ 0xFFFFFFFF;
        var crcBytes = new byte[4];
        WriteInt(crcBytes, 0, (int)crc);
        stream.Write(crcBytes);
    }

    private static uint Crc(byte[] data, uint crc)
    {
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc;
    }
}
