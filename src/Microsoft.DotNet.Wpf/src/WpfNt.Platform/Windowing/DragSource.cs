// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Windowing;

/// <summary>Drag-and-drop effects, as WPF's <c>DragDropEffects</c> (and OLE's <c>DROPEFFECT</c>).</summary>
[Flags]
public enum PlatformDragEffects
{
    /// <summary>No drop.</summary>
    None = 0,

    /// <summary>The data is copied.</summary>
    Copy = 1,

    /// <summary>The data is moved.</summary>
    Move = 2,

    /// <summary>The data is linked.</summary>
    Link = 4,
}

/// <summary>What a drag does next, as OLE's <c>QueryContinueDrag</c> answers.</summary>
public enum PlatformDragContinuation
{
    /// <summary>The drag goes on.</summary>
    Continue,

    /// <summary>The data is dropped where the pointer is.</summary>
    Drop,

    /// <summary>The drag is canceled.</summary>
    Cancel,
}

/// <summary>
/// The application side of a drag out of a window (<see cref="IPlatformWindow.DoDragDrop"/>): WPF's
/// <c>QueryContinueDrag</c> and <c>GiveFeedback</c> events, as OLE's <c>IDropSource</c>. Called on the window's thread
/// from the platform's drag loop.
/// </summary>
public interface IPlatformDragSource
{
    /// <summary>
    /// Asks whether the drag goes on: <paramref name="escapePressed"/> when Escape was pressed, the modifiers and the
    /// mouse buttons that are down.
    /// </summary>
    PlatformDragContinuation QueryContinueDrag(bool escapePressed, KeyModifiers modifiers, bool leftButton, bool middleButton, bool rightButton);

    /// <summary>The drop target under the pointer would perform <paramref name="effect"/>; returns whether the source set its own cursor.</summary>
    bool GiveFeedback(PlatformDragEffects effect);
}
