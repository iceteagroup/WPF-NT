// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

// UI Automation: a list of steps; the active step is the selected item, clickable steps can be invoked and selected.
public partial class Stepper
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.List;

    internal override (bool Multiple, bool Required)? AutomationSelection => (false, false);

    internal string StateText(StepState state) => state switch
    {
        StepState.Active => ControlText.Get("StepperDefaultActiveText", ActiveText),
        StepState.Completed => ControlText.Get("StepperDefaultCompletedText", CompletedText),
        StepState.Error => ControlText.Get("StepperDefaultErrorText", ErrorText),
        StepState.Skipped => ControlText.Get("StepperDefaultSkippedText", SkippedText),
        _ => ControlText.Get("StepperDefaultPendingText", PendingText),
    };

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is not Step step || _views.Find(v => ReferenceEquals(v.Step, step)) is not { } view)
        {
            return null;
        }

        int index = view.Index;
        bool clickable = view.Clickable;
        string status = StateText(view.State);
        if (step.Optional)
        {
            status += ", " + ControlText.Get("StepperDefaultOptionalText", OptionalText);
        }

        return DefaultPart(part, bounds, AutomationControlType.ListItem, step.Text) with
        {
            HelpText = step.Description,
            ItemStatus = status,
            IsSelected = () => ActiveIndex == index,
            Select = selected =>
            {
                if (!selected || !clickable)
                {
                    throw new InvalidOperationException("The step cannot be selected.");
                }

                ProcessStepClick(index);
            },
        };
    }
}
