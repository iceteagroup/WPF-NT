// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfNt.Modern.Tests;

/// <summary>An <see cref="Image"/> releases the source that it no longer has.</summary>
public sealed class ImageWithoutSourceTests : ModernTest
{
    [Test]
    public void SourceClearedAfterTheImageLeftTheTree_IsReleased()
    {
        var root = new Grid();
        Host(root, 100, 100);
        var image = new Image();
        WeakReference bitmap = ShowAndRemove(root, image);
        DoEvents(50);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        True(!bitmap.IsAlive, "the image keeps its old source");
        GC.KeepAlive(image);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ShowAndRemove(Grid root, Image image)
    {
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        image.Source = bitmap;
        root.Children.Add(image);
        DoEvents(50);
        root.Children.Remove(image);
        image.Source = null;
        return new WeakReference(bitmap);
    }
}
