// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace MS.Internal.WpfNt.Interop
{
    // The keyboard layout list. Compiled into each assembly that compiles Shared/MS/Win32/NativeMethodsSetLastError.cs.
    internal static partial class User32
    {
        /// <summary>
        /// The installed keyboard layouts (upstream calls PresentationNative's wrapper, which WPF NT does not ship): on
        /// Windows, user32 directly; elsewhere one layout, the culture's.
        /// </summary>
        internal static int GetKeyboardLayoutListWrapper(int size, IntPtr[] hkls)
        {

            if (size > 0 && hkls is { Length: > 0 })
            {
                hkls[0] = KeyboardLayouts.CultureKeyboardLayout;
            }

            return 1;
        }

        private static class KeyboardLayouts
        {
            /// <summary>The layout Windows reports for the current culture: <c>MAKELONG(langid, langid)</c>.</summary>
            internal static IntPtr CultureKeyboardLayout
            {
                get
                {
                    int langId = CultureInfo.CurrentUICulture.LCID & 0xFFFF;
                    if (langId == 0x1000 || langId == 0x007F || langId == 0)
                    {
                        langId = 0x0409; // custom or invariant culture: en-US
                    }

                    return (IntPtr)(langId | (langId << 16));
                }
            }

            [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
            internal static extern int GetKeyboardLayoutList(int size, [Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[] hkls);
        }
    }
}
