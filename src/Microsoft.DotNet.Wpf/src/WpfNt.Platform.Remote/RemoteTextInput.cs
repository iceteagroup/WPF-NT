// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Platform.Mobile;
using Point = System.Windows.Point;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The soft keyboard of phones and tablets in the page (as the browser backend, docs/WASM.md, "Touch and the soft keyboard"). It follows the
/// keyboard focus as on the Android and iOS backends: shown for a text box, password box, rich text box or the text of
/// an editable combo box that is enabled and not read-only, hidden otherwise; its kind comes from the element's
/// <see cref="InputScope"/> (numbers, telephone, e-mail, URL). A mobile browser opens the keyboard only for a focus made
/// inside the user's gesture, which .NET code never runs in (the loop reads the events later): when a finger goes down
/// the backend tells the page whether what is under it takes text, and the page focuses its input for the keyboard
/// synchronously when that finger is lifted (wpf-nt.js, setTouchTarget). A quick tap on a far link lifts before that
/// answer comes: each window also tells the page where its elements that take text are (<see cref="UpdateTextAreas"/>,
/// setTextAreas), and the page decides on the lift itself. The keyboard calls carry the touch ups the server has applied
/// (<see cref="RemoteTouchInput.TouchUps"/>): the page ignores a close decided before the server saw the tap that opened
/// the keyboard. When the visible part of the page gets smaller (the keyboard opened) the focused element is brought
/// into view.
/// </summary>
internal static class RemoteTextInput
{
    private static bool s_registered;
    private static IInputElement? s_focused;
    private static double s_pageHeight;

    /// <summary>What the page's input asks the keyboard for: inputmode, enterkeyhint, autocapitalize.</summary>
    internal readonly record struct KeyboardKind(string Mode, string Hint, string Capitalize);

    /// <summary>Follows the keyboard focus (class handlers; UI thread, once).</summary>
    internal static void Register()
    {
        if (s_registered)
        {
            return;
        }

        s_registered = true;
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), true);
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), true);
    }

    private static void OnFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Not on the remote backend (another platform runs in this process, as in the tests): nothing to tell a page.
        if (!ReferenceEquals(sender, e.Source) || RemoteInterop.Remote is null)
        {
            return;
        }

        // One focus change raises LostKeyboardFocus on the old element and GotKeyboardFocus on the new one: once.
        IInputElement? focused = Keyboard.FocusedElement;
        if (ReferenceEquals(focused, s_focused))
        {
            return;
        }

        s_focused = focused;
        KeyboardKind? kind = focused is DependencyObject d ? Describe(d) : null;
        if (RemotePlatform.TraceEnabled)
        {
            RemotePlatform.Trace($"keyboard focus {focused?.GetType().Name ?? "none"}: {(kind is { } k ? k.Mode : "no keyboard")}");
        }

        RemoteInterop.SetKeyboard(kind is not null, kind?.Mode ?? string.Empty, kind?.Hint ?? string.Empty, kind?.Capitalize ?? string.Empty, RemoteTouchInput.TouchUps);
    }

    /// <summary>Where a window's elements that take text are: x, y, width, height each (CSS pixels of its canvas), and inputmode, enterkeyhint each.</summary>
    internal readonly record struct TextAreas(int[] Rects, string[] Modes)
    {
        internal static readonly TextAreas None = new([], []);

        internal bool SameAs(TextAreas other) => Rects.AsSpan().SequenceEqual(other.Rects) && Modes.AsSpan().SequenceEqual(other.Modes);
    }

    /// <summary>
    /// Tells the page, for each window whose list changed, where its elements that take text are (UI thread, when the
    /// composition commits a frame's changes: the visual tree is not walked on the render thread). The page opens the
    /// keyboard when a tap lifts on one, inside the user's gesture, without waiting for the server's answer to the touch
    /// (docs/REMOTE.md, "Input").
    /// </summary>
    internal static void UpdateTextAreas(RemotePlatform platform)
    {
        if (!platform.IsUiThread)
        {
            return;
        }

        foreach (RemoteWindow window in platform.Windows)
        {
            if (window.IsDisposed)
            {
                continue;
            }

            TextAreas areas = TextAreas.None;
            if (window.IsVisible && window.IsEnabled && window.Client is PresentationSource { IsDisposed: false, RootVisual: Visual root } && root.CheckAccess())
            {
                double css = platform.Scale > 0 && window.Scale > 0 ? window.Scale / platform.Scale : 1;
                areas = Collect(root, css, window.ClientSize.Width / (window.Scale > 0 ? window.Scale : 1), window.ClientSize.Height / (window.Scale > 0 ? window.Scale : 1));
            }

            if (!areas.SameAs(window.TextAreas))
            {
                window.TextAreas = areas;
                RemoteInterop.SetTextAreas(window.Id, areas.Rects, areas.Modes);
            }
        }
    }

    /// <summary>
    /// The elements that take text under a root visual of this size (logical units), as <see cref="EditableAt"/> and
    /// <see cref="Describe"/> see them (visible, enabled text boxes that are not read-only, password boxes): their visible
    /// bounds in CSS pixels (logical units times <paramref name="css"/>), clipped by the scroll viewers around them.
    /// </summary>
    internal static TextAreas Collect(Visual root, double css, double width, double height)
    {
        var rects = new List<int>();
        var modes = new List<string>();
        Walk(root, new Rect(0, 0, width, height));
        return rects.Count == 0 ? TextAreas.None : new TextAreas([.. rects], [.. modes]);

        void Walk(DependencyObject d, Rect clip)
        {
            if (d is UIElement { IsVisible: false } or UIElement { IsHitTestVisible: false })
            {
                return;
            }

            if (d is TextBoxBase or PasswordBox)
            {
                if (Describe(d) is { } kind && Bounds((UIElement)d) is { IsEmpty: false } bounds)
                {
                    bounds.Intersect(clip);
                    if (!bounds.IsEmpty && bounds.Width >= 1 && bounds.Height >= 1)
                    {
                        int left = (int)Math.Floor(bounds.Left * css), top = (int)Math.Floor(bounds.Top * css);
                        rects.AddRange([left, top, (int)Math.Ceiling(bounds.Right * css) - left, (int)Math.Ceiling(bounds.Bottom * css) - top]);
                        modes.AddRange([kind.Mode, kind.Hint]);
                    }
                }

                return;
            }

            if (d is UIElement { ClipToBounds: true } or ScrollContentPresenter && Bounds((UIElement)d) is { IsEmpty: false } own)
            {
                clip.Intersect(own);
                if (clip.IsEmpty)
                {
                    return;
                }
            }

            if (d is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                int count = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < count; i++)
                {
                    Walk(VisualTreeHelper.GetChild(d, i), clip);
                }
            }
        }

        // An element's bounds in logical units of the root.
        Rect Bounds(UIElement element)
        {
            Rect r = new(element.RenderSize);
            return element == root ? r : element.TransformToAncestor(root) is { } transform ? transform.TransformBounds(r) : Rect.Empty;
        }
    }

    /// <summary>Tells the page what the finger now down (pointer id) is on: something that takes text (its keyboard), or not (null).</summary>
    internal static void SetTouchTarget(int id, KeyboardKind? kind) =>
        RemoteInterop.SetTouchTarget(id, kind is not null, kind?.Mode ?? string.Empty, kind?.Hint ?? string.Empty);

    /// <summary>The keyboard for the element at a point of a window's root (logical units), or null when it takes no text.</summary>
    internal static KeyboardKind? EditableAt(Visual root, Point point)
    {
        for (DependencyObject? d = TouchHitTest.HitTest(root, point); d is not null; d = TouchHitTest.Parent(d))
        {
            if (d is TextBoxBase or PasswordBox)
            {
                return Describe(d);
            }

            if (d is ButtonBase or Thumb or Window or Popup)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The keyboard an element asks for, or null when it takes no text.</summary>
    internal static KeyboardKind? Describe(DependencyObject element)
    {
        switch (element)
        {
            case PasswordBox password when password.IsEnabled:
                return new KeyboardKind(Mode(password, "text"), "done", "off");
            case TextBoxBase box when box.IsEnabled && !box.IsReadOnly:
                string mode = Mode(box, "text");
                string hint = box.AcceptsReturn ? "enter" : mode == "search" ? "search" : "done";
                string capitalize = mode is "text" && box.AcceptsReturn ? "sentences" : "off";
                return new KeyboardKind(mode, hint, capitalize);
            default:
                return null;
        }
    }

    // inputmode from the element's InputScope (the first name that maps).
    private static string Mode(DependencyObject element, string fallback)
    {
        if (InputMethod.GetInputScope(element) is not { Names: { Count: > 0 } names })
        {
            return fallback;
        }

        foreach (object name in names)
        {
            if (name is not InputScopeName scope)
            {
                continue;
            }

            string? mode = scope.NameValue switch
            {
                InputScopeNameValue.Number or InputScopeNameValue.Digits or InputScopeNameValue.NumberFullWidth
                    or InputScopeNameValue.DateDay or InputScopeNameValue.DateMonth or InputScopeNameValue.DateYear
                    or InputScopeNameValue.TimeHour or InputScopeNameValue.TimeMinorSec => "numeric",
                InputScopeNameValue.CurrencyAmount or InputScopeNameValue.CurrencyAmountAndSymbol => "decimal",
                InputScopeNameValue.TelephoneNumber or InputScopeNameValue.TelephoneLocalNumber or InputScopeNameValue.TelephoneAreaCode
                    or InputScopeNameValue.TelephoneCountryCode => "tel",
                InputScopeNameValue.EmailSmtpAddress or InputScopeNameValue.EmailUserName => "email",
                InputScopeNameValue.Url => "url",
                InputScopeNameValue.Default => null,
                _ => "text",
            };
            if (mode is not null)
            {
                return mode;
            }
        }

        return fallback;
    }

    /// <summary>
    /// The page's visible height changed (CSS pixels): when it got smaller (the soft keyboard opened) the focused element
    /// is brought into view once the layout has followed.
    /// </summary>
    internal static void PageHeightChanged(double height)
    {
        double previous = s_pageHeight;
        s_pageHeight = height;
        if (previous <= 0 || height >= previous || Keyboard.FocusedElement is not FrameworkElement element || Describe(element) is null)
        {
            return;
        }

        element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (ReferenceEquals(Keyboard.FocusedElement, element) && element.IsVisible)
            {
                element.BringIntoView();
            }
        }));
    }
}
