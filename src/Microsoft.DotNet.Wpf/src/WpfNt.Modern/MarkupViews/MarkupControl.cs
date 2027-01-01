// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

extern alias sdm;

using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DR = System.Drawing;
using SD = sdm::System.Drawing;

namespace System.Windows.Controls
{

    /// <summary>
    /// Base of the controls that show formatted text (<see cref="MarkdownView"/>, <see cref="HtmlView"/> and the messages
    /// of a <see cref="ChatBox"/>): selection and copying, links, images, and controls of the application inside the text.
    /// System.Drawing.Managed reads, lays out and draws the text.
    /// </summary>
    [Category("Modern")]
    public abstract partial class MarkupControl : WorkflowControl
    {
        internal const double CopyButtonSize = 26;

        // Copy, as the other icons of the modern controls: two sheets.
        private static readonly Geometry s_copyIcon = Freeze(Geometry.Parse("M5.5,5.5 H13.5 V13.5 H5.5 Z M3.5,10.500 H2.5 V2.5 H10.5 V3.5"));

        private readonly Dictionary<string, SD.Image> _images = new(StringComparer.Ordinal);
        private MarkupText _selected;
        private MarkupText _dragText;
        private (int Start, int End) _dragWord;
        private Point _dragPoint;
        private DispatcherTimer _dragTimer;
        private MarkupLook _drawnLook;
        private (MarkupText Text, int Index)? _copied;
        private DispatcherTimer _copiedTimer;

        #region Dependency properties

        /// <summary>Identifies the <see cref="IsTextSelectionEnabled"/> dependency property.</summary>
        public static readonly DependencyProperty IsTextSelectionEnabledProperty = ViewProperty<MarkupControl>(nameof(IsTextSelectionEnabled), typeof(bool), true, (d, e) => ((MarkupControl)d).ClearSelection());

        /// <summary>Identifies the <see cref="StyleSheet"/> dependency property.</summary>
        public static readonly DependencyProperty StyleSheetProperty = ViewProperty<MarkupControl>(nameof(StyleSheet), typeof(string), null);

        /// <summary>Identifies the <see cref="CodeHighlighter"/> dependency property.</summary>
        public static readonly DependencyProperty CodeHighlighterProperty = ViewProperty<MarkupControl>(nameof(CodeHighlighter), typeof(Func<string, string, IEnumerable<MarkupHighlight>>), null);

        #endregion

        static MarkupControl()
        {
            CommandManager.RegisterClassCommandBinding(typeof(MarkupControl), new CommandBinding(ApplicationCommands.Copy,
                (s, e) => ((MarkupControl)s).Copy(),
                (s, e) =>
                {
                    e.CanExecute = ((MarkupControl)s).SelectedText.Length > 0;
                    e.Handled = true;
                }));
            CommandManager.RegisterClassCommandBinding(typeof(MarkupControl), new CommandBinding(ApplicationCommands.SelectAll,
                (s, e) => ((MarkupControl)s).SelectAll(),
                (s, e) =>
                {
                    e.CanExecute = ((MarkupControl)s).IsTextSelectionEnabled;
                    e.Handled = true;
                }));
        }

        private protected MarkupControl()
        {
            BlockTemplates = new MarkupTemplateCollection();
            BlockTemplates.CollectionChanged += (s, e) => ResetTexts();
            TagHandlers = new MarkupTagHandlerCollection();
            TagHandlers.Changed += ResetTexts;
        }

        // What the application shows inside the texts changed: they are made again.
        private void ResetTexts()
        {
            foreach ((MarkupText text, _) in Texts)
            {
                text.ResetHosted();
            }

            UpdateView();
        }

        #region Events

        /// <summary>Occurs when a link is clicked, or activated with Enter. The control does not open it.</summary>
        [Category("Action"), Description("Occurs when a link is clicked. The application decides what opens.")]
        public event EventHandler<MarkupLinkEventArgs> LinkClick;

        /// <summary>Occurs once for each image source of the text. The control loads nothing by itself.</summary>
        [Category("Behavior"), Description("Occurs when the text contains an image. The application supplies the ones it allows.")]
        public event EventHandler<MarkupImageEventArgs> ImageLoading;

        /// <summary>Occurs when the selection changes.</summary>
        [Category("Behavior"), Description("Occurs when the selected text changes.")]
        public event EventHandler SelectionChanged;

        /// <summary>Raises <see cref="LinkClick"/>.</summary>
        /// <param name="e">The link.</param>
        protected virtual void OnLinkClick(MarkupLinkEventArgs e) => LinkClick?.Invoke(this, e);

        /// <summary>Raises <see cref="ImageLoading"/>.</summary>
        /// <param name="e">The image.</param>
        protected virtual void OnImageLoading(MarkupImageEventArgs e) => ImageLoading?.Invoke(this, e);

        /// <summary>Raises <see cref="SelectionChanged"/>.</summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnSelectionChanged(EventArgs e) => SelectionChanged?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets the controls shown inside the text, by the name of the fenced Markdown block (<c>```name</c>) or the HTML
        /// <c>object</c> element they stand for.
        /// </summary>
        [Category("Appearance"), DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        [Description("Controls of the application shown inside the text, by the name of the block.")]
        public MarkupTemplateCollection BlockTemplates { get; }

        /// <summary>
        /// Gets the functions that show tags of the application, in HTML and inside Markdown, by the name of the tag.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        [Description("Functions that show tags of the application, by the name of the tag.")]
        public MarkupTagHandlerCollection TagHandlers { get; }

        /// <summary>
        /// Gets or sets the function that colors code, or null. It receives the language (<c>cs</c> for <c>```cs</c>) and the
        /// code of each code block, and returns the look of its parts, or null to leave the block as it is.
        /// </summary>
        /// <remarks>It is called again when the text or the theme changes, and for a block that is still growing.</remarks>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        [Description("The function that colors code blocks.")]
        public Func<string, string, IEnumerable<MarkupHighlight>> CodeHighlighter { get => (Func<string, string, IEnumerable<MarkupHighlight>>)GetValue(CodeHighlighterProperty); set => SetValue(CodeHighlighterProperty, value); }

        /// <summary>Gets or sets whether the user can select text. The default is true.</summary>
        [Category("Behavior"), DefaultValue(true), Description("Whether the user can select and copy text.")]
        public bool IsTextSelectionEnabled { get => (bool)GetValue(IsTextSelectionEnabledProperty); set => SetValue(IsTextSelectionEnabledProperty, value); }

        /// <summary>
        /// Gets or sets a CSS style sheet of the application, or null. It comes after the default styles and before those
        /// of an HTML text.
        /// </summary>
        /// <example><code>h1 { font-size: 2em } blockquote { font-style: italic }</code></example>
        [Category("Appearance"), DefaultValue(null), Description("CSS of the application for the text.")]
        public string StyleSheet { get => (string)GetValue(StyleSheetProperty); set => SetValue(StyleSheetProperty, value); }

        /// <summary>Gets the selected text, or an empty string.</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string SelectedText => _selected is { SelectionLength: > 0 } text ? text.GetText(text.SelectionStart, text.SelectionLength) : string.Empty;

        #endregion

        #region Methods

        /// <summary>Selects all the text (in a chat, the text of the message the selection is in, or of the last one).</summary>
        public void SelectAll()
        {
            if (!IsTextSelectionEnabled)
            {
                return;
            }

            EnsureLayout();
            if ((_selected ?? LastText()) is { } text)
            {
                SelectIn(text, 0, text.Length);
            }
        }

        private MarkupText LastText()
        {
            MarkupText last = null;
            foreach ((MarkupText text, _) in Texts)
            {
                last = text;
            }

            return last;
        }

        /// <summary>Removes the selection.</summary>
        public void ClearSelection()
        {
            if (_selected is { } text)
            {
                SelectIn(text, 0, 0);
            }
        }

        /// <summary>Copies the selected text to the clipboard. Does nothing without a selection.</summary>
        public void Copy()
        {
            if (SelectedText is { Length: > 0 } text)
            {
                CopyText(text);
            }
        }

        /// <summary>
        /// Shows an image that was not there when <see cref="ImageLoading"/> occurred, or replaces it. Call it on the
        /// thread of the control.
        /// </summary>
        /// <param name="source">The source, as the event gave it.</param>
        /// <param name="image">The image, or null to show the alternative text.</param>
        public void SetImage(string source, ImageSource image)
        {
            ArgumentNullException.ThrowIfNull(source);
            SD.Image converted = Convert(source, image);
            _images[source] = converted;
            foreach ((MarkupText text, _) in Texts)
            {
                text.SetImage(source, converted);
            }

            UpdateView();
        }

        #endregion

        #region Text

        /// <summary>The texts with their place in the content.</summary>
        internal abstract IEnumerable<(MarkupText Text, Point Origin)> Texts { get; }

        /// <summary>Whether code blocks have a button that copies them.</summary>
        internal virtual bool HasCopyButtons => true;

        /// <summary>The look of the texts now, from the theme and the properties.</summary>
        internal virtual MarkupLook CreateLook()
        {
            Color code = ThemeColor("Markdown.Code.Background", "#F3F4F8", "#363944");
            return new MarkupLook
            {
                Font = MarkupFonts.Get(this),
                MonospaceFamily = MarkupFonts.Monospace,
                ForeColor = Fade(TextColor),
                LinkColor = Fade(ThemeColor("Markdown.Link", "#4946EE", "#A5A8FF")),
                MutedColor = Fade(ThemeColor("Markdown.MutedText", "#5D6A85", "#A3AEC6")),
                CodeBackColor = code,
                TableHeaderColor = ThemeColor("Markdown.Table.Header", "#F3F4F8", "#363944"),
                BorderColor = ThemeColor("Markdown.Border", "#D7DCE8", "#4A5164"),
                AccentColor = Fade(ThemeColor("Markdown.Accent", "#4946EE", "#8B8EF9")),
                SelectionColor = ThemeColor("Markdown.Selection", "#C9CCFF", "#4A4E9C"),
                StyleSheet = StyleSheet,
                CodeHighlighter = CodeHighlighter,
                TagHandlers = TagHandlers,
                RightToLeft = FlowDirection == FlowDirection.RightToLeft,
                ObjectNames = BlockTemplates.Names,
            };
        }

        // A foreground set on the control (or its style) comes before the palette.
        private protected virtual Color TextColor =>
            DependencyPropertyHelper.GetValueSource(this, ForegroundProperty).BaseValueSource > BaseValueSource.Inherited && Foreground is SolidColorBrush brush
                ? brush.Color
                : ThemeColor("Markdown.Text", "#13213B", "#E5E9F2");

        private protected Color Fade(Color color) => WorkflowDraw.Fade(color, IsEnabled);

        internal SD.Image ResolveImage(string source)
        {
            if (!_images.TryGetValue(source, out SD.Image image))
            {
                _images[source] = null;
                var e = new MarkupImageEventArgs(source);
                OnImageLoading(e);

                // The handler can have called SetImage.
                image = _images[source] ?? Convert(source, e.Image);
                _images[source] = image;
            }

            return image;
        }

        private SD.Image Convert(string source, ImageSource image)
        {
            if (image is null)
            {
                return null;
            }

            if (image is not BitmapSource bitmap)
            {
                // A drawing (an SVG image): in the size it asks for.
                int w = (int)Math.Clamp(Math.Ceiling(image.Width), 1, 4096), h = (int)Math.Clamp(Math.Ceiling(image.Height), 1, 4096);
                var visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen())
                {
                    dc.DrawImage(image, new Rect(0, 0, w, h));
                }

                var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                target.Render(visual);
                bitmap = target;
            }
            else if (bitmap.IsDownloading)
            {
                bitmap.DownloadCompleted += (s, e) => SetImage(source, bitmap);
                return null;
            }

            if (bitmap.Format != PixelFormats.Pbgra32)
            {
                bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
            }

            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            var result = new SD.Bitmap(width, height, SD.Imaging.PixelFormat.Format32bppPArgb);
            SD.Imaging.BitmapData data = result.LockBits(new DR.Rectangle(0, 0, width, height), SD.Imaging.ImageLockMode.WriteOnly, SD.Imaging.PixelFormat.Format32bppPArgb);
            bitmap.CopyPixels(new Int32Rect(0, 0, width, height), data.Scan0, data.Stride * height, data.Stride);
            result.UnlockBits(data);
            return result;
        }

        /// <summary>A text got a new document: its selection is gone.</summary>
        internal void OnDocumentReplaced(MarkupText text)
        {
            if (ReferenceEquals(text, _selected))
            {
                _selected = null;
                Dispatcher.BeginInvoke(() => OnSelectionChanged(EventArgs.Empty));
            }

            if (ReferenceEquals(text, _dragText))
            {
                EndDrag();
            }
        }

        #endregion

        #region Parts

        private protected readonly record struct TextPart(MarkupText Text, string Kind, int Index, int Line);

        /// <summary>Adds the links and copy buttons of a text to the parts of the control.</summary>
        internal void AddTextParts(MarkupText text, Point origin)
        {
            for (int i = 0; i < text.Links.Count; i++)
            {
                MarkupText.LinkArea link = text.Links[i];
                for (int line = 0; line < link.Bounds.Count; line++)
                {
                    Rect bounds = link.Bounds[line];
                    bounds.Offset(origin.X, origin.Y);
                    AddPart(new TextPart(text, "link", i, line), bounds, () => OnLinkClick(new MarkupLinkEventArgs(link.Url, link.Title, link.Text)),
                        focusable: line == 0, toolTip: string.IsNullOrEmpty(link.Title) ? null : link.Title, radius: 3);
                }
            }

            if (HasCopyButtons)
            {
                for (int i = 0; i < text.CodeBlocks.Count; i++)
                {
                    int index = i;
                    MarkupText.CodeArea code = text.CodeBlocks[i];
                    Rect bounds = code.Button;
                    bounds.Offset(origin.X, origin.Y);
                    AddPart(new TextPart(text, "copy", i, 0), bounds, () =>
                    {
                        CopyText(code.Code);
                        ShowCopied(text, index);
                    }, toolTip: ControlText.Get("MarkupCopyCode", null), radius: 5);
                }
            }
        }

        private protected static void CopyText(string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Another program holds the clipboard.
            }
        }

        // The button shows a check mark for a moment.
        private void ShowCopied(MarkupText text, int index)
        {
            _copied = (text, index);
            _copiedTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, (s, e) =>
            {
                _copiedTimer.Stop();
                _copied = null;
                Repaint();
            }, Dispatcher);
            _copiedTimer.Stop();
            _copiedTimer.Start();
            Repaint();
        }

        /// <summary>Draws a text with its copy buttons and focus ring.</summary>
        internal void RenderText(DrawingContext dc, MarkupText text, Point origin, Rect visible, MarkupLook look, double scale)
        {
            text.Restyle(look);
            text.Render(dc, origin, visible, scale, look.BorderColor);
            if (FocusKey is TextPart { Kind: "link" } focused && ReferenceEquals(focused.Text, text) && IsFocused(focused) && focused.Index < text.Links.Count)
            {
                foreach (Rect line in text.Links[focused.Index].Bounds)
                {
                    WorkflowDraw.Stroke(dc, look.AccentColor, new Rect(line.X + origin.X - 2, line.Y + origin.Y, line.Width + 4, line.Height), 3, 1);
                }
            }

            if (!HasCopyButtons)
            {
                return;
            }

            for (int i = 0; i < text.CodeBlocks.Count; i++)
            {
                Rect button = text.CodeBlocks[i].Button;
                button.Offset(origin.X, origin.Y);
                if (!button.IntersectsWith(visible))
                {
                    continue;
                }

                var key = new TextPart(text, "copy", i, 0);
                WorkflowDraw.Fill(dc, IsHot(key) ? WorkflowDraw.Mix(look.CodeBackColor, look.MutedColor, IsPressed(key) ? 0.3 : 0.18) : look.CodeBackColor, button, 5);
                if (IsFocused(key))
                {
                    WorkflowDraw.Stroke(dc, look.AccentColor, button, 5, 1);
                }

                if (_copied is { } copied && ReferenceEquals(copied.Text, text) && copied.Index == i)
                {
                    WorkflowDraw.Check(dc, look.AccentColor, new Rect(button.X + 7, button.Y + 8, 12, 10), 1.6);
                }
                else
                {
                    DrawIcon(dc, s_copyIcon, look.MutedColor, new Rect(button.X + 5, button.Y + 5, 16, 16), 16);
                }
            }
        }

        private protected static Geometry Freeze(Geometry geometry)
        {
            geometry.Freeze();
            return geometry;
        }

        /// <summary>Draws an outline icon of a square grid of <paramref name="grid"/> units.</summary>
        private protected static void DrawIcon(DrawingContext dc, Geometry icon, Color color, Rect bounds, double grid)
        {
            dc.PushTransform(new MatrixTransform(bounds.Width / grid, 0, 0, bounds.Height / grid, bounds.X, bounds.Y));
            dc.DrawGeometry(null, ModernDraw.Pen(WorkflowDraw.B(color), 1.2 * grid / 16, PenLineCap.Round), icon);
            dc.Pop();
        }

        /// <summary>The look for drawing: the theme can have changed without a layout pass.</summary>
        internal MarkupLook LookForDrawing()
        {
            MarkupLook look = CreateLook();
            return look == _drawnLook ? _drawnLook : _drawnLook = look;
        }

        #endregion

        #region Selection

        /// <summary>The text at a point of the content (<paramref name="nearest"/>: or the nearest one above or below).</summary>
        private (MarkupText Text, Point Origin)? TextAt(Point content, bool nearest)
        {
            (MarkupText, Point)? best = null;
            double distance = double.PositiveInfinity;
            foreach ((MarkupText text, Point origin) in Texts)
            {
                var bounds = new Rect(origin, text.Size);
                if (bounds.Contains(content))
                {
                    return (text, origin);
                }

                double away = Math.Max(0, Math.Max(bounds.Top - content.Y, content.Y - bounds.Bottom));
                if (nearest && away < distance)
                {
                    distance = away;
                    best = (text, origin);
                }
            }

            return best;
        }

        private Point ToContent(Point point) => new(point.X, point.Y + ScrollValue);

        internal void SelectIn(MarkupText text, int start, int length)
        {
            if (_selected is not null && !ReferenceEquals(_selected, text))
            {
                _selected.Select(0, 0);
            }

            int oldStart = text.SelectionStart, oldLength = text.SelectionLength;
            text.Select(start, length);
            bool changed = !ReferenceEquals(_selected, text) || oldStart != text.SelectionStart || oldLength != text.SelectionLength;
            _selected = text;
            if (changed)
            {
                Repaint();
                OnSelectionChanged(EventArgs.Empty);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>The text with the selection (or the caret of the keyboard selection), or null.</summary>
        internal MarkupText SelectionText => _selected;

        /// <summary>Whether a press on this part of the content can start a selection.</summary>
        internal virtual bool SelectsNearestText => true;

        internal override bool OnContentMouseDown(Point point, MouseButtonEventArgs e)
        {
            if (Focusable)
            {
                Focus();
            }

            if (!IsTextSelectionEnabled || !IsEnabled || TextAt(ToContent(point), SelectsNearestText) is not { } hit)
            {
                ClearSelection();
                return Focusable;
            }

            int position = hit.Text.PositionAt(ToContent(point) - (Vector)hit.Origin);
            if (e.ClickCount == 1 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0 && ReferenceEquals(hit.Text, _selected))
            {
                // Shift and a click: from where the selection began.
                _dragWord = (_anchor, _anchor);
            }
            else if (e.ClickCount == 2)
            {
                (int start, int length) = hit.Text.WordAt(position);
                _dragWord = (start, start + length);
            }
            else if (e.ClickCount >= 3)
            {
                _dragWord = ParagraphAt(hit.Text.CaretText, position);
            }
            else
            {
                _dragWord = (position, position);
            }

            _dragText = hit.Text;
            _dragByWord = e.ClickCount == 2;
            _dragPoint = point;
            CaptureMouse();
            ExtendDrag(point);
            return true;
        }

        private bool _dragByWord;
        private int _anchor;
        private int _caret;

        private static (int Start, int End) ParagraphAt(string text, int position)
        {
            position = Math.Min(position, text.Length);
            int start = position == 0 ? 0 : text.LastIndexOf('\n', position - 1) + 1;
            int end = text.IndexOf('\n', position);
            return (start, end < 0 ? text.Length : end);
        }

        private void ExtendDrag(Point point)
        {
            Point? origin = null;
            foreach ((MarkupText text, Point at) in Texts)
            {
                if (ReferenceEquals(text, _dragText))
                {
                    origin = at;
                    break;
                }
            }

            if (origin is not { } o)
            {
                EndDrag();
                return;
            }

            int position = _dragText.PositionAt(ToContent(point) - (Vector)o);
            int start = position, end = position;
            if (_dragByWord)
            {
                (int word, int length) = _dragText.WordAt(position);
                (start, end) = (word, word + length);
            }

            (_anchor, _caret) = position < _dragWord.Start ? (_dragWord.End, Math.Min(start, position)) : (_dragWord.Start, Math.Max(_dragWord.End, end));
            SelectIn(_dragText, Math.Min(_anchor, _caret), Math.Abs(_caret - _anchor));
        }

        private void EndDrag()
        {
            _dragText = null;
            _dragTimer?.Stop();
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
        }

        /// <inheritdoc/>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point point = e.GetPosition(this);
            if (_dragText is not null)
            {
                _dragPoint = point;
                ExtendDrag(point);

                // Beyond the edge the content scrolls until the pointer is back.
                Rect view = ContentViewport(RenderSize);
                if (_dragText is not null && MaxScroll > 0 && (point.Y < view.Top || point.Y > view.Bottom))
                {
                    if (_dragTimer is null)
                    {
                        _dragTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(40) };
                        _dragTimer.Tick += (s, a) => ScrollDrag();
                    }

                    _dragTimer.Start();
                }
                else
                {
                    _dragTimer?.Stop();
                }

                e.Handled = true;
                return;
            }

            base.OnMouseMove(e);
            if (HotPart is null && !e.Handled)
            {
                Cursor = IsTextSelectionEnabled && IsEnabled && TextAt(ToContent(point), false) is not null && ContentViewport(RenderSize).Contains(point) ? Cursors.IBeam : null;
            }
        }

        private void ScrollDrag()
        {
            Rect view = ContentViewport(RenderSize);
            double beyond = _dragPoint.Y < view.Top ? _dragPoint.Y - view.Top : Math.Max(0, _dragPoint.Y - view.Bottom);
            if (_dragText is null || beyond == 0)
            {
                _dragTimer.Stop();
                return;
            }

            SetScroll(ScrollValue + Math.Clamp(beyond, -60, 60));
            ExtendDrag(_dragPoint);
        }

        /// <inheritdoc/>
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (_dragText is not null)
            {
                EndDrag();
                e.Handled = true;
                return;
            }

            base.OnMouseLeftButtonUp(e);
        }

        /// <inheritdoc/>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _dragText = null;
            _dragTimer?.Stop();
        }

        internal override bool OnPartsKeyDown(Key key, ModifierKeys modifiers)
        {
            bool shift = (modifiers & ModifierKeys.Shift) != 0;
            if (shift && (modifiers & ModifierKeys.Alt) == 0 && _selected is { } text && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
            {
                MoveCaret(_selected, key, (modifiers & ModifierKeys.Control) != 0);
                return true;
            }

            if (key == Key.Escape && SelectedText.Length > 0)
            {
                ClearSelection();
                return true;
            }

            if (modifiers == ModifierKeys.None && ScrollBy(key) is double scroll)
            {
                double before = ScrollValue;
                SetScroll(scroll);
                return ScrollValue != before;
            }

            // Tab goes through the links and buttons; the arrows scroll.
            return base.OnPartsKeyDown(key, modifiers);
        }

        private double? ScrollBy(Key key) => MaxScroll <= 0 ? null : key switch
        {
            Key.Up => ScrollValue - 40,
            Key.Down => ScrollValue + 40,
            Key.PageUp => ScrollValue - (Viewport * 0.9),
            Key.PageDown => ScrollValue + (Viewport * 0.9),
            Key.Home => 0,
            Key.End => MaxScroll,
            _ => null,
        };

        private void MoveCaret(MarkupText text, Key key, bool control)
        {
            // A selection made by code has no caret yet: its end.
            int start = text.SelectionStart, end = start + text.SelectionLength;
            if (Math.Min(_anchor, _caret) != start || Math.Max(_anchor, _caret) != end)
            {
                (_anchor, _caret) = (start, end);
            }

            string content = text.CaretText;
            switch (key)
            {
                case Key.Left or Key.Right when control:
                    _caret = key == Key.Right ? NextWord(content, _caret) : PreviousWord(content, _caret);
                    break;
                case Key.Left:
                    _caret = Previous(content, _caret);
                    break;
                case Key.Right:
                    _caret = Next(content, _caret);
                    break;
                case Key.Home:
                    _caret = control ? 0 : LineEdge(text, false);
                    break;
                case Key.End:
                    _caret = control ? content.Length : LineEdge(text, true);
                    break;
                default:
                    if (CaretBounds(text) is { IsEmpty: false } line)
                    {
                        int moved = text.PositionAt(new Point(line.X, key == Key.Up ? line.Top - (line.Height / 2) : line.Bottom + (line.Height / 2)));
                        _caret = moved == _caret ? (key == Key.Up ? 0 : content.Length) : moved;
                    }

                    break;
            }

            SelectIn(text, Math.Min(_anchor, _caret), Math.Abs(_caret - _anchor));
            foreach ((MarkupText other, Point origin) in Texts)
            {
                if (ReferenceEquals(other, text) && CaretBounds(text) is { IsEmpty: false } caret)
                {
                    caret.Offset(origin.X, origin.Y);
                    EnsureVisible(caret);
                }
            }
        }

        private Rect CaretBounds(MarkupText text)
        {
            if (text.Length == 0)
            {
                return Rect.Empty;
            }

            bool last = _caret >= text.Length || text.CaretText[_caret] == '\n';
            Rect bounds = text.BoundsOf(last ? Math.Max(0, _caret - 1) : _caret, 1).FirstOrDefault(Rect.Empty);
            return bounds.IsEmpty ? bounds : new Rect(last ? bounds.Right : bounds.X, bounds.Y, 1, bounds.Height);
        }

        private int LineEdge(MarkupText text, bool end) => CaretBounds(text) is { IsEmpty: false } line
            ? text.PositionAt(new Point(end ? text.Size.Width + 1 : -1, line.Top + (line.Height / 2)))
            : _caret;

        private static int Next(string text, int position) =>
            position >= text.Length ? text.Length : position + Globalization.StringInfo.GetNextTextElementLength(text, position);

        private static int Previous(string text, int position)
        {
            // From a little before: a text element is rarely longer than this.
            int from = Math.Max(0, position - 32), at = from;
            while (at < position)
            {
                from = at;
                at += Math.Max(1, Globalization.StringInfo.GetNextTextElementLength(text, at));
            }

            return position <= 0 ? 0 : from;
        }

        private static int NextWord(string text, int position)
        {
            while (position < text.Length && !char.IsWhiteSpace(text[position]))
            {
                position++;
            }

            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }

            return position;
        }

        private static int PreviousWord(string text, int position)
        {
            while (position > 0 && char.IsWhiteSpace(text[position - 1]))
            {
                position--;
            }

            while (position > 0 && !char.IsWhiteSpace(text[position - 1]))
            {
                position--;
            }

            return position;
        }

        /// <summary>Copy and Select all, when the application has no menu of its own. A press on a word selects it first.</summary>
        protected override void OnContextMenuOpening(ContextMenuEventArgs e)
        {
            base.OnContextMenuOpening(e);
            if (e.Handled || ContextMenu is not null || !IsTextSelectionEnabled || !IsEnabled || !ReferenceEquals(e.OriginalSource, this))
            {
                return;
            }

            bool pointer = e.CursorLeft >= 0 && e.CursorTop >= 0;
            Point content = ToContent(new Point(e.CursorLeft, e.CursorTop));
            (MarkupText Text, Point Origin)? hit = pointer ? TextAt(content, false) : null;
            if (pointer && hit is null)
            {
                return;
            }

            if (hit is { } at)
            {
                int position = at.Text.PositionAt(content - (Vector)at.Origin);
                bool inside = ReferenceEquals(at.Text, _selected) && position >= at.Text.SelectionStart && position <= at.Text.SelectionStart + at.Text.SelectionLength && at.Text.SelectionLength > 0;
                if (!inside)
                {
                    (int start, int length) = at.Text.WordAt(position);
                    (_anchor, _caret) = (start, start + length);
                    SelectIn(at.Text, start, length);
                }
            }

            var menu = new ContextMenu { PlacementTarget = this };
            menu.Items.Add(new MenuItem { Command = ApplicationCommands.Copy, CommandTarget = this });
            menu.Items.Add(new MenuItem { Command = ApplicationCommands.SelectAll, CommandTarget = this });
            menu.Placement = pointer ? Primitives.PlacementMode.MousePoint : Primitives.PlacementMode.Center;
            menu.IsOpen = true;
            e.Handled = true;
        }

        #endregion

        #region Layout

        internal override Size HostedMeasureSize(UIElement element, double contentWidth)
        {
            foreach ((MarkupText text, _) in Texts)
            {
                if (text.WidthOf(element) is double width)
                {
                    return new Size(width, double.PositiveInfinity);
                }
            }

            return new Size(Math.Max(1, contentWidth), double.PositiveInfinity);
        }

        internal override void ArrangeHostedElements()
        {
            foreach ((MarkupText text, Point origin) in Texts)
            {
                text.ArrangeHosted(origin);
            }
        }

        /// <inheritdoc/>
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        private protected double DeviceScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

        #endregion
    }
}
