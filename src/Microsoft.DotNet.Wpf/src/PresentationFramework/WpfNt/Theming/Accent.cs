// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfNt.Theming
{
    /// <summary>
    /// The application's accent color: replaces the system's accent in <see cref="SystemColors.AccentColor"/>,
    /// <see cref="SystemColors.AccentColorLight1"/> ... <see cref="SystemColors.AccentColorDark3"/> (and their brushes
    /// and keys) and so in the Fluent theme, live.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Setting <see cref="Color"/> takes the path a change of the system's accent takes: the system color caches are
    /// cleared and every resource reference to a system color is refreshed, so the theme's references to the accent,
    /// static ones included (a <see cref="System.Windows.Controls.ListBox"/>'s selection, a checked
    /// <see cref="System.Windows.Controls.CheckBox"/>, a <see cref="System.Windows.Controls.Slider"/>'s thumb), use the
    /// new accent too. Overriding a few accent brushes in the application's resources does not reach those static
    /// references. The lighter and darker shades are derived from the color by HSL lightness, with the steps of
    /// Windows 11's default palette.
    /// </para>
    /// <para>
    /// Null (the default) follows the system's accent: WPF's behavior. The Android and iOS themes have palettes of their
    /// own (Material 3's primary, iOS's tint) and do not use the accent.
    /// </para>
    /// </remarks>
    public static class Accent
    {
        private static Color? s_color;

        /// <summary>
        /// Gets or sets the application's accent color (its alpha is ignored), or null to follow the system's accent
        /// (the default). Set on the application's thread (or it is applied there).
        /// </summary>
        public static Color? Color
        {
            get => s_color;
            set
            {
                if (s_color == value)
                {
                    return;
                }

                s_color = value;
                AccentColorHelper.Override = value;
                Dispatcher dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is null || dispatcher.CheckAccess())
                {
                    SystemResources.OnAccentColorOverrideChanged();
                }
                else
                {
                    dispatcher.Invoke(SystemResources.OnAccentColorOverrideChanged);
                }

                Changed?.Invoke(null, EventArgs.Empty);
            }
        }

        /// <summary>Raised after <see cref="Color"/> changed and was applied.</summary>
        public static event EventHandler Changed;
    }
}
