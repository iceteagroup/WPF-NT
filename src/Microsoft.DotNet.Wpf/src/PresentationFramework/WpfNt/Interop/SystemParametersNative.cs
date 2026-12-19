// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Windows.Media;
using MS.Win32;

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>
    /// The Win32 calls of <see cref="System.Windows.SystemParameters"/> that the user32 shims
    /// (<see cref="User32"/>) do not cover: kernel32's power status, uxtheme's theme name, DWM's composition and
    /// colorization, the desktop DC's DPI and the <c>Standard.NativeMethods.GetSystemMetrics</c> of the frame
    /// thicknesses. On Windows they are the Win32 calls, unchanged; elsewhere the platform layer's values
    /// (<see cref="global::WpfNt.Platform.ISystemSettings"/>, screens) or what Windows reports without those features.
    /// </summary>
    internal static class SystemParametersNative
    {
        private static bool OnWindows => OperatingSystem.IsWindows();

        /// <summary><c>GetSystemPowerStatus</c>; outside Windows only <c>ACLineStatus</c>, from <c>ISystemSettings.IsOnExternalPower</c>.</summary>
        internal static bool GetSystemPowerStatus(ref MS.Win32.NativeMethods.SYSTEM_POWER_STATUS status)
        {
            if (OnWindows)
            {
                return MS.Win32.UnsafeNativeMethods.GetSystemPowerStatus(ref status);
            }

            bool? external = null;
            try
            {
                external = global::WpfNt.Platform.PlatformServices.Current.SystemSettings.IsOnExternalPower;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A settings reader that fails reports what a desktop reports.
            }

            // Win32: 0 offline, 1 online, 255 unknown. Unknown is reported as online (a desktop): WPF's themes only
            // animate on external power (ButtonChrome), as they do on a Windows desktop.
            status.ACLineStatus = external == false ? (byte)0 : (byte)1;
            status.BatteryFlag = 128; // no system battery
            status.BatteryLifePercent = 255;
            status.BatteryLifeTime = -1;
            status.BatteryFullLifeTime = -1;
            return true;
        }

        /// <summary><c>DwmIsCompositionEnabled</c>: false outside Windows (there is no DWM glass).</summary>
        internal static bool DwmIsCompositionEnabled() => OnWindows && global::Standard.NativeMethods.DwmIsCompositionEnabled();

        /// <summary><c>IsThemeActive</c>: true outside Windows (WPF NT's themes are the visual-styles themes, see UxThemeWrapper).</summary>
        internal static bool IsThemeActive() => !OnWindows || global::Standard.NativeMethods.IsThemeActive();

        /// <summary>
        /// <c>GetCurrentThemeName</c>: outside Windows the theme UxThemeWrapper reports there (Aero2, NormalColor,
        /// NormalSize), as a theme file path the callers take the name of.
        /// </summary>
        internal static void GetCurrentThemeName(out string themeFileName, out string color, out string size)
        {
            if (OnWindows)
            {
                global::Standard.NativeMethods.GetCurrentThemeName(out themeFileName, out color, out size);
                return;
            }

            themeFileName = "Aero2.msstyles";
            color = "NormalColor";
            size = "NormalSize";
        }

        /// <summary><c>DwmGetColorizationColor</c>: outside Windows the accent color, opaque.</summary>
        internal static bool DwmGetColorizationColor(out uint colorization, out bool opaqueBlend)
        {
            if (OnWindows)
            {
                return global::Standard.NativeMethods.DwmGetColorizationColor(out colorization, out opaqueBlend);
            }

            Color accent = System.Windows.AccentColorHelper.SystemAccentColor;
            colorization = 0xFF000000u | ((uint)accent.R << 16) | ((uint)accent.G << 8) | accent.B;
            opaqueBlend = true;
            return true;
        }

        /// <summary><c>Standard.NativeMethods.GetSystemMetrics</c>: user32's on Windows, the platform's metrics elsewhere.</summary>
        internal static int GetSystemMetrics(global::Standard.SM index) =>
            OnWindows ? global::Standard.NativeMethods.GetSystemMetrics(index) : MS.Win32.UnsafeNativeMethods.GetSystemMetrics((MS.Internal.Interop.SM)(int)index);

        /// <summary>
        /// The horizontal DPI of the desktop DC (<c>GetDeviceCaps(GetDC(NULL), LOGPIXELSX)</c>), null outside Windows,
        /// where SystemParameters uses its system DPI (96 times the primary screen's scale) for both axes.
        /// </summary>
        internal static bool UseDesktopDC => OnWindows;
    }
}
