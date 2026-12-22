// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: the messages as a list for assistive technology: each message is an item named by its sender, time and text, with
// its links, attachments and tools below it. The controls of the application are listed as themselves.
internal sealed partial class ChatBoxMessageList
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.List;

    internal override string AutomationName => ControlText.Get("ChatBoxMessages", null);

    internal override IEnumerable<AutomationPart> GetAutomationParts(AutomationPeer peer)
    {
        EnsureLayout();
        ILookup<object?, Part> parts = Parts.ToLookup(p => p.Key switch
        {
            TextPart text => text.Text.Tag,
            RowPart row => row.Message,
            _ => null,
        });
        var items = new List<AutomationPart>();
        foreach (Row row in _rows)
        {
            Rect bounds = ToControl(new Rect(_left, row.Top, _column, row.Height));
            items.Add(new AutomationPart(row.Message, AutomationControlType.ListItem, Describe(row))
            {
                Bounds = bounds,
                Children = parts[row.Message].Select(p => PartOf(p, peer)).Where(p => p is not null).ToArray(),
            });
        }

        return items;
    }

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is RowPart { Item: ChatBoxTool tool } row)
        {
            bool toggle = tool.Kind == ChatBoxToolKind.Toggle;
            return DefaultPart(part, bounds, AutomationControlType.Button, tool.Text) with
            {
                ToggleState = toggle ? () => row.Message.CheckedTools.Contains(tool.Name) ? ToggleState.On : ToggleState.Off : null,
                Toggle = toggle ? part.Activate : null,
                Invoke = toggle ? null : part.Activate,
            };
        }

        return part.Key is RowPart { Item: ChatBoxAttachmentPart file }
            ? DefaultPart(part, bounds, AutomationControlType.Hyperlink, file.Name)
            : base.DescribePart(part, bounds, peer);
    }

    private string Describe(Row row) => string.Join(", ", new[] { row.Message.Sender?.Name, row.TimeText }.Where(t => !string.IsNullOrEmpty(t))) + ": " + PlainText(row);

    // A screen reader says what others wrote. A message that is still empty is read when the user gets to it.
    private void Announce(ChatBoxMessage message)
    {
        if (!IsOwn(message) && message.Text.Length > 0 && UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaiseNotificationEvent(AutomationNotificationKind.ItemAdded, AutomationNotificationProcessing.All, message.Sender?.Name + ": " + PlainText(message), "ChatBoxMessage");
        }
    }

    /// <summary>A real click on a link, an attachment or a tool of a message.</summary>
    internal Dictionary<string, object?> ClickLinkOf(ChatBoxMessage message, object what)
    {
        EnsureLayout();
        MarkupText[] texts = _rowOf[message].Parts.Where(p => p.Text is { Links.Count: > 0 }).Select(p => p.Text!).ToArray();
        return texts.Length switch
        {
            0 => throw new AutomationException("the message has no links"),
            1 => ClickLink(texts[0], what),
            _ => ClickLink(texts.FirstOrDefault(t => t.Links.Any(l => l.Text == PlatformAutomation.Text(what) || l.Url == PlatformAutomation.Text(what))) ?? texts[0], what),
        };
    }

    internal Dictionary<string, object?> ClickItemOf(ChatBoxMessage message, object item, string what)
    {
        EnsureLayout();
        string kind = item is ChatBoxTool ? "tool" : "attachment";
        var key = new RowPart(message, kind, item);
        if (FindPart(key) is not { } part)
        {
            throw new AutomationException($"{what} is not shown on this message");
        }

        EnsureVisible(part.Bounds);
        UpdateLayout();
        return ModernInputsAutomation.ClickPart(this, key, what);
    }
}

// WPF NT: what automation can do with a chat and read from it (docs/MCP.md, "Actions", "Reading data"). Everything goes
// through the input the user has: typing, and real clicks.
public partial class ChatBox : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_messageParameter = PlatformAutomation.Parameter("message", typeof(object), "The message: its index (from 0, negative from the end) or a part of its text. The last one when left out.", required: false);

    private static readonly AutomationActionTable s_chatActions = new(
        AutomationActionTable.Action<ChatBox>("send", "Types a message in the input and sends it with a real click on the send button (MessageSending, MessageSent).",
            [PlatformAutomation.Parameter("text", typeof(string), "The text of the message.")], (c, a) =>
        {
            if (c._input is not { IsVisible: true } || c._send is null)
            {
                throw new AutomationException("the chat has no input (IsReadOnly, or an InputArea of the application)");
            }

            if (!c.AttachmentsReady)
            {
                throw new AutomationException("an attachment is not ready (Progress) or has an error");
            }

            if (c.IsBusy)
            {
                throw new AutomationException("the chat is busy (IsBusy): nothing can be sent before it is done or stopped");
            }

            ModernInputsAutomation.TypeReplacing(c._input, PlatformAutomation.Text(PlatformAutomation.Required(a, "text")), enter: false);
            int before = c.Messages.Count;
            ModernInputsAutomation.ClickButton(c._send, "the send button");
            return ModernInputsAutomation.Result(("sent", c.Messages.Count > before), ("messages", c.Messages.Count));
        }),
        AutomationActionTable.Action<ChatBox>("attach_files", "Attaches local files to the next message as a drop of them does (AttachmentAdding, which can refuse them).",
            [PlatformAutomation.Parameter("paths", typeof(string[]), "The full paths of the files.")], (c, a) =>
        {
            if (!c.AcceptsFiles)
            {
                throw new AutomationException("the chat takes no files (CanAttach, IsReadOnly)");
            }

            string[] paths = [.. PlatformAutomation.List(a, "paths").Select(PlatformAutomation.Text).Where(p => p.Length > 0)];
            if (paths.Length == 0)
            {
                throw new AutomationException("no file paths were given");
            }

            return ModernInputsAutomation.Result(("added", c.AttachFiles(paths, ChatBoxAttachmentSource.Drop)), ("attachments", c.Attachments.Count));
        }),
        AutomationActionTable.Action<ChatBox>("remove_attachment", "A real click on the remove button of a file of the next message.",
            [PlatformAutomation.Parameter("attachment", typeof(object), "The file: its index or its name.")], (c, a) =>
        {
            ChatBoxAttachmentPart[] files = [.. c.Attachments];
            ChatBoxAttachmentPart file = files[PlatformAutomation.IndexIn(files, PlatformAutomation.Required(a, "attachment"), f => f.Name, "attachment")];
            return c._chips.TryGetValue(file, out ChatBoxAttachmentChip? chip) ? ModernInputsAutomation.ClickButton(chip.RemoveButton, "the remove button") : throw new AutomationException("the attachment is not shown");
        }),
        AutomationActionTable.Action<ChatBox>("stop", "A real click on the stop button (StopClick; IsBusy).", [], (c, _) =>
            c.IsBusy && c._send is not null ? ModernInputsAutomation.ClickButton(c._send, "the stop button") : throw new AutomationException("the chat is not busy")),
        AutomationActionTable.Action<ChatBox>("click_suggestion", "A real click on a suggestion, which sends it.",
            [PlatformAutomation.Parameter("suggestion", typeof(object), "The suggestion: its index or its text.")], (c, a) =>
        {
            if (c._suggestionPanel is null)
            {
                throw new AutomationException("the suggestions are not shown");
            }

            int index = PlatformAutomation.IndexIn(c.Suggestions.ToArray(), PlatformAutomation.Required(a, "suggestion"), s => s, "suggestion");
            return ModernInputsAutomation.ClickButton((ButtonBase)c._suggestionPanel.Children[index], "the suggestion");
        }),
        AutomationActionTable.Action<ChatBox>("click_tool", "A real click on a tool of the header, the input or a message (ToolClick).",
            [PlatformAutomation.Parameter("tool", typeof(object), "The tool: its index in Tools, its text or its name."), s_messageParameter], (c, a) =>
        {
            ChatBoxTool[] tools = [.. c.Tools];
            object what = PlatformAutomation.Required(a, "tool");
            string wanted = PlatformAutomation.Text(what);
            ChatBoxTool tool = tools[PlatformAutomation.IndexIn(tools, what, t => t.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) ? t.Name : t.Text, "tool")];
            if (tool.Placement == ChatBoxToolPlacement.Message)
            {
                return c._list.ClickItemOf(c.MessageOf(a), tool, "the tool " + tool.Text);
            }

            Panel? panel = tool.Placement == ChatBoxToolPlacement.Header ? c._headerTools : c._inputTools;
            ButtonBase button = panel?.Children.OfType<ButtonBase>().FirstOrDefault(b => ReferenceEquals(b.Tag, tool)) ?? throw new AutomationException("the tool is not shown");
            return ModernInputsAutomation.ClickButton(button, "the tool " + tool.Text);
        }),
        AutomationActionTable.Action<ChatBox>("click_link", "A real click on a link in a message (LinkClick; the application decides what opens).",
            [PlatformAutomation.Parameter("link", typeof(object), "The link: its index in the message, its text or its address."), s_messageParameter],
            (c, a) => c._list.ClickLinkOf(c.MessageOf(a), PlatformAutomation.Required(a, "link"))),
        AutomationActionTable.Action<ChatBox>("click_attachment", "A real click on an attachment of a message (AttachmentClick).",
            [PlatformAutomation.Parameter("attachment", typeof(object), "The attachment: its index in the message or its name."), s_messageParameter], (c, a) =>
        {
            ChatBoxMessage message = c.MessageOf(a);
            ChatBoxAttachmentPart[] files = [.. message.Parts.OfType<ChatBoxAttachmentPart>()];
            ChatBoxAttachmentPart file = files[PlatformAutomation.IndexIn(files, PlatformAutomation.Required(a, "attachment"), f => f.Name, "attachment")];
            return c._list.ClickItemOf(message, file, "the attachment " + file.Name);
        }),
        AutomationActionTable.Action<ChatBox>("scroll_to_message", "Scrolls a message into view.", [s_messageParameter], (c, a) =>
        {
            ChatBoxMessage message = c.MessageOf(a);
            c.ScrollIntoView(message);
            c.UpdateLayout();
            return ModernInputsAutomation.Result(("message", c.Messages.IndexOf(message)));
        }));

    private ChatBoxMessage MessageOf(IReadOnlyDictionary<string, object?> arguments)
    {
        if (Messages.Count == 0)
        {
            throw new AutomationException("the chat has no messages");
        }

        if (!arguments.TryGetValue("message", out object? what) || what is null)
        {
            return Messages[^1];
        }

        string text = PlatformAutomation.Text(what);
        if (int.TryParse(text, Globalization.CultureInfo.InvariantCulture, out int index))
        {
            index = index < 0 ? Messages.Count + index : index;
            return index >= 0 && index < Messages.Count ? Messages[index] : throw new AutomationException($"there is no message {text}: the chat has {Messages.Count}");
        }

        return Messages.LastOrDefault(m => GetPlainText(m).Contains(text, StringComparison.OrdinalIgnoreCase)) ?? throw new AutomationException($"no message contains '{text}'");
    }

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_chatActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_chatActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => PlatformAutomation.RowsPage(Messages.ToArray(), offset, limit, options, ["Sender", "Time", "Text", "Status"],
            m => [m.Sender?.Name, m.Time.ToString(TimeFormat ?? "t", Globalization.CultureInfo.CurrentCulture), GetPlainText(m), m.Status.ToString()],
            m => [m.Sender?.Id, m.Time, m.Text, m.Status.ToString()],
            new Dictionary<string, object?>
            {
                ["kind"] = "chat",
                ["title"] = Title,
                ["user"] = User?.Name,
                ["input"] = InputText,
                ["busy"] = IsBusy,
                ["can_attach"] = CanAttach,
                ["attachments"] = Attachments.Select(a => a.Name).ToArray(),
                ["suggestions"] = Suggestions.ToArray(),
                ["typing"] = TypingUsers.Select(u => u.Name).ToArray(),
                ["tools"] = Tools.Where(t => t.IsVisible).Select(t => t.Text).ToArray(),
            });

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ChatBoxAutomationPeer(this);

    private sealed class ChatBoxAutomationPeer(ChatBox owner) : ModernAutomationPeer(owner, AutomationControlType.Group)
    {
        internal override string DefaultName => string.IsNullOrEmpty(owner.Title) ? ControlText.Get("ChatBoxDefaultAccessibleText", null) : owner.Title;
    }
}
