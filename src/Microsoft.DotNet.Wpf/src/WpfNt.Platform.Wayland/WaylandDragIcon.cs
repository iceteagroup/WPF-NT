// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The icon surface of a drag out of a window (<c>wl_data_device.start_drag</c>), which the compositor moves with the
/// pointer: a thumbnail of the dragged image (at most 128 logical units, the pointer at its center, as the Windows
/// backend's shell drag image), else a small page WPF NT draws (with lines for text, a stack for files), below and
/// right of the pointer so the drop target stays visible, as the macOS and Windows backends show a default image.
/// WPF NT's <c>DragDrop</c> has no image of its own to give (WPF has no drag image API). <c>WPFNT_DRAG_IMAGE=0</c>
/// drags without an icon.
/// </summary>
internal sealed class WaylandDragIcon : IDisposable
{
    private WlObject? _surface;
    private WlObject? _viewport;
    private WaylandBuffer? _buffer;

    private WaylandDragIcon(WlObject surface, WlObject? viewport, WaylandBuffer buffer)
    {
        _surface = surface;
        _viewport = viewport;
        _buffer = buffer;
    }

    /// <summary>Gets the icon's surface (the <c>icon</c> argument of <c>start_drag</c>).</summary>
    internal WlObject? Surface => _surface;

    /// <summary>Gets the icon's buffer (for tests).</summary>
    internal WaylandBuffer? Buffer => _buffer;

    /// <summary>The icon of a drag at a window's scale, for <c>start_drag</c> (then <see cref="Show"/>); null without one.</summary>
    internal static WaylandDragIcon? Create(WaylandConnection connection, PlatformClipboardContent content, double scale)
    {
        if (Environment.GetEnvironmentVariable("WPFNT_DRAG_IMAGE") == "0" || connection.Compositor is not { } compositor || connection.Shm is not { } shm)
        {
            return null;
        }

        bool viewport = connection.Viewporter is not null;
        int bufferScale = viewport ? 1 : Math.Max(1, (int)Math.Ceiling(scale - 0.01));
        double pixelScale = viewport ? scale : bufferScale;
        Image image = Draw(content, pixelScale);
        WlObject? surface = compositor.Create(Op.CompositorCreateSurface, "wl_surface", [WlArgument.NewId]);
        WaylandBuffer? buffer = WaylandBuffer.Create(shm, image.PixelWidth, image.PixelHeight, WaylandBuffer.FormatArgb8888);
        if (surface is null || buffer is null)
        {
            surface?.Destroy(Op.SurfaceDestroy);
            buffer?.Dispose();
            return null;
        }

        image.Pixels.CopyTo(buffer.Pixels);
        WlObject? surfaceViewport = viewport ? connection.Viewporter!.Create(Op.ViewporterGetViewport, "wp_viewport", [WlArgument.NewId, WlArgument.Object(surface)]) : null;
        return new WaylandDragIcon(surface, surfaceViewport, buffer) { _image = image, _bufferScale = bufferScale };
    }

    private Image _image;
    private int _bufferScale = 1;

    /// <summary>
    /// Shows the icon once <c>start_drag</c> gave the surface its role: its top-left corner starts at the pointer's
    /// hot spot, and only an offset committed after that moves it (<c>wl_surface.offset</c> from version 5, the attach
    /// position before).
    /// </summary>
    internal void Show()
    {
        if (_surface is not { } surface || _buffer is not { } buffer)
        {
            return;
        }

        if (surface.Version >= 5)
        {
            surface.Send(Op.SurfaceAttach, [WlArgument.Object(buffer.Proxy), WlArgument.Int(0), WlArgument.Int(0)]);
            surface.Send(Op.SurfaceOffset, [WlArgument.Int(_image.OffsetX), WlArgument.Int(_image.OffsetY)]);
        }
        else
        {
            surface.Send(Op.SurfaceAttach, [WlArgument.Object(buffer.Proxy), WlArgument.Int(_image.OffsetX), WlArgument.Int(_image.OffsetY)]);
        }

        surface.Send(Op.SurfaceDamageBuffer, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(_image.PixelWidth), WlArgument.Int(_image.PixelHeight)]);
        if (_viewport is not null)
        {
            _viewport.Send(Op.ViewportSetDestination, [WlArgument.Int(_image.Width), WlArgument.Int(_image.Height)]);
        }
        else
        {
            surface.Send(Op.SurfaceSetBufferScale, [WlArgument.Int(_bufferScale)]);
        }

        surface.Send(Op.SurfaceCommit);
    }

    /// <summary>A drag icon's pixels (premultiplied BGRA), logical size and offset from the pointer.</summary>
    internal readonly record struct Image(byte[] Pixels, int PixelWidth, int PixelHeight, int Width, int Height, int OffsetX, int OffsetY);

    /// <summary>
    /// The image of a drag at a pixel scale (pure logic): a thumbnail of the dragged PNG, else WPF NT's default page.
    /// </summary>
    internal static Image Draw(PlatformClipboardContent content, double pixelScale)
    {
        if (content.Png is { Length: > 0 } png && PngImage.Decode(png) is (byte[] rgba, int width, int height) && width > 0 && height > 0)
        {
            double fit = Math.Min(1.0, 128.0 / Math.Max(width, height));
            int w = Math.Max(1, (int)Math.Round(width * fit)), h = Math.Max(1, (int)Math.Round(height * fit));
            int pw = Math.Max(1, (int)Math.Round(w * pixelScale)), ph = Math.Max(1, (int)Math.Round(h * pixelScale));
            byte[] pixels = BgraImage.Scale(BgraImage.FromRgba(rgba), width, height, pw, ph);

            // Slightly translucent, as drag images are, so the drop target shows through (premultiplied: every channel).
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = (byte)(pixels[i] * 200 / 255);
            }

            return new Image(pixels, pw, ph, w, h, -w / 2, -h / 2);
        }

        return DefaultImage(content.Files is { Count: > 1 }, content.Text is { Length: > 0 } || content.Html is not null, pixelScale);
    }

    // A page (24x30 logical units) with a folded corner, lines for text and a second page behind it for several files.
    private static Image DefaultImage(bool stack, bool lines, double pixelScale)
    {
        const int Width = 30, Height = 36;
        int pw = Math.Max(1, (int)Math.Round(Width * pixelScale)), ph = Math.Max(1, (int)Math.Round(Height * pixelScale));
        byte[] pixels = new byte[pw * ph * 4];
        if (stack)
        {
            Page(pixels, pw, ph, 6, 6, 24, 30, pixelScale, lines: false);
        }

        Page(pixels, pw, ph, 0, 0, 24, 30, pixelScale, lines);
        return new Image(pixels, pw, ph, Width, Height, 10, 10);
    }

    private static void Page(byte[] pixels, int pw, int ph, int left, int top, int width, int height, double s, bool lines)
    {
        const int Fold = 7;
        int x0 = (int)Math.Round(left * s), y0 = (int)Math.Round(top * s);
        int x1 = (int)Math.Round((left + width) * s), y1 = (int)Math.Round((top + height) * s);
        int fold = (int)Math.Round(Fold * s), border = Math.Max(1, (int)Math.Round(s));
        for (int y = y0; y < y1 && y < ph; y++)
        {
            for (int x = x0; x < x1 && x < pw; x++)
            {
                int fx = x - (x1 - fold), fy = y - y0;
                if (fx >= 0 && fy < fold && fx > fy)
                {
                    continue; // the folded corner's cut
                }

                bool edge = x < x0 + border || x >= x1 - border || y < y0 + border || y >= y1 - border || (fx >= 0 && fy < fold && fx >= fy - border);
                bool line = lines && !edge && x >= x0 + (4 * s) && x < x1 - (4 * s) && y > y0 + (fold + 2 * s) && ((int)((y - y0) / s) % 4) == 0;
                (byte value, byte alpha) = edge ? ((byte)0x50, (byte)0xF0) : line ? ((byte)0x90, (byte)0xE0) : ((byte)0xFA, (byte)0xE0);
                int o = ((y * pw) + x) * 4;
                byte premultiplied = (byte)(value * alpha / 255);
                pixels[o] = pixels[o + 1] = pixels[o + 2] = premultiplied;
                pixels[o + 3] = alpha;
            }
        }
    }

    public void Dispose()
    {
        _viewport?.Destroy(Op.ViewportDestroy);
        _viewport = null;
        _surface?.Destroy(Op.SurfaceDestroy);
        _surface = null;
        _buffer?.Dispose();
        _buffer = null;
    }
}
