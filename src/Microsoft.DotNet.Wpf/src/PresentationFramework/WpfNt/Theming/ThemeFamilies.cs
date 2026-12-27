// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;

namespace WpfNt.Theming
{
    /// <summary>
    /// The theme families <see cref="ThemeMode"/> selects: WPF NT's (Android, iOS, Bootstrap, Breeze, Neumorphic) and those an
    /// application registers, such as a custom theme generated from a theme definition (docs/themes/CUSTOM.md).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A registered family works like WPF NT's own: the theme modes <c>"&lt;Name&gt;"</c> (light or dark following the
    /// system setting), <c>"&lt;Name&gt;.Light"</c> and <c>"&lt;Name&gt;.Dark"</c> are valid on
    /// <see cref="Application.ThemeMode"/> and <see cref="Window.ThemeMode"/> (in XAML too, in any case), and the theme
    /// manager merges, replaces and removes its dictionaries as it does Fluent's.
    /// </para>
    /// <para>
    /// Register a family before a theme mode names it: for <c>&lt;Application ThemeMode="MyBrand"&gt;</c> in the
    /// application's constructor, before <c>InitializeComponent</c>. Registration is for the whole process and cannot
    /// be undone.
    /// </para>
    /// </remarks>
    public static class ThemeFamilies
    {
        /// <summary>
        /// Registers a theme family whose dictionaries are <c>Themes/&lt;name&gt;.Light.xaml</c> and
        /// <c>Themes/&lt;name&gt;.Dark.xaml</c> in an assembly
        /// (<c>pack://application:,,,/&lt;assembly&gt;;component/Themes/...</c>): what
        /// <c>eng/WPF-NT/generate-desktop-themes.py --theme</c> writes, compiled as <c>Page</c> items.
        /// </summary>
        /// <param name="name">The family's name: a letter followed by letters, digits or underscores.</param>
        /// <param name="assemblyName">The simple name of the assembly that holds the dictionaries.</param>
        /// <exception cref="ArgumentException">
        /// The name is not valid or is that of a theme mode or theme family of WPF or WPF NT.
        /// </exception>
        /// <exception cref="InvalidOperationException">A family of that name is registered with other dictionaries.</exception>
        public static void Register(string name, string assemblyName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
            string folder = "pack://application:,,,/" + assemblyName.Trim() + ";component/Themes/" + name + ".";
            Register(name, new Uri(folder + "Light.xaml", UriKind.Absolute), new Uri(folder + "Dark.xaml", UriKind.Absolute));
        }

        /// <summary>
        /// Registers a theme family with its light and dark dictionaries: pack URIs of compiled dictionaries
        /// (relative ones, <c>"/MyApp;component/Themes/MyBrand.Light.xaml"</c>, are of the application), or file URIs
        /// of loose XAML.
        /// </summary>
        /// <param name="name">The family's name: a letter followed by letters, digits or underscores.</param>
        /// <param name="lightDictionary">The dictionary of the light variant.</param>
        /// <param name="darkDictionary">The dictionary of the dark variant.</param>
        /// <exception cref="ArgumentException">
        /// The name is not valid or is that of a theme mode or theme family of WPF or WPF NT.
        /// </exception>
        /// <exception cref="InvalidOperationException">A family of that name is registered with other dictionaries.</exception>
        public static void Register(string name, Uri lightDictionary, Uri darkDictionary)
        {
            ArgumentNullException.ThrowIfNull(lightDictionary);
            ArgumentNullException.ThrowIfNull(darkDictionary);
            ThemeManager.RegisterThemeFamily(name, Absolute(lightDictionary), Absolute(darkDictionary));
        }

        /// <summary>Gets whether a theme family of that name (in any case) is registered or is WPF NT's.</summary>
        public static bool IsRegistered(string name) => name is not null && ThemeManager.FindThemeFamily(name) is not null;

        /// <summary>Gets the names of the theme families: WPF NT's, then the registered ones in registration order.</summary>
        public static IReadOnlyList<string> Names => ThemeManager.ThemeFamilyNames;

        private static Uri Absolute(Uri uri) =>
            uri.IsAbsoluteUri ? uri : new Uri(new Uri("pack://application:,,,/", UriKind.Absolute), uri);
    }
}
