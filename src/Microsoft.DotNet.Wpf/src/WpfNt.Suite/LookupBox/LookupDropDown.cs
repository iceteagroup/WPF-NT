// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace System.Windows.Controls.Suite;

/// <summary>
///  The list of a <see cref="LookupBox"/> in its window, and a line below it with what can be done with all. It never has the
///  focus: the keyboard stays in the field.
/// </summary>
internal sealed class LookupDropDown : FrameworkElement
{
    /// <summary>The room around it for the shadow. There is none on the side of the field, which would get no clicks below it.</summary>
    private const double Shade = 12;

    private const double Pad = 3;
    private const double GripSize = 14;

    private readonly LookupBox _owner;
    private readonly LookupGrid _grid;
    private readonly Border _frame = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5) };
    private readonly Border _line = new() { BorderThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(0, 0, 4, 4) };
    private readonly LookupPart _all, _selected, _new, _grip;
    private readonly UIElement[] _children;
    private Size _userSize = Size.Empty;
    private (Point Mouse, Size Size)? _sizing;
    private bool _above;
    private bool _stale = true;

    internal LookupDropDown(LookupBox owner, LookupGrid grid)
    {
        (_owner, _grid) = (owner, grid);
        _all = new LookupPart(owner, LookupPartKind.All);
        _selected = new LookupPart(owner, LookupPartKind.Selected);
        _new = new LookupPart(owner, LookupPartKind.New);
        _grip = new LookupPart(owner, LookupPartKind.Grip);
        _children = [_frame, _line, _grid, _all, _selected, _new, _grip];
        foreach (UIElement child in _children)
        {
            AddVisualChild(child);
        }

        Focusable = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Popup = new Popup
        {
            Child = this,
            PlacementTarget = owner,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = Place,
            AllowsTransparency = true,
            StaysOpen = true,
            Focusable = false,
        };
        Popup.Closed += (_, _) =>
        {
            if (!Popup.IsOpen)
            {
                _owner.SetCurrentValue(LookupBox.IsDropDownOpenProperty, false);
            }
        };
    }

    internal Popup Popup { get; }

    /// <summary>The parts below the list that show.</summary>
    internal IEnumerable<LookupPart> ShownParts => ((LookupPart[])[_all, _selected, _new]).Where(p => p.IsShown);

    /// <summary>Whether it is above the field: there is more room.</summary>
    internal bool IsAbove => _above;

    private bool HasLine => _owner.SelectionMode == LookupSelectionMode.Multiple || _owner.AllowNewItems;

    private double LineHeight => HasLine ? Math.Ceiling(_grid.FontFamily.LineSpacing * _grid.FontSize) + 13 : _owner.DropDownResizable ? GripSize : 0;

    // ---- Open and closed ----

    internal void Open()
    {
        if (DockScreen.BoundsOf(_owner) is not { } anchor)
        {
            return;
        }

        // The colors of the theme now.
        TreeDataGridPalette colors = _grid.Palette;
        _frame.Background = colors.Back;
        _frame.BorderBrush = colors.Border;
        _line.Background = colors.Header;
        _line.BorderBrush = colors.Line;
        bool dark = TreeDataGridPalette.IsLight(colors.TextColor);
        _frame.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = dark ? 0.45 : 0.2, Direction = 270 };

        // In the units of the field, which can be in something that has another scale.
        double scale = _owner.ActualWidth > 0 ? anchor.Width / _owner.ActualWidth : 1;
        scale = scale > 0.01 ? scale : 1;
        Rect area = DockScreen.AreaOf(anchor);
        int count = _owner.SearchProvider is null ? Math.Min(_grid.ActualSource.Rows.Count, _owner.MaxDropDownItems) : _owner.MaxDropDownItems;
        if (_owner.CurrentSearch is not null)
        {
            // It opened with a search: there can be more when the user takes letters away.
            count = Math.Min(_owner.MaxDropDownItems, Math.Max(count, 5));
        }

        Size size = _userSize;
        if (size.IsEmpty || !_owner.DropDownResizable)
        {
            size = _grid.SizeFor(count, _owner.ActualWidth);
            size = new Size(_owner.DropDownWidth > 0 ? _owner.DropDownWidth : Math.Min(size.Width + 2 + (Pad * 2), 900), size.Height + LineHeight + 2 + (HasLine ? Pad : Pad * 2));
        }

        // Where there is more room, and no higher than that.
        double below = (area.Bottom - anchor.Bottom) / scale, above = (anchor.Top - area.Top) / scale;
        double most = area.Height / scale * 0.72 - Shade;
        size.Width = Math.Max(1, Math.Min(area.Width / scale, Math.Max(size.Width, _owner.ActualWidth)));
        _above = size.Height > below - 4 && above > below;
        size.Height = Math.Max(1, Math.Min(size.Height, Math.Min(most, Math.Max(80, (_above ? above : below) - 4))));
        SetSize(size);
        _stale = true;
        InvalidateMeasure();
        Popup.IsOpen = true;
    }

    internal void Close()
    {
        _sizing = null;
        ReleaseMouseCapture();
        Popup.IsOpen = false;
    }

    /// <summary>The size without the shadow.</summary>
    private Size FrameSize => new(Math.Max(1, Width - (Shade * 2)), Math.Max(1, Height - Shade));

    private void SetSize(Size size) => (Width, Height) = (size.Width + (Shade * 2), size.Height + Shade);

    /// <summary>Items came or went, or others are selected.</summary>
    internal void Refresh()
    {
        if (Popup.IsOpen)
        {
            _stale = true;
            InvalidateMeasure();
        }
    }

    /// <summary>The field has another height.</summary>
    internal void Move()
    {
        // (a popup looks for its place again when one of its offsets changes)
        double offset = Popup.VerticalOffset;
        Popup.VerticalOffset = offset + 1;
        Popup.VerticalOffset = offset;
    }

    private CustomPopupPlacement[] Place(Size popupSize, Size targetSize, Point offset)
    {
        double scale = Width > 0 ? popupSize.Width / Width : 1, shade = Shade * scale;
        double x = _owner.FlowDirection == FlowDirection.RightToLeft ? shade - popupSize.Width : -shade;
        double y = _above ? -popupSize.Height - scale : targetSize.Height + scale;
        return [new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.None)];
    }

    // ---- Layout ----

    protected override int VisualChildrenCount => _children?.Length ?? 0;

    protected override Visual GetVisualChild(int index) => _children[index];

    /// <summary>The texts and the state of what is below the list.</summary>
    private void Update()
    {
        _stale = false;
        Show(_all, _owner.SelectionMode == LookupSelectionMode.Multiple && _grid.ActualSource.Rows.Count > 0, SuiteText.Get("Lookup_All"));
        Show(_selected, _owner.SelectionMode == LookupSelectionMode.Multiple && _owner.SelectedCount > 0, SuiteText.Format("Lookup_Selected", _owner.SelectedCount));
        string? added = _owner.NewText;
        Show(_new, added is not null, added is null ? string.Empty : SuiteText.Format("Lookup_New", added));
        Show(_grip, _owner.DropDownResizable && !_above, string.Empty);
        _grip.Cursor = _owner.FlowDirection == FlowDirection.RightToLeft ? Cursors.SizeNESW : Cursors.SizeNWSE;
        if (_all.Visibility == Visibility.Visible)
        {
            _all.State = _owner.AllState;
        }

        static void Show(LookupPart part, bool shows, string text)
        {
            part.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
            part.Text = text;
            part.InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_stale)
        {
            Update();
        }

        Size size = FrameSize;
        double line = LineHeight, list = Math.Max(0, size.Height - 2 - line - (HasLine ? Pad : Pad * 2));
        _frame.Measure(size);
        _line.Measure(new Size(Math.Max(0, size.Width - 2), line));
        _grid.Measure(new Size(Math.Max(0, size.Width - 2 - (Pad * 2)), list));
        foreach (LookupPart part in (LookupPart[])[_all, _selected, _new, _grip])
        {
            part.Measure(size);
        }

        return new Size(Width, Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size size = FrameSize;
        Rect all = new(Shade, _above ? Shade : 0, size.Width, size.Height);
        double line = LineHeight, list = Math.Max(0, size.Height - 2 - line - (HasLine ? Pad : Pad * 2)), top = all.Bottom - 1 - line;
        _frame.Arrange(all);
        _grid.Arrange(new Rect(all.X + 1 + Pad, all.Y + 1 + Pad, Math.Max(0, size.Width - 2 - (Pad * 2)), list));
        _line.Arrange(HasLine ? new Rect(all.X + 1, top, Math.Max(0, size.Width - 2), line) : default);
        bool grip = _grip.Visibility == Visibility.Visible;
        double left = all.X + 1 + Pad, right = all.Right - 1 - (grip ? GripSize : Pad), y = top + 4, height = Math.Max(0, line - 7);
        Put(_grip, new Rect(all.Right - 1 - GripSize, all.Bottom - 1 - GripSize, GripSize, GripSize));
        if (HasLine)
        {
            double width = Math.Min(_all.Visibility == Visibility.Visible ? _all.WidthOf(_all.Text) : 0, Math.Max(0, right - left));
            Put(_all, new Rect(left, y, width, height));
            left += width > 0 ? width + 2 : 0;
            width = Math.Min(_selected.Visibility == Visibility.Visible ? _selected.WidthOf(_selected.Text) : 0, Math.Max(0, right - left));
            Put(_selected, new Rect(right - width, y, width, height));
            right -= width > 0 ? width + 2 : 0;
            Put(_new, new Rect(left, y, Math.Min(_new.Visibility == Visibility.Visible ? _new.WidthOf(_new.Text) : 0, Math.Max(0, right - left)), height));
        }

        return finalSize;

        static void Put(LookupPart part, Rect place)
        {
            part.Place = part.Visibility == Visibility.Visible ? place : Rect.Empty;
            part.Arrange(place);
        }
    }

    // ---- The mouse ----

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource == _grip && !e.Handled)
        {
            _sizing = (PointToScreen(e.GetPosition(this)), FrameSize);
            CaptureMouse();
        }

        // (the field and what it is in have nothing to do with it)
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sizing is not { } sizing || DockScreen.BoundsOf(_owner) is not { } anchor)
        {
            return;
        }

        double scale = _owner.ActualWidth > 0 ? anchor.Width / _owner.ActualWidth : 1;
        double pixels = Math.Max(0.01, (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1) * scale);
        Vector more = PointToScreen(e.GetPosition(this)) - sizing.Mouse;
        bool rtl = _owner.FlowDirection == FlowDirection.RightToLeft;
        Rect area = DockScreen.AreaOf(anchor);
        double width = Math.Max(Math.Min(_owner.ActualWidth, 120), sizing.Size.Width + ((rtl ? -more.X : more.X) / pixels));
        double height = Math.Max(80, sizing.Size.Height + (more.Y / pixels));
        double mostWidth = (rtl ? anchor.Right - area.Left : area.Right - anchor.Left) / scale;
        double mostHeight = Math.Min((area.Bottom - anchor.Bottom) / scale - 4, (area.Height / scale * 0.72) - Shade);
        _userSize = new Size(Math.Max(1, Math.Min(width, mostWidth)), Math.Max(1, Math.Min(height, mostHeight)));
        SetSize(_userSize);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_sizing is not null)
        {
            _sizing = null;
            ReleaseMouseCapture();
        }

        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource == this)
        {
            _sizing = null;
        }
    }

    /// <summary>At the end of the list the page below doesn't scroll.</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
    }
}

/// <summary>The list of a <see cref="LookupBox"/>: a tree grid that leaves the focus in the field and has check boxes for several items.</summary>
internal sealed class LookupGrid : TreeDataGrid
{
    private const int MeasuredRows = 60;

    private readonly LookupBox _owner;
    private TreeDataGridRow? _pressed;

    internal LookupGrid(LookupBox owner)
    {
        _owner = owner;
        Focusable = false;
        IsTabStop = false;
        BorderThickness = default;
        GridLines = TreeDataGridLines.None;
        IsReadOnly = true;
        RowActivationGestures = TreeDataGridActivationGestures.None;
        SelectionMode = TreeDataGridSelectionMode.Single;
        PreserveSelectionOnSourceReset = false;
    }

    internal override bool LeavesFocus => true;

    internal override bool HasRowChecks => _owner?.SelectionMode == LookupSelectionMode.Multiple;

    internal override bool IsRowChecked(TreeDataGridRow row) => _owner.IsSelected(row.Item);

    internal override bool IsRowUsable(TreeDataGridRow row) => _owner.IsUsable(row.Item);

    internal override bool TakeRow(TreeDataGridRow row, bool? taken)
    {
        if (!IsRowUsable(row))
        {
            throw new System.Windows.Automation.ElementNotEnabledException();
        }

        if (taken != IsRowChecked(row))
        {
            _owner.OnRowClicked(row);
        }

        return true;
    }

    /// <summary>The row that Enter takes.</summary>
    internal TreeDataGridRow? CurrentItem => ActualSource.SelectedRows is [{ Index: >= 0 } row] ? row : null;

    internal void SetCurrent(TreeDataGridRow? row)
    {
        if (row is null)
        {
            ActualSource.ClearSelection();
            ActualSource.CurrentRow = null;
            if (ActualSource.Rows.Count > 0)
            {
                ScrollIntoView(ActualSource.Rows[0]);
            }

            return;
        }

        if (ScrollIntoView(row))
        {
            ActualSource.SelectRows([row]);
            ActualSource.CurrentRow = row;
        }
    }

    /// <summary>The size at which some rows, from the first on, and all columns are in view without scrolling.</summary>
    internal Size SizeFor(int rows, double width)
    {
        // (this makes the parts that are measured)
        Measure(new Size(Math.Max(100, width), ActualHeaderHeight + (Math.Max(1, Math.Min(rows, 30)) * DefaultRowHeight)));
        IReadOnlyList<TreeDataGridRow> all = ActualSource.Rows;
        double sum = 0;
        foreach (TreeDataGridColumn column in VisibleColumns)
        {
            TreeDataGridColumnDefinition definition = column.Definition;
            double wanted = definition.MinWidth;
            if (column.Width is { IsAuto: false, IsStar: false })
            {
                wanted = Math.Max(wanted, column.Width.Value);
            }
            else
            {
                wanted = Math.Max(wanted, HeadersVisible ? HeaderRow.NaturalWidth(column) : 0);
                double around = 0;
                for (int i = 0; i < all.Count && i < MeasuredRows; i++)
                {
                    if (i > 0 && column is TreeDataGridTextColumn)
                    {
                        // Without an element for each: around their texts it is the same.
                        wanted = Math.Max(wanted, around + TextWidth(i) + (all[i].Level * Indent));
                        continue;
                    }

                    if (i >= rows)
                    {
                        break;
                    }

                    double natural = Body.NaturalSize(all[i], column, double.PositiveInfinity).Width;
                    around = column is TreeDataGridTextColumn ? natural - TextWidth(i) : 0;
                    wanted = Math.Max(wanted, natural);
                }

                double TextWidth(int row) => Math.Ceiling(TextOf(Format(all[row], column).Text, this, Brushes.Black).WidthIncludingTrailingWhitespace);
            }

            sum += Math.Ceiling(Math.Min(wanted, definition.MaxWidth));
        }

        return new Size(sum + (rows < all.Count ? SystemParameters.VerticalScrollBarWidth : 0), ActualHeaderHeight + (Math.Max(1, rows) * DefaultRowHeight));
    }

    /// <summary>What was searched for gets another background.</summary>
    internal override void PaintBelowText(DrawingContext g, TreeDataGridColumn column, FormattedText text, Point place)
    {
        if (_owner.CurrentSearch is not { } search || !column.Definition.IsTextSearchEnabled || text.Text.Length == 0)
        {
            return;
        }

        Color accent = TreeDataGridPalette.Solid(Palette.Accent) ?? Colors.Gray;
        Brush brush = TreeDataGridPalette.Freeze(Color.FromArgb(77, accent.R, accent.G, accent.B));
        foreach ((int start, int length) in search.PartsOf(text.Text))
        {
            if (text.BuildHighlightGeometry(place, start, length) is { } mark)
            {
                Upright(g, place.X, text.MaxTextWidth, () => g.DrawGeometry(brush, null, mark));
            }
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        _pressed = e.ChangedButton == MouseButton.Left && HitTest(e.GetPosition(this)) is { Area: not TreeDataGridHitTestArea.Expander, Row: { } row } ? row : null;
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        TreeDataGridRow? pressed = _pressed;
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        _pressed = null;
        if (pressed is { Index: >= 0 } && HitTest(e.GetPosition(this)).Row == pressed)
        {
            _owner.OnRowClicked(pressed);
        }
    }
}
