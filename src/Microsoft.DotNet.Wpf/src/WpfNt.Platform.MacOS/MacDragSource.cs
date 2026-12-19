// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// Drags out of a window (<c>DragDrop.DoDragDrop</c>): an <c>NSDraggingSession</c> started from the view with the
/// press or drag event that began it, whose items are the content in WPF NT's shared formats
/// (<see cref="MacPasteboard.Writers"/>: one item with text, HTML, link, image and named formats, and one file URL per
/// file, which Finder copies), plus WPF NT's drag marker. <c>DoDragDrop</c> is synchronous: the main thread runs
/// AppKit's events until the session ends, and returns the operation of the drop target (other applications, Finder,
/// or WPF NT windows, which see the original data object). WPF's <c>QueryContinueDrag</c> follows the pointer;
/// <c>GiveFeedback</c> is not raised (AppKit does not tell the source the target's operation while dragging).
/// </summary>
internal static class MacDragSource
{
    private static Drag? s_current;

    internal static PlatformDragEffects? Run(MacWindow window, PlatformClipboardContent content, PlatformDragEffects allowed, IPlatformDragSource source)
    {
        nint mouseEvent = window.LastMouseEvent;
        if (mouseEvent == 0 || s_current is not null)
        {
            return null;
        }

        var drag = new Drag(allowed, source);
        nint pool = ObjC.PoolPush();
        try
        {
            var extra = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [MacPasteboard.DragMarkerType] = MacPasteboard.ProcessMarker() };
            List<nint> writers = MacPasteboard.Writers(content, extra);
            NSPoint inWindow = ObjC.SendPoint(mouseEvent, "locationInWindow");
            NSPoint at = ObjC.SendPoint(window.NSView, "convertPoint:fromView:", inWindow, 0);
            nint image = DragImage(content, out NSSize size);
            var items = new List<nint>(writers.Count);
            for (int i = 0; i < writers.Count; i++)
            {
                nint item = ObjC.Autorelease(ObjC.Send(ObjC.Send(ObjC.Class("NSDraggingItem"), "alloc"), "initWithPasteboardWriter:", writers[i]));
                var frame = new NSRect(at.X - (size.Width / 2) + (i * 4), at.Y - (size.Height / 2) - (i * 4), size.Width, size.Height);
                ObjC.Send(item, "setDraggingFrame:contents:", frame, image);
                items.Add(item);
            }

            if (items.Count == 0)
            {
                return PlatformDragEffects.None;
            }

            s_current = drag;
            nint session = ObjC.Send(window.NSView, "beginDraggingSessionWithItems:event:source:", ObjC.NSArray(items.ToArray()), mouseEvent, window.NSView);
            if (session == 0)
            {
                return null;
            }

            ObjC.SendFlag(session, "setAnimatesToStartingPositionsOnCancelOrFail:", true);
            MacPlatform.Log($"drag out: {items.Count} items, allowed {allowed}");
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        try
        {
            // The session runs while the main thread handles AppKit's events.
            long started = Environment.TickCount64;
            while (!drag.Ended)
            {
                nint loopPool = ObjC.PoolPush();
                try
                {
                    window.Platform.ShowPendingFrames();
                    nint e = window.Platform.NextEvent(ObjC.DefaultRunLoopMode, MacPlatform.DateFromNow(0.05), dequeue: true);
                    if (e != 0)
                    {
                        window.Platform.Dispatch(e);
                    }
                }
                finally
                {
                    ObjC.PoolPop(loopPool);
                }

                // A session that never began (the event was no drag): nothing was dragged.
                if (!drag.Began && Environment.TickCount64 - started > 2000)
                {
                    MacPlatform.Log("drag out: the session did not begin");
                    break;
                }
            }
        }
        finally
        {
            s_current = null;
        }

        MacPlatform.Log($"drag out ended: {drag.Result}");
        return drag.Result;
    }

    // The image under the pointer: the dragged image (at most 128 points), a file's icon, else the system's
    // multiple-documents image.
    private static nint DragImage(PlatformClipboardContent content, out NSSize size)
    {
        nint image = 0;
        if (content.Png is { Length: > 0 } png)
        {
            image = MacImages.ImageFromData(png);
        }

        if (image == 0 && content.Files is { Count: > 0 } files)
        {
            image = ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "iconForFile:", ObjC.NSString(files[0]));
        }

        if (image == 0)
        {
            image = ObjC.Send(ObjC.Class("NSImage"), "imageNamed:", ObjC.NSString("NSMultipleDocuments"));
        }

        size = image == 0 ? new NSSize(32, 32) : ObjC.SendSize(image, "size");
        double largest = Math.Max(size.Width, size.Height);
        if (largest > 128)
        {
            size = new NSSize(size.Width * 128 / largest, size.Height * 128 / largest);
        }
        else if (largest < 16)
        {
            size = new NSSize(32, 32);
        }

        return image;
    }

    /// <summary><c>draggingSession:sourceOperationMaskForDraggingContext:</c>: the effects WPF allows.</summary>
    internal static nuint OperationMask() => s_current is { } drag ? MacInput.Operations(drag.Allowed) : AppKit.NSDragOperationNone;

    internal static void OnBegan()
    {
        if (s_current is { } drag)
        {
            drag.Began = true;
        }
    }

    /// <summary>The pointer moved: WPF's <c>QueryContinueDrag</c> (Escape and the buttons are AppKit's).</summary>
    internal static void OnMoved()
    {
        if (s_current is not { } drag)
        {
            return;
        }

        drag.Began = true;
        nuint flags = (nuint)ObjC.Send(ObjC.Class("NSEvent"), "modifierFlags");
        nuint buttons = (nuint)ObjC.Send(ObjC.Class("NSEvent"), "pressedMouseButtons");
        drag.Source.QueryContinueDrag(false, MacInput.Modifiers(flags), (buttons & 1) != 0, (buttons & 4) != 0, (buttons & 2) != 0);
    }

    /// <summary><c>draggingSession:endedAtPoint:operation:</c>: the drop target's operation (none when canceled).</summary>
    internal static void OnEnded(nuint operation)
    {
        if (s_current is { } drag)
        {
            drag.Result = MacInput.Effects(operation) switch
            {
                PlatformDragEffects.None => PlatformDragEffects.None,
                var e when (e & PlatformDragEffects.Move) != 0 && (drag.Allowed & PlatformDragEffects.Move) != 0 => PlatformDragEffects.Move,
                var e when (e & PlatformDragEffects.Copy) != 0 => PlatformDragEffects.Copy,
                var e when (e & PlatformDragEffects.Link) != 0 => PlatformDragEffects.Link,
                var e => e & drag.Allowed,
            };
            drag.Ended = true;
        }
    }

    private sealed class Drag
    {
        public Drag(PlatformDragEffects allowed, IPlatformDragSource source)
        {
            Allowed = allowed;
            Source = source;
        }

        public PlatformDragEffects Allowed { get; }

        public IPlatformDragSource Source { get; }

        public bool Began { get; set; }

        public bool Ended { get; set; }

        public PlatformDragEffects Result { get; set; }
    }
}
