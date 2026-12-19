// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Windowing;

/// <summary>The kind of a pointer event.</summary>
public enum PointerEventKind
{
    /// <summary>The pointer moved.</summary>
    Move,

    /// <summary>A button went down.</summary>
    ButtonDown,

    /// <summary>A button went up.</summary>
    ButtonUp,

    /// <summary>The wheel turned.</summary>
    Wheel,

    /// <summary>The pointer entered the client area.</summary>
    Enter,

    /// <summary>The pointer left the client area.</summary>
    Leave,
}

/// <summary>Mouse buttons, as WPF's <c>MouseButton</c>.</summary>
public enum PointerButton
{
    /// <summary>No button.</summary>
    None = -1,

    /// <summary>The left button.</summary>
    Left = 0,

    /// <summary>The middle button.</summary>
    Middle = 1,

    /// <summary>The right button.</summary>
    Right = 2,

    /// <summary>The first extended button.</summary>
    XButton1 = 3,

    /// <summary>The second extended button.</summary>
    XButton2 = 4,
}

/// <summary>Keyboard modifiers, as WPF's <c>ModifierKeys</c>.</summary>
[Flags]
public enum KeyModifiers
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Alt.</summary>
    Alt = 1,

    /// <summary>Control.</summary>
    Control = 2,

    /// <summary>Shift.</summary>
    Shift = 4,

    /// <summary>The Windows / Command / Super key.</summary>
    Meta = 8,
}

/// <summary>
/// The device behind a pointer event (docs/TOUCH.md, "Pointer source"): WPF's <c>MouseEventArgs.StylusDevice</c> is
/// null for the mouse, and the finger's or the pen's stylus device for mouse input promoted from them.
/// </summary>
public enum PointerSource
{
    /// <summary>A mouse or a touchpad (and input raised by code).</summary>
    Mouse,

    /// <summary>A finger on a touch screen.</summary>
    Touch,

    /// <summary>A pen.</summary>
    Pen,
}

/// <summary>A pointer (mouse) event. Positions are in device pixels relative to the client area.</summary>
public readonly record struct PointerEvent(
    PointerEventKind Kind,
    double X,
    double Y,
    PointerButton Button,
    int ClickCount,
    double WheelDeltaX,
    double WheelDeltaY,
    KeyModifiers Modifiers,
    int Timestamp)
{
    /// <summary>
    /// Gets the device the event comes from: a backend that delivers a finger or a pen as the mouse says so, and WPF
    /// sets <c>MouseEventArgs.StylusDevice</c> (a touch or a pen stylus device) on the mouse events made from it.
    /// </summary>
    public PointerSource Source { get; init; }
}

/// <summary>The kind of a file drag-and-drop event from the system (files dragged from a file manager).</summary>
public enum FileDropEventKind
{
    /// <summary>A drag of files entered the client area.</summary>
    Enter,

    /// <summary>The drag moved over the client area.</summary>
    Over,

    /// <summary>The drag left the client area or was canceled.</summary>
    Leave,

    /// <summary>The files were dropped.</summary>
    Drop,
}

/// <summary>
/// A drag-and-drop event from the system (files from a file manager, or text from another application). Positions are
/// in device pixels relative to the client area. <see cref="Files"/> are the dragged file paths and <see cref="Text"/>
/// dragged text; systems that tell them only at the drop (SDL) pass an empty list and no text before
/// <see cref="FileDropEventKind.Drop"/>. <see cref="AllowedEffects"/> are the effects the drag source allows (None when
/// the system does not tell them: WPF NT then allows copying and linking files, copying and moving text).
/// <see cref="Content"/> is everything the dragged data holds in the formats platforms share, for systems that read it
/// whole (OLE): HTML, images, links and named formats besides the files and the text; null otherwise.
/// </summary>
public readonly record struct FileDropEvent(FileDropEventKind Kind, double X, double Y, System.Collections.Generic.IReadOnlyList<string> Files, KeyModifiers Modifiers, string? Text = null, PlatformDragEffects AllowedEffects = PlatformDragEffects.None, PlatformClipboardContent? Content = null);

/// <summary>A key event. <see cref="VirtualKey"/> is a Win32 virtual-key code (what WPF's <c>KeyInterop</c> maps).</summary>
public readonly record struct KeyEvent(bool IsDown, int VirtualKey, int ScanCode, bool IsRepeat, KeyModifiers Modifiers, int Timestamp);
