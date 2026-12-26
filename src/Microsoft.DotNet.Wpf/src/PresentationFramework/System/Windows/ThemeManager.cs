// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Win32;
using System.Linq;
using System.Threading;
using System.Windows.Appearance;
using System.Windows.Navigation;

namespace System.Windows;

internal static class ThemeManager
{
    #region Internal Methods

    internal static void OnSystemThemeChanged()
    {
        if (IsFluentThemeEnabled)
        {
            SkipAppThemeModeSyncing = true;

            try
            {

                bool useLightColors = GetUseLightColors(Application.Current.ThemeMode);

                FluentThemeState newFluentThemeState = new FluentThemeState(Application.Current.ThemeMode.Value, useLightColors);

                if (s_currentFluentThemeState != newFluentThemeState)
                {
                    AddOrUpdateThemeResources(Application.Current.Resources, GetThemeDictionary(Application.Current.ThemeMode));
                }
                
                foreach (Window window in Application.Current.Windows)
                {
                    if (window.ThemeMode == ThemeMode.None)
                    {
                        ApplyStyleOnWindow(window, useLightColors);
                    }
                    else
                    {
                        ApplyFluentOnWindow(window);
                    }
                }

                s_currentFluentThemeState = newFluentThemeState;
            }
            finally
            {
                SkipAppThemeModeSyncing = false;
                ApplicationThemeApplied?.Invoke(); // WPF NT
            }

        }
        else
        {
            foreach (Window window in FluentEnabledWindows)
            {
                if (window == null || window.IsDisposed)
                    continue;

                if (window.ThemeMode == ThemeMode.None)
                {
                    RemoveFluentFromWindow(window);
                }
                else
                {
                    ApplyFluentOnWindow(window);
                }
            }
        }
    }

    // WPF NT: the application whose ThemeMode changed is passed in (its setter's 'this') rather than read from
    // Application.Current, which can be null while that setter runs (after the application shut down).
    internal static void OnApplicationThemeChanged(Application application, ThemeMode oldThemeMode, ThemeMode newThemeMode)
    {
        ArgumentNullException.ThrowIfNull(application);
        SkipAppThemeModeSyncing = true;

        try
        {
            if (newThemeMode == ThemeMode.None)
            {
                if (oldThemeMode != newThemeMode)
                {
                    RemoveFluentFromApplication(application);
                    s_currentFluentThemeState = new FluentThemeState("None", false);
                }
                return;
            }

            bool useLightColors = GetUseLightColors(newThemeMode);
            AddOrUpdateThemeResources(application.Resources, GetThemeDictionary(newThemeMode));

            foreach (Window window in application.Windows)
            {
                // Replace this with a check for the window theme
                if (!FluentEnabledWindows.HasItem(window))
                {
                    ApplyStyleOnWindow(window, useLightColors);
                }
            }

            s_currentFluentThemeState = new FluentThemeState(newThemeMode.Value, useLightColors);
        }
        finally
        {
            SkipAppThemeModeSyncing = false;
            ApplicationThemeApplied?.Invoke();
        }
    }

    /// <summary>
    /// WPF NT: raised when the application's theme changed (its ThemeMode, or the system's light and dark setting it
    /// follows): WpfNt.Modern's ThemeDictionaries exchange their resources.
    /// </summary>
    internal static event Action ApplicationThemeApplied;

    /// <summary>WPF NT: whether the application's theme is a dark one.</summary>
    internal static bool IsApplicationDark => Application.Current is { } application && !GetUseLightColors(application.ThemeMode);

    internal static void OnWindowThemeChanged(Window window, ThemeMode oldThemeMode, ThemeMode newThemeMode)
    {
        if (newThemeMode == ThemeMode.None)
        {
            if (newThemeMode != oldThemeMode)
            {
                RemoveFluentFromWindow(window);
            }
            return;
        }

        ApplyFluentOnWindow(window);
    }

    internal static bool SyncApplicationThemeMode()
    {
        ThemeMode themeMode = GetThemeModeFromResourceDictionary(Application.Current.Resources);

        // WPF NT: "Android" (following the system) and "Native" load the same dictionaries as other modes.
        if (Application.Current.ThemeMode != themeMode && !IsSameThemeDictionary(Application.Current.ThemeMode, themeMode))
        {
            Application.Current.ThemeMode = themeMode;
            return themeMode == ThemeMode.None ? false : true;
        }
        
        return false;
    }

    internal static void SyncWindowThemeMode(Window window)
    {
        ThemeMode themeMode = GetThemeModeFromResourceDictionary(window.Resources);

        // WPF NT: "Android" (following the system) and "Native" load the same dictionaries as other modes.
        if(window.ThemeMode != themeMode && !IsSameThemeDictionary(window.ThemeMode, themeMode))
        {
            window.ThemeMode = themeMode;
        }
    }

    internal static void ApplyStyleOnWindow(Window window)
    {
        if (!IsFluentThemeEnabled && window.ThemeMode == ThemeMode.None)
            return;

        bool useLightColors;

        if (window.ThemeMode != ThemeMode.None)
        {
            useLightColors = GetUseLightColors(window.ThemeMode);
        }
        else
        {
            useLightColors = GetUseLightColors(Application.Current.ThemeMode);
        }

        ApplyStyleOnWindow(window, useLightColors);
    }

    internal static bool IsValidThemeMode(ThemeMode themeMode)
    {
        return themeMode == ThemeMode.None
                    || themeMode == ThemeMode.Light
                    || themeMode == ThemeMode.Dark
                    || themeMode == ThemeMode.System
                    // WPF NT: the WPF NT themes, registered theme families and the native theme.
                    || Array.IndexOf(WpfNtThemeModes, themeMode.Value) >= 0;
    }

    internal static ResourceDictionary GetThemeDictionary(ThemeMode themeMode)
    {
        if (themeMode == ThemeMode.None)
            return null;

        // WPF NT: the Android, iOS, Bootstrap, Breeze and Neumorphic themes are one dictionary per variant. Breeze following the
        // system on KDE Plasma takes the colors of the user's color scheme (kdeglobals).
        (string family, string variant) = ResolveThemeMode(themeMode);
        if (family != "Fluent")
        {
            // ResolveThemeMode found the family; a null here would be a family list changed in between (it only grows).
            WpfNtThemeFamily themeFamily = GetThemeFamily(family)
                ?? throw new InvalidOperationException($"WPF NT: the theme family '{family}' of ThemeMode '{themeMode.Value}' is not registered.");
            var dictionary = new ResourceDictionary() { Source = new Uri(GetUseLightColors(themeMode) ? themeFamily.LightUri : themeFamily.DarkUri, UriKind.Absolute) };
            if (GetKdeColorScheme(family, variant) is { } scheme)
            {
                MS.Internal.WpfNt.Windows.KdeColorScheme.Apply(dictionary, scheme);
            }

            return dictionary;
        }

        if ( SystemParameters.HighContrast)
        {
            return new ResourceDictionary() { Source = new Uri(FluentThemeResourceDictionaryUri + "Fluent.HC.xaml", UriKind.Absolute) };
        }

        // WPF NT: the Fluent dictionaries tell the modern controls (WpfNt.Modern) their palette, as the WPF NT themes'
        // own dictionaries do: the bool resource "ModernTheme.IsDark" (added below).

        ResourceDictionary rd = null;
        bool useLightColors = GetUseLightColors(themeMode);
        
        if (variant == "System")
        {
            rd = new ResourceDictionary() { Source = new Uri(FluentThemeResourceDictionaryUri + "Fluent.xaml", UriKind.Absolute) };

            var colorFileName = useLightColors ? "Light.xaml" : "Dark.xaml";
            Uri dictionaryUri = new Uri(FluentColorDictionaryUri + colorFileName, UriKind.Absolute);
            rd.MergedDictionaries.Insert(0, new ResourceDictionary() { Source = dictionaryUri });            
        }
        else
        {
            var themeFileName = useLightColors ? "Fluent.Light.xaml" : "Fluent.Dark.xaml";
            rd = new ResourceDictionary() { Source = new Uri(FluentThemeResourceDictionaryUri + themeFileName, UriKind.Absolute) };
        }

        rd[ModernThemeIsDarkKey] = !useLightColors;
        return rd;
    }

    internal static bool IsFluentThemeDictionaryIncluded()
    {
        return Application.Current != null && LastIndexOfFluentThemeDictionary(Application.Current.Resources) != -1;
    }

    #endregion


    #region Private Methods

    private static void RemoveFluentFromApplication(Application application)
    {
        if (application == null)
            return;

        IEnumerable<int> indices = FindAllFluentThemeResourceDictionaryIndices(application.Resources);

        foreach (int index in indices)
        {
            application.Resources.MergedDictionaries.RemoveAt(index);
        }

        foreach (Window window in application.Windows)
        {
            if (!FluentEnabledWindows.HasItem(window))
            {
                RemoveStyleFromWindow(window);
            }
        }
    }

    private static void RemoveFluentFromWindow(Window window)
    {
        if (window == null || window.IsDisposed)
            return;

        IEnumerable<int> indices = FindAllFluentThemeResourceDictionaryIndices(window.Resources);

        foreach (int index in indices)
        {
            window.Resources.MergedDictionaries.RemoveAt(index);
        }

        RemoveStyleFromWindow(window);
        FluentEnabledWindows.Remove(window);
    }

    private static void ApplyFluentOnWindow(Window window)
    {
        if (window == null || window.IsDisposed)
            return;

        bool useLightColors = GetUseLightColors(window.ThemeMode);
        AddOrUpdateThemeResources(window.Resources, GetThemeDictionary(window.ThemeMode));
        ApplyStyleOnWindow(window, useLightColors);

        if (!FluentEnabledWindows.HasItem(window))
        {
            FluentEnabledWindows.Add(window);
        }
    }

    private static void RemoveStyleFromWindow(Window window)
    {
        if (window == null || window.IsDisposed)
            return;

        if (IsFluentThemeEnabled || window.ThemeMode != ThemeMode.None)
        {
            bool useLightColors = GetUseLightColors(Application.Current.ThemeMode);
            window.SetImmersiveDarkMode(!useLightColors);
            WindowBackdropManager.SetBackdrop(window, WindowBackdropType.MainWindow);
        }
        else
        {
            // TODO : Remove the styles from windows which have BackdropDisabledWidowStyle
            window.SetImmersiveDarkMode(false);
            WindowBackdropManager.SetBackdrop(window, WindowBackdropType.None);
        }

    }

    private static void ApplyStyleOnWindow(Window window, bool useLightColors)
    {
        if (window == null || window.IsDisposed)
            return;

        // We only apply Style on window, if the Window.Style has not already been set to avoid overriding users setting. 
        if (window.Style == null)
        {
            if(window is NavigationWindow)
            {
                window.SetResourceReference(FrameworkElement.StyleProperty, typeof(NavigationWindow));
            }
            else
            {
                window.SetResourceReference(FrameworkElement.StyleProperty, typeof(Window));
            }            
        }

        window.SetImmersiveDarkMode(!useLightColors);

        // WPF NT: the Android, iOS, Bootstrap, Breeze and Neumorphic themes paint an opaque window background (no Mica backdrop).
        ThemeMode windowThemeMode = window.ThemeMode != ThemeMode.None ? window.ThemeMode : Application.Current?.ThemeMode ?? ThemeMode.None;
        if (ResolveThemeMode(windowThemeMode).Family != "Fluent")
        {
            WindowBackdropManager.SetBackdrop(window, WindowBackdropType.None);
        }
        else if (SystemParameters.HighContrast)
        {
            WindowBackdropManager.SetBackdrop(window, WindowBackdropType.None);
        }
        else
        {
            WindowBackdropManager.SetBackdrop(window, WindowBackdropType.MainWindow);
        }
    }

    #endregion


    #region Internal Properties

    internal static bool IsFluentThemeEnabled
    {
        get
        {
            if (Application.Current == null)
                return false;
            return Application.Current.ThemeMode != ThemeMode.None;
        }
    }

    internal static bool SkipAppThemeModeSyncing { get; set; } = false;

    internal static bool IgnoreWindowResourcesChange { get; set; } = false;

    internal const double DefaultFluentFontSizeFactor = 14.0 / 12.0 ;

    internal static WindowCollection FluentEnabledWindows { get; set; } = new WindowCollection();

    #endregion


    #region Helper Methods

    private static bool GetUseLightColors(ThemeMode themeMode)
    {
        // Is this needed ?
        if (themeMode == ThemeMode.None)
        {
            return true;
        }

        // Do we need to add a check for ThemeMode.None theme?
        // WPF NT: "Android.Light", "iOS.Light"... name their variant; "Android", "iOS" and "Native" follow the system
        // (Breeze on KDE Plasma: the user's color scheme).
        (string family, string variant) = ResolveThemeMode(themeMode);
        if (GetKdeColorScheme(family, variant) is { } scheme)
        {
            return MS.Internal.WpfNt.Windows.KdeColorScheme.IsLight(scheme);
        }

        return variant == "Light" || (variant == "System" && IsSystemThemeLight());
    }

    private static ThemeMode GetThemeModeFromResourceDictionary(ResourceDictionary rd)
    {
        ThemeMode themeMode = ThemeMode.None;

        if (rd == null)
            return themeMode;

        int index = LastIndexOfFluentThemeDictionary(rd);

        if (index != -1)
        {
            themeMode = GetThemeModeFromSourceUri(rd.MergedDictionaries[index].Source);
        }

        return themeMode;
    }

    private static ThemeMode GetThemeModeFromSourceUri(Uri source)
    {
        if (source == null)
            return ThemeMode.None;

        string sourceString = source.ToString();

        // WPF NT: the dictionaries of the WPF NT themes and of registered theme families.
        foreach (WpfNtThemeFamily family in Volatile.Read(ref s_themeFamilies))
        {
            if (family.Matches(sourceString, out bool dark))
            {
                return new ThemeMode(family.Name + (dark ? ".Dark" : ".Light"));
            }
        }

        if (sourceString.EndsWith(FluentLightDictionary, StringComparison.OrdinalIgnoreCase))
        {
            return ThemeMode.Light;
        }
        else if (sourceString.EndsWith(FluentDarkDictionary, StringComparison.OrdinalIgnoreCase))
        {
            return ThemeMode.Dark;
        }
        else
        {
            return ThemeMode.System;
        }
    }

    private static void AddOrUpdateThemeResources(ResourceDictionary rd, ResourceDictionary newDictionary)
    {
        if (rd == null)
            return;

        ArgumentNullException.ThrowIfNull(newDictionary);

        int index = LastIndexOfFluentThemeDictionary(rd);

        IgnoreWindowResourcesChange = true;

        if (index >= 0)
        {
            rd.MergedDictionaries[index] = newDictionary;
        }
        else
        {
            rd.MergedDictionaries.Insert(0, newDictionary);
        }

        IgnoreWindowResourcesChange = false;
    }

    private static int LastIndexOfFluentThemeDictionary(ResourceDictionary rd)
    {
        // Throwing here because, here we are passing application or window resources,
        // and even though when the field is null, a new RD is created and returned.
        ArgumentNullException.ThrowIfNull(rd);

        for (int i = rd.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (rd.MergedDictionaries[i].Source != null)
            {
                // WPF NT: or a WPF NT theme dictionary (Android, iOS, Bootstrap, Breeze, Neumorphic).
                if (IsThemeDictionarySource(rd.MergedDictionaries[i].Source))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static IEnumerable<int> FindAllFluentThemeResourceDictionaryIndices(ResourceDictionary rd)
    {
        ArgumentNullException.ThrowIfNull(rd, nameof(rd));

        List<int> indices = new List<int>();

        for (int i = rd.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (rd.MergedDictionaries[i].Source != null)
            {
                // WPF NT: or a WPF NT theme dictionary (Android, iOS, Bootstrap, Breeze, Neumorphic).
                if (IsThemeDictionarySource(rd.MergedDictionaries[i].Source))
                {
                    indices.Add(i);
                }
            }
        }

        return indices;
    }

    private static bool IsSystemThemeLight()
    {
        // WPF NT: the platform's color scheme (on Windows the registry's AppsUseLightTheme, through the Windows
        // backend). A platform without settings (an IPlatform whose SystemSettings is not created yet) is light.
        return global::WpfNt.Platform.PlatformServices.Current?.SystemSettings?.PrefersDarkTheme != true;
    }

    // WPF NT: the theme families ThemeMode selects.

    /// <summary>
    /// The theme family ("Fluent", or a WPF NT theme: "Android", "iOS", "Bootstrap", "Breeze", "Neumorphic") and variant ("System",
    /// "Light" or "Dark") of a theme mode. "Native" is Android on Android, iOS on iOS, iPadOS and Mac Catalyst, Breeze
    /// on KDE Plasma (Linux and the BSDs), and Fluent following the system elsewhere.
    /// </summary>
    internal static (string Family, string Variant) ResolveThemeMode(ThemeMode themeMode)
    {
        string value = themeMode.Value;
        if (value == "Native")
        {
            value = OperatingSystem.IsAndroid() ? "Android"
                : OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ? "iOS"
                : MS.Internal.WpfNt.Windows.KdeColorScheme.IsKdeDesktop() ? "Breeze"
                : "System";
        }

        int dot = value.IndexOf('.');
        string family = dot < 0 ? value : value.Substring(0, dot);
        if (GetThemeFamily(family) is not null)
        {
            return (family, dot < 0 ? "System" : value.Substring(dot + 1));
        }

        return ("Fluent", value);
    }

    // The KDE color scheme that replaces the Breeze palette: Breeze following the system on KDE Plasma, where the
    // user's kdeglobals has a color scheme.
    private static Dictionary<string, Media.Color> GetKdeColorScheme(string family, string variant)
    {
        return family == "Breeze" && variant == "System" && MS.Internal.WpfNt.Windows.KdeColorScheme.IsKdeDesktop()
            ? MS.Internal.WpfNt.Windows.KdeColorScheme.Load()
            : null;
    }

    // The theme family of a name, in its spelling (theme mode values are case-sensitive; ThemeModeConverter maps any case).
    private static WpfNtThemeFamily GetThemeFamily(string family)
    {
        foreach (WpfNtThemeFamily f in Volatile.Read(ref s_themeFamilies))
        {
            if (f.Name == family)
            {
                return f;
            }
        }

        return null;
    }

    /// <summary>The theme family of a name in any case, or null.</summary>
    internal static WpfNtThemeFamily FindThemeFamily(string family)
    {
        foreach (WpfNtThemeFamily f in Volatile.Read(ref s_themeFamilies))
        {
            if (string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase))
            {
                return f;
            }
        }

        return null;
    }

    /// <summary>
    /// Adds a theme family (WpfNt.Theming.ThemeFamilies.Register): its modes become valid and its dictionaries are
    /// found, replaced and removed like those of the WPF NT themes. Registering a family again with the same
    /// dictionaries does nothing.
    /// </summary>
    internal static void RegisterThemeFamily(string name, Uri lightDictionary, Uri darkDictionary)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        {
            throw new ArgumentException($"'{name}' is not a theme family name: a letter followed by letters, digits or underscores.", nameof(name));
        }

        foreach (string reserved in ReservedThemeNames)
        {
            if (string.Equals(name, reserved, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"'{name}' is a theme mode of WPF or WPF NT.", nameof(name));
            }
        }

        var family = new WpfNtThemeFamily(name, lightDictionary.ToString(), darkDictionary.ToString(), folderUri: null);
        lock (s_themeFamiliesLock)
        {
            WpfNtThemeFamily existing = FindThemeFamily(name);
            if (existing is not null)
            {
                if (existing.FolderUri is null && existing.Name == family.Name
                    && string.Equals(existing.LightUri, family.LightUri, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(existing.DarkUri, family.DarkUri, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                throw new InvalidOperationException(existing.FolderUri is null
                    ? $"The theme family '{existing.Name}' is registered with other dictionaries."
                    : $"'{existing.Name}' is a theme family of WPF NT.");
            }

            var families = new List<WpfNtThemeFamily>(s_themeFamilies) { family };
            WpfNtThemeFamily[] array = families.ToArray();
            Volatile.Write(ref s_themeModes, CreateWpfNtThemeModes(array));
            Volatile.Write(ref s_themeFamilies, array);
        }
    }

    /// <summary>The names of the theme families: WPF NT's, then the registered ones.</summary>
    internal static IReadOnlyList<string> ThemeFamilyNames => Array.ConvertAll(Volatile.Read(ref s_themeFamilies), f => f.Name);

    private static bool IsThemeDictionarySource(Uri source)
    {
        string sourceString = source.ToString();
        if (sourceString.StartsWith(FluentThemeResourceDictionaryUri, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (WpfNtThemeFamily family in Volatile.Read(ref s_themeFamilies))
        {
            if (family.Matches(sourceString, out _))
            {
                return true;
            }
        }

        return false;
    }

    // Whether two modes load the same theme dictionary now ("Android" and "Android.Light" with a light system).
    private static bool IsSameThemeDictionary(ThemeMode current, ThemeMode found)
    {
        if (current == ThemeMode.None || found == ThemeMode.None || !IsValidThemeMode(current))
        {
            return false;
        }

        (string currentFamily, string currentVariant) = ResolveThemeMode(current);
        (string foundFamily, string foundVariant) = ResolveThemeMode(found);
        if (currentFamily != foundFamily)
        {
            return false;
        }

        return currentFamily == "Fluent"
            ? currentVariant == foundVariant
            : GetUseLightColors(current) == GetUseLightColors(found);
    }

    #endregion


    #region Private Fields
    // WPF NT: the theme families of WPF NT and their assemblies. Each has the modes "<Family>" (following the system),
    // "<Family>.Light" and "<Family>.Dark", and the dictionaries Themes/<Family>.Light.xaml and Themes/<Family>.Dark.xaml.
    internal static readonly (string Family, string Assembly)[] WpfNtThemeFamilies =
    {
        ("Android", "PresentationFramework.Android"),
        ("iOS", "PresentationFramework.iOS"),
        ("Bootstrap", "PresentationFramework.Bootstrap"),
        ("Breeze", "PresentationFramework.Breeze"),
        ("Neumorphic", "PresentationFramework.Neumorphic"),
    };

    // WPF NT: names a registered theme family cannot have (WPF's theme modes, Native, and the key prefix of the shared
    // desktop styles).
    private static readonly string[] ReservedThemeNames = { "None", "Light", "Dark", "System", "Native", "Fluent", "Theme" };

    // WPF NT: the theme families: WPF NT's, then those registered (WpfNt.Theming.ThemeFamilies), copied on write.
    private static readonly object s_themeFamiliesLock = new object();
    private static WpfNtThemeFamily[] s_themeFamilies = Array.ConvertAll(WpfNtThemeFamilies,
        f => new WpfNtThemeFamily(f.Family, null, null, "pack://application:,,,/" + f.Assembly + ";component/Themes/"));

    // WPF NT: the theme modes of the theme families and the native theme.
    private static string[] s_themeModes = CreateWpfNtThemeModes(s_themeFamilies);

    internal static string[] WpfNtThemeModes => Volatile.Read(ref s_themeModes);

    private static string[] CreateWpfNtThemeModes(WpfNtThemeFamily[] families)
    {
        var modes = new List<string>();
        foreach (WpfNtThemeFamily family in families)
        {
            modes.Add(family.Name);
            modes.Add(family.Name + ".Light");
            modes.Add(family.Name + ".Dark");
        }

        modes.Add("Native");
        return modes.ToArray();
    }

    // WPF NT: a theme family and its dictionaries. WPF NT's own are known by their assembly's Themes folder (every
    // dictionary there), a registered one by its two dictionaries.
    internal sealed class WpfNtThemeFamily
    {
        internal WpfNtThemeFamily(string name, string lightUri, string darkUri, string folderUri)
        {
            Name = name;
            FolderUri = folderUri;
            LightUri = lightUri ?? folderUri + name + ".Light.xaml";
            DarkUri = darkUri ?? folderUri + name + ".Dark.xaml";
        }

        internal string Name { get; }

        internal string LightUri { get; }

        internal string DarkUri { get; }

        // The Themes folder of a WPF NT theme's assembly; null for a registered family.
        internal string FolderUri { get; }

        internal bool Matches(string source, out bool dark)
        {
            if (FolderUri is not null)
            {
                dark = source.EndsWith(".Dark.xaml", StringComparison.OrdinalIgnoreCase);
                return source.StartsWith(FolderUri, StringComparison.OrdinalIgnoreCase);
            }

            dark = string.Equals(source, DarkUri, StringComparison.OrdinalIgnoreCase);
            return dark || string.Equals(source, LightUri, StringComparison.OrdinalIgnoreCase);
        }
    }

    // WPF NT: the key of WpfNt.Modern's ModernTheme.IsDarkResourceKey (a theme's dark palette for the modern controls).
    private const string ModernThemeIsDarkKey = "ModernTheme.IsDark";
    private const string FluentColorDictionaryUri = "pack://application:,,,/PresentationFramework.Fluent;component/Resources/Theme/";
    private const string FluentThemeResourceDictionaryUri = "pack://application:,,,/PresentationFramework.Fluent;component/Themes/";
    private const string RegPersonalizeKeyPath = "HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize";
    private const string FluentLightDictionary = "Fluent.Light.xaml";
    private const string FluentDarkDictionary = "Fluent.Dark.xaml";
    private static FluentThemeState s_currentFluentThemeState = new FluentThemeState("None", false);

    #endregion
}
