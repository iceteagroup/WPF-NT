// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with a text box (docs/MCP.md, "Actions"): explicit implementations, no new public members.
    public partial class TextBox : IAutomationActions
    {
        private static readonly AutomationActionTable s_textBoxActions = new(
            AutomationActionTable.Action<TextBox>("type", "Types text as keys at the caret (focus first; select_text first to replace).",
                [PlatformAutomation.Parameter("text", typeof(string), "The text.")], (t, a) =>
            {
                PlatformAutomation.Type(t, PlatformAutomation.RequiredText(a, "text"));
                return new Dictionary<string, object?> { ["text"] = t.Text };
            }),
            AutomationActionTable.Action<TextBox>("select_text", "Selects a part of the text (none given: all of it).",
                [PlatformAutomation.Parameter("start", typeof(int), "The first character.", required: false), PlatformAutomation.Parameter("length", typeof(int), "How many characters.", required: false)], (t, a) =>
            {
                int start = a.ContainsKey("start") ? Math.Clamp(PlatformAutomation.Int(a, "start"), 0, t.Text.Length) : 0;
                int length = a.ContainsKey("length") ? Math.Clamp(PlatformAutomation.Int(a, "length"), 0, t.Text.Length - start) : t.Text.Length - start;
                t.Focus();
                t.Select(start, length);
                return new Dictionary<string, object?> { ["selected"] = t.SelectedText };
            }));

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_textBoxActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_textBoxActions.Invoke(this, action, arguments);
    }

    // WPF NT: a password box takes typed text; it does not give its text to automation.
    public sealed partial class PasswordBox : IAutomationActions
    {
        private static readonly AutomationActionTable s_passwordBoxActions = new(
            AutomationActionTable.Action<PasswordBox>("type", "Types text as keys (focus first). The password is not given back.",
                [PlatformAutomation.Parameter("text", typeof(string), "The text.")], (p, a) =>
            {
                PlatformAutomation.Type(p, PlatformAutomation.RequiredText(a, "text"));
                return new Dictionary<string, object?> { ["length"] = p.Password.Length };
            }),
            AutomationActionTable.Action<PasswordBox>("clear", "Clears the password.", [], (p, _) =>
            {
                p.Clear();
                return null;
            }));

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_passwordBoxActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_passwordBoxActions.Invoke(this, action, arguments);
    }
}
