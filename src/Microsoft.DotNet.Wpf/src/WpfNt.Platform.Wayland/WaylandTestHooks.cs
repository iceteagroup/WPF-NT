// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>What the backend's tests read back and drive (WpfNt.Modern.Tests, WaylandPlatformTests).</summary>
internal static unsafe class WaylandTestHooks
{
    /// <summary>Reads a pixel of the buffer a window committed last (0xAARRGGBB), or null when it committed none.</summary>
    internal static uint? ReadCommittedPixel(IPlatformWindow window, int x, int y)
    {
        var w = (WaylandWindow)window;
        if (w.LastCommitted is not { } buffer || buffer.Data == null || x < 0 || y < 0 || x >= buffer.Width || y >= buffer.Height)
        {
            return null;
        }

        return *(uint*)(buffer.Data + ((long)y * buffer.Stride) + (x * 4));
    }

    /// <summary>Gets the size of the buffer a window committed last.</summary>
    internal static PixelSize? CommittedSize(IPlatformWindow window) =>
        ((WaylandWindow)window).LastCommitted is { } buffer ? new PixelSize(buffer.Width, buffer.Height) : null;

    /// <summary>Gets whether a window has its xdg role (a toplevel or popup the compositor maps).</summary>
    internal static bool HasRole(IPlatformWindow window) => ((WaylandWindow)window).HasRole;

    /// <summary>Whether the window has the focus (the compositor activated it, or it has the keyboard).</summary>
    internal static bool IsActive(IPlatformWindow window) => ((WaylandWindow)window).IsActive;

    /// <summary>Whether the compositor offers xdg-activation-v1 (Weston does not; wlroots compositors, Mutter and KWin do).</summary>
    internal static bool HasActivation(WaylandPlatform platform) => platform.DesktopConnection.Activation is not null;

    /// <summary>Whether the compositor offers a global (an interface name).</summary>
    internal static bool HasGlobal(WaylandPlatform platform, string interfaceName) => platform.DesktopConnection.HasGlobal(interfaceName);

    /// <summary>Whether the window's surface holds its connection's idle inhibitor.</summary>
    internal static bool InhibitsIdle(IPlatformWindow window) => ((WaylandWindow)window).Connection.InhibitingWindow == window;

    /// <summary>The cursor file drawn at the window's scale (its buffers, logical size and hot spot), or null.</summary>
    internal static RenderedCursor? RenderCursor(IPlatformWindow window, PlatformCursorImage image) =>
        Seat(window).Cursors.Render(image, window.Scale);

    /// <summary>Whether the seat shows a cursor file now, and the step of an animated one.</summary>
    internal static (bool Shown, int Step) CursorImageState(IPlatformWindow window) =>
        (Seat(window).Cursors.ShowsImage, Seat(window).Cursors.AnimationStep);

    /// <summary>Whether the seat has a pointer (the compositor's, or a virtual one).</summary>
    internal static bool HasPointer(IPlatformWindow window) => Seat(window).Pointer is not null;

    /// <summary>Whether the pointer is over the window.</summary>
    internal static bool PointerIsOver(IPlatformWindow window) => Seat(window).PointerWindow == window;

    /// <summary>Whether the seat follows tablets (the compositor has tablet-v2), and the tools announced so far.</summary>
    internal static (bool Bound, int Tools) Tablets(IPlatformWindow window) =>
        Seat(window).Tablets is { } tablets ? (true, tablets.Tools.Count) : (false, 0);

    /// <summary>A tablet tool of the window's connection without a proxy: a test feeds it a tool's events.</summary>
    internal static WaylandTabletTool TestTool(IPlatformWindow window, uint type) =>
        new(((WaylandWindow)window).Connection, Seat(window)) { Type = type };

    /// <summary>The window's content surface (a tool's <c>proximity_in</c> names it).</summary>
    internal static IntPtr SurfaceHandle(IPlatformWindow window) => ((WaylandWindow)window).SurfaceObject?.Handle ?? IntPtr.Zero;

    /// <summary>The sizes of the window's icon buffers (xdg-toplevel-icon), and a pixel of the first (0xAARRGGBB).</summary>
    internal static (int[] Sizes, uint Pixel) IconBuffers(IPlatformWindow window, int x, int y)
    {
        var w = (WaylandWindow)window;
        int[] sizes = [.. System.Linq.Enumerable.Select(w.IconBuffers, b => b.Width)];
        uint pixel = w.IconBuffers.Count > 0 && w.IconBuffers[0].Data != null ? *(uint*)(w.IconBuffers[0].Data + ((long)y * w.IconBuffers[0].Stride) + (x * 4)) : 0;
        return (sizes, pixel);
    }

    /// <summary>The size of the icon buffer of the window's connection's last drag, or null.</summary>
    internal static PixelSize? LastDragIconSize(IPlatformWindow window) => ((WaylandWindow)window).Connection.Selections?.LastDragIconSize;

    /// <summary>
    /// A virtual pointer on a wlroots compositor (<c>zwlr_virtual_pointer_manager_v1</c>), created through the window's
    /// connection: the seat gets a pointer, and the test moves it and presses its buttons. Null elsewhere.
    /// </summary>
    internal static VirtualPointer? CreateVirtualPointer(IPlatformWindow window)
    {
        WaylandConnection connection = ((WaylandWindow)window).Connection;
        if (connection.BindGlobal("zwlr_virtual_pointer_manager_v1", 1) is not { } manager)
        {
            return null;
        }

        WlObject? pointer = manager.Create(0, "zwlr_virtual_pointer_v1", [WlArgument.Object(connection.Seat?.Proxy), WlArgument.NewId]);
        if (pointer is null)
        {
            manager.Destroy(1);
            return null;
        }

        connection.Flush();
        return new VirtualPointer(connection, manager, pointer);
    }

    /// <summary>A virtual pointer: absolute motion within the output's extent, buttons (any thread: libwayland locks).</summary>
    internal sealed class VirtualPointer(WaylandConnection connection, WlObject manager, WlObject pointer) : IDisposable
    {
        internal void MoveTo(int x, int y, int width, int height)
        {
            uint time = (uint)Environment.TickCount;
            pointer.Send(1, [WlArgument.Uint(time), WlArgument.Uint((uint)x), WlArgument.Uint((uint)y), WlArgument.Uint((uint)width), WlArgument.Uint((uint)height)]);
            pointer.Send(4);
            connection.Flush();
        }

        internal void Button(bool down)
        {
            pointer.Send(2, [WlArgument.Uint((uint)Environment.TickCount), WlArgument.Uint(0x110), WlArgument.Uint(down ? 1u : 0u)]);
            pointer.Send(4);
            connection.Flush();
        }

        public void Dispose()
        {
            pointer.Destroy(8);
            manager.Destroy(1);
            connection.Flush();
        }
    }

    /// <summary>Gets whether a popup grabbed the input (menus).</summary>
    internal static bool IsGrabbing(IPlatformWindow window) => ((WaylandWindow)window).IsGrabbing;

    /// <summary>Gets whether a window has the backend's own decorations, and their title bar's height.</summary>
    internal static int ClientDecorationHeight(IPlatformWindow window) => ((WaylandWindow)window).Decorations?.TitleHeight ?? 0;

    /// <summary>The seat of the thread's windows: the compositor's, else one without devices for tests (headless compositors have none).</summary>
    internal static WaylandSeat Seat(IPlatformWindow window)
    {
        WaylandConnection connection = ((WaylandWindow)window).Connection;
        return connection.Seat ?? connection.UseTestSeat();
    }

    /// <summary>Gives a window the keyboard focus (as the compositor's <c>wl_keyboard.enter</c>).</summary>
    internal static void FocusKeyboard(IPlatformWindow window) =>
        Seat(window).SetKeyboardFocus(((WaylandWindow)window).SurfaceObject?.Handle ?? IntPtr.Zero);

    /// <summary>
    /// Reads the clipboard's content through the compositor although this connection owns it (the compositor asks the
    /// connection for the data, which its thread writes while this pumps it): what another application would read.
    /// </summary>
    internal static PlatformClipboardContent? ReadClipboardThroughCompositor(WaylandPlatform platform, Func<bool> pump)
    {
        WaylandSelections? selections = platform.DesktopConnection.Selections;
        if (selections is null)
        {
            return null;
        }

        Task<PlatformClipboardContent?> read = Task.Run(() => selections.ReadOfferThroughCompositor());
        while (!read.IsCompleted)
        {
            if (!pump())
            {
                break;
            }
        }

        return read.Wait(TimeSpan.FromSeconds(5)) ? read.Result : null;
    }
}
