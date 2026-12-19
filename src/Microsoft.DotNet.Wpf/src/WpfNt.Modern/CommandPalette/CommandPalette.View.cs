// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

// The client side of the CommandPalette (wisej.web.CommandPalette.js / CommandPalette.mixin.theme): a Popup over the
// active window with a search box (a WPF TextBox), grouped results and keyboard navigation. The Shortcut is an
// application-wide class handler of the windows' PreviewKeyDown.
public partial class CommandPalette
{
    private static readonly List<WeakReference<CommandPalette>> s_palettes = new();
    private static bool s_classHandler;

    private Popup _popup;
    private PaletteView _view;
    private bool _disposed;
    private bool _hiding;
    private IInputElement _previousFocus;
    private Window _lastWindow;
    private Window _ownerWindow;

    private bool IsDisposed => _disposed;

    private void InitializeView()
    {
        lock (s_palettes)
        {
            s_palettes.RemoveAll(w => !w.TryGetTarget(out _));
            s_palettes.Add(new WeakReference<CommandPalette>(this));
            if (!s_classHandler)
            {
                s_classHandler = true;
                EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnWindowPreviewKeyDown), handledEventsToo: false);
            }
        }
    }

    private void ReleaseView()
    {
        _disposed = true;
        lock (s_palettes)
        {
            s_palettes.RemoveAll(w => !w.TryGetTarget(out CommandPalette p) || ReferenceEquals(p, this));
        }

        if (_popup is not null)
        {
            _hiding = true;
            _popup.IsOpen = false;
            _hiding = false;
            _popup = null;
            _view = null;
        }
    }

    /// <summary>Opens the palette (or focuses its search box) when the Shortcut is pressed in any window.</summary>
    private static void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        CommandPalette[] palettes;
        lock (s_palettes)
        {
            palettes = s_palettes.Select(w => w.TryGetTarget(out CommandPalette p) ? p : null).Where(p => p is not null).ToArray();
        }

        foreach (CommandPalette palette in palettes)
        {
            if (palette._disposed || !palette.Enabled || palette.Shortcut is not { } gesture || !gesture.Matches(null, e))
            {
                continue;
            }

            palette._lastWindow = sender as Window;
            if (palette._popup is { IsOpen: true })
            {
                palette._view?.FocusSearch();
            }
            else
            {
                palette.ProcessOpen();
            }

            e.Handled = true;
            return;
        }
    }

    /// <summary>The Wisej "Update()" (send the palette to the browser): show, refresh or hide the popup.</summary>
    private void UpdateView()
    {
        if (_disposed)
        {
            return;
        }

        if (!isOpen || !enabled)
        {
            HidePopup();
            return;
        }

        if (_popup is { IsOpen: true })
        {
            _view.Refresh();
            Place();
            return;
        }

        ShowPopup();
    }

    private Window OwnerWindow()
    {
        if (_lastWindow is { IsVisible: true })
        {
            return _lastWindow;
        }

        if (Application.Current is not { } app)
        {
            return null;
        }

        Window[] windows = app.Windows.OfType<Window>().Where(w => w.IsVisible).ToArray();
        return windows.FirstOrDefault(w => w.IsActive) ?? (app.MainWindow is { IsVisible: true } main ? main : windows.LastOrDefault());
    }

    private void ShowPopup()
    {
        Window owner = OwnerWindow();
        if (owner is null)
        {
            return;
        }

        _lastWindow = owner;
        // A new Popup per opening: WPF NT cannot reopen a closed Popup yet ("The root Visual of a VisualTarget
        // cannot have a parent"), and a closed popup's content must not change (its root would be measured without a
        // window). So the content is new too.
        _view = new PaletteView(this);

        {
            _popup = new Popup
            {
                AllowsTransparency = true,
                // The popup does not capture the mouse (StaysOpen): WPF NT never confirms a programmatic release of
                // the mouse capture, which would leave the closed popup's root holding it. A click in the owner
                // window or its deactivation closes the palette instead (wisej: a click outside).
                StaysOpen = true,
                Placement = PlacementMode.Relative,
                Child = _view,
            };
            _popup.Closed += (s, e) =>
            {
                if (!_hiding && isOpen)
                {
                    // A click outside (or the owner deactivating) closed the popup.
                    ProcessClose();
                }
            };
        }

        _previousFocus = Keyboard.FocusedElement;
        ModernTheme.SetIsDark(_view, ModernTheme.UsesDark(owner));
        _view.Open(query);
        _popup.PlacementTarget = owner.Content as UIElement ?? owner;
        Place();
        _popup.IsOpen = true;
        AttachOwner(owner);
        _view.FocusSearch();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_popup is { IsOpen: true })
            {
                _view.FocusSearch();
            }
        }));
    }

    /// <summary>The popup bounds: centered over the owner window, a third from the top (wisej _position).</summary>
    private void Place()
    {
        if (_popup?.PlacementTarget is not FrameworkElement target)
        {
            return;
        }

        Size area = new(Math.Max(1, target.ActualWidth), Math.Max(1, target.ActualHeight));
        double w = Math.Max(1, Math.Min(Width, area.Width - 32));
        double h = Math.Max(1, Math.Min(area.Height - 48, Math.Max(190, _view.MeasureHeight(w))));
        _view.Width = w;
        _view.Height = h;
        _popup.HorizontalOffset = Math.Max(0, (area.Width - w) / 2);
        _popup.VerticalOffset = Math.Max(16, (area.Height - h) / 3);
    }

    private void HidePopup()
    {
        DetachOwner();
        if (_popup is { IsOpen: true } popup)
        {
            // Focus leaves the popup while it is open (WPF NT: changes inside a closed popup's tree must be avoided,
            // its root would be measured without a window).
            IInputElement previous = _previousFocus;
            _previousFocus = null;
            if (previous is UIElement { IsVisible: true, IsEnabled: true } element)
            {
                element.Focus();
            }
            else if (_view.Search.IsKeyboardFocusWithin)
            {
                Keyboard.ClearFocus();
            }

            _view.UpdateLayout();
            _hiding = true;
            try
            {
                popup.IsOpen = false;
            }
            finally
            {
                _hiding = false;
            }
        }
    }

    private void AttachOwner(Window owner)
    {
        DetachOwner();
        _ownerWindow = owner;
        owner.PreviewMouseDown += OnOwnerMouseDown;
        owner.Deactivated += OnOwnerDeactivated;
    }

    private void DetachOwner()
    {
        if (_ownerWindow is { } owner)
        {
            owner.PreviewMouseDown -= OnOwnerMouseDown;
            owner.Deactivated -= OnOwnerDeactivated;
            _ownerWindow = null;
        }
    }

    private void OnOwnerMouseDown(object sender, MouseButtonEventArgs e) => ProcessClose();

    private void OnOwnerDeactivated(object sender, EventArgs e)
    {
        // The popup window itself never activates; a real switch to another window closes the palette.
        if (Application.Current?.Windows.OfType<Window>().Any(w => w.IsActive && !ReferenceEquals(w, _ownerWindow)) == true)
        {
            ProcessClose();
        }
    }

    /// <summary>The open popup's content (tests).</summary>
    internal FrameworkElement PopupControl => _popup is { IsOpen: true } ? _view : null;

    /// <summary>The search box of the popup (tests).</summary>
    internal TextBox SearchBox => _view?.Search;

    /// <summary>The visible result rows: group, text and selected (tests).</summary>
    internal IReadOnlyList<(string Group, string Text, bool Selected)> VisibleRows => _view?.Snapshot() ?? Array.Empty<(string, string, bool)>();

    /// <summary>The bounds of a result row in the popup content's coordinates (tests).</summary>
    internal Rect GetRowBounds(int index) => _view.RowBounds(index);

    // ---------------------------------------------------------------------------------------------------------
    // Grouping (wisej.web.CommandPalette.groupItems)
    // ---------------------------------------------------------------------------------------------------------

    private List<(string Name, List<PaletteCommand> Items)> GroupItems(string text)
    {
        var source = filterMode == CommandFilterMode.Client ? commands.ToList() : results.ToList();
        var recentItems = recent.Where(item => item.Enabled && (filterMode == CommandFilterMode.Server || commands.Contains(item))).Take(maxRecent).ToList();
        if (showRecent && query.Length == 0 && minQueryLength == 0) source = recentItems.Concat(source).Distinct().ToList();
        var groups = new List<(string Name, List<PaletteCommand> Items)>();
        if (text.Trim().Length < minQueryLength) return groups;
        var items = source.Where(item => item != null && (filterMode == CommandFilterMode.Server || Matches(item, text))).ToList();
        var history = text.Length == 0 && showRecent ? recentItems.Where(item => items.Contains(item) && item.Enabled).ToList() : new List<PaletteCommand>();
        string recentName = ControlText.Get("CommandPaletteDefaultRecentText", RecentText);
        string commandsName = ControlText.Get("CommandPaletteDefaultCommandsText", CommandsText);
        if (history.Count > 0) groups.Add((recentName, history));
        foreach (var item in items)
        {
            if (history.Contains(item)) continue;
            string name = item.Category.Length > 0 ? item.Category : commandsName;
            int index = groups.FindIndex(g => g.Name == name && !ReferenceEquals(g.Items, history));
            if (index < 0)
            {
                groups.Add((name, new List<PaletteCommand> { item }));
            }
            else
            {
                groups[index].Items.Add(item);
            }
        }

        return groups;
    }

    private string EmptyText(string text)
        => text.Trim().Length < minQueryLength
            ? string.Format(CultureInfo.CurrentCulture, minQueryLength == 1
                ? ControlText.Get("CommandPaletteDefaultMinimumCharacterText", MinimumCharacterText)
                : ControlText.Get("CommandPaletteDefaultMinimumCharactersText", MinimumCharactersText), minQueryLength)
            : ControlText.Get("CommandPaletteDefaultNoMatchingCommandsText", NoMatchingCommandsText);

    // ---------------------------------------------------------------------------------------------------------
    // Popup content
    // ---------------------------------------------------------------------------------------------------------

    private sealed partial class PaletteView : WorkflowControl
    {
        private const double HeaderHeight = 58;
        private const double BodySize = 14;
        private const double DetailSize = 12;
        private const double MetaSize = 11;
        private const double CategorySize = 12;

        private sealed class RowView
        {
            public PaletteCommand Command { get; init; }

            public int Group { get; init; }

            public Rect Bounds { get; set; }
        }

        private readonly CommandPalette _owner;
        private readonly List<RowView> _rows = new();
        private readonly List<(string Text, Rect Bounds)> _headings = new();
        private string _empty;
        private Rect _emptyBounds;
        private Rect _close;
        private int _selected = -1;
        private PaletteCommand _selectedCommand;
        private bool _syncing;
        private bool _closeHot;

        internal PaletteView(CommandPalette owner)
        {
            _owner = owner;
            Focusable = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Search = new TextBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                MaxLength = 1024,
                FontSize = BodySize,
                Padding = new Thickness(0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            Search.TextChanged += (s, e) =>
            {
                if (!_syncing)
                {
                    _owner.ProcessQuery(Search.Text);
                }
            };
            Search.PreviewKeyDown += OnSearchKeyDown;
            // The search box is in the fixed header: not clipped to the scrolled list.
            Host(Search, scrolls: false);
        }

        internal TextBox Search { get; }

        // Colors (CommandPalette.mixin.theme)

        private Color Back => ThemeColor("CommandPalette.Background", "#FFFFFF", "#2B2D33");

        private Color Border => ThemeColor("CommandPalette.Border", "#D4DAEA", "#454C60");

        private Color Separator => ThemeColor("CommandPalette.Separator", "#EDF0F7", "#363C4D");

        private Color TextColor => ThemeColor("CommandPalette.Text", "#13213B", "#E5E9F2");

        private Color Muted => ThemeColor("CommandPalette.Muted", "#8190AB", "#8D99B3");

        private Color Mark => ThemeColor("CommandPalette.Mark", "#8995AE", "#8D99B3");

        // The tint of SVG icons (currentColor): a darker shade of the muted text, like the shell's outline icons.
        private Color IconColor => ThemeColor("CommandPalette.Icon", "#3F4D66", "#C3CADB");

        private Color SelectedBack => ThemeColor("CommandPalette.Selected", "#EEF2FF", "#383C63");

        private Typeface Body => WorkflowDraw.Font(this);

        private static Typeface MetaFont => WorkflowDraw.Mono();

        internal override bool CanScroll => true;

        internal void FocusSearch()
        {
            Search.Focus();
            Keyboard.Focus(Search);
            Search.CaretIndex = Search.Text.Length;
        }

        internal void Open(string text)
        {
            _syncing = true;
            Search.Text = text;
            Search.CaretIndex = Search.Text.Length;
            _syncing = false;
            SetScroll(0);
            _selected = -1;
            _selectedCommand = null;
            Refresh();
        }

        internal void Refresh()
        {
            Search.Foreground = WorkflowDraw.B(TextColor);
            Search.CaretBrush = WorkflowDraw.B(TextColor);
            BuildRows();
            UpdateView();
        }

        private void BuildRows()
        {
            PaletteCommand previous = _selected >= 0 && _selected < _rows.Count ? _rows[_selected].Command : _selectedCommand;
            _rows.Clear();
            _headings.Clear();
            List<(string Name, List<PaletteCommand> Items)> groups = _owner.GroupItems(Search.Text);
            for (int g = 0; g < groups.Count; g++)
            {
                _headings.Add((groups[g].Name.ToUpper(CultureInfo.CurrentCulture), Rect.Empty));
                foreach (PaletteCommand command in groups[g].Items)
                {
                    _rows.Add(new RowView { Command = command, Group = g });
                }
            }

            _empty = _rows.Count == 0 ? _owner.EmptyText(Search.Text) : null;
            int index = previous is null ? -1 : _rows.FindIndex(r => ReferenceEquals(r.Command, previous) && r.Command.Enabled);
            _selected = index >= 0 ? index : _rows.FindIndex(r => r.Command.Enabled);
            _selectedCommand = _selected >= 0 ? _rows[_selected].Command : null;
        }

        private double Line(Typeface font, double size) => Math.Ceiling(WorkflowDraw.LineHeight(this, font, size));

        private double RowHeight(PaletteCommand command)
            => Math.Max(42, 16 + Line(Body, BodySize) + (command.Description.Length > 0 ? 2 + Line(Body, DetailSize) : 0));

        private double FooterHeight(double width)
            => 20 + WorkflowDraw.Measure(this, ControlText.Get("CommandPaletteDefaultKeyboardHelpText", _owner.KeyboardHelpText), MetaFont, MetaSize, Math.Max(1, width - 32)).Height + 1;

        internal double MeasureHeight(double width) => HeaderHeight + LayoutRows(width) + FooterHeight(width) + 2;

        internal override Rect ContentViewport(Size size)
        {
            double footer = FooterHeight(size.Width);
            return new Rect(1, HeaderHeight, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - HeaderHeight - footer - 1));
        }

        internal override Thickness ScrollInset => new(0, 2, 1, 2);

        private double LayoutRows(double width)
        {
            double y = 6;
            int group = -1;
            double category = Line(MetaFont, CategorySize);
            for (int i = 0; i < _rows.Count; i++)
            {
                RowView row = _rows[i];
                if (row.Group != group)
                {
                    group = row.Group;
                    _headings[group] = (_headings[group].Text, new Rect(18, HeaderHeight + y + 10, Math.Max(0, width - 36), category));
                    y += 10 + category + 4;
                }

                row.Bounds = new Rect(8, HeaderHeight + y, Math.Max(0, width - 16), RowHeight(row.Command));
                y += row.Bounds.Height + 2;
            }

            if (_empty is not null)
            {
                _emptyBounds = new Rect(20, HeaderHeight + y + 20, Math.Max(0, width - 40), Line(Body, BodySize));
                y += 40 + Line(Body, BodySize);
            }

            return y + 6;
        }

        internal override double LayoutContent(double width)
        {
            double height = LayoutRows(width);
            for (int i = 0; i < _rows.Count; i++)
            {
                int index = i;
                AddPart(_rows[i].Command, _rows[i].Bounds, () => Execute(index), enabled: _rows[i].Command.Enabled, focusable: false, radius: 7);
            }

            // Rows are in control coordinates (below the header); the scroll range is the list's height.
            return height;
        }

        internal override void ArrangeHostedElements()
        {
            Size size = RenderSize.Width > 0 ? RenderSize : new Size(Width, Height);
            Size esc = WorkflowDraw.Measure(this, ControlText.Get("CommandPaletteDefaultEscapeText", _owner.EscapeText), MetaFont, MetaSize);
            _close = new Rect(size.Width - 16 - (esc.Width + 14), Math.Round((HeaderHeight - (esc.Height + 6)) / 2), esc.Width + 14, esc.Height + 6);
            double searchHeight = 26;
            Search.Arrange(new Rect(16 + 18 + 10, (HeaderHeight - searchHeight) / 2, Math.Max(10, _close.X - 10 - 44), searchHeight));
        }

        internal override void OnFocusPartChanged(Part part)
        {
        }

        protected override void OnHotPartChanged(object oldPart, object newPart)
        {
            base.OnHotPartChanged(oldPart, newPart);
            int row = _rows.FindIndex(r => ReferenceEquals(r.Command, newPart));
            if (row >= 0 && _rows[row].Command.Enabled)
            {
                // pointerover selects
                _selected = row;
                _selectedCommand = _rows[row].Command;
            }
        }

        private void Select(int index)
        {
            _selected = index;
            _selectedCommand = index >= 0 && index < _rows.Count ? _rows[index].Command : null;
            EnsureLayout();
            if (index >= 0)
            {
                Rect r = _rows[index].Bounds;
                bool firstOfGroup = index == _rows.FindIndex(x => x.Group == _rows[index].Group);
                double top = firstOfGroup ? r.Y - 14 - Line(MetaFont, CategorySize) : r.Y;
                // Content coordinates include the header; the viewport starts below it.
                double viewTop = ScrollValue + HeaderHeight;
                double viewBottom = viewTop + Viewport;
                if (top < viewTop)
                {
                    SetScroll(top - HeaderHeight - 4);
                }
                else if (r.Bottom > viewBottom)
                {
                    SetScroll(r.Bottom - HeaderHeight - Viewport + 6);
                }
            }

            InvalidateVisual();
        }

        private void Execute(int index)
        {
            if (index < 0 || index >= _rows.Count || !_rows[index].Command.Enabled)
            {
                return;
            }

            _owner.ProcessExecute(_rows[index].Command, Search.Text);
        }

        private void Move(Key key, bool shift)
        {
            int count = _rows.Count;
            if (count == 0)
            {
                return;
            }

            int direction = key == Key.Up || (key == Key.Tab && shift) ? -1 : 1;
            RowView current = _selected >= 0 && _selected < count ? _rows[_selected] : null;
            for (int n = 1; n <= count; n++)
            {
                int index = (((Math.Max(_selected, 0) + (direction * n)) % count) + count) % count;
                RowView row = _rows[index];
                if (row.Command.Enabled && (key != Key.Tab || current is null || row.Group != current.Group))
                {
                    Select(index);
                    break;
                }
            }
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            switch (key)
            {
                case Key.Escape:
                    _owner.ProcessClose();
                    break;
                case Key.Enter:
                    Execute(_selected);
                    break;
                case Key.Up:
                case Key.Down:
                    Move(key, shift);
                    break;
                case Key.Tab when (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0:
                    Move(Key.Tab, shift);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }

        // UI Automation: the search box, then the results (a list: the selected row is the selected item, rows are
        // invoked to execute) and the close button.

        internal override System.Windows.Automation.Peers.AutomationControlType AutomationControlType => System.Windows.Automation.Peers.AutomationControlType.List;

        internal override string AutomationName => ControlText.Get("CommandPaletteDefaultPlaceholderText", _owner.PlaceholderText);

        internal override bool AutomationElementsFirst => true;

        internal override (bool Multiple, bool Required)? AutomationSelection => (false, false);

        internal override System.Windows.Automation.Peers.AutomationPart DescribePart(Part part, Rect bounds, System.Windows.Automation.Peers.AutomationPeer peer)
        {
            int index = _rows.FindIndex(r => ReferenceEquals(r.Command, part.Key));
            if (index < 0)
            {
                return null;
            }

            PaletteCommand command = _rows[index].Command;
            return DefaultPart(part, bounds, System.Windows.Automation.Peers.AutomationControlType.ListItem, command.Text) with
            {
                HelpText = command.Description,
                ItemStatus = _headings[_rows[index].Group].Text,
                AcceleratorKey = command.Shortcut,
                IsSelected = () => _selected == index,
                Select = selected =>
                {
                    if (selected && command.Enabled)
                    {
                        Select(index);
                    }
                },
            };
        }

        internal override IEnumerable<System.Windows.Automation.Peers.AutomationPart> GetAutomationParts(System.Windows.Automation.Peers.AutomationPeer peer)
        {
            var parts = base.GetAutomationParts(peer).ToList();
            parts.Add(new System.Windows.Automation.Peers.AutomationPart("close", System.Windows.Automation.Peers.AutomationControlType.Button, ControlText.Get("CommandPaletteDefaultEscapeText", _owner.EscapeText))
            {
                Bounds = _close,
                Invoke = _owner.ProcessClose,
            });
            return parts;
        }

        internal IReadOnlyList<(string Group, string Text, bool Selected)> Snapshot()
            => _rows.Select((r, i) => (_headings[r.Group].Text, r.Command.Text, i == _selected)).ToList();

        /// <summary>The bounds of a result row in this element's coordinates (tests).</summary>
        internal Rect RowBounds(int index)
        {
            EnsureLayout();
            return ToControl(_rows[index].Bounds);
        }

        // Rendering

        internal override void RenderBackground(DrawingContext dc, Size size)
        {
            Rect card = new(0, 0, size.Width, size.Height);
            WorkflowDraw.Fill(dc, Back, card, 12);
            WorkflowDraw.Stroke(dc, Border, card, 12, 1);
            dc.DrawRectangle(WorkflowDraw.B(Separator), null, new Rect(1, HeaderHeight - 1, Math.Max(0, size.Width - 2), 1));
            WorkflowDraw.Search(dc, Mark, new Rect(16, (HeaderHeight - 18) / 2, 18, 18), 1.8);
            if (Search.Text.Length == 0)
            {
                Rect box = new(16 + 18 + 10 + 2, 0, Math.Max(0, _close.X - 10 - 44 - 2), HeaderHeight);
                WorkflowDraw.Text(dc, this, ControlText.Get("CommandPaletteDefaultPlaceholderText", _owner.PlaceholderText), Body, BodySize, box, Muted);
            }

            // The close button (ESC).
            WorkflowDraw.Fill(dc, _closeHot ? WorkflowDraw.Mix(Back, Muted, 0.12) : Back, _close, 4);
            WorkflowDraw.Stroke(dc, Border, _close, 4, 1);
            WorkflowDraw.Text(dc, this, ControlText.Get("CommandPaletteDefaultEscapeText", _owner.EscapeText), MetaFont, MetaSize, _close, Muted, WorkflowText.Center);
        }

        internal override void RenderContent(DrawingContext dc)
        {
            foreach ((string text, Rect bounds) in _headings)
            {
                WorkflowDraw.Text(dc, this, text, MetaFont, CategorySize, bounds, Muted);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                RenderRow(dc, _rows[i], i);
            }

            if (_empty is not null)
            {
                WorkflowDraw.Text(dc, this, _empty, Body, BodySize, _emptyBounds, Muted);
            }
        }

        internal override void RenderOverlay(DrawingContext dc, Size size)
        {
            Rect view = ContentViewport(size);
            double footerTop = view.Bottom;
            dc.DrawRectangle(WorkflowDraw.B(Separator), null, new Rect(1, footerTop, Math.Max(0, size.Width - 2), 1));
            WorkflowDraw.Text(dc, this, ControlText.Get("CommandPaletteDefaultKeyboardHelpText", _owner.KeyboardHelpText), MetaFont, MetaSize,
                new Rect(16, footerTop + 11, Math.Max(0, size.Width - 32), Math.Max(0, size.Height - footerTop - 20)), Muted, WorkflowText.Wrap);
        }

        private void RenderRow(DrawingContext dc, RowView row, int index)
        {
            PaletteCommand command = row.Command;
            bool enabled = command.Enabled;
            Rect r = row.Bounds;
            if (index == _selected)
            {
                WorkflowDraw.Fill(dc, SelectedBack, r, 7);
            }
            else if (IsHot(command) && enabled)
            {
                WorkflowDraw.Fill(dc, WorkflowDraw.Alpha(SelectedBack, 0.5), r, 7);
            }

            double opacity = enabled ? 1 : 0.45;
            Rect icon = new(r.X + 10, r.Y + ((r.Height - 18) / 2), 18, 18);
            if (WorkflowDraw.DrawIcon(dc, command.Icon, icon, WorkflowDraw.Alpha(IconColor, opacity), this))
            {
                // An SVG icon (tinted) or a bitmap.
            }
            else if (command.Icon.Length > 0)
            {
                Rect glyph = icon;
                glyph.Inflate(-1, -1);
                ActionCard.RenderFallbackIcon(dc, WorkflowDraw.Alpha(Mark, opacity), glyph);
            }
            else
            {
                WorkflowDraw.Ring(dc, WorkflowDraw.Alpha(Mark, opacity), icon, 1);
            }

            double textX = r.X + 10 + 18 + 10;
            double shortcutWidth = command.Shortcut.Length > 0 ? Math.Min(100, WorkflowDraw.Measure(this, command.Shortcut, MetaFont, MetaSize).Width + 2) : 0;
            double textWidth = Math.Max(1, r.Right - 10 - (shortcutWidth > 0 ? shortcutWidth + 10 : 0) - textX);
            double body = Line(Body, BodySize);
            double detail = Line(Body, DetailSize);
            double textHeight = body + (command.Description.Length > 0 ? 2 + detail : 0);
            double y = r.Y + ((r.Height - textHeight) / 2);
            WorkflowDraw.Text(dc, this, command.Text, Body, BodySize, new Rect(textX, y, textWidth, body), WorkflowDraw.Alpha(TextColor, opacity));
            if (command.Description.Length > 0)
            {
                WorkflowDraw.Text(dc, this, command.Description, Body, DetailSize, new Rect(textX, y + body + 2, textWidth, detail), WorkflowDraw.Alpha(Muted, opacity));
            }

            if (shortcutWidth > 0)
            {
                WorkflowDraw.Text(dc, this, command.Shortcut, MetaFont, MetaSize, new Rect(r.Right - 10 - shortcutWidth, r.Y, shortcutWidth, r.Height), WorkflowDraw.Alpha(Muted, opacity), WorkflowText.Right);
            }
        }

        // Mouse: the ESC button is outside the scrolled list.

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hot = _close.Contains(e.GetPosition(this));
            if (hot != _closeHot)
            {
                _closeHot = hot;
                Cursor = hot ? Cursors.Hand : null;
                InvalidateVisual();
            }
        }

        internal override bool OnContentMouseDown(Point point, MouseButtonEventArgs e)
        {
            if (_close.Contains(point))
            {
                _owner.ProcessClose();
                return true;
            }

            return false;
        }
    }
}
