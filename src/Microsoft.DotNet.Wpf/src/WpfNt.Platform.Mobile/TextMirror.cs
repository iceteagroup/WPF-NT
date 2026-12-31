// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// The browser's own text selection on a phone or tablet (<see cref="NativeUI.TextSelection"/>, WebAssembly and remote):
/// while a <see cref="TextBox"/> has the focus, the page keeps an invisible text field over it with the same text,
/// selection, font and scroll position (wpf-nt.js, setTextMirror). The browser's long press, selection handles and edit
/// menu (Cut, Copy, Paste, Select all) work on that field; its edits, selection and scroll come back here and are applied
/// as the user's (typed and pasted text as text input, deletions through <see cref="EditingCommands.Delete"/>, a new
/// line through <see cref="EditingCommands.EnterParagraphBreak"/>), and the box's state goes back after each change.
/// Password boxes and rich text boxes keep WPF's own touch behavior. The page's text has "\n" where the box has "\r\n".
/// </summary>
internal static class TextMirror
{
    /// <summary>Finds the page window of a presentation source: its id and CSS pixels per logical unit.</summary>
    internal delegate bool Locate(PresentationSource source, out int window, out double css);

    /// <summary>Sends the field's state to the page (wpf-nt.js, setTextMirror): window, numbers, text, font family.</summary>
    internal delegate void Send(int window, double[] values, string text, string fontFamily);

    /// <summary>
    /// Gets or sets whether the field is there on every device: assistive technologies read the text and the caret of
    /// the focused text box from it (the page's accessibility).
    /// </summary>
    internal static bool Always
    {
        get => s_always;
        set
        {
            if (s_always != value)
            {
                s_always = value;
                Schedule();
            }
        }
    }

    private static bool s_always;
    private static Locate? s_locate;
    private static Send? s_send;
    private static TextBox? s_box;
    private static bool s_pending;
    private static bool s_shown;
    private static int s_window;
    private static int s_ack;
    private static double[]? s_values;
    private static string? s_text;
    private static string? s_font;

    /// <summary>Follows the focused text box (class handlers; UI thread, once).</summary>
    internal static void Register(Locate locate, Send send)
    {
        if (s_locate is not null)
        {
            return;
        }

        s_locate = locate;
        s_send = send;
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => Schedule()), true);
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => Schedule()), true);
        EventManager.RegisterClassHandler(typeof(TextBox), TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Schedule()), true);
        EventManager.RegisterClassHandler(typeof(TextBox), TextBoxBase.SelectionChangedEvent, new RoutedEventHandler((_, _) => Schedule()), true);
        EventManager.RegisterClassHandler(typeof(TextBox), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Schedule()), true);
    }

    /// <summary>Sends the state once the layout has followed (one update for a burst of changes).</summary>
    internal static void Schedule()
    {
        if (s_pending || s_locate is null)
        {
            return;
        }

        s_pending = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Update));
    }

    private static void Update()
    {
        s_pending = false;
        TextBox? box = Keyboard.FocusedElement as TextBox;
        if (box is not null && ((!s_always && (NativeUI.TextSelection != NativeUIMode.Native || !MobileScrollBars.IsEnabled)) || !box.IsEnabled || !box.IsVisible))
        {
            box = null;
        }

        if (!ReferenceEquals(box, s_box))
        {
            if (s_box is not null)
            {
                s_box.LayoutUpdated -= OnLayoutUpdated;
            }

            s_box = box;
            if (box is not null)
            {
                // The box moves (a scroll around it, a layout change): the field follows.
                box.LayoutUpdated += OnLayoutUpdated;
            }
        }

        if (box is null || PresentationSource.FromVisual(box) is not { RootVisual: Visual root } source || s_locate!(source, out int window, out double css)
            is false || Describe(box, root, css) is not { } state)
        {
            Hide();
            return;
        }

        if (s_shown && window == s_window && state.Text == s_text && state.Font == s_font && state.Values.AsSpan().SequenceEqual(s_values))
        {
            return;
        }

        if (s_shown && window != s_window)
        {
            s_send!(s_window, [0], string.Empty, string.Empty);
        }

        s_shown = true;
        s_window = window;
        s_values = state.Values;
        s_text = state.Text;
        s_font = state.Font;
        s_send!(window, state.Values, state.Text, state.Font);
    }

    private static void OnLayoutUpdated(object? sender, EventArgs e) => Schedule();

    private static void Hide()
    {
        if (s_shown)
        {
            s_shown = false;
            s_values = null;
            s_send!(s_window, [0], string.Empty, string.Empty);
        }
    }

    // The numbers of the page's field (see wpf-nt.js, setTextMirror), in CSS pixels of the window.
    private static (double[] Values, string Text, string Font)? Describe(TextBox box, Visual root, double css)
    {
        if (box.Template?.FindName("PART_ContentHost", box) is not ScrollViewer { IsVisible: true } host || !root.IsAncestorOf(box))
        {
            return null;
        }

        string text = box.Text ?? string.Empty;
        Rect first = box.GetRectFromCharacterIndex(0);
        if (first.IsEmpty || double.IsInfinity(first.X) || double.IsInfinity(first.Y))
        {
            return null;
        }

        // The viewport of the text, and the origin of the text when it is not scrolled.
        GeneralTransform toRoot = box.TransformToAncestor(root);
        Rect viewport = host.TransformToAncestor(root).TransformBounds(new Rect(0, 0, host.ViewportWidth, host.ViewportHeight));
        if (host is { ViewportWidth: <= 0 } or { ViewportHeight: <= 0 })
        {
            viewport = host.TransformToAncestor(root).TransformBounds(new Rect(host.RenderSize));
        }

        Point origin = toRoot.Transform(new Point(first.X + box.HorizontalOffset, first.Y + box.VerticalOffset));
        bool rtl = box.FlowDirection == FlowDirection.RightToLeft;
        double left = rtl ? viewport.Left : Math.Min(origin.X, viewport.Right);
        double right = rtl ? Math.Max(origin.X, viewport.Left) : viewport.Right;
        double top = Math.Min(origin.Y, viewport.Bottom);
        bool wrap = box.TextWrapping != TextWrapping.NoWrap;
        bool multiline = box.AcceptsReturn || wrap;
        string family = box.FontFamily?.Source ?? string.Empty;
        int comma = family.IndexOf(',');
        if (comma >= 0)
        {
            family = family[..comma];
        }

        int start = ToMirrorIndex(text, box.SelectionStart);
        int end = ToMirrorIndex(text, box.SelectionStart + box.SelectionLength);
        double[] values =
        [
            1, Math.Round(left * css), Math.Round(top * css), Math.Round((right - left) * css), Math.Round((viewport.Bottom - top) * css),
            start, end, 0, multiline ? 1 : 0, wrap ? 1 : 0, box.IsReadOnly ? 1 : 0, rtl ? 1 : 0,
            Math.Round(box.FontSize * css * 100) / 100, Math.Round(first.Height * css * 100) / 100,
            Math.Round(box.HorizontalOffset * css), Math.Round(box.VerticalOffset * css), s_ack,
        ];
        return (values, text.Replace("\r\n", "\n", StringComparison.Ordinal), family.Trim());
    }

    /// <summary>An edit of the page's field: the text from <paramref name="start"/> to <paramref name="end"/> became <paramref name="text"/>.</summary>
    internal static void OnEdit(int start, int end, string text)
    {
        s_ack++;
        s_values = null;
        Schedule();
        if (Focused() is not { } box)
        {
            return;
        }

        string current = box.Text ?? string.Empty;
        int from = FromMirrorIndex(current, start);
        int to = Math.Max(from, FromMirrorIndex(current, end));
        box.Select(from, to - from);
        if (!box.IsReadOnly)
        {
            if (text.Length == 0)
            {
                if (to > from)
                {
                    EditingCommands.Delete.Execute(null, box);
                }
            }
            else if (text is "\n" or "\r\n")
            {
                // The return key of an on-screen keyboard: a new line where the box takes one.
                EditingCommands.EnterParagraphBreak.Execute(null, box);
            }
            else
            {
                // Typed, pasted (the browser's Paste) or a word the keyboard completed: text input, as typing.
                string input = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
                TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, input));
            }
        }

    }

    /// <summary>A selection made in the page's field (a tap, a long press, the handles).</summary>
    internal static void OnSelect(int anchor, int caret)
    {
        s_ack++;
        s_values = null;
        Schedule();
        if (Focused() is not { } box)
        {
            return;
        }

        string current = box.Text ?? string.Empty;
        int a = FromMirrorIndex(current, Math.Min(anchor, caret));
        int b = FromMirrorIndex(current, Math.Max(anchor, caret));
        box.Select(a, b - a);
    }

    /// <summary>The page's field was scrolled (CSS pixels): the box scrolls with it.</summary>
    internal static void OnScroll(double x, double y)
    {
        if (Focused() is not { } box || PresentationSource.FromVisual(box) is not { } source || !s_locate!(source, out _, out double css) || css <= 0)
        {
            return;
        }

        box.ScrollToHorizontalOffset(x / css);
        box.ScrollToVerticalOffset(y / css);
    }

    private static TextBox? Focused() => s_shown && Keyboard.FocusedElement is TextBox box && ReferenceEquals(box, s_box) ? box : null;

    /// <summary>The index in the page's text of index <paramref name="index"/> of the box's text.</summary>
    internal static int ToMirrorIndex(string text, int index)
    {
        index = Math.Clamp(index, 0, text.Length);
        int pairs = 0;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                pairs++;
            }
        }

        return index - pairs;
    }

    /// <summary>The index in the box's text of index <paramref name="index"/> of the page's text.</summary>
    internal static int FromMirrorIndex(string text, int index)
    {
        int i = 0;
        for (int m = 0; m < index && i < text.Length; m++)
        {
            i += text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
        }

        return i;
    }
}
