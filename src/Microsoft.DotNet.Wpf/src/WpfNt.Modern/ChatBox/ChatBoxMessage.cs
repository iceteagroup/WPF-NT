// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace System.Windows.Controls
{

    /// <summary>A message of a <see cref="ChatBox"/>: who wrote it, when, and its parts.</summary>
    /// <remarks>
    /// The properties and <see cref="AppendText"/> can be used from any thread while the message is shown: the control
    /// shows the changes at most once per frame. <see cref="Parts"/> is changed on the thread of the control.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    ChatBoxMessage message = chatBox.Messages.Add(sender);
    ///    await foreach (string text in source)
    ///        message.AppendText(text);
    /// ]]>
    /// </code>
    /// </example>
    [System.Windows.Markup.ContentProperty(nameof(Parts))]
    public class ChatBoxMessage : ChatBoxObject
    {
        private string id;
        private ChatBoxUser sender;
        private DateTime time = DateTime.Now;
        private ChatBoxMessageStatus status;
        private object tag;
        private readonly object textLock = new();
        private int version;

        /// <summary>Initializes an empty message, written now.</summary>
        public ChatBoxMessage()
        {
            Parts = new ObservableCollection<ChatBoxPart>();
            Parts.CollectionChanged += PartsChanged;
            CheckedTools = new ObservableCollection<string>();
            CheckedTools.CollectionChanged += (s, e) => OnPropertyChanged(nameof(CheckedTools));
        }

        /// <summary>Initializes a message, written now.</summary>
        /// <param name="sender">Who wrote it.</param>
        /// <param name="text">Its text, or null for none.</param>
        /// <param name="format">How the text is read.</param>
        public ChatBoxMessage(ChatBoxUser sender, string text = null, ChatBoxTextFormat format = ChatBoxTextFormat.Markdown)
            : this()
        {
            this.sender = sender;
            if (text is not null)
            {
                Parts.Add(new ChatBoxTextPart(text, format));
            }
        }

        /// <summary>Gets or sets a key of the application, or null.</summary>
        public string Id { get => id; set => Set(ref id, value); }

        /// <summary>Gets or sets who wrote the message.</summary>
        public ChatBoxUser Sender { get => sender; set => Set(ref sender, value); }

        /// <summary>Gets or sets when it was written, in local time.</summary>
        public DateTime Time { get => time; set => Set(ref time, value); }

        /// <summary>Gets or sets where the message is on its way.</summary>
        public ChatBoxMessageStatus Status { get => status; set => Set(ref status, value); }

        /// <summary>Gets or sets an object of the application. It is not saved.</summary>
        public object Tag { get => tag; set => Set(ref tag, value); }

        /// <summary>Gets the parts, from top to bottom.</summary>
        public ObservableCollection<ChatBoxPart> Parts { get; }

        /// <summary>Gets the names of the toggle tools that are on for this message (<see cref="ChatBoxToolPlacement.Message"/>).</summary>
        public ObservableCollection<string> CheckedTools { get; }

        /// <summary>
        /// Gets or sets the text of the message: that of its text parts. Setting it replaces them with one, in the format of
        /// the first.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Text
        {
            get
            {
                ChatBoxTextPart[] texts = Snapshot().OfType<ChatBoxTextPart>().ToArray();
                return texts.Length == 1 ? texts[0].Text : string.Join("\n\n", texts.Select(t => t.Text));
            }

            set
            {
                ChatBoxTextPart first = Parts.OfType<ChatBoxTextPart>().FirstOrDefault();
                if (first is null)
                {
                    Parts.Add(new ChatBoxTextPart(value ?? string.Empty));
                    return;
                }

                first.Text = value ?? string.Empty;
                foreach (ChatBoxTextPart other in Parts.OfType<ChatBoxTextPart>().Skip(1).ToArray())
                {
                    Parts.Remove(other);
                }
            }
        }

        /// <summary>
        /// Adds text at the end of the message: to its last part when that is text, otherwise in a new one. It can be called
        /// from any thread and as often as text arrives.
        /// </summary>
        /// <param name="text">The text to add.</param>
        public void AppendText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            ChatBoxTextPart part;
            lock (textLock)
            {
                part = Parts.LastOrDefault() as ChatBoxTextPart;
                if (part is null)
                {
                    Parts.Add(new ChatBoxTextPart(text));
                    return;
                }
            }

            part.AppendText(text);
        }

        /// <summary>Gets a value that changes with every change of the message.</summary>
        internal int Version => Volatile.Read(ref version);

        /// <summary>The parts now, also while another thread adds one.</summary>
        internal ChatBoxPart[] Snapshot()
        {
            lock (textLock)
            {
                return Parts.ToArray();
            }
        }

        private void PartsChanged(object source, NotifyCollectionChangedEventArgs e)
        {
            foreach (ChatBoxPart part in e.OldItems ?? Array.Empty<object>())
            {
                part.PropertyChanged -= PartChanged;
            }

            foreach (ChatBoxPart part in e.NewItems ?? Array.Empty<object>())
            {
                part.PropertyChanged += PartChanged;
            }

            OnPropertyChanged(nameof(Parts));
            OnPropertyChanged(nameof(Text));
        }

        private void PartChanged(object source, PropertyChangedEventArgs e) => OnPropertyChanged(e.PropertyName == nameof(Text) ? nameof(Text) : nameof(Parts));

        /// <inheritdoc/>
        protected override void OnPropertyChanged(string name)
        {
            Interlocked.Increment(ref version);
            base.OnPropertyChanged(name);
        }
    }

    /// <summary>The messages of a <see cref="ChatBox"/>, from the oldest to the newest. They can be saved as JSON.</summary>
    public class ChatBoxMessageCollection : ObservableCollection<ChatBoxMessage>
    {
        /// <summary>Adds an empty message, to be filled with <see cref="ChatBoxMessage.AppendText"/>.</summary>
        /// <param name="sender">Who writes it.</param>
        /// <returns>The message.</returns>
        public ChatBoxMessage Add(ChatBoxUser sender) => Add(sender, null);

        /// <summary>Adds a message.</summary>
        /// <param name="sender">Who wrote it.</param>
        /// <param name="text">Its text.</param>
        /// <param name="format">How the text is read.</param>
        /// <returns>The message.</returns>
        public ChatBoxMessage Add(ChatBoxUser sender, string text, ChatBoxTextFormat format = ChatBoxTextFormat.Markdown)
        {
            var message = new ChatBoxMessage(sender, text, format);
            Add(message);
            return message;
        }

        /// <summary>Adds older messages before the first one. The view stays where it is.</summary>
        /// <param name="messages">The messages, from the oldest to the newest.</param>
        public void InsertOlder(IEnumerable<ChatBoxMessage> messages)
        {
            ArgumentNullException.ThrowIfNull(messages);
            int index = 0;
            foreach (ChatBoxMessage message in messages.ToArray())
            {
                Insert(index++, message);
            }
        }

        /// <inheritdoc/>
        protected override void InsertItem(int index, ChatBoxMessage item)
        {
            ArgumentNullException.ThrowIfNull(item);
            base.InsertItem(index, item);
        }

        /// <inheritdoc/>
        protected override void SetItem(int index, ChatBoxMessage item)
        {
            ArgumentNullException.ThrowIfNull(item);
            base.SetItem(index, item);
        }

        /// <summary>
        /// Returns the messages as JSON: senders, times, status, texts, attachments and the data of the application's parts.
        /// Pictures and tags are not saved.
        /// </summary>
        /// <param name="options">How <see cref="ChatBoxPart.Data"/> is written, or null for the default options.</param>
        /// <returns>The JSON.</returns>
        [RequiresUnreferencedCode("Writes the data of parts as JSON by reflection, unless the options have a type resolver.")]
        [RequiresDynamicCode("Writes the data of parts as JSON by reflection, unless the options have a type resolver.")]
        public string ToJson(JsonSerializerOptions options = null)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = options?.WriteIndented == true }))
            {
                writer.WriteStartObject();
                writer.WriteStartArray("users");
                var users = new List<ChatBoxUser>();
                foreach (ChatBoxUser user in this.Select(m => m.Sender).Where(u => u is not null))
                {
                    if (users.Exists(u => u.Id == user.Id))
                    {
                        continue;
                    }

                    users.Add(user);
                    writer.WriteStartObject();
                    writer.WriteString("id", user.Id);
                    writer.WriteString("name", user.Name);
                    Write(writer, "image", user.ImageSource);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteStartArray("messages");
                foreach (ChatBoxMessage message in this)
                {
                    writer.WriteStartObject();
                    Write(writer, "id", message.Id);
                    Write(writer, "sender", message.Sender?.Id);
                    writer.WriteString("time", message.Time.ToString("O", CultureInfo.InvariantCulture));
                    if (message.Status != ChatBoxMessageStatus.None)
                    {
                        writer.WriteString("status", Name(message.Status.ToString()));
                    }

                    if (message.CheckedTools.Count > 0)
                    {
                        writer.WriteStartArray("checkedTools");
                        foreach (string tool in message.CheckedTools)
                        {
                            writer.WriteStringValue(tool);
                        }

                        writer.WriteEndArray();
                    }

                    writer.WriteStartArray("parts");
                    foreach (ChatBoxPart part in message.Snapshot())
                    {
                        writer.WriteStartObject();
                        writer.WriteString("type", part.Type);
                        if (part is ChatBoxTextPart text)
                        {
                            writer.WriteString("text", text.Text);
                            if (text.Format != ChatBoxTextFormat.Markdown)
                            {
                                writer.WriteString("format", Name(text.Format.ToString()));
                            }
                        }
                        else if (part is ChatBoxAttachmentPart attachment)
                        {
                            writer.WriteString("name", attachment.Name);
                            Write(writer, "source", attachment.Source);
                            if (attachment.Length is long length)
                            {
                                writer.WriteNumber("length", length);
                            }
                        }

                        if (part.Data is { } data)
                        {
                            writer.WritePropertyName("data");
                            JsonSerializer.Serialize(writer, data, data.GetType(), options);
                        }

                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>Replaces the messages with those saved by <see cref="ToJson"/>.</summary>
        /// <param name="json">The JSON.</param>
        /// <exception cref="JsonException">The text is not JSON, or not that of messages. The messages stay as they were.</exception>
        public void LoadJson(string json)
        {
            ArgumentNullException.ThrowIfNull(json);
            var messages = new List<ChatBoxMessage>();
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                var users = new Dictionary<string, ChatBoxUser>(StringComparer.Ordinal);
                if (document.RootElement.TryGetProperty("users", out JsonElement all))
                {
                    foreach (JsonElement user in all.EnumerateArray())
                    {
                        string id = Read(user, "id") ?? string.Empty;
                        users[id] = new ChatBoxUser(Read(user, "name"), id) { ImageSource = Read(user, "image") };
                    }
                }

                foreach (JsonElement item in document.RootElement.GetProperty("messages").EnumerateArray())
                {
                    var message = new ChatBoxMessage
                    {
                        Id = Read(item, "id"),
                        Sender = Read(item, "sender") is { } sender ? users.GetValueOrDefault(sender) ?? new ChatBoxUser(sender) : null,
                    };
                    if (Read(item, "time") is { } time)
                    {
                        message.Time = DateTime.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    }

                    if (Enum.TryParse(Read(item, "status"), ignoreCase: true, out ChatBoxMessageStatus status))
                    {
                        message.Status = status;
                    }

                    if (item.TryGetProperty("checkedTools", out JsonElement tools))
                    {
                        foreach (JsonElement tool in tools.EnumerateArray())
                        {
                            message.CheckedTools.Add(tool.GetString());
                        }
                    }

                    foreach (JsonElement part in item.GetProperty("parts").EnumerateArray())
                    {
                        message.Parts.Add(ReadPart(part));
                    }

                    messages.Add(message);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
            {
                throw new JsonException("The JSON is not that of chat messages.", e);
            }

            Clear();
            foreach (ChatBoxMessage message in messages)
            {
                Add(message);
            }
        }

        private static ChatBoxPart ReadPart(JsonElement item)
        {
            ChatBoxPart part;
            switch (Read(item, "type"))
            {
                case ChatBoxPart.TextType:
                    part = new ChatBoxTextPart(Read(item, "text"), Enum.TryParse(Read(item, "format"), ignoreCase: true, out ChatBoxTextFormat format) ? format : ChatBoxTextFormat.Markdown);
                    break;
                case ChatBoxPart.AttachmentType:
                    part = new ChatBoxAttachmentPart(Read(item, "name"), Read(item, "source"))
                    {
                        Length = item.TryGetProperty("length", out JsonElement length) ? length.GetInt64() : null,
                    };
                    break;
                case { } type:
                    part = new ChatBoxPart(type);
                    break;
                default:
                    throw new FormatException("A part has no type.");
            }

            if (item.TryGetProperty("data", out JsonElement data))
            {
                part.Data = data.Clone();
            }

            return part;
        }

        private static string Read(JsonElement item, string name) =>
            item.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

        private static void Write(Utf8JsonWriter writer, string name, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                writer.WriteString(name, value);
            }
        }

        private static string Name(string value) => char.ToLowerInvariant(value[0]) + value.Substring(1);
    }
}
