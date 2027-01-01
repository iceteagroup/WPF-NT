// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  The element that shows a cell. Its DataContext is the item, so a <see cref="TreeDataGrid.CellStyle"/> can depend on it. It is used
///  for another row when its own leaves the view. A class of the application (<see cref="TreeDataGrid.CellFactory"/>) can draw it.
/// </summary>
public class TreeDataGridCell : Control
{
    private static readonly DependencyPropertyKey s_isSelectedKey = DependencyProperty.RegisterReadOnly(nameof(IsSelected), typeof(bool), typeof(TreeDataGridCell), new FrameworkPropertyMetadata(false));
    private static readonly DependencyPropertyKey s_isCurrentKey = DependencyProperty.RegisterReadOnly(nameof(IsCurrent), typeof(bool), typeof(TreeDataGridCell), new FrameworkPropertyMetadata(false));
    private static readonly DependencyPropertyKey s_isEditingKey = DependencyProperty.RegisterReadOnly(nameof(IsEditing), typeof(bool), typeof(TreeDataGridCell), new FrameworkPropertyMetadata(false));

    /// <summary>Identifies the <see cref="IsSelected"/> property.</summary>
    public static readonly DependencyProperty IsSelectedProperty = s_isSelectedKey.DependencyProperty;

    /// <summary>Identifies the <see cref="IsCurrent"/> property.</summary>
    public static readonly DependencyProperty IsCurrentProperty = s_isCurrentKey.DependencyProperty;

    /// <summary>Identifies the <see cref="IsEditing"/> property.</summary>
    public static readonly DependencyProperty IsEditingProperty = s_isEditingKey.DependencyProperty;

    private TreeDataGridRowPresenter? _presenter;
    private TreeDataGridCellFormattingEventArgs? _format;
    private FrameworkElement? _content;
    private FrameworkElement? _editor;
    private CheckBox? _check;
    private FormattedText? _text;
    private (string Text, double Width, double Height, Brush Brush)? _textFor;

    static TreeDataGridCell()
    {
        FocusableProperty.OverrideMetadata(typeof(TreeDataGridCell), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(TreeDataGridCell), new FrameworkPropertyMetadata(false));
        ClipToBoundsProperty.OverrideMetadata(typeof(TreeDataGridCell), new FrameworkPropertyMetadata(true));
        PaddingProperty.OverrideMetadata(typeof(TreeDataGridCell), new FrameworkPropertyMetadata(new Thickness(TreeDataGrid.CellPadding, 0, TreeDataGrid.CellPadding, 0), FrameworkPropertyMetadataOptions.AffectsMeasure));
        KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(TreeDataGridCell), new FrameworkPropertyMetadata(KeyboardNavigationMode.Local));
    }

    /// <summary>The grid.</summary>
    [Browsable(false)]
    public TreeDataGrid? Owner => _presenter?.Owner;

    /// <summary>The row, null while the cell isn't used.</summary>
    [Browsable(false)]
    public TreeDataGridRow? Row { get; private set; }

    /// <summary>The column.</summary>
    [Browsable(false)]
    public TreeDataGridColumn? Column { get; private set; }

    /// <summary>The value in the item.</summary>
    [Browsable(false)]
    public object? Value => Row is null ? null : Column?.Definition.GetValue(Row);

    /// <summary>The text of the cell, as it is shown.</summary>
    [Browsable(false)]
    public string Text => _format?.Text ?? string.Empty;

    /// <summary>Whether the cell is selected, alone or with its row.</summary>
    [Browsable(false)]
    public bool IsSelected => (bool)GetValue(IsSelectedProperty);

    /// <summary>Whether the keyboard is on the cell.</summary>
    [Browsable(false)]
    public bool IsCurrent => (bool)GetValue(IsCurrentProperty);

    /// <summary>Whether the user edits the cell.</summary>
    [Browsable(false)]
    public bool IsEditing => (bool)GetValue(IsEditingProperty);

    internal FrameworkElement? Editor => _editor;

    /// <summary>What an application made for the cell with a template.</summary>
    internal FrameworkElement? CellContent => _content;

    internal void Attach(TreeDataGridRowPresenter presenter, TreeDataGridColumn column)
    {
        (_presenter, Column) = (presenter, column);
        if ((column.CellStyle ?? presenter.Owner.CellStyle) is { } style)
        {
            Style = style;
        }

        switch (column)
        {
            case TreeDataGridCheckBoxColumn:
                // The box of the theme. The grid does what the user does with it.
                _content = NewCheckBox();
                break;
            case TreeDataGridTemplateColumn template:
                _content = new ContentPresenter { ContentTemplate = template.Template, ContentTemplateSelector = template.Template is null ? template.CellTemplateSelector : null };
                break;
        }

        if (_content is not null)
        {
            AddVisualChild(_content);
        }
    }

    internal void Bind(TreeDataGridRow row)
    {
        Row = row;
        if (!ReferenceEquals(DataContext, row.Item))
        {
            DataContext = row.Item;
        }

        Update();
        Owner!.OnCellPrepared(this);
    }

    internal void Unbind()
    {
        if (Row is not null)
        {
            Owner!.OnCellClearing(this);
            ToolTip = _tip is null ? ToolTip : null;
            _tip = null;
            Row = null;
        }
    }

    /// <summary>The value or its place may be another one.</summary>
    internal void Update()
    {
        if (Row is not { } row || Column is not { } column || Owner is not { } grid)
        {
            return;
        }

        _format = grid.Format(row, column);
        bool usable = grid.IsEnabled && column.Definition.IsEnabledFor(row.Item) && grid.IsRowUsable(row);
        UpdateCheck(grid.CheckColumn == column, usable);
        switch (_content)
        {
            case CheckBox box:
                box.IsThreeState = column.Definition.IsThreeState || Value is not bool;
                box.IsChecked = Value as bool?;
                box.IsEnabled = usable;
                break;
            case ContentPresenter presenter:
                if (!ReferenceEquals(presenter.Content, row.Item))
                {
                    presenter.Content = row.Item;
                }

                presenter.IsEnabled = usable;
                break;
        }

        InvalidateMeasure();
        Refresh();
    }

    /// <summary>The box of the theme that says whether the row is taken (LookupGrid).</summary>
    private void UpdateCheck(bool has, bool usable)
    {
        if (has != _check is not null)
        {
            if (_check is null)
            {
                _check = NewCheckBox();
                AddVisualChild(_check);
            }
            else
            {
                RemoveVisualChild(_check);
                _check = null;
            }
        }

        if (_check is not null)
        {
            _check.IsEnabled = usable;
        }
    }

    private static CheckBox NewCheckBox()
        => new() { IsHitTestVisible = false, Focusable = false, IsTabStop = false, MinWidth = 0, MinHeight = 0, Padding = default, Margin = default, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>The state and the colors.</summary>
    internal void Refresh()
    {
        if (Row is { } row && Owner is { } grid)
        {
            SetValue(s_isSelectedKey, grid.ActualSource.IsCellSelected(row, Column!.Definition) || (row.IsSelected && grid.ActualSource.SelectionUnit == TreeDataGridSelectionUnit.Row));
            SetValue(s_isCurrentKey, row == grid.Controller.Current && Column.Definition == grid.Controller.CurrentColumn);
            if (_check is not null)
            {
                _check.IsChecked = grid.IsRowChecked(row);
            }

            InvalidateVisual();
        }
    }

    // ---- Editing ----

    internal void Edit(FrameworkElement editor)
    {
        _editor = editor;
        AddVisualChild(editor);
        if (_content is not null)
        {
            _content.Visibility = Visibility.Hidden;
        }

        SetValue(s_isEditingKey, true);
        InvalidateMeasure();
        InvalidateVisual();
    }

    internal void EndEdit()
    {
        if (_editor is not null)
        {
            RemoveVisualChild(_editor);
            _editor = null;
            if (_content is not null)
            {
                _content.Visibility = Visibility.Visible;
            }

            SetValue(s_isEditingKey, false);
            Update();
        }
    }

    // ---- Layout ----

    /// <inheritdoc/>
    protected override void OnTemplateChanged(ControlTemplate oldTemplate, ControlTemplate newTemplate)
    {
        // (a cell is drawn, or has the template of its column)
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => (_content is null ? 0 : 1) + (_editor is null ? 0 : 1) + (_check is null ? 0 : 1);

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index)
        => index == 0 && _content is not null ? _content : index == (_content is null ? 0 : 1) && _editor is not null ? _editor
            : index == VisualChildrenCount - 1 && _check is not null ? _check : throw new ArgumentOutOfRangeException(nameof(index));

    private bool HasExpander => Row is { } row && Owner is { ActualSource.IsHierarchical: true } grid && Column!.Definition == grid.Controller.ExpanderColumn && row.Source == grid.ActualSource;

    /// <summary>What a cell needs beside its content: the levels and the arrow.</summary>
    private double IndentOfRow => LevelsWidth + CheckWidth;

    /// <summary>The boxes of the themes have very different sizes.</summary>
    private double CheckWidth
    {
        get
        {
            if (_check is null)
            {
                return 0;
            }

            _check.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Max(24, Math.Ceiling(_check.DesiredSize.Width) + 9);
        }
    }

    private double LevelsWidth => HasExpander ? Row!.Level * Owner!.Indent + TreeDataGrid.ExpanderWidth : 0;

    private Rect ContentRect(Size size)
    {
        double indent = Math.Min(size.Width, IndentOfRow);
        return new Rect(indent, 0, size.Width - indent, size.Height);
    }

    private double ImageRoom => _format?.Image is { } image ? ImageSize(image).Width + 4 : 0;

    private Size ImageSize(ImageSource image)
    {
        double most = Math.Max(8, Owner!.DefaultRowHeight - 6), scale = Math.Min(1, most / Math.Max(1, image.Height));
        return new Size(image.Width * scale, image.Height * scale);
    }

    /// <summary>The size that the content would like: on one line, or in a width.</summary>
    internal Size NaturalSize(double width)
    {
        double indent = IndentOfRow;
        double beside = indent + Padding.Left + Padding.Right;
        TreeDataGrid grid = Owner!;
        if (_content is not null)
        {
            _content.Measure(new Size(double.IsInfinity(width) ? width : Math.Max(0, width - (Column is TreeDataGridTemplateColumn ? indent : beside)), double.PositiveInfinity));
            InvalidateMeasure();
            Size wanted = _content.DesiredSize;
            return new Size(wanted.Width + (Column is TreeDataGridTemplateColumn ? indent : beside), wanted.Height + 1);
        }

        FormattedText text = grid.TextOf(Text, this, Brushes.Black, _format?.FontWeight);
        bool wraps = Column!.Definition.WrapsText;
        if (!double.IsInfinity(width) && wraps)
        {
            text.MaxTextWidth = Math.Max(1, width - beside - ImageRoom);
        }

        return new Size(Math.Ceiling(text.WidthIncludingTrailingWhitespace) + beside + ImageRoom + 1, (wraps ? Math.Max(text.Height, grid.LineHeight) : grid.LineHeight) + 9);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        Rect content = ContentRect(new Size(double.IsInfinity(constraint.Width) ? 0 : constraint.Width, double.IsInfinity(constraint.Height) ? 0 : constraint.Height));
        _content?.Measure(Column is TreeDataGridTemplateColumn ? content.Size : new Size(double.PositiveInfinity, content.Height));
        _editor?.Measure(EditorRect(content).Size);
        return new Size(content.Right, content.Height);
    }

    private Rect EditorRect(Rect content) => Column is TreeDataGridTemplateColumn ? content : new Rect(content.X + 2, content.Y + 1, Math.Max(0, content.Width - 4), Math.Max(0, content.Height - 3));

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        Rect content = ContentRect(arrangeBounds);
        _content?.Arrange(Column is TreeDataGridTemplateColumn ? content : BoxRect(content));
        _editor?.Arrange(EditorRect(content));
        if (_check is not null)
        {
            Size box = _check.DesiredSize;
            _check.Arrange(new Rect(LevelsWidth + 5, Owner!.Snap(Math.Max(0, (content.Height - box.Height) / 2)), box.Width, Math.Min(box.Height, content.Height)));
        }

        return arrangeBounds;
    }

    private Rect BoxRect(Rect content)
    {
        Size box = _content!.DesiredSize;
        double room = content.Width - box.Width - Padding.Left - Padding.Right;
        double start = Padding.Left + Column!.TextAlignment switch { TreeDataGridTextAlignment.Center => Math.Max(0, room / 2), TreeDataGridTextAlignment.End => Math.Max(0, room), _ => 0 };
        double height = Math.Min(content.Height, Owner!.DefaultRowHeight);
        return new Rect(content.X + Owner.Snap(start), content.Y + Owner.Snap(Math.Max(0, (height - 1 - box.Height) / 2)), box.Width, Math.Min(box.Height, height));
    }

    private Rect ExpanderRect => new(Row!.Level * Owner!.Indent + 2, 0, TreeDataGrid.ExpanderWidth, Math.Min(RenderSize.Height, Owner.DefaultRowHeight));

    internal TreeDataGridHitTestArea AreaAt(Point point)
    {
        if (Row is { HasChildren: true } && HasExpander && ExpanderRect.Contains(point))
        {
            return TreeDataGridHitTestArea.Expander;
        }

        return _content is CheckBox && Rect.Inflate(BoxRect(ContentRect(RenderSize)), 3, 3).Contains(point) ? TreeDataGridHitTestArea.CheckBox : TreeDataGridHitTestArea.Cell;
    }

    // ---- Drawing ----

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty || e.Property == ForegroundProperty || e.Property == BorderBrushProperty)
        {
            InvalidateVisual();
        }
        else if (e.Property == FontFamilyProperty || e.Property == FontSizeProperty || e.Property == FontWeightProperty || e.Property == FontStyleProperty || e.Property == FontStretchProperty)
        {
            _textFor = null;
            InvalidateVisual();
        }
    }

    private bool IsSet(DependencyProperty property, out bool byTrigger)
    {
        BaseValueSource source = DependencyPropertyHelper.GetValueSource(this, property).BaseValueSource;
        byTrigger = source == BaseValueSource.StyleTrigger;
        return source is not (BaseValueSource.Default or BaseValueSource.Inherited or BaseValueSource.DefaultStyle);
    }

    /// <summary>Draws the background, the arrow of the hierarchy, the text, the lines and the frame of the keyboard.</summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Row is not { } row || Column is not { } column || Owner is not { } grid || _format is not { } format || !double.IsFinite(RenderSize.Width))
        {
            return;
        }

        Rect all = new(RenderSize);
        TreeDataGridPalette colors = grid.Palette;
        TreeDataGridColumnDefinition definition = column.Definition;
        bool rowSelected = _presenter!.ShowsSelected;
        bool selected = rowSelected || (IsSelected && grid.ShowSelectionHighlight);
        Brush selection = grid.LooksActive ? colors.Selected : colors.SelectedInactive;
        Brush? own = IsSet(BackgroundProperty, out bool chosen) ? Background : null;
        own = chosen ? own : format.Background ?? own;
        Brush? fill = chosen && own is not null ? own
            : own is not null ? selected ? TreeDataGridPalette.Mix(selection, own, 0.6) : own
            : selected && !rowSelected ? selection
            : definition.Kind == TreeDataGridColumnKind.RowHeader && !selected ? colors.Header
            : null;
        double bottom = grid.GridLines.HasFlag(TreeDataGridLines.Horizontal) ? 1 : 0;

        // (without a color it is still there for the mouse; the line of the row stays)
        drawingContext.DrawRectangle(fill ?? Brushes.Transparent, null, new Rect(0, 0, all.Width, Math.Max(0, all.Height - bottom)));
        Brush behind = fill ?? (_presenter.Fill == Brushes.Transparent ? colors.Back : _presenter.Fill);
        Brush text = format.Foreground ?? (IsSet(ForegroundProperty, out _) ? Foreground : definition.HasCells ? selected ? colors.SelectedText : colors.Text : colors.Dim);
        if (grid.IsEnabled && !(definition.IsEnabledFor(row.Item) && grid.IsRowUsable(row)))
        {
            text = TreeDataGridPalette.Mix(text, behind, 0.45);
        }

        if (HasExpander && row.HasChildren)
        {
            Rect box = ExpanderRect;
            bool hot = grid.HotExpander == row;
            Pen pen = TreeDataGridPalette.Pen(hot ? text : TreeDataGridPalette.Mix(text, behind, 0.7), 1.4, round: true);
            double x = grid.Snap(box.X + box.Width / 2), y = grid.Snap(box.Y + (box.Height - bottom) / 2);
            if (row.ShowsChildren)
            {
                Chevron(drawingContext, pen, new Point(x - 4, y - 2), new Point(x, y + 2), new Point(x + 4, y - 2));
            }
            else
            {
                Chevron(drawingContext, pen, new Point(x - 2, y - 4), new Point(x + 2, y), new Point(x - 2, y + 4));
            }
        }

        Rect content = ContentRect(RenderSize);
        content.Height = Math.Max(0, content.Height - bottom);
        if (!grid.OnCellPainting(this, drawingContext, content, text) && _content is null && _editor is null)
        {
            RenderContent(drawingContext, content, text);
        }

        if (_editor is not null && column is not TreeDataGridTemplateColumn && content.Width > 3 && content.Height > 3)
        {
            drawingContext.DrawRoundedRectangle(colors.Back, TreeDataGridPalette.Pen(grid.EditorError is null ? colors.Accent : colors.Error, 1.5),
                new Rect(content.X + 1, content.Y + 1, content.Width - 2.5, content.Height - 2), 2, 2);
        }

        if (grid.GridLines.HasFlag(TreeDataGridLines.Vertical) && all.Width > 1)
        {
            drawingContext.DrawRectangle(colors.Line, null, new Rect(all.Width - 1, 0, 1, all.Height));
        }

        if (grid.ShowsFocus && IsCurrent && grid.ActualSource.SelectionUnit == TreeDataGridSelectionUnit.Cell && all.Width > 4 && all.Height > 4)
        {
            drawingContext.DrawRoundedRectangle(null, TreeDataGridPalette.Pen(colors.Accent, 1.5), new Rect(1, 1, all.Width - 2.5, all.Height - 2.5), 2, 2);
        }
    }

    internal static void Chevron(DrawingContext g, Pen pen, Point a, Point b, Point c)
    {
        StreamGeometry geometry = new();
        using (StreamGeometryContext path = geometry.Open())
        {
            path.BeginFigure(a, isFilled: false, isClosed: false);
            path.LineTo(b, true, true);
            path.LineTo(c, true, true);
        }

        geometry.Freeze();
        g.DrawGeometry(null, pen, geometry);
    }

    /// <summary>Draws the picture and the text. A class of the application can draw something else in the same place.</summary>
    /// <param name="drawingContext">What to draw on.</param>
    /// <param name="bounds">The place: the cell without the levels and the arrow of the hierarchy.</param>
    /// <param name="foreground">The color of the text.</param>
    protected virtual void RenderContent(DrawingContext drawingContext, Rect bounds, Brush foreground)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        TreeDataGrid grid = Owner!;
        TreeDataGridCellFormattingEventArgs format = _format!;
        double x = bounds.X + Padding.Left, width = bounds.Width - Padding.Left - Padding.Right;
        double line = Math.Min(bounds.Height, grid.DefaultRowHeight - 1);
        if (format.Image is { } image)
        {
            Size size = ImageSize(image);
            Rect place = new(x, bounds.Y + grid.Snap(Math.Max(0, (line - size.Height) / 2)), size.Width, size.Height);
            grid.Upright(drawingContext, x, size.Width, () => drawingContext.DrawImage(image, place));
            x += size.Width + 4;
            width -= size.Width + 4;
        }

        if (width <= 0 || format.Text.Length == 0)
        {
            return;
        }

        bool wraps = Column!.Definition.WrapsText;
        if (_text is null || _textFor != (format.Text, width, bounds.Height, foreground))
        {
            // One line is cut off; more lines only where the row ends.
            string shown = wraps ? format.Text : format.Text.ReplaceLineEndings(" ");
            _text = grid.TextOf(shown, this, foreground, format.FontWeight);
            _text.MaxTextWidth = width;
            _text.Trimming = Column.Definition.TrimsText ? TextTrimming.CharacterEllipsis : TextTrimming.None;
            _text.TextAlignment = AlignmentOf(Column.TextAlignment);
            if (wraps)
            {
                _text.MaxTextHeight = Math.Max(grid.LineHeight, bounds.Height - 5);
            }
            else
            {
                _text.MaxLineCount = 1;
            }

            _textFor = (format.Text, width, bounds.Height, foreground);
        }

        Point at = new(x, bounds.Y + (wraps ? 4 : grid.Snap((bounds.Height - _text.Height) / 2)));
        grid.PaintBelowText(drawingContext, Column, _text, at);
        grid.DrawText(drawingContext, _text, at);
    }

    internal static TextAlignment AlignmentOf(TreeDataGridTextAlignment alignment) => alignment switch
    {
        TreeDataGridTextAlignment.Center => TextAlignment.Center,
        TreeDataGridTextAlignment.End => TextAlignment.Right,
        _ => TextAlignment.Left,
    };

    // ---- The tooltip of a text that is cut off ----

    private object? _tip;

    /// <inheritdoc/>
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (Owner is { ShowCellToolTips: true } && ToolTip is null && Column is TreeDataGridTextColumn { WrapsText: false } && _editor is null && NaturalSize(double.PositiveInfinity).Width > RenderSize.Width + 1)
        {
            ToolTip = _tip = Text;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_tip is not null)
        {
            _tip = null;
            ToolTip = null;
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer? OnCreateAutomationPeer() => new TreeDataGridPartAutomationPeer(this);
}

/// <summary>The header of a column.</summary>
public class TreeDataGridColumnHeader : Control
{
    private static readonly DependencyPropertyKey s_sortDirectionKey = DependencyProperty.RegisterReadOnly(nameof(SortDirection), typeof(ListSortDirection?), typeof(TreeDataGridColumnHeader), new FrameworkPropertyMetadata(null));

    /// <summary>Identifies the <see cref="SortDirection"/> property.</summary>
    public static readonly DependencyProperty SortDirectionProperty = s_sortDirectionKey.DependencyProperty;

    private ContentPresenter? _content;

    static TreeDataGridColumnHeader()
    {
        FocusableProperty.OverrideMetadata(typeof(TreeDataGridColumnHeader), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(TreeDataGridColumnHeader), new FrameworkPropertyMetadata(false));
        ClipToBoundsProperty.OverrideMetadata(typeof(TreeDataGridColumnHeader), new FrameworkPropertyMetadata(true));
        FontWeightProperty.OverrideMetadata(typeof(TreeDataGridColumnHeader), new FrameworkPropertyMetadata(FontWeights.SemiBold));
        PaddingProperty.OverrideMetadata(typeof(TreeDataGridColumnHeader), new FrameworkPropertyMetadata(new Thickness(TreeDataGrid.CellPadding, 0, TreeDataGrid.CellPadding, 0), FrameworkPropertyMetadataOptions.AffectsMeasure));
    }

    internal TreeDataGridColumnHeader(TreeDataGrid grid, TreeDataGridColumn column)
    {
        (Owner, Column) = (grid, column);
        FontWeight = FontWeights.SemiBold;
        if ((column.HeaderStyle ?? grid.HeaderStyle) is { } style)
        {
            ClearValue(FontWeightProperty);
            Style = style;
        }
    }

    /// <summary>The grid.</summary>
    [Browsable(false)]
    public TreeDataGrid Owner { get; }

    /// <summary>The column.</summary>
    [Browsable(false)]
    public TreeDataGridColumn Column { get; }

    /// <summary>The direction in which the rows are ordered by the column, null when they aren't.</summary>
    [Browsable(false)]
    public ListSortDirection? SortDirection => (ListSortDirection?)GetValue(SortDirectionProperty);

    internal void Update()
    {
        bool own = Column.HeaderTemplate is not null || Column.Header is UIElement;
        if (own != _content is not null)
        {
            if (_content is null)
            {
                _content = new ContentPresenter { VerticalAlignment = VerticalAlignment.Center };
                AddVisualChild(_content);
            }
            else
            {
                RemoveVisualChild(_content);
                _content.Content = null;
                _content = null;
            }
        }

        if (_content is not null)
        {
            _content.ContentTemplate = Column.HeaderTemplate;
            _content.Content = Column.Header;
        }

        SetValue(s_sortDirectionKey, Owner.Controller.DirectionOf(Column.Definition));
        InvalidateMeasure();
        InvalidateVisual();
    }

    private double GlyphRoom => SortDirection is null ? 0 : 12 + (Owner.Controller.OrderOf(Column.Definition) > 0 ? 9 : 0);

    internal Size NaturalSize(double width)
    {
        double beside = Padding.Left + Padding.Right + (Column.Definition.CanSort ? 16 : 0);
        if (_content is not null)
        {
            _content.Measure(new Size(double.IsInfinity(width) ? width : Math.Max(0, width - beside), double.PositiveInfinity));
            InvalidateMeasure();
            return new Size(_content.DesiredSize.Width + beside, _content.DesiredSize.Height + 8);
        }

        FormattedText text = Owner.TextOf(Column.Definition.HeaderText, this, Brushes.Black);
        return new Size(Math.Ceiling(text.WidthIncludingTrailingWhitespace) + beside + 1, text.Height + 12);
    }

    /// <inheritdoc/>
    protected override void OnTemplateChanged(ControlTemplate oldTemplate, ControlTemplate newTemplate)
    {
        // (it is drawn, or has the HeaderTemplate of its column)
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => _content is null ? 0 : 1;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 && _content is not null ? _content : throw new ArgumentOutOfRangeException(nameof(index));

    private Rect ContentRect(Size size) => new(Padding.Left, 0, Math.Max(0, size.Width - Padding.Left - Padding.Right - GlyphRoom), size.Height);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        Size size = new(double.IsInfinity(constraint.Width) ? 0 : constraint.Width, double.IsInfinity(constraint.Height) ? 0 : constraint.Height);
        _content?.Measure(ContentRect(size).Size);
        return size;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _content?.Arrange(ContentRect(arrangeBounds));
        return arrangeBounds;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty || e.Property == ForegroundProperty || e.Property == IsMouseOverProperty)
        {
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        Rect all = new(RenderSize);
        if (all.Width < 2 || all.Height < 2)
        {
            return;
        }

        TreeDataGridPalette colors = Owner.Palette;
        bool hot = IsMouseOver && Owner is { IsEnabled: true, CanUserSortColumns: true } && Column.Definition.CanSort;
        drawingContext.DrawRectangle(Background ?? (hot ? colors.HeaderHot : Brushes.Transparent), null, new Rect(0, 0, all.Width, all.Height - 1));
        Brush foreground = DependencyPropertyHelper.GetValueSource(this, ForegroundProperty).BaseValueSource is BaseValueSource.Default or BaseValueSource.Inherited ? colors.HeaderText : Foreground;
        if (SortDirection is { } direction)
        {
            int order = Owner.Controller.OrderOf(Column.Definition);
            double x = Owner.Snap(all.Width - Padding.Right - (order > 0 ? 13 : 4)), y = Owner.Snap(all.Height / 2);
            double way = direction == ListSortDirection.Ascending ? -2 : 2;
            TreeDataGridCell.Chevron(drawingContext, TreeDataGridPalette.Pen(colors.Accent, 1.6, round: true), new Point(x - 4, y - way), new Point(x, y + way), new Point(x + 4, y - way));
            if (order > 0)
            {
                FormattedText number = Owner.TextOf(order.ToString(CultureInfo.CurrentCulture), Owner, colors.Dim);
                number.MaxTextWidth = 12;
                Owner.DrawText(drawingContext, number, new Point(all.Width - Padding.Right - 7, (all.Height - number.Height) / 2));
            }
        }

        Rect content = ContentRect(RenderSize);
        if (_content is null && content.Width > 1)
        {
            FormattedText text = Owner.TextOf(Column.Definition.HeaderText, this, foreground);
            text.MaxTextWidth = content.Width;
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
            text.TextAlignment = TreeDataGridCell.AlignmentOf(Column.TextAlignment);
            Owner.DrawText(drawingContext, text, new Point(content.X, Owner.Snap((all.Height - text.Height) / 2)));
        }

        drawingContext.DrawRectangle(colors.Line, null, new Rect(all.Width - 1, 5, 1, Math.Max(0, all.Height - 10)));
        if (Owner.ShowsColumn && Column.Definition == Owner.Controller.CurrentColumn)
        {
            // The column that the keyboard is on.
            drawingContext.DrawRectangle(colors.Accent, null, new Rect(0, all.Height - 2, all.Width, 2));
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer? OnCreateAutomationPeer() => new TreeDataGridHeaderAutomationPeer(this);
}
