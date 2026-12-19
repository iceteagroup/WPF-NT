// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform;

/// <summary>
/// Desktop accessibility (docs/ACCESSIBILITY.md): desktop backends that have no accessibility of their own (SDL) call
/// <see cref="EnsureDesktopBridge"/> on the UI thread when they create their first window. It loads the
/// <c>WpfNt.Accessibility</c> assembly when the application ships it and starts its bridge: AT-SPI2 on Linux, the
/// window's UI Automation provider (<see cref="Win32GetObject"/>) on Windows.
/// </summary>
/// <remarks>
/// The bridge assembly references PresentationFramework (it reads WPF's automation peers), so backends reach it by
/// name. <c>WPFNT_ACCESSIBILITY=0</c> (or the <c>WpfNt.Accessibility</c> AppContext switch set to false) turns it off.
/// </remarks>
public static class PlatformAccessibility
{
    private const string AssemblyName = "WpfNt.Accessibility";
    private static int s_started;

    /// <summary>Gets the started desktop bridge, or null.</summary>
    public static IDisposable? DesktopBridge { get; private set; }

    /// <summary>
    /// Windows: answers <c>WM_GETOBJECT</c> for a platform window with WPF's UI Automation provider of its content, as
    /// <c>HwndTarget</c> does. Arguments: the window's client (the WPF presentation source), the window handle,
    /// <c>wParam</c> and <c>lParam</c>; returns the message result (0 when there is no provider). Set by the bridge;
    /// called on the window's UI thread.
    /// </summary>
    public static Func<IPlatformWindowClient, IntPtr, IntPtr, IntPtr, IntPtr>? Win32GetObject { get; set; }

    /// <summary>
    /// macOS: answers AppKit's accessibility questions about a platform window's content view (<c>NSView</c>) with
    /// NSAccessibility elements of WPF's automation peers (docs/ACCESSIBILITY.md). Set by the bridge; called on the main
    /// thread (the window's UI thread).
    /// </summary>
    public static IMacAccessibility? MacOS { get; set; }

    /// <summary>Gets whether desktop accessibility is turned off by the application or the environment.</summary>
    public static bool IsDisabled =>
        (AppContext.TryGetSwitch(AssemblyName, out bool enabled) && !enabled)
        || Environment.GetEnvironmentVariable("WPFNT_ACCESSIBILITY") is "0" or "false" or "off";

    /// <summary>
    /// Starts the desktop accessibility bridge once (UI thread). Does nothing when it is turned off or the
    /// application does not ship <c>WpfNt.Accessibility</c>; never throws.
    /// </summary>
    public static void EnsureDesktopBridge()
    {
        if (System.Threading.Interlocked.Exchange(ref s_started, 1) != 0 || IsDisabled)
        {
            return;
        }

        try
        {
            Type? type = FindBridgeType();
            if (type is not null && Activator.CreateInstance(type) is IDesktopAccessibilityBridgeFactory factory)
            {
                DesktopBridge = factory.Start();
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("WPF NT: the accessibility bridge did not start: " + e.Message);
        }
    }

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    private static Type? FindBridgeType()
    {
        Assembly assembly;
        try
        {
            assembly = Assembly.Load(new AssemblyName(AssemblyName));
        }
        catch (Exception e) when (e is System.IO.FileNotFoundException or System.IO.FileLoadException or BadImageFormatException)
        {
            return null;
        }

        return assembly.GetCustomAttributes<WpfNtAccessibilityBridgeAttribute>().FirstOrDefault()?.FactoryType;
    }
}

/// <summary>
/// The NSAccessibility side of a macOS platform window's content view (<see cref="PlatformAccessibility.MacOS"/>). The
/// arguments are the window's client (the WPF presentation source) and its content view; results are Objective-C
/// objects (autoreleased) or zero.
/// </summary>
public interface IMacAccessibility
{
    /// <summary><c>accessibilityChildren</c> of the view: an <c>NSArray</c> of the elements of the window's content.</summary>
    nint GetChildren(IPlatformWindowClient client, nint view);

    /// <summary><c>accessibilityHitTest:</c> at a point in Cocoa screen coordinates (points from the bottom left).</summary>
    nint HitTest(IPlatformWindowClient client, nint view, double x, double y);

    /// <summary><c>accessibilityFocusedUIElement</c>: the element with the keyboard focus, or the view.</summary>
    nint GetFocusedElement(IPlatformWindowClient client, nint view);
}

/// <summary>Starts a desktop accessibility bridge (implemented by <c>WpfNt.Accessibility</c>).</summary>
public interface IDesktopAccessibilityBridgeFactory
{
    /// <summary>Starts the bridge on the calling UI thread; returns it (dispose to stop), or null when there is none.</summary>
    IDisposable? Start();
}

/// <summary>Declares the <see cref="IDesktopAccessibilityBridgeFactory"/> of an accessibility bridge assembly.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class WpfNtAccessibilityBridgeAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="WpfNtAccessibilityBridgeAttribute"/> class.</summary>
    public WpfNtAccessibilityBridgeAttribute([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type factoryType) => FactoryType = factoryType;

    /// <summary>Gets the factory type; it needs a public parameterless constructor.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type FactoryType { get; }
}
