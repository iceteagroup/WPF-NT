// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The input method through text-input-v3 (<c>zwp_text_input_v3</c>): enabled while a window of the connection has the
/// text input focus, with the caret's rectangle from <see cref="IPlatformWindow.SetTextInputArea"/> (where input
/// methods show their candidates). Pre-edit text becomes WPF NT's composition (<see cref="CompositionEvent"/>, shown in
/// place in text boxes) and committed text its result, as the X11 backend's XIM on-the-spot style does. Keys the input
/// method consumes never reach the client.
/// </summary>
internal sealed unsafe class WaylandTextInput : IDisposable
{
    private readonly WaylandConnection _connection;
    private WlObject? _input;
    private IntPtr _surface;
    private uint _commits;
    private bool _enabled;
    private bool _composing;
    private string? _pendingPreedit;
    private int _pendingCaret;
    private string? _pendingCommit;
    private PixelRect _area = new(0, 0, 1, 20);

    internal WaylandTextInput(WaylandConnection connection, WlObject manager, WlObject seat)
    {
        _connection = connection;
        _input = manager.Create(Op.TextInputManagerGetTextInput, "zwp_text_input_v3", [WlArgument.NewId, WlArgument.Object(seat)], OnEvent);
    }

    /// <summary>Gets whether a composition is shown.</summary>
    internal bool IsComposing => _composing;

    private WaylandWindow? Window => _connection.FindWindow(_surface);

    /// <summary>The caret's rectangle moved (device pixels of the window's client area).</summary>
    internal void SetArea(WaylandWindow window, PixelRect area)
    {
        _area = area;
        if (_enabled && Window?.Root == window.Root)
        {
            SendCursorRectangle();
            Commit();
        }
    }

    /// <summary>The application ended the composition: the input method forgets it.</summary>
    internal void Reset(WaylandWindow window)
    {
        if (!_enabled || Window?.Root != window.Root)
        {
            return;
        }

        _composing = false;

        // Disabling and enabling again resets the input method's state (the protocol's way to abandon a pre-edit).
        _input?.Send(Op.TextInputDisable);
        Commit();
        Enable();
    }

    private void OnEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // enter(surface)
                _surface = args[0].P;
                Enable();
                break;

            case 1: // leave(surface)
                if (_composing)
                {
                    _composing = false;
                    Window?.Root.Client.OnComposition(CompositionEvent.Cancel());
                }

                _input?.Send(Op.TextInputDisable);
                Commit();
                _enabled = false;
                _surface = IntPtr.Zero;
                break;

            case 2: // preedit_string(text, cursor_begin, cursor_end): byte offsets in the UTF-8 text
            {
                string? text = args[0].String;
                _pendingPreedit = text ?? string.Empty;
                _pendingCaret = args[1].I < 0 ? -1 : Utf16Index(args[0].P, args[1].I);
                break;
            }

            case 3: // commit_string(text)
                _pendingCommit = args[0].String;
                break;

            case 5: // done(serial): applies the pending state
                Apply();
                break;
        }
    }

    // The pending state of a done event: the committed text first, then the new pre-edit (the protocol's order).
    private void Apply()
    {
        WaylandWindow? window = Window?.Root;
        string? commit = _pendingCommit;
        string preedit = _pendingPreedit ?? string.Empty;
        int caret = _pendingCaret;
        _pendingCommit = null;
        _pendingPreedit = null;
        if (window is null || window.IsClosed)
        {
            return;
        }

        IPlatformWindowClient client = window.Client;
        if (commit is { Length: > 0 })
        {
            if (_composing)
            {
                client.OnComposition(CompositionEvent.Commit(commit));
                _composing = false;
            }
            else if (WpfNt.Platform.Input.Keysyms.FilterText(commit, KeyModifiers.None) is { } text)
            {
                client.OnTextInput(text);
            }
        }

        foreach (var e in CompositionEvents(_composing, preedit, caret))
        {
            client.OnComposition(e);
        }

        _composing = preedit.Length > 0;
    }

    /// <summary>
    /// The composition events of a new pre-edit text (pure logic): a start when none was shown, the update, or a
    /// cancel when the pre-edit went away without a commit.
    /// </summary>
    internal static List<CompositionEvent> CompositionEvents(bool composing, string preedit, int caret)
    {
        var events = new List<CompositionEvent>();
        if (preedit.Length > 0)
        {
            if (!composing)
            {
                events.Add(CompositionEvent.Start());
            }

            events.Add(CompositionEvent.Update(preedit, caret));
        }
        else if (composing)
        {
            events.Add(CompositionEvent.Cancel());
        }

        return events;
    }

    /// <summary>The UTF-16 index of a byte offset in a UTF-8 text (pure logic).</summary>
    internal static int Utf16Index(ReadOnlySpan<byte> utf8, int byteOffset) =>
        Encoding.UTF8.GetCharCount(utf8[..Math.Clamp(byteOffset, 0, utf8.Length)]);

    private static int Utf16Index(IntPtr text, int byteOffset)
    {
        if (text == IntPtr.Zero)
        {
            return 0;
        }

        int length = 0;
        while (((byte*)text)[length] != 0)
        {
            length++;
        }

        return Utf16Index(new ReadOnlySpan<byte>((byte*)text, length), byteOffset);
    }

    private void Enable()
    {
        if (_input is null)
        {
            return;
        }

        _input.Send(Op.TextInputEnable);

        // Content hint none, purpose normal.
        _input.Send(Op.TextInputSetContentType, [WlArgument.Uint(0), WlArgument.Uint(0)]);
        SendCursorRectangle();
        Commit();
        _enabled = true;
    }

    private void SendCursorRectangle()
    {
        if (_input is null || Window?.Root is not { } window)
        {
            return;
        }

        // Surface coordinates (logical units) of the content surface.
        double scale = window.Scale;
        _input.Send(Op.TextInputSetCursorRectangle,
        [
            WlArgument.Int((int)Math.Floor(_area.X / scale)),
            WlArgument.Int((int)Math.Floor(_area.Y / scale)),
            WlArgument.Int(Math.Max(1, (int)Math.Ceiling(_area.Width / scale))),
            WlArgument.Int(Math.Max(1, (int)Math.Ceiling(_area.Height / scale))),
        ]);
    }

    private void Commit()
    {
        _input?.Send(Op.TextInputCommit);
        _commits++;
    }

    public void Dispose()
    {
        _input?.Destroy(Op.TextInputDestroy);
        _input = null;
    }
}
