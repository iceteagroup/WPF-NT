// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Sdl;

/// <summary>The SDL3 entry points WPF NT uses (SDL 3.2 ABI).</summary>
internal static unsafe partial class Sdl
{
    private const string Library = "SDL3";

    internal const uint InitVideo = 0x20;
    internal const uint InitEvents = 0x4000;

    internal const ulong WindowHidden = 0x8;
    internal const ulong WindowBorderless = 0x10;
    internal const ulong WindowResizable = 0x20;
    internal const ulong WindowUtility = 0x20000;
    internal const ulong WindowTooltip = 0x40000;
    internal const ulong WindowPopupMenu = 0x80000;
    internal const ulong WindowNotFocusable = 0x80000000;
    internal const ulong WindowHighPixelDensity = 0x2000;

    internal const uint PixelFormatArgb8888 = 0x16362004;
    internal const uint BlendModeNone = 0;

    internal const uint EventQuit = 0x100;
    internal const uint EventWindowShown = 0x202;
    internal const uint EventWindowExposed = 0x204;
    internal const uint EventWindowMoved = 0x205;
    internal const uint EventWindowResized = 0x206;
    internal const uint EventWindowPixelSizeChanged = 0x207;
    internal const uint EventWindowRestored = 0x20B;
    internal const uint EventWindowMouseEnter = 0x20C;
    internal const uint EventWindowMouseLeave = 0x20D;
    internal const uint EventWindowFocusGained = 0x20E;
    internal const uint EventWindowFocusLost = 0x20F;
    internal const uint EventWindowCloseRequested = 0x210;
    internal const uint EventWindowDisplayScaleChanged = 0x214;
    internal const uint EventWindowDestroyed = 0x219;
    internal const uint EventKeyDown = 0x300;
    internal const uint EventKeyUp = 0x301;
    internal const uint EventTextEditing = 0x302;
    internal const uint EventTextInput = 0x303;
    internal const uint EventMouseMotion = 0x400;
    internal const uint EventMouseButtonDown = 0x401;
    internal const uint EventMouseButtonUp = 0x402;
    internal const uint EventMouseWheel = 0x403;
    internal const uint EventClipboardUpdate = 0x900;
    internal const uint EventDropFile = 0x1000;
    internal const uint EventDropText = 0x1001;
    internal const uint EventDropBegin = 0x1002;
    internal const uint EventDropComplete = 0x1003;
    internal const uint EventDropPosition = 0x1004;

    static Sdl()
    {
        NativeLibrary.SetDllImportResolver(typeof(Sdl).Assembly, Resolve);
    }

    /// <summary>Whether the SDL3 library loads (next to the application, <c>WPFNT_SDL3</c>, or the system's).</summary>
    internal static bool LibraryLoads() => NativeLibrary.TryLoad(Library, typeof(Sdl).Assembly, null, out _);

    /// <summary>SDL_Event: 128 bytes; the common header is type (0), timestamp (8), windowID (16).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    internal struct Event
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ulong Timestamp;
        [FieldOffset(16)] public uint WindowId;

        // SDL_WindowEvent
        [FieldOffset(20)] public int Data1;
        [FieldOffset(24)] public int Data2;

        // SDL_KeyboardEvent
        [FieldOffset(24)] public int Scancode;
        [FieldOffset(28)] public uint Key;
        [FieldOffset(32)] public ushort Mod;
        [FieldOffset(36)] public byte KeyDown;
        [FieldOffset(37)] public byte KeyRepeat;

        // SDL_TextInputEvent, SDL_TextEditingEvent (text, then start and length of the selected part, in characters)
        [FieldOffset(24)] public byte* Text;
        [FieldOffset(32)] public int EditStart;
        [FieldOffset(36)] public int EditLength;

        // SDL_MouseMotionEvent
        [FieldOffset(24)] public uint MotionState;
        [FieldOffset(28)] public float MotionX;
        [FieldOffset(32)] public float MotionY;

        // SDL_MouseButtonEvent
        [FieldOffset(24)] public byte Button;
        [FieldOffset(25)] public byte ButtonDown;
        [FieldOffset(26)] public byte Clicks;
        [FieldOffset(28)] public float ButtonX;
        [FieldOffset(32)] public float ButtonY;

        // SDL_MouseWheelEvent
        [FieldOffset(24)] public float WheelX;
        [FieldOffset(28)] public float WheelY;
        [FieldOffset(32)] public int WheelDirection;
        [FieldOffset(36)] public float WheelMouseX;
        [FieldOffset(40)] public float WheelMouseY;

        // SDL_ClipboardEvent: owner (whether this application placed the content), then the offered MIME types
        [FieldOffset(16)] public byte ClipboardOwner;

        // SDL_DropEvent: x, y (window coordinates), source, data (a UTF-8 file path for SDL_EVENT_DROP_FILE)
        [FieldOffset(20)] public float DropX;
        [FieldOffset(24)] public float DropY;
        [FieldOffset(32)] public byte* DropSource;
        [FieldOffset(40)] public byte* DropData;
    }

    /// <summary>SDL_Surface (public part).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Surface
    {
        public uint Flags;
        public uint Format;
        public int W;
        public int H;
        public int Pitch;
        public void* Pixels;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int X;
        public int Y;
        public int W;
        public int H;
    }

    [LibraryImport(Library, EntryPoint = "SDL_Init")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool Init(uint flags);

    [LibraryImport(Library, EntryPoint = "SDL_GetError")]
    internal static partial byte* GetErrorNative();

    internal static string GetError() => Marshal.PtrToStringUTF8((IntPtr)GetErrorNative()) ?? string.Empty;

    [LibraryImport(Library, EntryPoint = "SDL_SetHint", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetHint(string name, string value);

    [LibraryImport(Library, EntryPoint = "SDL_CreateWindow", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr CreateWindow(string title, int w, int h, ulong flags);

    [LibraryImport(Library, EntryPoint = "SDL_CreatePopupWindow")]
    internal static partial IntPtr CreatePopupWindow(IntPtr parent, int offsetX, int offsetY, int w, int h, ulong flags);

    [LibraryImport(Library, EntryPoint = "SDL_DestroyWindow")]
    internal static partial void DestroyWindow(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowProperties")]
    internal static partial uint GetWindowProperties(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_GetPointerProperty", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr GetPointerProperty(uint props, string name, IntPtr defaultValue);

    /// <summary>The window's HWND (Windows), or zero.</summary>
    internal static IntPtr GetWin32Handle(IntPtr window) =>
        GetPointerProperty(GetWindowProperties(window), "SDL.window.win32.hwnd", IntPtr.Zero);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowID")]
    internal static partial uint GetWindowId(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_ShowWindow")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool ShowWindow(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_HideWindow")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool HideWindow(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_RaiseWindow")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool RaiseWindow(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_SetWindowTitle", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowTitle(IntPtr window, string title);

    [LibraryImport(Library, EntryPoint = "SDL_SetWindowOpacity")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowOpacity(IntPtr window, float opacity);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowBordersSize")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool GetWindowBordersSize(IntPtr window, out int top, out int left, out int bottom, out int right);

    [LibraryImport(Library, EntryPoint = "SDL_FlashWindow")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool FlashWindow(IntPtr window, int operation);

    [LibraryImport(Library, EntryPoint = "SDL_SetWindowSize")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowSize(IntPtr window, int w, int h);

    [LibraryImport(Library, EntryPoint = "SDL_SetWindowParent")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowParent(IntPtr window, IntPtr parent);

    [LibraryImport(Library, EntryPoint = "SDL_SetWindowBordered")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowBordered(IntPtr window, [MarshalAs(UnmanagedType.U1)] bool bordered);

    /// <summary>SDL_SetWindowHitTest: the callback gets the window, the point (window coordinates) and the data.</summary>
    [LibraryImport(Library, EntryPoint = "SDL_SetWindowHitTest")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowHitTest(IntPtr window, delegate* unmanaged[Cdecl]<IntPtr, int*, IntPtr, int> callback, IntPtr data);

    [LibraryImport(Library, EntryPoint = "SDL_SetWindowPosition")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetWindowPosition(IntPtr window, int x, int y);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowPosition")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool GetWindowPosition(IntPtr window, out int x, out int y);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowSizeInPixels")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool GetWindowSizeInPixels(IntPtr window, out int w, out int h);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowDisplayScale")]
    internal static partial float GetWindowDisplayScale(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowPixelDensity")]
    internal static partial float GetWindowPixelDensity(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_GetWindowSurface")]
    internal static partial Surface* GetWindowSurface(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_UpdateWindowSurface")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool UpdateWindowSurface(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_UpdateWindowSurfaceRects")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool UpdateWindowSurfaceRects(IntPtr window, Rect* rects, int count);

    [LibraryImport(Library, EntryPoint = "SDL_CreateSurfaceFrom")]
    internal static partial Surface* CreateSurfaceFrom(int width, int height, uint format, void* pixels, int pitch);

    [LibraryImport(Library, EntryPoint = "SDL_DestroySurface")]
    internal static partial void DestroySurface(Surface* surface);

    [LibraryImport(Library, EntryPoint = "SDL_SetSurfaceBlendMode")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetSurfaceBlendMode(Surface* surface, uint blendMode);

    [LibraryImport(Library, EntryPoint = "SDL_BlitSurface")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool BlitSurface(Surface* source, Rect* sourceRect, Surface* destination, Rect* destinationRect);

    [LibraryImport(Library, EntryPoint = "SDL_PumpEvents")]
    internal static partial void PumpEvents();

    [LibraryImport(Library, EntryPoint = "SDL_HasEvents")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool HasEvents(uint minType, uint maxType);

    [LibraryImport(Library, EntryPoint = "SDL_PollEvent")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool PollEvent(Event* e);

    [LibraryImport(Library, EntryPoint = "SDL_WaitEventTimeout")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool WaitEventTimeout(Event* e, int timeoutMilliseconds);

    [LibraryImport(Library, EntryPoint = "SDL_PushEvent")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool PushEvent(Event* e);

    [LibraryImport(Library, EntryPoint = "SDL_RegisterEvents")]
    internal static partial uint RegisterEvents(int count);

    [LibraryImport(Library, EntryPoint = "SDL_GetKeyboardFocus")]
    internal static partial IntPtr GetKeyboardFocus();

    [LibraryImport(Library, EntryPoint = "SDL_StartTextInput")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool StartTextInput(IntPtr window);

    [LibraryImport(Library, EntryPoint = "SDL_SetTextInputArea")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetTextInputArea(IntPtr window, Rect* rect, int cursor);

    [LibraryImport(Library, EntryPoint = "SDL_ClearComposition")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool ClearComposition(IntPtr window);

    /// <summary>SDL_PeepEvents with SDL_PEEKEVENT (1): the queued events of a type range, left in the queue.</summary>
    [LibraryImport(Library, EntryPoint = "SDL_PeepEvents")]
    internal static partial int PeepEvents(Event* events, int count, int action, uint minType, uint maxType);

    [LibraryImport(Library, EntryPoint = "SDL_CaptureMouse")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool CaptureMouse([MarshalAs(UnmanagedType.U1)] bool enabled);

    [LibraryImport(Library, EntryPoint = "SDL_CreateSystemCursor")]
    internal static partial IntPtr CreateSystemCursor(int id);

    [LibraryImport(Library, EntryPoint = "SDL_SetCursor")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetCursor(IntPtr cursor);

    [LibraryImport(Library, EntryPoint = "SDL_ShowCursor")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool ShowCursor();

    [LibraryImport(Library, EntryPoint = "SDL_HideCursor")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool HideCursor();

    [LibraryImport(Library, EntryPoint = "SDL_GetPrimaryDisplay")]
    internal static partial uint GetPrimaryDisplay();

    [LibraryImport(Library, EntryPoint = "SDL_GetDisplayBounds")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool GetDisplayBounds(uint displayId, out Rect rect);

    [LibraryImport(Library, EntryPoint = "SDL_GetDisplayUsableBounds")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool GetDisplayUsableBounds(uint displayId, out Rect rect);

    [LibraryImport(Library, EntryPoint = "SDL_GetDisplayContentScale")]
    internal static partial float GetDisplayContentScale(uint displayId);

    // Clipboard (SDL 3.2: MIME types; X11 selections, the Wayland data device, the macOS pasteboard, the Windows clipboard).
    [LibraryImport(Library, EntryPoint = "SDL_SetClipboardData")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SetClipboardData(
        delegate* unmanaged[Cdecl]<IntPtr, byte*, nuint*, IntPtr> callback,
        delegate* unmanaged[Cdecl]<IntPtr, void> cleanup,
        IntPtr userdata,
        byte** mimeTypes,
        nuint count);

    [LibraryImport(Library, EntryPoint = "SDL_ClearClipboardData")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool ClearClipboardData();

    [LibraryImport(Library, EntryPoint = "SDL_GetClipboardData", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr GetClipboardData(string mimeType, out nuint size);

    [LibraryImport(Library, EntryPoint = "SDL_HasClipboardData", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool HasClipboardData(string mimeType);

    [LibraryImport(Library, EntryPoint = "SDL_HasClipboardText")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool HasClipboardText();

    [LibraryImport(Library, EntryPoint = "SDL_GetClipboardText")]
    internal static partial IntPtr GetClipboardText();

    [LibraryImport(Library, EntryPoint = "SDL_free")]
    internal static partial void Free(IntPtr memory);

    [LibraryImport(Library, EntryPoint = "SDL_IsMainThread")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool IsMainThread();

    [LibraryImport(Library, EntryPoint = "SDL_RunOnMainThread")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool RunOnMainThread(delegate* unmanaged[Cdecl]<IntPtr, void> callback, IntPtr userdata, [MarshalAs(UnmanagedType.U1)] bool waitComplete);

    /// <summary>Finds SDL3: <c>WPFNT_SDL3</c> (a file path), next to the application, then the system loader.</summary>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library)
        {
            return IntPtr.Zero;
        }

        string? explicitPath = Environment.GetEnvironmentVariable("WPFNT_SDL3");
        if (!string.IsNullOrEmpty(explicitPath) && NativeLibrary.TryLoad(explicitPath, out IntPtr handle))
        {
            return handle;
        }

        string[] names = OperatingSystem.IsWindows() ? ["SDL3.dll"]
            : OperatingSystem.IsMacOS() ? ["libSDL3.dylib", "libSDL3.0.dylib"]
            : ["libSDL3.so.0", "libSDL3.so"];
        foreach (string file in names)
        {
            string local = Path.Combine(AppContext.BaseDirectory, file);
            if (File.Exists(local) && NativeLibrary.TryLoad(local, out handle))
            {
                return handle;
            }
        }

        foreach (string file in names)
        {
            if (NativeLibrary.TryLoad(file, out handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }
}
