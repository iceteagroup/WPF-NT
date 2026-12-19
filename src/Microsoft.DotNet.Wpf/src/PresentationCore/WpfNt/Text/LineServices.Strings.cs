// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using MS.Internal.TextFormatting;

namespace MS.Internal.WpfNt.Interop
{
    // LineServices entry points (PresentationNative) that WPF NT implements in managed code.
    internal static unsafe partial class PresentationNative
    {
        private static EscStringInfo s_escapeStrings;

        /// <summary>
        /// The characters LineServices substitutes for special runs, as one-character strings in unmanaged memory (they
        /// live as long as the process).
        /// </summary>
        internal static void LoGetEscString(ref EscStringInfo escStringInfo)
        {
            if (s_escapeStrings.szParaSeparator == IntPtr.Zero)
            {
                s_escapeStrings = new EscStringInfo
                {
                    szParaSeparator = Char((char)0x2029),
                    szLineSeparator = Char((char)0x2028),
                    szHidden = Char((char)0x200B),
                    szNbsp = Char((char)0x00A0),
                    szObjectTerminator = Char((char)0x009F),
                    szObjectReplacement = Char((char)0xFFFC),
                };
            }

            escStringInfo = s_escapeStrings;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<char, IntPtr> s_controls = new();

        /// <summary>
        /// The string TextStore puts in place of a format anchor character: the character itself for the directional
        /// controls (LRE, RLE, PDF, LRO, RLO, LRM, RLM, ALM), which WPF NT's bidi analysis applies, else
        /// <paramref name="nbsp"/> (LineServices' non-breaking space, as in WPF).
        /// </summary>
        internal static IntPtr FormatAnchorString(char c, IntPtr nbsp) =>
            c is (>= '\u202A' and <= '\u202E') or '\u200E' or '\u200F' or '\u061C'
                ? s_controls.GetOrAdd(c, static ch => Char(ch))
                : nbsp;

        private static IntPtr Char(char c)
        {
            var p = (char*)NativeMemory.Alloc(2, sizeof(char));
            p[0] = c;
            p[1] = '\0';
            return (IntPtr)p;
        }
    }
}
