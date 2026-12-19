// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The Objective-C classes the backend defines at run time, with <c>UnmanagedCallersOnly</c> methods that route to the
/// managed objects: the application delegate, the window and panel subclasses (which windows may become key), the
/// window delegate, and the content view (mouse, keys, <c>NSTextInputClient</c>, drag destination and source, and the
/// accessibility entry points of WPF NT's NSAccessibility bridge). An exception in a callback is kept and rethrown by
/// the dispatcher loop (<see cref="MacPlatform.Guard"/>), as the Windows backend does for window procedures.
/// </summary>
internal static unsafe class MacClasses
{
    internal const string AppDelegateClass = "WpfNtApplicationDelegate";
    internal const string WindowClass = "WpfNtWindow";
    internal const string PanelClass = "WpfNtPanel";
    internal const string WindowDelegateClass = "WpfNtWindowDelegate";
    internal const string ViewClass = "WpfNtView";

    private static readonly System.Threading.Lock s_lock = new();
    private static bool s_defined;

    /// <summary>Gets the content view's class (defined at first use).</summary>
    internal static nint View { get; private set; }

    /// <summary>Defines the classes once.</summary>
    internal static void Ensure()
    {
        lock (s_lock)
        {
            if (s_defined)
            {
                return;
            }

            s_defined = true;
            DefineAppDelegate();
            DefineWindows();
            DefineWindowDelegate();
            DefineView();
        }
    }

    private static void DefineAppDelegate() => ObjC.DefineClass(AppDelegateClass, "NSObject", cls =>
    {
        ObjC.AddMethod(cls, "about:", (delegate* unmanaged<nint, nint, nint, void>)&About, "v@:@");
        ObjC.AddMethod(cls, "quit:", (delegate* unmanaged<nint, nint, nint, void>)&Quit, "v@:@");
        ObjC.AddMethod(cls, "settingsChanged:", (delegate* unmanaged<nint, nint, nint, void>)&SettingsChanged, "v@:@");
        ObjC.AddMethod(cls, "applicationShouldTerminate:", (delegate* unmanaged<nint, nint, nint, nint>)&ShouldTerminate, "Q@:@");
        ObjC.AddMethod(cls, "applicationDidBecomeActive:", (delegate* unmanaged<nint, nint, nint, void>)&DidBecomeActive, "v@:@");
        ObjC.AddMethod(cls, "applicationDidResignActive:", (delegate* unmanaged<nint, nint, nint, void>)&DidResignActive, "v@:@");
        ObjC.AddMethod(cls, "applicationDidChangeScreenParameters:", (delegate* unmanaged<nint, nint, nint, void>)&ScreensChanged, "v@:@");
    }, "NSApplicationDelegate");

    private static void DefineWindows()
    {
        ObjC.DefineClass(WindowClass, "NSWindow", cls =>
        {
            ObjC.AddMethod(cls, "canBecomeKeyWindow", (delegate* unmanaged<nint, nint, byte>)&CanBecomeKey, "B@:");
            ObjC.AddMethod(cls, "canBecomeMainWindow", (delegate* unmanaged<nint, nint, byte>)&CanBecomeMain, "B@:");
        });
        ObjC.DefineClass(PanelClass, "NSPanel", cls =>
        {
            ObjC.AddMethod(cls, "canBecomeKeyWindow", (delegate* unmanaged<nint, nint, byte>)&CanBecomeKey, "B@:");
            ObjC.AddMethod(cls, "canBecomeMainWindow", (delegate* unmanaged<nint, nint, byte>)&CanBecomeMain, "B@:");
        });
    }

    private static void DefineWindowDelegate() => ObjC.DefineClass(WindowDelegateClass, "NSObject", cls =>
    {
        ObjC.AddMethod(cls, "windowShouldClose:", (delegate* unmanaged<nint, nint, nint, byte>)&WindowShouldClose, "B@:@");
        foreach (string name in new[]
        {
            "windowWillClose:", "windowDidResize:", "windowDidMove:", "windowDidBecomeKey:", "windowDidResignKey:",
            "windowDidMiniaturize:", "windowDidDeminiaturize:", "windowDidEnterFullScreen:", "windowDidExitFullScreen:",
            "windowDidChangeBackingProperties:", "windowDidChangeScreen:", "windowDidChangeOcclusionState:",
            "windowDidEndLiveResize:",
        })
        {
            ObjC.AddMethod(cls, name, (delegate* unmanaged<nint, nint, nint, void>)&WindowNotification, "v@:@");
        }
    }, "NSWindowDelegate");

    private static void DefineView() => View = ObjC.DefineClass(ViewClass, "NSView", cls =>
    {
        foreach (string name in new[]
        {
            "mouseDown:", "mouseUp:", "rightMouseDown:", "rightMouseUp:", "otherMouseDown:", "otherMouseUp:",
            "mouseMoved:", "mouseDragged:", "rightMouseDragged:", "otherMouseDragged:", "mouseEntered:", "mouseExited:",
            "scrollWheel:", "magnifyWithEvent:", "keyDown:", "keyUp:", "flagsChanged:", "cursorUpdate:",
        })
        {
            ObjC.AddMethod(cls, name, (delegate* unmanaged<nint, nint, nint, void>)&ViewEvent, "v@:@");
        }

        ObjC.AddMethod(cls, "acceptsFirstResponder", (delegate* unmanaged<nint, nint, byte>)&Yes, "B@:");
        ObjC.AddMethod(cls, "acceptsFirstMouse:", (delegate* unmanaged<nint, nint, nint, byte>)&YesWithArgument, "B@:@");
        ObjC.AddMethod(cls, "isOpaque", (delegate* unmanaged<nint, nint, byte>)&IsOpaque, "B@:");

        // WindowChrome: the view, under a transparent title bar, gets the presses there; WPF's hit test decides what
        // drags the window (MacWindow.ChromePress). AppKit asks views in the title bar's area which part of them takes
        // clicks (the private _opaqueRectForWindowMoveWhenInTitlebar, the whole view here); a view that moves the
        // window would let the title bar drag it from anywhere.
        ObjC.AddMethod(cls, "mouseDownCanMoveWindow", (delegate* unmanaged<nint, nint, byte>)&No, "B@:");
        ObjC.AddMethod(cls, "_opaqueRectForWindowMoveWhenInTitlebar", (delegate* unmanaged<nint, nint, NSRect>)&Bounds, "{CGRect={CGPoint=dd}{CGSize=dd}}@:");

        // NSTextInputClient.
        ObjC.AddMethod(cls, "hasMarkedText", (delegate* unmanaged<nint, nint, byte>)&HasMarkedText, "B@:");
        ObjC.AddMethod(cls, "markedRange", (delegate* unmanaged<nint, nint, NSRange>)&MarkedRange, "{_NSRange=QQ}@:");
        ObjC.AddMethod(cls, "selectedRange", (delegate* unmanaged<nint, nint, NSRange>)&SelectedRange, "{_NSRange=QQ}@:");
        ObjC.AddMethod(cls, "setMarkedText:selectedRange:replacementRange:", (delegate* unmanaged<nint, nint, nint, NSRange, NSRange, void>)&SetMarkedText, "v@:@{_NSRange=QQ}{_NSRange=QQ}");
        ObjC.AddMethod(cls, "unmarkText", (delegate* unmanaged<nint, nint, void>)&UnmarkText, "v@:");
        ObjC.AddMethod(cls, "validAttributesForMarkedText", (delegate* unmanaged<nint, nint, nint>)&ValidAttributes, "@@:");
        ObjC.AddMethod(cls, "attributedSubstringForProposedRange:actualRange:", (delegate* unmanaged<nint, nint, NSRange, NSRange*, nint>)&AttributedSubstring, "@@:{_NSRange=QQ}^{_NSRange=QQ}");
        ObjC.AddMethod(cls, "insertText:replacementRange:", (delegate* unmanaged<nint, nint, nint, NSRange, void>)&InsertText, "v@:@{_NSRange=QQ}");
        ObjC.AddMethod(cls, "characterIndexForPoint:", (delegate* unmanaged<nint, nint, NSPoint, nint>)&CharacterIndexForPoint, "Q@:{CGPoint=dd}");
        ObjC.AddMethod(cls, "firstRectForCharacterRange:actualRange:", (delegate* unmanaged<nint, nint, NSRange, NSRange*, NSRect>)&FirstRect, "{CGRect={CGPoint=dd}{CGSize=dd}}@:{_NSRange=QQ}^{_NSRange=QQ}");
        ObjC.AddMethod(cls, "doCommandBySelector:", (delegate* unmanaged<nint, nint, nint, void>)&DoCommand, "v@::");

        // NSDraggingDestination.
        ObjC.AddMethod(cls, "draggingEntered:", (delegate* unmanaged<nint, nint, nint, nuint>)&DraggingEntered, "Q@:@");
        ObjC.AddMethod(cls, "draggingUpdated:", (delegate* unmanaged<nint, nint, nint, nuint>)&DraggingUpdated, "Q@:@");
        ObjC.AddMethod(cls, "draggingExited:", (delegate* unmanaged<nint, nint, nint, void>)&DraggingExited, "v@:@");
        ObjC.AddMethod(cls, "prepareForDragOperation:", (delegate* unmanaged<nint, nint, nint, byte>)&YesWithArgument, "B@:@");
        ObjC.AddMethod(cls, "performDragOperation:", (delegate* unmanaged<nint, nint, nint, byte>)&PerformDrag, "B@:@");

        // NSDraggingSource.
        ObjC.AddMethod(cls, "draggingSession:sourceOperationMaskForDraggingContext:", (delegate* unmanaged<nint, nint, nint, nint, nuint>)&SourceOperationMask, "Q@:@q");
        ObjC.AddMethod(cls, "draggingSession:willBeginAtPoint:", (delegate* unmanaged<nint, nint, nint, NSPoint, void>)&DragWillBegin, "v@:@{CGPoint=dd}");
        ObjC.AddMethod(cls, "draggingSession:movedToPoint:", (delegate* unmanaged<nint, nint, nint, NSPoint, void>)&DragMoved, "v@:@{CGPoint=dd}");
        ObjC.AddMethod(cls, "draggingSession:endedAtPoint:operation:", (delegate* unmanaged<nint, nint, nint, NSPoint, nuint, void>)&DragEnded, "v@:@{CGPoint=dd}Q");

        // NSAccessibility: WPF NT's bridge answers for the view (PlatformAccessibility.MacOS).
        ObjC.AddMethod(cls, "accessibilityChildren", (delegate* unmanaged<nint, nint, nint>)&AccessibilityChildren, "@@:");
        ObjC.AddMethod(cls, "accessibilityHitTest:", (delegate* unmanaged<nint, nint, NSPoint, nint>)&AccessibilityHitTest, "@@:{CGPoint=dd}");
        ObjC.AddMethod(cls, "accessibilityFocusedUIElement", (delegate* unmanaged<nint, nint, nint>)&AccessibilityFocused, "@@:");
    }, "NSTextInputClient", "NSDraggingSource", "NSDraggingDestination");

    private static void Run(nint self, Action<MacWindow> action)
    {
        if (MacWindow.FromObject(self) is { } window)
        {
            window.Platform.Guard(() => action(window));
        }
    }

    private static T Get<T>(nint self, Func<MacWindow, T> function, T fallback)
    {
        if (MacWindow.FromObject(self) is not { } window)
        {
            return fallback;
        }

        T result = fallback;
        window.Platform.Guard(() => result = function(window));
        return result;
    }

    private static string SelectorName(nint sel) => ObjC.SelectorName(sel);

    // Application delegate.

    [UnmanagedCallersOnly]
    private static void About(nint self, nint sel, nint sender)
    {
        nint options = ObjC.Send(ObjC.Class("NSDictionary"), "dictionaryWithObject:forKey:", ObjC.NSString(MacPlatform.ApplicationName), ObjC.NSString("ApplicationName"));
        ObjC.Send(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "orderFrontStandardAboutPanelWithOptions:", options);
    }

    [UnmanagedCallersOnly]
    private static void Quit(nint self, nint sel, nint sender) => MacPlatform.Instance?.Guard(() => MacPlatform.OnQuitRequested());

    [UnmanagedCallersOnly]
    private static void SettingsChanged(nint self, nint sel, nint notification) => MacPlatform.Instance?.Guard(() => MacPlatform.Instance.OnSettingsChanged());

    [UnmanagedCallersOnly]
    private static nint ShouldTerminate(nint self, nint sel, nint application)
    {
        // The Dock's Quit and logging out: WPF decides (Closing); the process ends when its last window closes.
        MacPlatform.Instance?.Guard(() => MacPlatform.OnQuitRequested());
        return AppKit.NSTerminateCancel;
    }

    [UnmanagedCallersOnly]
    private static void DidBecomeActive(nint self, nint sel, nint notification) => MacPlatform.Instance?.Guard(() => PlatformServices.RaiseApplicationActivationChanged(true));

    [UnmanagedCallersOnly]
    private static void DidResignActive(nint self, nint sel, nint notification) => MacPlatform.Instance?.Guard(() => PlatformServices.RaiseApplicationActivationChanged(false));

    [UnmanagedCallersOnly]
    private static void ScreensChanged(nint self, nint sel, nint notification) => MacPlatform.Instance?.Guard(() => MacPlatform.Instance.OnScreensChanged());

    // Windows.

    [UnmanagedCallersOnly]
    private static byte CanBecomeKey(nint self, nint sel) => Get(self, w => w.CanBecomeKey, false) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static byte CanBecomeMain(nint self, nint sel) => Get(self, w => !w.IsPopup, false) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static byte WindowShouldClose(nint self, nint sel, nint sender)
    {
        Run(self, w => w.RequestClose());
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void WindowNotification(nint self, nint sel, nint notification)
    {
        string name = SelectorName(sel);
        Run(self, w => w.OnWindowNotification(name));
    }

    // The view.

    [UnmanagedCallersOnly]
    private static void ViewEvent(nint self, nint sel, nint e)
    {
        string name = SelectorName(sel);
        Run(self, w => w.OnViewEvent(name, e));
    }

    [UnmanagedCallersOnly]
    private static byte Yes(nint self, nint sel) => 1;

    [UnmanagedCallersOnly]
    private static byte No(nint self, nint sel) => 0;

    [UnmanagedCallersOnly]
    private static NSRect Bounds(nint self, nint sel) => ObjC.SendRect(self, "bounds");

    [UnmanagedCallersOnly]
    private static byte YesWithArgument(nint self, nint sel, nint argument) => 1;

    [UnmanagedCallersOnly]
    private static byte IsOpaque(nint self, nint sel) => Get(self, w => !w.IsTransparent, true) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static byte HasMarkedText(nint self, nint sel) => Get(self, w => w.TextInput.HasMarkedText, false) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static NSRange MarkedRange(nint self, nint sel) => Get(self, w => w.TextInput.MarkedRange, NSRange.Empty);

    [UnmanagedCallersOnly]
    private static NSRange SelectedRange(nint self, nint sel) => Get(self, w => w.TextInput.SelectedRange, NSRange.Empty);

    [UnmanagedCallersOnly]
    private static void SetMarkedText(nint self, nint sel, nint text, NSRange selected, NSRange replacement) => Run(self, w => w.TextInput.SetMarkedText(text, selected));

    [UnmanagedCallersOnly]
    private static void UnmarkText(nint self, nint sel) => Run(self, w => w.TextInput.UnmarkText());

    [UnmanagedCallersOnly]
    private static nint ValidAttributes(nint self, nint sel) => MacTextInput.ValidAttributes();

    [UnmanagedCallersOnly]
    private static nint AttributedSubstring(nint self, nint sel, NSRange range, NSRange* actual) => 0;

    [UnmanagedCallersOnly]
    private static void InsertText(nint self, nint sel, nint text, NSRange replacement) => Run(self, w => w.TextInput.InsertText(text));

    [UnmanagedCallersOnly]
    private static nint CharacterIndexForPoint(nint self, nint sel, NSPoint point) => unchecked((nint)NSRange.NotFound);

    [UnmanagedCallersOnly]
    private static NSRect FirstRect(nint self, nint sel, NSRange range, NSRange* actual)
    {
        if (actual != null)
        {
            *actual = range;
        }

        return Get(self, w => w.TextInputScreenRect(), default);
    }

    [UnmanagedCallersOnly]
    private static void DoCommand(nint self, nint sel, nint command)
    {
        // Keys reach WPF as key events: the text system's commands (insertNewline:, moveLeft:, ...) are not used, and
        // unhandled ones must not beep.
    }

    [UnmanagedCallersOnly]
    private static nuint DraggingEntered(nint self, nint sel, nint info) => Get(self, w => w.OnDragging(FileDropEventKind.Enter, info), AppKit.NSDragOperationNone);

    [UnmanagedCallersOnly]
    private static nuint DraggingUpdated(nint self, nint sel, nint info) => Get(self, w => w.OnDragging(FileDropEventKind.Over, info), AppKit.NSDragOperationNone);

    [UnmanagedCallersOnly]
    private static void DraggingExited(nint self, nint sel, nint info) => Run(self, w => w.OnDragging(FileDropEventKind.Leave, info));

    [UnmanagedCallersOnly]
    private static byte PerformDrag(nint self, nint sel, nint info) => Get(self, w => w.OnDragging(FileDropEventKind.Drop, info) != AppKit.NSDragOperationNone, false) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static nuint SourceOperationMask(nint self, nint sel, nint session, nint context) => MacDragSource.OperationMask();

    [UnmanagedCallersOnly]
    private static void DragWillBegin(nint self, nint sel, nint session, NSPoint point) => MacDragSource.OnBegan();

    [UnmanagedCallersOnly]
    private static void DragMoved(nint self, nint sel, nint session, NSPoint point) => MacPlatform.Instance?.Guard(() => MacDragSource.OnMoved());

    [UnmanagedCallersOnly]
    private static void DragEnded(nint self, nint sel, nint session, NSPoint point, nuint operation) => MacDragSource.OnEnded(operation);

    [UnmanagedCallersOnly]
    private static nint AccessibilityChildren(nint self, nint sel) =>
        Get(self, w => PlatformAccessibility.MacOS?.GetChildren(w.Client, self) ?? 0, 0);

    [UnmanagedCallersOnly]
    private static nint AccessibilityHitTest(nint self, nint sel, NSPoint point) =>
        Get(self, w => PlatformAccessibility.MacOS?.HitTest(w.Client, self, point.X, point.Y) ?? self, self);

    [UnmanagedCallersOnly]
    private static nint AccessibilityFocused(nint self, nint sel) =>
        Get(self, w => PlatformAccessibility.MacOS?.GetFocusedElement(w.Client, self) ?? self, self);
}
