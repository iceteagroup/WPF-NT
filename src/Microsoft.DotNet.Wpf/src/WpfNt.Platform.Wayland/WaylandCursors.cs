// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The pointer's cursor: a shape of the compositor's own theme (<c>wp_cursor_shape_v1</c>) where it has the protocol,
/// else an image of the cursor theme (<c>XCURSOR_THEME</c>/<c>XCURSOR_SIZE</c>, the desktop's cursor theme, else the
/// default theme) loaded with libwayland-cursor at the window's scale and shown on a cursor surface. Cursor files
/// (<c>new Cursor(stream)</c>, <see cref="PlatformCursorImage"/>) are decoded and drawn into <c>wl_shm</c> buffers on a
/// cursor surface of their own, at the window's scale (a viewport, else an integer buffer scale), and set with
/// <c>wl_pointer.set_cursor</c>, which overrides a cursor shape until the next <c>set_shape</c>; animated cursors
/// (<c>.ani</c>) step through their frames on the loop's clock (<see cref="AnimationTimeout"/>).
/// </summary>
internal sealed unsafe class WaylandCursors : IDisposable
{
    private readonly WaylandConnection _connection;
    private readonly Dictionary<int, IntPtr> _themes = new();
    private WlObject? _shapeDevice;
    private WlObject? _surface;
    private bool _themeUnavailable;

    // Cursor files: the decoded files, the one drawn last (its buffers), its surface and the animation's step.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PlatformCursorImage, DecodedCursorBox> _decoded = new();
    private RenderedCursor? _rendered;
    private WlObject? _imageSurface;
    private WlObject? _imageViewport;
    private RenderedCursor? _animating;
    private int _step;
    private long _stepDue = -1;

    internal WaylandCursors(WaylandConnection connection) => _connection = connection;

    /// <summary>The cursor-shape protocol's shape of a cursor (pure logic).</summary>
    internal static uint Shape(PlatformCursor cursor) => cursor switch
    {
        PlatformCursor.IBeam => 9, // text
        PlatformCursor.Wait => 6, // wait
        PlatformCursor.AppStarting => 5, // progress
        PlatformCursor.Hand => 4, // pointer
        PlatformCursor.Cross => 8, // crosshair
        PlatformCursor.SizeWE or PlatformCursor.ScrollWE => 26, // ew-resize
        PlatformCursor.SizeNS or PlatformCursor.ScrollNS => 27, // ns-resize
        PlatformCursor.SizeNWSE => 29, // nwse-resize
        PlatformCursor.SizeNESW => 28, // nesw-resize
        PlatformCursor.SizeAll => 13, // move
        PlatformCursor.ScrollAll => 32, // all-scroll
        PlatformCursor.No => 15, // not-allowed
        PlatformCursor.Help => 3, // help
        PlatformCursor.ScrollN => 19, // n-resize
        PlatformCursor.ScrollS => 22, // s-resize
        PlatformCursor.ScrollW => 25, // w-resize
        PlatformCursor.ScrollE => 18, // e-resize
        PlatformCursor.ScrollNW => 21, // nw-resize
        PlatformCursor.ScrollNE => 20, // ne-resize
        PlatformCursor.ScrollSW => 24, // sw-resize
        PlatformCursor.ScrollSE => 23, // se-resize
        _ => 1, // default
    };

    /// <summary>The cursor theme's names of a cursor, best first (pure logic).</summary>
    internal static string[] ThemeNames(PlatformCursor cursor) => cursor switch
    {
        PlatformCursor.IBeam => ["text", "xterm"],
        PlatformCursor.Wait => ["wait", "watch"],
        PlatformCursor.AppStarting => ["progress", "left_ptr_watch", "watch"],
        PlatformCursor.Hand => ["pointer", "hand2", "hand1"],
        PlatformCursor.Cross => ["crosshair", "cross"],
        PlatformCursor.SizeWE or PlatformCursor.ScrollWE => ["ew-resize", "sb_h_double_arrow"],
        PlatformCursor.SizeNS or PlatformCursor.ScrollNS => ["ns-resize", "sb_v_double_arrow"],
        PlatformCursor.SizeNWSE => ["nwse-resize", "bottom_right_corner"],
        PlatformCursor.SizeNESW => ["nesw-resize", "bottom_left_corner"],
        PlatformCursor.SizeAll or PlatformCursor.ScrollAll => ["move", "fleur", "all-scroll"],
        PlatformCursor.No => ["not-allowed", "crossed_circle"],
        PlatformCursor.Help => ["help", "question_arrow"],
        PlatformCursor.UpArrow => ["up-arrow", "center_ptr"],
        PlatformCursor.Pen => ["pencil", "draft"],
        PlatformCursor.ScrollN => ["n-resize", "top_side"],
        PlatformCursor.ScrollS => ["s-resize", "bottom_side"],
        PlatformCursor.ScrollW => ["w-resize", "left_side"],
        PlatformCursor.ScrollE => ["e-resize", "right_side"],
        PlatformCursor.ScrollNW => ["nw-resize", "top_left_corner"],
        PlatformCursor.ScrollNE => ["ne-resize", "top_right_corner"],
        PlatformCursor.ScrollSW => ["sw-resize", "bottom_left_corner"],
        PlatformCursor.ScrollSE => ["se-resize", "bottom_right_corner"],
        _ => ["default", "left_ptr"],
    };

    /// <summary>Gets whether the compositor draws the cursors (cursor-shape).</summary>
    internal bool UsesShapes => _connection.CursorShapeManager is not null;

    /// <summary>Shows a cursor for the pointer that entered with <paramref name="serial"/> over a surface of a scale.</summary>
    internal void Set(WlObject pointer, uint serial, PlatformCursor cursor, double scale)
    {
        StopAnimation();
        if (cursor == PlatformCursor.None)
        {
            pointer.Send(Op.PointerSetCursor, [WlArgument.Uint(serial), WlArgument.Ptr(IntPtr.Zero), WlArgument.Int(0), WlArgument.Int(0)]);
            return;
        }

        if (_connection.CursorShapeManager is { } manager)
        {
            _shapeDevice ??= manager.Create(Op.CursorShapeManagerGetPointer, "wp_cursor_shape_device_v1", [WlArgument.NewId, WlArgument.Object(pointer)]);
            _shapeDevice?.Send(Op.CursorShapeDeviceSetShape, [WlArgument.Uint(serial), WlArgument.Uint(Shape(cursor))]);
            return;
        }

        SetFromTheme(pointer, serial, cursor, scale);
    }

    /// <summary>Gets whether the image of a cursor file is shown now (for tests).</summary>
    internal bool ShowsImage { get; private set; }

    /// <summary>Gets the cursor file drawn last: its buffers, logical size and hot spot (for tests).</summary>
    internal RenderedCursor? Rendered => _rendered;

    /// <summary>
    /// Shows a cursor file for the pointer that entered with <paramref name="serial"/> over a surface of a scale; the
    /// arrow when the file's images cannot be decoded.
    /// </summary>
    internal void SetImage(WlObject pointer, uint serial, PlatformCursorImage image, double scale)
    {
        StopAnimation();
        RenderedCursor? rendered = Render(image, scale);
        if (rendered is null || _connection.Compositor is not { } compositor)
        {
            Set(pointer, serial, PlatformCursor.Arrow, scale);
            return;
        }

        if (_imageSurface is null)
        {
            _imageSurface = compositor.Create(Op.CompositorCreateSurface, "wl_surface", [WlArgument.NewId]);
            if (_imageSurface is not null && _connection.Viewporter is { } viewporter)
            {
                _imageViewport = viewporter.Create(Op.ViewporterGetViewport, "wp_viewport", [WlArgument.NewId, WlArgument.Object(_imageSurface)]);
            }
        }

        if (_imageSurface is null)
        {
            return;
        }

        Attach(rendered, 0);
        pointer.Send(Op.PointerSetCursor, [WlArgument.Uint(serial), WlArgument.Object(_imageSurface), WlArgument.Int(rendered.HotspotX), WlArgument.Int(rendered.HotspotY)]);
        ShowsImage = true;
        if (rendered.Cursor.Animated)
        {
            _animating = rendered;
            _step = 0;
            _stepDue = Environment.TickCount64 + rendered.Cursor.DurationsMs[0];
        }
    }

    // The buffer of a step on the cursor surface, at the rendering's scale.
    private void Attach(RenderedCursor rendered, int step)
    {
        WaylandBuffer buffer = rendered.Buffers[rendered.Cursor.Sequence[step]];
        _imageSurface!.Send(Op.SurfaceAttach, [WlArgument.Object(buffer.Proxy), WlArgument.Int(0), WlArgument.Int(0)]);
        _imageSurface.Send(Op.SurfaceDamageBuffer, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(buffer.Width), WlArgument.Int(buffer.Height)]);
        if (_imageViewport is not null)
        {
            _imageViewport.Send(Op.ViewportSetDestination, [WlArgument.Int(rendered.LogicalWidth), WlArgument.Int(rendered.LogicalHeight)]);
        }
        else
        {
            _imageSurface.Send(Op.SurfaceSetBufferScale, [WlArgument.Int(rendered.BufferScale)]);
        }

        _imageSurface.Send(Op.SurfaceCommit);
    }

    /// <summary>
    /// A cursor file drawn for a scale: a buffer per frame (see <see cref="Layout"/>), kept until another file is
    /// drawn. Null when the file's images cannot be decoded or the memory cannot be had.
    /// </summary>
    internal RenderedCursor? Render(PlatformCursorImage image, double scale)
    {
        if (_connection.Shm is not { } shm)
        {
            return null;
        }

        bool viewport = _connection.Viewporter is not null;
        if (_rendered is { } last && last.Image == image && last.Scale == scale && last.Viewport == viewport)
        {
            return last;
        }

        DecodedCursor? cursor = _decoded.GetValue(image, i => new DecodedCursorBox(CursorPixels.Decode(i.Data))).Cursor;
        if (cursor is null)
        {
            return null;
        }

        var layout = Layout(cursor, scale, viewport, image.ScaleWithDpi, out CursorBitmap[] sources);
        var buffers = new WaylandBuffer[cursor.Frames.Count];
        for (int i = 0; i < buffers.Length; i++)
        {
            var l = layout[i];
            WaylandBuffer? buffer = WaylandBuffer.Create(shm, l.PixelWidth, l.PixelHeight, WaylandBuffer.FormatArgb8888);
            if (buffer is null)
            {
                for (int j = 0; j < i; j++)
                {
                    buffers[j].Dispose();
                }

                return null;
            }

            BgraImage.Scale(sources[i].Pixels, sources[i].Width, sources[i].Height, l.PixelWidth, l.PixelHeight).CopyTo(buffer.Pixels);
            buffers[i] = buffer;
        }

        // The previous file's buffers go (the new one is attached right after this).
        RenderedCursor? previous = _rendered;
        _rendered = new RenderedCursor(image, scale, viewport, cursor, buffers, layout[0].Width, layout[0].Height, layout[0].HotspotX, layout[0].HotspotY, layout[0].BufferScale);
        if (previous is not null && _animating == previous)
        {
            StopAnimation();
        }

        previous?.Dispose();
        return _rendered;
    }

    /// <summary>
    /// Where the frames of a cursor file go at a scale (pure logic): each at the cursor's size at 96 DPI in logical
    /// units (<see cref="DecodedCursor.NominalSize"/>) with its hot spot, in device pixels of the scale (with a
    /// viewport) or of the next integer scale (a buffer scale), drawn from the file's image nearest that size when the
    /// cursor scales with the DPI, else from its 96 DPI image (the compositor's scaling shows it at the same size).
    /// </summary>
    internal static (int Width, int Height, int HotspotX, int HotspotY, int PixelWidth, int PixelHeight, int BufferScale)[] Layout(DecodedCursor cursor, double scale, bool viewport, bool scaleWithDpi, out CursorBitmap[] sources)
    {
        int nominal = cursor.NominalSize;
        int bufferScale = viewport ? 1 : Math.Max(1, (int)Math.Ceiling(scale - 0.01));
        var layout = new (int, int, int, int, int, int, int)[cursor.Frames.Count];
        sources = new CursorBitmap[cursor.Frames.Count];
        for (int i = 0; i < layout.Length; i++)
        {
            CursorBitmap base96 = cursor.Pick(i, nominal);
            int pixelWidth = viewport ? Math.Max(1, (int)Math.Round(base96.Width * scale)) : base96.Width * bufferScale;
            int pixelHeight = viewport ? Math.Max(1, (int)Math.Round(base96.Height * scale)) : base96.Height * bufferScale;
            sources[i] = scaleWithDpi ? cursor.Pick(i, pixelWidth) : base96;
            layout[i] = (base96.Width, base96.Height, base96.HotspotX, base96.HotspotY, pixelWidth, pixelHeight, bufferScale);
        }

        return layout;
    }

    /// <summary>Gets the milliseconds until an animated cursor's next step, or -1.</summary>
    internal int AnimationTimeout => _stepDue < 0 ? -1 : (int)Math.Clamp(_stepDue - Environment.TickCount64, 0, int.MaxValue);

    /// <summary>Gets whether an animated cursor's next step is due.</summary>
    internal bool HasDueAnimation => _stepDue >= 0 && Environment.TickCount64 >= _stepDue;

    /// <summary>Gets the step an animated cursor shows (for tests).</summary>
    internal int AnimationStep => _step;

    /// <summary>Shows an animated cursor's next frame when it is due (the loop's thread).</summary>
    internal void RunAnimation()
    {
        if (!HasDueAnimation || _animating is not { } rendered || _imageSurface is null)
        {
            return;
        }

        _step = (_step + 1) % rendered.Cursor.Sequence.Length;
        _stepDue = Environment.TickCount64 + rendered.Cursor.DurationsMs[_step];
        Attach(rendered, _step);
        _connection.Flush();
    }

    /// <summary>The pointer left the connection's surfaces: an animated cursor no one sees stops.</summary>
    internal void StopAnimation()
    {
        _animating = null;
        _stepDue = -1;
        _step = 0;
        ShowsImage = false;
    }

    private void SetFromTheme(WlObject pointer, uint serial, PlatformCursor cursor, double scale)
    {
        if (_themeUnavailable || _connection.Compositor is not { } compositor || _connection.Shm is not { } shm)
        {
            return;
        }

        int bufferScale = Math.Max(1, (int)Math.Ceiling(scale));
        int size = CursorSize();
        if (!_themes.TryGetValue(bufferScale, out IntPtr theme))
        {
            try
            {
                theme = WlCursor.wl_cursor_theme_load(CursorTheme(), size * bufferScale, shm.Handle);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                _themeUnavailable = true;
                return;
            }

            _themes[bufferScale] = theme;
        }

        if (theme == IntPtr.Zero)
        {
            return;
        }

        WlCursorInfo* info = null;
        foreach (string name in ThemeNames(cursor))
        {
            info = WlCursor.wl_cursor_theme_get_cursor(theme, name);
            if (info != null)
            {
                break;
            }
        }

        if (info == null || info->ImageCount == 0)
        {
            return;
        }

        WlCursorImage* image = info->Images[0];
        IntPtr buffer = WlCursor.wl_cursor_image_get_buffer(image);
        _surface ??= compositor.Create(Op.CompositorCreateSurface, "wl_surface", [WlArgument.NewId]);
        if (_surface is null || buffer == IntPtr.Zero)
        {
            return;
        }

        _surface.Send(Op.SurfaceSetBufferScale, [WlArgument.Int(bufferScale)]);
        _surface.Send(Op.SurfaceAttach, [WlArgument.Ptr(buffer), WlArgument.Int(0), WlArgument.Int(0)]);
        _surface.Send(Op.SurfaceDamage, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(int.MaxValue), WlArgument.Int(int.MaxValue)]);
        _surface.Send(Op.SurfaceCommit);
        pointer.Send(Op.PointerSetCursor, [WlArgument.Uint(serial), WlArgument.Object(_surface), WlArgument.Int((int)image->HotspotX / bufferScale), WlArgument.Int((int)image->HotspotY / bufferScale)]);
    }

    private string? CursorTheme() =>
        Environment.GetEnvironmentVariable("XCURSOR_THEME") is { Length: > 0 } theme ? theme : _connection.Platform.Settings.CursorTheme;

    private int CursorSize()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("XCURSOR_SIZE"), out int size) && size > 0)
        {
            return size;
        }

        return _connection.Platform.Settings.CursorSize is int desktop and > 0 ? desktop : 24;
    }

    public void Dispose()
    {
        StopAnimation();
        _imageViewport?.Destroy(Op.ViewportDestroy);
        _imageViewport = null;
        _imageSurface?.Destroy(Op.SurfaceDestroy);
        _imageSurface = null;
        _rendered?.Dispose();
        _rendered = null;
        _shapeDevice?.Destroy(Op.CursorShapeDeviceDestroy);
        _shapeDevice = null;
        _surface?.Destroy(Op.SurfaceDestroy);
        _surface = null;
        foreach (IntPtr theme in _themes.Values)
        {
            if (theme != IntPtr.Zero)
            {
                WlCursor.wl_cursor_theme_destroy(theme);
            }
        }

        _themes.Clear();
    }
}

/// <summary>A cursor file drawn at a scale: a buffer per frame, the logical size and hot spot, the buffer scale.</summary>
internal sealed record RenderedCursor(PlatformCursorImage Image, double Scale, bool Viewport, DecodedCursor Cursor, WaylandBuffer[] Buffers, int LogicalWidth, int LogicalHeight, int HotspotX, int HotspotY, int BufferScale) : IDisposable
{
    public void Dispose()
    {
        foreach (WaylandBuffer buffer in Buffers)
        {
            buffer.Dispose();
        }
    }
}

/// <summary>A decoded cursor file, or null when its images cannot be decoded (the cache's value).</summary>
internal sealed record DecodedCursorBox(DecodedCursor? Cursor);
