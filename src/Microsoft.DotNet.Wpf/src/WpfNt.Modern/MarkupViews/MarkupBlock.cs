// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// A block of a formatted text that a control of the application shows: a fenced Markdown block (<c>```name</c>) or
    /// an HTML <c>object</c> element whose name is in <see cref="MarkupControl.BlockTemplates"/>, or a tag whose function
    /// in <see cref="MarkupControl.TagHandlers"/> returned an object.
    /// </summary>
    /// <remarks>
    /// It is the argument of a template function and the data context of a <see cref="DataTemplate"/>. The template is
    /// used once the block is complete; when its text changes later, the block raises <see cref="PropertyChanged"/>.
    /// </remarks>
    public sealed class MarkupBlock : INotifyPropertyChanged
    {
        internal MarkupBlock(string name) => Name = name;

        /// <summary>Gets the name of the block.</summary>
        public string Name { get; }

        /// <summary>Gets what follows the name on the first line of the fenced block, or the title of the HTML element.</summary>
        public string Info { get; private set; } = string.Empty;

        /// <summary>Gets the text of the block.</summary>
        public string Text { get; private set; } = string.Empty;

        /// <summary>
        /// Gets the data a function of <see cref="MarkupControl.TagHandlers"/> gave for a tag, or null.
        /// </summary>
        public object Data { get; internal init; }

        /// <summary>Occurs when <see cref="Info"/> or <see cref="Text"/> changes.</summary>
        public event PropertyChangedEventHandler PropertyChanged;

        internal void Update(string info, string text)
        {
            if (Info != info)
            {
                Info = info;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Info)));
            }

            if (Text != text)
            {
                Text = text;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            }
        }
    }

    /// <summary>
    /// Shows the blocks of one name with a control of the application (see <see cref="MarkupTemplateCollection"/>).
    /// </summary>
    [System.Windows.Markup.ContentProperty(nameof(ContentTemplate))]
    public class MarkupTemplate
    {
        /// <summary>Initializes an empty template (XAML).</summary>
        public MarkupTemplate()
        {
        }

        /// <summary>Initializes a template that calls a function.</summary>
        /// <param name="name">The name of the block.</param>
        /// <param name="create">Returns the element for a block, or null to show nothing.</param>
        public MarkupTemplate(string name, Func<MarkupBlock, UIElement> create)
        {
            Name = name;
            Create = create;
        }

        /// <summary>Initializes a template from a <see cref="DataTemplate"/>.</summary>
        /// <param name="name">The name of the block.</param>
        /// <param name="template">The template. Its data context is the <see cref="MarkupBlock"/>.</param>
        public MarkupTemplate(string name, DataTemplate template)
        {
            Name = name;
            ContentTemplate = template;
        }

        /// <summary>Gets or sets the name of the block, compared without regard to case.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the template of the element. <see cref="Create"/> comes first when both are set.</summary>
        public DataTemplate ContentTemplate { get; set; }

        /// <summary>Gets or sets the function that returns the element of a block.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<MarkupBlock, UIElement> Create { get; set; }
    }

    /// <summary>
    /// The controls of the application inside a formatted text, by the name of the block they are shown for.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    markdownView.BlockTemplates["chart"] = block => new ChartView { Series = Sales(block.Text) };
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>Fenced blocks with another name stay code blocks.</remarks>
    public class MarkupTemplateCollection : ObservableCollection<MarkupTemplate>
    {
        /// <summary>Gets or sets the function for blocks named <paramref name="name"/>; null removes the template.</summary>
        /// <param name="name">The name, compared without regard to case.</param>
        /// <returns>The function, or null when there is none.</returns>
        public Func<MarkupBlock, UIElement> this[string name]
        {
            get => Find(name)?.Create;
            set
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                Put(name, value is null ? null : new MarkupTemplate(name, value));
            }
        }

        /// <summary>Adds a <see cref="DataTemplate"/> for blocks named <paramref name="name"/>, in place of the one there.</summary>
        /// <param name="name">The name, compared without regard to case.</param>
        /// <param name="template">The template. Its data context is the <see cref="MarkupBlock"/>.</param>
        public void Add(string name, DataTemplate template)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(template);
            Put(name, new MarkupTemplate(name, template));
        }

        private void Put(string name, MarkupTemplate template)
        {
            MarkupTemplate old = Find(name);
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

        private MarkupTemplate Find(string name) => this.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The names, one per line and in a fixed order.</summary>
        internal string Names => string.Join('\n', this.Select(t => t.Name?.ToLowerInvariant()).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Order(StringComparer.Ordinal));

        /// <summary>The element of a block, or null.</summary>
        internal UIElement Create(MarkupBlock block)
        {
            MarkupTemplate template = Find(block.Name);
            return template?.Create is { } create ? create(block)
                : template?.ContentTemplate is { } content ? new ContentPresenter { Content = block, ContentTemplate = content }
                : null;
        }
    }
}
