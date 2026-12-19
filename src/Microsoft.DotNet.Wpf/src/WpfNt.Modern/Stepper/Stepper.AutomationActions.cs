// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with a stepper and read from it (docs/MCP.md, "Actions", "Reading data"): an explicit
    // implementation, no new public members (Stepper.Automation.cs is its UI Automation). next, previous and go_to move as
    // the application's Next/Previous and a step click do (Validating, the departing step completed when moving forward,
    // ActiveIndexChanged); click_step is a real click on a step's header (StepClick, when AllowStepClick).
    public partial class Stepper : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_stepperStep = PlatformAutomation.Parameter("step", typeof(object), "The step: its index, or its text.");

        private static readonly AutomationActionTable s_stepperActions = new(
            AutomationActionTable.Action<Stepper>("next", "Goes to the next step, completing the active one (Validating can refuse).", [], (s, _) => s.AutomationMoved(s.Next(), "next")),
            AutomationActionTable.Action<Stepper>("previous", "Goes back to the previous step (Validating can refuse).", [], (s, _) => s.AutomationMoved(s.Previous(), "previous")),
            AutomationActionTable.Action<Stepper>("go_to", "Goes to a step, as clicking it does without the click (Linear: only up to the first unfinished required step).",
                [s_stepperStep], (s, a) =>
            {
                int index = s.AutomationIndex(PlatformAutomation.Required(a, "step"));
                if (index != s.ActiveIndex && !s.CanNavigate(index))
                {
                    throw new AutomationException($"the step '{s.Steps[index].Text}' cannot be reached yet (Linear: a required step before it is not completed)");
                }

                return s.AutomationMoved(index == s.ActiveIndex || s.Navigate(index, index > s.ActiveIndex), "go_to");
            }),
            AutomationActionTable.Action<Stepper>("click_step", "A real click on a step's header (StepClick, then the move; needs AllowStepClick).", [s_stepperStep], (s, a) =>
            {
                int index = s.AutomationIndex(PlatformAutomation.Required(a, "step"));
                if (!s.AllowStepClick)
                {
                    throw new AutomationException("the steps cannot be clicked (AllowStepClick is false): use go_to, next or previous");
                }

                Dictionary<string, object?> result = CardsAutomation.ClickPart(s, s.Steps[index], $"the step '{s.Steps[index].Text}'");
                result["active_index"] = s.ActiveIndex;
                return result;
            }));

        private static readonly string[] s_stepperColumns = ["Text", "Description", "State", "Optional", "Active", "Clickable"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_stepperActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_stepperActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            EnsureLayout();
            List<StepView> views = [.. _views];
            return PlatformAutomation.RowsPage(views, offset, limit, options, s_stepperColumns,
                v => [v.Step.Text, v.Step.Description, StateText(v.State), v.Step.Optional, v.Index == ActiveIndex, v.Clickable],
                v => [v.Step.Text, v.Step.Description, v.Step.State.ToString(), v.Step.Optional, v.Index == ActiveIndex, v.Clickable],
                new Dictionary<string, object?>
                {
                    ["kind"] = "steps",
                    ["columns"] = CardsAutomation.Columns(
                        ("Text", "the step's title"), ("Description", "its description"),
                        ("State", "as shown (the active step shows as active); the step's own State (Pending, Active, Completed, Error, Skipped) among the underlying values"),
                        ("Optional", "whether it can be passed over"), ("Active", "the current step"),
                        ("Clickable", "whether click_step can go to it")),
                    ["active_index"] = ActiveIndex,
                    ["active"] = ActiveIndex >= 0 && ActiveIndex < Steps.Count ? Steps[ActiveIndex].Text : null,
                    ["linear"] = Linear,
                    ["allow_step_click"] = AllowStepClick,
                });
        }

        private int AutomationIndex(object what)
        {
            List<Step> steps = [.. Steps];
            return PlatformAutomation.IndexIn(steps, what, s => s.Text, "step");
        }

        private Dictionary<string, object?> AutomationMoved(bool moved, string action) => new()
        {
            ["moved"] = moved,
            ["active_index"] = ActiveIndex,
            ["active"] = ActiveIndex >= 0 && ActiveIndex < Steps.Count ? Steps[ActiveIndex].Text : null,
            ["reason"] = moved ? null : action switch
            {
                "next" when ActiveIndex >= Steps.Count - 1 => "the active step is the last one",
                "previous" when ActiveIndex <= 0 => "the active step is the first one",
                _ => "refused: the stepper is disabled, a Validating handler cancelled it, or the step cannot be reached",
            },
        };
    }
}
