// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;

namespace System.Windows.Controls
{

    /// <summary>
    /// A part of a message: text, an attachment, or an object of the application shown by a control of its own
    /// (<see cref="ChatBox.PartTemplates"/>).
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    chatBox.PartTemplates["order"] = part => new OrderCard((Order)part.Data);
    ///    message.Parts.Add(new ChatBoxPart("order", order));
    /// ]]>
    /// </code>
    /// </example>
    public class ChatBoxPart : ChatBoxObject
    {
        internal const string TextType = "text";
        internal const string AttachmentType = "attachment";

        private object data;

        /// <summary>Initializes a part of the application.</summary>
        /// <param name="type">The type, which picks the template.</param>
        /// <param name="data">The object the template shows.</param>
        public ChatBoxPart(string type, object data = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(type);
            Type = type;
            this.data = data;
        }

        /// <summary>Gets the type: the name of the template in <see cref="ChatBox.PartTemplates"/>.</summary>
        public string Type { get; }

        /// <summary>
        /// Gets or sets the object of the application. After <see cref="ChatBoxMessageCollection.LoadJson"/> it is the
        /// <see cref="JsonElement"/> that was read: <see cref="GetData"/> gives it back as an object.
        /// </summary>
        public object Data { get => data; set => Set(ref data, value); }

        /// <summary>Gets <see cref="Data"/> as an object, also when it was loaded from JSON.</summary>
        /// <typeparam name="T">The type of the object.</typeparam>
        /// <param name="options">How the JSON is read, or null for the default options.</param>
        /// <returns>The object, or the default value when there is none.</returns>
        [RequiresUnreferencedCode("Reads a type from JSON by reflection, unless the options have a type resolver.")]
        [RequiresDynamicCode("Reads a type from JSON by reflection, unless the options have a type resolver.")]
        public T GetData<T>(JsonSerializerOptions options = null)
        {
            if (Data is JsonElement json && typeof(T) != typeof(JsonElement))
            {
                T value = json.Deserialize<T>(options);
                data = value;
                return value;
            }

            return Data is T typed ? typed : default;
        }
    }

    /// <summary>Text of a message, which can still grow while it is shown.</summary>
    public class ChatBoxTextPart : ChatBoxPart
    {
        private readonly StringBuilder buffer = new();
        private string text;
        private ChatBoxTextFormat format;

        /// <summary>Initializes a text.</summary>
        /// <param name="text">The text.</param>
        /// <param name="format">How it is read.</param>
        public ChatBoxTextPart(string text = "", ChatBoxTextFormat format = ChatBoxTextFormat.Markdown)
            : base(TextType)
        {
            buffer.Append(text);
            this.format = format;
        }

        /// <summary>Gets or sets the text.</summary>
        public string Text
        {
            get
            {
                lock (buffer)
                {
                    return text ??= buffer.ToString();
                }
            }

            set
            {
                lock (buffer)
                {
                    if (value == Text)
                    {
                        return;
                    }

                    buffer.Clear().Append(value);
                    text = null;
                }

                OnPropertyChanged(nameof(Text));
            }
        }

        /// <summary>Gets or sets how the text is read.</summary>
        public ChatBoxTextFormat Format { get => format; set => Set(ref format, value); }

        /// <summary>Adds text at the end, from any thread.</summary>
        /// <param name="value">The text to add.</param>
        public void AppendText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            lock (buffer)
            {
                buffer.Append(value);
                text = null;
            }

            OnPropertyChanged(nameof(Text));
        }
    }

    /// <summary>A file of a message, shown with its name and size, or as a picture.</summary>
    public class ChatBoxAttachmentPart : ChatBoxPart
    {
        private string name;
        private long? length;
        private string source;
        private ImageSource image;
        private double? progress;
        private string error;
        private Func<Stream> open;

        /// <summary>Initializes an attachment.</summary>
        /// <param name="name">The name of the file.</param>
        /// <param name="source">Where the application finds it, or null. The control does not open it.</param>
        public ChatBoxAttachmentPart(string name, string source = null)
            : base(AttachmentType)
        {
            this.name = name ?? string.Empty;
            this.source = source;
        }

        /// <summary>Gets or sets the name of the file.</summary>
        public string Name { get => name; set => Set(ref name, value ?? string.Empty); }

        /// <summary>Gets or sets the size of the file in bytes, or null when it is not known.</summary>
        public long? Length { get => length; set => Set(ref length, value); }

        /// <summary>Gets or sets where the application finds the file (a path, an address, a key). The control does not open it.</summary>
        public string Source { get => source; set => Set(ref source, value); }

        /// <summary>
        /// Gets or sets a picture shown in place of the name. It is not saved. A picture file the user attaches gets one by
        /// itself.
        /// </summary>
        public ImageSource Image { get => image; set => Set(ref image, value); }

        /// <summary>
        /// Gets or sets how much of the file the application has uploaded or prepared, from 0 to 1, or null (the default)
        /// for nothing to show. A pending message is not sent before it is 1. It can be set from any thread.
        /// </summary>
        public double? Progress { get => progress; set => Set(ref progress, value is double v ? double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1) : null); }

        /// <summary>
        /// Gets or sets why the file cannot be used, shown with its name, or null. A pending message is not sent before the
        /// file is removed or the error is null again. It can be set from any thread.
        /// </summary>
        public string Error { get => error; set => Set(ref error, string.IsNullOrEmpty(value) ? null : value); }

        /// <summary>Gets whether the attachment has a content to read: one the user attached, or one of <see cref="FromFile"/> or <see cref="FromBytes"/>.</summary>
        public bool CanRead => open is not null;

        /// <summary>Opens the content of the attachment. The caller disposes the stream.</summary>
        /// <returns>The content.</returns>
        /// <exception cref="InvalidOperationException"><see cref="CanRead"/> is false.</exception>
        public Stream OpenRead() => open is { } f ? f() : throw new InvalidOperationException("The attachment has no content to read.");

        /// <summary>Creates an attachment for a file, with its name, size and path (<see cref="Source"/>).</summary>
        /// <param name="path">The path of the file.</param>
        /// <returns>The attachment.</returns>
        public static ChatBoxAttachmentPart FromFile(string path)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            var file = new FileInfo(path);
            return new ChatBoxAttachmentPart(file.Name, file.FullName) { length = file.Length, open = file.OpenRead };
        }

        /// <summary>Creates an attachment for data in memory.</summary>
        /// <param name="name">The name to show, with the extension of a file.</param>
        /// <param name="content">The content. It is not copied.</param>
        /// <returns>The attachment.</returns>
        public static ChatBoxAttachmentPart FromBytes(string name, byte[] content)
        {
            ArgumentNullException.ThrowIfNull(content);
            return new ChatBoxAttachmentPart(name) { length = content.Length, open = () => new MemoryStream(content, writable: false) };
        }

        internal bool IsReady => Error is null && (Progress ?? 1) >= 1;
    }

    /// <summary>Shows the parts of one type with a control of the application (see <see cref="ChatBoxPartTemplateCollection"/>).</summary>
    [System.Windows.Markup.ContentProperty(nameof(ContentTemplate))]
    public class ChatBoxPartTemplate
    {
        /// <summary>Initializes an empty template (XAML).</summary>
        public ChatBoxPartTemplate()
        {
        }

        /// <summary>Initializes a template that calls a function.</summary>
        /// <param name="type">The type of the part.</param>
        /// <param name="create">Returns the element for a part, or null to show nothing.</param>
        public ChatBoxPartTemplate(string type, Func<ChatBoxPart, UIElement> create)
        {
            Type = type;
            Create = create;
        }

        /// <summary>Initializes a template from a <see cref="DataTemplate"/>.</summary>
        /// <param name="type">The type of the part.</param>
        /// <param name="template">The template. Its data context is the <see cref="ChatBoxPart"/>.</param>
        public ChatBoxPartTemplate(string type, DataTemplate template)
        {
            Type = type;
            ContentTemplate = template;
        }

        /// <summary>Gets or sets the type of the part, compared without regard to case.</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>Gets or sets the template of the element. <see cref="Create"/> comes first when both are set.</summary>
        public DataTemplate ContentTemplate { get; set; }

        /// <summary>Gets or sets the function that returns the element of a part.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<ChatBoxPart, UIElement> Create { get; set; }
    }

    /// <summary>The controls of the application for the parts of messages, by the type of the part.</summary>
    /// <remarks>A template for the types <c>text</c> or <c>attachment</c> replaces what the control draws for them.</remarks>
    public class ChatBoxPartTemplateCollection : ObservableCollection<ChatBoxPartTemplate>
    {
        /// <summary>Gets or sets the function for parts of a type; null removes the template.</summary>
        /// <param name="type">The type, compared without regard to case.</param>
        /// <returns>The function, or null when there is none.</returns>
        public Func<ChatBoxPart, UIElement> this[string type]
        {
            get => Find(type)?.Create;
            set
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(type);
                Put(type, value is null ? null : new ChatBoxPartTemplate(type, value));
            }
        }

        /// <summary>Adds a <see cref="DataTemplate"/> for parts of a type, in place of the one there.</summary>
        /// <param name="type">The type, compared without regard to case.</param>
        /// <param name="template">The template. Its data context is the <see cref="ChatBoxPart"/>.</param>
        public void Add(string type, DataTemplate template)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(type);
            ArgumentNullException.ThrowIfNull(template);
            Put(type, new ChatBoxPartTemplate(type, template));
        }

        private void Put(string type, ChatBoxPartTemplate template)
        {
            ChatBoxPartTemplate old = Find(type);
            if (old is null)
            {
                if (template is not null)
                {
                    Add(template);
                }
            }
            else if (template is null)
            {
                Remove(old);
            }
            else
            {
                this[IndexOf(old)] = template;
            }
        }

        internal ChatBoxPartTemplate Find(string type) => this.FirstOrDefault(t => string.Equals(t.Type, type, StringComparison.OrdinalIgnoreCase));

        internal static UIElement Create(ChatBoxPartTemplate template, ChatBoxPart part) =>
            template.Create is { } create ? create(part)
                : template.ContentTemplate is { } content ? new ContentPresenter { Content = part, ContentTemplate = content }
                : null;
    }
}
