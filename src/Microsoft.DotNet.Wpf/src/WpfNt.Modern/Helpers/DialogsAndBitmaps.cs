// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Dialog windows that return a result, as the selector-style dialects show them:
/// <c>var album = await dialog.ShowDialog&lt;Album&gt;(owner);</c> in the owner, <c>Close(album)</c> in the dialog.
/// </summary>
/// <remarks>
/// The dialog is shown modally (WPF's <see cref="Window.ShowDialog"/>, started from the dispatcher), and the task
/// completes when it closes: with the value passed to <see cref="Close(Window, object)"/>, else the type's default.
/// </remarks>
public static class WindowDialogs
{
    private static readonly DependencyProperty ResultProperty = DependencyProperty.RegisterAttached(
        "Result", typeof(object), typeof(WindowDialogs), new PropertyMetadata(null));

    /// <summary>Shows the dialog over its owner; the task completes with its result when it closes.</summary>
    public static Task<T> ShowDialog<T>(this Window dialog, Window owner)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        var completion = new TaskCompletionSource<T>();
        dialog.Owner = owner;
        dialog.Closed += (s, e) => completion.TrySetResult(dialog.GetValue(ResultProperty) is T result ? result : default);
        dialog.Dispatcher.BeginInvoke(new Action(() => dialog.ShowDialog()));
        return completion.Task;
    }

    /// <summary>Shows the dialog over its owner; the task completes when it closes.</summary>
    public static Task ShowDialog(this Window dialog, Window owner) => dialog.ShowDialog<object>(owner);

    /// <summary>Shows the window over its owner (not modal): sets <see cref="Window.Owner"/>, then shows it.</summary>
    public static void Show(this Window window, Window owner)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.Owner = owner;
        window.Show();
    }

    /// <summary>Closes the window with a result (the result of <see cref="ShowDialog{T}(Window, Window)"/>).</summary>
    public static void Close(this Window window, object result)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.SetValue(ResultProperty, result);
        window.Close();
    }
}

/// <summary>Bitmaps decoded at a size and saved as PNG, as the selector-style dialects' bitmaps do.</summary>
public static class Bitmaps
{
    /// <summary>Loads an image at its own size; the bitmap is frozen (usable on any thread), the stream may be closed after it.</summary>
    public static BitmapImage Load(Stream stream) => Decode(stream, 0, 0);

    /// <summary>Loads an image file at its own size; the bitmap is frozen (usable on any thread), the file is not kept open.</summary>
    public static BitmapImage Load(string path)
    {
        using FileStream file = File.OpenRead(path);
        return Load(file);
    }

    /// <summary>Decodes an image to a width (the height keeps the aspect ratio); the bitmap is frozen (usable on any thread).</summary>
    public static BitmapImage DecodeToWidth(Stream stream, int width, object interpolationMode = null) => Decode(stream, width, 0);

    /// <summary>Decodes an image to a height (the width keeps the aspect ratio); the bitmap is frozen (usable on any thread).</summary>
    public static BitmapImage DecodeToHeight(Stream stream, int height, object interpolationMode = null) => Decode(stream, 0, height);

    /// <summary>Saves a bitmap as PNG.</summary>
    public static void Save(this BitmapSource bitmap, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(stream);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    /// <summary>Saves a bitmap as PNG to a file.</summary>
    public static void Save(this BitmapSource bitmap, string path)
    {
        using FileStream file = File.Create(path);
        Save(bitmap, file);
    }

    private static BitmapImage Decode(Stream stream, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.DecodePixelHeight = height;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
