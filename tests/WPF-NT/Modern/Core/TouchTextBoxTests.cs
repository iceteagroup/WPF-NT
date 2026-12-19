// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;
using WpfNt.Platform.Mobile;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The touch-first backends' gestures in a text box (Android, iOS and the browser run the same rules in their
/// <c>TouchInput</c>; the decisions use the shared <see cref="TouchPress"/>, <see cref="TouchTaps"/>,
/// <see cref="TouchHitTest"/> and <see cref="TouchScrollTarget"/>). A press on a text box is held back (it may become
/// a pan of its text or of the page, or a long press): a tap places the caret, a double tap selects the word, a long
/// press opens the context menu with the selection kept, a pan scrolls a multi-line box and then the page. The held
/// back press goes to WPF with the time the finger went down: WPF counts double clicks from its events' timestamps, and
/// with the release's time a double tap whose second release arrived late was two single taps (iOS run 44953850071: the
/// first tap opened the soft keyboard, UIKit's main thread was busy bringing it up and delivered the second release
/// 500 ms after the first; no word selected, nothing to copy, and the clipboard and hardware keyboard checks after it
/// failed).
/// </summary>
public sealed class TouchTextBoxTests : ModernTest
{
    [Test]
    public void Taps_AreCountedFromWhenTheFingersWentDown()
    {
        var taps = new TouchTaps();
        Equal(1, taps.Press(1000, 50, 50, 24));
        Equal(2, taps.Press(1110, 52, 49, 24));

        // A third tap starts again (a double tap, then a tap), as the platforms' double click does.
        Equal(1, taps.Press(1220, 50, 50, 24));

        // Too late, or too far.
        Equal(1, taps.Press(1220 + TouchTaps.DoubleTapMs, 50, 50, 24));
        Equal(1, taps.Press(1700, 90, 50, 24));

        // A clock that went back (another source of times) is not a double tap.
        Equal(1, taps.Press(1000, 90, 50, 24));
    }

    [Test]
    public void TextBox_Tap_DoubleTap_LongPress_AsTheBackendsSendThem()
    {
        var box = new TextBox { Width = 260, FontSize = 18, Text = "alpha beta gamma" };
        var page = new StackPanel { Children = { box, new Border { Height = 100 } } };
        HeadlessWindow window = Host(page, 300, 200);
        var root = (Visual)PresentationSource.FromVisual(box).RootVisual;
        Point onBeta = WordCenter(box, "beta");
        var finger = new Finger(window, root);
        int menus = 0;
        box.AddHandler(FrameworkElement.ContextMenuOpeningEvent, new ContextMenuEventHandler((s, e) => menus++), handledEventsToo: true);

        // The press on a text box is held back: no scrollable area (the text fits, nothing around scrolls), but a
        // context menu for the long press.
        True(TouchScrollTarget.Find(root, onBeta, 1, null) is null, "a single-line box that fits does not pan");
        True(TouchHitTest.HasContextMenu(root, onBeta), "a text box holds the press back for its context menu");

        // A tap places the caret (and focuses the box).
        int t = Environment.TickCount - 100_000;
        finger.Tap(onBeta, t, 70);
        True(box.IsKeyboardFocused, "a tap focuses the text box");
        True(box.SelectionLength == 0 && box.CaretIndex is >= 6 and <= 10, $"a tap places the caret in the word (caret {box.CaretIndex})");

        // A double tap selects the word, also when the second release arrives late (UIKit busy with the keyboard).
        t += 5_000;
        finger.Tap(onBeta, t, 70);
        finger.Tap(onBeta, t + 110, 500);
        Equal("beta", box.SelectedText.Trim());

        // The same taps with the presses timed by their releases (as before): two single taps, no word.
        box.Select(0, 0);
        t += 5_000;
        finger.Tap(onBeta, t, 70, pressAtRelease: true);
        finger.Tap(onBeta, t + 110, 500, pressAtRelease: true);
        True(box.SelectionLength == 0, "counted from the releases, the late second release made two single taps");

        // A long press keeps the selection and opens the context menu (a right click at the finger).
        t += 5_000;
        finger.Tap(onBeta, t, 70);
        finger.Tap(onBeta, t + 110, 60);
        Equal("beta", box.SelectedText.Trim());
        // (Something to paste: without a platform clipboard the headless one has no data object until something is
        // copied, and the menu's Paste asks for it.)
        Clipboard.SetText("from the test");
        t += 5_000;
        finger.LongPress(onBeta, t);
        True(menus == 1 && PopupOpen(), $"a long press opens the text box's context menu ({menus} opening, popup {PopupOpen()})");
        Equal("beta", box.SelectedText.Trim());
        CloseMenus();
        CloseWindows();
    }

    [Test]
    public void MultiLineTextBox_PanScrollsItsText_ThenThePage_TapStillPlacesTheCaret()
    {
        var notes = new TextBox { Height = 80, Width = 260, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        notes.Text = string.Join("\n", Enumerable.Range(0, 40).Select(i => "Line " + i));
        var page = new ScrollViewer { Content = new StackPanel { Children = { notes, new Border { Height = 600 } } } };
        HeadlessWindow window = Host(page, 300, 200);
        var root = (Visual)PresentationSource.FromVisual(notes).RootVisual;
        ScrollViewer text = Descendant<ScrollViewer>(notes);
        Point at = PointIn(notes, new Point(40, 30));
        var finger = new Finger(window, root);

        True(TouchScrollTarget.Find(root, at, 1, null) is not null, "a multi-line box with more text than it shows pans");
        True(TouchHitTest.HasContextMenu(root, at), "and holds the press back for its context menu");

        // A tap places the caret, as in a box that does not pan.
        int t = Environment.TickCount - 50_000;
        finger.Tap(at, t, 70);
        True(notes.IsKeyboardFocused && notes.SelectionLength == 0, "a tap focuses the box and places the caret");
        int caret = notes.CaretIndex;
        True(caret > 0, $"the caret is where the finger was ({caret})");

        // A pan (moved past the slop at once) scrolls the text; no selection is dragged.
        finger.Pan(at, 0, -2000, t + 1000);
        True(text.VerticalOffset > 0, $"the pan scrolls the box's text ({text.VerticalOffset})");
        Near(text.ScrollableHeight, text.VerticalOffset, 1);
        True(notes.SelectionLength == 0, "a pan does not select");

        // The box is at its end: the next pan goes to the page.
        finger.Pan(at, 0, -60, t + 3000);
        True(page.VerticalOffset > 40, $"the next pan scrolls the page ({page.VerticalOffset})");
        CloseWindows();
    }

    private static bool PopupOpen() => Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible);

    private static void CloseMenus()
    {
        foreach (HeadlessWindow w in Windowing.Windows.ToArray())
        {
            if (w.Kind == PlatformWindowKind.Popup && w.IsVisible)
            {
                w.KeyDown(0x1B);
                w.KeyUp(0x1B);
            }
        }

        DoEvents();
    }

    private static Point WordCenter(TextBox box, string word)
    {
        int index = box.Text.IndexOf(word, StringComparison.Ordinal);
        Rect first = box.GetRectFromCharacterIndex(index);
        Rect last = box.GetRectFromCharacterIndex(index + word.Length);
        return PointIn(box, new Point((first.Left + last.Left) / 2, (first.Top + first.Bottom) / 2));
    }

    private static T Descendant<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found || (found = Descendant<T>(child)) is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// The first finger as the touch-first backends turn it into the mouse (their <c>TouchInput</c>), from the shared
    /// decisions: over a scrollable area or an element with a context menu the press is held back; lifted, it is a
    /// click sent with the time the finger went down; moved past the slop before the long press time, a pan; held
    /// still for the context menu's time, a right click.
    /// </summary>
    private sealed class Finger
    {
        private const double Slop = 8;
        private readonly HeadlessWindow _window;
        private readonly Visual _root;
        private readonly TouchPress _press = new();
        private readonly TouchTaps _taps = new();

        internal Finger(HeadlessWindow window, Visual root)
        {
            _window = window;
            _root = root;
        }

        private bool HeldBack(Point at) => TouchScrollTarget.Find(_root, at, 1, null) is not null || TouchHitTest.HasContextMenu(_root, at);

        // A tap: down at a time, up after a while (when the backend got the release).
        internal void Tap(Point at, int down, int heldMs, bool pressAtRelease = false)
        {
            _press.Down(down, at.X, at.Y);
            True(HeldBack(at), "the press is held back");
            int up = down + heldMs;
            int clicks = _taps.Press(pressAtRelease ? up : down, at.X, at.Y, 24);
            int pressTime = pressAtRelease ? up : down;
            _window.Pointer(PointerEventKind.Move, at.X, at.Y, PointerButton.None, 0, pressTime);
            _window.Pointer(PointerEventKind.ButtonDown, at.X, at.Y, PointerButton.Left, clicks, pressTime);
            _window.Pointer(PointerEventKind.ButtonUp, at.X, at.Y, PointerButton.Left, 1, up);
            _window.Pointer(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, up);
            DoEvents();
        }

        // Held still for the context menu's time: a right click at the finger (the press was never sent).
        internal void LongPress(Point at, int down)
        {
            _press.Down(down, at.X, at.Y);
            True(HeldBack(at), "the press is held back");
            int due = down + TouchPress.ContextMenuMs;
            True(_press.IsContextMenuDue(due), "held still: the context menu is due");
            _window.Pointer(PointerEventKind.Move, at.X, at.Y, PointerButton.None, 0, due);
            _window.Pointer(PointerEventKind.ButtonDown, at.X, at.Y, PointerButton.Right, 1, due);
            _window.Pointer(PointerEventKind.ButtonUp, at.X, at.Y, PointerButton.Right, 1, due);
            DoEvents();
        }

        // Moved past the slop at once (not held): a pan of the scrollable area found where the finger went down.
        internal void Pan(Point at, double dx, double dy, int down, int steps = 10)
        {
            _press.Down(down, at.X, at.Y);
            TouchScrollTarget target = TouchScrollTarget.Find(_root, at, 1, null);
            True(target is not null, "a scrollable area under the finger");
            int time = down + 16;
            double x = at.X + (dx / steps);
            double y = at.Y + (dy / steps);
            True(_press.Move(time, x, y, Slop) || Math.Abs(dx / steps) + Math.Abs(dy / steps) <= Slop, "moved");
            True(!_press.IsHeld(time), "not held: a pan, not a drag");
            target.Begin(dx / steps, dy / steps);
            double lastX = x;
            double lastY = y;
            for (int i = 2; i <= steps; i++)
            {
                time += 16;
                x = at.X + (dx * i / steps);
                y = at.Y + (dy * i / steps);
                _press.Move(time, x, y, Slop);
                target.ScrollBy(lastX - x, lastY - y);
                lastX = x;
                lastY = y;
                DoEvents();
            }

            target.End();
            DoEvents();
        }
    }
}
