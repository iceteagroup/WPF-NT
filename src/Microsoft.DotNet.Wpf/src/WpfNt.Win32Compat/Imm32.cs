// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Text;
using WpfNt.Platform;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// imm32 (and msctf's entry points) on WPF NT's input method support (docs/COMPATIBILITY.md, "Input methods"): the
/// platform's input method (XIM on X11, <c>NSTextInputClient</c> on macOS) composes, WPF NT keeps each window's
/// composition in its input context (<see cref="Win32InputContext"/>) and sends the window's <c>HwndSource</c> hooks
/// <c>WM_IME_STARTCOMPOSITION</c>, <c>WM_IME_COMPOSITION</c> and <c>WM_IME_ENDCOMPOSITION</c>. Here applications read
/// the composition (<c>ImmGetCompositionString</c>), place the input method's windows (<c>ImmSetCompositionWindow</c>,
/// <c>ImmSetCandidateWindow</c>: the platform's text input area), and end it (<c>ImmNotifyIME</c>).
/// </summary>
internal static unsafe class Imm32
{
    private const int GCS_COMPREADSTR = 0x0001;
    private const int GCS_COMPREADATTR = 0x0002;
    private const int GCS_COMPREADCLAUSE = 0x0004;
    private const int GCS_COMPSTR = 0x0008;
    private const int GCS_COMPATTR = 0x0010;
    private const int GCS_COMPCLAUSE = 0x0020;
    private const int GCS_CURSORPOS = 0x0080;
    private const int GCS_DELTASTART = 0x0100;
    private const int GCS_RESULTREADSTR = 0x0200;
    private const int GCS_RESULTREADCLAUSE = 0x0400;
    private const int GCS_RESULTSTR = 0x0800;
    private const int GCS_RESULTCLAUSE = 0x1000;

    private const int IMM_ERROR_NODATA = -1;
    private const int IMM_ERROR_GENERAL = -2;

    // ---- Contexts ------------------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "ImmGetContext")]
    private static IntPtr ImmGetContext(IntPtr hwnd) => Window(hwnd) is null ? IntPtr.Zero : Win32Handles.AssociatedInputContext(hwnd);

    [UnmanagedCallersOnly(EntryPoint = "ImmReleaseContext")]
    private static int ImmReleaseContext(IntPtr hwnd, IntPtr himc) => 1;

    [UnmanagedCallersOnly(EntryPoint = "ImmAssociateContext")]
    private static IntPtr ImmAssociateContext(IntPtr hwnd, IntPtr himc) =>
        Window(hwnd) is null ? IntPtr.Zero : Win32Handles.AssociateInputContext(hwnd, himc);

    [UnmanagedCallersOnly(EntryPoint = "ImmAssociateContextEx")]
    private static int ImmAssociateContextEx(IntPtr hwnd, IntPtr himc, uint flags)
    {
        if (Window(hwnd) is null)
        {
            return 0;
        }

        const uint IACE_DEFAULT = 0x10;
        if ((flags & IACE_DEFAULT) != 0)
        {
            Win32Handles.RestoreInputContext(hwnd);
        }
        else
        {
            Win32Handles.AssociateInputContext(hwnd, himc);
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "ImmCreateContext")]
    private static IntPtr ImmCreateContext() => Win32Handles.CreateInputContext().Handle;

    [UnmanagedCallersOnly(EntryPoint = "ImmDestroyContext")]
    private static int ImmDestroyContext(IntPtr himc) => Win32Handles.DestroyInputContext(himc) ? 1 : 0;

    // The window a context belongs to: its own window, or the window it is associated with.
    private static Win32Window? WindowOf(Win32InputContext context)
    {
        if (context.Window != IntPtr.Zero)
        {
            return Window(context.Window);
        }

        foreach (Win32Window window in Win32Handles.Windows)
        {
            if (Win32Handles.AssociatedInputContext(window.Handle) == context.Handle)
            {
                return window;
            }
        }

        return null;
    }

    // ---- Composition strings -------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "ImmGetCompositionStringW")]
    private static int ImmGetCompositionStringW(IntPtr himc, int index, byte* buffer, int length)
    {
        try
        {
            return CompositionString(himc, index, buffer, length, unicode: true);
        }
        catch (Exception e)
        {
            Failed(e);
            return IMM_ERROR_GENERAL;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "ImmGetCompositionStringA")]
    private static int ImmGetCompositionStringA(IntPtr himc, int index, byte* buffer, int length)
    {
        try
        {
            return CompositionString(himc, index, buffer, length, unicode: false);
        }
        catch (Exception e)
        {
            Failed(e);
            return IMM_ERROR_GENERAL;
        }
    }

    /// <summary>
    /// <c>ImmGetCompositionString</c>: the composition (or result) string, its attributes (one byte per character:
    /// ATTR_INPUT, ATTR_TARGET_CONVERTED, ATTR_CONVERTED), its clauses (DWORD offsets), or the caret (returned). With
    /// no buffer (or length 0) the size in bytes; else the bytes copied. Strings are UTF-16 (W) or UTF-8 (A, and the
    /// undecorated name of CharSet.Auto declarations, which the runtime binds to A's semantics here).
    /// </summary>
    internal static int CompositionString(IntPtr himc, int index, byte* buffer, int length, bool unicode)
    {
        if (Win32Handles.InputContextFromHandle(himc) is not { } context)
        {
            return IMM_ERROR_GENERAL;
        }

        bool result = index is GCS_RESULTSTR or GCS_RESULTREADSTR or GCS_RESULTCLAUSE or GCS_RESULTREADCLAUSE;
        string text = result ? context.Result : context.Composition;
        switch (index)
        {
            case GCS_CURSORPOS:
                return context.CursorPosition;

            case GCS_DELTASTART:
                return 0;

            case GCS_COMPSTR:
            case GCS_COMPREADSTR:
            case GCS_RESULTSTR:
            case GCS_RESULTREADSTR:
            {
                byte[] bytes = unicode ? Encoding.Unicode.GetBytes(text) : Encoding.UTF8.GetBytes(text);
                return Copy(bytes, buffer, length);
            }

            case GCS_COMPATTR:
            case GCS_COMPREADATTR:
            {
                var attributes = new byte[text.Length];
                foreach ((int start, int count, byte attribute) in context.Clauses)
                {
                    for (int i = start; i < start + count && i < attributes.Length; i++)
                    {
                        attributes[i] = attribute;
                    }
                }

                return Copy(attributes, buffer, length);
            }

            case GCS_COMPCLAUSE:
            case GCS_COMPREADCLAUSE:
            case GCS_RESULTCLAUSE:
            case GCS_RESULTREADCLAUSE:
            {
                if (text.Length == 0)
                {
                    return 0;
                }

                // DWORD offsets: 0, the end of each clause (the last is the text's length).
                var offsets = new System.Collections.Generic.List<int> { 0 };
                if (!result)
                {
                    foreach ((int start, int count, _) in context.Clauses)
                    {
                        if (start + count > offsets[^1] && start + count < text.Length)
                        {
                            offsets.Add(start + count);
                        }
                    }
                }

                offsets.Add(text.Length);
                var bytes = new byte[offsets.Count * 4];
                for (int i = 0; i < offsets.Count; i++)
                {
                    BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), offsets[i]);
                }

                return Copy(bytes, buffer, length);
            }

            default:
                return IMM_ERROR_NODATA;
        }
    }

    private static int Copy(byte[] bytes, byte* buffer, int length)
    {
        if (buffer is null || length <= 0)
        {
            return bytes.Length;
        }

        int n = Math.Min(bytes.Length, length);
        bytes.AsSpan(0, n).CopyTo(new Span<byte>(buffer, n));
        return n;
    }

    // ---- Windows of the input method -----------------------------------------------------------------------------

    private const int CFS_DEFAULT = 0x0000;
    private const int CFS_RECT = 0x0001;
    private const int CFS_POINT = 0x0002;
    private const int CFS_FORCE_POSITION = 0x0020;
    private const int CFS_CANDIDATEPOS = 0x0040;
    private const int CFS_EXCLUDE = 0x0080;

    /// <summary>
    /// <c>ImmSetCompositionWindow(HIMC, COMPOSITIONFORM*)</c>: the composition's position in the window's client area
    /// becomes the platform's text input area (the input method shows its preedit and candidates there), a line of the
    /// composition font's height (<c>ImmSetCompositionFont</c>; else 1.25 x 16 logical pixels) at the point (CFS_POINT,
    /// CFS_FORCE_POSITION) or the rectangle (CFS_RECT).
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "ImmSetCompositionWindow")]
    private static int ImmSetCompositionWindow(IntPtr himc, int* form)
    {
        try
        {
            if (form is null || Win32Handles.InputContextFromHandle(himc) is not { } context)
            {
                return 0;
            }

            // COMPOSITIONFORM { DWORD dwStyle; POINT ptCurrentPos; RECT rcArea; }
            int style = form[0];
            POINT point = *(POINT*)(form + 1);
            RECT area = *(RECT*)(form + 3);
            Win32Window? window = WindowOf(context);
            int height = LineHeight(context, window);
            PixelRect? rect = null;
            if ((style & (CFS_POINT | CFS_FORCE_POSITION)) != 0)
            {
                rect = new PixelRect(point.X, point.Y, 1, height);
            }
            else if ((style & CFS_RECT) != 0)
            {
                // The composition starts at the point and wraps in the rectangle.
                rect = area.Right > area.Left && area.Bottom > area.Top
                    ? new PixelRect(point.X, point.Y, Math.Max(1, area.Right - point.X), Math.Max(height, area.Bottom - point.Y))
                    : new PixelRect(point.X, point.Y, 1, height);
            }

            if (rect is { } r)
            {
                context.CompositionArea = r;
                window?.SetTextInputArea(r, 0);
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>ImmSetCandidateWindow(HIMC, CANDIDATEFORM*)</c>: CFS_CANDIDATEPOS puts the candidate window's top left at the
    /// point (the text input area ends there), CFS_EXCLUDE keeps it off the rectangle (the area is the rectangle).
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "ImmSetCandidateWindow")]
    private static int ImmSetCandidateWindow(IntPtr himc, int* form)
    {
        try
        {
            if (form is null || Win32Handles.InputContextFromHandle(himc) is not { } context)
            {
                return 0;
            }

            // CANDIDATEFORM { DWORD dwIndex; DWORD dwStyle; POINT ptCurrentPos; RECT rcArea; }
            int style = form[1];
            POINT point = *(POINT*)(form + 2);
            RECT area = *(RECT*)(form + 4);
            Win32Window? window = WindowOf(context);
            int height = LineHeight(context, window);
            PixelRect? rect = style switch
            {
                CFS_CANDIDATEPOS => new PixelRect(point.X, point.Y - height, 1, height),
                CFS_EXCLUDE when area.Bottom > area.Top => new PixelRect(area.Left, area.Top, Math.Max(1, area.Right - area.Left), area.Bottom - area.Top),
                CFS_EXCLUDE => new PixelRect(point.X, point.Y - height, 1, height),
                _ => null,
            };
            if (rect is { } r)
            {
                window?.SetTextInputArea(r, 0);
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private static int LineHeight(Win32InputContext context, Win32Window? window) =>
        context.FontHeight > 0 ? context.FontHeight : (int)Math.Round(20 * (window?.Scale ?? 1.0));

    // ImmSetCompositionFont(HIMC, LOGFONT*): lfHeight (the first field; negative: the character height).
    [UnmanagedCallersOnly(EntryPoint = "ImmSetCompositionFontW")]
    private static int ImmSetCompositionFontW(IntPtr himc, int* font) => SetFont(himc, font);

    [UnmanagedCallersOnly(EntryPoint = "ImmSetCompositionFontA")]
    private static int ImmSetCompositionFontA(IntPtr himc, int* font) => SetFont(himc, font);

    private static int SetFont(IntPtr himc, int* font)
    {
        if (font is null || Win32Handles.InputContextFromHandle(himc) is not { } context)
        {
            return 0;
        }

        int height = Math.Abs(font[0]);
        context.FontHeight = height == 0 ? 0 : (int)Math.Round(height * 1.25);
        return 1;
    }

    // ---- State ---------------------------------------------------------------------------------------------------

    private const int NI_COMPOSITIONSTR = 0x0015;
    private const int CPS_COMPLETE = 0x0001;
    private const int CPS_CONVERT = 0x0002;
    private const int CPS_REVERT = 0x0003;
    private const int CPS_CANCEL = 0x0004;

    /// <summary>
    /// <c>ImmNotifyIME</c>: NI_COMPOSITIONSTR with CPS_COMPLETE commits the composition, CPS_CANCEL (and CPS_REVERT)
    /// removes it (the platform's input method forgets it); the other actions succeed without effect.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "ImmNotifyIME")]
    private static int ImmNotifyIME(IntPtr himc, int action, int index, int value)
    {
        try
        {
            if (Win32Handles.InputContextFromHandle(himc) is not { } context)
            {
                return 0;
            }

            if (action == NI_COMPOSITIONSTR && index is CPS_COMPLETE or CPS_CANCEL or CPS_REVERT)
            {
                if (!context.IsComposing)
                {
                    return 1;
                }

                return WindowOf(context)?.EndComposition(complete: index == CPS_COMPLETE) == true ? 1 : 0;
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "ImmGetOpenStatus")]
    private static int ImmGetOpenStatus(IntPtr himc) =>
        Win32Handles.InputContextFromHandle(himc) is { } context && (context.IsOpen || context.IsComposing) ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "ImmSetOpenStatus")]
    private static int ImmSetOpenStatus(IntPtr himc, int open)
    {
        if (Win32Handles.InputContextFromHandle(himc) is not { } context)
        {
            return 0;
        }

        context.IsOpen = open != 0;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "ImmGetConversionStatus")]
    private static int ImmGetConversionStatus(IntPtr himc, int* conversion, int* sentence)
    {
        if (Win32Handles.InputContextFromHandle(himc) is not { } context)
        {
            return 0;
        }

        if (conversion is not null)
        {
            *conversion = context.ConversionStatus.Conversion;
        }

        if (sentence is not null)
        {
            *sentence = context.ConversionStatus.Sentence;
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "ImmSetConversionStatus")]
    private static int ImmSetConversionStatus(IntPtr himc, int conversion, int sentence)
    {
        if (Win32Handles.InputContextFromHandle(himc) is not { } context)
        {
            return 0;
        }

        context.ConversionStatus = (conversion, sentence);
        return 1;
    }

    // ---- msctf ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>TF_CreateThreadMgr</c>/<c>TF_GetThreadMgr</c>: no Text Services Framework (its COM objects do not exist
    /// outside Windows): the out pointer is null and the result E_NOTIMPL, so applications take their IMM32 path.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "TF_CreateThreadMgr")]
    private static int TF_CreateThreadMgr(IntPtr* manager)
    {
        if (manager is not null)
        {
            *manager = IntPtr.Zero;
        }

        return unchecked((int)0x80004001);
    }

    [UnmanagedCallersOnly(EntryPoint = "TF_GetThreadMgr")]
    private static int TF_GetThreadMgr(IntPtr* manager)
    {
        if (manager is not null)
        {
            *manager = IntPtr.Zero;
        }

        return unchecked((int)0x80004001);
    }
}
