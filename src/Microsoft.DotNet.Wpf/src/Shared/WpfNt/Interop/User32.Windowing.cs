// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using InputState = global::WpfNt.Platform.Input.InputState;
using PlatformServices = global::WpfNt.Platform.PlatformServices;

namespace MS.Internal.WpfNt.Interop
{
    // user32's capture, focus and window queries: Win32 on Windows, the platform layer's state elsewhere (handles are
    // platform window handles, IPlatformWindow.Handle).
    internal static partial class User32
    {
        internal static IntPtr GetCapture() => InputState.CaptureWindow;

        internal static IntPtr SetCapture(HandleRef hwnd)
        {

            IntPtr previous = InputState.CaptureWindow;
            InputState.CaptureWindow = hwnd.Handle;
            return previous;
        }

        internal static bool ReleaseCapture()
        {

            InputState.CaptureWindow = IntPtr.Zero;
            return true;
        }

        internal static IntPtr GetFocus() => InputState.FocusWindow;

        internal static IntPtr SetFocus(HandleRef hwnd)
        {

            IntPtr previous = InputState.FocusWindow;
            InputState.FocusWindow = hwnd.Handle;
            return previous;
        }

        internal static IntPtr GetActiveWindow() => InputState.FocusWindow;

        internal static bool IsWindow(HandleRef hwnd) => hwnd.Handle != IntPtr.Zero;

        // Outside Win32 a platform window is enabled; a window disabled by a modal dialog is WPF NT's
        // PlatformPresentationSource.IsInputEnabled, which its input and drop target check themselves.
        internal static bool IsWindowEnabled(HandleRef hwnd) => hwnd.Handle != IntPtr.Zero;

        internal static IntPtr WindowFromPoint(int x, int y) =>
            InputState.WindowUnderPointer;

        /// <summary>Returns the screen (as a monitor handle: index + 1) that a rectangle overlaps most, or the nearest.</summary>
        internal static IntPtr MonitorFromRect(int left, int top, int right, int bottom)
        {
            var screens = global::WpfNt.Platform.PlatformServices.Current.Screens.All;
            int best = 0;
            long bestArea = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < screens.Count; i++)
            {
                var b = screens[i].Bounds;
                long w = Math.Min(right, b.X + b.Width) - Math.Max(left, b.X);
                long h = Math.Min(bottom, b.Y + b.Height) - Math.Max(top, b.Y);
                long area = w > 0 && h > 0 ? w * h : 0;
                double cx = Math.Clamp((left + right) / 2.0, b.X, b.X + b.Width);
                double cy = Math.Clamp((top + bottom) / 2.0, b.Y, b.Y + b.Height);
                double distance = Math.Abs(cx - ((left + right) / 2.0)) + Math.Abs(cy - ((top + bottom) / 2.0));
                if (area > bestArea || (area == bestArea && distance < bestDistance))
                {
                    best = i;
                    bestArea = area;
                    bestDistance = distance;
                }
            }

            return screens.Count == 0 ? IntPtr.Zero : (IntPtr)(best + 1);
        }

        /// <summary>Fills a monitor's bounds and work area (device pixels) from the platform's screens.</summary>
        internal static void GetMonitorInfo(IntPtr monitor, out MS.Win32.NativeMethods.RECT bounds, out MS.Win32.NativeMethods.RECT workArea, out int flags)
        {
            var screens = global::WpfNt.Platform.PlatformServices.Current.Screens.All;
            int index = (int)monitor - 1;
            if ((uint)index >= (uint)screens.Count)
            {
                index = 0;
            }

            if (screens.Count == 0)
            {
                bounds = workArea = new MS.Win32.NativeMethods.RECT(0, 0, 0, 0);
                flags = 0;
                return;
            }

            var screen = screens[index];
            bounds = new MS.Win32.NativeMethods.RECT(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.X + screen.Bounds.Width, screen.Bounds.Y + screen.Bounds.Height);
            workArea = new MS.Win32.NativeMethods.RECT(screen.WorkArea.X, screen.WorkArea.Y, screen.WorkArea.X + screen.WorkArea.Width, screen.WorkArea.Y + screen.WorkArea.Height);
            flags = screen.IsPrimary ? 1 : 0;
        }

        private static class WindowingNative
        {
            [StructLayout(LayoutKind.Sequential)]
            internal struct Point
            {
                public int X;
                public int Y;
            }

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern IntPtr GetCapture();

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern IntPtr SetCapture(HandleRef hwnd);

            [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool ReleaseCapture();

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern IntPtr GetFocus();

            [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern IntPtr SetFocus(HandleRef hwnd);

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern IntPtr GetActiveWindow();

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern bool IsWindow(HandleRef hwnd);

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern bool IsWindowEnabled(HandleRef hwnd);

            [DllImport("user32.dll", ExactSpelling = true)]
            internal static extern IntPtr WindowFromPoint(Point pt);
        }
    }
}
