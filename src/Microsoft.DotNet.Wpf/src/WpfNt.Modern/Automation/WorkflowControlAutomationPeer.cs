// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Provider;
using System.Windows.Controls.Modern;

namespace System.Windows.Automation.Peers;

/// <summary>
/// The peer of the painted workflow controls (Stepper, ActivityTimeline, ApprovalTrail, ActionCard, ActionCardList,
/// DropZone, QueryBuilder, DiffViewer and the CommandPalette popup): the interactive parts of the control (steps, items,
/// rows, painted buttons) as <see cref="ModernPartAutomationPeer"/> children described by the control, its hosted
/// elements, and the Scroll pattern when the content scrolls.
/// </summary>
public class WorkflowControlAutomationPeer : ModernAutomationPeer
{
    private readonly WorkflowControl _control;
    private IScrollProvider _scroll;

    /// <summary>Creates the peer of a workflow control.</summary>
    public WorkflowControlAutomationPeer(WorkflowControl owner)
        : base(owner, AutomationControlType.Group)
    {
        _control = owner;
    }

    internal override AutomationControlType ControlType => _control.AutomationControlType;

    internal override string DefaultName => _control.AutomationName;

    internal override string DefaultHelpText => _control.AutomationHelpText;

    internal override (bool Multiple, bool Required)? Selection => _control.AutomationSelection;

    internal override bool ElementsFirst => _control.AutomationElementsFirst;

    internal override Rect VisibleArea => _control.ContentViewport(_control.RenderSize);

    internal override IEnumerable<AutomationPart> GetParts() => _control.GetAutomationParts(this);

    internal override IScrollProvider ScrollProvider
    {
        get
        {
            if (!_control.CanScroll)
            {
                return null;
            }

            return _scroll ??= new VerticalScroll(
                () => _control.ScrollValue,
                () => _control.MaxScroll,
                () => _control.Viewport,
                v => _control.SetScroll(v));
        }
    }
}
