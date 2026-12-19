// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can do with the painted cells of the modern grid columns and read from them (docs/MCP.md): an
// explicit implementation, no new public members. The DataGrid's own data reads the cells' texts; a cell adds its
// interactive parts (an actions cell's buttons, a chip's close button), which take real clicks, so ActionClick, the
// column's Command and the chip's events run as for the user. An actions cell's click_action also reaches the actions in
// its overflow menu (a real click on "…", then on the menu item).
public abstract partial class DataGridViewVisualCell : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_part = PlatformAutomation.Parameter("part", typeof(object), "The part: its index, its name (an action's Name, \"close\") or its text.");

    private static readonly AutomationActionTable s_cellActions = new(
        AutomationActionTable.Action<DataGridViewVisualCell>("click_part", "A real click on an interactive part of the cell (a button).", [s_part], (c, a) =>
        {
            List<AutomationPart> parts = c.ShownParts();
            AutomationPart part = parts[PlatformAutomation.IndexIn(parts, PlatformAutomation.Required(a, "part"), p => PartName(p, PlatformAutomation.Required(a, "part")), "part")];
            return c.ClickPart(part);
        }));

    private static readonly AutomationActionTable s_actionsCellActions = s_cellActions.With(
        AutomationActionTable.Action<DataGridViewVisualCell>("click_action", "A real click on an action's button (ActionClick, the column's Command); an action in the overflow menu: real clicks on … and on its item.",
            [PlatformAutomation.Parameter("action", typeof(object), "The action: its index among the column's Actions, its Name or its Text.")], (c, a) =>
        {
            if (c.OwningColumn is not DataGridViewActionsColumn column)
            {
                throw new AutomationException("the cell is not a cell of an actions column");
            }

            object what = PlatformAutomation.Required(a, "action");
            List<CardAction> actions = [.. column.Actions];
            CardAction action = actions[PlatformAutomation.IndexIn(actions, what, x => x.Name is { Length: > 0 } name && name.Equals(PlatformAutomation.Text(what), StringComparison.OrdinalIgnoreCase) ? name : x.Text, "action")];
            if (!action.Enabled)
            {
                throw new AutomationException($"the action '{action.Text}' is not enabled");
            }

            List<AutomationPart> parts = c.ShownParts();
            if (parts.Find(p => ReferenceEquals(p.Key, action)) is { } button)
            {
                return c.ClickPart(button);
            }

            // In the overflow menu: open it with a real click on "…", then click the item.
            AutomationPart more = parts.Find(p => p.Key is not CardAction) ?? throw new AutomationException($"the action '{action.Text}' is not shown");
            c.ClickPart(more);
            ContextMenu menu = column.OverflowMenu ?? throw new AutomationException("the overflow menu did not open");
            menu.UpdateLayout();
            MenuItem item = menu.Items.OfType<MenuItem>().FirstOrDefault(m => ReferenceEquals(m.Tag, action))
                ?? throw new AutomationException($"the action '{action.Text}' is not in the overflow menu");
            return PlatformAutomation.Click(item, twice: false);
        }));

    private AutomationActionTable CellTable => OwningColumn is DataGridViewActionsColumn ? s_actionsCellActions : s_cellActions;

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => CellTable.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => CellTable.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
    {
        GridVisualContext context = Context();
        List<AutomationPart> parts = OwningColumn is { } column ? [.. column.CellParts(this, context)] : [];
        return PlatformAutomation.RowsPage(parts, offset, limit, options, ["Part", "Name", "Enabled"],
            p => [p.Name, p.AutomationId ?? (p.Key as string), p.Enabled],
            details: new Dictionary<string, object?>
            {
                ["kind"] = "cell",
                ["text"] = OwningColumn?.CellAutomationName(context) ?? FormattedValue,
                ["value"] = PlatformAutomation.Cell(Value),
                ["row"] = RowIndex,
                ["column"] = PlatformAutomation.Text(OwningColumn?.Header),
                ["actions"] = OwningColumn is DataGridViewActionsColumn actions ? actions.Actions.Select(x => (object?)x.Text).ToArray() : null,
            });
    }

    private static string PartName(AutomationPart part, object what)
        => part.AutomationId is { Length: > 0 } id && id.Equals(PlatformAutomation.Text(what), StringComparison.OrdinalIgnoreCase) ? id
            : part.Key is string key && key.Equals(PlatformAutomation.Text(what), StringComparison.OrdinalIgnoreCase) ? key
            : part.Name;

    // The parts drawn now; buttons shown on hover appear under the pointer (a real move over the cell).
    private List<AutomationPart> ShownParts()
    {
        if (OwningColumn is not { } column || !IsVisible)
        {
            throw new AutomationException("the cell is not shown");
        }

        List<AutomationPart> parts = [.. column.CellParts(this, Context())];
        if (parts.Count == 0 && column is DataGridViewActionsColumn { ShowOnHover: true })
        {
            PlatformAutomationInput.Move(PlatformAutomationInput.At(this));
            UpdateLayout();
            parts = [.. column.CellParts(this, Context())];
        }

        return parts.Count > 0 ? parts : throw new AutomationException("the cell has no buttons");
    }

    private Dictionary<string, object?> ClickPart(AutomationPart part)
    {
        if (!part.Enabled)
        {
            throw new AutomationException($"'{part.Name}' is not enabled");
        }

        return PlatformAutomation.ClickAt(this, part.Bounds, what: part.Name);
    }
}
