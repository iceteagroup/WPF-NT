// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;

namespace System.Windows.Automation.Peers;

/// <summary>
/// The peer of a navigation item (<see cref="NavigationShellItem"/>, <see cref="TabBarItem"/>): a list item (a tab item
/// in a <see cref="TabBar"/>) that can be selected and invoked; its name is its label, its item status its badge.
/// </summary>
public sealed class NavigationItemAutomationPeer : ModernAutomationPeer, ISelectionItemProvider, IInvokeProvider
{
    private readonly NavigationItemBase _item;

    /// <summary>Initializes a new instance of the <see cref="NavigationItemAutomationPeer"/> class.</summary>
    public NavigationItemAutomationPeer(NavigationItemBase owner)
        : base(owner, owner is TabBarItem ? AutomationControlType.TabItem : AutomationControlType.ListItem)
    {
        _item = owner;
    }

    internal override string DefaultName => _item.Content is string text ? text : (_item.Content as FrameworkElement)?.ToString();

    internal override string DefaultItemStatus => NavigationTheme.BadgeText(_item.Badge, out string text) ? (text ?? "•") : null;

    internal override bool IncludeElementChildren => false;

    internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.SelectionItem => this,
        PatternInterface.Invoke => this,
        _ => null,
    };

    bool ISelectionItemProvider.IsSelected => _item.IsSelected;

    IRawElementProviderSimple ISelectionItemProvider.SelectionContainer =>
        (_item.Owner is { } owner ? CreatePeerForElement(owner) : null) is { } peer ? ProviderFromPeer(peer) : null;

    void ISelectionItemProvider.AddToSelection() => ((ISelectionItemProvider)this).Select();

    void ISelectionItemProvider.RemoveFromSelection()
    {
        if (_item.IsSelected)
        {
            throw new InvalidOperationException("A navigation item stays selected until another is.");
        }
    }

    void ISelectionItemProvider.Select()
    {
        if (!IsEnabled())
        {
            throw new ElementNotEnabledException();
        }

        _item.Invoke();
    }

    void IInvokeProvider.Invoke() => ((ISelectionItemProvider)this).Select();
}

/// <summary>The peer of a list of navigation items (a <see cref="TabBar"/>, a <see cref="NavigationShell"/>'s items): a single selection.</summary>
public sealed class NavigationListAutomationPeer : ModernAutomationPeer, ISelectionProvider
{
    /// <summary>Initializes a new instance of the <see cref="NavigationListAutomationPeer"/> class.</summary>
    public NavigationListAutomationPeer(FrameworkElement owner, AutomationControlType controlType)
        : base(owner, controlType)
    {
    }

    internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Selection ? this : null;

    bool ISelectionProvider.CanSelectMultiple => false;

    bool ISelectionProvider.IsSelectionRequired => false;

    IRawElementProviderSimple[] ISelectionProvider.GetSelection()
    {
        var selected = new List<IRawElementProviderSimple>();
        foreach (NavigationItemBase item in Items((FrameworkElement)Owner))
        {
            if (item.IsSelected && CreatePeerForElement(item) is { } peer)
            {
                selected.Add(ProviderFromPeer(peer));
            }
        }

        return selected.ToArray();
    }

    private static IEnumerable<NavigationItemBase> Items(FrameworkElement owner)
    {
        if (owner is ItemsControl items)
        {
            for (int i = 0; i < items.Items.Count; i++)
            {
                if (items.ItemContainerGenerator.ContainerFromIndex(i) is NavigationItemBase item)
                {
                    yield return item;
                }
            }
        }
    }
}
