// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

// WpfNt.Accessibility compiles this file too (its NSAccessibility bridge), in its own namespace so that an assembly
// seeing the internals of both (the tests) has no duplicate types.
#if WPFNT_ACCESSIBILITY
namespace WpfNt.Accessibility.MacOS.Native;
#else
namespace WpfNt.Platform.MacOS.Native;
#endif

/// <summary>Foundation's <c>NSPoint</c> (<c>CGPoint</c>, 64-bit).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NSPoint
{
    public double X;
    public double Y;

    public NSPoint(double x, double y)
    {
        X = x;
        Y = y;
    }
}

/// <summary>Foundation's <c>NSSize</c> (<c>CGSize</c>, 64-bit).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NSSize
{
    public double Width;
    public double Height;

    public NSSize(double width, double height)
    {
        Width = width;
        Height = height;
    }
}

/// <summary>Foundation's <c>NSRect</c> (<c>CGRect</c>, 64-bit): origin at the bottom left in Cocoa coordinates.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NSRect
{
    public NSPoint Origin;
    public NSSize Size;

    public NSRect(double x, double y, double width, double height)
    {
        Origin = new NSPoint(x, y);
        Size = new NSSize(width, height);
    }

    public readonly double X => Origin.X;

    public readonly double Y => Origin.Y;

    public readonly double Width => Size.Width;

    public readonly double Height => Size.Height;

    public readonly bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;

    public override readonly string ToString() => FormattableString.Invariant($"{{{X},{Y} {Width}x{Height}}}");
}

/// <summary>Foundation's <c>NSRange</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NSRange
{
    /// <summary>Foundation's <c>NSNotFound</c>.</summary>
    public const long NotFound = long.MaxValue;

    public nint Location;
    public nint Length;

    public NSRange(long location, long length)
    {
        Location = (nint)location;
        Length = (nint)length;
    }

    public static NSRange Empty => new(NotFound, 0);
}

/// <summary>
/// The Objective-C runtime and the Cocoa frameworks the macOS backend calls: classes and selectors,
/// <c>objc_msgSend</c> through function pointers with exact signatures (struct returns through
/// <c>objc_msgSend_stret</c> on x64), classes defined at run time (<c>objc_allocateClassPair</c>,
/// <c>class_addMethod</c> with <c>UnmanagedCallersOnly</c> methods), Foundation values (strings, numbers, arrays,
/// data) and the CoreFoundation, CoreGraphics and AppKit C functions. Loaded at run time with <c>NativeLibrary</c>,
/// so the assembly loads (and is not selected) on other operating systems.
/// </summary>
#pragma warning disable IDE1006 // the native functions keep their C names
internal static unsafe class ObjC
{
    private const string Frameworks = "/System/Library/Frameworks/";

    private static readonly System.Threading.Lock s_lock = new();
    private static readonly ConcurrentDictionary<string, nint> s_selectors = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, nint> s_classes = new(StringComparer.Ordinal);
    private static bool s_loaded;
    private static string? s_error;

    private static nint s_msgSend;
    private static nint s_msgSendStret;
    private static nint s_msgSendSuper;
    private static nint s_msgSendSuperStret;

    internal static delegate* unmanaged<byte*, nint> objc_getClass;
    internal static delegate* unmanaged<byte*, nint> objc_getProtocol;
    internal static delegate* unmanaged<byte*, nint> sel_registerName;
    internal static delegate* unmanaged<nint, byte*> sel_getName;
    internal static delegate* unmanaged<nint, byte*, nuint, nint> objc_allocateClassPair;
    internal static delegate* unmanaged<nint, void> objc_registerClassPair;
    internal static delegate* unmanaged<nint, nint, nint, byte*, byte> class_addMethod;
    internal static delegate* unmanaged<nint, nint, byte> class_addProtocol;
    internal static delegate* unmanaged<nint, nint> object_getClass;
    internal static delegate* unmanaged<nint> objc_autoreleasePoolPush;
    internal static delegate* unmanaged<nint, void> objc_autoreleasePoolPop;
    internal static delegate* unmanaged<nint, nint> objc_retain;
    internal static delegate* unmanaged<nint, void> objc_release;
    internal static delegate* unmanaged<nint, nint> objc_autorelease;

    // CoreFoundation.
    internal static delegate* unmanaged<nint, void> CFRelease;
    internal static delegate* unmanaged<nint, nint> CFRetain;

    // CoreGraphics.
    internal static delegate* unmanaged<nint, nint> CGColorSpaceCreateWithName;
    internal static delegate* unmanaged<nint, void> CGColorSpaceRelease;
    internal static delegate* unmanaged<nint, void*, nuint, delegate* unmanaged<nint, void*, nuint, void>, nint> CGDataProviderCreateWithData;
    internal static delegate* unmanaged<nint, void> CGDataProviderRelease;
    internal static delegate* unmanaged<nuint, nuint, nuint, nuint, nuint, nint, uint, nint, double*, byte, int, nint> CGImageCreate;
    internal static delegate* unmanaged<nint, void> CGImageRelease;
    internal static delegate* unmanaged<double, double, double, double, nint> CGColorCreateSRGB;
    internal static delegate* unmanaged<nint, void> CGColorRelease;
    internal static delegate* unmanaged<int, int, nint> CGEventSourceCreate;
    internal static delegate* unmanaged<int, int> CGEventSourceButtonState;
    internal static delegate* unmanaged<int, ushort, byte> CGEventSourceKeyState;

    // AppKit.
    internal static delegate* unmanaged<nint, nint, void> NSAccessibilityPostNotification;
    internal static delegate* unmanaged<nint, nint, nint, void> NSAccessibilityPostNotificationWithUserInfo;
    internal static delegate* unmanaged<void> NSBeep;

    /// <summary>Gets Foundation's <c>NSDefaultRunLoopMode</c>.</summary>
    internal static nint DefaultRunLoopMode;

    /// <summary>Gets AppKit's <c>NSEventTrackingRunLoopMode</c>.</summary>
    internal static nint EventTrackingRunLoopMode;

    /// <summary>Gets the sRGB color space (kept for the process).</summary>
    internal static nint SrgbColorSpace;

    /// <summary>Gets the Objective-C <c>BOOL</c> type encoding: <c>B</c> (bool) on arm64, <c>c</c> (signed char) on x64.</summary>
    internal static char BoolEncoding { get; } = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? 'c' : 'B';

    /// <summary>Loads the runtime and the frameworks once; returns why they are not available, or null.</summary>
    internal static string? EnsureLoaded()
    {
        lock (s_lock)
        {
            if (!s_loaded)
            {
                s_loaded = true;
                s_error = Load();
            }

            return s_error;
        }
    }

    private static string? Load()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return "WPF NT: the macOS platform runs on macOS.";
        }

        if (!NativeLibrary.TryLoad("/usr/lib/libobjc.A.dylib", out nint objc)
            || !NativeLibrary.TryLoad(Frameworks + "Foundation.framework/Foundation", out nint foundation)
            || !NativeLibrary.TryLoad(Frameworks + "AppKit.framework/AppKit", out nint appKit)
            || !NativeLibrary.TryLoad(Frameworks + "QuartzCore.framework/QuartzCore", out _)
            || !NativeLibrary.TryLoad(Frameworks + "CoreGraphics.framework/CoreGraphics", out nint coreGraphics)
            || !NativeLibrary.TryLoad(Frameworks + "CoreFoundation.framework/CoreFoundation", out nint coreFoundation))
        {
            return "WPF NT: AppKit could not be loaded.";
        }

        try
        {
            s_msgSend = Get(objc, "objc_msgSend");
            s_msgSendSuper = Get(objc, "objc_msgSendSuper");
            bool x64 = RuntimeInformation.ProcessArchitecture == Architecture.X64;
            s_msgSendStret = x64 ? Get(objc, "objc_msgSend_stret") : s_msgSend;
            s_msgSendSuperStret = x64 ? Get(objc, "objc_msgSendSuper_stret") : s_msgSendSuper;
            objc_getClass = (delegate* unmanaged<byte*, nint>)Get(objc, "objc_getClass");
            objc_getProtocol = (delegate* unmanaged<byte*, nint>)Get(objc, "objc_getProtocol");
            sel_registerName = (delegate* unmanaged<byte*, nint>)Get(objc, "sel_registerName");
            sel_getName = (delegate* unmanaged<nint, byte*>)Get(objc, "sel_getName");
            objc_allocateClassPair = (delegate* unmanaged<nint, byte*, nuint, nint>)Get(objc, "objc_allocateClassPair");
            objc_registerClassPair = (delegate* unmanaged<nint, void>)Get(objc, "objc_registerClassPair");
            class_addMethod = (delegate* unmanaged<nint, nint, nint, byte*, byte>)Get(objc, "class_addMethod");
            class_addProtocol = (delegate* unmanaged<nint, nint, byte>)Get(objc, "class_addProtocol");
            object_getClass = (delegate* unmanaged<nint, nint>)Get(objc, "object_getClass");
            objc_autoreleasePoolPush = (delegate* unmanaged<nint>)Get(objc, "objc_autoreleasePoolPush");
            objc_autoreleasePoolPop = (delegate* unmanaged<nint, void>)Get(objc, "objc_autoreleasePoolPop");
            objc_retain = (delegate* unmanaged<nint, nint>)Get(objc, "objc_retain");
            objc_release = (delegate* unmanaged<nint, void>)Get(objc, "objc_release");
            objc_autorelease = (delegate* unmanaged<nint, nint>)Get(objc, "objc_autorelease");

            CFRelease = (delegate* unmanaged<nint, void>)Get(coreFoundation, "CFRelease");
            CFRetain = (delegate* unmanaged<nint, nint>)Get(coreFoundation, "CFRetain");

            CGColorSpaceCreateWithName = (delegate* unmanaged<nint, nint>)Get(coreGraphics, "CGColorSpaceCreateWithName");
            CGColorSpaceRelease = (delegate* unmanaged<nint, void>)Get(coreGraphics, "CGColorSpaceRelease");
            CGDataProviderCreateWithData = (delegate* unmanaged<nint, void*, nuint, delegate* unmanaged<nint, void*, nuint, void>, nint>)Get(coreGraphics, "CGDataProviderCreateWithData");
            CGDataProviderRelease = (delegate* unmanaged<nint, void>)Get(coreGraphics, "CGDataProviderRelease");
            CGImageCreate = (delegate* unmanaged<nuint, nuint, nuint, nuint, nuint, nint, uint, nint, double*, byte, int, nint>)Get(coreGraphics, "CGImageCreate");
            CGImageRelease = (delegate* unmanaged<nint, void>)Get(coreGraphics, "CGImageRelease");
            CGColorCreateSRGB = (delegate* unmanaged<double, double, double, double, nint>)Get(coreGraphics, "CGColorCreateSRGB");
            CGColorRelease = (delegate* unmanaged<nint, void>)Get(coreGraphics, "CGColorRelease");
            CGEventSourceButtonState = (delegate* unmanaged<int, int>)Get(coreGraphics, "CGEventSourceButtonState");
            CGEventSourceKeyState = (delegate* unmanaged<int, ushort, byte>)Get(coreGraphics, "CGEventSourceKeyState");

            NSAccessibilityPostNotification = (delegate* unmanaged<nint, nint, void>)Get(appKit, "NSAccessibilityPostNotification");
            NSAccessibilityPostNotificationWithUserInfo = (delegate* unmanaged<nint, nint, nint, void>)Get(appKit, "NSAccessibilityPostNotificationWithUserInfo");
            NSBeep = (delegate* unmanaged<void>)Get(appKit, "NSBeep");

            // Global constants are pointers to the objects.
            DefaultRunLoopMode = *(nint*)Get(foundation, "NSDefaultRunLoopMode");
            EventTrackingRunLoopMode = *(nint*)Get(appKit, "NSEventTrackingRunLoopMode");
            SrgbColorSpace = CGColorSpaceCreateWithName(*(nint*)Get(coreGraphics, "kCGColorSpaceSRGB"));
        }
        catch (EntryPointNotFoundException e)
        {
            return "WPF NT: AppKit is missing " + e.Message + ".";
        }

        return Class("NSApplication") == 0 ? "WPF NT: AppKit's NSApplication class was not found." : null;
    }

    private static nint Get(nint library, string name) =>
        NativeLibrary.TryGetExport(library, name, out nint address) ? address : throw new EntryPointNotFoundException(name);

    /// <summary>Gets a class by name (cached), or zero.</summary>
    internal static nint Class(string name)
    {
        if (s_classes.TryGetValue(name, out nint cls))
        {
            return cls;
        }

        fixed (byte* n = Utf8(name))
        {
            cls = objc_getClass(n);
        }

        if (cls != 0)
        {
            s_classes[name] = cls;
        }

        return cls;
    }

    /// <summary>Gets a selector by name (cached).</summary>
    internal static nint Sel(string name)
    {
        if (s_selectors.TryGetValue(name, out nint sel))
        {
            return sel;
        }

        fixed (byte* n = Utf8(name))
        {
            sel = sel_registerName(n);
        }

        s_selectors[name] = sel;
        return sel;
    }

    /// <summary>Gets the name of a selector.</summary>
    internal static string SelectorName(nint sel) => sel == 0 ? string.Empty : Marshal.PtrToStringUTF8((nint)sel_getName(sel)) ?? string.Empty;

    /// <summary>Gets a protocol by name, or zero.</summary>
    internal static nint Protocol(string name)
    {
        fixed (byte* n = Utf8(name))
        {
            return objc_getProtocol(n);
        }
    }

    /// <summary>
    /// Defines a class at run time (or returns it when the process already has it): <paramref name="methods"/> adds the
    /// methods with <see cref="AddMethod"/>; the protocols are declared.
    /// </summary>
    internal static nint DefineClass(string name, string superclass, Action<nint> methods, params string[] protocols)
    {
        nint existing = Class(name);
        if (existing != 0)
        {
            return existing;
        }

        nint cls;
        fixed (byte* n = Utf8(name))
        {
            cls = objc_allocateClassPair(Class(superclass), n, 0);
        }

        if (cls == 0)
        {
            throw new InvalidOperationException("WPF NT (macOS): cannot define the class " + name + ".");
        }

        methods(cls);
        foreach (string protocol in protocols)
        {
            nint p = Protocol(protocol);
            if (p != 0)
            {
                class_addProtocol(cls, p);
            }
        }

        objc_registerClassPair(cls);
        s_classes[name] = cls;
        return cls;
    }

    /// <summary>
    /// Adds a method implemented by an <c>UnmanagedCallersOnly</c> function. <paramref name="types"/> is the type
    /// encoding with <c>B</c> for <c>BOOL</c> (replaced by <c>c</c> on x64).
    /// </summary>
    internal static void AddMethod(nint cls, string selector, void* implementation, string types)
    {
        fixed (byte* t = Utf8(BoolEncoding == 'B' ? types : types.Replace('B', 'c')))
        {
            class_addMethod(cls, Sel(selector), (nint)implementation, t);
        }
    }

    internal static nint Retain(nint obj) => obj == 0 ? 0 : objc_retain(obj);

    internal static void Release(nint obj)
    {
        if (obj != 0)
        {
            objc_release(obj);
        }
    }

    internal static nint Autorelease(nint obj) => obj == 0 ? 0 : objc_autorelease(obj);

    internal static nint PoolPush() => objc_autoreleasePoolPush();

    internal static void PoolPop(nint pool) => objc_autoreleasePoolPop(pool);

    /// <summary>Creates an object (<c>[[cls alloc] init]</c>, retained).</summary>
    internal static nint New(string cls) => Send(Send(Class(cls), Sel("alloc")), Sel("init"));

    // Messages. Methods returning void are sent through the nint-returning signatures (the result is ignored).

    /// <summary>Gets <c>objc_msgSend</c>, for the signatures the helpers below do not have.</summary>
    internal static nint MsgSend => s_msgSend;

    internal static nint Send(nint obj, nint sel) => ((delegate* unmanaged<nint, nint, nint>)s_msgSend)(obj, sel);

    internal static nint Send(nint obj, nint sel, nint a) => ((delegate* unmanaged<nint, nint, nint, nint>)s_msgSend)(obj, sel, a);

    internal static nint Send(nint obj, nint sel, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, nint>)s_msgSend)(obj, sel, a, b);

    internal static nint Send(nint obj, nint sel, nint a, nint b, nint c) => ((delegate* unmanaged<nint, nint, nint, nint, nint, nint>)s_msgSend)(obj, sel, a, b, c);

    internal static nint Send(nint obj, nint sel, nint a, nint b, nint c, nint d) => ((delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)s_msgSend)(obj, sel, a, b, c, d);

    internal static nint Send(nint obj, string sel) => Send(obj, Sel(sel));

    internal static nint Send(nint obj, string sel, nint a) => Send(obj, Sel(sel), a);

    internal static nint Send(nint obj, string sel, nint a, nint b) => Send(obj, Sel(sel), a, b);

    internal static nint Send(nint obj, string sel, nint a, nint b, nint c) => Send(obj, Sel(sel), a, b, c);

    internal static nint Send(nint obj, string sel, nint a, nint b, nint c, nint d) => Send(obj, Sel(sel), a, b, c, d);

    internal static bool SendBool(nint obj, string sel) => ((delegate* unmanaged<nint, nint, byte>)s_msgSend)(obj, Sel(sel)) != 0;

    internal static bool SendBool(nint obj, string sel, nint a) => ((delegate* unmanaged<nint, nint, nint, byte>)s_msgSend)(obj, Sel(sel), a) != 0;

    internal static bool SendBool(nint obj, string sel, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, byte>)s_msgSend)(obj, Sel(sel), a, b) != 0;

    internal static nint SendFlag(nint obj, string sel, bool a) => ((delegate* unmanaged<nint, nint, byte, nint>)s_msgSend)(obj, Sel(sel), a ? (byte)1 : (byte)0);

    internal static nint SendFlag(nint obj, string sel, nint a, bool b) => ((delegate* unmanaged<nint, nint, nint, byte, nint>)s_msgSend)(obj, Sel(sel), a, b ? (byte)1 : (byte)0);

    internal static nint SendFlag(nint obj, string sel, nint a, nint b, bool c) => ((delegate* unmanaged<nint, nint, nint, nint, byte, nint>)s_msgSend)(obj, Sel(sel), a, b, c ? (byte)1 : (byte)0);

    internal static double SendDouble(nint obj, string sel) => ((delegate* unmanaged<nint, nint, double>)s_msgSend)(obj, Sel(sel));

    internal static float SendFloat(nint obj, string sel) => ((delegate* unmanaged<nint, nint, float>)s_msgSend)(obj, Sel(sel));

    internal static nint SendDouble(nint obj, string sel, double a) => ((delegate* unmanaged<nint, nint, double, nint>)s_msgSend)(obj, Sel(sel), a);

    internal static nint SendDouble(nint obj, string sel, double a, double b, double c, double d) => ((delegate* unmanaged<nint, nint, double, double, double, double, nint>)s_msgSend)(obj, Sel(sel), a, b, c, d);

    internal static NSRect SendRect(nint obj, string sel) => ((delegate* unmanaged<nint, nint, NSRect>)s_msgSendStret)(obj, Sel(sel));

    internal static NSRect SendRect(nint obj, string sel, NSRect a) => ((delegate* unmanaged<nint, nint, NSRect, NSRect>)s_msgSendStret)(obj, Sel(sel), a);

    internal static NSRect SendRect(nint obj, string sel, NSRect a, nint b) => ((delegate* unmanaged<nint, nint, NSRect, nint, NSRect>)s_msgSendStret)(obj, Sel(sel), a, b);

    internal static NSPoint SendPoint(nint obj, string sel) => ((delegate* unmanaged<nint, nint, NSPoint>)s_msgSend)(obj, Sel(sel));

    internal static NSPoint SendPoint(nint obj, string sel, NSPoint a, nint b) => ((delegate* unmanaged<nint, nint, NSPoint, nint, NSPoint>)s_msgSend)(obj, Sel(sel), a, b);

    internal static NSSize SendSize(nint obj, string sel) => ((delegate* unmanaged<nint, nint, NSSize>)s_msgSend)(obj, Sel(sel));

    internal static NSRange SendRange(nint obj, string sel) => ((delegate* unmanaged<nint, nint, NSRange>)s_msgSend)(obj, Sel(sel));

    internal static nint Send(nint obj, string sel, NSRect a) => ((delegate* unmanaged<nint, nint, NSRect, nint>)s_msgSend)(obj, Sel(sel), a);

    internal static nint Send(nint obj, string sel, NSRect a, bool b) => ((delegate* unmanaged<nint, nint, NSRect, byte, nint>)s_msgSend)(obj, Sel(sel), a, b ? (byte)1 : (byte)0);

    internal static nint Send(nint obj, string sel, NSRect a, nint b) => ((delegate* unmanaged<nint, nint, NSRect, nint, nint>)s_msgSend)(obj, Sel(sel), a, b);

    internal static nint Send(nint obj, string sel, NSRect a, nint b, nint c, nint d) => ((delegate* unmanaged<nint, nint, NSRect, nint, nint, nint, nint>)s_msgSend)(obj, Sel(sel), a, b, c, d);

    internal static nint Send(nint obj, string sel, NSRect a, nuint b, nuint c, bool d) => ((delegate* unmanaged<nint, nint, NSRect, nuint, nuint, byte, nint>)s_msgSend)(obj, Sel(sel), a, b, c, d ? (byte)1 : (byte)0);

    internal static nint Send(nint obj, string sel, nuint a, nint b, nint c, bool d) => ((delegate* unmanaged<nint, nint, nuint, nint, nint, byte, nint>)s_msgSend)(obj, Sel(sel), a, b, c, d ? (byte)1 : (byte)0);

    internal static nint Send(nint obj, string sel, NSPoint a) => ((delegate* unmanaged<nint, nint, NSPoint, nint>)s_msgSend)(obj, Sel(sel), a);

    internal static nint Send(nint obj, string sel, NSSize a) => ((delegate* unmanaged<nint, nint, NSSize, nint>)s_msgSend)(obj, Sel(sel), a);

    internal static nint Send(nint obj, string sel, NSRange a) => ((delegate* unmanaged<nint, nint, NSRange, nint>)s_msgSend)(obj, Sel(sel), a);

    internal static nint Send(nint obj, string sel, nint a, NSRange b) => ((delegate* unmanaged<nint, nint, nint, NSRange, nint>)s_msgSend)(obj, Sel(sel), a, b);

    /// <summary><c>+[NSEvent otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:]</c>.</summary>
    internal static nint OtherEvent(nuint type, NSPoint location, nuint flags, double timestamp, nint windowNumber, nint context, short subtype, nint data1, nint data2) =>
        ((delegate* unmanaged<nint, nint, nuint, NSPoint, nuint, double, nint, nint, short, nint, nint, nint>)s_msgSend)(
            Class("NSEvent"), Sel("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"), type, location, flags, timestamp, windowNumber, context, subtype, data1, data2);

    /// <summary>Sends a message to the superclass implementation (<c>objc_msgSendSuper</c>).</summary>
    internal static nint SendSuper(nint obj, nint cls, string sel)
    {
        var super = new ObjCSuper { Receiver = obj, SuperClass = Send(cls, Sel("superclass")) };
        return ((delegate* unmanaged<ObjCSuper*, nint, nint>)s_msgSendSuper)(&super, Sel(sel));
    }

    /// <summary>Sends a message with one argument to the superclass implementation.</summary>
    internal static nint SendSuper(nint obj, nint cls, string sel, nint a)
    {
        var super = new ObjCSuper { Receiver = obj, SuperClass = Send(cls, Sel("superclass")) };
        return ((delegate* unmanaged<ObjCSuper*, nint, nint, nint>)s_msgSendSuper)(&super, Sel(sel), a);
    }

    /// <summary>Sends a message with a <c>BOOL</c> argument to the superclass implementation.</summary>
    internal static nint SendSuperFlag(nint obj, nint cls, string sel, bool a)
    {
        var super = new ObjCSuper { Receiver = obj, SuperClass = Send(cls, Sel("superclass")) };
        return ((delegate* unmanaged<ObjCSuper*, nint, byte, nint>)s_msgSendSuper)(&super, Sel(sel), a ? (byte)1 : (byte)0);
    }

    /// <summary>Gets the superclass implementation's <c>BOOL</c> result.</summary>
    internal static bool SendSuperBool(nint obj, nint cls, string sel)
    {
        var super = new ObjCSuper { Receiver = obj, SuperClass = Send(cls, Sel("superclass")) };
        return ((delegate* unmanaged<ObjCSuper*, nint, byte>)s_msgSendSuper)(&super, Sel(sel)) != 0;
    }

    /// <summary>Gets the superclass implementation's rectangle result.</summary>
    internal static NSRect SendSuperRect(nint obj, nint cls, string sel)
    {
        var super = new ObjCSuper { Receiver = obj, SuperClass = Send(cls, Sel("superclass")) };
        return ((delegate* unmanaged<ObjCSuper*, nint, NSRect>)s_msgSendSuperStret)(&super, Sel(sel));
    }

    // Foundation values.

    /// <summary>An autoreleased <c>NSString</c>.</summary>
    internal static nint NSString(string value)
    {
        fixed (char* chars = value)
        {
            nint s = Send(Send(Class("NSString"), Sel("alloc")), Sel("initWithCharacters:length:"), (nint)chars, value.Length);
            return Autorelease(s);
        }
    }

    /// <summary>The managed string of an <c>NSString</c> (or of an <c>NSAttributedString</c>), or null.</summary>
    internal static string? ToManagedString(nint nsString)
    {
        if (nsString == 0)
        {
            return null;
        }

        if (SendBool(nsString, "isKindOfClass:", Class("NSAttributedString")))
        {
            nsString = Send(nsString, "string");
        }

        nint length = Send(nsString, "length");
        if (length <= 0)
        {
            return string.Empty;
        }

        char[] buffer = new char[length];
        fixed (char* b = buffer)
        {
            Send(nsString, "getCharacters:range:", (nint)b, new NSRange(0, length));
        }

        return new string(buffer);
    }

    /// <summary>An autoreleased <c>NSArray</c> of objects.</summary>
    internal static nint NSArray(ReadOnlySpan<nint> items)
    {
        fixed (nint* p = items)
        {
            return Send(Class("NSArray"), Sel("arrayWithObjects:count:"), (nint)p, items.Length);
        }
    }

    /// <summary>The objects of an <c>NSArray</c>.</summary>
    internal static List<nint> ArrayItems(nint array)
    {
        var items = new List<nint>();
        if (array == 0)
        {
            return items;
        }

        nint count = Send(array, "count");
        for (nint i = 0; i < count; i++)
        {
            items.Add(Send(array, "objectAtIndex:", i));
        }

        return items;
    }

    /// <summary>An autoreleased <c>NSData</c> with a copy of the bytes.</summary>
    internal static nint NSData(ReadOnlySpan<byte> bytes)
    {
        fixed (byte* p = bytes)
        {
            return Send(Class("NSData"), Sel("dataWithBytes:length:"), (nint)p, bytes.Length);
        }
    }

    /// <summary>The bytes of an <c>NSData</c>, or null.</summary>
    internal static byte[]? ToBytes(nint data)
    {
        if (data == 0)
        {
            return null;
        }

        nint length = Send(data, "length");
        nint bytes = Send(data, "bytes");
        return length <= 0 || bytes == 0 ? [] : new ReadOnlySpan<byte>((void*)bytes, (int)length).ToArray();
    }

    /// <summary>An autoreleased <c>NSNumber</c>.</summary>
    internal static nint NSNumber(double value) => SendDouble(Class("NSNumber"), "numberWithDouble:", value);

    /// <summary>An autoreleased <c>NSNumber</c> holding an integer.</summary>
    internal static nint NSNumber(long value) => Send(Class("NSNumber"), Sel("numberWithLongLong:"), (nint)value);

    /// <summary>An autoreleased <c>NSNumber</c> holding a boolean.</summary>
    internal static nint NSBool(bool value) => SendFlag(Class("NSNumber"), "numberWithBool:", value);

    /// <summary>An autoreleased <c>NSValue</c> holding a rectangle.</summary>
    internal static nint NSValue(NSRect rect) => Send(Class("NSValue"), "valueWithRect:", rect);

    private static byte[] Utf8(string value)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(value) + 1];
        Encoding.UTF8.GetBytes(value, 0, value.Length, bytes, 0);
        return bytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjCSuper
    {
        public nint Receiver;
        public nint SuperClass;
    }
}
