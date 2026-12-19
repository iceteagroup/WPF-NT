// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Spike S3: draw a red rectangle on a transparent 64x64 bitmap and check the pixels.
const int Size = 64;

var visual = new DrawingVisual();
using (DrawingContext dc = visual.RenderOpen())
{
    dc.DrawRectangle(Brushes.Red, null, new Rect(10, 10, 30, 20));
}

var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
bitmap.Render(visual);

byte[] pixels = new byte[Size * Size * 4];
bitmap.CopyPixels(pixels, Size * 4, 0);

uint Pixel(int x, int y) => BitConverter.ToUInt32(pixels, (y * Size + x) * 4);
Console.WriteLine($"inside  (20,20) = 0x{Pixel(20, 20):X8} (expected 0xFFFF0000)");
Console.WriteLine($"outside ( 5, 5) = 0x{Pixel(5, 5):X8} (expected 0x00000000)");

// Write the result as a PNG (WIC encoders come in phase 2, so the spike encodes it itself).
SpikePng.Write(args.Length > 0 ? args[0] : "rectangle.png", pixels, Size, Size);

// A richer scene for a visual check: transforms, opacity, child visuals with offsets, antialiased edges.
var root = new ContainerVisual();
var background = new DrawingVisual();
using (DrawingContext dc = background.RenderOpen())
{
    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3)), null, new Rect(0, 0, 200, 120));
    dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(10, 10, 80, 40));
    dc.PushTransform(new RotateTransform(30, 140, 60));
    dc.PushOpacity(0.6);
    dc.DrawRectangle(Brushes.OrangeRed, null, new Rect(110, 35, 60, 50));
    dc.Pop();
    dc.Pop();
}

var child = new DrawingVisual { Offset = new Vector(20, 70) };
using (DrawingContext dc = child.RenderOpen())
{
    dc.DrawRectangle(Brushes.SeaGreen, null, new Rect(0, 0, 60.5, 30.25));
}

root.Children.Add(background);
root.Children.Add(child);
var scene = new RenderTargetBitmap(400, 240, 192, 192, PixelFormats.Pbgra32);
scene.Render(root);
byte[] scenePixels = new byte[400 * 240 * 4];
scene.CopyPixels(scenePixels, 400 * 4, 0);
SpikePng.Write(args.Length > 1 ? args[1] : "scene.png", scenePixels, 400, 240);

bool ok = Pixel(20, 20) == 0xFFFF0000 && Pixel(5, 5) == 0;
Console.WriteLine(ok ? "PASS" : "FAIL");
return ok ? 0 : 1;

internal static class SpikePng
{
    // Minimal PNG writer: 8-bit RGBA, no filtering, zlib from the BCL.
    public static void Write(string path, byte[] premultipliedBgra, int width, int height)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                byte a = premultipliedBgra[i + 3];
                byte Unpremultiply(byte c) => a == 0 ? (byte)0 : (byte)Math.Min(255, (c * 255 + a / 2) / a);
                raw.WriteByte(Unpremultiply(premultipliedBgra[i + 2]));
                raw.WriteByte(Unpremultiply(premultipliedBgra[i + 1]));
                raw.WriteByte(Unpremultiply(premultipliedBgra[i]));
                raw.WriteByte(a);
            }
        }

        var compressed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(z);
        }

        using FileStream file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var buffer = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buffer, crc);
        stream.Write(buffer);
    }

    private static uint Crc(uint crc, byte[] data)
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
