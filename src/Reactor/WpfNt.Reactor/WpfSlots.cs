// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Windows.Controls.Primitives;
using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>Where WPF NT elements hold their children.</summary>
public static class WpfSlots
{
    /// <summary><see cref="Panel.Children"/>.</summary>
    public static readonly ChildSlot PanelChildren = new ListSlot<Panel>("Children", p => p.Children);

    /// <summary><see cref="ItemsControl.Items"/> (an items control without an <c>ItemsSource</c>).</summary>
    public static readonly ChildSlot Items = new ListSlot<ItemsControl>("Items", i => i.Items);

    /// <summary><see cref="ContentControl.Content"/>.</summary>
    public static readonly ChildSlot Content = new ContentSlot<ContentControl>("Content", c => c.Content, (c, v) => c.Content = v);

    /// <summary><see cref="Decorator.Child"/> (<see cref="Border"/>, <see cref="Viewbox"/>).</summary>
    public static readonly ChildSlot Child = new ContentSlot<Decorator>("Child", d => d.Child, (d, v) => d.Child = (UIElement?)v);

    /// <summary><see cref="Page.Content"/>.</summary>
    public static readonly ChildSlot PageContent = new ContentSlot<Page>("Content", p => p.Content, (p, v) => p.Content = v);

    /// <summary><see cref="ContentPresenter.Content"/>.</summary>
    public static readonly ChildSlot PresenterContent = new ContentSlot<ContentPresenter>("Content", p => p.Content, (p, v) => p.Content = v);

    /// <summary><see cref="Popup.Child"/>.</summary>
    public static readonly ChildSlot PopupChild = new ContentSlot<Popup>("Child", p => p.Child, (p, v) => p.Child = (UIElement?)v);

    /// <summary>The header of a <see cref="HeaderedContentControl"/> (<see cref="GroupBox"/>, <see cref="Expander"/>,
    /// <see cref="TabItem"/>) or a <see cref="HeaderedItemsControl"/> (<see cref="MenuItem"/>, <see cref="TreeViewItem"/>).</summary>
    public static readonly ChildSlot Header = new HeaderSlot();

    /// <summary>The slot an element's children go to when none is named.</summary>
    public static ChildSlot? Default(object native) => native switch
    {
        Panel => PanelChildren,
        ItemsControl => Items,
        ContentControl => Content,
        Decorator => Child,
        Page => PageContent,
        ContentPresenter => PresenterContent,
        Popup => PopupChild,
        _ => null,
    };

    /// <summary>A property that holds one child. Removing the child clears the property only while it still holds that
    /// child, so a render that replaces a child node with a plain value (<c>.Content("Text")</c>) keeps the value.</summary>
    private sealed class ContentSlot<TParent>(string name, Func<TParent, object?> get, Action<TParent, object?> set) : ChildSlot(name)
    {
        public override bool IsSingle => true;

        public override void Insert(object parent, int index, object child) => set((TParent)parent, child);

        public override void Remove(object parent, int index, object child)
        {
            if (ReferenceEquals(get((TParent)parent), child))
                set((TParent)parent, null);
        }
    }

    private sealed class HeaderSlot() : ChildSlot("Header")
    {
        public override bool IsSingle => true;

        public override void Insert(object parent, int index, object child)
        {
            switch (parent)
            {
                case HeaderedContentControl c: c.Header = child; break;
                case HeaderedItemsControl i: i.Header = child; break;
                default: throw new InvalidOperationException($"{parent.GetType().Name} has no header.");
            }
        }

        public override void Remove(object parent, int index, object child)
        {
            switch (parent)
            {
                case HeaderedContentControl c when ReferenceEquals(c.Header, child): c.Header = null; break;
                case HeaderedItemsControl i when ReferenceEquals(i.Header, child): i.Header = null; break;
            }
        }
    }
}
