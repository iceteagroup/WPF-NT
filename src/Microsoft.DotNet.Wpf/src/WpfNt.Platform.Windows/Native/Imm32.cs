// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Windows.Native;

/// <summary>The IMM32 entry points of input method compositions.</summary>
internal static unsafe partial class Imm32
{
    private const string Library = "imm32.dll";

    internal const int GCS_COMPSTR = 0x0008;
    internal const int GCS_COMPATTR = 0x0010;
    internal const int GCS_CURSORPOS = 0x0080;
    internal const int GCS_RESULTSTR = 0x0800;

    internal const uint CFS_POINT = 0x0002;
    internal const uint CFS_CANDIDATEPOS = 0x0040;
    internal const uint CFS_EXCLUDE = 0x0080;

    internal const uint NI_COMPOSITIONSTR = 0x0015;
    internal const uint CPS_CANCEL = 0x0004;

    internal const long ISC_SHOWUICOMPOSITIONWINDOW = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct COMPOSITIONFORM
    {
        public uint DwStyle;
        public Win32.POINT PtCurrentPos;
        public Win32.RECT RcArea;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CANDIDATEFORM
    {
        public uint DwIndex;
        public uint DwStyle;
        public Win32.POINT PtCurrentPos;
        public Win32.RECT RcArea;
    }

    [LibraryImport(Library, EntryPoint = "ImmGetContext")]
    internal static partial IntPtr ImmGetContext(IntPtr hwnd);

    [LibraryImport(Library, EntryPoint = "ImmReleaseContext")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmReleaseContext(IntPtr hwnd, IntPtr himc);

    [LibraryImport(Library, EntryPoint = "ImmGetCompositionStringW")]
    internal static partial int ImmGetCompositionString(IntPtr himc, int index, void* buffer, int length);

    [LibraryImport(Library, EntryPoint = "ImmSetCompositionWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmSetCompositionWindow(IntPtr himc, COMPOSITIONFORM* form);

    [LibraryImport(Library, EntryPoint = "ImmSetCandidateWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmSetCandidateWindow(IntPtr himc, CANDIDATEFORM* form);

    [LibraryImport(Library, EntryPoint = "ImmNotifyIME")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ImmNotifyIME(IntPtr himc, uint action, uint index, uint value);

    /// <summary>Reads a composition string (<see cref="GCS_COMPSTR"/>, <see cref="GCS_RESULTSTR"/>).</summary>
    internal static string GetString(IntPtr himc, int index)
    {
        int bytes = ImmGetCompositionString(himc, index, null, 0);
        if (bytes <= 0)
        {
            return string.Empty;
        }

        char[] buffer = new char[(bytes / 2) + 1];
        fixed (char* p = buffer)
        {
            bytes = ImmGetCompositionString(himc, index, p, bytes);
        }

        return bytes <= 0 ? string.Empty : new string(buffer, 0, bytes / 2);
    }

    /// <summary>Reads the per-character attributes (<see cref="GCS_COMPATTR"/>).</summary>
    internal static byte[] GetAttributes(IntPtr himc)
    {
        int bytes = ImmGetCompositionString(himc, GCS_COMPATTR, null, 0);
        if (bytes <= 0)
        {
            return [];
        }

        byte[] buffer = new byte[bytes];
        fixed (byte* p = buffer)
        {
            bytes = ImmGetCompositionString(himc, GCS_COMPATTR, p, bytes);
        }

        return bytes <= 0 ? [] : buffer.AsSpan(0, bytes).ToArray();
    }
}
