// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  Shows a group of panes: a caption with buttons and tabs at the bottom for tool panes, tabs at the top for documents.
///  It is also what slides out from the edge. Only the tabs that fit are made, and only panes that were shown once are in
///  the visual tree; those stay there, so that going to another tab and back loads nothing again.
/// </summary>
internal sealed class DockGroupView : DockPart
{
    internal enum Part
    {
        None,
        Tab,
        Caption,
    }

    internal readonly record struct Hit(Part Part, DockPane? Pane = null);

    private const double OverflowWidth = 24;
    private const double MinimumTab = 32;

    private readonly TextBlock _title = NewText();
    private readonly DockButton _menu = new(DockGlyph.Menu, "Menu");
    private readonly DockButton _pin;
    private readonly DockButton _close = new(DockGlyph.Close, "Close");
    private readonly DockButton _overflow = new(DockGlyph.Overflow, "AllTabs");
    private readonly Dictionary<DockPane, DockTab> _made = [];
    private readonly Dictionary<DockPane, DockPaneHost> _hosts = [];
    private readonly List<Rect> _tabs = [];
    private readonly bool _flyout;
    private double _captionHeight, _tabHeight;
    private int _first;
    private Hit _pressed;
    private Point _pressedAt;
    private DockPane? _reordered;

    internal DockGroupView(DockWorkspace workspace, DockGroupNode node, bool flyout = false)
    {
        Workspace = workspace;
        Node = node;
        _flyout = flyout;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        _pin = new DockButton(flyout ? DockGlyph.Unpin : DockGlyph.Pin, flyout ? "Pin" : "AutoHide");
        _menu.Click += (_, _) => WithSelected(p => Workspace.ShowPaneMenu(p, _menu));
        _pin.Click += (_, _) => WithSelected(p =>
        {
            if (_flyout)
            {
                Workspace.PinGroup(p);
            }
            else
            {
                Workspace.AutoHideGroup(Node);
            }
        });
        _close.Click += (_, _) => WithSelected(p => Workspace.Close(p));
        _overflow.Click += (_, _) => Workspace.ShowTabList(this, _overflow);
        foreach (UIElement part in (UIElement[])[_title, _menu, _pin, _close, _overflow])
        {
            Children.Add(part);
        }

        OnPaletteChanged();
    }

    internal DockWorkspace Workspace { get; }

    internal DockGroupNode Node { get; }

    protected override bool FollowsDirection => true;

    /// <summary>The surface it is on; null while it slides out from the edge.</summary>
    internal DockSurface? Surface => Parent as DockSurface;

    internal bool IsFlyout => _flyout;

    internal bool IsActive => Workspace.ActivePane is { } active && active.Group == Node;

    internal double CaptionHeight => _captionHeight;

    internal DockButton MenuButton => _menu;

    internal DockButton PinButton => _pin;

    internal DockButton CloseButton => _close;

    internal DockButton OverflowButton => _overflow;

    /// <summary>The bounds of the tabs, in the order of the panes; empty for those that do not fit.</summary>
    internal IReadOnlyList<Rect> Tabs => _tabs;

    /// <summary>Whether some tabs do not fit; the button at the end lists all.</summary>
    internal bool Overflows { get; private set; }

    /// <summary>The tabs that are made: those that fit.</summary>
    internal IReadOnlyDictionary<DockPane, DockTab> MadeTabs => _made;

    /// <summary>The strip with the tabs.</summary>
    internal Rect TabStrip => new(0, Node.IsDocuments ? 0 : Math.Max(0, RenderSize.Height - _tabHeight), RenderSize.Width, _tabHeight);

    private void WithSelected(Action<DockPane> action)
    {
        if (Node.Selected is { } pane)
        {
            action(pane);
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Layout
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>The panes of the group changed: takes the selected one in and shows it.</summary>
    internal void Sync()
    {
        foreach ((DockPane pane, DockPaneHost host) in _hosts.ToArray())
        {
            if (host.IsReleased || pane.Group != Node)
            {
                host.Release();
                Children.Remove(host);
                _hosts.Remove(pane);
            }
        }

        if (Node.Selected is { } selected && !_hosts.ContainsKey(selected))
        {
            DockPaneHost host = new(selected);
            _hosts.Add(selected, host);
            Children.Add(host);
        }

        foreach ((DockPane pane, DockPaneHost host) in _hosts)
        {
            host.Visibility = pane == Node.Selected ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach ((DockPane pane, DockTab tab) in _made.ToArray())
        {
            if (pane.Group != Node)
            {
                _made.Remove(pane);
                Children.Remove(tab);
            }
        }

        SyncParts();
    }

    /// <summary>The titles, the pictures, the buttons, or which pane is the active one.</summary>
    internal void SyncParts()
    {
        DockPane? selected = Node.Selected;
        bool caption = !Node.IsDocuments && selected is not null;
        _title.Text = caption ? selected!.Text : string.Empty;
        _menu.Visibility = Shown(caption);
        _pin.Visibility = Shown(caption && (_flyout || (Surface is { FloatingWindow: null } && selected!.Allows(DockPlaces.AutoHide))));
        _close.Visibility = Shown(caption && selected!.CanClose);
        foreach (DockTab tab in _made.Values)
        {
            tab.Sync();
        }

        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();

        static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Lets go of all panes: the group is gone or moves to another surface.</summary>
    internal void Discard()
    {
        foreach (DockPaneHost host in _hosts.Values)
        {
            host.Release();
        }

        _hosts.Clear();
        _made.Clear();
        (Parent as Panel)?.Children.Remove(this);
        Children.Clear();
    }

    protected override void OnPaletteChanged()
    {
        _title.Foreground = Brush(Palette.Text);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Size size = new(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, double.IsFinite(availableSize.Height) ? availableSize.Height : 0);
        Size endless = new(double.PositiveInfinity, double.PositiveInfinity);
        foreach (UIElement part in (UIElement[])[_menu, _pin, _close, _overflow])
        {
            part.Measure(endless);
        }

        if (Node.IsDocuments)
        {
            _captionHeight = 0;
        }
        else
        {
            _title.Measure(new Size(TitleRoom(size.Width), double.PositiveInfinity));
            _captionHeight = Math.Ceiling(Math.Max(_title.DesiredSize.Height, DockButton.Extent)) + 6;
        }

        ArrangeTabs(size.Width);
        _overflow.Visibility = Overflows ? Visibility.Visible : Visibility.Hidden;
        Size content = ContentBounds(size).Size;
        foreach (DockPaneHost host in _hosts.Values)
        {
            host.Measure(content);
        }

        return default;
    }

    /// <summary>The width that the buttons leave to the title.</summary>
    private double TitleRoom(double width)
    {
        int buttons = ((DockButton[])[_close, _pin, _menu]).Count(b => b.Visibility == Visibility.Visible);
        return Math.Max(0, width - 12 - buttons * (DockButton.Extent + 2));
    }

    /// <summary>Where the selected pane is, inside the border.</summary>
    private Rect ContentBounds(Size size)
    {
        double top = Node.IsDocuments ? _tabHeight + 1 : _captionHeight;
        double bottom = Node.IsDocuments ? 1 : _tabHeight + 1;
        return new Rect(Math.Min(1, size.Width), Math.Min(top, size.Height), Math.Max(0, size.Width - 2), Math.Max(0, size.Height - top - bottom));
    }

    private DockTab TabFor(DockPane pane)
    {
        if (!_made.TryGetValue(pane, out DockTab? tab))
        {
            _made.Add(pane, tab = new DockTab(this, pane));
            Children.Add(tab);
        }

        return tab;
    }

    private double WidthOf(int index)
    {
        DockTab tab = TabFor(Node.Panes[index]);
        tab.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return tab.DesiredSize.Width;
    }

    /// <summary>Which tabs fit, and where they are. Makes only these: a thousand documents cost no more than ten.</summary>
    private void ArrangeTabs(double width)
    {
        _tabs.Clear();
        Overflows = false;
        int count = Node.Panes.Count;
        if (count == 0 || (!Node.IsDocuments && count == 1))
        {
            // The empty document area keeps the height, so that nothing jumps when a document opens.
            _tabHeight = 0;
            RemoveTabsExcept(1, 0);
            return;
        }

        double available = Math.Max(0, width - 2);
        int selected = Math.Max(0, Node.Selected is null ? 0 : Node.Panes.IndexOf(Node.Selected));
        double[] widths = new double[count];
        Array.Fill(widths, -1);
        double Width(int i) => widths[i] >= 0 ? widths[i] : widths[i] = WidthOf(i);

        int first = 0, last = count - 1;
        double sum = 0;
        bool share = !Node.IsDocuments && available / count >= MinimumTab;
        for (int i = 0; i < count && (sum <= available || share); i++)
        {
            sum += Width(i);
        }

        if (sum > available && share)
        {
            // Tool tabs share the width, so that all stay in reach.
            double each = available / count;
            double spare = widths.Sum(w => Math.Max(0, each - w));
            int wide = widths.Count(w => w > each);
            for (int i = 0; i < count; i++)
            {
                widths[i] = Math.Min(widths[i], Math.Floor(each + spare / Math.Max(1, wide)));
            }

            sum = widths.Sum();
        }

        if (sum > available)
        {
            Overflows = true;
            available = Math.Max(0, available - OverflowWidth);

            // From the tab that was the first, as far as the selected one stays in sight.
            first = Math.Clamp(_first, 0, selected);
            double used = Width(selected);
            int from = selected;
            while (from > first && used + Width(from - 1) <= available)
            {
                used += Width(--from);
            }

            first = from;
            last = selected;
            while (last + 1 < count && used + Width(last + 1) <= available)
            {
                used += Width(++last);
            }

            while (first > 0 && used + Width(first - 1) <= available)
            {
                used += Width(--first);
            }
        }

        _first = first;
        RemoveTabsExcept(first, last);
        double height = 0;
        for (int i = first; i <= last; i++)
        {
            height = Math.Max(height, TabFor(Node.Panes[i]).DesiredSize.Height);
        }

        _tabHeight = height + (Node.IsDocuments ? 12 : 8);
        double x = 1;
        for (int i = 0; i < count; i++)
        {
            if (i < first || i > last)
            {
                _tabs.Add(Rect.Empty);
                continue;
            }

            double w = Math.Min(widths[i], Math.Max(0, available + 1 - x));
            TabFor(Node.Panes[i]).Measure(new Size(w, double.PositiveInfinity));
            _tabs.Add(new Rect(x, 0, w, _tabHeight));
            x += w;
        }
    }

    private void RemoveTabsExcept(int first, int last)
    {
        if (_made.Count == 0 || _made.Count == last - first + 1)
        {
            return;
        }

        HashSet<DockPane> kept = first > last ? [] : [.. Node.Panes.GetRange(first, last - first + 1)];
        foreach ((DockPane pane, DockTab tab) in _made.ToArray())
        {
            if (!kept.Contains(pane))
            {
                _made.Remove(pane);
                Children.Remove(tab);
            }
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = finalSize.Width - 4;
        foreach (DockButton button in (DockButton[])[_close, _pin, _menu])
        {
            if (button.Visibility == Visibility.Visible)
            {
                x -= DockButton.Extent;
                button.Arrange(new Rect(x, (_captionHeight - DockButton.Extent) / 2, DockButton.Extent, DockButton.Extent));
                x -= 2;
            }
        }

        double room = Node.IsDocuments ? 0 : TitleRoom(finalSize.Width);
        _title.Arrange(new Rect(8, 0, room, _captionHeight));

        double top = Node.IsDocuments ? 0 : Math.Max(0, finalSize.Height - _tabHeight);
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (!_tabs[i].IsEmpty)
            {
                // One over the border, so that the selected tab and the content are one area.
                _tabs[i] = new Rect(_tabs[i].X, top, _tabs[i].Width, _tabHeight);
                TabFor(Node.Panes[i]).Arrange(new Rect(_tabs[i].X, Math.Max(0, Node.IsDocuments ? 0 : top - 1), _tabs[i].Width, _tabHeight + 1));
            }
        }

        _overflow.Arrange(Overflows ? new Rect(Math.Max(0, finalSize.Width - OverflowWidth), top + (_tabHeight - DockButton.Extent) / 2, DockButton.Extent, DockButton.Extent) : new Rect(0, 0, 0, 0));
        Rect content = ContentBounds(finalSize);
        foreach (DockPaneHost host in _hosts.Values)
        {
            host.Arrange(content);
        }

        return finalSize;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Mouse. The view has it for its caption and its tabs, so that a drag goes on when they change under it.
    // ------------------------------------------------------------------------------------------------------------

    internal Hit HitTest(Point p)
    {
        if (p.X < 0 || p.X >= RenderSize.Width || p.Y < 0 || p.Y >= RenderSize.Height)
        {
            return default;
        }

        if (p.Y < _captionHeight)
        {
            return new Hit(Part.Caption, Node.Selected);
        }

        if (!TabStrip.Contains(p))
        {
            return default;
        }

        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].Contains(p))
            {
                return new Hit(Part.Tab, Node.Panes[i]);
            }
        }

        // The empty part of the strip moves the whole group.
        return new Hit(Part.Caption, Node.Selected);
    }

    /// <summary>The place in the tabs for a pane dropped at a point, or -1 when it is not over them.</summary>
    internal int DropIndex(Point p)
    {
        if (_tabHeight == 0 || !TabStrip.Contains(p))
        {
            return -1;
        }

        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].Contains(p))
            {
                return i + (p.X < _tabs[i].X + _tabs[i].Width / 2 ? 0 : 1);
            }
        }

        return Node.Panes.Count;
    }

    /// <summary>Whether a mouse event is for the caption or the tabs, not for the content or a button.</summary>
    private bool IsMine(MouseEventArgs e, out Hit hit)
    {
        hit = e.OriginalSource is DependencyObject source && (source == this || IsTab(source)) ? HitTest(e.GetPosition(this)) : default;
        return hit.Part != Part.None;

        bool IsTab(DependencyObject? element)
        {
            while (element is Visual and not (DockButton or DockPaneHost) && element != this)
            {
                if (element is DockTab)
                {
                    return true;
                }

                element = VisualTreeHelper.GetParent(element);
            }

            return false;
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (Workspace.Drag is { } drag)
        {
            drag.Cancel();
            e.Handled = true;
            return;
        }

        if (e.Handled || !IsMine(e, out Hit hit))
        {
            return;
        }

        e.Handled = true;
        _reordered = null;
        switch (e.ChangedButton)
        {
            case MouseButton.Left when e.ClickCount == 2 && !_flyout:
                _pressed = default;
                Workspace.ToggleFloating(hit is { Part: Part.Tab, Pane: { } one } ? [one] : [.. Node.Panes]);
                break;
            case MouseButton.Left:
                // First the pane, whose way to the front can take the capture away.
                if (hit.Pane is { } pane)
                {
                    Workspace.Activate(pane);
                }

                if (Workspace.IsAncestorOrFloating(this) && CaptureMouse())
                {
                    _pressed = hit;
                    _pressedAt = e.GetPosition(this);
                }

                break;
            case MouseButton.Middle:
                _pressed = hit;
                break;
            case MouseButton.Right when hit.Pane is { } under:
                Workspace.Activate(under);
                break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Workspace.Drag is { } drag && drag.Source == this)
        {
            drag.Move();
            e.Handled = true;
        }
        else if (_pressed.Part != Part.None && e.LeftButton == MouseButtonState.Pressed && IsMouseCaptured)
        {
            MovePressed(e.GetPosition(this));
            e.Handled = true;
        }
    }

    private void MovePressed(Point p)
    {
        if (_reordered is null && Math.Abs(p.X - _pressedAt.X) <= SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _pressedAt.Y) <= SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        Rect strip = TabStrip;
        if (_pressed.Part == Part.Tab && p.X >= strip.X && p.X < strip.Right && p.Y >= strip.Y - 8 && p.Y < strip.Bottom + 8 && Node.Panes.Count > 1)
        {
            // Along the strip the tabs change places.
            DockPane? pane = _reordered ?? _pressed.Pane;
            if (pane is null || !Node.Panes.Contains(pane))
            {
                return;
            }

            _reordered = pane;
            int from = Node.Panes.IndexOf(pane);
            for (int i = 0; i < _tabs.Count; i++)
            {
                Rect tab = _tabs[i];
                if (i == from || tab.IsEmpty || _tabs[from].IsEmpty || p.X < tab.X || p.X >= tab.Right)
                {
                    continue;
                }

                // Only when it then lies under the mouse: a wide tab would jump back and forth otherwise.
                double width = _tabs[from].Width;
                if (tab.X > _tabs[from].X ? p.X >= tab.Right - width : p.X < tab.X + width)
                {
                    Node.Panes.RemoveAt(from);
                    Node.Panes.Insert(i, pane);
                    InvalidateMeasure();
                    UpdateLayout();
                    Workspace.NoteLayoutChanged();
                }

                break;
            }

            return;
        }

        DockPane[] panes = _pressed.Part == Part.Caption ? [.. Node.Panes] : (_reordered ?? _pressed.Pane) is { } moved && Node.Panes.Contains(moved) ? [moved] : [];
        _pressed = default;
        _reordered = null;
        if (panes.Length > 0 && !_flyout)
        {
            Workspace.StartDrag(this, panes, wholeWindow: Surface is { FloatingWindow: not null } surface && surface.Groups.Sum(g => g.Panes.Count) == panes.Length, _pressedAt);
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (Workspace.Drag is { } drag && drag.Source == this)
        {
            e.Handled = true;
            if (e.ChangedButton == MouseButton.Left)
            {
                drag.Move();
                drag.Drop();
            }

            return;
        }

        Hit pressed = _pressed;
        _pressed = default;
        _reordered = null;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (e.Handled || !IsMine(e, out Hit hit))
        {
            return;
        }

        if (e.ChangedButton == MouseButton.Right && hit.Pane is { } target)
        {
            e.Handled = true;
            Workspace.ShowPaneMenu(target, null);
        }
        else if (e.ChangedButton == MouseButton.Middle && hit == pressed && hit is { Part: Part.Tab, Pane: { CanClose: true } closed })
        {
            e.Handled = true;
            Workspace.Close(closed);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource == this && !IsMouseCaptured)
        {
            _pressed = default;
            _reordered = null;
            if (Workspace.Drag is { } drag && drag.Source == this)
            {
                drag.Cancel();
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Painting
    // ------------------------------------------------------------------------------------------------------------

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        DockPalette palette = Palette;
        Rect all = new(RenderSize);
        double top = Node.IsDocuments ? _tabHeight : 0, bottom = Node.IsDocuments ? 0 : _tabHeight;
        g.DrawRectangle(Brush(palette.Back), null, all);
        Rect body = new(0, Math.Min(top, all.Height), all.Width, Math.Max(0, all.Height - top - bottom));
        g.DrawRectangle(Brush(palette.Content), null, body);
        if (_captionHeight > 0)
        {
            g.DrawRectangle(Brush(IsActive ? palette.ActiveCaption : palette.Caption), null, new Rect(0, 0, all.Width, Math.Min(_captionHeight, all.Height)));
        }

        DrawBorder(g, palette.Border, body);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DockGroupAutomationPeer(this);
}
