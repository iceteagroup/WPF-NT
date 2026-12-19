// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>
    /// Windows version checks (upstream calls PresentationNative, which WPF NT does not ship). On Windows the version
    /// comes from the runtime; on other platforms WPF NT behaves as the latest Windows, so every version-gated feature is
    /// on. Compiled into each assembly that compiles Shared/System/Windows/Interop/OSVersionHelper.cs.
    /// </summary>
    internal static class OSVersion
    {
        internal static bool IsWindows10RS5OrGreater() => AtLeast(10, 0, 17763);

        internal static bool IsWindows10RS4OrGreater() => AtLeast(10, 0, 17134);

        internal static bool IsWindows10RS3OrGreater() => AtLeast(10, 0, 16299);

        internal static bool IsWindows10RS2OrGreater() => AtLeast(10, 0, 15063);

        internal static bool IsWindows10RS1OrGreater() => AtLeast(10, 0, 14393);

        internal static bool IsWindows10TH2OrGreater() => AtLeast(10, 0, 10586);

        internal static bool IsWindows10TH1OrGreater() => AtLeast(10, 0, 10240);

        internal static bool IsWindows10OrGreater() => AtLeast(10, 0, 0);

        internal static bool IsWindows8Point1OrGreater() => AtLeast(6, 3, 0);

        internal static bool IsWindows8OrGreater() => AtLeast(6, 2, 0);

        internal static bool IsWindows7SP1OrGreater() => AtLeast(6, 1, 7601);

        internal static bool IsWindows7OrGreater() => AtLeast(6, 1, 0);

        internal static bool IsWindowsVistaSP2OrGreater() => AtLeast(6, 0, 6002);

        internal static bool IsWindowsVistaSP1OrGreater() => AtLeast(6, 0, 6001);

        internal static bool IsWindowsVistaOrGreater() => AtLeast(6, 0, 0);

        internal static bool IsWindowsXPSP3OrGreater() => AtLeast(5, 1, 0);

        internal static bool IsWindowsXPSP2OrGreater() => AtLeast(5, 1, 0);

        internal static bool IsWindowsXPSP1OrGreater() => AtLeast(5, 1, 0);

        internal static bool IsWindowsXPOrGreater() => AtLeast(5, 1, 0);

        internal static bool IsWindowsServer() => false;

        private static bool AtLeast(int major, int minor, int build) =>
            !OperatingSystem.IsWindows() || OperatingSystem.IsWindowsVersionAtLeast(major, minor, build);
    }
}
