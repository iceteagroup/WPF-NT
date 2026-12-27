// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Style classes: <c>m:Classes.Names="primary large"</c> applies the keyed styles of those names to an element, merged
/// in order (a later class's setters win) over the element's own style (its <see cref="FrameworkElement.Style"/>, else its
/// implicit style).
/// </summary>
/// <remarks>
/// <para>
/// For each name, a style keyed <c>TypeName.name</c> (<c>TextBlock.primary</c>) is preferred, else one keyed <c>name</c>;
/// a style whose <see cref="Style.TargetType"/> the element is not is skipped. The styles are looked up from the element
/// (its resources, its ancestors', the application's) when it loads and whenever the names change.
/// </para>
/// <para>
/// The element gets a merged style of its own; its <see cref="FrameworkElement.Style"/> is not changed otherwise, and
/// elements without <c>m:Classes.Names</c> are not affected. Setting <see cref="FrameworkElement.Style"/> afterwards replaces
/// the merged style (the classes apply again over it when the names change).
/// </para>
/// </remarks>
public static class Classes
{
    /// <summary>The class names, separated by spaces.</summary>
    public static readonly DependencyProperty NamesProperty = DependencyProperty.RegisterAttached(
        "Names", typeof(string), typeof(Classes), new PropertyMetadata(null, OnNamesChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(State), typeof(Classes), new PropertyMetadata(null));

    /// <summary>Gets <see cref="NamesProperty"/>.</summary>
    public static string GetNames(DependencyObject element) => (string)element.GetValue(NamesProperty);

    /// <summary>Sets <see cref="NamesProperty"/>.</summary>
    public static void SetNames(DependencyObject element, string value) => element.SetValue(NamesProperty, value);

    /// <summary>Applies the classes of an element again (after its class styles changed in its resources).</summary>
    public static void Refresh(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Apply(element);
    }

    private static void OnNamesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        if (element.GetValue(StateProperty) is not State)
        {
            element.SetValue(StateProperty, new State());
            element.Loaded += (s, _) => Apply((FrameworkElement)s);
        }

        if (element.IsLoaded || element.IsInitialized)
        {
            Apply(element);
        }
    }

    private static void Apply(FrameworkElement element)
    {
        var state = (State)element.GetValue(StateProperty);
        if (state is null)
        {
            return;
        }

        // The element's own style: the one it was given (not ours), else its implicit style.
        Style current = element.Style;
        Style own = current is not null && current != state.Applied ? current
            : current == state.Applied && state.Base is not null ? state.Base
            : element.TryFindResource(element.GetType()) as Style;
        string[] names = (GetNames(element) ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
        {
            if (current == state.Applied && state.Applied is not null)
            {
                if (state.Base is not null && state.Base != element.TryFindResource(element.GetType()))
                {
                    element.Style = state.Base;
                }
                else
                {
                    element.ClearValue(FrameworkElement.StyleProperty);
                }
            }

            state.Applied = null;
            return;
        }

        Type type = element.GetType();
        var merged = new Style(type, own is not null && own.TargetType.IsAssignableFrom(type) ? own : null);
        foreach (string name in names)
        {
            Style style = element.TryFindResource(type.Name + "." + name) as Style ?? element.TryFindResource(name) as Style;
            if (style is null || (style.TargetType is not null && !style.TargetType.IsAssignableFrom(type)))
            {
                continue;
            }

            Copy(style, merged);
        }

        state.Base = own;
        state.Applied = merged;
        element.Style = merged;
    }

    // The setters, triggers and resources of a style and the styles it is based on (the bases first).
    private static void Copy(Style style, Style into)
    {
        if (style.BasedOn is { } basedOn)
        {
            Copy(basedOn, into);
        }

        foreach (SetterBase setterBase in style.Setters)
        {
            into.Setters.Add(setterBase is Setter setter ? new Setter(setter.Property, setter.Value, setter.TargetName) : setterBase);
        }

        foreach (TriggerBase trigger in style.Triggers)
        {
            into.Triggers.Add(trigger);
        }

        foreach (object key in style.Resources.Keys)
        {
            into.Resources[key] = style.Resources[key];
        }
    }

    private sealed class State
    {
        public Style Base { get; set; }

        public Style Applied { get; set; }
    }
}

/// <summary>
/// A boolean visibility for XAML and view models written against one: <c>m:Visible.IsVisible="{Binding HasItems}"</c>.
/// True is <see cref="Visibility.Visible"/>, false <see cref="Visibility.Collapsed"/>; it follows changes of
/// <see cref="UIElement.Visibility"/> too (two-way by default). <see cref="UIElement.Visibility"/> stays the visibility.
/// </summary>
public static class Visible
{
    /// <summary>Whether the element is visible (Visible) or collapsed.</summary>
    public static readonly DependencyProperty IsVisibleProperty = DependencyProperty.RegisterAttached(
        "IsVisible", typeof(bool), typeof(Visible), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsVisibleChanged));

    // Follows the element's Visibility (a binding from it), to update IsVisible.
    private static readonly DependencyProperty WatcherProperty = DependencyProperty.RegisterAttached(
        "Watcher", typeof(VisibilityWatcher), typeof(Visible), new PropertyMetadata(null));

    /// <summary>Gets <see cref="IsVisibleProperty"/>.</summary>
    public static bool GetIsVisible(UIElement element) => (bool)element.GetValue(IsVisibleProperty);

    /// <summary>Sets <see cref="IsVisibleProperty"/>.</summary>
    public static void SetIsVisible(UIElement element, bool value) => element.SetValue(IsVisibleProperty, value);

    private static void OnIsVisibleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        if (element.GetValue(WatcherProperty) is not VisibilityWatcher watcher)
        {
            watcher = new VisibilityWatcher(element);
            element.SetValue(WatcherProperty, watcher);
        }

        if (watcher.Syncing)
        {
            return;
        }

        Visibility wanted = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed;
        if (element.Visibility != wanted)
        {
            element.SetCurrentValue(UIElement.VisibilityProperty, wanted);
        }
    }

    private sealed class VisibilityWatcher : DependencyObject
    {
        private static readonly DependencyProperty VisibilityProperty = DependencyProperty.Register(
            "Visibility", typeof(Visibility), typeof(VisibilityWatcher), new PropertyMetadata(Visibility.Visible, OnVisibilityChanged));

        private readonly UIElement _element;

        public VisibilityWatcher(UIElement element)
        {
            _element = element;
            BindingOperations.SetBinding(this, VisibilityProperty, new Binding(nameof(UIElement.Visibility)) { Source = element });
        }

        public bool Syncing { get; private set; }

        private static void OnVisibilityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var watcher = (VisibilityWatcher)d;
            bool visible = (Visibility)e.NewValue == System.Windows.Visibility.Visible;
            if (GetIsVisible(watcher._element) != visible)
            {
                watcher.Syncing = true;
                try
                {
                    watcher._element.SetCurrentValue(IsVisibleProperty, visible);
                }
                finally
                {
                    watcher.Syncing = false;
                }
            }
        }
    }
}

/// <summary>An alias in a <see cref="ResourceAliases"/> dictionary: its <c>x:Key</c> stands for the resource <see cref="Target"/>.</summary>
public sealed class ResourceAlias
{
    /// <summary>Initializes a new instance of the <see cref="ResourceAlias"/> class.</summary>
    public ResourceAlias()
    {
    }

    /// <summary>Initializes an alias of a resource key.</summary>
    public ResourceAlias(object target) => Target = target;

    /// <summary>Gets or sets the key of the existing resource it stands for.</summary>
    public object Target { get; set; }

    /// <summary>
    /// Gets or sets whether a <see cref="Color"/> target is given as a <see cref="SolidColorBrush"/> of that color, for
    /// brush properties (WPF does not convert a color resource to a brush).
    /// </summary>
    public bool AsBrush { get; set; }

    /// <summary>Gets or sets the opacity of the brush made with <see cref="AsBrush"/>.</summary>
    public double Opacity { get; set; } = 1;
}

/// <summary>
/// Resources of the application that differ in the light and the dark theme: the dictionary of the current one is in its
/// merged dictionaries, and is exchanged when <see cref="Application.ThemeMode"/> or the system's theme changes.
/// </summary>
/// <remarks>
/// <code language="xml"><![CDATA[
/// <ResourceDictionary.MergedDictionaries>
///   <m:ThemeDictionaries>
///     <m:ThemeDictionaries.Light>
///       <ResourceDictionary><SolidColorBrush x:Key="Page" Color="White" /></ResourceDictionary>
///     </m:ThemeDictionaries.Light>
///     <m:ThemeDictionaries.Dark>
///       <ResourceDictionary><SolidColorBrush x:Key="Page" Color="#1A1625" /></ResourceDictionary>
///     </m:ThemeDictionaries.Dark>
///   </m:ThemeDictionaries>
/// </ResourceDictionary.MergedDictionaries>
/// ]]></code>
/// Use <c>{DynamicResource Page}</c>: it follows the theme; <c>{StaticResource Page}</c> takes the value once. Without a
/// <see cref="Application.ThemeMode"/> the light resources are used. A window's own theme mode is not followed.
/// </remarks>
public class ThemeDictionaries : ResourceDictionary
{
    private static readonly List<WeakReference<ThemeDictionaries>> s_all = new();
    private ResourceDictionary _light;
    private ResourceDictionary _dark;
    private ResourceDictionary _current;

    static ThemeDictionaries() => ThemeManager.ApplicationThemeApplied += UpdateAll;

    /// <summary>Initializes a new instance of the <see cref="ThemeDictionaries"/> class.</summary>
    public ThemeDictionaries()
    {
        lock (s_all)
        {
            s_all.RemoveAll(w => !w.TryGetTarget(out _));
            s_all.Add(new WeakReference<ThemeDictionaries>(this));
        }
    }

    /// <summary>Gets or sets the resources of the light theme (also the dark theme's when there are none).</summary>
    public ResourceDictionary Light
    {
        get => _light;
        set
        {
            _light = value;
            Update();
        }
    }

    /// <summary>Gets or sets the resources of the dark theme (also the light theme's when there are none).</summary>
    public ResourceDictionary Dark
    {
        get => _dark;
        set
        {
            _dark = value;
            Update();
        }
    }

    private static void UpdateAll()
    {
        List<ThemeDictionaries> all = new();
        lock (s_all)
        {
            foreach (WeakReference<ThemeDictionaries> reference in s_all)
            {
                if (reference.TryGetTarget(out ThemeDictionaries dictionaries))
                {
                    all.Add(dictionaries);
                }
            }
        }

        foreach (ThemeDictionaries dictionaries in all)
        {
            dictionaries.Update();
        }
    }

    private void Update()
    {
        ResourceDictionary next = ThemeManager.IsApplicationDark ? _dark ?? _light : _light ?? _dark;
        if (next == _current)
        {
            return;
        }

        int index = _current is null ? -1 : MergedDictionaries.IndexOf(_current);
        _current = next;
        if (index < 0)
        {
            MergedDictionaries.Add(next);
        }
        else if (next is null)
        {
            MergedDictionaries.RemoveAt(index);
        }
        else
        {
            MergedDictionaries[index] = next;
        }
    }
}

/// <summary>
/// A resource dictionary of aliases: extra keys that stand for existing (theme) resources, dynamically, so XAML written
/// with another framework's theme key names finds the WPF NT theme's resources without editing every reference.
/// </summary>
/// <remarks>
/// <code language="xml"><![CDATA[
/// <Application.Resources>
///   <ResourceDictionary>
///     <ResourceDictionary.MergedDictionaries>
///       <m:ResourceAliases>
///         <m:ResourceAlias x:Key="CardBackgroundBrush" Target="{x:Static SystemColors.WindowBrushKey}" />
///         <m:ResourceAlias x:Key="AccentBrush" Target="Material.PrimaryBrush" />
///       </m:ResourceAliases>
///     </ResourceDictionary.MergedDictionaries>
///   </ResourceDictionary>
/// </Application.Resources>
/// ]]></code>
/// <para>
/// An alias is resolved each time it is looked up (it is not cached): <c>{DynamicResource CardBackgroundBrush}</c> follows
/// the target when the application's theme changes, <c>{StaticResource CardBackgroundBrush}</c>
/// takes its value once. Replacing only the target's own value (<c>Resources["Target"] = ...</c>) refreshes the references
/// to that key, not to its aliases: call <see cref="Refresh"/> then. The targets are looked up from the element whose resources
/// the aliases are in, or in the application's resources; an alias of an alias is resolved too.
/// </para>
/// </remarks>
public class ResourceAliases : ResourceDictionary
{
    [ThreadStatic]
    private static HashSet<object> t_resolving;

    // The aliases looked up so far (only those have references to refresh), and whether the theme changes are watched.
    private readonly Dictionary<object, ResourceAlias> _used = new();
    private bool _watching;

    /// <summary>
    /// Refreshes the references to the aliases (called after the application's theme dictionaries change; call it after
    /// changing a target's value directly).
    /// </summary>
    public void Refresh()
    {
        foreach (KeyValuePair<object, ResourceAlias> entry in _used.ToList())
        {
            // A new entry object (storing the same one is no change): WPF refreshes the references to the key.
            var renewed = new ResourceAlias(entry.Value.Target) { AsBrush = entry.Value.AsBrush, Opacity = entry.Value.Opacity };
            _used[entry.Key] = renewed;
            this[entry.Key] = renewed;
        }
    }

    // The application's theme dictionaries are its merged dictionaries (ThemeManager replaces them on theme changes).
    private void Watch()
    {
        if (_watching || Application.Current?.Resources.MergedDictionaries is not System.Collections.Specialized.INotifyCollectionChanged merged)
        {
            return;
        }

        _watching = true;
        var weak = new WeakReference<ResourceAliases>(this);
        Action themeApplied = null;
        themeApplied = () =>
        {
            // The targets may be in a ThemeDictionaries, which exchanges its resources on the same event.
            if (weak.TryGetTarget(out ResourceAliases aliases))
            {
                Application.Current?.Dispatcher.BeginInvoke(new Action(aliases.Refresh));
            }
            else
            {
                ThemeManager.ApplicationThemeApplied -= themeApplied;
            }
        };
        ThemeManager.ApplicationThemeApplied += themeApplied;
        merged.CollectionChanged += (s, e) =>
        {
            if (e.NewItems?.Contains(this) == true || e.OldItems?.Contains(this) == true)
            {
                return;
            }

            Application.Current?.Dispatcher.BeginInvoke(new Action(Refresh));
        };
    }

    /// <summary>Adds an alias in code: <paramref name="key"/> stands for the resource <paramref name="target"/>.</summary>
    public ResourceAliases Alias(object key, object target)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(target);
        this[key] = new ResourceAlias(target);
        return this;
    }

    // From the element the aliases are resources of (its own resources, its ancestors', the application's), else the application.
    private object FindTarget(object target)
    {
        if (ResourceOwners is { } owners)
        {
            foreach (object owner in owners)
            {
                if ((owner as FrameworkElement)?.TryFindResource(target) is { } found)
                {
                    return found;
                }
            }
        }

        return Application.Current?.TryFindResource(target);
    }

    /// <inheritdoc />
    protected override void OnGettingValue(object key, ref object value, out bool canCache)
    {
        base.OnGettingValue(key, ref value, out canCache);
        if (value is not ResourceAlias alias || alias.Target is null)
        {
            return;
        }

        // Resolved on every lookup; after a theme change the aliases are stored again (Refresh), which makes WPF refresh
        // the references to them, and the next lookup finds the new value.
        canCache = false;
        _used[key] = alias;
        Watch();
        t_resolving ??= new HashSet<object>();
        if (!t_resolving.Add(key))
        {
            value = null; // an alias loop
            return;
        }

        try
        {
            value = FindTarget(alias.Target);
            if (alias.AsBrush && value is Color color)
            {
                var brush = new SolidColorBrush(color) { Opacity = alias.Opacity };
                brush.Freeze();
                value = brush;
            }
        }
        finally
        {
            t_resolving.Remove(key);
        }
    }
}
