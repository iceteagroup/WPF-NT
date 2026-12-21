// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>
/// A node that stands for a WPF NT element of type <typeparamref name="T"/>. The generated fluent methods set its
/// properties (<c>.Content("OK")</c>, <c>.Margin(new Thickness(8))</c>) and handle its events (<c>.OnClick(b => ...)</c>);
/// <see cref="NodeExtensions"/> adds its children. Made by the factory methods of <see cref="ReactorComponent"/>:
/// <c>Button()</c>, <c>StackPanel()</c>.
/// </summary>
public class Node<T> : ElementNode where T : DependencyObject, new()
{
    protected override object CreateNative() => new T();

    protected override ChildSlot? GetDefaultSlot(object native) => WpfSlots.Default(native);
}
