// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;

namespace WpfNt.Platform.Windowing;

/// <summary>
/// Text for the window decorations a backend draws itself (the Wayland backend's title bars where the compositor
/// draws none, as on GNOME), drawn with WPF's own text rendering: PresentationCore sets <see cref="Renderer"/>, so a
/// title looks like the application's text and needs no font code in the backend.
/// </summary>
public static class DecorationText
{
    /// <summary>
    /// Gets or sets the renderer (set by WPF NT's PresentationCore): text, font family, size in device pixels, bold,
    /// color; it returns premultiplied BGRA pixels on a transparent background (rows without padding), or null.
    /// Called on a dispatcher thread.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Func<string, string, double, bool, Rgb, (byte[] Pixels, int Width, int Height)?>? Renderer { get; set; }

    /// <summary>Draws a text, or returns null when no renderer is set or it failed.</summary>
    public static (byte[] Pixels, int Width, int Height)? Render(string text, string fontFamily, double pixelSize, bool bold, Rgb color)
    {
        if (Renderer is not { } renderer || string.IsNullOrEmpty(text))
        {
            return null;
        }

        try
        {
            return renderer(text, fontFamily, pixelSize, bold, color);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException or System.IO.IOException)
        {
            return null;
        }
    }
}
