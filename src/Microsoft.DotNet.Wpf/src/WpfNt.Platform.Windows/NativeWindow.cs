// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// A Win32 window owned by managed code: one window procedure for every class, which finds the object through
/// <c>GWLP_USERDATA</c> (a GC handle set at <c>WM_NCCREATE</c> and freed at <c>WM_NCDESTROY</c>). Exceptions thrown
/// while a message is handled cannot cross the native frames of <c>DispatchMessage</c>: they are kept and rethrown by
/// the dispatcher loop once <c>DispatchMessage</c> returns (<see cref="ThrowPendingException"/>), so WPF's
/// <c>Dispatcher.UnhandledException</c> and the application see them as on Win32.
/// </summary>
internal abstract unsafe class NativeWindow
{
    [ThreadStatic]
    private static ExceptionDispatchInfo? s_pendingException;

    private static readonly System.Threading.Lock s_classLock = new();
    private static IntPtr s_instance;
    private static bool s_classesRegistered;

    internal const string WindowClass = "WpfNtWindow";
    internal const string PopupClass = "WpfNtPopup";
    internal const string MessageClass = "WpfNtMessageWindow";

    private GCHandle _self;

    /// <summary>Gets the window handle, or zero once the window is destroyed.</summary>
    internal IntPtr Hwnd { get; private set; }

    internal static IntPtr Instance
    {
        get
        {
            EnsureClasses();
            return s_instance;
        }
    }

    /// <summary>Creates the native window (on the calling thread, which owns it).</summary>
    protected void CreateHandle(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent)
    {
        EnsureClasses();
        _self = GCHandle.Alloc(this);
        IntPtr hwnd = Win32.CreateWindowEx(exStyle, className, title, style, x, y, width, height, parent, IntPtr.Zero, s_instance, GCHandle.ToIntPtr(_self));
        if (hwnd == IntPtr.Zero)
        {
            int error = Marshal.GetLastPInvokeError();
            if (_self.IsAllocated)
            {
                _self.Free();
            }

            ThrowPendingException();
            throw new InvalidOperationException($"WPF NT (Windows): CreateWindowEx failed ({error}).");
        }

        Hwnd = hwnd;
    }

    /// <summary>Handles a message; the default calls <c>DefWindowProc</c>.</summary>
    protected virtual IntPtr WndProc(uint message, IntPtr wParam, IntPtr lParam) => Win32.DefWindowProc(Hwnd, message, wParam, lParam);

    /// <summary>The window was destroyed (<c>WM_NCDESTROY</c>); <see cref="Hwnd"/> is still set.</summary>
    protected virtual void OnDestroyed()
    {
    }

    /// <summary>Rethrows an exception kept from a window procedure on this thread, if any.</summary>
    internal static void ThrowPendingException()
    {
        ExceptionDispatchInfo? pending = s_pendingException;
        if (pending is not null)
        {
            s_pendingException = null;
            pending.Throw();
        }
    }

    /// <summary>Keeps an exception thrown while handling a message (the first one wins until it is rethrown).</summary>
    internal static void KeepException(Exception e) => s_pendingException ??= ExceptionDispatchInfo.Capture(e);

    private static void EnsureClasses()
    {
        lock (s_classLock)
        {
            if (s_classesRegistered)
            {
                return;
            }

            s_instance = Win32.GetModuleHandle(null);
            IntPtr arrow = Win32.LoadCursor(IntPtr.Zero, Win32.IDC_ARROW);
            Register(WindowClass, 0, arrow);
            Register(PopupClass, 0, arrow);
            Register(MessageClass, 0, IntPtr.Zero);
            s_classesRegistered = true;
        }
    }

    private static void Register(string name, uint style, IntPtr cursor)
    {
        fixed (char* className = name)
        {
            var wc = new Win32.WNDCLASSEXW
            {
                CbSize = (uint)sizeof(Win32.WNDCLASSEXW),
                Style = style,
                LpfnWndProc = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&StaticWndProc,
                HInstance = s_instance,
                HCursor = cursor,
                LpszClassName = className,
            };
            if (Win32.RegisterClassEx(&wc) == 0)
            {
                int error = Marshal.GetLastPInvokeError();
                if (error != 1410)
                {
                    // ERROR_CLASS_ALREADY_EXISTS (another copy of the backend in the process) is fine.
                    throw new InvalidOperationException($"WPF NT (Windows): RegisterClassEx({name}) failed ({error}).");
                }
            }
        }
    }

    [UnmanagedCallersOnly]
    private static IntPtr StaticWndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        NativeWindow? window = null;
        try
        {
            if (message == Win32.WM_NCCREATE)
            {
                IntPtr self = ((Win32.CREATESTRUCTW*)lParam)->LpCreateParams;
                Win32.SetWindowLongPtr(hwnd, Win32.GWLP_USERDATA, self);
                window = self == IntPtr.Zero ? null : GCHandle.FromIntPtr(self).Target as NativeWindow;
                window?.Hwnd = hwnd;
            }
            else
            {
                IntPtr self = Win32.GetWindowLongPtr(hwnd, Win32.GWLP_USERDATA);
                window = self == IntPtr.Zero ? null : GCHandle.FromIntPtr(self).Target as NativeWindow;
            }

            if (window is null)
            {
                return Win32.DefWindowProc(hwnd, message, wParam, lParam);
            }

            if (message == Win32.WM_NCDESTROY)
            {
                try
                {
                    window.OnDestroyed();
                }
                finally
                {
                    Win32.SetWindowLongPtr(hwnd, Win32.GWLP_USERDATA, IntPtr.Zero);
                    window.Hwnd = IntPtr.Zero;
                    if (window._self.IsAllocated)
                    {
                        window._self.Free();
                    }
                }

                return Win32.DefWindowProc(hwnd, message, wParam, lParam);
            }

            return window.WndProc(message, wParam, lParam);
        }
        catch (Exception e)
        {
            KeepException(e);
            return IntPtr.Zero;
        }
    }

    /// <summary>Gets the Win32 timestamp of the message being handled, on <see cref="Environment.TickCount"/>'s clock.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static int MessageTime() => Win32.GetMessageTime();
}
