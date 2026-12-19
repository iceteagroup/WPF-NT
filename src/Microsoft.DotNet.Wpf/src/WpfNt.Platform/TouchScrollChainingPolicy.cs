// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform;

/// <summary>
/// How a touch pan and its fling move nested scrollable areas (scroll chaining) when the area under the finger reaches
/// its end, as the platform's own nested scrolling does it (docs/WASM.md, "Scroll hand-over per platform").
/// </summary>
/// <param name="HandOverDuringPan">
/// True: the rest of a move that the area cannot use goes to the area around it in the same pan, and every move is
/// offered to the innermost area first (Android's nested scrolling, Windows' DirectManipulation chaining). False: each
/// axis is latched, when the pan starts, to the innermost area that can scroll that way and stays with it to its end;
/// the next pan chains on (Chrome's and Safari's scroll latching, UIKit's nested scroll views).
/// </param>
/// <param name="HandOverFling">
/// True: a fling that reaches the end of the area it moves continues in the area around it with the rest of its
/// velocity (AndroidX <c>dispatchNestedScroll</c> of a fling's unconsumed distance, Windows' chained inertia). False: the
/// fling stops at the end of what the pan was latched to (browsers, iOS).
/// </param>
public readonly record struct TouchScrollChainingPolicy(bool HandOverDuringPan, bool HandOverFling)
{
    /// <summary>Gets the latching policy (browsers, iOS; the default).</summary>
    public static TouchScrollChainingPolicy Latch => default;

    /// <summary>Gets the hand-over policy: during the pan and for the fling (Android, Windows touch).</summary>
    public static TouchScrollChainingPolicy HandOver => new(true, true);

    /// <summary>
    /// Parses a policy name: <c>Latch</c>, <c>HandOver</c>, <c>HandOverPan</c> (the pan only) or <c>HandOverFling</c>
    /// (the fling only), ignoring case; null for anything else.
    /// </summary>
    public static TouchScrollChainingPolicy? Parse(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "latch" => Latch,
        "handover" => HandOver,
        "handoverpan" => new TouchScrollChainingPolicy(true, false),
        "handoverfling" => new TouchScrollChainingPolicy(false, true),
        _ => null,
    };
}
