// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Sets a property of a named element while a <see cref="VisualState"/> applies (<c>m:Adaptive.Setters</c>, <see cref="Adaptive.GetSetters"/>);
/// the property's previous value (or binding) is restored when the state is left.
/// </summary>
/// <remarks>
/// <c>&lt;m:StateSetter Target="Rail.Visibility" Value="Visible" /&gt;</c>,
/// <c>Target="Content.(Grid.Row)" Value="1"</c>, <c>Target="Menu.Width" Value="320"</c>. A string value is converted
/// with the property type's converter (<see cref="Visibility"/>, <see cref="GridLength"/>, <see cref="Thickness"/>,
/// numbers, brushes...).
/// </remarks>
public sealed class StateSetter
{
    /// <summary>Gets or sets the element and property: <c>Name.Property</c>, <c>Name.(Owner.Property)</c>, or <c>Property</c> (the element that holds the state groups).</summary>
    public StateSetterTarget Target { get; set; }

    /// <summary>Gets or sets the value (a string is converted to the property's type).</summary>
    public object Value { get; set; }
}

/// <summary>The element and property a <see cref="StateSetter"/> sets.</summary>
[TypeConverter(typeof(StateSetterTargetConverter))]
public sealed class StateSetterTarget
{
    /// <summary>Initializes a new instance of the <see cref="StateSetterTarget"/> class.</summary>
    /// <param name="elementName">The element's name (null or empty: the element that holds the state groups).</param>
    /// <param name="ownerType">The owner of an attached property (null: the element's own property).</param>
    /// <param name="propertyName">The property's name.</param>
    public StateSetterTarget(string elementName, Type ownerType, string propertyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        ElementName = elementName;
        OwnerType = ownerType;
        PropertyName = propertyName;
    }

    /// <summary>Gets the element's name (null: the element that holds the state groups).</summary>
    public string ElementName { get; }

    /// <summary>Gets the attached property's owner (null: the element's own property).</summary>
    public Type OwnerType { get; }

    /// <summary>Gets the property's name.</summary>
    public string PropertyName { get; }

    /// <summary>
    /// Parses <c>Name.Property</c>, <c>Name.(Owner.Property)</c> or <c>Property</c>; <paramref name="resolveType"/>
    /// resolves an attached property's owner (a XAML type name, prefixed or not; null: the WPF and modern control
    /// types by name).
    /// </summary>
    public static StateSetterTarget Parse(string text, Func<string, Type> resolveType = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        text = text.Trim();
        string element = null;
        int paren = text.IndexOf('(');
        if (paren >= 0)
        {
            if (!text.EndsWith(')') || (paren > 0 && text[paren - 1] != '.'))
            {
                throw new FormatException($"'{text}' is not Name.(Owner.Property).");
            }

            element = paren > 0 ? text.Substring(0, paren - 1) : null;
            string attached = text.Substring(paren + 1, text.Length - paren - 2);
            int dot = attached.LastIndexOf('.');
            if (dot <= 0)
            {
                throw new FormatException($"'{text}': an attached property is Owner.Property.");
            }

            string ownerName = attached.Substring(0, dot);
            Type owner = (resolveType ?? ResolveKnownType)(ownerName)
                ?? throw new FormatException($"'{text}': the type '{ownerName}' was not found.");
            return new StateSetterTarget(element, owner, attached.Substring(dot + 1));
        }

        int last = text.LastIndexOf('.');
        return last < 0
            ? new StateSetterTarget(null, null, text)
            : new StateSetterTarget(text.Substring(0, last), null, text.Substring(last + 1));
    }

    /// <summary>Finds the dependency property on an element.</summary>
    internal DependencyProperty Resolve(DependencyObject target)
    {
        DependencyPropertyDescriptor descriptor = DependencyPropertyDescriptor.FromName(PropertyName, OwnerType ?? target.GetType(), target.GetType());
        return descriptor?.DependencyProperty
            ?? throw new InvalidOperationException($"{target.GetType().Name} has no dependency property {(OwnerType is null ? string.Empty : OwnerType.Name + ".")}{PropertyName}.");
    }

    // Without a XAML context: WPF's and the modern controls' types by simple name.
    private static Type ResolveKnownType(string name)
    {
        int colon = name.IndexOf(':');
        if (colon >= 0)
        {
            name = name.Substring(colon + 1);
        }

        foreach (string ns in new[] { "System.Windows.Controls", "System.Windows", "System.Windows.Controls.Primitives", "System.Windows.Documents", "System.Windows.Controls.Modern", "System.Windows.Media", "System.Windows.Input" })
        {
            Type type = typeof(FrameworkElement).Assembly.GetType(ns + "." + name)
                ?? typeof(UIElement).Assembly.GetType(ns + "." + name)
                ?? typeof(StateSetter).Assembly.GetType(ns + "." + name);
            if (type is not null)
            {
                return type;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public override string ToString() =>
        (string.IsNullOrEmpty(ElementName) ? string.Empty : ElementName + ".") + (OwnerType is null ? PropertyName : "(" + OwnerType.Name + "." + PropertyName + ")");
}

/// <summary>Converts <c>Name.Property</c> and <c>Name.(Owner.Property)</c> to a <see cref="StateSetterTarget"/> (owners resolved in XAML's namespaces).</summary>
public sealed class StateSetterTargetConverter : TypeConverter
{
    /// <inheritdoc />
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc />
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is not string text)
        {
            return base.ConvertFrom(context, culture, value);
        }

        var resolver = context?.GetService(typeof(IXamlTypeResolver)) as IXamlTypeResolver;
        return StateSetterTarget.Parse(text, resolver is null ? null : name =>
        {
            try
            {
                return resolver.Resolve(name);
            }
            catch (Exception e) when (e is InvalidOperationException or System.Xaml.XamlException or ArgumentException)
            {
                return null;
            }
        });
    }
}

/// <summary>A setter applied by a state: restores the target's previous local value or binding.</summary>
internal sealed class AppliedSetter
{
    private readonly DependencyObject _target;
    private readonly DependencyProperty _property;
    private readonly object _previous;

    private AppliedSetter(DependencyObject target, DependencyProperty property, object previous)
    {
        _target = target;
        _property = property;
        _previous = previous;
    }

    public static AppliedSetter Apply(FrameworkElement owner, StateSetter setter)
    {
        if (setter?.Target is null)
        {
            return null;
        }

        DependencyObject target = string.IsNullOrEmpty(setter.Target.ElementName)
            ? owner
            : FindNamed(owner, setter.Target.ElementName)
              ?? throw new InvalidOperationException($"StateSetter: no element named '{setter.Target.ElementName}'.");
        DependencyProperty property = setter.Target.Resolve(target);
        object local = target.ReadLocalValue(property);
        object previous = local is BindingExpressionBase expression ? expression.ParentBindingBase : local;
        target.SetValue(property, Convert(setter.Value, property));
        return new AppliedSetter(target, property, previous);
    }

    public void Restore()
    {
        if (_previous == DependencyProperty.UnsetValue)
        {
            _target.ClearValue(_property);
        }
        else if (_previous is BindingBase binding)
        {
            BindingOperations.SetBinding(_target, _property, binding);
        }
        else
        {
            _target.SetValue(_property, _previous);
        }
    }

    private static DependencyObject FindNamed(FrameworkElement owner, string name)
    {
        if (owner.FindName(name) is DependencyObject found)
        {
            return found;
        }

        // The root of a control template: its names are the template's.
        return owner.TemplatedParent is Control control ? control.Template?.FindName(name, control) as DependencyObject : null;
    }

    private static object Convert(object value, DependencyProperty property)
    {
        Type type = property.PropertyType;
        if (value is null || type.IsInstanceOfType(value))
        {
            return value;
        }

        if (value is string text)
        {
            TypeConverter converter = TypeDescriptor.GetConverter(type);
            if (converter.CanConvertFrom(typeof(string)))
            {
                return converter.ConvertFromInvariantString(text);
            }
        }

        return System.Convert.ChangeType(value, Nullable.GetUnderlyingType(type) ?? type, CultureInfo.InvariantCulture);
    }
}
