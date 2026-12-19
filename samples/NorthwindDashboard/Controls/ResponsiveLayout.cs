// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace NorthwindDashboard.Controls;

/// <summary>
/// Applies the responsive properties of a window or a view (the Wisej <c>control.ResponsiveProfiles</c>,
/// Data/responsive-profiles.json) when the client profile changes, then calls the container's handler for what the
/// properties cannot express.
/// </summary>
/// <remarks>
/// <para>
/// Controls and grid columns are matched by their <c>x:Name</c> (the name of the Wisej designer field). The Wisej
/// properties map to WPF dependency properties: <c>Visible</c> → <see cref="UIElement.Visibility"/> (or
/// <see cref="DataGridColumn.Visibility"/>), a column's <c>Width</c> → <see cref="DataGridColumn.Width"/>,
/// <c>Size</c> → <see cref="FrameworkElement.Width"/> and/or <see cref="FrameworkElement.Height"/> (only the
/// dimension a docked element owns: the width of a left or right element, the height of a top or bottom one),
/// <c>MinimumSize</c> → MinWidth / MinHeight, <c>Padding</c> → the element's Padding, <c>Dock</c> →
/// <see cref="DockPanel.DockProperty"/> (Fill is left to the handler), <c>Display</c> → <see cref="Nw.DisplayProperty"/>.
/// <c>Location</c> and <c>Anchor</c> are absolute positions with no WPF counterpart: the views lay those elements out
/// in panels that flow (WrapPanel, DockPanel) or move them in their handlers.
/// </para>
/// <para>
/// The first time a profile sets a property, its designed value (the local value, or none) is recorded. Entering a
/// profile restores every recorded property the profile does not set, and Default restores them all, so going
/// Default → Tablet → Phone → Default always ends at the designed layout.
/// </para>
/// </remarks>
public sealed class ResponsiveLayout
{
    private const DynamicallyAccessedMemberTypes NamedFields = DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields;

    private readonly FrameworkElement _container;

    // The container's class: the fields the XAML compiler generates for named elements and columns.
    [DynamicallyAccessedMembers(NamedFields)]
    private readonly Type _containerType;
    private readonly Action<ResponsiveProfileChangedEventArgs> _changed;
    private readonly List<(DependencyObject Target, Dictionary<string, Dictionary<string, string>> Profiles)> _targets = new();
    private readonly Dictionary<(DependencyObject Target, DependencyProperty Property), object> _designed = new();

    /// <summary>Binds the responsive properties of <paramref name="form"/> to <paramref name="container"/>.</summary>
    /// <param name="container">The window or view; its named elements and columns are looked up by name.</param>
    /// <param name="containerType">The container's class, whose generated fields hold the named elements and columns.</param>
    /// <param name="form">The name of its properties in the data (the Wisej form or view: "MainPage", "OrdersView").</param>
    /// <param name="changed">The container's handler, called after the properties are applied.</param>
    public ResponsiveLayout(FrameworkElement container, [DynamicallyAccessedMembers(NamedFields)] Type containerType, string form, Action<ResponsiveProfileChangedEventArgs> changed = null)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        _containerType = containerType ?? throw new ArgumentNullException(nameof(containerType));
        _changed = changed;

        foreach (var pair in Responsive.PropertiesOf(form))
        {
            if (Find(pair.Key) is DependencyObject target)
            {
                _targets.Add((target, pair.Value));
            }
            else
            {
                Console.Error.WriteLine($"ResponsiveLayout: no element or column '{pair.Key}' in {form}");
            }
        }

        Responsive.ProfileChanged += OnProfileChanged;
        if (Responsive.ActiveProfile != Responsive.Default)
        {
            OnProfileChanged(null, new ResponsiveProfileChangedEventArgs(Responsive.Default, Responsive.ActiveProfile));
        }
    }

    /// <summary>The profile last applied.</summary>
    public string Profile { get; private set; } = Responsive.Default;

    /// <summary>Stops following the profile.</summary>
    public void Detach() => Responsive.ProfileChanged -= OnProfileChanged;

    /// <summary>Applies the properties of <paramref name="profile"/> (and restores the others) without the handler.</summary>
    public void Apply(string profile)
    {
        Profile = profile;
        foreach (var (target, profiles) in _targets)
        {
            profiles.TryGetValue(profile, out var values);
            var effects = values is null ? new List<(DependencyProperty, object)>() : Effects(target, values);

            // Restore what this profile does not set (everything for Default)...
            foreach (var designed in _designed.Where(d => d.Key.Target == target).ToList())
            {
                if (!effects.Any(e => e.Item1 == designed.Key.Property))
                {
                    Restore(target, designed.Key.Property, designed.Value);
                }
            }

            // ...record the designed values of what it sets, then set them.
            foreach (var (property, value) in effects)
            {
                if (!_designed.ContainsKey((target, property)))
                {
                    _designed[(target, property)] = target.ReadLocalValue(property);
                }

                target.SetValue(property, value);
            }
        }
    }

    private void OnProfileChanged(object sender, ResponsiveProfileChangedEventArgs e)
    {
        Apply(e.CurrentProfile);
        _changed?.Invoke(e);
    }

    private static void Restore(DependencyObject target, DependencyProperty property, object value)
    {
        if (value == DependencyProperty.UnsetValue)
        {
            target.ClearValue(property);
        }
        else
        {
            target.SetValue(property, value);
        }
    }

    // The dependency properties a profile's Wisej properties map to.
    private static List<(DependencyProperty, object)> Effects(DependencyObject target, Dictionary<string, string> values)
    {
        var effects = new List<(DependencyProperty, object)>();
        string dock = values.TryGetValue("Dock", out string d) ? d : target is UIElement u && VisualParentIsDock(u) ? DockPanel.GetDock(u).ToString() : null;
        foreach (var (name, text) in values)
        {
            switch (name)
            {
                case "Visible":
                    var visibility = bool.Parse(text) ? Visibility.Visible : Visibility.Collapsed;
                    effects.Add((target is DataGridColumn ? DataGridColumn.VisibilityProperty : UIElement.VisibilityProperty, visibility));
                    break;

                case "Width" when target is DataGridColumn:
                    effects.Add((DataGridColumn.WidthProperty, new DataGridLength(Number(text))));
                    break;

                case "Size" when target is FrameworkElement:
                    double[] size = Numbers(text);
                    if (dock is not ("Top" or "Bottom"))
                    {
                        effects.Add((FrameworkElement.WidthProperty, size[0]));
                    }

                    if (dock is not ("Left" or "Right"))
                    {
                        effects.Add((FrameworkElement.HeightProperty, size[1]));
                    }

                    break;

                case "MinimumSize" when target is FrameworkElement:
                    double[] min = Numbers(text);
                    effects.Add((FrameworkElement.MinWidthProperty, min[0]));
                    effects.Add((FrameworkElement.MinHeightProperty, min[1]));
                    break;

                case "Padding" when PaddingOf(target) is DependencyProperty padding:
                    double[] p = Numbers(text);
                    effects.Add((padding, p.Length == 1 ? new Thickness(p[0]) : new Thickness(p[0], p[1], p[2], p[3])));
                    break;

                case "Dock" when text is "Left" or "Top" or "Right" or "Bottom":
                    effects.Add((DockPanel.DockProperty, Enum.Parse<Dock>(text)));
                    break;

                case "Display":
                    effects.Add((Nw.DisplayProperty, Enum.Parse<ButtonDisplay>(text)));
                    break;
            }
        }

        return effects;
    }

    private static bool VisualParentIsDock(UIElement element) => System.Windows.Media.VisualTreeHelper.GetParent(element) is DockPanel || LogicalTreeHelper.GetParent(element) is DockPanel;

    private static DependencyProperty PaddingOf(DependencyObject target) => target switch
    {
        Control => Control.PaddingProperty,
        Border => Border.PaddingProperty,
        TextBlock => TextBlock.PaddingProperty,
        _ => null
    };

    private static double Number(string text) => double.Parse(text.Trim(), CultureInfo.InvariantCulture);

    private static double[] Numbers(string text) => text.Split(',').Select(Number).ToArray();

    // An element by name: the field the XAML compiler generated for it, else the name scope.
    private DependencyObject Find(string name)
    {
        FieldInfo field = _containerType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (field?.GetValue(_container) is DependencyObject fromField)
        {
            return fromField;
        }

        return _container.FindName(name) as DependencyObject;
    }
}
