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
    // WPF NT: what automation can do with a card and read from it (docs/MCP.md, "Actions", "Reading data"): an explicit
    // implementation, no new public members. The header and the command buttons are clicked for real, at the centre of the
    // rectangles the card lays them out in, so Click, ActionClick, Command and the Selectable toggle run as for the user.
    public partial class ActionCard : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_cardAction = PlatformAutomation.Parameter("action", typeof(object), "The command: its index, its name or its text.");

        private static readonly AutomationActionTable s_cardActions = new(
            AutomationActionTable.Action<ActionCard>("click", "A real click on the card's header (Click, Command; toggles Selected when the card is Selectable).", [],
                (c, _) => c.AutomationClickHeader()),
            AutomationActionTable.Action<ActionCard>("click_action", "A real click on one of the card's command buttons (ActionClick).", [s_cardAction],
                (c, a) => c.AutomationClickAction(PlatformAutomation.Required(a, "action"))),
            AutomationActionTable.Action<ActionCard>("select", "Selects or deselects the card (Selected, SelectedChanged).",
                [PlatformAutomation.Parameter("selected", typeof(bool), "Selected (default true).", required: false)], (c, a) =>
            {
                c.Selected = PlatformAutomation.Bool(a, "selected", true);
                return new Dictionary<string, object?> { ["selected"] = c.Selected };
            }));

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_cardActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_cardActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
            => PlatformAutomation.RowsPage(Actions.ToList(), offset, limit, options, ["Name", "Text", "Primary", "Enabled"],
                a => [a.Name, a.Text, a.Primary, a.Enabled],
                details: new Dictionary<string, object?>
                {
                    ["kind"] = "card",
                    ["title"] = Title,
                    ["description"] = Description,
                    ["meta"] = Meta,
                    ["badge"] = Badge,
                    ["selectable"] = Selectable,
                    ["selected"] = Selected,
                    ["note"] = "the rows are the card's command buttons (click_action)",
                });

        /// <summary>A real click on the header (ActionCardList's click_item too).</summary>
        internal Dictionary<string, object?> AutomationClickHeader() => CardsAutomation.ClickPart(this, s_headerKey, $"the header of the card '{Title}'");

        /// <summary>A real click on a command button, by index, name or text.</summary>
        internal Dictionary<string, object?> AutomationClickAction(object what)
        {
            List<CardAction> actions = Actions.ToList();
            int index = actions.FindIndex(a => !string.IsNullOrEmpty(a.Name) && a.Name.Equals(PlatformAutomation.Text(what), StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                index = PlatformAutomation.IndexIn(actions, what, a => a.Text, "command");
            }

            CardAction action = actions[index];
            if (!action.Enabled)
            {
                throw new AutomationException($"the command '{action.Text}' is disabled");
            }

            Dictionary<string, object?> result = CardsAutomation.ClickPart(this, action, $"the command '{action.Text}'");
            result["action"] = !string.IsNullOrEmpty(action.Name) ? action.Name : action.Text;
            return result;
        }
    }

    /// <summary>
    /// What the automation of the cards, lists, boards and navigation controls shares (their *.Automation.cs): real clicks
    /// on the parts a <see cref="WorkflowControl"/> lays out, results, details.
    /// </summary>
    internal static class CardsAutomation
    {
        internal static readonly AutomationActionParameter Item = PlatformAutomation.Parameter("item", typeof(object), "The item: its index, or its text as displayed.");

        internal static readonly AutomationActionParameter Double = PlatformAutomation.Parameter("double", typeof(bool), "A double click.", required: false);

        /// <summary>
        /// A real click at the centre of a part of a painted control (its layout's rectangle), after scrolling the part into
        /// view (the control's own scrolling, then the scroll viewers around it).
        /// </summary>
        internal static Dictionary<string, object?> ClickPart(WorkflowControl control, object key, string what, bool twice = false)
        {
            if (!control.IsEnabled)
            {
                throw new AutomationException($"{control.GetType().Name} is disabled");
            }

            control.UpdateLayout();
            control.EnsureLayout();
            WorkflowControl.Part part = control.FindPart(key) ?? throw new AutomationException($"{what} is not shown");
            if (!part.Enabled || part.Activate is null)
            {
                throw new AutomationException($"{what} cannot be clicked (disabled)");
            }

            control.EnsureVisible(part.Bounds);
            control.UpdateLayout();
            Rect bounds = control.GetPartBounds(key);
            bounds.Intersect(control.ContentViewport(control.RenderSize));
            return bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0
                ? throw new AutomationException($"{what} is not on screen (scrolled away, or the control is too small)")
                : PlatformAutomation.ClickAt(control, bounds, twice, what);
        }

        /// <summary>A real click on an element of a template or a panel (a portrait, a button), after scrolling it into view.</summary>
        internal static Dictionary<string, object?> Click(FrameworkElement element, string what, bool twice = false)
        {
            if (!element.IsEnabled)
            {
                throw new AutomationException($"{what} is disabled");
            }

            Dictionary<string, object?> result = PlatformAutomation.Click(element, twice);
            result["clicked"] = what;
            return result;
        }

        /// <summary>A short description of each column, for a page's details.</summary>
        internal static object[] Columns(params (string Name, string Description)[] columns)
            => [.. columns.Select(c => (object)new Dictionary<string, object?> { ["name"] = c.Name, ["description"] = c.Description })];
    }
}
