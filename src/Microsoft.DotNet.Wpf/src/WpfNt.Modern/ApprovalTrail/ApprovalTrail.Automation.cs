// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with an approval trail and read from it (docs/MCP.md, "Actions", "Reading data"): an
    // explicit implementation, no new public members. The rows are the steps; a step's portrait, its comment and the
    // Approve and Reject buttons (for the first pending step) are clicked for real (StepClick, CommentClick, Approved,
    // Rejected).
    public partial class ApprovalTrail : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_approvalStep = PlatformAutomation.Parameter("step", typeof(object), "The step: its index, or its participant's text.");

        private static readonly AutomationActionTable s_approvalActions = new(
            AutomationActionTable.Action<ApprovalTrail>("click_step", "A real click on a step's portrait (StepClick).", [s_approvalStep], (t, a) =>
            {
                ApprovalStep step = t.AutomationStep(PlatformAutomation.Required(a, "step"));
                return CardsAutomation.ClickPart(t, new PartKey("step", step), $"the step '{step.Text}'");
            }),
            AutomationActionTable.Action<ApprovalTrail>("click_comment", "A real click on a step's comment (CommentClick).", [s_approvalStep], (t, a) =>
            {
                ApprovalStep step = t.AutomationStep(PlatformAutomation.Required(a, "step"));
                return CardsAutomation.ClickPart(t, new PartKey("comment", step), $"the comment of '{step.Text}'");
            }),
            AutomationActionTable.Action<ApprovalTrail>("approve", "A real click on the Approve button of the first pending step (Approved).", [], (t, _) => t.AutomationDecide("approve")),
            AutomationActionTable.Action<ApprovalTrail>("reject", "A real click on the Reject button of the first pending step (Rejected).", [], (t, _) => t.AutomationDecide("reject")));

        private static readonly string[] s_approvalColumns = ["Text", "SubText", "State", "Date", "Comment", "Pending"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_approvalActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_approvalActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            ApprovalStep? pending = Steps.FirstOrDefault(s => s.State == ApprovalState.Pending);
            return PlatformAutomation.RowsPage(Steps.ToList(), offset, limit, options, s_approvalColumns,
                s => [s.Text, s.SubText, StatusText(s), s.Date?.ToString("g", CultureInfo.CurrentCulture), s.Comment, ReferenceEquals(s, pending)],
                s => [s.Text, s.SubText, s.State.ToString(), s.Date, s.Comment, ReferenceEquals(s, pending)],
                new Dictionary<string, object?>
                {
                    ["kind"] = "approval_trail",
                    ["columns"] = CardsAutomation.Columns(
                        ("Text", "the participant"), ("SubText", "their role"),
                        ("State", "the step's state as shown (Approved, Pending, Waiting, Rejected, Skipped among the underlying values)"),
                        ("Date", "when they decided"), ("Comment", "their comment"),
                        ("Pending", "the step the Approve and Reject buttons act on")),
                    ["pending"] = pending is null ? null : Steps.IndexOf(pending),
                    ["actions_shown"] = ShowActions && pending is not null,
                });
        }

        private ApprovalStep AutomationStep(object what)
        {
            List<ApprovalStep> steps = [.. Steps];
            return steps[PlatformAutomation.IndexIn(steps, what, s => s.Text, "step")];
        }

        private Dictionary<string, object?> AutomationDecide(string kind)
        {
            ApprovalStep pending = Steps.FirstOrDefault(s => s.State == ApprovalState.Pending)
                ?? throw new AutomationException("no step is pending: there is nothing to approve or reject");
            if (!ShowActions)
            {
                throw new AutomationException("the trail does not show its Approve and Reject buttons (ShowActions is false)");
            }

            Dictionary<string, object?> result = CardsAutomation.ClickPart(this, new PartKey(kind, pending), $"the {Localize(kind == "approve" ? "ApproveText" : "RejectText")} button");
            result["step"] = pending.Text;
            return result;
        }
    }
}
