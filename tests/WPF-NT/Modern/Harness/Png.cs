// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

/// <summary>Saves snapshots with WPF's PNG encoder.</summary>
internal static class Png
{
    /// <summary>Writes premultiplied BGRA pixels as a PNG file.</summary>
    public static void Write(string path, byte[] premultipliedBgra, int width, int height)
    {
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, premultipliedBgra, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }
}
