// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls
{

    /// <summary>
    /// Base of the views of one formatted text (<see cref="MarkdownView"/> and <see cref="HtmlView"/>). The view is as
    /// high as its text, and scrolls when it has less room.
    /// </summary>
    public abstract partial class MarkupView : MarkupControl
    {
        private readonly MarkupText _content;
        private MarkupLook _look;

        private protected MarkupView(bool html) => _content = new MarkupText(this, html ? MarkupTextFormat.Html : MarkupTextFormat.Markdown);

        static MarkupView()
        {
            PaddingProperty.OverrideMetadata(typeof(MarkupView), new FrameworkPropertyMetadata(ViewChanged));
        }

        /// <summary>Gets the text the view shows, without the markup.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string PlainText
        {
            get
            {
                EnsureLayout();
                return _content.Text;
            }
        }

        /// <summary>Selects a part of <see cref="PlainText"/>.</summary>
        /// <param name="start">The start.</param>
        /// <param name="length">The length.</param>
        public void Select(int start, int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            EnsureLayout();
            SelectIn(_content, start, length);
        }

        internal MarkupText Content => _content;

        private Point Origin => new(Padding.Left, Padding.Top);

        internal override IEnumerable<(MarkupText Text, Point Origin)> Texts
        {
            get { yield return (_content, Origin); }
        }

        internal void SetSource(string source)
        {
            if (_content.SetSource(source))
            {
                UpdateView();
            }
        }

        internal override double LayoutContent(double width)
        {
            _look = CreateLook();
            Thickness padding = Padding;
            _content.Layout(width - padding.Left - padding.Right, _look);
            AddTextParts(_content, Origin);
            return _content.Size.Height + padding.Top + padding.Bottom;
        }

        internal override void RenderContent(DrawingContext dc)
            => RenderText(dc, _content, Origin, new Rect(0, ScrollValue, RenderSize.Width, RenderSize.Height), LookForDrawing(), DeviceScale);
    }

    /// <summary>
    /// Shows Markdown: headings, lists, tables, quotes, links, images and code, in the colors of the theme.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text is CommonMark with the tables, task lists, strikethrough and bare links of GitHub. HTML in it is shown as
    /// text. It can arrive in parts: <see cref="AppendText"/>, or a <see cref="Text"/> that got longer, only reads and lays
    /// out what is new.
    /// </para>
    /// <para>
    /// The control loads and opens nothing: the application answers <see cref="MarkupControl.ImageLoading"/> and
    /// <see cref="MarkupControl.LinkClick"/>.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var view = new MarkdownView { Text = "Door 3 was **open** for 12 minutes. See the [log](https://example.com)." };
    ///    view.LinkClick += (sender, e) => OpenLog(e.Url);
    ///    view.BlockTemplates["chart"] = block => new ChartView { Series = Read(block.Text) };
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Text)), DefaultEvent(nameof(LinkClick))]
    [Description("Shows Markdown with selection, links, images and controls of the application.")]
    [System.Windows.Markup.ContentProperty(nameof(Text))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class MarkdownView : MarkupView
    {
        private readonly Text.StringBuilder _pending = new();

        /// <summary>Identifies the <see cref="Text"/> dependency property.</summary>
        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MarkdownView),
            new FrameworkPropertyMetadata(string.Empty, (d, e) => ((MarkdownView)d).SetSource((string)e.NewValue), (d, v) => v ?? string.Empty));

        /// <summary>Identifies the <see cref="ShowCopyButton"/> dependency property.</summary>
        public static readonly DependencyProperty ShowCopyButtonProperty = ViewProperty<MarkdownView>(nameof(ShowCopyButton), typeof(bool), true);

        static MarkdownView()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(MarkdownView), new FrameworkPropertyMetadata(typeof(MarkdownView)));
        }

        /// <summary>Initializes an empty view.</summary>
        public MarkdownView()
            : base(html: false)
        {
        }

        /// <summary>Gets or sets the Markdown text.</summary>
        [Category("Appearance"), DefaultValue(""), Description("The Markdown text.")]
        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

        /// <summary>Gets or sets whether code blocks have a button that copies them. The default is true.</summary>
        [Category("Appearance"), DefaultValue(true), Description("Whether code blocks have a button that copies them.")]
        public bool ShowCopyButton { get => (bool)GetValue(ShowCopyButtonProperty); set => SetValue(ShowCopyButtonProperty, value); }

        internal override bool HasCopyButtons => ShowCopyButton;

        /// <summary>
        /// Adds text at the end. It can be called from any thread and as often as text arrives: the view reads and draws it
        /// at most once per frame.
        /// </summary>
        /// <param name="text">The text to add.</param>
        public void AppendText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            bool first;
            lock (_pending)
            {
                first = _pending.Length == 0;
                _pending.Append(text);
            }

            if (Dispatcher.CheckAccess())
            {
                AppendPending();
            }
            else if (first)
            {
                Dispatcher.BeginInvoke(Threading.DispatcherPriority.Render, AppendPending);
            }
        }

        private void AppendPending()
        {
            string text;
            lock (_pending)
            {
                text = _pending.ToString();
                _pending.Clear();
            }

            if (text.Length > 0)
            {
                SetCurrentValue(TextProperty, Text + text);
            }
        }
    }

    /// <summary>
    /// Shows simple HTML with CSS: formatted text, tables, lists, images and links. It is for formatted content and is not
    /// a browser: there are no scripts, forms, floats, flexbox, grid or positioning.
    /// </summary>
    /// <remarks>
    /// Text without colors or a font of its own has those of the control and its theme; what the HTML sets stays. The control
    /// loads and opens nothing: the application answers <see cref="MarkupControl.ImageLoading"/> and
    /// <see cref="MarkupControl.LinkClick"/>.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var view = new HtmlView { Html = "<h2>Invoice 2041</h2><p style='color: gray'>Pavlova, Ltd.</p>" };
    ///    view.ImageLoading += (sender, e) => e.Image = Logo(e.Source);
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Html)), DefaultEvent(nameof(LinkClick))]
    [Description("Shows simple HTML with CSS, with selection, links and images.")]
    [System.Windows.Markup.ContentProperty(nameof(Html))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class HtmlView : MarkupView
    {
        /// <summary>Identifies the <see cref="Html"/> dependency property.</summary>
        public static readonly DependencyProperty HtmlProperty = DependencyProperty.Register(nameof(Html), typeof(string), typeof(HtmlView),
            new FrameworkPropertyMetadata(string.Empty, (d, e) => ((HtmlView)d).SetSource((string)e.NewValue), (d, v) => v ?? string.Empty));

        static HtmlView()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(HtmlView), new FrameworkPropertyMetadata(typeof(HtmlView)));
        }

        /// <summary>Initializes an empty view.</summary>
        public HtmlView()
            : base(html: true)
        {
        }

        /// <summary>Gets or sets the HTML: a page or a part of one, with its <c>style</c> elements.</summary>
        [Category("Appearance"), DefaultValue(""), Description("The HTML: a page or a part of one.")]
        public string Html { get => (string)GetValue(HtmlProperty); set => SetValue(HtmlProperty, value); }
    }
}
