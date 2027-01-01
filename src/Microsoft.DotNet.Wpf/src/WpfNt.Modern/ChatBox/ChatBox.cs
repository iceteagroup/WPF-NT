// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace System.Windows.Controls
{

    /// <summary>
    /// Shows a conversation and lets the user write in it. The application fills it: the control knows nothing about where
    /// messages come from or go to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Messages are Markdown, plain text or HTML, with attachments and controls of the application between them
    /// (<see cref="PartTemplates"/>) or inside their text (<see cref="BlockTemplates"/>). A message can grow while it is
    /// shown (<see cref="ChatBoxMessage.AppendText"/>, from any thread); the list follows it when the user is at the end.
    /// </para>
    /// <para>
    /// <see cref="Header"/>, <see cref="InputArea"/> and <see cref="EmptyView"/> replace a whole region. Every color has a
    /// palette name that starts with <c>ChatBox.</c> or <c>Markdown.</c> (see <see cref="ModernTheme"/>).
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    chatBox.User = me;
    ///    chatBox.MessageSent += (sender, e) => service.Post(e.Message);
    ///    chatBox.Messages.Add(new ChatBoxMessage(anna, "Only **Outback Lager** is still short."));
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Messages)), DefaultEvent(nameof(MessageSent))]
    [Description("A conversation with formatted messages, tools and controls of the application, and an input.")]
    [System.Windows.Markup.ContentProperty(nameof(Messages))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    [TemplatePart(Name = RootName, Type = typeof(FrameworkElement))]
    [TemplatePart(Name = MessagesName, Type = typeof(Decorator))]
    [TemplatePart(Name = InputName, Type = typeof(TextBox))]
    [TemplatePart(Name = SendName, Type = typeof(ButtonBase))]
    [TemplatePart(Name = HeaderToolsName, Type = typeof(Panel))]
    [TemplatePart(Name = InputToolsName, Type = typeof(Panel))]
    [TemplatePart(Name = SuggestionsName, Type = typeof(Panel))]
    [TemplatePart(Name = AttachmentsName, Type = typeof(Panel))]
    [TemplatePart(Name = AttachName, Type = typeof(ButtonBase))]
    public partial class ChatBox : Control
    {
        private const string RootName = "PART_Root";
        private const string MessagesName = "PART_Messages";
        private const string InputName = "PART_Input";
        private const string SendName = "PART_Send";
        private const string HeaderToolsName = "PART_HeaderTools";
        private const string InputToolsName = "PART_InputTools";
        private const string SuggestionsName = "PART_Suggestions";
        private const string AttachmentsName = "PART_Attachments";
        private const string AttachName = "PART_Attach";

        private readonly ChatBoxMessageList _list;

        #region Dependency properties

        private static DependencyProperty Register(string name, Type type, object value, PropertyChangedCallback changed = null, bool twoWay = false) =>
            DependencyProperty.Register(name, type, typeof(ChatBox),
                new FrameworkPropertyMetadata(value, twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : FrameworkPropertyMetadataOptions.None, changed));

        private static readonly PropertyChangedCallback s_listChanged = (d, e) => ((ChatBox)d)._list.UpdateView();

        /// <summary>Identifies the <see cref="Messages"/> dependency property.</summary>
        public static readonly DependencyProperty MessagesProperty = Register(nameof(Messages), typeof(ChatBoxMessageCollection), null, (d, e) => ((ChatBox)d).OnMessagesChanged(e));

        /// <summary>Identifies the <see cref="User"/> dependency property.</summary>
        public static readonly DependencyProperty UserProperty = Register(nameof(User), typeof(ChatBoxUser), null, s_listChanged);

        /// <summary>Identifies the <see cref="TypingUsers"/> dependency property.</summary>
        public static readonly DependencyProperty TypingUsersProperty = Register(nameof(TypingUsers), typeof(ObservableCollection<ChatBoxUser>), null, (d, e) => ((ChatBox)d).OnTypingUsersChanged(e));

        /// <summary>Identifies the <see cref="Suggestions"/> dependency property.</summary>
        public static readonly DependencyProperty SuggestionsProperty = Register(nameof(Suggestions), typeof(ObservableCollection<string>), null, (d, e) => ((ChatBox)d).OnSuggestionsChanged(e));

        /// <summary>Identifies the <see cref="Title"/> dependency property.</summary>
        public static readonly DependencyProperty TitleProperty = Register(nameof(Title), typeof(string), string.Empty, (d, e) => ((ChatBox)d).UpdateHeader());

        /// <summary>Identifies the <see cref="Subtitle"/> dependency property.</summary>
        public static readonly DependencyProperty SubtitleProperty = Register(nameof(Subtitle), typeof(string), string.Empty, (d, e) => ((ChatBox)d).UpdateHeader());

        /// <summary>Identifies the <see cref="Header"/> dependency property.</summary>
        public static readonly DependencyProperty HeaderProperty = Register(nameof(Header), typeof(object), null, (d, e) => ((ChatBox)d).UpdateHeader());

        /// <summary>Identifies the <see cref="HeaderTemplate"/> dependency property.</summary>
        public static readonly DependencyProperty HeaderTemplateProperty = Register(nameof(HeaderTemplate), typeof(DataTemplate), null, (d, e) => ((ChatBox)d).UpdateHeader());

        /// <summary>Identifies the <see cref="InputArea"/> dependency property.</summary>
        public static readonly DependencyProperty InputAreaProperty = Register(nameof(InputArea), typeof(object), null, (d, e) => ((ChatBox)d).UpdateInput());

        /// <summary>Identifies the <see cref="InputAreaTemplate"/> dependency property.</summary>
        public static readonly DependencyProperty InputAreaTemplateProperty = Register(nameof(InputAreaTemplate), typeof(DataTemplate), null, (d, e) => ((ChatBox)d).UpdateInput());

        /// <summary>Identifies the <see cref="EmptyView"/> dependency property.</summary>
        public static readonly DependencyProperty EmptyViewProperty = Register(nameof(EmptyView), typeof(object), null, (d, e) => ((ChatBox)d).UpdateEmpty());

        /// <summary>Identifies the <see cref="EmptyViewTemplate"/> dependency property.</summary>
        public static readonly DependencyProperty EmptyViewTemplateProperty = Register(nameof(EmptyViewTemplate), typeof(DataTemplate), null, (d, e) => ((ChatBox)d).UpdateEmpty());

        /// <summary>Identifies the <see cref="Placeholder"/> dependency property.</summary>
        public static readonly DependencyProperty PlaceholderProperty = Register(nameof(Placeholder), typeof(string), null, (d, e) => ((ChatBox)d).UpdateInput());

        /// <summary>Identifies the <see cref="InputText"/> dependency property.</summary>
        public static readonly DependencyProperty InputTextProperty = Register(nameof(InputText), typeof(string), string.Empty, (d, e) => ((ChatBox)d).UpdateInput(), twoWay: true);

        /// <summary>Identifies the <see cref="InputFormat"/> dependency property.</summary>
        public static readonly DependencyProperty InputFormatProperty = Register(nameof(InputFormat), typeof(ChatBoxTextFormat), ChatBoxTextFormat.PlainText);

        /// <summary>Identifies the <see cref="SendOnEnter"/> dependency property.</summary>
        public static readonly DependencyProperty SendOnEnterProperty = Register(nameof(SendOnEnter), typeof(bool), true);

        /// <summary>Identifies the <see cref="IsBusy"/> dependency property.</summary>
        public static readonly DependencyProperty IsBusyProperty = Register(nameof(IsBusy), typeof(bool), false, (d, e) => ((ChatBox)d).UpdateInput());

        /// <summary>Identifies the <see cref="IsReadOnly"/> dependency property.</summary>
        public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), typeof(bool), false, (d, e) => ((ChatBox)d).UpdateInput());

        /// <summary>Identifies the <see cref="CanAttach"/> dependency property.</summary>
        public static readonly DependencyProperty CanAttachProperty = Register(nameof(CanAttach), typeof(bool), false, (d, e) => ((ChatBox)d).OnCanAttachChanged());

        /// <summary>Identifies the <see cref="AllowedExtensions"/> dependency property.</summary>
        public static readonly DependencyProperty AllowedExtensionsProperty = Register(nameof(AllowedExtensions), typeof(string[]), Array.Empty<string>());

        /// <summary>Identifies the <see cref="ShowAvatars"/> dependency property.</summary>
        public static readonly DependencyProperty ShowAvatarsProperty = Register(nameof(ShowAvatars), typeof(bool), true, s_listChanged);

        /// <summary>Identifies the <see cref="ShowDays"/> dependency property.</summary>
        public static readonly DependencyProperty ShowDaysProperty = Register(nameof(ShowDays), typeof(bool), true, s_listChanged);

        /// <summary>Identifies the <see cref="TimeFormat"/> dependency property.</summary>
        public static readonly DependencyProperty TimeFormatProperty = Register(nameof(TimeFormat), typeof(string), "t", s_listChanged);

        /// <summary>Identifies the <see cref="CornerRadius"/> dependency property.</summary>
        public static readonly DependencyProperty CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner(typeof(ChatBox));

        /// <summary>Identifies the <see cref="BubbleRadius"/> dependency property.</summary>
        public static readonly DependencyProperty BubbleRadiusProperty = Register(nameof(BubbleRadius), typeof(double), 10.0, (d, e) => ((ChatBox)d).OnBubbleRadiusChanged());

        /// <summary>Identifies the <see cref="StyleSheet"/> dependency property.</summary>
        public static readonly DependencyProperty StyleSheetProperty = Register(nameof(StyleSheet), typeof(string), null, (d, e) => ((ChatBox)d)._list.StyleSheet = (string)e.NewValue);

        /// <summary>Identifies the <see cref="CodeHighlighter"/> dependency property.</summary>
        public static readonly DependencyProperty CodeHighlighterProperty = Register(nameof(CodeHighlighter), typeof(Func<string, string, IEnumerable<MarkupHighlight>>), null, (d, e) => ((ChatBox)d)._list.CodeHighlighter = (Func<string, string, IEnumerable<MarkupHighlight>>)e.NewValue);

        #endregion

        static ChatBox()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ChatBox), new FrameworkPropertyMetadata(typeof(ChatBox)));
            IsTabStopProperty.OverrideMetadata(typeof(ChatBox), new FrameworkPropertyMetadata(false));
        }

        /// <summary>Initializes an empty conversation.</summary>
        public ChatBox()
        {
            PartTemplates = new ChatBoxPartTemplateCollection();
            Tools = new ChatBoxToolCollection();
            Attachments = new ObservableCollection<ChatBoxAttachmentPart>();
            _list = new ChatBoxMessageList(this);
            _list.LinkClick += (s, e) => OnLinkClick(e);
            _list.ImageLoading += (s, e) => OnImageLoading(e);
            PartTemplates.CollectionChanged += (s, e) => _list.TemplatesChanged();
            Tools.Changed += (s, e) => OnToolsChanged();
            Attachments.CollectionChanged += AttachmentsChanged;
            SetCurrentValue(MessagesProperty, new ChatBoxMessageCollection());
            SetCurrentValue(TypingUsersProperty, new ObservableCollection<ChatBoxUser>());
            SetCurrentValue(SuggestionsProperty, new ObservableCollection<string>());
        }

        #region Events

        /// <summary>Occurs when the user sends a message, before it is added: it can be changed or canceled.</summary>
        [Category("Action"), Description("Occurs before a message the user wrote is added. It can be changed or canceled.")]
        public event EventHandler<ChatBoxMessageSendingEventArgs> MessageSending;

        /// <summary>Occurs after a message the user wrote was added to <see cref="Messages"/>.</summary>
        [Category("Action"), Description("Occurs after a message the user wrote was added.")]
        public event EventHandler<ChatBoxMessageEventArgs> MessageSent;

        /// <summary>Occurs when the stop button is clicked, which is there while <see cref="IsBusy"/> is true.</summary>
        [Category("Action"), Description("Occurs when the stop button is clicked.")]
        public event EventHandler StopClick;

        /// <summary>Occurs when a tool or an item of its menu is clicked.</summary>
        [Category("Action"), Description("Occurs when a tool is clicked, with the message it is under.")]
        public event EventHandler<ChatBoxToolEventArgs> ToolClick;

        /// <summary>
        /// Occurs for each file the user attaches (<see cref="CanAttach"/>), before it is in <see cref="Attachments"/>: the
        /// application can refuse it, or start to upload it (<see cref="ChatBoxAttachmentPart.OpenRead"/>,
        /// <see cref="ChatBoxAttachmentPart.Progress"/>). For a file that <see cref="AllowedExtensions"/> does not allow,
        /// <see cref="CancelEventArgs.Cancel"/> is already true. The control uploads nothing by itself.
        /// </summary>
        [Category("Action"), Description("Occurs for each file the user attaches, before it is added. It can be canceled.")]
        public event EventHandler<ChatBoxAttachmentAddingEventArgs> AttachmentAdding;

        /// <summary>Occurs when a link in a message is clicked. The control does not open it.</summary>
        [Category("Action"), Description("Occurs when a link is clicked. The application decides what opens.")]
        public event EventHandler<MarkupLinkEventArgs> LinkClick;

        /// <summary>Occurs when an attachment of a message is clicked. The control does not open it.</summary>
        [Category("Action"), Description("Occurs when an attachment is clicked. The application decides what opens.")]
        public event EventHandler<ChatBoxAttachmentEventArgs> AttachmentClick;

        /// <summary>Occurs once for each image source in the messages. The control loads nothing by itself.</summary>
        [Category("Behavior"), Description("Occurs when a message contains an image. The application supplies the ones it allows.")]
        public event EventHandler<MarkupImageEventArgs> ImageLoading;

        /// <summary>
        /// Occurs when the user scrolls to the first message, so that the application can add earlier ones
        /// (<see cref="ChatBoxMessageCollection.InsertOlder"/>). The view stays where it is.
        /// </summary>
        [Category("Behavior"), Description("Occurs when the user scrolls to the first message.")]
        public event EventHandler LoadOlder;

        /// <summary>Raises <see cref="MessageSending"/>.</summary>
        /// <param name="e">The message.</param>
        protected virtual void OnMessageSending(ChatBoxMessageSendingEventArgs e) => MessageSending?.Invoke(this, e);

        /// <summary>Raises <see cref="MessageSent"/>.</summary>
        /// <param name="e">The message.</param>
        protected virtual void OnMessageSent(ChatBoxMessageEventArgs e) => MessageSent?.Invoke(this, e);

        /// <summary>Raises <see cref="StopClick"/>.</summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnStopClick(EventArgs e) => StopClick?.Invoke(this, e);

        /// <summary>Raises <see cref="ToolClick"/>.</summary>
        /// <param name="e">The tool.</param>
        protected virtual void OnToolClick(ChatBoxToolEventArgs e) => ToolClick?.Invoke(this, e);

        /// <summary>Raises <see cref="AttachmentAdding"/>.</summary>
        /// <param name="e">The attachment.</param>
        protected virtual void OnAttachmentAdding(ChatBoxAttachmentAddingEventArgs e) => AttachmentAdding?.Invoke(this, e);

        /// <summary>Raises <see cref="LinkClick"/>.</summary>
        /// <param name="e">The link.</param>
        protected virtual void OnLinkClick(MarkupLinkEventArgs e) => LinkClick?.Invoke(this, e);

        /// <summary>Raises <see cref="AttachmentClick"/>.</summary>
        /// <param name="e">The attachment.</param>
        protected virtual void OnAttachmentClick(ChatBoxAttachmentEventArgs e) => AttachmentClick?.Invoke(this, e);

        /// <summary>Raises <see cref="ImageLoading"/>.</summary>
        /// <param name="e">The image.</param>
        protected virtual void OnImageLoading(MarkupImageEventArgs e) => ImageLoading?.Invoke(this, e);

        /// <summary>Raises <see cref="LoadOlder"/>.</summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnLoadOlder(EventArgs e) => LoadOlder?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>Gets or sets the messages, from the oldest to the newest.</summary>
        [Category("Data"), Description("The messages, from the oldest to the newest.")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ChatBoxMessageCollection Messages { get => (ChatBoxMessageCollection)GetValue(MessagesProperty); set => SetValue(MessagesProperty, value); }

        /// <summary>Gets or sets who is writing. The messages of this user are shown on the right.</summary>
        [Category("Data"), DefaultValue(null), Description("Who is writing. Their messages are shown on the right.")]
        public ChatBoxUser User { get => (ChatBoxUser)GetValue(UserProperty); set => SetValue(UserProperty, value); }

        /// <summary>Gets or sets who is typing now, shown under the last message.</summary>
        [Category("Data"), Description("Who is typing now.")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ObservableCollection<ChatBoxUser> TypingUsers { get => (ObservableCollection<ChatBoxUser>)GetValue(TypingUsersProperty); set => SetValue(TypingUsersProperty, value); }

        /// <summary>Gets or sets replies the user can pick instead of writing. A click sends the text.</summary>
        [Category("Data"), Description("Replies the user can pick instead of writing.")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ObservableCollection<string> Suggestions { get => (ObservableCollection<string>)GetValue(SuggestionsProperty); set => SetValue(SuggestionsProperty, value); }

        /// <summary>Gets the files that go with the next message, shown above its text. The user adds them when <see cref="CanAttach"/> is true; the application can too.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ObservableCollection<ChatBoxAttachmentPart> Attachments { get; }

        /// <summary>Gets the buttons, toggles and menus of the application.</summary>
        [Category("Behavior"), Description("Buttons, toggles and menus in the header, the input and under messages.")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ChatBoxToolCollection Tools { get; }

        /// <summary>Gets the controls shown for fenced blocks of Markdown messages, by the name of the block.</summary>
        [Category("Appearance"), Description("Controls of the application inside the text of messages, by the name of the block.")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public MarkupTemplateCollection BlockTemplates => _list.BlockTemplates;

        /// <summary>Gets the functions that show tags of the application in messages (see <see cref="MarkupControl.TagHandlers"/>).</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public MarkupTagHandlerCollection TagHandlers => _list.TagHandlers;

        /// <summary>Gets or sets the function that colors the code in messages, or null (see <see cref="MarkupControl.CodeHighlighter"/>).</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<string, string, IEnumerable<MarkupHighlight>> CodeHighlighter { get => (Func<string, string, IEnumerable<MarkupHighlight>>)GetValue(CodeHighlighterProperty); set => SetValue(CodeHighlighterProperty, value); }

        /// <summary>Gets the controls shown for message parts, by the type of the part.</summary>
        [Category("Appearance"), Description("Controls of the application for the parts of messages, by the type of the part.")]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ChatBoxPartTemplateCollection PartTemplates { get; }

        /// <summary>Gets or sets the title of the header.</summary>
        [Category("Appearance"), DefaultValue(""), Description("The title of the header.")]
        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

        /// <summary>Gets or sets the smaller text under the title, for who takes part for example.</summary>
        [Category("Appearance"), DefaultValue(""), Description("The smaller text under the title.")]
        public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

        /// <summary>Gets or sets what is shown in place of the header, or null for the title and the header tools.</summary>
        [Category("Appearance"), DefaultValue(null), Description("Replaces the header.")]
        public object Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }

        /// <summary>Gets or sets the template of <see cref="Header"/>.</summary>
        [Category("Appearance"), DefaultValue(null), Description("The template of Header.")]
        public DataTemplate HeaderTemplate { get => (DataTemplate)GetValue(HeaderTemplateProperty); set => SetValue(HeaderTemplateProperty, value); }

        /// <summary>Gets or sets what is shown in place of the input. It can call <see cref="Send(string)"/>.</summary>
        [Category("Appearance"), DefaultValue(null), Description("Replaces the input.")]
        public object InputArea { get => GetValue(InputAreaProperty); set => SetValue(InputAreaProperty, value); }

        /// <summary>Gets or sets the template of <see cref="InputArea"/>.</summary>
        [Category("Appearance"), DefaultValue(null), Description("The template of InputArea.")]
        public DataTemplate InputAreaTemplate { get => (DataTemplate)GetValue(InputAreaTemplateProperty); set => SetValue(InputAreaTemplateProperty, value); }

        /// <summary>Gets or sets what is shown while there are no messages, or null for a short text.</summary>
        [Category("Appearance"), DefaultValue(null), Description("Shown while there are no messages.")]
        public object EmptyView { get => GetValue(EmptyViewProperty); set => SetValue(EmptyViewProperty, value); }

        /// <summary>Gets or sets the template of <see cref="EmptyView"/>.</summary>
        [Category("Appearance"), DefaultValue(null), Description("The template of EmptyView.")]
        public DataTemplate EmptyViewTemplate { get => (DataTemplate)GetValue(EmptyViewTemplateProperty); set => SetValue(EmptyViewTemplateProperty, value); }

        /// <summary>Gets or sets the text shown in the empty input, or null for the default one.</summary>
        [Category("Appearance"), DefaultValue(null), Description("The text shown in the empty input.")]
        public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }

        /// <summary>Gets or sets what the user has written and not sent yet.</summary>
        [Category("Data"), DefaultValue(""), Description("What the user has written and not sent yet.")]
        public string InputText { get => (string)GetValue(InputTextProperty); set => SetValue(InputTextProperty, value); }

        /// <summary>Gets or sets how the text the user writes is read. The default is plain text.</summary>
        [Category("Behavior"), DefaultValue(ChatBoxTextFormat.PlainText), Description("How the text the user writes is read.")]
        public ChatBoxTextFormat InputFormat { get => (ChatBoxTextFormat)GetValue(InputFormatProperty); set => SetValue(InputFormatProperty, value); }

        /// <summary>
        /// Gets or sets whether Enter sends the message and Shift+Enter starts a new line (the default). When false, Enter
        /// starts a new line and Ctrl+Enter sends.
        /// </summary>
        [Category("Behavior"), DefaultValue(true), Description("Whether Enter sends the message; Shift+Enter starts a new line.")]
        public bool SendOnEnter { get => (bool)GetValue(SendOnEnterProperty); set => SetValue(SendOnEnterProperty, value); }

        /// <summary>
        /// Gets or sets whether the application is working on something the user can stop: the send button is a stop button
        /// (<see cref="StopClick"/>), and nothing is sent.
        /// </summary>
        [Category("Behavior"), DefaultValue(false), Description("Whether the send button is a stop button.")]
        public bool IsBusy { get => (bool)GetValue(IsBusyProperty); set => SetValue(IsBusyProperty, value); }

        /// <summary>Gets or sets whether the conversation can only be read: there is no input.</summary>
        [Category("Behavior"), DefaultValue(false), Description("Whether the conversation can only be read.")]
        public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

        /// <summary>
        /// Gets or sets whether the user can attach files: the message box has an add button that opens the file dialog,
        /// files can be dropped on the control, and files and pictures pasted into the input. The default is false.
        /// </summary>
        [Category("Behavior"), DefaultValue(false), Description("Whether the user can add files with a button, drop them and paste them.")]
        public bool CanAttach { get => (bool)GetValue(CanAttachProperty); set => SetValue(CanAttachProperty, value); }

        /// <summary>Gets or sets the extensions of the files the user can attach (<c>.pdf</c>), or an empty array for all files.</summary>
        [Category("Behavior"), Description("The extensions of the files the user can attach; empty for all files.")]
        public string[] AllowedExtensions
        {
            get => (string[])GetValue(AllowedExtensionsProperty);
            set => SetValue(AllowedExtensionsProperty, value ?? Array.Empty<string>());
        }

        private bool ShouldSerializeAllowedExtensions() => AllowedExtensions is { Length: > 0 };

        private void ResetAllowedExtensions() => ClearValue(AllowedExtensionsProperty);

        /// <summary>Gets or sets whether the picture or initials of the sender are shown beside a message.</summary>
        [Category("Appearance"), DefaultValue(true), Description("Whether the picture or initials of the sender are shown.")]
        public bool ShowAvatars { get => (bool)GetValue(ShowAvatarsProperty); set => SetValue(ShowAvatarsProperty, value); }

        /// <summary>Gets or sets whether a line with the date separates the messages of different days.</summary>
        [Category("Appearance"), DefaultValue(true), Description("Whether a line with the date separates days.")]
        public bool ShowDays { get => (bool)GetValue(ShowDaysProperty); set => SetValue(ShowDaysProperty, value); }

        /// <summary>Gets or sets the format of the time of a message. The default is <c>t</c>, the short time of the culture.</summary>
        [Category("Appearance"), DefaultValue("t"), Description("The format of the time of a message.")]
        public string TimeFormat { get => (string)GetValue(TimeFormatProperty); set => SetValue(TimeFormatProperty, value); }

        /// <summary>Gets or sets the corner radius of the control.</summary>
        [Category("Appearance"), Description("The corner radius of the control.")]
        public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }

        /// <summary>Gets or sets the corner radius of message bubbles, the input and the suggestions.</summary>
        [Category("Appearance"), DefaultValue(10.0), Description("The corner radius of message bubbles, the input and the suggestions.")]
        public double BubbleRadius { get => (double)GetValue(BubbleRadiusProperty); set => SetValue(BubbleRadiusProperty, value); }

        /// <summary>Gets or sets a CSS style sheet for the text of messages, or null (see <see cref="MarkupControl.StyleSheet"/>).</summary>
        [Category("Appearance"), DefaultValue(null), Description("CSS of the application for the text of messages.")]
        public string StyleSheet { get => (string)GetValue(StyleSheetProperty); set => SetValue(StyleSheetProperty, value); }

        /// <summary>Gets the text selected in the messages, or an empty string.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string SelectedText => _list.SelectedText;

        #endregion

        #region Methods

        /// <summary>
        /// Sends what the user has written, as the send button does: <see cref="MessageSending"/>, the new message in
        /// <see cref="Messages"/>, then <see cref="MessageSent"/>.
        /// </summary>
        /// <returns>The message, or null when there was nothing to send, it was canceled, <see cref="IsBusy"/> is true or an attachment is not ready.</returns>
        public ChatBoxMessage Send()
        {
            if (!AttachmentsReady)
            {
                return null;
            }

            string text = (InputText ?? string.Empty).Trim();
            ChatBoxAttachmentPart[] files = Attachments.ToArray();
            ChatBoxMessage message = Send(text, files);
            if (message is not null)
            {
                SetCurrentValue(InputTextProperty, string.Empty);
                foreach (ChatBoxAttachmentPart file in files)
                {
                    Attachments.Remove(file);
                }

                Sent(message);
            }

            return message;
        }

        /// <summary>Sends a text of the user, as a suggestion does. What is written in the input stays.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The message, or null when there was nothing to send, it was canceled or <see cref="IsBusy"/> is true.</returns>
        public ChatBoxMessage Send(string text)
        {
            ChatBoxMessage message = Send(text?.Trim(), Array.Empty<ChatBoxAttachmentPart>());
            if (message is not null)
            {
                Sent(message);
            }

            return message;
        }

        private ChatBoxMessage Send(string text, ChatBoxAttachmentPart[] files)
        {
            if (IsBusy || (string.IsNullOrEmpty(text) && files.Length == 0))
            {
                return null;
            }

            var message = new ChatBoxMessage(User);
            foreach (ChatBoxAttachmentPart file in files)
            {
                message.Parts.Add(file);
            }

            if (!string.IsNullOrEmpty(text))
            {
                message.Parts.Add(new ChatBoxTextPart(text, InputFormat));
            }

            var e = new ChatBoxMessageSendingEventArgs(message);
            OnMessageSending(e);
            return e.Cancel ? null : message;
        }

        private void Sent(ChatBoxMessage message)
        {
            Messages?.Add(message);
            OnMessageSent(new ChatBoxMessageEventArgs(message));
        }

        /// <summary>Shows the last message, and follows the end again.</summary>
        public void ScrollToEnd() => _list.ScrollToEnd();

        /// <summary>Scrolls to a message.</summary>
        /// <param name="message">The message.</param>
        public void ScrollIntoView(ChatBoxMessage message)
        {
            ArgumentNullException.ThrowIfNull(message);
            _list.ScrollTo(message);
        }

        /// <summary>Moves the keyboard to the input.</summary>
        /// <returns>Whether the input has it.</returns>
        public bool FocusInput() => _input?.Focus() == true;

        /// <summary>Gets the text a message shows, without the markup.</summary>
        /// <param name="message">The message.</param>
        /// <returns>The text.</returns>
        public string GetPlainText(ChatBoxMessage message)
        {
            ArgumentNullException.ThrowIfNull(message);
            return _list.PlainText(message);
        }

        /// <summary>Shows an image that was not there when <see cref="ImageLoading"/> occurred (see <see cref="MarkupControl.SetImage"/>).</summary>
        /// <param name="source">The source, as the event gave it.</param>
        /// <param name="image">The image, or null to show the alternative text.</param>
        public void SetImage(string source, ImageSource image) => _list.SetImage(source, image);

        #endregion

        internal ChatBoxMessageList List => _list;

        internal void RaiseLoadOlder() => OnLoadOlder(EventArgs.Empty);

        internal void ClickTool(ChatBoxTool tool, ChatBoxMessage message) => OnToolClick(new ChatBoxToolEventArgs(tool, message));

        internal void ClickAttachment(ChatBoxAttachmentPart attachment, ChatBoxMessage message) => OnAttachmentClick(new ChatBoxAttachmentEventArgs(attachment, message));

        private void OnMessagesChanged(DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is null)
            {
                // Without a collection the list is empty; the property never stays null.
                SetCurrentValue(MessagesProperty, new ChatBoxMessageCollection());
                return;
            }

            if (_observed is not null)
            {
                _observed.CollectionChanged -= MessagesCollectionChanged;
            }

            ChatBoxMessageCollection old = _observed;
            _observed = (ChatBoxMessageCollection)e.NewValue;
            _observed.CollectionChanged += MessagesCollectionChanged;
            _list.Attach(old, _observed);
            UpdateEmpty();
        }

        private ChatBoxMessageCollection _observed;

        private void MessagesCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => UpdateEmpty();

        private void OnTypingUsersChanged(DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is INotifyCollectionChanged old)
            {
                old.CollectionChanged -= TypingUsersCollectionChanged;
            }

            if (e.NewValue is null)
            {
                SetCurrentValue(TypingUsersProperty, new ObservableCollection<ChatBoxUser>());
                return;
            }

            ((INotifyCollectionChanged)e.NewValue).CollectionChanged += TypingUsersCollectionChanged;
            _list.UpdateView();
        }

        private void TypingUsersCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => _list.UpdateView();

        private void OnSuggestionsChanged(DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is INotifyCollectionChanged old)
            {
                old.CollectionChanged -= SuggestionsCollectionChanged;
            }

            if (e.NewValue is null)
            {
                SetCurrentValue(SuggestionsProperty, new ObservableCollection<string>());
                return;
            }

            ((INotifyCollectionChanged)e.NewValue).CollectionChanged += SuggestionsCollectionChanged;
            UpdateSuggestions();
        }

        private void SuggestionsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => UpdateSuggestions();

        private void OnToolsChanged()
        {
            _list.ToolsChanged();
            UpdateTools();
        }
    }
}
