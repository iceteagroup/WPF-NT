// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// Mobile behavior: a tap on an empty part of a window (a press nothing handles, outside the focused text editor)
    /// takes the keyboard focus away from a <see cref="TextBoxBase"/> or <see cref="PasswordBox"/>, so the soft
    /// keyboard, which follows the focus, closes. Presses that a control handles (buttons, list items, other text
    /// boxes, which take the focus themselves) and presses inside the focused editor or in popups are left alone.
    /// </summary>
    /// <remarks>
    /// On when the AppContext switch <c>WpfNt.Input.UnfocusEditorOnTapOutside</c> is true: the Android and iOS backends
    /// set it unless the application already did (<c>RuntimeHostConfigurationOption</c> or <c>AppContext.SetSwitch</c>
    /// with <c>false</c> turns it off). Desktop WPF keeps the focus, so it is off elsewhere.
    /// </remarks>
    internal static class TapOutsideEditor
    {
        internal const string SwitchName = "WpfNt.Input.UnfocusEditorOnTapOutside";

        private static bool s_registered;

        /// <summary>Registers the class handler once (first platform window).</summary>
        internal static void EnsureRegistered()
        {
            if (s_registered)
            {
                return;
            }

            s_registered = true;
            EventManager.RegisterClassHandler(typeof(Window), UIElement.MouseDownEvent, new MouseButtonEventHandler(OnMouseDown), handledEventsToo: true);
        }

        private static bool Enabled => AppContext.TryGetSwitch(SwitchName, out bool enabled) && enabled;

        private static void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.Handled || e.ChangedButton != MouseButton.Left || !Enabled)
            {
                return;
            }

            if (Keyboard.FocusedElement is not (TextBoxBase or PasswordBox) || Keyboard.FocusedElement is not DependencyObject editor)
            {
                return;
            }

            // A press inside the focused editor (its template, scroll bars, adorners) keeps the focus.
            for (DependencyObject d = e.OriginalSource as DependencyObject; d is not null; d = Parent(d))
            {
                if (ReferenceEquals(d, editor))
                {
                    return;
                }
            }

            // The focus leaves the editor for its window's focus scope, which keeps no focused element to restore
            // (reactivating the window would otherwise give the editor, and the keyboard, back).
            DependencyObject scope = FocusManager.GetFocusScope(editor);
            Keyboard.ClearFocus();
            if (scope is not null && ReferenceEquals(FocusManager.GetFocusedElement(scope), editor))
            {
                FocusManager.SetFocusedElement(scope, null);
            }
        }

        private static DependencyObject Parent(DependencyObject d) =>
            d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
    }
}
