// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using MS.Internal.Interop;
using MS.Win32;
using WpfNt.Platform;

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>
    /// user32's system metrics and parameters (<c>GetSystemMetrics</c>, <c>SystemParametersInfo</c>): Win32 on
    /// Windows; elsewhere, values from the platform's <see cref="ISystemSettings"/> and screens, with Windows' defaults
    /// for the metrics that only make sense on Windows (WPF's themes are designed around them).
    /// </summary>
    /// <remarks>Compiled into each assembly that compiles <c>Shared/MS/Win32/UnsafeNativeMethodsCLR.cs</c>.</remarks>
    internal static partial class User32
    {
        /// <summary><c>GetKeyState</c>: Win32 on Windows, the platform layer's input state elsewhere.</summary>
        internal static short GetKeyState(int keyCode) =>
            global::WpfNt.Platform.Input.InputState.GetKeyState(keyCode);

        private static ISystemSettings Settings => global::WpfNt.Platform.PlatformServices.Current.SystemSettings;

#if !DRT && !UIAUTOMATIONTYPES
        internal static int GetSystemMetrics(SM nIndex) => SystemMetric(nIndex);

        private static int SystemMetric(SM index)
        {
            // On Windows (the native Windows backend, SDL there) the window frame is Windows' own: its caption and frame
            // metrics are the system's, at the DPI SystemParameters converts with (WindowChrome's default CaptionHeight
            // is SystemParameters.WindowCaptionHeight, SM_CYCAPTION).
            if (WindowsFrameMetric(index) is int windows)
            {
                return windows;
            }

            return global::WpfNt.Platform.Interop.Win32SystemMetrics.GetSystemMetric((int)index);
        }

        private static int s_noMetricsForDpi;

        /// <summary>
        /// On Windows outside Win32 mode, a caption or frame metric as <c>GetSystemMetricsForDpi</c> gives it at the DPI
        /// SystemParameters converts pixels with (96 times the primary screen's scale); null for the other metrics,
        /// other systems, or before Windows 10 1607.
        /// </summary>
        private static int? WindowsFrameMetric(SM index)
        {
            // Windows' own frames only: the headless platform keeps the fixed values on every system (tests).
            if (!OperatingSystem.IsWindows() || Volatile.Read(ref s_noMetricsForDpi) != 0
                || global::WpfNt.Platform.PlatformServices.Current.Name is not ("Windows" or "SDL"))
            {
                return null;
            }

            switch (index)
            {
                case SM.CYCAPTION:
                case SM.CYSMCAPTION:
                case SM.CXSIZE:
                case SM.CYSIZE:
                case SM.CXSMSIZE:
                case SM.CYSMSIZE:
                case SM.CXFRAME:
                case SM.CYFRAME:
                case SM.CXFIXEDFRAME:
                case SM.CYFIXEDFRAME:
                case SM.CXBORDER:
                case SM.CYBORDER:
                case SM.CXMENUSIZE:
                case SM.CYMENUSIZE:
                case SM.CYMENU:
                case SM.CXSMICON:
                case SM.CYSMICON:
                case SM.CXICON:
                case SM.CYICON:
                    break;
                default:
                    return null;
            }

            try
            {
                uint dpi = (uint)Math.Max(96, (int)Math.Round(96 * Primary.Scale));
                return Native.GetSystemMetricsForDpi(index, dpi);
            }
            catch (EntryPointNotFoundException)
            {
                Volatile.Write(ref s_noMetricsForDpi, 1);
                return null;
            }
        }
#endif

        internal static bool SystemParametersInfo(int nAction, int nParam, ref NativeMethods.RECT rc, int nUpdate)
        {

            if (nAction != NativeMethods.SPI_GETWORKAREA)
            {
                return false;
            }

            PixelRect work = global::WpfNt.Platform.Interop.Win32SystemMetrics.WorkArea;
            rc = new NativeMethods.RECT(work.X, work.Y, work.X + work.Width, work.Y + work.Height);
            return true;
        }

        internal static bool SystemParametersInfo(int nAction, int nParam, ref int value, int ignore)
        {

            int? result = global::WpfNt.Platform.Interop.Win32SystemMetrics.GetIntParameter(nAction);

            if (result is null)
            {
                return false;
            }

            value = result.Value;
            return true;
        }

        internal static bool SystemParametersInfo(int nAction, int nParam, ref bool value, int ignore)
        {

            bool? result = global::WpfNt.Platform.Interop.Win32SystemMetrics.GetBoolParameter(nAction);

            if (result is null)
            {
                return false;
            }

            value = result.Value;
            return true;
        }

        internal static bool SystemParametersInfo(int nAction, int nParam, ref NativeMethods.HIGHCONTRAST_I rc, int nUpdate)
        {

            if (nAction != NativeMethods.SPI_GETHIGHCONTRAST)
            {
                return false;
            }

            const int HCF_HIGHCONTRASTON = 0x1;
            rc.dwFlags = Settings.HighContrast ? HCF_HIGHCONTRASTON : 0;
            rc.lpszDefaultScheme = IntPtr.Zero;
            return true;
        }

        internal static bool SystemParametersInfo(int nAction, int nParam, NativeMethods.NONCLIENTMETRICS metrics, int nUpdate)
        {

            if (nAction != NativeMethods.SPI_GETNONCLIENTMETRICS)
            {
                return false;
            }

            ISystemSettings s = Settings;
            var sizes = global::WpfNt.Platform.Interop.Win32SystemMetrics.NonClientSizes;
            metrics.iBorderWidth = sizes.BorderWidth;
            metrics.iScrollWidth = sizes.ScrollWidth;
            metrics.iScrollHeight = sizes.ScrollHeight;
            metrics.iCaptionWidth = sizes.CaptionWidth;
            metrics.iCaptionHeight = sizes.CaptionHeight;
            metrics.iSmCaptionWidth = sizes.SmCaptionWidth;
            metrics.iSmCaptionHeight = sizes.SmCaptionHeight;
            metrics.iMenuWidth = sizes.MenuWidth;
            metrics.iMenuHeight = sizes.MenuHeight;
#if !DRT && !UIAUTOMATIONTYPES
            // On Windows: the system's caption buttons (iCaptionWidth/Height are SM_CXSIZE/SM_CYSIZE).
            if (WindowsFrameMetric(SM.CYSIZE) is int captionHeight)
            {
                metrics.iCaptionWidth = WindowsFrameMetric(SM.CXSIZE) ?? metrics.iCaptionWidth;
                metrics.iCaptionHeight = captionHeight;
                metrics.iSmCaptionWidth = WindowsFrameMetric(SM.CXSMSIZE) ?? metrics.iSmCaptionWidth;
                metrics.iSmCaptionHeight = WindowsFrameMetric(SM.CYSMSIZE) ?? metrics.iSmCaptionHeight;
                metrics.iMenuWidth = WindowsFrameMetric(SM.CXMENUSIZE) ?? metrics.iMenuWidth;
                metrics.iMenuHeight = WindowsFrameMetric(SM.CYMENUSIZE) ?? metrics.iMenuHeight;
            }
#endif
            metrics.lfCaptionFont = ToLogFont(s.CaptionFont);
            metrics.lfSmCaptionFont = ToLogFont(s.CaptionFont);
            metrics.lfMenuFont = ToLogFont(s.MenuFont);
            metrics.lfStatusFont = ToLogFont(s.StatusFont);
            metrics.lfMessageFont = ToLogFont(s.MessageFont);
            return true;
        }

#if !DRT && !UIAUTOMATIONTYPES
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> s_windowMessages = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Registers a window message name. Outside Win32 the message ids only need to be unique and stable per name:
        /// they are allocated in the Win32 range of registered messages (0xC000–0xFFFF).
        /// </summary>
        internal static WindowMessage RegisterWindowMessage(string msg) =>
            (WindowMessage)s_windowMessages.GetOrAdd(msg, _ => 0xC000 + s_windowMessages.Count);
#endif

        /// <summary>Whether the process is DPI aware: always outside Win32 (the platform layer handles scaling).</summary>
        internal static bool IsProcessDPIAware() => true || Native.IsProcessDPIAware();

        // Font heights are in pixels of the system DPI, which WPF divides out again (SystemFonts.ConvertFontHeight uses
        // SystemParameters.Dpi: 96 times the primary screen's scale outside Win32, FontCacheUtil.Dpi); see
        // Win32SystemMetrics.LogFontHeight.
        private static NativeMethods.LOGFONT ToLogFont(FontSetting font) => new()
        {
            lfHeight = global::WpfNt.Platform.Interop.Win32SystemMetrics.LogFontHeight(font),
            lfWeight = font.Weight,
            lfItalic = font.Italic ? (byte)1 : (byte)0,
            lfCharSet = 1, // DEFAULT_CHARSET
            lfQuality = 5, // CLEARTYPE_QUALITY
            lfFaceName = font.Family,
        };

        private static Screen Primary => global::WpfNt.Platform.PlatformServices.Current.Screens.All[0];

        private static partial class Native
        {
            [DllImport(ExternDll.User32, ExactSpelling = true)]
            internal static extern short GetKeyState(int keyCode);

#if !DRT && !UIAUTOMATIONTYPES
            [DllImport(ExternDll.User32)]
            internal static extern int GetSystemMetrics(SM nIndex);

            [DllImport(ExternDll.User32)]
            internal static extern int GetSystemMetricsForDpi(SM nIndex, uint dpi);

            [DllImport(ExternDll.User32, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern WindowMessage RegisterWindowMessage(string msg);
#endif

            [DllImport(ExternDll.User32, EntryPoint = "IsProcessDPIAware", CharSet = CharSet.Auto, SetLastError = true)]
            internal static extern bool IsProcessDPIAware();

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, ref NativeMethods.RECT rc, int nUpdate);

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, ref int value, int ignore);

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, ref bool value, int ignore);

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, ref NativeMethods.HIGHCONTRAST_I rc, int nUpdate);

            [DllImport(ExternDll.User32, SetLastError = true, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern bool SystemParametersInfo(int nAction, int nParam, [In, Out] NativeMethods.NONCLIENTMETRICS metrics, int nUpdate);
        }
    }
}
