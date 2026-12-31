// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace System.Windows.Controls.Suite;

/// <summary>Exposes a <see cref="DockWorkspace"/> to UI automation.</summary>
public class DockWorkspaceAutomationPeer(DockWorkspace owner) : FrameworkElementAutomationPeer(owner)
{
    /// <inheritdoc/>
    protected override string GetClassNameCore() => nameof(DockWorkspace);

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
}

/// <summary>Exposes a <see cref="DockPane"/> to UI automation.</summary>
public class DockPaneAutomationPeer(DockPane owner) : FrameworkElementAutomationPeer(owner)
{
    /// <inheritdoc/>
    protected override string GetClassNameCore() => nameof(DockPane);

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    /// <inheritdoc/>
    protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : ((DockPane)Owner).Text;

    /// <inheritdoc/>
    protected override string GetHelpTextCore() => base.GetHelpTextCore() is { Length: > 0 } text ? text : ((DockPane)Owner).ToolTipText;
}

/// <summary>A part of the workspace with a role and a name.</summary>
internal class DockPartAutomationPeer(FrameworkElement owner, AutomationControlType type, Func<string?> name) : FrameworkElementAutomationPeer(owner)
{
    protected override string GetClassNameCore() => Owner.GetType().Name;

    protected override AutomationControlType GetAutomationControlTypeCore() => type;

    protected override string GetNameCore() => name() ?? string.Empty;

    /// <summary>Without the parts that are not shown now: buttons, the panes behind other tabs.</summary>
    protected override List<AutomationPeer>? GetChildrenCore()
    {
        List<AutomationPeer>? children = base.GetChildrenCore();
        children?.RemoveAll(c => c is UIElementAutomationPeer { Owner.IsVisible: false });
        return children;
    }
}

/// <summary>A group of panes: a list of tabs.</summary>
internal sealed class DockGroupAutomationPeer(DockGroupView owner)
    : DockPartAutomationPeer(owner, AutomationControlType.Tab, () => owner.Node.Selected?.Text ?? SuiteText.Get("Dock_Documents")), ISelectionProvider
{
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Selection ? this : base.GetPattern(patternInterface);

    bool ISelectionProvider.CanSelectMultiple => false;

    bool ISelectionProvider.IsSelectionRequired => true;

    IRawElementProviderSimple[] ISelectionProvider.GetSelection()
        => owner.Node.Selected is { } pane && owner.MadeTabs.TryGetValue(pane, out DockTab? tab) && CreatePeerForElement(tab) is { } peer ? [ProviderFromPeer(peer)] : [];
}

/// <summary>A tab.</summary>
internal sealed class DockTabAutomationPeer(DockTab owner)
    : DockPartAutomationPeer(owner, AutomationControlType.TabItem, () => owner.Pane.Text), ISelectionItemProvider, IInvokeProvider
{
    public override object? GetPattern(PatternInterface patternInterface)
        => patternInterface is PatternInterface.SelectionItem or PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

    protected override string GetHelpTextCore() => owner.Pane.ToolTipText;

    bool ISelectionItemProvider.IsSelected => owner.IsSelected;

    IRawElementProviderSimple? ISelectionItemProvider.SelectionContainer => owner.Pane.Group?.View is { } view && CreatePeerForElement(view) is { } peer ? ProviderFromPeer(peer) : null;

    void ISelectionItemProvider.Select() => owner.Pane.Workspace?.Activate(owner.Pane);

    void ISelectionItemProvider.AddToSelection() => ((ISelectionItemProvider)this).Select();

    void ISelectionItemProvider.RemoveFromSelection() => throw new InvalidOperationException();

    void IInvokeProvider.Invoke() => ((ISelectionItemProvider)this).Select();
}

/// <summary>The button of an auto-hidden pane.</summary>
internal sealed class DockEdgeButtonAutomationPeer(DockEdgeButton owner)
    : DockPartAutomationPeer(owner, AutomationControlType.Button, () => owner.Pane.Text), IInvokeProvider, IExpandCollapseProvider
{
    public override object? GetPattern(PatternInterface patternInterface)
        => patternInterface is PatternInterface.Invoke or PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);

    protected override string GetHelpTextCore() => owner.Pane.ToolTipText;

    ExpandCollapseState IExpandCollapseProvider.ExpandCollapseState => owner.IsOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    void IInvokeProvider.Invoke() => owner.Press();

    void IExpandCollapseProvider.Expand()
    {
        if (!owner.IsOpen)
        {
            owner.Press();
        }
    }

    void IExpandCollapseProvider.Collapse()
    {
        if (owner.IsOpen)
        {
            owner.Press();
        }
    }
}
