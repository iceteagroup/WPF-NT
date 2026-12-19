// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can do with a diff viewer and read from it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. next_change and previous_change move the keyboard focus cue to the next or
// previous changed field (scrolled into view), as Tab does; the field labels, revert buttons and the show/hide toggle
// take real clicks (FieldClick, RevertClick, ShowUnchanged).
public partial class DiffViewer : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_diffField = PlatformAutomation.Parameter("field", typeof(object), "The field: its index among the compared fields, its name or its text.");

    private static readonly AutomationActionTable s_diffActions = new(
        AutomationActionTable.Action<DiffViewer>("next_change", "Moves to the next changed field (after the current one; wraps around) and scrolls it into view.", [], (d, _) => d.MoveChange(1)),
        AutomationActionTable.Action<DiffViewer>("previous_change", "Moves to the previous changed field (wraps around) and scrolls it into view.", [], (d, _) => d.MoveChange(-1)),
        AutomationActionTable.Action<DiffViewer>("click_field", "A real click on a field's label (FieldClick).", [s_diffField], (d, a) =>
        {
            int index = d.FieldIndex(PlatformAutomation.Required(a, "field"));
            d.ShowField(index);
            Dictionary<string, object?> clicked = ModernInputsAutomation.ClickPart(d, new PartKey("field", index), d.Label(index));
            return clicked;
        }),
        AutomationActionTable.Action<DiffViewer>("revert", "A real click on a changed field's revert button (RevertClick; AllowRevert).", [s_diffField], (d, a) =>
        {
            int index = d.FieldIndex(PlatformAutomation.Required(a, "field"));
            if (!d.AllowRevert || !d.snapshot[index].IsChanged || !d.snapshot[index].Field.AllowRevert)
            {
                throw new AutomationException($"the field '{d.Label(index)}' has no revert button (unchanged, or AllowRevert is off)");
            }

            d.ShowField(index);
            return ModernInputsAutomation.ClickPart(d, new PartKey("revert", index), "the revert button of " + d.Label(index));
        }),
        AutomationActionTable.Action<DiffViewer>("show_unchanged", "Shows or hides the unchanged fields with a real click on the footer's toggle.",
            [PlatformAutomation.Parameter("show", typeof(bool), "Show (true, the default) or hide them.", required: false)], (d, a) =>
        {
            if (d.ShowUnchanged != PlatformAutomation.Bool(a, "show", true))
            {
                ModernInputsAutomation.ClickPart(d, s_toggleKey, "the show/hide unchanged toggle");
            }

            return ModernInputsAutomation.Result(("show_unchanged", d.ShowUnchanged));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_diffActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_diffActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
    {
        EnsureLayout();
        int[] indexes = [.. Enumerable.Range(0, snapshot.Length)];
        int? current = CurrentField();
        return PlatformAutomation.RowsPage(indexes, offset, limit, options, ["Field", "Old", "New", "Changed"],
            i =>
            {
                DiffFieldEventArgs f = snapshot[i];
                return [Label(i), FormatValue(f.OldValue, f.HasOldValue, f.Field.Format), FormatValue(f.NewValue, f.HasNewValue, f.Field.Format), f.IsChanged];
            },
            i => [snapshot[i].Field.Name, PlatformAutomation.Cell(snapshot[i].OldValue), PlatformAutomation.Cell(snapshot[i].NewValue), snapshot[i].IsChanged],
            new Dictionary<string, object?>
            {
                ["kind"] = "diff",
                ["changes"] = snapshot.Count(f => f.IsChanged),
                ["current"] = current is int c ? Label(c) : null,
                ["show_unchanged"] = ShowUnchanged,
                ["mode"] = Mode.ToString(),
                ["caption"] = Caption,
            });
    }

    private string Label(int index) => string.IsNullOrEmpty(snapshot[index].Field.Text) ? snapshot[index].Field.Name : snapshot[index].Field.Text;

    private int FieldIndex(object what)
    {
        EnsureLayout();
        int[] indexes = [.. Enumerable.Range(0, snapshot.Length)];
        int at = PlatformAutomation.IndexIn(indexes, what, i => snapshot[i].Field.Name.Equals(PlatformAutomation.Text(what), StringComparison.OrdinalIgnoreCase) ? snapshot[i].Field.Name : Label(i), "field");
        return indexes[at];
    }

    // An unchanged field hidden (ShowUnchanged off) is shown first, with a real click on the toggle.
    private void ShowField(int index)
    {
        if (!ShowUnchanged && !snapshot[index].IsChanged)
        {
            ModernInputsAutomation.ClickPart(this, s_toggleKey, "the show/hide unchanged toggle");
            EnsureLayout();
        }
    }

    private int? CurrentField() => FocusKey is PartKey { Kind: "field" or "revert" } key && key.Index >= 0 && key.Index < snapshot.Length ? key.Index : null;

    private Dictionary<string, object?> MoveChange(int direction)
    {
        EnsureLayout();
        int[] changed = [.. Enumerable.Range(0, snapshot.Length).Where(i => snapshot[i].IsChanged)];
        if (changed.Length == 0)
        {
            throw new AutomationException("the records have no changes");
        }

        int from = CurrentField() ?? (direction > 0 ? -1 : snapshot.Length);
        int next = direction > 0
            ? changed.FirstOrDefault(i => i > from, changed[0])
            : changed.LastOrDefault(i => i < from, changed[^1]);
        if (!IsKeyboardFocusWithin)
        {
            Focus();
        }

        SetFocusPart(new PartKey("field", next));
        UpdateLayout();
        DiffFieldEventArgs f = snapshot[next];
        return ModernInputsAutomation.Result(("field", Label(next)), ("old", FormatValue(f.OldValue, f.HasOldValue, f.Field.Format)),
            ("new", FormatValue(f.NewValue, f.HasNewValue, f.Field.Format)), ("change", Array.IndexOf(changed, next) + 1), ("changes", changed.Length));
    }
}
