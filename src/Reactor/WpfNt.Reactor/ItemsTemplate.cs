// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>Items controls whose items are rendered by a function: <c>ListBox().ItemsSource(customers, c => TextBlock().Text(c.Name))</c>.</summary>
public static class ItemsTemplateExtensions
{
    /// <summary>
    /// Shows <paramref name="items"/>, each rendered by <paramref name="render"/>. The items control keeps its
    /// containers and its virtualization; each container renders its item in a root of its own, so components in an
    /// item keep their state while the container shows that item.
    /// </summary>
    public static Node<T> ItemsSource<T, TItem>(this Node<T> node, IEnumerable<TItem> items, Func<TItem, VisualNode?> render)
        where T : ItemsControl, new()
    {
        node.SetProperty(ItemsTemplate.SourceKey, items);
        node.SetProperty(ItemsTemplate.RenderKey, (Func<object?, VisualNode?>)(item => item is TItem typed ? render(typed) : null));
        return node;
    }
}

internal static class ItemsTemplate
{
    private static readonly ConditionalWeakTable<ItemsControl, Holder> s_holders = new();

    public static readonly PropertyKey SourceKey = new PropertyKey<ItemsControl, IEnumerable?>("ItemsSource",
        c => c.ItemsSource, (c, v) => { EnsureTemplate(c); c.ItemsSource = v; }, c => c.ClearValue(ItemsControl.ItemsSourceProperty));

    // Compared by reference, so each render's function is applied: the realized containers render again with it.
    public static readonly PropertyKey RenderKey = new PropertyKey<ItemsControl, Func<object?, VisualNode?>?>("ItemTemplate",
        null, (c, v) => SetRender(c, v), c => SetRender(c, null));

    private static void EnsureTemplate(ItemsControl control)
    {
        if (control.ItemTemplate is { } existing && existing.VisualTree?.Type == typeof(ItemHost))
            return;
        var factory = new FrameworkElementFactory(typeof(ItemHost));
        factory.SetBinding(ItemHost.ItemProperty, new Binding());
        control.ItemTemplate = new DataTemplate { VisualTree = factory };
    }

    private static void SetRender(ItemsControl control, Func<object?, VisualNode?>? render)
    {
        EnsureTemplate(control);
        var holder = s_holders.GetValue(control, _ => new Holder());
        holder.Render = render;
        foreach (var host in holder.Hosts)
            host.RenderItem();
    }

    public static Holder? HolderOf(ItemsControl control) => s_holders.TryGetValue(control, out var holder) ? holder : null;

    internal sealed class Holder
    {
        private readonly List<WeakReference<ItemHost>> _hosts = [];

        public Func<object?, VisualNode?>? Render { get; set; }

        public IEnumerable<ItemHost> Hosts
        {
            get
            {
                _hosts.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var weak in _hosts.ToArray())
                {
                    if (weak.TryGetTarget(out var host))
                        yield return host;
                }
            }
        }

        public void Add(ItemHost host) => _hosts.Add(new WeakReference<ItemHost>(host));
    }
}

/// <summary>The element an item template creates: renders its item with the function of its items control.</summary>
internal sealed class ItemHost : ContentControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(object), typeof(ItemHost),
        new PropertyMetadata(null, (d, _) => ((ItemHost)d).RenderItem()));

    private ReactorRoot? _root;
    private ItemsTemplate.Holder? _holder;

    public ItemHost()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Loaded += (_, _) => RenderItem();
    }

    public object? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    internal void RenderItem()
    {
        if (_holder is null)
        {
            if (ItemsControl.ItemsControlFromItemContainer(TemplatedParent as DependencyObject) is not { } owner
                && FindOwner() is not { } found)
                return;
            var control = ItemsControl.ItemsControlFromItemContainer(TemplatedParent as DependencyObject) ?? FindOwner()!;
            _holder = ItemsTemplate.HolderOf(control);
            if (_holder is null)
                return;
            _holder.Add(this);
        }
        _root ??= ReactorHosting.CreateRoot(Dispatcher, native => Content = native);
        _root.Render(_holder.Render?.Invoke(Item));
    }

    private ItemsControl? FindOwner()
    {
        for (DependencyObject? d = this; d is not null; d = Media.VisualTreeHelper.GetParent(d))
        {
            if (d is ItemsControl control && ItemsTemplate.HolderOf(control) is not null)
                return control;
        }
        return null;
    }
}
