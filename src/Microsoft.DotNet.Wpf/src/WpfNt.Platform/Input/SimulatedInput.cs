// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace WpfNt.Platform.Input;

/// <summary>
/// A sequence of simulated input (a drag: the press, the moves, the release) that a test or an automation client sends on
/// the UI thread. A handler of one of its events may start a modal loop that ends with a later one, as
/// <c>DragDrop.DoDragDrop</c> ends with the release. That loop sends the rest itself (<see cref="SendRest"/>): the sender
/// is below it on the stack and can't, and no other input is on its way.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SimulatedInput
{
    [ThreadStatic]
    private static SimulatedInput? s_current;

    private readonly IEnumerator<Action> _events;

    private SimulatedInput(IEnumerator<Action> events) => _events = events;

    /// <summary>Gets whether the current thread is in an event of such a sequence.</summary>
    public static bool IsActive => s_current is not null;

    /// <summary>Sends the events in order; returns when all were sent, here or by a modal loop that one of them started.</summary>
    public static void Send(IEnumerable<Action> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        SimulatedInput? outer = s_current;
        using IEnumerator<Action> enumerator = events.GetEnumerator();
        s_current = new SimulatedInput(enumerator);
        try
        {
            SendRest();
        }
        finally
        {
            s_current = outer;
        }
    }

    /// <summary>
    /// For the dispatcher: a nested frame starts, whose input isn't the current thread's sequence. Returns the sequence for
    /// <see cref="Resume"/>.
    /// </summary>
    public static SimulatedInput? Suspend()
    {
        SimulatedInput? current = s_current;
        s_current = null;
        return current;
    }

    /// <summary>For the dispatcher: the nested frame ended.</summary>
    public static void Resume(SimulatedInput? suspended) => s_current = suspended;

    /// <summary>For a modal loop: sends what is left of the current thread's sequence.</summary>
    public static void SendRest()
    {
        if (s_current is { } current)
        {
            while (current._events.MoveNext())
            {
                current._events.Current();
            }
        }
    }
}
