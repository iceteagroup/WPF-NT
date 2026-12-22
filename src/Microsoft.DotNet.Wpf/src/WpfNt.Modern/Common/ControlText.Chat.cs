// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Modern;

// Default texts of the formatted text views and the ChatBox.
internal static partial class ControlText
{
    private static readonly bool s_chat = Register(
        ("MarkupCopyCode", "Copy code"),
        ("ChatBoxDefaultAccessibleText", "Conversation"),
        ("ChatBoxMessages", "Messages"),
        ("ChatBoxMessage", "Message"),
        ("ChatBoxPlaceholder", "Write a message"),
        ("ChatBoxSend", "Send"),
        ("ChatBoxStop", "Stop"),
        ("ChatBoxEmpty", "No messages yet"),
        ("ChatBoxToday", "Today"),
        ("ChatBoxYesterday", "Yesterday"),
        ("ChatBoxStatusSending", "sending"),
        ("ChatBoxStatusSent", "sent"),
        ("ChatBoxStatusRead", "read"),
        ("ChatBoxStatusFailed", "not sent"),
        ("ChatBoxTypingOne", "{0} is typing…"),
        ("ChatBoxTypingTwo", "{0} and {1} are typing…"),
        ("ChatBoxTypingMany", "Several people are typing…"),
        ("ChatBoxRemoveAttachment", "Remove {0}"),
        ("ChatBoxAttach", "Attach files"),
        ("ChatBoxAttachDrop", "Drop files to attach them"),
        ("ChatBoxAttachFilter", "Allowed files"),
        ("ChatBoxPastedImage", "Pasted image.png"));
}
