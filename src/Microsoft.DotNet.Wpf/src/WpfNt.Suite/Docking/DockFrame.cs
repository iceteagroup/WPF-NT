// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  What a <see cref="DockWorkspace"/> consists of: the surface, the buttons at the edges, the pane that slid out and the
///  list of Ctrl+Tab over them. It is always from left to right, as the edges are physical.
/// </summary>
internal sealed class DockFrame : DockPart
{
    private readonly DockWorkspace _workspace;
    private readonly TextBlock _empty = NewText();

    internal DockFrame(DockWorkspace workspace)
    {
        _workspace = workspace;
        FlowDirection = FlowDirection.LeftToRight;
        ClipToBounds = true;
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(workspace.Surface);
        Children.Add(_empty);
        foreach (DockEdgeStrip strip in workspace.Strips)
        {
            Children.Add(strip);
        }

        Children.Add(workspace.Flyout);
        OnPaletteChanged();
    }

    protected override void OnDirectionChanged(FlowDirection direction) => _empty.FlowDirection = direction;

    /// <summary>The room between the buttons at the edges, where a pane slides out.</summary>
    internal Rect Area { get; private set; }

    internal string? EmptyText => _empty.Visibility == Visibility.Visible ? _empty.Text : null;

    internal void SetEmpty(string? text)
    {
        _empty.Visibility = text is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = text ?? string.Empty;
    }

    protected override void OnPaletteChanged()
    {
        Background = Brush(Palette.Back);
        _empty.Foreground = Brush(Palette.DimText);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Size size = new(double.IsFinite(availableSize.Width) ? availableSize.Width : 600, double.IsFinite(availableSize.Height) ? availableSize.Height : 400);
        foreach (DockEdgeStrip strip in _workspace.Strips)
        {
            strip.Measure(size);
        }

        Area = AreaIn(size);
        _workspace.Surface.Measure(Area.Size);
        _empty.Measure(Bounded(_workspace.EmptyBounds).Size);
        _workspace.Flyout.Measure(Area.Size);
        _workspace.Navigator?.Measure(new Size(Math.Max(0, size.Width - 20), Math.Max(0, size.Height - 20)));
        return default;
    }

    private static Rect Bounded(Rect r) => r.IsEmpty ? new Rect(0, 0, 0, 0) : r;

    private Rect AreaIn(Size size)
    {
        double left = _workspace.Strip(DockEdge.Left).DesiredSize.Width, top = _workspace.Strip(DockEdge.Top).DesiredSize.Height;
        double right = _workspace.Strip(DockEdge.Right).DesiredSize.Width, bottom = _workspace.Strip(DockEdge.Bottom).DesiredSize.Height;
        return new Rect(left, top, Math.Max(0, size.Width - left - right), Math.Max(0, size.Height - top - bottom));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Rect area = Area = AreaIn(finalSize);
        double rightWidth = _workspace.Strip(DockEdge.Right).DesiredSize.Width, bottomHeight = _workspace.Strip(DockEdge.Bottom).DesiredSize.Height;
        _workspace.Strip(DockEdge.Left).Arrange(new Rect(0, area.Y, area.X, area.Height));
        _workspace.Strip(DockEdge.Right).Arrange(new Rect(area.Right, area.Y, rightWidth, area.Height));
        _workspace.Strip(DockEdge.Top).Arrange(new Rect(0, 0, finalSize.Width, area.Y));
        _workspace.Strip(DockEdge.Bottom).Arrange(new Rect(0, area.Bottom, finalSize.Width, bottomHeight));
        _workspace.Surface.Arrange(area);
        Rect empty = Bounded(_workspace.EmptyBounds);
        empty.Offset(area.X, area.Y);
        _empty.Arrange(empty);
        _workspace.Flyout.Arrange(_workspace.Flyout.PlaceIn(area));
        if (_workspace.Navigator is { } navigator)
        {
            Size wanted = navigator.DesiredSize;
            navigator.Arrange(new Rect(Math.Max(0, Math.Round((finalSize.Width - wanted.Width) / 2)), Math.Max(0, Math.Round((finalSize.Height - wanted.Height) / 3)), wanted.Width, wanted.Height));
        }

        return finalSize;
    }
}
