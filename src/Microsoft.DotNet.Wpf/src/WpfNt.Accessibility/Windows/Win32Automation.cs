// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Interop;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Windowing;

namespace WpfNt.Accessibility.Windows;

/// <summary>
/// Windows: answers <c>WM_GETOBJECT</c> for platform windows (the SDL backend's) with WPF's UI Automation provider of
/// the window's root, as upstream's <c>HwndTarget</c> does: the root automation peer is connected to the window handle
/// (<c>HwndTarget.EnsureAutomationPeer</c>), wrapped in WPF's <c>ElementProxy</c> and returned through
/// <c>AutomationInteropProvider.ReturnRawElementProvider</c> (UIAutomationCore's <c>UiaReturnRawElementProvider</c>).
/// </summary>
internal static class Win32Automation
{
    private static MethodInfo? s_ensurePeer;
    private static MethodInfo? s_wrap;

    public static void Install() => PlatformAccessibility.Win32GetObject = GetObject;

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "PresentationCore is kept whole (eng/WPF-NT/WpfNt.Trimming.targets).")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "PresentationCore is kept whole (eng/WPF-NT/WpfNt.Trimming.targets).")]
    private static IntPtr GetObject(IPlatformWindowClient client, IntPtr hwnd, IntPtr wParam, IntPtr lParam)
    {
        if (client is not PresentationSource { IsDisposed: false, RootVisual: Visual root })
        {
            return IntPtr.Zero;
        }

        s_ensurePeer ??= typeof(HwndTarget).GetMethod("EnsureAutomationPeer", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Visual), typeof(IntPtr) }, null);
        s_wrap ??= typeof(HwndTarget).Assembly.GetType("MS.Internal.Automation.ElementProxy")?.GetMethod("StaticWrap", BindingFlags.NonPublic | BindingFlags.Static);
        if (s_ensurePeer is null || s_wrap is null)
        {
            return IntPtr.Zero;
        }

        if (s_ensurePeer.Invoke(null, new object[] { root, hwnd }) is not AutomationPeer peer)
        {
            return IntPtr.Zero;
        }

        if (s_wrap.Invoke(null, new object[] { peer, peer }) is not IRawElementProviderSimple provider)
        {
            return IntPtr.Zero;
        }

        return AutomationInteropProvider.ReturnRawElementProvider(hwnd, wParam, lParam, provider);
    }
}
