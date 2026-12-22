// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>How the text of a chat message is read.</summary>
    public enum ChatBoxTextFormat
    {

        /// <summary>Markdown, as in <see cref="MarkdownView"/>.</summary>
        Markdown,

        /// <summary>The characters as they are.</summary>
        PlainText,

        /// <summary>Simple HTML with CSS, as in <see cref="HtmlView"/>.</summary>
        Html
    }

    /// <summary>Where a message is on its way, shown beside its time.</summary>
    public enum ChatBoxMessageStatus
    {

        /// <summary>Nothing is shown.</summary>
        None,

        /// <summary>The message is being sent.</summary>
        Sending,

        /// <summary>The message was sent.</summary>
        Sent,

        /// <summary>The message was read.</summary>
        Read,

        /// <summary>The message could not be sent.</summary>
        Failed
    }

    /// <summary>Where a <see cref="ChatBoxTool"/> is shown.</summary>
    public enum ChatBoxToolPlacement
    {

        /// <summary>Below the text the user writes.</summary>
        Input,

        /// <summary>At the end of the header.</summary>
        Header,

        /// <summary>Under each message of the other users.</summary>
        Message
    }

    /// <summary>What a <see cref="ChatBoxTool"/> does when it is clicked.</summary>
    public enum ChatBoxToolKind
    {

        /// <summary>It raises <see cref="ChatBox.ToolClick"/>.</summary>
        Button,

        /// <summary>It turns on or off, then raises <see cref="ChatBox.ToolClick"/>.</summary>
        Toggle,

        /// <summary>It opens a menu of its <see cref="ChatBoxTool.Items"/>, each of which raises <see cref="ChatBox.ToolClick"/>.</summary>
        Menu
    }

    /// <summary>A message (<see cref="ChatBox.MessageSent"/>).</summary>
    public class ChatBoxMessageEventArgs : EventArgs
    {
        /// <summary>Initializes the event data.</summary>
        /// <param name="message">The message.</param>
        public ChatBoxMessageEventArgs(ChatBoxMessage message) => Message = message;

        /// <summary>Gets the message.</summary>
        public ChatBoxMessage Message { get; }
    }

    /// <summary>A message about to be sent (<see cref="ChatBox.MessageSending"/>): it can be changed or canceled.</summary>
    public class ChatBoxMessageSendingEventArgs : CancelEventArgs
    {
        /// <summary>Initializes the event data.</summary>
        /// <param name="message">The message.</param>
        public ChatBoxMessageSendingEventArgs(ChatBoxMessage message) => Message = message;

        /// <summary>Gets the message. When the event is canceled, what the user wrote stays in the input.</summary>
        public ChatBoxMessage Message { get; }
    }

    /// <summary>A clicked tool (<see cref="ChatBox.ToolClick"/>).</summary>
    public class ChatBoxToolEventArgs : EventArgs
    {
        /// <summary>Initializes the event data.</summary>
        /// <param name="tool">The tool, or the item of its menu.</param>
        /// <param name="message">The message it is under, or null.</param>
        public ChatBoxToolEventArgs(ChatBoxTool tool, ChatBoxMessage message)
        {
            Tool = tool;
            Message = message;
        }

        /// <summary>Gets the tool. For a menu, the item that was picked.</summary>
        public ChatBoxTool Tool { get; }

        /// <summary>Gets the message of a tool under a message, or null.</summary>
        public ChatBoxMessage Message { get; }
    }

    /// <summary>A clicked attachment (<see cref="ChatBox.AttachmentClick"/>).</summary>
    public class ChatBoxAttachmentEventArgs : EventArgs
    {
        /// <summary>Initializes the event data.</summary>
        /// <param name="attachment">The attachment.</param>
        /// <param name="message">The message it belongs to.</param>
        public ChatBoxAttachmentEventArgs(ChatBoxAttachmentPart attachment, ChatBoxMessage message)
        {
            Attachment = attachment;
            Message = message;
        }

        /// <summary>Gets the attachment.</summary>
        public ChatBoxAttachmentPart Attachment { get; }

        /// <summary>Gets the message.</summary>
        public ChatBoxMessage Message { get; }
    }

    /// <summary>How the user attached a file.</summary>
    public enum ChatBoxAttachmentSource
    {
        /// <summary>With the add button and the file dialog.</summary>
        Picker,

        /// <summary>Dropped on the control.</summary>
        Drop,

        /// <summary>Pasted into the input.</summary>
        Paste
    }

    /// <summary>Provides data for <see cref="ChatBox.AttachmentAdding"/>.</summary>
    public class ChatBoxAttachmentAddingEventArgs : CancelEventArgs
    {
        /// <summary>Initializes the data.</summary>
        /// <param name="attachment">The attachment.</param>
        /// <param name="source">How the user attached it.</param>
        public ChatBoxAttachmentAddingEventArgs(ChatBoxAttachmentPart attachment, ChatBoxAttachmentSource source)
        {
            Attachment = attachment;
            Source = source;
        }

        /// <summary>Gets the attachment. Its content can be read (<see cref="ChatBoxAttachmentPart.OpenRead"/>).</summary>
        public ChatBoxAttachmentPart Attachment { get; }

        /// <summary>Gets how the user attached it.</summary>
        public ChatBoxAttachmentSource Source { get; }
    }

    /// <summary>Base of the objects a <see cref="ChatBox"/> shows: they report their changes.</summary>
    public abstract class ChatBoxObject : INotifyPropertyChanged
    {
        private protected ChatBoxObject()
        {
        }

        /// <summary>Occurs when a property changes, on the thread that changed it.</summary>
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Sets a field and reports the change.</summary>
        private protected void Set<T>(ref T field, T value, [Runtime.CompilerServices.CallerMemberName] string name = null)
        {
            if (!EqualityComparer<T>.Default.Equals(field, value))
            {
                field = value;
                OnPropertyChanged(name);
            }
        }

        /// <summary>Raises <see cref="PropertyChanged"/>.</summary>
        /// <param name="name">The name of the property.</param>
        protected virtual void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Someone who writes messages. Two users with the same <see cref="Id"/> are the same person.</summary>
    public class ChatBoxUser : ChatBoxObject
    {
        private string id;
        private string name = string.Empty;
        private string imageSource = string.Empty;

        /// <summary>Initializes a user without a name.</summary>
        public ChatBoxUser()
        {
        }

        /// <summary>Initializes a user.</summary>
        /// <param name="name">The name shown above the messages.</param>
        /// <param name="id">What identifies the user, or null for the name.</param>
        public ChatBoxUser(string name, string id = null)
        {
            Name = name;
            Id = id;
        }

        /// <summary>Gets or sets what identifies the user. The name when it was not set.</summary>
        public string Id { get => id ?? name; set => Set(ref id, value); }

        /// <summary>Gets or sets the name shown above the messages.</summary>
        public string Name { get => name; set => Set(ref name, value ?? string.Empty); }

        /// <summary>Gets or sets the picture, as in <see cref="Avatar.ImageSource"/>. Without one the initials are shown.</summary>
        public string ImageSource { get => imageSource; set => Set(ref imageSource, value ?? string.Empty); }

        internal static bool Same(ChatBoxUser a, ChatBoxUser b) => ReferenceEquals(a, b) || (a is not null && b is not null && a.Id == b.Id);

        /// <summary>Returns the name.</summary>
        /// <returns>The name.</returns>
        public override string ToString() => Name;
    }
}
