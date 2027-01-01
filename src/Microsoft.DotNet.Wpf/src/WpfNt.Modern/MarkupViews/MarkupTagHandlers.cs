// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

extern alias sdm;

using System.Collections;
using System.Windows.Controls.Modern;
using System.Windows.Media;
using DR = System.Drawing;
using SD = sdm::System.Drawing;

namespace System.Windows.Controls
{

    /// <summary>The look of a part of a code block, as <see cref="MarkupControl.CodeHighlighter"/> returns it.</summary>
    public readonly struct MarkupHighlight
    {
        /// <summary>Initializes the look of a part.</summary>
        /// <param name="start">Where the part starts in the code.</param>
        /// <param name="length">Its length.</param>
        /// <param name="foreground">The color of the text, or null for that of the code.</param>
        public MarkupHighlight(int start, int length, Color? foreground = null)
        {
            Start = start;
            Length = length;
            Foreground = foreground;
        }

        /// <summary>Gets where the part starts in the code.</summary>
        public int Start { get; }

        /// <summary>Gets the length of the part.</summary>
        public int Length { get; }

        /// <summary>Gets the color of the text, or null for that of the code.</summary>
        public Color? Foreground { get; init; }

        /// <summary>Gets the color behind the text, or null for none.</summary>
        public Color? Background { get; init; }

        /// <summary>Gets whether the text is bold.</summary>
        public bool IsBold { get; init; }

        /// <summary>Gets whether the text is italic.</summary>
        public bool IsItalic { get; init; }

        /// <summary>Gets whether the text is underlined.</summary>
        public bool IsUnderlined { get; init; }

        internal SD.Markup.MarkupHighlight ToSdm() => new(Start, Length, ToSdm(Foreground),
            (IsBold ? SD.FontStyle.Bold : 0) | (IsItalic ? SD.FontStyle.Italic : 0) | (IsUnderlined ? SD.FontStyle.Underline : 0), ToSdm(Background));

        private static DR.Color ToSdm(Color? color) => color is { } value ? MarkupLook.ToSdm(value) : DR.Color.Empty;
    }

    /// <summary>A tag of a formatted text that a function of <see cref="MarkupControl.TagHandlers"/> shows.</summary>
    public sealed class MarkupTag
    {
        internal MarkupTag(string name, IReadOnlyDictionary<string, string> attributes, string text)
        {
            Name = name;
            Attributes = attributes;
            Text = text;
        }

        /// <summary>Gets the name, in lowercase.</summary>
        public string Name { get; }

        /// <summary>Gets the attributes, whose names are compared without regard to case. One without a value has an empty string.</summary>
        public IReadOnlyDictionary<string, string> Attributes { get; }

        /// <summary>Gets the text between the tags, without the markup in it.</summary>
        public string Text { get; }
    }

    /// <summary>What a formatted text shows for a <see cref="MarkupTag"/>: text, or a control of the application.</summary>
    public sealed class MarkupTagContent
    {
        private readonly SD.Markup.MarkupTagContent _content;

        private MarkupTagContent(SD.Markup.MarkupTagContent content) => _content = content;

        /// <summary>Keeps what is between the tags, with its formatting, in a style.</summary>
        /// <param name="style">CSS declarations, such as <c>color: teal; font-weight: bold</c>, or null.</param>
        /// <returns>The content.</returns>
        public static MarkupTagContent FromContent(string style = null) => new(SD.Markup.MarkupTagContent.FromContent(style));

        /// <summary>Shows a text, which is not markup, instead of what is between the tags.</summary>
        /// <param name="text">The text.</param>
        /// <param name="style">CSS declarations, such as <c>color: teal; font-weight: bold</c>, or null.</param>
        /// <returns>The content.</returns>
        public static MarkupTagContent FromText(string text, string style = null) => new(SD.Markup.MarkupTagContent.FromText(text, style));

        /// <summary>Shows HTML instead of what is between the tags. Its tags are not given to the functions.</summary>
        /// <param name="html">The HTML. Text and attributes of the document that go in it must be encoded.</param>
        /// <returns>The content.</returns>
        public static MarkupTagContent FromHtml(string html) => new(SD.Markup.MarkupTagContent.FromHtml(html));

        /// <summary>
        /// Shows the control that the template of <see cref="MarkupControl.BlockTemplates"/> with the name of the tag makes.
        /// </summary>
        /// <param name="data">The <see cref="MarkupBlock.Data"/> of the block the template gets, such as the attributes of the tag.</param>
        /// <param name="isBlock">Whether the control is between the lines instead of in one.</param>
        /// <returns>The content.</returns>
        public static MarkupTagContent FromObject(object data = null, bool isBlock = false) => new(SD.Markup.MarkupTagContent.FromObject(DR.SizeF.Empty, data, isBlock));

        internal SD.Markup.MarkupTagContent ToSdm() => _content;
    }

    /// <summary>
    /// The functions of the application that show tags of a formatted text, by the name of the tag, such as <c>mention</c> for
    /// <c>&lt;mention id="5"&gt;Ann&lt;/mention&gt;</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    markdownView.TagHandlers["mention"] = tag => MarkupTagContent.FromText("@" + tag.Text, "color: teal");
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// A function returns what the text shows for the tag, or null to leave the tag as it is without one. In Markdown a tag
    /// begins and ends in one paragraph, heading or table cell, and the tags without a function are text. The attributes and
    /// the text come from the document: an application that did not write it must check them.
    /// </remarks>
    public sealed class MarkupTagHandlerCollection : IEnumerable<KeyValuePair<string, Func<MarkupTag, MarkupTagContent>>>
    {
        private readonly Dictionary<string, Func<MarkupTag, MarkupTagContent>> _handlers = new(StringComparer.OrdinalIgnoreCase);

        internal MarkupTagHandlerCollection()
        {
        }

        internal event Action Changed;

        /// <summary>Gets the number of functions.</summary>
        public int Count => _handlers.Count;

        /// <summary>Gets or sets the function for tags named <paramref name="name"/>; null removes it.</summary>
        /// <param name="name">The name, compared without regard to case.</param>
        /// <returns>The function, or null when there is none.</returns>
        public Func<MarkupTag, MarkupTagContent> this[string name]
        {
            get => _handlers.GetValueOrDefault(name);
            set
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                if (value is null)
                {
                    if (!_handlers.Remove(name))
                    {
                        return;
                    }
                }
                else
                {
                    _handlers[name] = value;
                }

                Changed?.Invoke();
            }
        }

        /// <summary>Removes all the functions.</summary>
        public void Clear()
        {
            if (_handlers.Count > 0)
            {
                _handlers.Clear();
                Changed?.Invoke();
            }
        }

        /// <inheritdoc/>
        public IEnumerator<KeyValuePair<string, Func<MarkupTag, MarkupTagContent>>> GetEnumerator() => _handlers.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
