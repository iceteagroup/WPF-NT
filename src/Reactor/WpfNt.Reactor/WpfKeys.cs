// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>Property keys on WPF NT's property system, used by the generated code.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class WpfKeys
{
    /// <summary>A dependency property: set with <see cref="DependencyObject.SetValue(DependencyProperty, object)"/>
    /// (skipped when the element already has the value), reset with <see cref="DependencyObject.ClearValue(DependencyProperty)"/>,
    /// which gives the element back what its style, template or parent gives it.</summary>
    public static PropertyKey Property<TNative, TValue>(DependencyProperty property, string name) where TNative : DependencyObject
        => new DependencyPropertyKey(property, name);

    /// <summary>An attached property (<c>Grid.Row</c>): as <see cref="Property"/>.</summary>
    public static PropertyKey Attached<TValue>(DependencyProperty property, string name) => new DependencyPropertyKey(property, name);

    /// <summary>A CLR property with no dependency property behind it.</summary>
    public static PropertyKey Clr<TNative, TValue>(string name, Func<TNative, TValue>? get, Action<TNative, TValue> set, Action<TNative>? reset)
        where TNative : class
        => PropertyKeys.Clr(name, get, set, reset);

    private sealed class DependencyPropertyKey(DependencyProperty property, string name) : PropertyKey(name)
    {
        public override void Apply(object native, object? value)
        {
            var element = (DependencyObject)native;
            if (Equals(element.GetValue(property), value))
                return;
            element.SetValue(property, value);
        }

        public override void Reset(object native) => ((DependencyObject)native).ClearValue(property);
    }
}
