// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Input;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// Client-side decorations for compositors that draw none (GNOME's Mutter, Weston): a title bar above the window's
/// content with its title (drawn by WPF, <see cref="DecorationText"/>) and minimize, maximize and close buttons, and
/// an invisible resize border around it, on one subsurface placed below the content surface. A press on the title bar
/// moves the window (<c>xdg_toplevel.move</c>), a double click maximizes or restores it, a right click opens the
/// compositor's window menu, a press on the border resizes it; the window geometry is content plus title bar, so the
/// compositor's sizes and snapping see the title bar as part of the window. Colors follow the light or dark theme.
/// </summary>
internal sealed unsafe class WaylandDecorations : IDisposable
{
    /// <summary>The title bar's height in logical units.</summary>
    internal const int TitleBarHeight = 32;

    private const int ResizeBorder = 6;
    private const int ButtonWidth = 40;

    private readonly WaylandWindow _window;
    private readonly ClickCounter _clicks = new();
    private WlObject? _surface;
    private WlObject? _subsurface;
    private WaylandBuffer? _buffer;
    private WaylandBuffer? _spare;
    private bool _dirty = true;
    private int _hover = -1;
    private int _pressed = -1;
    private (string Text, bool Active, bool Dark, double Scale, byte[] Pixels, int Width, int Height)? _titleCache;

    internal WaylandDecorations(WaylandWindow window)
    {
        _window = window;
        WaylandConnection connection = window.Connection;
        _surface = connection.Compositor!.Create(Op.CompositorCreateSurface, "wl_surface", [WlArgument.NewId]);
        _subsurface = connection.Subcompositor!.Create(Op.SubcompositorGetSubsurface, "wl_subsurface", [WlArgument.NewId, WlArgument.Object(_surface), WlArgument.Object(window.SurfaceObject)]);
        _subsurface?.Send(Op.SubsurfacePlaceBelow, [WlArgument.Object(window.SurfaceObject)]);
        if (_surface is not null)
        {
            connection.RegisterSurface(window, _surface.Handle);
        }

        if (window.Opacity < 1)
        {
            SetOpacity(window.Opacity);
        }

        Update();
    }

    private WlObject? _alpha;

    /// <summary>The window's opacity on the decorations' surface too (alpha-modifier), applied with their next commit.</summary>
    internal void SetOpacity(double opacity)
    {
        if (_surface is null || _window.Connection.AlphaModifier is not { } modifier)
        {
            return;
        }

        _alpha ??= modifier.Create(Op.AlphaModifierGetSurface, "wp_alpha_modifier_surface_v1", [WlArgument.NewId, WlArgument.Object(_surface)]);
        _alpha?.Send(Op.AlphaModifierSurfaceSetMultiplier, [WlArgument.Uint(WaylandWindow.AlphaMultiplier(opacity))]);
        if (_buffer is not null)
        {
            _surface.Send(Op.SurfaceCommit);
        }
    }

    /// <summary>Gets the title bar's height in logical units (none in full screen).</summary>
    internal int TitleHeight => _window.IsFullscreen ? 0 : TitleBarHeight;

    // The invisible resize border (none while maximized or for windows the user cannot resize).
    private int Border => _window.IsMaximized || !_window.IsResizable ? 0 : ResizeBorder;

    /// <summary>Gets the cursor over the decorations at the pointer's last position.</summary>
    internal PlatformCursor Cursor { get; private set; } = PlatformCursor.Arrow;

    internal bool IsSurface(IntPtr surface) => surface != IntPtr.Zero && _surface?.Handle == surface;

    /// <summary>Converts a position on the decorations' surface to the content's (logical units).</summary>
    internal (double X, double Y) ToContent(double x, double y) => (x - Border, y - Border - TitleHeight);

    /// <summary>Something the decorations show changed (size, title, state, activation, scale): drawn at the next commit.</summary>
    internal void Invalidate() => _dirty = true;

    internal bool IsDirty => _dirty;

    /// <summary>Places the decorations around the content (applied with the content's next commit).</summary>
    internal void Update()
    {
        _subsurface?.Send(Op.SubsurfaceSetPosition, [WlArgument.Int(-Border), WlArgument.Int(-Border - TitleHeight)]);
        _dirty = true;
    }

    /// <summary>Draws the decorations when they changed and commits their surface (before the content's commit).</summary>
    internal void Commit()
    {
        if (_surface is null || !_dirty)
        {
            return;
        }

        (int contentWidth, int contentHeight) = _window.LogicalSize;
        int border = Border;
        int logicalWidth = contentWidth + (2 * border), logicalHeight = contentHeight + TitleHeight + (2 * border);
        int bufferScale = _window.BufferScale;
        double scale = _window.Scale;
        int width = Math.Max(1, (int)Math.Round(logicalWidth * scale)), height = Math.Max(1, (int)Math.Round(logicalHeight * scale));
        if (_window.Connection.Viewporter is null)
        {
            width = logicalWidth * bufferScale;
            height = logicalHeight * bufferScale;
        }

        WaylandBuffer? buffer = PickBuffer(width, height);
        if (buffer is null)
        {
            return;
        }

        _dirty = false;
        Draw(buffer, scale, border, contentWidth);
        _surface.Send(Op.SurfaceAttach, [WlArgument.Object(buffer.Proxy), WlArgument.Int(0), WlArgument.Int(0)]);
        _surface.Send(Op.SurfaceDamageBuffer, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(width), WlArgument.Int(height)]);
        if (_window.Connection.Viewporter is null)
        {
            _surface.Send(Op.SurfaceSetBufferScale, [WlArgument.Int(bufferScale)]);
        }
        else
        {
            _viewport ??= _window.Connection.Viewporter.Create(Op.ViewporterGetViewport, "wp_viewport", [WlArgument.NewId, WlArgument.Object(_surface)]);
            _viewport?.Send(Op.ViewportSetDestination, [WlArgument.Int(logicalWidth), WlArgument.Int(logicalHeight)]);
        }

        // Only the title bar takes input besides the border: the content surface above covers the rest.
        _surface.Send(Op.SurfaceCommit);
        buffer.Busy = true;
    }

    private WlObject? _viewport;

    private WaylandBuffer? PickBuffer(int width, int height)
    {
        foreach (WaylandBuffer? candidate in new[] { _spare, _buffer })
        {
            if (candidate is { Busy: false } free && free.Width == width && free.Height == height)
            {
                (_buffer, _spare) = (free, free == _buffer ? _spare : _buffer);
                return free;
            }
        }

        // Replace a buffer of another size, or one the compositor holds (two at most).
        WaylandBuffer? stale = _spare is { Busy: false } ? _spare : _buffer is { Busy: false } ? _buffer : null;
        stale?.Dispose();
        if (stale == _spare)
        {
            _spare = null;
        }
        else if (stale == _buffer)
        {
            _buffer = null;
        }

        if (_buffer is not null && _spare is not null)
        {
            // Both held by the compositor: drawn later (a release comes).
            _dirty = true;
            return null;
        }

        WaylandBuffer? created = WaylandBuffer.Create(_window.Connection.Shm!, width, height, WaylandBuffer.FormatArgb8888);
        if (created is null)
        {
            return null;
        }

        created.Released = b =>
        {
            b.Busy = false;
            if (_dirty)
            {
                _window.CommitDecorations();
            }
        };
        if (_buffer is null)
        {
            _buffer = created;
        }
        else
        {
            _spare = _buffer;
            _buffer = created;
        }

        return created;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The colors of the title bar: background, text and glyphs, a hovered button, the close button hovered (pure logic).</summary>
    internal static (uint Background, uint Foreground, uint Hover, uint CloseHover) Colors(bool dark, bool active) => (dark, active) switch
    {
        (true, true) => (0xFF2B2B2B, 0xFFFFFFFF, 0xFF3D3D3D, 0xFFC42B1C),
        (true, false) => (0xFF202020, 0xFF9A9A9A, 0xFF333333, 0xFFC42B1C),
        (false, true) => (0xFFEBEBEB, 0xFF1F1F1F, 0xFFD6D6D6, 0xFFC42B1C),
        _ => (0xFFF5F5F5, 0xFF8A8A8A, 0xFFE3E3E3, 0xFFC42B1C),
    };

    private void Draw(WaylandBuffer buffer, double scale, int border, int contentWidth)
    {
        Span<uint> pixels = new(buffer.Data, buffer.Width * buffer.Height);
        pixels.Clear();
        double s = buffer.Width / (double)(contentWidth + (2 * border));
        bool dark = _window.Connection.Platform.Settings.PrefersDarkTheme;
        bool active = _window.IsDrawnActive;
        (uint background, uint foreground, uint hover, uint closeHover) = Colors(dark, active);

        int left = (int)Math.Round(border * s), top = (int)Math.Round(border * s);
        int right = (int)Math.Round((border + contentWidth) * s), bottom = (int)Math.Round((border + TitleHeight) * s);
        FillRect(buffer, left, top, right, bottom, background);

        // A thin line below the title bar and around the content, as GTK's windows have.
        uint line = dark ? 0xFF161616u : 0xFFC8C8C8u;
        int contentBottom = buffer.Height - (int)Math.Round(border * s);
        FillRect(buffer, left, bottom - 1, right, bottom, line);
        if (border > 0)
        {
            FillRect(buffer, left - 1, top, left, contentBottom, line);
            FillRect(buffer, right, top, right + 1, contentBottom, line);
            FillRect(buffer, left - 1, contentBottom, right + 1, contentBottom + 1, line);
        }

        // Buttons from the right: close, maximize, minimize.
        int buttonWidth = (int)Math.Round(ButtonWidth * s);
        int count = ButtonCount;
        for (int i = 0; i < count; i++)
        {
            int x1 = right - (i * buttonWidth), x0 = x1 - buttonWidth;
            DecorationButton kind = ButtonAt(i);
            if (_hover == i || _pressed == i)
            {
                FillRect(buffer, x0, top, x1, bottom - 1, kind == DecorationButton.Close ? closeHover : hover);
            }

            uint glyph = kind == DecorationButton.Close && (_hover == i || _pressed == i) ? 0xFFFFFFFF : foreground;
            DrawGlyph(buffer, kind, x0 + (buttonWidth / 2), top + ((bottom - top) / 2), (int)Math.Round(5 * s), Math.Max(1, (int)Math.Round(s)), glyph);
        }

        // The title, centered in the bar (left of the buttons when it is too wide).
        if (TitlePixels(scale, active, dark, foreground) is { } title)
        {
            int available = right - left - (count * buttonWidth) - (int)Math.Round(16 * s);
            int x = left + Math.Max((int)Math.Round(12 * s), ((right - left) - title.Width) / 2);
            if (x + title.Width > left + available)
            {
                x = left + (int)Math.Round(12 * s);
            }

            int y = top + Math.Max(0, ((bottom - top) - title.Height) / 2);
            Blend(buffer, title.Pixels, title.Width, title.Height, x, y, Math.Max(0, left + available - x), background);
        }
    }

    private (byte[] Pixels, int Width, int Height)? TitlePixels(double scale, bool active, bool dark, uint foreground)
    {
        string text = _window.Title;
        if (_titleCache is { } cache && cache.Text == text && cache.Active == active && cache.Dark == dark && cache.Scale == scale)
        {
            return (cache.Pixels, cache.Width, cache.Height);
        }

        FontSetting font = _window.Connection.Platform.SystemSettings.CaptionFont;
        var color = new Rgb((byte)(foreground >> 16), (byte)(foreground >> 8), (byte)foreground);
        if (DecorationText.Render(text, font.Family, 13 * scale, bold: true, color) is not { } rendered)
        {
            return null;
        }

        _titleCache = (text, active, dark, scale, rendered.Pixels, rendered.Width, rendered.Height);
        return rendered;
    }

    private static void FillRect(WaylandBuffer buffer, int x0, int y0, int x1, int y1, uint color)
    {
        x0 = Math.Max(0, x0);
        y0 = Math.Max(0, y0);
        x1 = Math.Min(buffer.Width, x1);
        y1 = Math.Min(buffer.Height, y1);
        for (int y = y0; y < y1; y++)
        {
            new Span<uint>(buffer.Data + ((long)y * buffer.Stride) + (x0 * 4), Math.Max(0, x1 - x0)).Fill(color);
        }
    }

    private static void Plot(WaylandBuffer buffer, int x, int y, int thickness, uint color) =>
        FillRect(buffer, x - (thickness / 2), y - (thickness / 2), x - (thickness / 2) + thickness, y - (thickness / 2) + thickness, color);

    // The button glyphs: a cross, a square (two overlapping squares when maximized), a line.
    private void DrawGlyph(WaylandBuffer buffer, DecorationButton kind, int cx, int cy, int r, int thickness, uint color)
    {
        switch (kind)
        {
            case DecorationButton.Close:
                for (int i = -r; i <= r; i++)
                {
                    Plot(buffer, cx + i, cy + i, thickness, color);
                    Plot(buffer, cx + i, cy - i, thickness, color);
                }

                break;
            case DecorationButton.Maximize when _window.IsMaximized:
                Square(buffer, cx - r + (r / 2), cy - r, cx + r, cy + r - (r / 2), thickness, color);
                FillRect(buffer, cx - r, cy - r + (r / 2), cx + r - (r / 2), cy + r, Colors(_window.Connection.Platform.Settings.PrefersDarkTheme, _window.IsDrawnActive).Background);
                Square(buffer, cx - r, cy - r + (r / 2), cx + r - (r / 2), cy + r, thickness, color);
                break;
            case DecorationButton.Maximize:
                Square(buffer, cx - r, cy - r, cx + r, cy + r, thickness, color);
                break;
            default:
                FillRect(buffer, cx - r, cy - (thickness / 2), cx + r + 1, cy - (thickness / 2) + thickness, color);
                break;
        }
    }

    private static void Square(WaylandBuffer buffer, int x0, int y0, int x1, int y1, int thickness, uint color)
    {
        FillRect(buffer, x0, y0, x1 + 1, y0 + thickness, color);
        FillRect(buffer, x0, y1 - thickness + 1, x1 + 1, y1 + 1, color);
        FillRect(buffer, x0, y0, x0 + thickness, y1 + 1, color);
        FillRect(buffer, x1 - thickness + 1, y0, x1 + 1, y1 + 1, color);
    }

    // Composites premultiplied pixels over the opaque background.
    private static void Blend(WaylandBuffer buffer, byte[] source, int width, int height, int x, int y, int maxWidth, uint background)
    {
        int w = Math.Min(width, Math.Min(maxWidth, buffer.Width - x));
        for (int row = 0; row < height && y + row < buffer.Height; row++)
        {
            if (y + row < 0)
            {
                continue;
            }

            var target = (byte*)(buffer.Data + ((long)(y + row) * buffer.Stride));
            for (int col = Math.Max(0, -x); col < w; col++)
            {
                int o = ((row * width) + col) * 4;
                int a = source[o + 3];
                if (a == 0)
                {
                    continue;
                }

                byte* p = target + ((x + col) * 4);
                p[0] = (byte)(source[o] + ((p[0] * (255 - a)) / 255));
                p[1] = (byte)(source[o + 1] + ((p[1] * (255 - a)) / 255));
                p[2] = (byte)(source[o + 2] + ((p[2] * (255 - a)) / 255));
                p[3] = 255;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Input
    // ---------------------------------------------------------------------------------------------------------------

    private int ButtonCount => 1 + (_window.IsResizable ? 1 : 0) + (_window.CanMinimize ? 1 : 0);

    private DecorationButton ButtonAt(int index) => index switch
    {
        0 => DecorationButton.Close,
        1 when _window.IsResizable => DecorationButton.Maximize,
        _ => DecorationButton.Minimize,
    };

    /// <summary>What is at a point of the decorations, relative to the content's origin (logical units; pure logic).</summary>
    internal static DecorationHit HitTest(double x, double y, int contentWidth, int contentHeight, int titleHeight, int border, int buttons)
    {
        const int Corner = 16;
        bool left = x < 0, right = x >= contentWidth, topEdge = y < -titleHeight, bottom = y >= contentHeight;
        if (left || right || topEdge || bottom)
        {
            bool nearTop = y < -titleHeight + Corner - border, nearBottom = y >= contentHeight - Corner + border;
            bool nearLeft = x < Corner - border, nearRight = x >= contentWidth - Corner + border;
            return (left || (topEdge && nearLeft) || (bottom && nearLeft), right || (topEdge && nearRight) || (bottom && nearRight), topEdge || ((left || right) && nearTop), bottom || ((left || right) && nearBottom)) switch
            {
                (true, _, true, _) => DecorationHit.TopLeft,
                (_, true, true, _) => DecorationHit.TopRight,
                (true, _, _, true) => DecorationHit.BottomLeft,
                (_, true, _, true) => DecorationHit.BottomRight,
                (true, _, _, _) => DecorationHit.Left,
                (_, true, _, _) => DecorationHit.Right,
                (_, _, true, _) => DecorationHit.Top,
                _ => DecorationHit.Bottom,
            };
        }

        if (y < 0)
        {
            int index = (int)((contentWidth - x) / ButtonWidth);
            return index < buttons ? DecorationHit.Button0 + index : DecorationHit.Caption;
        }

        return DecorationHit.None;
    }

    /// <summary>The xdg resize edge of a decorations hit (pure logic), or 0.</summary>
    internal static uint EdgeOf(DecorationHit hit) => hit switch
    {
        DecorationHit.Top => 1,
        DecorationHit.Bottom => 2,
        DecorationHit.Left => 4,
        DecorationHit.TopLeft => 5,
        DecorationHit.BottomLeft => 6,
        DecorationHit.Right => 8,
        DecorationHit.TopRight => 9,
        DecorationHit.BottomRight => 10,
        _ => 0,
    };

    private static PlatformCursor CursorOf(DecorationHit hit) => hit switch
    {
        DecorationHit.Top or DecorationHit.Bottom => PlatformCursor.SizeNS,
        DecorationHit.Left or DecorationHit.Right => PlatformCursor.SizeWE,
        DecorationHit.TopLeft or DecorationHit.BottomRight => PlatformCursor.SizeNWSE,
        DecorationHit.TopRight or DecorationHit.BottomLeft => PlatformCursor.SizeNESW,
        _ => PlatformCursor.Arrow,
    };

    internal void OnPointer(PointerEventKind kind, double sx, double sy, PointerButton button, uint serial, uint time)
    {
        (double x, double y) = ToContent(sx, sy);
        (int width, int height) = _window.LogicalSize;
        DecorationHit hit = HitTest(x, y, width, height, TitleHeight, Border, ButtonCount);
        int hover = hit >= DecorationHit.Button0 ? hit - DecorationHit.Button0 : -1;
        PlatformCursor cursor = _window.IsResizable ? CursorOf(hit) : PlatformCursor.Arrow;
        if (cursor != Cursor)
        {
            Cursor = cursor;
            _window.Connection.Seat?.RefreshCursor();
        }

        if (hover != _hover)
        {
            _hover = hover;
            Invalidate();
            _window.CommitDecorations();
        }

        if (kind == PointerEventKind.ButtonDown && button == PointerButton.Left)
        {
            if (hover >= 0)
            {
                _pressed = hover;
                Invalidate();
                _window.CommitDecorations();
                return;
            }

            if (hit == DecorationHit.Caption)
            {
                ISystemSettings settings = _window.Connection.Platform.SystemSettings;
                if (_clicks.Press(PointerButton.Left, x, y, time, settings.DoubleClickTime, settings.DoubleClickDistance) == 2)
                {
                    _clicks.Reset();
                    if (_window.IsResizable)
                    {
                        _window.ToggleMaximized();
                    }
                }
                else
                {
                    _window.StartMove(serial);
                }
            }
            else if (EdgeOf(hit) is uint edge and > 0)
            {
                _window.StartResize(serial, edge);
            }
        }
        else if (kind == PointerEventKind.ButtonDown && button == PointerButton.Right && hit == DecorationHit.Caption)
        {
            _window.ShowWindowMenu(serial, (int)x, (int)y + TitleHeight);
        }
        else if (kind == PointerEventKind.ButtonUp && button == PointerButton.Left && _pressed >= 0)
        {
            int pressed = _pressed;
            _pressed = -1;
            Invalidate();
            _window.CommitDecorations();
            if (pressed == hover)
            {
                switch (ButtonAt(pressed))
                {
                    case DecorationButton.Close:
                        _window.RequestClose();
                        break;
                    case DecorationButton.Maximize:
                        _window.ToggleMaximized();
                        break;
                    default:
                        _window.Minimize();
                        break;
                }
            }
        }
    }

    /// <summary>The pointer left the decorations.</summary>
    internal void OnLeave()
    {
        if (_hover >= 0 || _pressed >= 0)
        {
            _hover = _pressed = -1;
            Invalidate();
            _window.CommitDecorations();
        }
    }

    public void Dispose()
    {
        if (_surface is not null)
        {
            _window.Connection.UnregisterSurface(_surface.Handle);
        }

        _viewport?.Destroy(Op.ViewportDestroy);
        _viewport = null;
        _alpha?.Destroy(Op.AlphaModifierSurfaceDestroy);
        _alpha = null;
        _subsurface?.Destroy(Op.SubsurfaceDestroy);
        _subsurface = null;
        _surface?.Destroy(Op.SurfaceDestroy);
        _surface = null;
        if (_buffer is { Busy: false })
        {
            _buffer.Dispose();
        }

        if (_spare is { Busy: false })
        {
            _spare.Dispose();
        }

        // Buffers the compositor still holds go when it releases them.
        foreach (WaylandBuffer? held in new[] { _buffer, _spare })
        {
            if (held is { Busy: true })
            {
                held.Released = b => b.Dispose();
            }
        }

        _buffer = _spare = null;
    }

    private enum DecorationButton
    {
        Close,
        Maximize,
        Minimize,
    }
}

/// <summary>What is under the pointer on client-side decorations.</summary>
internal enum DecorationHit
{
    None,
    Caption,
    Left,
    Top,
    Right,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Button0,
    Button1,
    Button2,
}
