// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform.MacOS.Native;

#pragma warning disable IDE1006 // the constants keep their SDK names

/// <summary>AppKit's constants the backend uses (values from the macOS SDK headers).</summary>
internal static class AppKit
{
    // NSEventType.
    internal const nuint NSEventTypeLeftMouseDown = 1;
    internal const nuint NSEventTypeLeftMouseUp = 2;
    internal const nuint NSEventTypeRightMouseDown = 3;
    internal const nuint NSEventTypeRightMouseUp = 4;
    internal const nuint NSEventTypeMouseMoved = 5;
    internal const nuint NSEventTypeLeftMouseDragged = 6;
    internal const nuint NSEventTypeRightMouseDragged = 7;
    internal const nuint NSEventTypeMouseEntered = 8;
    internal const nuint NSEventTypeMouseExited = 9;
    internal const nuint NSEventTypeKeyDown = 10;
    internal const nuint NSEventTypeKeyUp = 11;
    internal const nuint NSEventTypeFlagsChanged = 12;
    internal const nuint NSEventTypeApplicationDefined = 15;
    internal const nuint NSEventTypeScrollWheel = 22;
    internal const nuint NSEventTypeOtherMouseDown = 25;
    internal const nuint NSEventTypeOtherMouseUp = 26;
    internal const nuint NSEventTypeOtherMouseDragged = 27;

    /// <summary><c>NSEventMaskAny</c>.</summary>
    internal const ulong NSEventMaskAny = ulong.MaxValue;

    // NSEventModifierFlags.
    internal const nuint NSEventModifierFlagCapsLock = 1 << 16;
    internal const nuint NSEventModifierFlagShift = 1 << 17;
    internal const nuint NSEventModifierFlagControl = 1 << 18;
    internal const nuint NSEventModifierFlagOption = 1 << 19;
    internal const nuint NSEventModifierFlagCommand = 1 << 20;
    internal const nuint NSEventModifierFlagNumericPad = 1 << 21;
    internal const nuint NSEventModifierFlagFunction = 1 << 23;

    // Device-dependent modifier bits (IOKit's NX_DEVICE*KEYMASK), the left and right keys.
    internal const nuint NX_DEVICELCTLKEYMASK = 0x00000001;
    internal const nuint NX_DEVICELSHIFTKEYMASK = 0x00000002;
    internal const nuint NX_DEVICERSHIFTKEYMASK = 0x00000004;
    internal const nuint NX_DEVICELCMDKEYMASK = 0x00000008;
    internal const nuint NX_DEVICERCMDKEYMASK = 0x00000010;
    internal const nuint NX_DEVICELALTKEYMASK = 0x00000020;
    internal const nuint NX_DEVICERALTKEYMASK = 0x00000040;
    internal const nuint NX_DEVICERCTLKEYMASK = 0x00002000;

    // NSWindowStyleMask.
    internal const nuint NSWindowStyleMaskBorderless = 0;
    internal const nuint NSWindowStyleMaskTitled = 1 << 0;
    internal const nuint NSWindowStyleMaskClosable = 1 << 1;
    internal const nuint NSWindowStyleMaskMiniaturizable = 1 << 2;
    internal const nuint NSWindowStyleMaskResizable = 1 << 3;
    internal const nuint NSWindowStyleMaskUtilityWindow = 1 << 4;
    internal const nuint NSWindowStyleMaskNonactivatingPanel = 1 << 7;
    internal const nuint NSWindowStyleMaskFullScreen = 1 << 14;

    /// <summary><c>NSBackingStoreBuffered</c>.</summary>
    internal const nuint NSBackingStoreBuffered = 2;

    // NSWindowLevel (CGWindowLevel keys).
    internal const nint NSNormalWindowLevel = 0;
    internal const nint NSFloatingWindowLevel = 3;
    internal const nint NSPopUpMenuWindowLevel = 101;

    // NSWindowCollectionBehavior.
    internal const nuint NSWindowCollectionBehaviorFullScreenPrimary = 1 << 7;
    internal const nuint NSWindowCollectionBehaviorFullScreenAuxiliary = 1 << 8;

    /// <summary><c>NSWindowAbove</c> (NSWindowOrderingMode).</summary>
    internal const nint NSWindowAbove = 1;

    // NSTrackingAreaOptions.
    internal const nuint NSTrackingMouseEnteredAndExited = 0x01;
    internal const nuint NSTrackingMouseMoved = 0x02;
    internal const nuint NSTrackingCursorUpdate = 0x04;
    internal const nuint NSTrackingActiveAlways = 0x80;
    internal const nuint NSTrackingInVisibleRect = 0x200;
    internal const nuint NSTrackingEnabledDuringMouseDrag = 0x400;

    // NSDragOperation.
    internal const nuint NSDragOperationNone = 0;
    internal const nuint NSDragOperationCopy = 1;
    internal const nuint NSDragOperationLink = 2;
    internal const nuint NSDragOperationGeneric = 4;
    internal const nuint NSDragOperationPrivate = 8;
    internal const nuint NSDragOperationMove = 16;
    internal const nuint NSDragOperationDelete = 32;

    /// <summary><c>NSApplicationActivationPolicyRegular</c>.</summary>
    internal const nint NSApplicationActivationPolicyRegular = 0;

    /// <summary><c>NSTerminateCancel</c> (NSApplicationTerminateReply).</summary>
    internal const nint NSTerminateCancel = 0;

    // CGBitmapInfo.
    internal const uint kCGImageAlphaPremultipliedFirst = 2;
    internal const uint kCGImageAlphaNoneSkipFirst = 6;
    internal const uint kCGBitmapByteOrder32Little = 2 << 12;

    /// <summary><c>kCGEventSourceStateCombinedSessionState</c>.</summary>
    internal const int kCGEventSourceStateCombinedSessionState = 0;

    /// <summary>The subtype of the application-defined event that wakes the dispatcher loop.</summary>
    internal const short WakeEventSubtype = 0x5750; // "WP"
}
