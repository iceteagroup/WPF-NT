// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Windows.Controls;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The content of a column header with filters: the header as it was, the button of the filter menu at its end, and the
/// box of the filter row below.
/// </summary>
internal sealed class DataGridFilterHeader : Grid
{
    /// <summary>The grid's state and the column, given by the template. Not the column itself, which templates can't share.</summary>
    internal sealed record Source(DataGridFilterState State, DataGridColumn Column, DataTemplate Template);

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        "Source", typeof(Source), typeof(DataGridFilterHeader), new PropertyMetadata(null, (d, e) => ((DataGridFilterHeader)d).Build(e.NewValue as Source)));

    private readonly DispatcherTimer _typing;
    private Source _source;
    private ContentPresenter _content;
    private FilterButton _button;
    private Control _box;
    private DataGridColumnHeader _header;
    private DataGridFilterMenu _menu;
    private VerticalAlignment _verticalAlignment;
    private bool _updating;

    public DataGridFilterHeader()
    {
        _typing = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        _typing.Tick += (s, e) => ApplyBox();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    internal DataGridColumn Column => _source?.Column;

    private DataGridFilterState State => _source.State;

    internal static DataTemplate CreateTemplate(DataGridFilterState state, DataGridColumn column, DataTemplate shown)
    {
        var factory = new FrameworkElementFactory(typeof(DataGridFilterHeader));
        factory.SetValue(SourceProperty, new Source(state, column, shown));
        var template = new DataTemplate { VisualTree = factory };
        template.Seal();
        return template;
    }

    /// <summary>The column whose header an element is in.</summary>
    internal static DataGridColumn ColumnOf(DependencyObject element, DataGrid grid)
    {
        for (; element is not null && element != grid; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is DataGridColumnHeader { Column: { } column })
            {
                return column;
            }
        }

        return null;
    }

    /// <summary>The button of the filter menu, when it is shown.</summary>
    internal FrameworkElement MenuButton => _button is { Visibility: Visibility.Visible } ? _button : null;

    /// <summary>The header's own content, or null when it is too small to be clicked.</summary>
    internal FrameworkElement TitlePart => _content is { ActualWidth: > 0, ActualHeight: > 0 } ? _content : null;

    internal bool OpenMenu()
    {
        if (_button is not { Visibility: Visibility.Visible })
        {
            return false;
        }

        _typing.Stop();
        State.Menu?.Close();
        _menu = State.Menu = DataGridFilterMenu.Open(State, Column, _button, this);
        return _menu is not null;
    }

    internal void OnMenuClosed(DataGridFilterMenu menu)
    {
        if (_menu == menu)
        {
            _menu = null;
        }

        if (State.Menu == menu)
        {
            State.Menu = null;
        }
    }

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // Before the text box takes it, which has no line below.
        if (!e.Handled && e.Key == Key.Down && e.KeyboardDevice.Modifiers == 0 && e.OriginalSource == _box)
        {
            ApplyBox();
            FocusCell();
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        // The grid takes these keys for its cells.
        switch (e.Key)
        {
            case Key.Enter:
                ApplyBox();
                e.Handled = true;
                break;
            case Key.Escape when _box is TextBox { Text.Length: > 0 } box:
                box.Text = "";
                ApplyBox();
                e.Handled = true;
                break;
            case Key.Tab when (Keyboard.Modifiers & ~ModifierKeys.Shift) == 0:
                bool back = Keyboard.Modifiers == ModifierKeys.Shift;
                e.Handled = (e.OriginalSource as UIElement)?.MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next)) == true;
                break;
            case Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.F2 or Key.Delete:
                e.Handled = true;
                break;
        }
    }

    private void Build(Source source)
    {
        // A template that is taken away takes its values with it; the parts are still there to be unloaded.
        if (source is null)
        {
            return;
        }

        _source = source;
        Children.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        (_box, _button) = (null, null);

        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _content = new ContentPresenter { ContentTemplate = source.Template, RecognizesAccessKey = true, VerticalAlignment = VerticalAlignment.Center };
        _content.SetBinding(ContentPresenter.ContentProperty, new Data.Binding());
        _content.SetBinding(ContentPresenter.ContentStringFormatProperty, new Data.Binding(nameof(DataGridColumn.HeaderStringFormat)) { Source = source.Column });
        Children.Add(_content);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_source is null)
        {
            return;
        }

        State.Updated -= Update;
        State.Updated += Update;
        // The button belongs at the end of the header, and the box is as wide as the header.
        for (DependencyObject parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is DataGridColumnHeader header)
            {
                if (_header != header)
                {
                    _header = header;
                    // What the header has by itself, and not from the filter header that a new template replaced.
                    header.InvalidateProperty(Control.HorizontalContentAlignmentProperty);
                    header.InvalidateProperty(Control.VerticalContentAlignmentProperty);
                    _content.HorizontalAlignment = header.HorizontalContentAlignment;
                    header.SetCurrentValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
                    _verticalAlignment = header.VerticalContentAlignment;
                }

                break;
            }
        }

        Update();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _typing.Stop();
        CloseMenu();
        if (_source is null)
        {
            return;
        }

        State.Updated -= Update;
        if (_header is { } header)
        {
            _header = null;
            // Another column's filter header may have it already.
            if (header.ContentTemplate?.VisualTree?.Type != typeof(DataGridFilterHeader))
            {
                header.InvalidateProperty(Control.HorizontalContentAlignmentProperty);
                header.InvalidateProperty(Control.VerticalContentAlignmentProperty);
            }
        }
    }

    private void CloseMenu()
    {
        _menu?.Close();
        _menu = null;
    }

    private void Update()
    {
        DataGridFilterState state = State;
        FilterReader reader = state.CanFilter(Column) ? state.Reader(Column) : null;
        DataGridColumnFilter filter = reader is null ? null : state.Filters[reader.Member];
        string name = PartName(state);

        if (state.ShowsMenus && _button is null)
        {
            _button = new FilterButton { Margin = new Thickness(4, 0, 0, 0) };
            _button.Click += (s, e) => OpenMenu();
            SetColumn(_button, 1);
            Children.Add(_button);
        }

        if (_button is not null)
        {
            _button.Visibility = !state.ShowsMenus ? Visibility.Collapsed : reader is null ? Visibility.Hidden : Visibility.Visible;
            _button.IsActive = filter is { IsEmpty: false };
            AutomationProperties.SetName(_button, name);
            AutomationProperties.SetItemStatus(_button, filter is null ? "" : Describe(state, filter));
        }

        // With a filter row the texts are in one line and the boxes below them in another, whatever each header has.
        if (_header is { } header)
        {
            header.SetCurrentValue(Control.VerticalContentAlignmentProperty, state.ShowsRow ? VerticalAlignment.Stretch : _verticalAlignment);
            RowDefinitions[0].Height = state.ShowsRow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            RowDefinitions[0].MinHeight = state.ShowsRow ? Math.Max(0, state.HeaderHeight - header.Padding.Top - header.Padding.Bottom - 2) : 0;
            RowDefinitions[1].Height = state.ShowsRow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        }

        UpdateBox(state, reader, filter, name);
    }

    private string PartName(DataGridFilterState state) =>
        string.Format(CultureInfo.CurrentCulture, state.Text("ButtonText"), HeaderText(Column));

    /// <summary>What the header says, for the names of the parts.</summary>
    internal static string HeaderText(DataGridColumn column) => column.Header switch
    {
        null => FilterReader.MemberOf(column) ?? "",
        TextBlock text => text.Text,
        FrameworkElement element when AutomationProperties.GetName(element) is { Length: > 0 } name => name,
        ContentControl { Content: string text } => text,
        UIElement => FilterReader.MemberOf(column) ?? "",
        var header => GridVisualData.Text(header),
    };

    private static string Describe(DataGridFilterState state, DataGridColumnFilter filter)
    {
        string values = filter.Values is { } list ? string.Format(CultureInfo.CurrentCulture, state.Text("SelectedText"), list.Count) : "";
        return filter.Condition.Length == 0 ? values : values.Length == 0 ? filter.Condition : $"{filter.Condition}, {values}";
    }

    private void UpdateBox(DataGridFilterState state, FilterReader reader, DataGridColumnFilter filter, string name)
    {
        bool shows = state.ShowsRow && reader is not null;
        bool check = reader?.Kind == FilterKind.Boolean;
        if (_box is not null && (!shows || check != _box is FilterCheckBox))
        {
            Children.Remove(_box);
            _box = null;
        }

        if (!shows)
        {
            return;
        }

        if (_box is null)
        {
            if (check)
            {
                var box = new FilterCheckBox { HorizontalAlignment = _content.HorizontalAlignment, VerticalAlignment = VerticalAlignment.Center };
                // The theme's check box: its style is not found for a class of our own.
                box.SetResourceReference(StyleProperty, typeof(CheckBox));
                box.Checked += OnBoxChanged;
                box.Unchecked += OnBoxChanged;
                box.Indeterminate += OnBoxChanged;
                _box = box;
            }
            else
            {
                var box = new TextBox { MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Normal, VerticalContentAlignment = VerticalAlignment.Center };
                box.TextChanged += OnBoxChanged;
                box.LostKeyboardFocus += (s, e) => ApplyBox();
                _box = box;
            }

            _box.Margin = new Thickness(0, 4, 0, 4);
            SetRow(_box, 1);
            SetColumnSpan(_box, 2);
            Children.Add(_box);
        }

        AutomationProperties.SetName(_box, name);
        _updating = true;
        try
        {
            if (_box is FilterCheckBox checkBox)
            {
                checkBox.IsChecked = bool.TryParse(filter?.Condition.TrimStart('='), out bool value) ? value : null;
            }
            else if (_box is TextBox textBox)
            {
                WpfNt.Windows.Controls.TextInput.SetPlaceholder(textBox, filter?.Values is null ? state.Text("BoxPlaceholder") : Describe(state, new DataGridColumnFilter(reader.Member) { Values = filter.Values }));
                if (!_typing.IsEnabled && textBox.Text != (filter?.Condition ?? ""))
                {
                    textBox.Text = filter?.Condition ?? "";
                }
            }
        }
        finally
        {
            _updating = false;
        }

        MarkInvalid(reader);
    }

    /// <summary>A condition that can't be read (a number or date with a mistake) does not filter; its text shows that.</summary>
    private void MarkInvalid(FilterReader reader)
    {
        if (_box is TextBox box && reader is not null)
        {
            if (FilterCondition.Parse(box.Text, reader.Kind, reader.Culture) is { IsValid: false } && !box.Text.EndsWith("..", StringComparison.Ordinal) && box.Text.Trim() is not (">" or "<" or ">=" or "<=" or "!"))
            {
                box.Foreground = ModernTheme.Brush(GridVisualPaint.Danger(box));
            }
            else
            {
                box.ClearValue(Control.ForegroundProperty);
            }
        }
    }

    private void OnBoxChanged(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _typing.Stop();
        _typing.Start();
        if (_box is FilterCheckBox)
        {
            ApplyBox();
        }
    }

    /// <summary>The text of a box with the letters typed just now, which it adds when the dispatcher has nothing else to do.</summary>
    internal static string TextOf(TextBox box)
    {
        Documents.TextEditorTyping._FlushPendingInputItems(box.TextEditor);
        return box.Text;
    }

    private void ApplyBox()
    {
        if (_box is TextBox typed)
        {
            _ = TextOf(typed);
        }

        if (!_typing.IsEnabled)
        {
            return;
        }

        _typing.Stop();
        if (_box is not null && FilterReader.MemberOf(Column) is { } member)
        {
            string condition = _box is FilterCheckBox check ? (check.IsChecked is { } value ? "=" + value : "") : ((TextBox)_box).Text;
            State.Filters.Set(member, condition, State.Filters[member]?.Values);
            MarkInvalid(State.Reader(Column));
        }
    }

    private void FocusCell()
    {
        DataGrid grid = State.Grid;
        object item = grid.CurrentItem is { } current && current != DependencyProperty.UnsetValue && grid.Items.Contains(current) ? current
            : grid.Items.Count > 0 ? grid.Items[0] : null;
        if (item is null)
        {
            return;
        }

        grid.ScrollIntoView(item, Column);
        grid.UpdateLayout();
        grid.CurrentCell = new DataGridCellInfo(item, Column);
        for (DependencyObject node = Column.GetCellContent(item); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is DataGridCell cell)
            {
                cell.Focus();
                break;
            }
        }
    }

    /// <summary>Not set, then checked, then unchecked: the first click shows the checked rows.</summary>
    private sealed class FilterCheckBox : CheckBox
    {
        public FilterCheckBox()
        {
            IsThreeState = true;
            IsChecked = null;
        }

        protected internal override void OnToggle() => SetCurrentValue(IsCheckedProperty, IsChecked switch { null => true, true => false, _ => (bool?)null });
    }
}

/// <summary>The funnel in a column header: an outline, filled in the accent color while the column is filtered.</summary>
internal sealed class FilterButton : Button
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        "IsActive", typeof(bool), typeof(FilterButton), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public FilterButton()
    {
        OverridesDefaultStyle = true;
        // One tab stop per column before the cells would be in the way: Ctrl+Shift+L opens the menu.
        IsTabStop = false;
        VerticalAlignment = VerticalAlignment.Center;
        FocusVisualStyle = null;
        Cursor = Cursors.Arrow;
    }

    internal bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    protected override Size MeasureOverride(Size constraint) => new(20, 20);

    protected override Size ArrangeOverride(Size arrangeBounds) => arrangeBounds;

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsKeyboardFocusedProperty || e.Property == ForegroundProperty)
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var bounds = new Rect(RenderSize);
        Brush text = Foreground ?? Brushes.Gray;
        drawingContext.DrawRectangle(Brushes.Transparent, null, bounds);
        if (IsMouseOver || IsPressed || IsKeyboardFocused)
        {
            drawingContext.PushOpacity(IsPressed ? 0.2 : 0.1);
            drawingContext.DrawRoundedRectangle(text, null, bounds, 4, 4);
            drawingContext.Pop();
        }

        Color accent = NavigationTheme.Accent(this, "DataGridFilter.Active", "#4F46E5", "#A5A0FF");
        double size = 14;
        var box = new Rect((bounds.Width - size) / 2, (bounds.Height - size) / 2, size, size);
        double scale = size / 24;
        bool unmirrored = ModernDraw.PushUnmirror(drawingContext, this, box);
        drawingContext.PushTransform(new MatrixTransform(scale, 0, 0, scale, box.X, box.Y));
        drawingContext.PushOpacity(IsActive || IsMouseOver || IsKeyboardFocused ? 1 : 0.65);
        Brush brush = IsActive ? ModernTheme.Brush(accent) : text;
        // Not a frozen pen: some themes' brushes are bound or animated.
        var pen = new Pen(brush, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        drawingContext.DrawGeometry(IsActive ? brush : null, pen, Symbols.Geometry(Symbol.Filter));
        drawingContext.Pop();
        drawingContext.Pop();
        if (unmirrored)
        {
            drawingContext.Pop();
        }

        if (IsKeyboardFocused)
        {
            drawingContext.DrawRoundedRectangle(null, ModernDraw.Pen(ModernTheme.Brush(accent), 1.5), new Rect(0.75, 0.75, Math.Max(0, bounds.Width - 1.5), Math.Max(0, bounds.Height - 1.5)), 4, 4);
        }
    }
}
