// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A drag of panes with the mouse. Nothing changes until they are dropped: the place they would take is shown, and Escape
///  or another mouse button ends it. A floating window moves with the mouse and goes back when the drag is cancelled.
/// </summary>
internal sealed class DockDrag
{
    internal enum Action
    {
        Tab,
        Beside,
        Edge,
    }

    internal sealed record Target(DockSurface Surface, DockGroupNode? Group, Action Action, DockEdge Edge, int Index, Rect Preview);

    internal sealed record Guide(Rect Bounds, Target Target);

    private readonly DockWorkspace _workspace;
    private readonly DockFloatingWindow? _window;
    private readonly Rect _windowStart;
    private readonly Vector _grab;
    private readonly DockOverlay _overlay;
    private readonly Popup? _label;
    private readonly List<Popup> _popups = [];
    private DockSurface? _surface;
    private DockGroupNode? _group;
    private bool _ended;

    internal DockDrag(DockWorkspace workspace, FrameworkElement source, DockPane[] panes, bool wholeWindow, Point pressed)
    {
        _workspace = workspace;
        Source = source;
        Panes = panes;
        _overlay = new DockOverlay();
        if (wholeWindow && workspace.WindowOf(panes[0]) is { Maximized: false } window)
        {
            _window = window;
            _windowStart = window.Bounds;
            _grab = DockScreen.ToScreen(source, pressed) - window.Bounds.TopLeft;
        }
        else
        {
            _label = NewLabel(workspace, panes);
        }

        source.CaptureMouse();
        Mouse.OverrideCursor = Cursors.SizeAll;
    }

    /// <summary>The element that has the mouse.</summary>
    internal FrameworkElement Source { get; }

    internal DockPane[] Panes { get; }

    internal Target? Current { get; private set; }

    internal IReadOnlyList<Guide> Guides => _overlay.Guides;

    internal DockSurface? OverSurface => _surface;

    private static Popup NewLabel(DockWorkspace workspace, DockPane[] panes)
    {
        DockPalette palette = DockPalette.Of(workspace);
        TextBlock text = DockPart.NewText();
        text.Text = panes.Length == 1 ? panes[0].Text : $"{panes[0].Text} (+{panes.Length - 1})";
        text.Foreground = DockPart.Brush(palette.Text);
        text.FontFamily = workspace.FontFamily;
        text.FontSize = workspace.FontSize;
        text.MaxWidth = 300;
        return new Popup
        {
            AllowsTransparency = true,
            IsHitTestVisible = false,
            Placement = PlacementMode.Relative,
            StaysOpen = true,
            Focusable = false,
            Child = new Border
            {
                Style = null,
                Child = text,
                Padding = new Thickness(9, 5, 9, 5),
                Background = DockPart.Brush(palette.Content),
                BorderBrush = DockPart.Brush(palette.Accent),
                BorderThickness = new Thickness(1),
                Opacity = 0.95,
            },
        };
    }

    internal void Move()
    {
        if (_ended)
        {
            return;
        }

        Point local = Mouse.GetPosition(Source);
        if (_window is not null)
        {
            // Where the mouse is on the screen, before the window under it moves.
            Point p = DockScreen.ToScreen(Source, local) - _grab;
            _window.Bounds = new Rect(new Point(Math.Round(p.X), Math.Round(p.Y)), _windowStart.Size);
        }

        Point device = Source.PointToScreen(Mouse.GetPosition(Source));
        DockSurface? surface = (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? null : SurfaceAt(device);
        DockGroupNode? group = null;
        Point at = default;
        if (surface is not null)
        {
            at = surface.PointFromScreen(device);
            group = surface.Groups.FirstOrDefault(g => g.IsShown && g.Bounds.Contains(at));
        }

        if (surface != _surface || group != _group)
        {
            _surface = surface;
            _group = group;
            ShowGuides(surface, surface is null ? [] : BuildGuides(surface, group));
        }

        Target? target = null;
        if (surface is not null)
        {
            target = _overlay.Guides.FirstOrDefault(g => g.Bounds.Contains(at))?.Target;
            if (target is null && group?.View is { } view && view.DropIndex(surface.TranslatePoint(at, view)) is int index and >= 0 && CanTab(group))
            {
                target = new Target(surface, group, Action.Tab, default, index, group.Bounds);
            }
        }

        Current = target;
        _overlay.Current = target;
        foreach (Popup popup in _popups)
        {
            ((DockOverlay)popup.Child).Current = target;
        }

        if (_label is not null)
        {
            _label.PlacementTarget = Source;
            Point mouse = Mouse.GetPosition(Source);
            // A mirrored element counts from its right side, a popup never does.
            _label.HorizontalOffset = (Source.FlowDirection == FlowDirection.RightToLeft ? Source.ActualWidth - mouse.X : mouse.X) + 14;
            _label.VerticalOffset = mouse.Y + 18;
            _label.IsOpen = true;
        }
    }

    /// <summary>Shows the guides over a surface; while a window is dragged, which lies over it, also in small windows on top.</summary>
    private void ShowGuides(DockSurface? surface, List<Guide> guides)
    {
        foreach (Popup popup in _popups)
        {
            popup.IsOpen = false;
        }

        _popups.Clear();
        _overlay.Guides = guides;
        if (VisualTreeHelper.GetParent(_overlay) is Panel old && old != surface)
        {
            old.Children.Remove(_overlay);
        }

        if (surface is null)
        {
            return;
        }

        if (VisualTreeHelper.GetParent(_overlay) is null)
        {
            Panel.SetZIndex(_overlay, 1);
            surface.Children.Add(_overlay);
        }

        if (_window is null)
        {
            return;
        }

        foreach (IGrouping<object, Guide> part in guides.GroupBy(g => g.Target.Action == Action.Edge ? (object)g.Target.Edge : "middle"))
        {
            Rect bounds = part.Aggregate(Rect.Empty, (r, g) => Rect.Union(r, g.Bounds));
            Popup popup = new()
            {
                PlacementTarget = surface,
                Placement = PlacementMode.Relative,
                HorizontalOffset = bounds.X,
                VerticalOffset = bounds.Y,
                AllowsTransparency = true,
                IsHitTestVisible = false,
                StaysOpen = true,
                Focusable = false,
                Child = new DockOverlay { Guides = [.. part], Origin = bounds.TopLeft, Width = bounds.Width, Height = bounds.Height, HasPreview = false },
            };
            popup.Child.SetValue(DockPalette.CurrentProperty, DockPalette.Of(_workspace));
            _popups.Add(popup);
            popup.IsOpen = true;
        }
    }

    private DockSurface? SurfaceAt(Point device)
    {
        foreach (DockFloatingWindow window in _workspace.FloatingWindows.Reverse())
        {
            if (window != _window && Contains(window.Frame))
            {
                return Contains(window.Surface) ? window.Surface : null;
            }
        }

        return Contains(_workspace.Surface) ? _workspace.Surface : null;

        bool Contains(FrameworkElement element) => element.IsVisible && PresentationSource.FromVisual(element) is not null && new Rect(element.RenderSize).Contains(element.PointFromScreen(device));
    }

    // ------------------------------------------------------------------------------------------------------------
    // What is allowed
    // ------------------------------------------------------------------------------------------------------------

    private bool All(DockPlaces place) => Array.TrueForAll(Panes, p => p.Allows(place));

    private bool HasDocument => Array.Exists(Panes, p => p.Kind == DockPaneKind.Document);

    private static DockPlaces PlaceOf(DockEdge edge) => edge switch
    {
        DockEdge.Left => DockPlaces.Left,
        DockEdge.Top => DockPlaces.Top,
        DockEdge.Right => DockPlaces.Right,
        _ => DockPlaces.Bottom,
    };

    /// <summary>Whether the panes may be in the place where a group is.</summary>
    private bool CanJoin(DockSurface surface, DockGroupNode group)
    {
        if (HasDocument && !group.IsDocuments)
        {
            return false;
        }

        if (surface.FloatingWindow is not null)
        {
            return All(DockPlaces.Floating);
        }

        return group.IsDocuments ? All(DockPlaces.Documents) : _workspace.EdgeOf(group) is not { } edge || All(PlaceOf(edge));
    }

    /// <summary>Whether nothing else is in the group: then it is where the panes are already.</summary>
    private bool IsOwn(DockGroupNode group) => group.Panes.Count > 0 && group.Panes.TrueForAll(p => Panes.Contains(p));

    private bool CanTab(DockGroupNode group) => _surface is { } surface && CanJoin(surface, group) && !IsOwn(group);

    private bool CanBeside(DockSurface surface, DockGroupNode group, DockEdge edge)
    {
        if (IsOwn(group))
        {
            return false;
        }

        // A tool pane beside documents is at that edge of them; a document there starts another group of documents.
        bool toolBesideDocuments = group.IsDocuments && !HasDocument && surface.FloatingWindow is null;
        return toolBesideDocuments ? All(PlaceOf(edge)) : CanJoin(surface, group) && !(group.IsPermanent && group.Panes.Count == 0);
    }

    private List<Guide> BuildGuides(DockSurface surface, DockGroupNode? group)
    {
        const double size = DockOverlay.GuideSize, gap = 4, margin = 10;
        List<Guide> guides = [];
        Rect all = new(surface.RenderSize);
        if (group is not null)
        {
            // In the middle of the group, but not over the guides at the edges of the surface.
            double reach = size * 3 / 2 + gap + margin + size + 6;
            double x = Math.Round(Math.Clamp(group.Bounds.X + group.Bounds.Width / 2, Math.Min(reach, all.Width / 2), Math.Max(all.Width - reach, all.Width / 2)) - size / 2);
            double y = Math.Round(Math.Clamp(group.Bounds.Y + group.Bounds.Height / 2, Math.Min(reach, all.Height / 2), Math.Max(all.Height - reach, all.Height / 2)) - size / 2);
            if (CanTab(group))
            {
                guides.Add(new Guide(new Rect(x, y, size, size), new Target(surface, group, Action.Tab, default, -1, group.Bounds)));
            }

            foreach (DockEdge edge in Enum.GetValues<DockEdge>())
            {
                if (CanBeside(surface, group, edge))
                {
                    (int dx, int dy) = Direction(edge);
                    guides.Add(new Guide(new Rect(x + dx * (size + gap), y + dy * (size + gap), size, size),
                        new Target(surface, group, Action.Beside, edge, -1, Slice(group.Bounds, edge, group.IsDocuments && !HasDocument ? Extent(edge) : 0))));
                }
            }
        }

        if (surface.FloatingWindow is null && !HasDocument)
        {
            foreach (DockEdge edge in Enum.GetValues<DockEdge>())
            {
                if (All(PlaceOf(edge)))
                {
                    double middleX = Math.Round((all.Width - size) / 2), middleY = Math.Round((all.Height - size) / 2);
                    Rect bounds = edge switch
                    {
                        DockEdge.Left => new Rect(margin, middleY, size, size),
                        DockEdge.Right => new Rect(all.Right - margin - size, middleY, size, size),
                        DockEdge.Top => new Rect(middleX, margin, size, size),
                        _ => new Rect(middleX, all.Bottom - margin - size, size, size),
                    };
                    guides.Add(new Guide(bounds, new Target(surface, null, Action.Edge, edge, -1, Slice(all, edge, Extent(edge)))));
                }
            }
        }

        return guides;
    }

    internal static (int X, int Y) Direction(DockEdge edge) => edge switch
    {
        DockEdge.Left => (-1, 0),
        DockEdge.Right => (1, 0),
        DockEdge.Top => (0, -1),
        _ => (0, 1),
    };

    private double Extent(DockEdge edge) => DockTree.IsSideBySide(edge) ? Panes[0].PaneSize.Width : Panes[0].PaneSize.Height;

    /// <summary>The part of an area that the panes would take.</summary>
    private static Rect Slice(Rect area, DockEdge edge, double extent)
    {
        double space = DockTree.IsSideBySide(edge) ? area.Width : area.Height;
        double half = Math.Max(DockSurface.MinimumGroupSize, (space - DockSurface.SplitterSize) / 2);
        extent = extent <= 0 ? half : Math.Min(extent, Math.Max(half, space - 2 * DockSurface.MinimumGroupSize));
        extent = Math.Min(extent, space);
        return edge switch
        {
            DockEdge.Left => new Rect(area.X, area.Y, extent, area.Height),
            DockEdge.Right => new Rect(area.Right - extent, area.Y, extent, area.Height),
            DockEdge.Top => new Rect(area.X, area.Y, area.Width, extent),
            _ => new Rect(area.X, area.Bottom - extent, area.Width, extent),
        };
    }

    // ------------------------------------------------------------------------------------------------------------
    // The end
    // ------------------------------------------------------------------------------------------------------------

    internal void Drop()
    {
        if (_ended)
        {
            return;
        }

        Target? target = Current;
        Point mouse = DockScreen.ToScreen(Source, Mouse.GetPosition(Source));
        Size view = Source.RenderSize;
        End();
        DockPane active = Array.Find(Panes, p => p.IsActive) ?? Panes[0];
        switch (target)
        {
            case { Action: Action.Tab, Group: { } group }:
                _workspace.MoveToTabs(Panes, group, target.Index);
                break;
            case { Action: Action.Beside, Group: { } group }:
                _workspace.MoveBeside(Panes, _window, group, target.Edge, 0);
                break;
            case { Action: Action.Edge }:
                _workspace.MoveToEdge(Panes, _window, target.Edge);
                break;
            case null when _window is null && All(DockPlaces.Floating):
                Rect last = Panes[0].FloatingBounds;
                Size size = last.IsEmpty ? new Size(Math.Max(220, Math.Round(view.Width)), Math.Clamp(Math.Round(view.Height), 180, 480)) : last.Size;
                _workspace.FloatPanes(Panes, new Rect(Math.Round(mouse.X - Math.Min(80, size.Width / 3)), Math.Round(mouse.Y - 12), size.Width, size.Height));
                break;
            case null when _window is { } window:
                // Dropped where its bar cannot be reached any more: back onto the screen.
                window.Bounds = DockScreen.OnScreen(window.Bounds);
                break;
        }

        if (active.Workspace == _workspace)
        {
            _workspace.Activate(active);
        }
    }

    internal void Cancel()
    {
        if (_ended)
        {
            return;
        }

        End();
        if (_window is not null)
        {
            _window.Bounds = _windowStart;
        }
    }

    private void End()
    {
        _ended = true;
        _workspace.EndDrag();
        Mouse.OverrideCursor = null;
        Source.ReleaseMouseCapture();
        ShowGuides(null, []);
        if (_label is not null)
        {
            _label.IsOpen = false;
        }
    }
}

/// <summary>Shows the guides and the place the panes would take, over a surface.</summary>
internal sealed class DockOverlay : DockPart
{
    internal const double GuideSize = 34;
    private IReadOnlyList<DockDrag.Guide> _guides = [];
    private DockDrag.Target? _current;

    internal DockOverlay()
    {
        IsHitTestVisible = false;
        FlowDirection = FlowDirection.LeftToRight;
    }

    internal bool HasPreview { get; init; } = true;

    /// <summary>The point of the surface that is its corner.</summary>
    internal Point Origin { get; init; }

    internal IReadOnlyList<DockDrag.Guide> Guides
    {
        get => _guides;
        set
        {
            _guides = value;
            InvalidateVisual();
        }
    }

    internal DockDrag.Target? Current
    {
        set
        {
            if (_current != value)
            {
                _current = value;
                InvalidateVisual();
            }
        }
    }

    protected override void OnRender(DrawingContext g)
    {
        DockPalette palette = Palette;
        g.PushTransform(new TranslateTransform(-Origin.X, -Origin.Y));
        if (HasPreview && _current is { } target)
        {
            Rect r = target.Preview;
            r.Inflate(-Math.Min(1, r.Width / 2), -Math.Min(1, r.Height / 2));
            g.DrawRoundedRectangle(Brush(palette.Preview), Pen(palette.Accent, 2), r, 4, 4);
        }

        foreach (DockDrag.Guide guide in _guides)
        {
            bool hot = guide.Target == _current;
            Rect r = new(guide.Bounds.X + 0.5, guide.Bounds.Y + 0.5, guide.Bounds.Width - 1, guide.Bounds.Height - 1);
            g.DrawRoundedRectangle(Brush(hot ? palette.Accent : palette.Content), Pen(hot ? palette.Accent : palette.Border), r, 5, 5);
            Color ink = hot ? palette.AccentText : palette.Accent;

            // A small window, with the part that the panes would take filled.
            Rect box = r;
            box.Inflate(-8, -8);
            g.DrawRectangle(null, Pen(ink, 1.4), box);
            Rect part = guide.Target.Action == DockDrag.Action.Tab ? new Rect(box.X, box.Y, box.Width / 2, 4) : guide.Target.Edge switch
            {
                DockEdge.Left => new Rect(box.X, box.Y, box.Width / 2, box.Height),
                DockEdge.Right => new Rect(box.X + box.Width / 2, box.Y, box.Width / 2, box.Height),
                DockEdge.Top => new Rect(box.X, box.Y, box.Width, box.Height / 2),
                _ => new Rect(box.X, box.Y + box.Height / 2, box.Width, box.Height / 2),
            };
            g.DrawRectangle(Brush(ink), null, part);
        }

        g.Pop();
    }
}

public partial class DockWorkspace
{
    /// <param name="source">The element that has the mouse.</param>
    /// <param name="panes">What is dragged.</param>
    /// <param name="wholeWindow">Whether that is all of a floating window, which then moves with the mouse.</param>
    /// <param name="pressed">Where the button was pressed, in the source.</param>
    internal void StartDrag(FrameworkElement source, DockPane[] panes, bool wholeWindow, Point pressed)
    {
        if (!AllowDragging || Drag is not null || panes.Length == 0 || Array.Exists(panes, p => p.AllowedPlaces == DockPlaces.None))
        {
            source.ReleaseMouseCapture();
            return;
        }

        CloseFlyout();
        Drag = new DockDrag(this, source, panes, wholeWindow, pressed);
        Drag.Move();
    }

    internal void EndDrag() => Drag = null;
}
