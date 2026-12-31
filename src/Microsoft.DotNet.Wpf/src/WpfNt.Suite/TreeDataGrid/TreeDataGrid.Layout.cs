// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

// Where everything is: the headers above, the rows in a part that scrolls.
public partial class TreeDataGrid
{
    internal const double CellPadding = 6;
    internal const double ExpanderWidth = 18;

    private readonly TreeDataGridBody _body;
    private readonly TreeDataGridHeaderRow _headers;
    private readonly TreeDataGridScroller _scroller;
    private readonly TreeDataGridOverlay _overlay;
    private List<TreeDataGridColumn>? _visible;

    internal TreeDataGridBody Body => _body;

    internal TreeDataGridHeaderRow HeaderRow => _headers;

    internal TreeDataGridOverlay Overlay => _overlay;

    internal TreeDataGridScroller Scroller => _scroller;

    internal TreeDataGridController Controller => _controller;

    /// <summary>The columns that show.</summary>
    internal List<TreeDataGridColumn> VisibleColumns
    {
        get
        {
            if (_visible is null)
            {
                if (Columns.Count == 0 && _generated.Count != _source.Columns.Count)
                {
                    foreach (TreeDataGridColumnDefinition definition in _source.Columns)
                    {
                        TreeDataGridColumn column = TreeDataGridColumn.From(definition);
                        _generated.Add(column);
                        OnColumnCame(column);
                    }
                }

                _visible = [.. (Columns.Count > 0 ? (IEnumerable<TreeDataGridColumn>)Columns : _generated).Where(c => c.IsVisible)];
                foreach (TreeDataGridTemplateColumn column in _visible.OfType<TreeDataGridTemplateColumn>())
                {
                    column.Definition.HasEditor = column.EditingTemplate is not null;
                }
            }

            return _visible;
        }
    }

    /// <inheritdoc/>
    protected override IEnumerator LogicalChildren => Columns is null ? Array.Empty<object>().GetEnumerator() : Columns.Concat(_generated).ToArray().GetEnumerator();

    internal void OnColumnCame(TreeDataGridColumn column)
    {
        column.Grid = this;
        AddLogicalChild(column);
    }

    internal void OnColumnLeft(TreeDataGridColumn column)
    {
        column.Grid = null;
        RemoveLogicalChild(column);
    }

    internal void OnColumnsChanged()
    {
        _generated.ForEach(OnColumnLeft);
        _generated.Clear();
        _visible = null;
        _body.EndWatches();
        ForgetSizes();
        _controller.CheckEdit();
    }

    internal void OnColumnChanged(TreeDataGridColumn column, string? property = null)
    {
        switch (property)
        {
            case nameof(TreeDataGridColumnDefinition.Width) or nameof(TreeDataGridColumnDefinition.MinWidth) or nameof(TreeDataGridColumnDefinition.MaxWidth):
                if (column.Width.IsAuto)
                {
                    ForgetSizes(column);
                }

                InvalidateLayout();
                return;
            case nameof(TreeDataGridColumn.CellStyle):
                DropElements();
                break;
            case nameof(TreeDataGridColumnDefinition.IsVisible) or nameof(TreeDataGridColumnDefinition.Accessor):
                _body.EndWatches();
                break;
        }

        _visible = null;
        ForgetSizes(column);
        _controller.CheckEdit();
    }

    /// <summary>The sizes of all cells, or those of a column, have to be measured again.</summary>
    internal void ForgetSizes(ITreeDataGridViewColumn? only = null)
    {
        foreach (ITreeDataGridViewColumn column in VisibleColumns)
        {
            if (only is null || only == column)
            {
                column.NaturalWidth = 0;
            }
        }

        _body.ForgetSizes();
        _headers.Refresh();
        InvalidateLayout();
    }

    /// <summary>Another style or template: the elements are made again.</summary>
    private void DropElements()
    {
        _visible = null;
        _body.DropRows();
        _headers.DropCells();
        ForgetSizes();
    }

    private void InvalidateLayout()
    {
        InvalidateMeasure();
        _body.InvalidateMeasure();
        _headers.InvalidateMeasure();
        _overlay.InvalidateVisual();
    }

    /// <summary>What is seen of the values, the selection and the colors is drawn again.</summary>
    internal void Redraw()
    {
        if (_overlay is null)
        {
            return;
        }

        _body.Refresh();
        _headers.Refresh();
        _overlay.InvalidateVisual();
        InvalidateVisual();
    }

    internal void EnsureLayout() => UpdateLayout();

    /// <inheritdoc/>
    protected override void OnTemplateChanged(ControlTemplate oldTemplate, ControlTemplate newTemplate)
    {
        // (its look comes from the styles and brushes of its parts)
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => _overlay is null ? 0 : 3;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index switch
    {
        0 => _scroller,
        1 => _headers,
        2 => _overlay,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    internal double PixelsPerDip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    /// <summary>A place on a pixel of the screen.</summary>
    internal double Snap(double value)
    {
        double scale = PixelsPerDip;
        return Math.Round(value * scale) / scale;
    }

    internal double LineHeight => Math.Ceiling(FontFamily.LineSpacing * FontSize);

    internal double DefaultRowHeight => RowHeight > 0 ? Snap(RowHeight) : Math.Max(LineHeight, 14) + 9;

    internal double ActualHeaderHeight => !HeadersVisible ? 0 : HeaderHeight > 0 ? Snap(HeaderHeight) : Math.Max(LineHeight + 12, Math.Ceiling(_headers.NaturalHeight));

    internal FormattedText TextOf(string text, Control styled, Brush foreground, FontWeight? weight = null)
        => new(text, CultureInfo.CurrentUICulture, FlowDirection, new Typeface(styled.FontFamily, styled.FontStyle, weight ?? styled.FontWeight, styled.FontStretch),
            styled.FontSize, foreground, null, TextOptions.GetTextFormattingMode(this), PixelsPerDip);

    /// <summary>What is drawn there isn't mirrored: from right to left the surface is, texts and pictures aren't.</summary>
    internal void Upright(DrawingContext g, double x, double width, Action draw)
    {
        if (FlowDirection == FlowDirection.LeftToRight)
        {
            draw();
            return;
        }

        g.PushTransform(new MatrixTransform(-1, 0, 0, 1, 2 * x + width, 0));
        draw();
        g.Pop();
    }

    /// <summary>Draws a text that has a MaxTextWidth.</summary>
    internal void DrawText(DrawingContext g, FormattedText text, Point place) => Upright(g, place.X, text.MaxTextWidth, () => g.DrawText(text, place));

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        Thickness border = BorderThickness;
        Size room = new(Math.Max(0, constraint.Width - border.Left - border.Right), Math.Max(0, constraint.Height - border.Top - border.Bottom));
        double header = 0;
        if (HeadersVisible)
        {
            _headers.MeasureNatural();
            header = Math.Min(room.Height, ActualHeaderHeight);
        }

        _headers.Visibility = HeadersVisible ? Visibility.Visible : Visibility.Collapsed;
        _scroller.Measure(new Size(room.Width, Math.Max(0, room.Height - header)));
        _headers.Measure(new Size(room.Width, header));
        _overlay.Measure(room);
        Size wanted = _scroller.DesiredSize;
        return new Size(Math.Min(constraint.Width, wanted.Width + border.Left + border.Right), Math.Min(constraint.Height, wanted.Height + header + border.Top + border.Bottom));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        Thickness border = BorderThickness;
        Rect inner = new(border.Left, border.Top, Math.Max(0, arrangeBounds.Width - border.Left - border.Right), Math.Max(0, arrangeBounds.Height - border.Top - border.Bottom));
        double header = Math.Min(inner.Height, ActualHeaderHeight);
        _scroller.Arrange(new Rect(inner.X, inner.Y + header, inner.Width, inner.Height - header));
        _headers.Arrange(new Rect(inner.X, inner.Y, inner.Width, header));
        _overlay.Arrange(inner);
        return arrangeBounds;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        base.OnRender(drawingContext);
        Rect all = new(RenderSize);
        drawingContext.DrawRectangle(Background ?? Palette.Back, null, all);
        Thickness border = BorderThickness;
        Brush brush = IsKeyboardFocused && BorderBrush is null ? Palette.Accent : BorderBrush ?? Palette.Border;
        if (border.Left > 0)
        {
            drawingContext.DrawRectangle(brush, null, new Rect(0, 0, border.Left, all.Height));
        }

        if (border.Right > 0)
        {
            drawingContext.DrawRectangle(brush, null, new Rect(Math.Max(0, all.Width - border.Right), 0, border.Right, all.Height));
        }

        if (border.Top > 0)
        {
            drawingContext.DrawRectangle(brush, null, new Rect(0, 0, all.Width, border.Top));
        }

        if (border.Bottom > 0)
        {
            drawingContext.DrawRectangle(brush, null, new Rect(0, Math.Max(0, all.Height - border.Bottom), all.Width, border.Bottom));
        }
    }

    // ---- What a grid in a drop-down does in another way (LookupGrid) ----

    internal const double CheckWidth = 24;

    /// <summary>Whether the focus stays elsewhere, in the field that the grid drops down from. The grid looks as if it had it.</summary>
    internal virtual bool LeavesFocus => false;

    /// <summary>Whether the selected rows look as those of the control that has the keyboard.</summary>
    internal bool LooksActive => LeavesFocus || IsKeyboardFocusWithin;

    /// <summary>Whether each row has a check box before its first text, which isn't a value of the item.</summary>
    internal virtual bool HasRowChecks => false;

    internal virtual bool IsRowChecked(TreeDataGridRow row) => false;

    /// <summary>Whether a row can be used.</summary>
    internal virtual bool IsRowUsable(TreeDataGridRow row) => true;

    /// <summary>What a screen reader does with a row, when the grid itself doesn't select it.</summary>
    /// <returns>Whether this grid has its own meaning of a selected row.</returns>
    internal virtual bool TakeRow(TreeDataGridRow row, bool? taken) => false;

    /// <summary>Draws below the text of a cell.</summary>
    internal virtual void PaintBelowText(DrawingContext g, TreeDataGridColumn column, FormattedText text, Point place)
    {
    }

    /// <summary>The column with those check boxes: the one with the arrows, or the first.</summary>
    internal TreeDataGridColumn? CheckColumn
        => !HasRowChecks ? null : _controller.ExpanderColumn is { } expander ? VisibleColumns.Find(c => c.Definition == expander) : VisibleColumns.Find(c => c.Definition.HasCells);

    /// <summary>The key of another control that the grid acts on.</summary>
    internal bool TakeKey(Key key)
    {
        bool done = _controller.KeyDown(KeyOf(key, command: false), default);
        Redraw();
        return done;
    }

    /// <summary>Letters typed in another control go to the next row that begins with them.</summary>
    internal void TypeText(string text)
    {
        _controller.Type(text);
        Redraw();
    }

    // ---- Places ----

    /// <summary>The part with the rows, without scroll bars.</summary>
    internal Rect BodyBounds
    {
        get
        {
            Size size = _body.ViewportSize;
            return _body.IsDescendantOf(this) ? new Rect(_body.TransformToAncestor(this).Transform(default), size) : new Rect(default, default(Size));
        }
    }

    private Rect HeaderBounds => HeadersVisible ? new Rect(BodyBounds.X, BorderThickness.Top, _body.ViewportSize.Width, _headers.RenderSize.Height) : Rect.Empty;

    /// <summary>What of the columns that scroll can be seen: not what is below frozen ones.</summary>
    private Rect ScrolledPart(Rect strip) => new(strip.X + _body.FrozenWidth, strip.Y, Math.Max(0, strip.Width - _body.FrozenWidth), strip.Height);

    private Rect ColumnBounds(ITreeDataGridViewColumn column, Rect strip)
    {
        (double from, double to) = _body.PlaceOf(column);
        return new Rect(strip.X + from, strip.Y, to - from, strip.Height);
    }

    private Rect SeenColumn(ITreeDataGridViewColumn column, Rect strip)
    {
        Rect bounds = ColumnBounds(column, strip);
        bounds.Intersect(column.IsFrozen ? strip : ScrolledPart(strip));
        return bounds.Width > 0 ? bounds : Rect.Empty;
    }

    /// <summary>The place of a row in the grid, empty when it isn't in view.</summary>
    public Rect GetRowBounds(TreeDataGridRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        EnsureLayout();
        Rect body = BodyBounds;
        if (row.Source != _source || row.Index < 0 || row.Index >= _body.Heights.Count)
        {
            return Rect.Empty;
        }

        (double top, double bottom) = _body.PlaceOf(row.Index);
        Rect bounds = new(body.X, body.Y + top, body.Width, bottom - top);
        bounds.Intersect(body);
        return bounds.Height > 0 ? bounds : Rect.Empty;
    }

    /// <summary>The place of a cell in the grid, empty when it isn't in view.</summary>
    public Rect GetCellBounds(TreeDataGridRow row, TreeDataGridColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        Rect line = GetRowBounds(row);
        return line.IsEmpty || !VisibleColumns.Contains(column) ? Rect.Empty : SeenColumn(column, line);
    }

    /// <summary>The place of the header of a column in the grid, empty when it isn't in view.</summary>
    public Rect GetHeaderBounds(TreeDataGridColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        EnsureLayout();
        return !HeadersVisible || !VisibleColumns.Contains(column) ? Rect.Empty : SeenColumn(column, HeaderBounds);
    }

    /// <summary>The element that shows a cell, null when it isn't in view.</summary>
    public TreeDataGridCell? GetCell(TreeDataGridRow row, TreeDataGridColumn column)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(column);
        return _body.ElementOf(row)?.CellOf(column) as TreeDataGridCell;
    }

    /// <summary>What is at a point of the grid.</summary>
    public TreeDataGridHitTestInfo HitTest(Point point)
    {
        EnsureLayout();
        Rect headers = HeaderBounds, body = BodyBounds;
        if (HeadersVisible && headers.Contains(point) && point.Y < headers.Bottom)
        {
            return GripAt(point) is { } grip ? new(TreeDataGridHitTestArea.ColumnResizeGrip, null, grip) : new(TreeDataGridHitTestArea.Header, null, ColumnAt(point.X));
        }

        double y = point.Y - body.Y + _body.VerticalOffset;
        if (!body.Contains(point) || point.Y >= body.Bottom || point.X >= body.Right || _body.Heights.Count == 0 || y >= _body.Heights.Total)
        {
            return default;
        }

        int index = _body.Heights.RowAt(y);
        TreeDataGridRow row = _source.Rows[index];
        if (ColumnAt(point.X) is not { } column)
        {
            return new(TreeDataGridHitTestArea.Row, row, null);
        }

        TreeDataGridHitTestArea area = TreeDataGridHitTestArea.Cell;
        if (GetCell(row, column) is { } cell)
        {
            (double from, _) = _body.PlaceOf(column);
            Point inside = new(point.X - body.X - from, point.Y - body.Y - _body.PlaceOf(index).Top);
            area = cell.AreaAt(inside);
        }

        return new(area, row, column);
    }

    private TreeDataGridColumn? ColumnAt(double x)
    {
        Rect body = BodyBounds;
        TreeDataGridColumn? under = null;
        foreach (TreeDataGridColumn column in VisibleColumns)
        {
            Rect bounds = ColumnBounds(column, body);
            if (x >= bounds.X && x < bounds.Right)
            {
                if (((ITreeDataGridViewColumn)column).IsFrozen)
                {
                    return column;
                }

                under ??= column;
            }
        }

        return under;
    }

    /// <summary>The column whose edge is at a point of the headers.</summary>
    private TreeDataGridColumn? GripAt(Point point)
    {
        TreeDataGridColumn? found = null;
        Rect strip = HeaderBounds;
        foreach (TreeDataGridColumn column in CanUserResizeColumns ? VisibleColumns : [])
        {
            double edge = ColumnBounds(column, strip).Right;
            Rect part = ScrolledPart(strip);
            if (column.CanUserResize && Math.Abs(point.X - edge) <= 4 && (((ITreeDataGridViewColumn)column).IsFrozen || (edge >= part.X - 1 && edge <= part.Right + 1)))
            {
                // (the last one, so that a narrow one can be widened again)
                found = column;
            }
        }

        return found;
    }

    // ---- Scrolling ----

    int ITreeDataGridView.PageRows
    {
        get
        {
            EnsureLayout();
            TreeDataGridRowHeights heights = _body.Heights;
            return Math.Max(1, (int)(_body.ViewportSize.Height / Math.Max(1, heights.IsUniform ? heights.Default : heights.Total / Math.Max(1, heights.Count))) - 1);
        }
    }

    void ITreeDataGridView.ScrollTo(TreeDataGridRow? row, ITreeDataGridViewColumn? column) => ScrollTo(row, column);

    internal void ScrollTo(TreeDataGridRow? row, ITreeDataGridViewColumn? column)
    {
        // A row that was never in view gets its height only there: it can take another step or two.
        for (int i = 0; i < 8; i++)
        {
            EnsureLayout();
            if (row is not { Index: >= 0 and int index } || index >= _body.Heights.Count)
            {
                break;
            }

            double top = _body.Heights.TopOf(index), bottom = _body.Heights.TopOf(index + 1), now = _body.VerticalOffset, room = _body.ViewportSize.Height;
            _body.SetVerticalOffset(top < now ? top : bottom > now + room ? Math.Min(top, bottom - room) : now);
            if (_body.VerticalOffset == now)
            {
                break;
            }
        }

        if (column is { IsFrozen: false })
        {
            double frozen = _body.FrozenWidth, now = _body.HorizontalOffset, room = _body.ViewportSize.Width;
            double start = column.Offset - frozen, end = column.Offset + column.ActualWidth;
            _body.SetHorizontalOffset(start < now ? start : end > now + room ? Math.Min(start, end - room) : now);
        }
    }
}
