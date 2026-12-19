// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MS.Win32
{
    internal partial class SafeNativeMethods
    {
        [Flags]
        internal enum PlaySoundFlags
        {
            SND_SYNC = 0x00000000, /* play synchronously (default) */
            SND_ASYNC = 0x00000001, /* play asynchronously */
            SND_NODEFAULT = 0x00000002, /* silence (!default) if sound not found */
            SND_MEMORY = 0x00000004, /* pszSound points to a memory file */
            SND_LOOP = 0x00000008, /* loop the sound until next sndPlaySound */
            SND_NOSTOP = 0x00000010, /* don't stop any currently playing sound */
            SND_PURGE = 0x00000040, /* purge non-static events for task */
            SND_APPLICATION = 0x00000080, /* look for application specific association */
            SND_NOWAIT = 0x00002000, /* don't wait if the driver is busy */
            SND_ALIAS = 0x00010000, /* name is a registry alias */
            SND_FILENAME = 0x00020000, /* name is file name */
            SND_RESOURCE = 0x00040000, /* name is resource name or atom */
        }

        // WPF NT: outside Win32, visual styles are always on (WPF NT picks the theme, see UxThemeWrapper).
        public static bool IsUxThemeActive() { return true; }

        public static bool SetCaretPos(int x, int y)
        {
            // To be consistent with our other PInvoke wrappers
            // we should "throw" a Win32Exception on error here.
            // But we don't want to introduce new "throws" w/o 
            // time to follow up on any new problems that causes.

            return SafeNativeMethodsPrivate.SetCaretPos(x, y);
        }

        public static bool DestroyCaret()
        {
            // To be consistent with our other PInvoke wrappers
            // we should "throw" a Win32Exception on error here.
            // But we don't want to introduce new "throws" w/o 
            // time to follow up on any new problems that causes.

            return SafeNativeMethodsPrivate.DestroyCaret();
        }

        // NOTE:  CLR has this in UnsafeNativeMethodsCLR.cs.  Not sure why it is unsafe - need to follow up.
        public static int GetCaretBlinkTime()
        {
            // To be consistent with our other PInvoke wrappers
            // we should "throw" a Win32Exception on error here.
            // But we don't want to introduce new "throws" w/o 
            // time to follow up on any new problems that causes.

            return SafeNativeMethodsPrivate.GetCaretBlinkTime();
        }

        // Constants for GetStringTypeEx.
        public const uint CT_CTYPE1 = 1;
        public const uint CT_CTYPE2 = 2;
        public const uint CT_CTYPE3 = 4;

        public const ushort C1_SPACE = 0x0008;
        public const ushort C1_PUNCT = 0x0010;
        public const ushort C1_BLANK = 0x0040;

        public const ushort C3_NONSPACING = 0x0001;
        public const ushort C3_DIACRITIC = 0x0002;
        public const ushort C3_VOWELMARK = 0x0004;
        public const ushort C3_KATAKANA = 0x0010;
        public const ushort C3_HIRAGANA = 0x0020;
        public const ushort C3_HALFWIDTH = 0x0040;
        public const ushort C3_FULLWIDTH = 0x0080;
        public const ushort C3_IDEOGRAPH = 0x0100;
        public const ushort C3_KASHIDA = 0x0200;

        public static unsafe bool GetStringTypeEx(uint locale, uint infoType, ReadOnlySpan<char> sourceString, Span<ushort> charTypes)
        {
            // WPF NT: kernel32's character types from the Unicode categories outside Windows (word selection, find).
            if (!OperatingSystem.IsWindows())
            {
                for (int i = 0; i < sourceString.Length; i++)
                {
                    charTypes[i] = ManagedStringType(infoType, sourceString[i]);
                }

                return true;
            }

            // Since we do not use [LibraryImport], Span<T> marshallers are not available by default
            fixed (char* ptrSourceString = sourceString)
            fixed (ushort* ptrCharTypes = charTypes)
            {
                if (!SafeNativeMethodsPrivate.GetStringTypeEx(locale, infoType, ptrSourceString, sourceString.Length, ptrCharTypes))
                    throw new Win32Exception(); // Initializes with Marshal.GetLastPInvokeError()
            }

            return true;
        }

        // WPF NT: CT_CTYPE1 and CT_CTYPE3 classes of a character (the subset WPF reads) from its Unicode category.
        private static ushort ManagedStringType(uint infoType, char c)
        {
            System.Globalization.UnicodeCategory category = char.GetUnicodeCategory(c);
            ushort type = 0;
            if (infoType == CT_CTYPE1)
            {
                if (char.IsUpper(c)) type |= 0x0001;
                if (char.IsLower(c)) type |= 0x0002;
                if (char.IsDigit(c)) type |= 0x0004;
                if (char.IsWhiteSpace(c)) type |= C1_SPACE;
                if (char.IsPunctuation(c) || char.IsSymbol(c)) type |= C1_PUNCT;
                if (char.IsControl(c)) type |= 0x0020;
                if (c == ' ' || c == '\t' || category == System.Globalization.UnicodeCategory.SpaceSeparator) type |= C1_BLANK;
                if (char.IsAsciiHexDigit(c)) type |= 0x0080;
                if (char.IsLetter(c)) type |= 0x0100;
                return type;
            }

            if (infoType == CT_CTYPE3)
            {
                if (category == System.Globalization.UnicodeCategory.NonSpacingMark) type |= C3_NONSPACING;
                if (c >= 0x0300 && c <= 0x036F) type |= C3_DIACRITIC;
                if (category == System.Globalization.UnicodeCategory.SpacingCombiningMark) type |= C3_VOWELMARK;
                if ((c >= 0x30A0 && c <= 0x30FF) || (c >= 0xFF66 && c <= 0xFF9F)) type |= C3_KATAKANA;
                if (c >= 0x3040 && c <= 0x309F) type |= C3_HIRAGANA;
                if ((c >= 0xFF61 && c <= 0xFFDC) || (c >= 0xFFE8 && c <= 0xFFEE)) type |= C3_HALFWIDTH;
                if ((c >= 0xFF01 && c <= 0xFF60) || (c >= 0xFFE0 && c <= 0xFFE6) || c == 0x3000) type |= C3_FULLWIDTH;
                if ((c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF) || (c >= 0xF900 && c <= 0xFAFF)) type |= C3_IDEOGRAPH;
                if (c == 0x0640) type |= C3_KASHIDA;
                if (char.IsLetter(c)) type |= 0x8000; // C3_ALPHA
                return type;
            }

            return 0;
        }

        public static int GetSysColor(int nIndex)
        {
            return SafeNativeMethodsPrivate.GetSysColor(nIndex);
        }

#if FRAMEWORK_NATIVEMETHODS || BASE_NATIVEMETHODS 
        // WPF NT: outside Windows, report the managed debugger.
        public static bool IsDebuggerPresent() { return OperatingSystem.IsWindows() ? SafeNativeMethodsPrivate.IsDebuggerPresent() : System.Diagnostics.Debugger.IsAttached; }
#endif

#if BASE_NATIVEMETHODS
        public static void QueryPerformanceCounter(out long lpPerformanceCount)
        {
            // WPF NT: Stopwatch uses the same clock as QueryPerformanceCounter on Windows.
            if (!OperatingSystem.IsWindows())
            {
                lpPerformanceCount = System.Diagnostics.Stopwatch.GetTimestamp();
                return;
            }

            if (!SafeNativeMethodsPrivate.QueryPerformanceCounter(out lpPerformanceCount))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public static void QueryPerformanceFrequency(out long lpFrequency)
        {
            // WPF NT: Stopwatch uses the same clock as QueryPerformanceCounter on Windows.
            if (!OperatingSystem.IsWindows())
            {
                lpFrequency = System.Diagnostics.Stopwatch.Frequency;
                return;
            }

            if (!SafeNativeMethodsPrivate.QueryPerformanceFrequency(out lpFrequency))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        internal static int GetMessageTime()
        {
            // WPF NT: input timestamps are the tick count outside Windows (manipulations).
            if (!OperatingSystem.IsWindows())
            {
                return Environment.TickCount;
            }

            return SafeNativeMethodsPrivate.GetMessageTime();
        }
#endif // BASE_NATIVEMETHODS

        internal static int GetWindowStyle(HandleRef hWnd, bool exStyle)
        {
            int nIndex = exStyle ? NativeMethods.GWL_EXSTYLE : NativeMethods.GWL_STYLE;
            return UnsafeNativeMethods.GetWindowLong(hWnd, nIndex);
        }

        private static partial class SafeNativeMethodsPrivate
        {
            [DllImport(ExternDll.Uxtheme, CharSet = CharSet.Unicode)]
            public static extern int IsThemeActive();

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto)]
            public static extern bool SetCaretPos(int x, int y);

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto)]
            public static extern bool DestroyCaret();

            // NOTE:  CLR has this in UnsafeNativeMethodsCLR.cs.  Not sure why it is unsafe - need to follow up.
            // WPF NT: managed replacement of a native entry point.
            public static int GetCaretBlinkTime() => global::MS.Internal.WpfNt.Interop.User32.GetCaretBlinkTime();

            [DllImport(ExternDll.Kernel32, SetLastError = true, CharSet = CharSet.Auto)]
            public static extern unsafe bool GetStringTypeEx(uint locale, uint infoType, char* sourceString, int count, ushort* charTypes);

            // WPF NT: managed replacement of a native entry point.
            public static int GetSysColor(int nIndex) => global::MS.Internal.WpfNt.Interop.User32.GetSysColor(nIndex);

#if FRAMEWORK_NATIVEMETHODS || BASE_NATIVEMETHODS
            [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Auto)]
            internal static extern bool IsDebuggerPresent();
#endif

#if BASE_NATIVEMETHODS

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool QueryPerformanceCounter(out long lpPerformanceCount);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool QueryPerformanceFrequency(out long lpFrequency);

            [DllImport(ExternDll.User32, ExactSpelling = true, CharSet = CharSet.Auto)]
            internal static extern int GetMessageTime();
#endif
        }
    }
}

