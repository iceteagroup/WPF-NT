// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls
{

    /// <summary>
    /// The messages of a <see cref="ChatBox"/>: a list of rows of different heights that draws itself, follows new text
    /// at its end, and keeps its place when messages are added above.
    /// </summary>
    internal sealed partial class ChatBoxMessageList : MarkupControl
    {
        private const double Margin16 = 16;
        private const double MaxColumn = 760;
        private const double AvatarSize = 32;
        private const double AvatarGap = 10;
        private const double MessageGap = 22;
        private const double PartGap = 8;
        private const double ToolSize = 28;

        private readonly ChatBox _chat;
        private readonly List<Row> _rows = new();
        private readonly Dictionary<ChatBoxMessage, Row> _rowOf = new(ReferenceEqualityComparer.Instance);
        private MarkupLook _look;
        private MarkupLook _ownLook;
        private int _updateQueued;
        private bool _follow = true;
        private bool _atTop = true;
        private bool _positioned;
        private (Row Row, double Offset) _anchor;
        private double _column;
        private double _left;
        private int _toolsVersion;
        private double _typingTop;
        private string _typingText;

        internal ChatBoxMessageList(ChatBox chat)
        {
            _chat = chat;
            Focusable = true;
            FocusVisualStyle = null;
        }

        // A message with what is drawn for it. The coordinates are relative to its top.
        private sealed class Row
        {
            internal ChatBoxMessage Message { get; init; }

            internal List<PartRow> Parts { get; } = new();

            internal int Index { get; set; }

            internal double Top { get; set; }

            internal double Height { get; set; }

            internal bool IsOwn { get; set; }

            internal object LayoutKey { get; set; }

            internal string Day { get; set; }

            internal double DayTop { get; set; }

            internal Rect Avatar { get; set; }

            internal Rect Name { get; set; }

            internal Rect Time { get; set; }

            internal string TimeText { get; set; }

            internal double ToolsTop { get; set; }

            internal List<(ChatBoxTool Tool, Rect Bounds)> Tools { get; } = new();

            internal Rect Bounds => new(0, Top, double.MaxValue, Height);
        }

        private sealed class PartRow
        {
            internal ChatBoxPart Part { get; init; }

            internal MarkupText Text { get; set; }

            internal UIElement Element { get; set; }

            internal ChatBoxPartTemplate Template { get; set; }

            internal Rect Bounds { get; set; }

            internal Rect Bubble { get; set; } = Rect.Empty;

            internal string Label { get; set; }
        }

        internal readonly record struct RowPart(ChatBoxMessage Message, string Kind, object Item);

        // -----------------------------------------------------------------------------------------------------
        // Messages
        // -----------------------------------------------------------------------------------------------------

        internal void Attach(ChatBoxMessageCollection old, ChatBoxMessageCollection messages)
        {
            if (old is not null)
            {
                old.CollectionChanged -= MessagesChanged;
            }

            if (messages is not null)
            {
                messages.CollectionChanged += MessagesChanged;
            }

            _follow = true;
            _positioned = false;
            Sync();
        }

        private void MessagesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            Sync();
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewStartingIndex + e.NewItems.Count == _chat.Messages.Count)
            {
                var message = (ChatBoxMessage)e.NewItems[^1];
                if (IsOwn(message))
                {
                    // What the user sends is always shown.
                    _follow = true;
                }

                Announce(message);
            }
        }

        private void Sync()
        {
            var kept = new HashSet<ChatBoxMessage>(ReferenceEqualityComparer.Instance);
            var previous = new Dictionary<ChatBoxMessage, Row>(_rowOf, ReferenceEqualityComparer.Instance);
            _rows.Clear();
            _rowOf.Clear();
            foreach (ChatBoxMessage message in _chat.Messages)
            {
                if (!kept.Add(message))
                {
                    // The same message twice is shown once.
                    continue;
                }

                if (!previous.Remove(message, out Row row))
                {
                    row = new Row { Message = message };
                    message.PropertyChanged += MessageChanged;
                }

                row.Index = _rows.Count;
                _rows.Add(row);
                _rowOf[message] = row;
            }

            foreach (Row row in previous.Values)
            {
                row.Message.PropertyChanged -= MessageChanged;
                foreach (PartRow part in row.Parts)
                {
                    Release(part);
                }
            }

            _atTop = false;
            UpdateView();
        }

        // On any thread: the changes of a burst are shown together.
        private void MessageChanged(object sender, PropertyChangedEventArgs e) => QueueUpdate();

        internal void QueueUpdate()
        {
            if (Dispatcher.CheckAccess())
            {
                UpdateView();
            }
            else if (Interlocked.Exchange(ref _updateQueued, 1) == 0)
            {
                Dispatcher.BeginInvoke(Threading.DispatcherPriority.Render, () =>
                {
                    Volatile.Write(ref _updateQueued, 0);
                    UpdateView();
                });
            }
        }

        internal void ToolsChanged()
        {
            _toolsVersion++;
            UpdateView();
        }

        /// <summary>The templates of parts changed: their elements are made again.</summary>
        internal void TemplatesChanged()
        {
            foreach (Row row in _rows)
            {
                foreach (PartRow part in row.Parts)
                {
                    Release(part);
                }

                row.Parts.Clear();
                row.LayoutKey = null;
            }

            UpdateView();
        }

        private void Release(PartRow part)
        {
            part.Text?.Release();
            if (part.Element is not null)
            {
                Unhost(part.Element);
                part.Element = null;
            }
        }

        private bool IsOwn(ChatBoxMessage message) => ChatBoxUser.Same(message.Sender, _chat.User);

        // -----------------------------------------------------------------------------------------------------
        // Layout
        // -----------------------------------------------------------------------------------------------------

        internal override double DefaultWidth => 480;

        internal override Thickness ScrollInset => new(0, 4, 2, 4);

        internal override bool SelectsNearestText => false;

        private protected override Color TextColor => _chat.TextColor;

        private Color MutedColor => Fade(ThemeColor("ChatBox.MutedText", "#5D6A85", "#A3AEC6"));

        private Color OwnTextColor => ThemeColor("ChatBox.OwnBubble.Text", "#1D1B5E", "#EDEEFF");

        private MarkupLook OwnLook(MarkupLook look)
        {
            Color text = Fade(OwnTextColor);
            Color bubble = ThemeColor("ChatBox.OwnBubble", "#E9EAFF", "#3A3D73");
            return look with
            {
                ForeColor = text,
                LinkColor = text,
                MutedColor = text,
                CodeBackColor = WorkflowDraw.Mix(bubble, text, 0.08),
                TableHeaderColor = WorkflowDraw.Mix(bubble, text, 0.08),
                BorderColor = WorkflowDraw.Mix(bubble, text, 0.25),
                SelectionColor = WorkflowDraw.Mix(bubble, text, 0.25),
            };
        }

        internal override IEnumerable<(MarkupText Text, Point Origin)> Texts
        {
            get
            {
                foreach (Row row in _rows)
                {
                    foreach (PartRow part in row.Parts)
                    {
                        if (part.Text is not null)
                        {
                            yield return (part.Text, new Point(part.Bounds.X, part.Bounds.Y + row.Top));
                        }
                    }
                }
            }
        }

        internal override double LayoutContent(double width)
        {
            _look = CreateLook();
            _ownLook = OwnLook(_look);
            _column = Math.Max(1, Math.Min(MaxColumn, width - (2 * Margin16)));
            _left = Math.Max(Margin16, Math.Floor((width - _column) / 2));
            ChatBoxTool[] tools = _chat.Tools.Where(t => t.Placement == ChatBoxToolPlacement.Message && t.IsVisible).ToArray();
            DateTime day = default;
            double y = 20;
            foreach (Row row in _rows)
            {
                DateTime own = row.Message.Time.Date;
                string heading = own != day && _chat.ShowDays ? DayText(own) : null;
                day = own;
                LayoutRow(row, heading, tools);
                row.Top = y;
                y += row.Height + (row.Tools.Count > 0 ? 6 : MessageGap);
                AddRowParts(row);
            }

            _typingText = TypingText();
            if (_typingText is not null)
            {
                _typingTop = y;
                y += 20 + MessageGap;
            }

            return _rows.Count == 0 && _typingText is null ? 0 : y - MessageGap + 20;
        }

        private void LayoutRow(Row row, string heading, ChatBoxTool[] tools)
        {
            ChatBoxMessage message = row.Message;
            int version = message.Version;
            bool isOwn = IsOwn(message);
            var key = (version, isOwn, heading, _column, _left, (_look, _ownLook), _toolsVersion, (message.Sender?.Name, _chat.TimeFormat, _chat.ShowAvatars, _chat.BubbleRadius));
            bool hosted = row.Parts.Exists(p => p.Element is not null || p.Text is { HasHosted: true });
            if (!hosted && key.Equals(row.LayoutKey))
            {
                return;
            }

            row.LayoutKey = key;
            row.IsOwn = isOwn;
            row.Day = heading;
            row.Tools.Clear();
            SyncParts(row, message.Snapshot());
            double y = 0;
            if (heading is not null)
            {
                row.DayTop = 0;
                y = 18 + MessageGap;
            }

            Typeface font = WorkflowDraw.Font(this);
            double small = SmallSize;
            string time = message.Time.ToString(_chat.TimeFormat ?? "t", CultureInfo.CurrentCulture);
            row.TimeText = StatusText(message.Status) is { } status ? time + ", " + status : time;
            Size timeSize = WorkflowDraw.Measure(this, row.TimeText, font, small);
            if (isOwn)
            {
                double right = _left + _column;
                double widest = Math.Floor(_column * 0.84);
                foreach (PartRow part in row.Parts)
                {
                    if (part.Text is not null)
                    {
                        if (part.Text.Source.Length == 0)
                        {
                            part.Bubble = Rect.Empty;
                            part.Bounds = new Rect(right, y, 0, 0);
                            continue;
                        }

                        Size size = part.Text.Layout(widest - 28, _ownLook, shrink: true);
                        part.Bubble = new Rect(right - size.Width - 28, y, size.Width + 28, size.Height + 18);
                        part.Bounds = new Rect(part.Bubble.X + 14, y + 9, size.Width, size.Height);
                        y = part.Bubble.Bottom + 6;
                    }
                    else
                    {
                        Size size = MeasurePart(part, widest);
                        part.Bounds = new Rect(right - size.Width, y, size.Width, size.Height);
                        y = part.Bounds.Bottom + 6;
                    }
                }

                row.Avatar = Rect.Empty;
                row.Name = Rect.Empty;
                row.Time = new Rect(right - timeSize.Width, y, timeSize.Width, timeSize.Height);
                row.Height = row.Time.Bottom;
                return;
            }

            double x = _left;
            if (_chat.ShowAvatars)
            {
                row.Avatar = new Rect(x, y, AvatarSize, AvatarSize);
                x += AvatarSize + AvatarGap;
            }
            else
            {
                row.Avatar = Rect.Empty;
            }

            double width = Math.Max(1, _left + _column - x);
            Size name = WorkflowDraw.Measure(this, message.Sender?.Name ?? string.Empty, WorkflowDraw.Font(this, bold: true), FontSize);
            double nameWidth = Math.Min(name.Width, Math.Max(0, width - timeSize.Width - 8));
            row.Name = new Rect(x, y, nameWidth, name.Height);
            row.Time = new Rect(x + nameWidth + (nameWidth > 0 ? 8 : 0), y + name.Height - timeSize.Height - 1, timeSize.Width, timeSize.Height);
            y += name.Height + 5;
            foreach (PartRow part in row.Parts)
            {
                Size size;
                if (part.Text is not null)
                {
                    if (part.Text.Source.Length == 0)
                    {
                        part.Bounds = new Rect(x, y, 0, 0);
                        continue;
                    }

                    size = part.Text.Layout(width, _look);
                }
                else
                {
                    size = MeasurePart(part, width);
                }

                part.Bubble = Rect.Empty;
                part.Bounds = new Rect(x, y, size.Width, size.Height);
                y += size.Height + PartGap;
            }

            y = Math.Max(y - PartGap, row.Avatar.IsEmpty ? 0 : row.Avatar.Bottom);
            if (tools.Length > 0)
            {
                y += 4;
                row.ToolsTop = y;
                double at = x - 6;
                foreach (ChatBoxTool tool in tools)
                {
                    double w = WorkflowDraw.HasIcon(tool.Icon) ? ToolSize : WorkflowDraw.Measure(this, tool.Text, font, small).Width + 16;
                    row.Tools.Add((tool, new Rect(at, y, w, ToolSize)));
                    at += w + 2;
                }

                y += ToolSize;
            }

            row.Height = y;
        }

        private double SmallSize => Math.Max(9, FontSize - 2);

        private void SyncParts(Row row, ChatBoxPart[] parts)
        {
            var previous = new List<PartRow>(row.Parts);
            row.Parts.Clear();
            foreach (ChatBoxPart part in parts)
            {
                ChatBoxPartTemplate template = _chat.PartTemplates.Find(part.Type);
                MarkupTextFormat? format = template is null && part is ChatBoxTextPart text ? text.Format switch
                {
                    ChatBoxTextFormat.PlainText => MarkupTextFormat.PlainText,
                    ChatBoxTextFormat.Html => MarkupTextFormat.Html,
                    _ => MarkupTextFormat.Markdown,
                } : null;
                PartRow same = previous.Find(p => ReferenceEquals(p.Part, part) && ReferenceEquals(p.Template, template) && p.Text?.Format == format);
                if (same is not null)
                {
                    previous.Remove(same);
                }
                else
                {
                    same = new PartRow { Part = part, Template = template };
                    if (format is { } f)
                    {
                        same.Text = new MarkupText(this, f) { Tag = row.Message };
                    }
                    else if (template is not null)
                    {
                        same.Element = ChatBoxPartTemplateCollection.Create(template, part);
                        if (same.Element is not null)
                        {
                            Host(same.Element);
                        }
                    }
                }

                same.Text?.SetSource(((ChatBoxTextPart)part).Text);
                row.Parts.Add(same);
            }

            foreach (PartRow part in previous)
            {
                Release(part);
            }
        }

        private Size MeasurePart(PartRow part, double width)
        {
            if (part.Element is not null)
            {
                part.Element.Measure(new Size(width, double.PositiveInfinity));
                Size desired = part.Element.DesiredSize;
                return new Size(part.Element is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Stretch } ? width : Math.Min(width, desired.Width), desired.Height);
            }

            if (part.Template is not null)
            {
                // The template shows nothing for this part.
                return default;
            }

            if (part.Part is ChatBoxAttachmentPart { Image: { } image })
            {
                double scale = Math.Min(1, Math.Min(Math.Min(width, 320) / Math.Max(1, image.Width), 240 / Math.Max(1, image.Height)));
                return new Size(Math.Max(16, image.Width * scale), Math.Max(16, image.Height * scale));
            }

            part.Label = part.Part is ChatBoxAttachmentPart file
                ? file.Error is { } error ? file.Name + "  " + error
                    : file.Length is long length ? file.Name + "  " + SizeText(length) : file.Name
                : part.Part.Type;
            Size text = WorkflowDraw.Measure(this, part.Label, WorkflowDraw.Font(this), FontSize - 1);
            return new Size(Math.Min(width, text.Width + 42), text.Height + 14);
        }

        internal static string SizeText(long bytes) => bytes switch
        {
            < 1024 => string.Format(CultureInfo.CurrentCulture, "{0:0} B", bytes),
            < 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, "{0:0} KB", bytes / 1024.0),
            < 1024L * 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, "{0:0.#} MB", bytes / (1024.0 * 1024)),
            _ => string.Format(CultureInfo.CurrentCulture, "{0:0.#} GB", bytes / (1024.0 * 1024 * 1024)),
        };

        private static string DayText(DateTime day)
        {
            int ago = (DateTime.Today - day).Days;
            return ago == 0 ? ControlText.Get("ChatBoxToday", null)
                : ago == 1 ? ControlText.Get("ChatBoxYesterday", null)
                : day.ToString("D", CultureInfo.CurrentCulture);
        }

        private static string StatusText(ChatBoxMessageStatus status) => status == ChatBoxMessageStatus.None ? null : ControlText.Get("ChatBoxStatus" + status, null);

        private string TypingText()
        {
            string[] names = _chat.TypingUsers.Where(u => u is not null && !ChatBoxUser.Same(u, _chat.User)).Select(u => u.Name).Distinct().ToArray();
            return names.Length switch
            {
                0 => null,
                1 => string.Format(CultureInfo.CurrentCulture, ControlText.Get("ChatBoxTypingOne", null), names[0]),
                2 => string.Format(CultureInfo.CurrentCulture, ControlText.Get("ChatBoxTypingTwo", null), names[0], names[1]),
                _ => ControlText.Get("ChatBoxTypingMany", null),
            };
        }

        private void AddRowParts(Row row)
        {
            // Tab goes through the parts of a message from top to bottom.
            foreach (PartRow part in row.Parts)
            {
                var origin = new Point(part.Bounds.X, part.Bounds.Y + row.Top);
                if (part.Text is not null)
                {
                    if (part.Bounds.Height > 0)
                    {
                        AddTextParts(part.Text, origin);
                    }
                }
                else if (part.Element is null && part.Part is ChatBoxAttachmentPart attachment && part.Bounds.Height > 0)
                {
                    AddPart(new RowPart(row.Message, "attachment", attachment), new Rect(origin, part.Bounds.Size), () => _chat.ClickAttachment(attachment, row.Message), radius: 6);
                }
            }

            foreach ((ChatBoxTool tool, Rect bounds) in row.Tools)
            {
                Rect at = bounds;
                at.Offset(0, row.Top);
                AddPart(new RowPart(row.Message, "tool", tool), at, () => ClickTool(tool, row.Message, at), tool.IsEnabled, toolTip: WorkflowDraw.HasIcon(tool.Icon) ? tool.Text : null, radius: 5);
            }
        }

        private void ClickTool(ChatBoxTool tool, ChatBoxMessage message, Rect bounds)
        {
            if (tool.Kind == ChatBoxToolKind.Menu)
            {
                ContextMenu menu = _chat.CreateMenu(tool, message);
                menu.PlacementTarget = this;
                menu.Placement = Primitives.PlacementMode.Bottom;
                menu.PlacementRectangle = ToControl(bounds);
                menu.IsOpen = true;
                return;
            }

            if (tool.Kind == ChatBoxToolKind.Toggle && !message.CheckedTools.Remove(tool.Name))
            {
                message.CheckedTools.Add(tool.Name);
            }

            _chat.ClickTool(tool, message);
        }

        // -----------------------------------------------------------------------------------------------------
        // Scrolling
        // -----------------------------------------------------------------------------------------------------

        /// <summary>Whether the list follows new text at its end.</summary>
        internal bool Follows => _follow;

        internal void ScrollToEnd()
        {
            _follow = true;
            SetScroll(MaxScroll);
        }

        internal void ScrollTo(ChatBoxMessage message)
        {
            EnsureLayout();
            if (_rowOf.TryGetValue(message, out Row row))
            {
                SetScroll(row.Top - 12);
            }
        }

        internal override double ScrollAfterLayout(double offset, double maximum)
        {
            // Without a viewport yet there is nothing to follow.
            if (_follow)
            {
                offset = maximum;
            }
            else if (_anchor.Row is { } row && _rowOf.TryGetValue(row.Message, out Row now) && ReferenceEquals(row, now))
            {
                offset = row.Top + _anchor.Offset;
            }

            _positioned = true;
            offset = Math.Clamp(offset, 0, maximum);
            KeepAnchor(offset);
            return offset;
        }

        internal override void OnScrollChanged()
        {
            _follow = ScrollValue >= MaxScroll - 2;
            KeepAnchor(ScrollValue);
            bool top = ScrollValue <= 2 && MaxScroll > 0;
            if (top && !_atTop && _positioned)
            {
                Dispatcher.BeginInvoke(_chat.RaiseLoadOlder);
            }

            _atTop = top;
        }

        // The first message in view, and how far into it the view begins.
        private void KeepAnchor(double offset)
        {
            foreach (Row row in _rows)
            {
                if (row.Top + row.Height > offset)
                {
                    _anchor = (row, offset - row.Top);
                    return;
                }
            }

            _anchor = default;
        }

        // -----------------------------------------------------------------------------------------------------
        // Drawing
        // -----------------------------------------------------------------------------------------------------

        internal override void ArrangeHostedElements()
        {
            base.ArrangeHostedElements();
            foreach (Row row in _rows)
            {
                foreach (PartRow part in row.Parts)
                {
                    if (part.Element is not null)
                    {
                        Rect bounds = part.Bounds;
                        bounds.Offset(0, row.Top);
                        ArrangeHosted(part.Element, bounds);
                    }
                }
            }
        }

        internal override Size HostedMeasureSize(UIElement element, double contentWidth)
        {
            foreach (Row row in _rows)
            {
                if (row.Parts.Find(p => ReferenceEquals(p.Element, element)) is not null)
                {
                    double x = !row.IsOwn && _chat.ShowAvatars ? AvatarSize + AvatarGap : 0;
                    return new Size(Math.Max(1, row.IsOwn ? Math.Floor(_column * 0.84) : _column - x), double.PositiveInfinity);
                }
            }

            return base.HostedMeasureSize(element, contentWidth);
        }

        internal override void RenderContent(DrawingContext dc)
        {
            MarkupLook look = LookForDrawing();
            MarkupLook own = OwnLook(look);
            _chat.UpdateColors();
            var visible = new Rect(0, ScrollValue, RenderSize.Width, Math.Max(1, RenderSize.Height));
            Row last = _rows.FindLast(r => !r.IsOwn);
            Row hot = RowAt(visible, Mouse.DirectlyOver == this ? Mouse.GetPosition(this).Y + ScrollValue : double.NaN);
            Typeface font = WorkflowDraw.Font(this);
            Color muted = MutedColor;
            foreach (Row row in _rows)
            {
                if (row.Top + row.Height < visible.Top)
                {
                    continue;
                }

                if (row.Top > visible.Bottom)
                {
                    break;
                }

                RenderRow(dc, row, row.IsOwn ? own : look, visible, font, muted, row == last || row == hot);
            }

            if (_typingText is not null)
            {
                WorkflowDraw.Text(dc, this, _typingText, font, FontSize - 1, new Rect(_left + (_chat.ShowAvatars ? AvatarSize + AvatarGap : 0), _typingTop, _column, 20), muted);
            }
        }

        private Row RowAt(Rect visible, double y) => double.IsNaN(y) ? null : _rows.Find(r => y >= r.Top && y < r.Top + r.Height);

        private void RenderRow(DrawingContext dc, Row row, MarkupLook look, Rect visible, Typeface font, Color muted, bool showTools)
        {
            Rect At(Rect r) => new(r.X, r.Y + row.Top, r.Width, r.Height);
            double small = SmallSize;
            if (row.Day is not null)
            {
                Color line = ThemeColor("ChatBox.Line", "#E1E5EF", "#3B4256");
                double w = Math.Min(WorkflowDraw.Measure(this, row.Day, font, small).Width, _column);
                double x = _left + ((_column - w) / 2), y = row.Top + row.DayTop;
                WorkflowDraw.Text(dc, this, row.Day, font, small, new Rect(x, y, w + 1, 18), muted);
                WorkflowDraw.Line(dc, line, new Point(_left, y + 9.5), new Point(Math.Max(_left, x - 12), y + 9.5));
                WorkflowDraw.Line(dc, line, new Point(Math.Min(_left + _column, x + w + 12), y + 9.5), new Point(_left + _column, y + 9.5));
            }

            if (!row.Avatar.IsEmpty)
            {
                RenderAvatar(dc, row.Message.Sender, At(row.Avatar));
            }

            if (!row.IsOwn)
            {
                WorkflowDraw.Text(dc, this, row.Message.Sender?.Name, WorkflowDraw.Font(this, bold: true), FontSize, At(row.Name), look.ForeColor);
            }

            bool failed = row.Message.Status == ChatBoxMessageStatus.Failed;
            WorkflowDraw.Text(dc, this, row.TimeText, font, small, At(row.Time), failed ? Fade(ThemeColor("ChatBox.Danger", "#C4162C", "#FB7185")) : muted);
            foreach (PartRow part in row.Parts)
            {
                if (part.Bounds.Height <= 0 || part.Element is not null)
                {
                    continue;
                }

                Rect bounds = At(part.Bounds);
                if (part.Text is not null)
                {
                    if (!part.Bubble.IsEmpty)
                    {
                        WorkflowDraw.Fill(dc, ThemeColor("ChatBox.OwnBubble", "#E9EAFF", "#3A3D73"), At(part.Bubble), _chat.BubbleRadius);
                    }

                    if (bounds.IntersectsWith(visible))
                    {
                        RenderText(dc, part.Text, bounds.TopLeft, visible, look, DeviceScale);
                    }
                }
                else
                {
                    RenderAttachment(dc, row, part, bounds, font, muted);
                }
            }

            foreach ((ChatBoxTool tool, Rect at) in row.Tools)
            {
                var key = new RowPart(row.Message, "tool", tool);
                bool isChecked = tool.Kind == ChatBoxToolKind.Toggle && row.Message.CheckedTools.Contains(tool.Name);
                if (!showTools && !isChecked && !(FocusKey is RowPart focus && ReferenceEquals(focus.Message, row.Message) && IsKeyboardFocused))
                {
                    continue;
                }

                Rect bounds = At(at);
                Color color = isChecked ? Fade(_chat.AccentColor) : muted;
                if (!tool.IsEnabled)
                {
                    color = WorkflowDraw.Alpha(color, 0.5);
                }

                if (IsHot(key))
                {
                    WorkflowDraw.Fill(dc, ThemeColor("ChatBox.Hover", "#F0F1FC", "#33363F"), bounds, 5);
                }

                if (IsFocused(key))
                {
                    WorkflowDraw.Stroke(dc, _chat.AccentColor, bounds, 5, 1);
                }

                if (!WorkflowDraw.DrawIcon(dc, tool.Icon, new Rect(bounds.X + ((bounds.Width - 16) / 2), bounds.Y + ((bounds.Height - 16) / 2), 16, 16), color, this))
                {
                    WorkflowDraw.Text(dc, this, tool.Text, font, small, bounds, color, WorkflowText.Center);
                }
            }
        }

        private void RenderAvatar(DrawingContext dc, ChatBoxUser user, Rect bounds)
        {
            if (WorkflowDraw.HasIcon(user?.ImageSource))
            {
                dc.PushClip(new EllipseGeometry(bounds));
                WorkflowDraw.DrawIcon(dc, user.ImageSource, bounds, TextColor, this);
                dc.Pop();
                return;
            }

            WorkflowDraw.Circle(dc, ThemeColor("ChatBox.Avatar", "#E3E7F1", "#434858"), bounds);
            WorkflowDraw.Text(dc, this, WorkflowDraw.Initials(user?.Name), WorkflowDraw.Font(this, bold: true), 12, bounds, Fade(TextColor), WorkflowText.Center);
        }

        private void RenderAttachment(DrawingContext dc, Row row, PartRow part, Rect bounds, Typeface font, Color muted)
        {
            var key = new RowPart(row.Message, "attachment", part.Part);
            if (part.Part is ChatBoxAttachmentPart { Image: { } image })
            {
                dc.PushClip(new RectangleGeometry(bounds, 6, 6));
                bool unmirrored = ModernDraw.PushUnmirror(dc, this, bounds);
                dc.DrawImage(image, bounds);
                if (unmirrored)
                {
                    dc.Pop();
                }

                dc.Pop();
            }
            else
            {
                if (IsHot(key))
                {
                    WorkflowDraw.Fill(dc, ThemeColor("ChatBox.Hover", "#F0F1FC", "#33363F"), bounds, 6);
                }

                WorkflowDraw.Stroke(dc, ThemeColor("ChatBox.Border", "#D7DCE8", "#4A5164"), bounds, 6);
                WorkflowDraw.Document(dc, muted, new Rect(bounds.X + 10, bounds.Y + ((bounds.Height - 14) / 2), 12, 14), 1.2);
                WorkflowDraw.Text(dc, this, part.Label, font, FontSize - 1, new Rect(bounds.X + 30, bounds.Y, Math.Max(0, bounds.Width - 40), bounds.Height),
                    Fade(part.Part is ChatBoxAttachmentPart { Error: not null } ? ThemeColor("ChatBox.Danger", "#C4162C", "#FB7185") : TextColor));
            }

            if (part.Part is ChatBoxAttachmentPart { Progress: < 1 and double done, Error: null })
            {
                ChatBoxAttachmentChip.DrawProgress(dc, new Rect(bounds.X + 8, bounds.Bottom - 5, Math.Max(0, bounds.Width - 16), 3), done, ThemeColor("ChatBox.Line", "#E1E5EF", "#3B4256"), _chat.AccentColor);
            }

            if (IsFocused(key))
            {
                WorkflowDraw.Stroke(dc, _chat.AccentColor, bounds, 6, 2);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            HoverRow(e.GetPosition(this).Y + ScrollValue);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            HoverRow(double.NaN);
        }

        private Row _hoverRow;

        private void HoverRow(double y)
        {
            Row row = RowAt(default, y);
            if (row != _hoverRow)
            {
                _hoverRow = row;
                Repaint();
            }
        }

        // -----------------------------------------------------------------------------------------------------
        // The text of a message
        // -----------------------------------------------------------------------------------------------------

        /// <summary>The text a message shows, without the markup.</summary>
        internal string PlainText(ChatBoxMessage message)
        {
            EnsureLayout();
            return _rowOf.TryGetValue(message, out Row row) ? PlainText(row) : string.Empty;
        }

        private static string PlainText(Row row) =>
            string.Join("\n", row.Parts.Select(p => p.Text is not null ? p.Text.Text : p.Part is ChatBoxAttachmentPart a ? a.Name : null).Where(t => !string.IsNullOrEmpty(t)));
    }
}
