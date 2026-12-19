// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using MS.Win32;
using WpfNt.Platform;

namespace MS.Internal.WpfNt.Interop
{
    // The overloads declared in Shared/MS/Win32/UnsafeNativeMethodsOther.cs and SafeNativeMethodsOther.cs.
    internal static partial class User32
    {
        internal static bool SystemParametersInfo(int nAction, int nParam, NativeMethods.ANIMATIONINFO anim, int nUpdate)
        {

            if (nAction != NativeMethods.SPI_GETANIMATION)
            {
                return false;
            }

            anim.iMinAnimate = Settings.AnimationsEnabled ? 1 : 0;
            return true;
        }

        internal static bool SystemParametersInfo(int nAction, int nParam, NativeMethods.ICONMETRICS metrics, int nUpdate)
        {

            if (nAction != NativeMethods.SPI_GETICONMETRICS)
            {
                return false;
            }

            metrics.iHorzSpacing = 75;
            metrics.iVertSpacing = 75;
            metrics.iTitleWrap = 1;
            metrics.lfFont = ToLogFont(Settings.IconFont);
            return true;
        }

        /// <summary>A system color as a COLORREF (0x00BBGGRR).</summary>
        internal static int GetSysColor(int nIndex)
        {

            Rgb color = Settings.GetSystemColor(nIndex);
            return color.R | (color.G << 8) | (color.B << 16);
        }

        internal static int GetDoubleClickTime() => Settings.DoubleClickTime;

        internal static int GetCaretBlinkTime() => Settings.CaretBlinkTime;

        /// <summary>
        /// Loads a standard cursor. Outside Win32 there is no cursor handle: WPF keeps the cursor type, and the platform
        /// layer maps it to a platform cursor.
        /// </summary>
        internal static NativeMethods.CursorHandle LoadCursor(System.Runtime.InteropServices.HandleRef hInst, System.IntPtr iconId) =>
            NativeMethods.CursorHandle.GetInvalidCursor();

        /// <summary>
        /// The keyboard layout (HKL) of a thread. Outside Win32 the input language follows the current culture: the
        /// layout is <c>MAKELONG(langid, langid)</c>, as Windows reports for a culture's default layout.
        /// </summary>
        internal static System.IntPtr GetKeyboardLayout(int dwLayout) => CultureKeyboardLayout;

        internal static System.IntPtr ActivateKeyboardLayout(System.Runtime.InteropServices.HandleRef hkl, int uFlags) =>
            CultureKeyboardLayout;

        private static System.IntPtr CultureKeyboardLayout => KeyboardLayouts.CultureKeyboardLayout;

        private static partial class Native
        {
            [DllImport(ExternDll.User32, ExactSpelling = true, CharSet = CharSet.Auto)]
            internal static extern System.IntPtr GetKeyboardLayout(int dwLayout);

            [DllImport(ExternDll.User32, ExactSpelling = true, CharSet = CharSet.Auto)]
            internal static extern System.IntPtr ActivateKeyboardLayout(System.Runtime.InteropServices.HandleRef hkl, int uFlags);

            [DllImport(ExternDll.User32, ExactSpelling = true, CharSet = CharSet.Auto)]
            internal static extern int GetDoubleClickTime();

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto)]
            internal static extern int GetCaretBlinkTime();

            [DllImport(ExternDll.User32, CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern NativeMethods.CursorHandle LoadCursor(System.Runtime.InteropServices.HandleRef hInst, System.IntPtr iconId);

            [DllImport(ExternDll.User32, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, [In, Out] NativeMethods.ANIMATIONINFO anim, int nUpdate);

            [DllImport(ExternDll.User32, CharSet = CharSet.Auto, BestFitMapping = false, ThrowOnUnmappableChar = true)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, [In, Out] NativeMethods.ICONMETRICS metrics, int nUpdate);

            [DllImport(ExternDll.User32, CharSet = CharSet.Auto)]
            internal static extern int GetSysColor(int nIndex);
        }
    }
}

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>kernel32 functions WPF uses beyond the platform layer.</summary>
    internal static class Kernel32
    {
        /// <summary>The calling thread's id; outside Windows, the managed thread id (stable, unique while alive).</summary>
        internal static int GetCurrentThreadId() =>
            OperatingSystem.IsWindows() ? NativeGetCurrentThreadId() : Environment.CurrentManagedThreadId;

        [DllImport(ExternDll.Kernel32, EntryPoint = "GetCurrentThreadId", ExactSpelling = true, CharSet = CharSet.Auto)]
        private static extern int NativeGetCurrentThreadId();
    }
}
