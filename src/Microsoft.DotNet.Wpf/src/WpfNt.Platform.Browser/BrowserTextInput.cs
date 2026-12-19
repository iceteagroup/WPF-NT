// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Platform.Mobile;
using Point = System.Windows.Point;

namespace WpfNt.Platform.Browser;

/// <summary>
/// The soft keyboard of phones and tablets in the page (docs/WASM.md, "Touch and the soft keyboard"). It follows the
/// keyboard focus as on the Android and iOS backends: shown for a text box, password box, rich text box or the text of
/// an editable combo box that is enabled and not read-only, hidden otherwise; its kind comes from the element's
/// <see cref="InputScope"/> (numbers, telephone, e-mail, URL). A mobile browser opens the keyboard only for a focus made
/// inside the user's gesture, which .NET code never runs in (the loop reads the events later): when a finger goes down
/// the backend tells the page whether what is under it takes text, and the page focuses its input for the keyboard
/// synchronously when that finger is lifted (wpf-nt.js, setTouchTarget). When the visible part of the page gets
/// smaller (the keyboard opened) the focused element is brought into view.
/// </summary>
internal static class BrowserTextInput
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
        if (!ReferenceEquals(sender, e.Source))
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
        if (BrowserPlatform.TraceEnabled)
        {
            BrowserPlatform.Trace($"keyboard focus {focused?.GetType().Name ?? "none"}: {(kind is { } k ? k.Mode : "no keyboard")}");
        }

        BrowserInterop.SetKeyboard(kind is not null, kind?.Mode ?? string.Empty, kind?.Hint ?? string.Empty, kind?.Capitalize ?? string.Empty);
    }

    /// <summary>Tells the page what the finger now down (pointer id) is on: something that takes text (its keyboard), or not (null).</summary>
    internal static void SetTouchTarget(int id, KeyboardKind? kind) =>
        BrowserInterop.SetTouchTarget(id, kind is not null, kind?.Mode ?? string.Empty, kind?.Hint ?? string.Empty);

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
