// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Input;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with an auto-suggest box and read from it (docs/MCP.md, "Actions", "Reading data"):
// explicit implementations, no new public members. Typing is real keys into the text box (TextChanged with UserInput),
// a suggestion is chosen by a real click on it in the list (SuggestionChosen, QuerySubmitted) or selected with the Down
// key (SuggestionChosen), and Enter submits (QuerySubmitted).
public partial class AutoSuggestBox : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_suggestion = PlatformAutomation.Parameter("item", typeof(object), "The suggestion: its index, or its text as shown.");

    private static readonly AutomationActionTable s_autoSuggestActions = new(
        AutomationActionTable.Action<AutoSuggestBox>("type", "Types text as keys into the box (replacing its text, unless append); the application's TextChanged handler updates the suggestions.",
            [PlatformAutomation.Parameter("text", typeof(string), "The text."), PlatformAutomation.Parameter("append", typeof(bool), "Type after the text instead of replacing it.", required: false)], (b, a) =>
        {
            string text = PlatformAutomation.RequiredText(a, "text");
            b.CheckEditable();
            if (PlatformAutomation.Bool(a, "append", false))
            {
                b._text.Focus();
                b._text.CaretIndex = b._text.Text.Length;
                PlatformAutomation.Type(b._text, text);
            }
            else
            {
                ModernInputsAutomation.TypeReplacing(b._text, text, enter: false);
            }

            return b.State();
        }),
        AutomationActionTable.Action<AutoSuggestBox>("submit", "Presses Enter in the box: submits the query (QuerySubmitted, with the selected suggestion if the list is open).", [], (b, _) =>
        {
            b.CheckEditable();
            ModernInputsAutomation.Press(b._text, Key.Enter);
            return b.State();
        }),
        AutomationActionTable.Action<AutoSuggestBox>("choose_suggestion", "Opens the list and clicks a suggestion, as the user does (SuggestionChosen, then QuerySubmitted).", [s_suggestion], (b, a) =>
        {
            b.CheckEditable();
            int index = b.SuggestionIndex(PlatformAutomation.Required(a, "item"));
            b.OpenList();
            Dictionary<string, object?> clicked = PlatformAutomation.Click(PlatformAutomation.Container(b._list, index), twice: false);
            Dictionary<string, object?> state = b.State();
            state["clicked"] = clicked["clicked"];
            return state;
        }),
        AutomationActionTable.Action<AutoSuggestBox>("select", "Selects a suggestion with the Down and Up keys, as the user does (SuggestionChosen; the text becomes the suggestion's). submit then submits it.", [s_suggestion], (b, a) =>
        {
            b.CheckEditable();
            int index = b.SuggestionIndex(PlatformAutomation.Required(a, "item"));
            b._text.Focus();
            if (!b.IsSuggestionListOpen)
            {
                ModernInputsAutomation.Press(b._text, Key.Down);
            }

            for (int i = 0; i <= b._list.Items.Count + 1 && b._list.SelectedIndex != index; i++)
            {
                ModernInputsAutomation.Press(b._text, b._list.SelectedIndex < index ? Key.Down : Key.Up);
            }

            if (b._list.SelectedIndex != index)
            {
                throw new AutomationException($"the suggestion {index} could not be selected");
            }

            return b.State();
        }),
        AutomationActionTable.Action<AutoSuggestBox>("expand", "Opens the list of suggestions.", [], (b, _) =>
        {
            b.OpenList();
            return b.State();
        }),
        AutomationActionTable.Action<AutoSuggestBox>("collapse", "Closes the list of suggestions.", [], (b, _) =>
        {
            b.SetCurrentValue(IsSuggestionListOpenProperty, false);
            return b.State();
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_autoSuggestActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_autoSuggestActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
    {
        int[] indexes = [.. Enumerable.Range(0, _list.Items.Count)];
        return PlatformAutomation.RowsPage(indexes, offset, limit, options, ["Text", "Selected"],
            i => [SuggestionText(i), i == _list.SelectedIndex],
            // The values: the text each suggestion puts into the box (TextMemberPath).
            i => [TextOf(_list.Items[i]), i == _list.SelectedIndex],
            new Dictionary<string, object?>
            {
                ["kind"] = "suggestions",
                ["text"] = Text,
                ["open"] = IsSuggestionListOpen,
                ["selected"] = _list.SelectedIndex >= 0 ? _list.SelectedIndex : null,
            });
    }

    private string SuggestionText(int index) => PlatformAutomation.ItemText(_list, index) ?? TextOf(_list.Items[index]);

    private int SuggestionIndex(object what)
    {
        if (_list.Items.Count == 0)
        {
            throw new AutomationException("the box has no suggestions (type text first: the application's TextChanged handler sets them)");
        }

        return PlatformAutomation.IndexIn(Enumerable.Range(0, _list.Items.Count).ToArray(), what, SuggestionText, "suggestion");
    }

    private void CheckEditable()
    {
        if (!IsEnabled || !IsVisible)
        {
            throw new AutomationException("the box is not shown or not enabled");
        }
    }

    private void OpenList()
    {
        if (!_text.IsKeyboardFocusWithin)
        {
            _text.Focus();
        }

        SetCurrentValue(IsSuggestionListOpenProperty, true);
        UpdateLayout();
        _list.UpdateLayout();
        if (!_popup.IsOpen && _list.Items.Count > 0)
        {
            throw new AutomationException("the list of suggestions did not open");
        }
    }

    private Dictionary<string, object?> State()
        => ModernInputsAutomation.Result(("text", Text), ("suggestions", _list.Items.Count), ("open", IsSuggestionListOpen),
            ("selected", _list.SelectedIndex >= 0 ? SuggestionText(_list.SelectedIndex) : null));
}
