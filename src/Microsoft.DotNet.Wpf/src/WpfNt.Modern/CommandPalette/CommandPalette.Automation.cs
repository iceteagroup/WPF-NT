// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can do with a command palette and read from it (docs/MCP.md, "Actions", "Reading data"):
// explicit implementations, no new public members. The palette is a component; its popup's content (the element an
// agent finds while it is open) has the same actions and data. It opens with its real shortcut, the query is typed into
// its search box (QueryChanged), a command runs by a real click on its row (CommandExecuted), select moves the selection
// with the Down and Up keys, close presses Escape.
public partial class CommandPalette : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_command = PlatformAutomation.Parameter("command", typeof(object), "The command: its index among the shown rows, or its text.");

    private static readonly AutomationActionTable s_paletteActions = new(
        AutomationActionTable.Action<CommandPalette>("open", "Opens the palette with its shortcut (Ctrl+K by default), as the user does; with a query, types it.",
            [PlatformAutomation.Parameter("query", typeof(string), "The search text to type.", required: false)], (p, a) =>
        {
            p.OpenForAutomation();
            if (PlatformAutomation.TextArgument(a, "query") is { Length: > 0 } query)
            {
                p.TypeQuery(query);
            }

            return p.State();
        }),
        AutomationActionTable.Action<CommandPalette>("filter", "Types the search text into the palette's box (opening it first): the rows are filtered (QueryChanged).",
            [PlatformAutomation.Parameter("text", typeof(string), "The search text.")], (p, a) =>
        {
            p.OpenForAutomation();
            p.TypeQuery(PlatformAutomation.RequiredText(a, "text"));
            return p.State();
        }),
        AutomationActionTable.Action<CommandPalette>("run_command", "Opens the palette (filtered by the command's text when it is not shown) and clicks the command's row (CommandExecuted, the command runs).",
            [s_command], (p, a) =>
        {
            object what = PlatformAutomation.Required(a, "command");
            p.OpenForAutomation();
            int index = p.RowIndex(what, filter: true);
            PaletteCommand command = p._view!.AutomationRows()[index].Command;
            if (!command.Enabled)
            {
                throw new AutomationException($"the command '{command.Text}' is not enabled");
            }

            p._view.SelectRow(index);
            PlatformAutomation.ClickAt(p._view, p._view.RowBounds(index), what: command.Text);
            return ModernInputsAutomation.Result(("ran", command.Text), ("open", p.IsOpen));
        }),
        AutomationActionTable.Action<CommandPalette>("select", "Moves the selection to a command's row with the Down and Up keys (Enter, or submit, runs it).", [s_command], (p, a) =>
        {
            object what = PlatformAutomation.Required(a, "command");
            p.OpenForAutomation();
            int index = p.RowIndex(what, filter: false);
            IReadOnlyList<(PaletteCommand Command, string Group, bool Selected)> rows = p._view!.AutomationRows();
            if (!rows[index].Command.Enabled)
            {
                throw new AutomationException($"the command '{rows[index].Command.Text}' is not enabled");
            }

            for (int i = 0; i <= rows.Count && p._view.SelectedRow() != index; i++)
            {
                ModernInputsAutomation.Press(p._view.Search, p._view.SelectedRow() < index ? Key.Down : Key.Up);
            }

            return p.State();
        }),
        AutomationActionTable.Action<CommandPalette>("submit", "Presses Enter in the search box: runs the selected command.", [], (p, _) =>
        {
            p.CheckOpen();
            PaletteCommand? selected = p._view!.AutomationRows().FirstOrDefault(r => r.Selected).Command;
            ModernInputsAutomation.Press(p._view.Search, Key.Enter);
            return ModernInputsAutomation.Result(("ran", selected?.Text), ("open", p.IsOpen));
        }),
        AutomationActionTable.Action<CommandPalette>("close", "Presses Escape in the search box: closes the palette.", [], (p, _) =>
        {
            if (p.IsOpen && p._view is { } view)
            {
                ModernInputsAutomation.Press(view.Search, Key.Escape);
            }

            return ModernInputsAutomation.Result(("open", p.IsOpen));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_paletteActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_paletteActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
    {
        // Open: the rows shown (grouped, filtered); closed: every command.
        bool shown = IsOpen && _view is not null;
        string commandsName = ControlText.Get("CommandPaletteDefaultCommandsText", CommandsText);
        List<(PaletteCommand Command, string Group, bool Selected)> rows = shown
            ? [.. _view!.AutomationRows()]
            : [.. commands.Select(c => (c, c.Category.Length > 0 ? c.Category : commandsName, false))];
        return PlatformAutomation.RowsPage(rows, offset, limit, options, ["Text", "Shortcut", "Group", "Description", "Enabled", "Selected"],
            r => [r.Command.Text, r.Command.Shortcut, r.Group, r.Command.Description, r.Command.Enabled, r.Selected],
            details: new Dictionary<string, object?>
            {
                ["kind"] = "commands",
                ["open"] = IsOpen,
                ["query"] = shown ? _view!.Search.Text : query,
                ["selected"] = rows.FirstOrDefault(r => r.Selected).Command?.Text,
                ["commands"] = commands.Count,
                ["shortcut"] = Shortcut?.GetDisplayStringForCulture(System.Globalization.CultureInfo.InvariantCulture),
            });
    }

    private void CheckOpen()
    {
        if (!IsOpen || _view is null || _popup is not { IsOpen: true })
        {
            throw new AutomationException("the command palette is not open");
        }
    }

    private void OpenForAutomation()
    {
        if (IsDisposed || !Enabled)
        {
            throw new AutomationException("the command palette is disposed or not enabled");
        }

        if (!IsOpen && Shortcut is { } gesture && gesture.Key != Key.None)
        {
            try
            {
                ModernInputsAutomation.Press(null, gesture.Key, gesture.Modifiers);
            }
            catch (AutomationException)
            {
                // No window has the keyboard: opened below.
            }
        }

        if (!IsOpen)
        {
            Show();
        }

        if (_popup is not { IsOpen: true } || _view is null)
        {
            throw new AutomationException("the command palette could not open (no window is shown)");
        }

        _view.UpdateLayout();
    }

    private void TypeQuery(string text)
    {
        ModernInputsAutomation.TypeReplacing(_view!.Search, text, enter: false);
        _view.UpdateLayout();
    }

    private int RowIndex(object what, bool filter)
    {
        IReadOnlyList<(PaletteCommand Command, string Group, bool Selected)> rows = _view!.AutomationRows();
        try
        {
            return PlatformAutomation.IndexIn(rows, what, r => r.Command.Text, "command");
        }
        catch (AutomationException) when (filter && what is string text && commands.Any(c => c.Text.Equals(text, StringComparison.OrdinalIgnoreCase)))
        {
            // Not among the rows shown (another query): filter by its text, as the user would.
            TypeQuery(text);
            return PlatformAutomation.IndexIn(_view.AutomationRows(), what, r => r.Command.Text, "command");
        }
    }

    private Dictionary<string, object?> State()
    {
        IReadOnlyList<(PaletteCommand Command, string Group, bool Selected)> rows = _view is not null && IsOpen ? _view.AutomationRows() : [];
        return ModernInputsAutomation.Result(("open", IsOpen), ("query", _view is not null && IsOpen ? _view.Search.Text : query), ("rows", rows.Count),
            ("selected", rows.FirstOrDefault(r => r.Selected).Command?.Text));
    }

    // The popup's content: the palette's actions and data, for an agent that finds it in the popup.
    private sealed partial class PaletteView : IAutomationActions, IAutomationData
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_paletteActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_paletteActions.Invoke(_owner, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)_owner).GetData(offset, limit);

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => ((IAutomationData)_owner).GetData(offset, limit, options);

        /// <summary>The rows shown: command, group heading, selected.</summary>
        internal IReadOnlyList<(PaletteCommand Command, string Group, bool Selected)> AutomationRows()
            => [.. _rows.Select((r, i) => (r.Command, _headings[r.Group].Text, i == _selected))];

        internal int SelectedRow() => _selected;

        /// <summary>Selects a row and scrolls it into view (as the pointer over it would).</summary>
        internal void SelectRow(int index)
        {
            Select(index);
            UpdateLayout();
        }
    }
}
