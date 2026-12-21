// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// A button, a toggle or a menu of the application in a <see cref="ChatBox"/>: in the header, below the text the user
    /// writes, or under each message.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    chatBox.Tools.Add(new ChatBoxTool("Scan a barcode") { Icon = "barcode.svg", Placement = ChatBoxToolPlacement.Input });
    ///    chatBox.ToolClick += (sender, e) => Run(e.Tool.Name, e.Message);
    /// ]]>
    /// </code>
    /// </example>
    [System.Windows.Markup.ContentProperty(nameof(Items))]
    public class ChatBoxTool : ChatBoxObject
    {
        private string name;
        private string text = string.Empty;
        private string icon = string.Empty;
        private ChatBoxToolPlacement placement;
        private ChatBoxToolKind kind;
        private bool isChecked;
        private bool isEnabled = true;
        private bool isVisible = true;
        private object tag;

        /// <summary>Initializes a tool without a text.</summary>
        public ChatBoxTool()
        {
            Items = new ObservableCollection<ChatBoxTool>();
            Items.CollectionChanged += (s, e) => OnPropertyChanged(nameof(Items));
        }

        /// <summary>Initializes a tool.</summary>
        /// <param name="text">What it does: the text of the button, or its tooltip when it has an icon.</param>
        public ChatBoxTool(string text)
            : this() => Text = text;

        /// <summary>Gets or sets the name the application knows the tool by. The text when it was not set.</summary>
        public string Name { get => name ?? text; set => Set(ref name, value); }

        /// <summary>Gets or sets what the tool does: the text of the button, or its tooltip and accessible name when it has an icon.</summary>
        public string Text { get => text; set => Set(ref text, value ?? string.Empty); }

        /// <summary>Gets or sets the icon: an SVG file, markup, path data or a data URI, drawn in the color of the text, or an image.</summary>
        public string Icon { get => icon; set => Set(ref icon, value ?? string.Empty); }

        /// <summary>Gets or sets where the tool is shown.</summary>
        public ChatBoxToolPlacement Placement { get => placement; set => Set(ref placement, value); }

        /// <summary>Gets or sets what a click does.</summary>
        public ChatBoxToolKind Kind { get => kind; set => Set(ref kind, value); }

        /// <summary>
        /// Gets or sets whether a toggle is on. A toggle under the messages has a state for each one, in
        /// <see cref="ChatBoxMessage.CheckedTools"/>.
        /// </summary>
        public bool IsChecked { get => isChecked; set => Set(ref isChecked, value); }

        /// <summary>Gets or sets whether the tool can be clicked.</summary>
        public bool IsEnabled { get => isEnabled; set => Set(ref isEnabled, value); }

        /// <summary>Gets or sets whether the tool is shown.</summary>
        public bool IsVisible { get => isVisible; set => Set(ref isVisible, value); }

        /// <summary>Gets or sets an object of the application.</summary>
        public object Tag { get => tag; set => Set(ref tag, value); }

        /// <summary>Gets the items of a menu.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ObservableCollection<ChatBoxTool> Items { get; }

        /// <summary>Returns the text.</summary>
        /// <returns>The text.</returns>
        public override string ToString() => Text;
    }

    /// <summary>The tools of a <see cref="ChatBox"/>. It reports changes of the tools too.</summary>
    public class ChatBoxToolCollection : ObservableCollection<ChatBoxTool>
    {
        /// <summary>Gets the first tool with a name, or null.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The tool, or null.</returns>
        public ChatBoxTool this[string name] => this.FirstOrDefault(t => t.Name == name);

        /// <summary>A tool was added, removed or changed.</summary>
        internal event EventHandler Changed;

        /// <inheritdoc/>
        protected override void InsertItem(int index, ChatBoxTool item)
        {
            ArgumentNullException.ThrowIfNull(item);
            item.PropertyChanged += ToolChanged;
            base.InsertItem(index, item);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <inheritdoc/>
        protected override void SetItem(int index, ChatBoxTool item)
        {
            ArgumentNullException.ThrowIfNull(item);
            this[index].PropertyChanged -= ToolChanged;
            item.PropertyChanged += ToolChanged;
            base.SetItem(index, item);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <inheritdoc/>
        protected override void RemoveItem(int index)
        {
            this[index].PropertyChanged -= ToolChanged;
            base.RemoveItem(index);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <inheritdoc/>
        protected override void ClearItems()
        {
            foreach (ChatBoxTool tool in this)
            {
                tool.PropertyChanged -= ToolChanged;
            }

            base.ClearItems();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void ToolChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);
    }
}
