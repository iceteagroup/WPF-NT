// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A grid whose rows can have children: a tree with columns, or a flat table. It orders and filters the rows, selects rows or
///  cells, lets the user change values and drag rows to other places, and stays fast with hundreds of thousands of rows.
/// </summary>
/// <remarks>
///  <para>
///   The rows come from <see cref="ItemsSource"/> with <see cref="ChildrenMemberPath"/> for the children, or from a
///   <see cref="TreeDataGridSource"/> of a view model, which can also bring the columns.
///  </para>
///  <para>
///   Keys: the arrows move and open rows, letters search, F2 edits, Enter activates, Ctrl+C copies. Ctrl+Left and Ctrl+Right go
///   to another column, F3 orders by it, Ctrl+Plus and Ctrl+Minus change its width. Alt with an arrow moves a row.
///  </para>
/// </remarks>
/// <example>
/// <code>
/// &lt;suite:TreeDataGrid xmlns:suite="urn:wpf-nt:suite" ItemsSource="{Binding Projects}" ChildrenMemberPath="Tasks"&gt;
///   &lt;suite:TreeDataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*"/&gt;
///   &lt;suite:TreeDataGridTextColumn Header="Cost" Binding="{Binding Cost}" StringFormat="C0"/&gt;
///   &lt;suite:TreeDataGridCheckBoxColumn Header="Approved" Binding="{Binding Approved}"/&gt;
/// &lt;/suite:TreeDataGrid&gt;
/// </code>
/// </example>
[ToolboxItem(true)]
[DefaultProperty(nameof(Columns))]
[DefaultEvent(nameof(SelectionChanged))]
[ContentProperty(nameof(Columns))]
[Description("A grid whose rows can have children, with sorting, filtering, editing and drag and drop.")]
public partial class TreeDataGrid : Control, ITreeDataGridView
{
    /// <summary>Identifies the <see cref="ItemsSource"/> property.</summary>
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(nameof(ItemsSource), typeof(object), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnItemsSourceChanged));

    /// <summary>Identifies the <see cref="Source"/> property.</summary>
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(TreeDataGridSource), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnSourceSet));

    /// <summary>Identifies the <see cref="ChildrenMemberPath"/> property.</summary>
    public static readonly DependencyProperty ChildrenMemberPathProperty = DependencyProperty.Register(nameof(ChildrenMemberPath), typeof(string), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnPathChanged));

    /// <summary>Identifies the <see cref="HasChildrenMemberPath"/> property.</summary>
    public static readonly DependencyProperty HasChildrenMemberPathProperty = DependencyProperty.Register(nameof(HasChildrenMemberPath), typeof(string), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnPathChanged));

    /// <summary>Identifies the <see cref="IsExpandedMemberPath"/> property.</summary>
    public static readonly DependencyProperty IsExpandedMemberPathProperty = DependencyProperty.Register(nameof(IsExpandedMemberPath), typeof(string), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnPathChanged));

    /// <summary>Identifies the <see cref="Filter"/> property.</summary>
    public static readonly DependencyProperty FilterProperty = DependencyProperty.Register(nameof(Filter), typeof(Func<object, bool>), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnFilterSet));

    /// <summary>Identifies the <see cref="ColumnFitting"/> property.</summary>
    public static readonly DependencyProperty ColumnFittingProperty = DependencyProperty.Register(nameof(ColumnFitting), typeof(TreeDataGridColumnFitting), typeof(TreeDataGrid), new FrameworkPropertyMetadata(TreeDataGridColumnFitting.Standard, OnLayoutSet));

    /// <summary>Identifies the <see cref="FrozenColumnCount"/> property.</summary>
    public static readonly DependencyProperty FrozenColumnCountProperty = DependencyProperty.Register(nameof(FrozenColumnCount), typeof(int), typeof(TreeDataGrid), new FrameworkPropertyMetadata(0, OnLayoutSet), static v => (int)v is >= 0);

    /// <summary>Identifies the <see cref="HeadersVisible"/> property.</summary>
    public static readonly DependencyProperty HeadersVisibleProperty = DependencyProperty.Register(nameof(HeadersVisible), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true, OnLayoutSet));

    /// <summary>Identifies the <see cref="HeaderHeight"/> property.</summary>
    public static readonly DependencyProperty HeaderHeightProperty = DependencyProperty.Register(nameof(HeaderHeight), typeof(double), typeof(TreeDataGrid), new FrameworkPropertyMetadata(0.0, OnLayoutSet), static v => (double)v is >= 0);

    /// <summary>Identifies the <see cref="RowHeight"/> property.</summary>
    public static readonly DependencyProperty RowHeightProperty = DependencyProperty.Register(nameof(RowHeight), typeof(double), typeof(TreeDataGrid), new FrameworkPropertyMetadata(0.0, OnLayoutSet), static v => (double)v is >= 0);

    /// <summary>Identifies the <see cref="Indent"/> property.</summary>
    public static readonly DependencyProperty IndentProperty = DependencyProperty.Register(nameof(Indent), typeof(double), typeof(TreeDataGrid), new FrameworkPropertyMetadata(16.0, OnLayoutSet), static v => (double)v is >= 0);

    /// <summary>Identifies the <see cref="GridLines"/> property.</summary>
    public static readonly DependencyProperty GridLinesProperty = DependencyProperty.Register(nameof(GridLines), typeof(TreeDataGridLines), typeof(TreeDataGrid), new FrameworkPropertyMetadata(TreeDataGridLines.Horizontal, OnLookSet));

    /// <summary>Identifies the <see cref="AlternatingRows"/> property.</summary>
    public static readonly DependencyProperty AlternatingRowsProperty = DependencyProperty.Register(nameof(AlternatingRows), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(false, OnLookSet));

    /// <summary>Identifies the <see cref="AlternatingRowBackground"/> property.</summary>
    public static readonly DependencyProperty AlternatingRowBackgroundProperty = DependencyProperty.Register(nameof(AlternatingRowBackground), typeof(Brush), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnLookSet));

    /// <summary>Identifies the <see cref="ShowSelectionHighlight"/> property.</summary>
    public static readonly DependencyProperty ShowSelectionHighlightProperty = DependencyProperty.Register(nameof(ShowSelectionHighlight), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true, OnLookSet));

    /// <summary>Identifies the <see cref="RowStyle"/> property.</summary>
    public static readonly DependencyProperty RowStyleProperty = DependencyProperty.Register(nameof(RowStyle), typeof(Style), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnStyleSet));

    /// <summary>Identifies the <see cref="CellStyle"/> property.</summary>
    public static readonly DependencyProperty CellStyleProperty = DependencyProperty.Register(nameof(CellStyle), typeof(Style), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnStyleSet));

    /// <summary>Identifies the <see cref="HeaderStyle"/> property.</summary>
    public static readonly DependencyProperty HeaderStyleProperty = DependencyProperty.Register(nameof(HeaderStyle), typeof(Style), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnStyleSet));

    /// <summary>Identifies the <see cref="EmptyText"/> property.</summary>
    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(nameof(EmptyText), typeof(string), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnLookSet));

    /// <summary>Identifies the <see cref="ShowCellToolTips"/> property.</summary>
    public static readonly DependencyProperty ShowCellToolTipsProperty = DependencyProperty.Register(nameof(ShowCellToolTips), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="IsReadOnly"/> property.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(nameof(IsReadOnly), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(false, OnReadOnlySet));

    /// <summary>Identifies the <see cref="CanUserSortColumns"/> property.</summary>
    public static readonly DependencyProperty CanUserSortColumnsProperty = DependencyProperty.Register(nameof(CanUserSortColumns), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="AllowTriStateSorting"/> property.</summary>
    public static readonly DependencyProperty AllowTriStateSortingProperty = DependencyProperty.Register(nameof(AllowTriStateSorting), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(false));

    /// <summary>Identifies the <see cref="CanUserResetSort"/> property.</summary>
    public static readonly DependencyProperty CanUserResetSortProperty = DependencyProperty.Register(nameof(CanUserResetSort), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="CanUserResizeColumns"/> property.</summary>
    public static readonly DependencyProperty CanUserResizeColumnsProperty = DependencyProperty.Register(nameof(CanUserResizeColumns), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="CanUserReorderRows"/> property.</summary>
    public static readonly DependencyProperty CanUserReorderRowsProperty = DependencyProperty.Register(nameof(CanUserReorderRows), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(false));

    /// <summary>Identifies the <see cref="IsTextSearchEnabled"/> property.</summary>
    public static readonly DependencyProperty IsTextSearchEnabledProperty = DependencyProperty.Register(nameof(IsTextSearchEnabled), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="RowActivationGestures"/> property.</summary>
    public static readonly DependencyProperty RowActivationGesturesProperty = DependencyProperty.Register(nameof(RowActivationGestures), typeof(TreeDataGridActivationGestures), typeof(TreeDataGrid), new FrameworkPropertyMetadata(TreeDataGridActivationGestures.Default));

    /// <summary>Identifies the <see cref="RowActivationCommand"/> property.</summary>
    public static readonly DependencyProperty RowActivationCommandProperty = DependencyProperty.Register(nameof(RowActivationCommand), typeof(ICommand), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null));

    /// <summary>Identifies the <see cref="RowActivationCommandParameter"/> property.</summary>
    public static readonly DependencyProperty RowActivationCommandParameterProperty = DependencyProperty.Register(nameof(RowActivationCommandParameter), typeof(object), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null));

    /// <summary>Identifies the <see cref="SelectionMode"/> property.</summary>
    public static readonly DependencyProperty SelectionModeProperty = DependencyProperty.Register(nameof(SelectionMode), typeof(TreeDataGridSelectionMode), typeof(TreeDataGrid), new FrameworkPropertyMetadata(TreeDataGridSelectionMode.Single, OnSourceOptionSet));

    /// <summary>Identifies the <see cref="SelectionUnit"/> property.</summary>
    public static readonly DependencyProperty SelectionUnitProperty = DependencyProperty.Register(nameof(SelectionUnit), typeof(TreeDataGridSelectionUnit), typeof(TreeDataGrid), new FrameworkPropertyMetadata(TreeDataGridSelectionUnit.Row, OnSourceOptionSet));

    /// <summary>Identifies the <see cref="PreserveSelectionOnSourceReset"/> property.</summary>
    public static readonly DependencyProperty PreserveSelectionOnSourceResetProperty = DependencyProperty.Register(nameof(PreserveSelectionOnSourceReset), typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(true, OnSourceOptionSet));

    /// <summary>Identifies the <see cref="SelectedItem"/> property.</summary>
    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(nameof(SelectedItem), typeof(object), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedItemSet));

    /// <summary>Identifies the <see cref="SelectedItems"/> property.</summary>
    public static readonly DependencyProperty SelectedItemsProperty = DependencyProperty.Register(nameof(SelectedItems), typeof(IList), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnSelectedItemsSet));

    /// <summary>
    ///  Identifies the attached property that says that a double click or tap on an element in a cell doesn't activate the row.
    /// </summary>
    public static readonly DependencyProperty IgnoreRowActivationProperty = DependencyProperty.RegisterAttached("IgnoreRowActivation", typeof(bool), typeof(TreeDataGrid), new FrameworkPropertyMetadata(false));

    private readonly TreeDataGridController _controller;
    private readonly TreeDataGridSource _own = new();
    private readonly List<TreeDataGridColumn> _generated = [];
    private Relay _relay;
    private TreeDataGridSource _source;
    private object? _pendingSelection;
    private INotifyCollectionChanged? _selectedList;
    private bool _syncing;

    static TreeDataGrid()
    {
        FocusableProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));
        FocusVisualStyleProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(null));
        BorderThicknessProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(new Thickness(1), OnLayoutSet));
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));
        UseLayoutRoundingProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(true));
        KeyboardNavigation.DirectionalNavigationProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(KeyboardNavigationMode.None));
        KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(TreeDataGrid), new FrameworkPropertyMetadata(KeyboardNavigationMode.Local));
        EventManager.RegisterClassHandler(typeof(TreeDataGrid), Mouse.QueryCursorEvent, new QueryCursorEventHandler((s, e) => ((TreeDataGrid)s).OnQueryCursorOver(e)));
    }

    /// <summary>Creates an empty grid.</summary>
    public TreeDataGrid()
    {
        _controller = new TreeDataGridController(this);
        _automation = new TreeDataGridAutomation(this, _controller);
        Columns = new TreeDataGridColumnCollection(this);
        _body = new TreeDataGridBody(this);
        _headers = new TreeDataGridHeaderRow(this);
        _scroller = new TreeDataGridScroller(this) { Content = _body };
        _overlay = new TreeDataGridOverlay(this);
        AddVisualChild(_scroller);
        AddVisualChild(_headers);
        AddVisualChild(_overlay);
        _source = _own;
        _relay = new Relay(this, _source);
        FollowTheme();
    }

    /// <summary>Whether a double click or tap on an element in a cell doesn't activate the row.</summary>
    [AttachedPropertyBrowsableForChildren(IncludeDescendants = true)]
    public static bool GetIgnoreRowActivation(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IgnoreRowActivationProperty);
    }

    /// <summary>Sets whether a double click or tap on an element in a cell doesn't activate the row.</summary>
    public static void SetIgnoreRowActivation(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IgnoreRowActivationProperty, value);
    }

    /// <summary>The items at the top: a list, a DataTable. Lists that tell of their changes are followed.</summary>
    [Category("Data")]
    [Description("The items at the top: a list, a DataTable. Lists that tell of their changes are followed.")]
    public object? ItemsSource { get => GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }

    /// <summary>
    ///  Rows of a view model, with their order, filter and selection, and columns when <see cref="Columns"/> is empty. Several
    ///  grids can show the same. Null for those of <see cref="ItemsSource"/>.
    /// </summary>
    [Category("Data")]
    [Description("Rows of a view model, with their order, filter and selection.")]
    public TreeDataGridSource? Source { get => (TreeDataGridSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>The property of an item that has its children, without a value for rows without a hierarchy.</summary>
    [Category("Data")]
    [Description("The property of an item that has its children, without a value for rows without a hierarchy.")]
    public string? ChildrenMemberPath { get => (string?)GetValue(ChildrenMemberPathProperty); set => SetValue(ChildrenMemberPathProperty, value); }

    /// <summary>The property of an item that says whether it has children, so that they aren't read before it is opened.</summary>
    [Category("Data")]
    [Description("The property of an item that says whether it has children, so that they aren't read before it is opened.")]
    public string? HasChildrenMemberPath { get => (string?)GetValue(HasChildrenMemberPathProperty); set => SetValue(HasChildrenMemberPathProperty, value); }

    /// <summary>The property of an item that says whether it is expanded, and gets what the user does.</summary>
    [Category("Data")]
    [Description("The property of an item that says whether it is expanded, and gets what the user does.")]
    public string? IsExpandedMemberPath { get => (string?)GetValue(IsExpandedMemberPathProperty); set => SetValue(IsExpandedMemberPathProperty, value); }

    /// <summary>Which items show, null for all. Those above one that shows do too, and are opened.</summary>
    [Browsable(false)]
    public Func<object, bool>? Filter { get => (Func<object, bool>?)GetValue(FilterProperty); set => SetValue(FilterProperty, value); }

    /// <summary>How the columns share the width.</summary>
    [Category("Layout")]
    [Description("How the columns share the width.")]
    public TreeDataGridColumnFitting ColumnFitting { get => (TreeDataGridColumnFitting)GetValue(ColumnFittingProperty); set => SetValue(ColumnFittingProperty, value); }

    /// <summary>How many columns, from the first on, stay in view while the others scroll.</summary>
    [Category("Layout")]
    [Description("How many columns, from the first on, stay in view while the others scroll.")]
    public int FrozenColumnCount { get => (int)GetValue(FrozenColumnCountProperty); set => SetValue(FrozenColumnCountProperty, value); }

    /// <summary>Whether the headers of the columns show.</summary>
    [Category("Appearance")]
    [Description("Whether the headers of the columns show.")]
    public bool HeadersVisible { get => (bool)GetValue(HeadersVisibleProperty); set => SetValue(HeadersVisibleProperty, value); }

    /// <summary>The height of the headers, 0 for that of the font.</summary>
    [Category("Layout")]
    [Description("The height of the headers, 0 for that of the font.")]
    public double HeaderHeight { get => (double)GetValue(HeaderHeightProperty); set => SetValue(HeaderHeightProperty, value); }

    /// <summary>The height of all rows, 0 for what the font, wrapped texts and templates need.</summary>
    [Category("Layout")]
    [Description("The height of all rows, 0 for what the font, wrapped texts and templates need.")]
    public double RowHeight { get => (double)GetValue(RowHeightProperty); set => SetValue(RowHeightProperty, value); }

    /// <summary>How far the rows of each level are moved in.</summary>
    [Category("Layout")]
    [Description("How far the rows of each level are moved in.")]
    public double Indent { get => (double)GetValue(IndentProperty); set => SetValue(IndentProperty, value); }

    /// <summary>The lines between the cells.</summary>
    [Category("Appearance")]
    [Description("The lines between the cells.")]
    public TreeDataGridLines GridLines { get => (TreeDataGridLines)GetValue(GridLinesProperty); set => SetValue(GridLinesProperty, value); }

    /// <summary>Whether every other row has another background.</summary>
    [Category("Appearance")]
    [Description("Whether every other row has another background.")]
    public bool AlternatingRows { get => (bool)GetValue(AlternatingRowsProperty); set => SetValue(AlternatingRowsProperty, value); }

    /// <summary>The background of every other row, without a value one that goes with the theme.</summary>
    [Category("Appearance")]
    [Description("The background of every other row, without a value one that goes with the theme.")]
    public Brush? AlternatingRowBackground { get => (Brush?)GetValue(AlternatingRowBackgroundProperty); set => SetValue(AlternatingRowBackgroundProperty, value); }

    /// <summary>Whether selected rows and cells look different.</summary>
    [Category("Appearance")]
    [Description("Whether selected rows and cells look different.")]
    public bool ShowSelectionHighlight { get => (bool)GetValue(ShowSelectionHighlightProperty); set => SetValue(ShowSelectionHighlightProperty, value); }

    /// <summary>The style of each TreeDataGridRowPresenter. The item is the DataContext, so triggers can depend on it.</summary>
    [Category("Appearance")]
    [Description("The style of each TreeDataGridRowPresenter. The item is the DataContext, so triggers can depend on it.")]
    public Style? RowStyle { get => (Style?)GetValue(RowStyleProperty); set => SetValue(RowStyleProperty, value); }

    /// <summary>The style of each TreeDataGridCell. The item is the DataContext, so triggers can depend on it.</summary>
    [Category("Appearance")]
    [Description("The style of each TreeDataGridCell. The item is the DataContext, so triggers can depend on it.")]
    public Style? CellStyle { get => (Style?)GetValue(CellStyleProperty); set => SetValue(CellStyleProperty, value); }

    /// <summary>The style of each TreeDataGridColumnHeader.</summary>
    [Category("Appearance")]
    [Description("The style of each TreeDataGridColumnHeader.")]
    public Style? HeaderStyle { get => (Style?)GetValue(HeaderStyleProperty); set => SetValue(HeaderStyleProperty, value); }

    /// <summary>What is written below the headers when there are no rows.</summary>
    [Category("Appearance")]
    [Description("What is written below the headers when there are no rows.")]
    public string? EmptyText { get => (string?)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    /// <summary>Whether a cut off text shows whole in a tooltip.</summary>
    [Category("Behavior")]
    [Description("Whether a cut off text shows whole in a tooltip.")]
    public bool ShowCellToolTips { get => (bool)GetValue(ShowCellToolTipsProperty); set => SetValue(ShowCellToolTipsProperty, value); }

    /// <summary>Whether the user can't change values.</summary>
    [Category("Behavior")]
    [Description("Whether the user can't change values.")]
    public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

    /// <summary>Whether a click on a header orders the rows. Shift adds a column to the order, Ctrl takes the order away.</summary>
    [Category("Behavior")]
    [Description("Whether a click on a header orders the rows. Shift adds a column to the order, Ctrl takes the order away.")]
    public bool CanUserSortColumns { get => (bool)GetValue(CanUserSortColumnsProperty); set => SetValue(CanUserSortColumnsProperty, value); }

    /// <summary>Whether a third click on a header takes the order away.</summary>
    [Category("Behavior")]
    [Description("Whether a third click on a header takes the order away.")]
    public bool AllowTriStateSorting { get => (bool)GetValue(AllowTriStateSortingProperty); set => SetValue(AllowTriStateSortingProperty, value); }

    /// <summary>Whether Ctrl and a click on a header take every order away.</summary>
    [Category("Behavior")]
    [Description("Whether Ctrl and a click on a header take every order away.")]
    public bool CanUserResetSort { get => (bool)GetValue(CanUserResetSortProperty); set => SetValue(CanUserResetSortProperty, value); }

    /// <summary>Whether the user can change the widths of columns.</summary>
    [Category("Behavior")]
    [Description("Whether the user can change the widths of columns.")]
    public bool CanUserResizeColumns { get => (bool)GetValue(CanUserResizeColumnsProperty); set => SetValue(CanUserResizeColumnsProperty, value); }

    /// <summary>Whether the user can drag rows to other places, or move them with Alt and the arrows. They move in the lists of the application.</summary>
    [Category("Behavior")]
    [Description("Whether the user can drag rows to other places, or move them with Alt and the arrows. They move in the lists of the application.")]
    public bool CanUserReorderRows { get => (bool)GetValue(CanUserReorderRowsProperty); set => SetValue(CanUserReorderRowsProperty, value); }

    /// <summary>Whether letters that are typed go to the next row that begins with them.</summary>
    [Category("Behavior")]
    [Description("Whether letters that are typed go to the next row that begins with them.")]
    public bool IsTextSearchEnabled { get => (bool)GetValue(IsTextSearchEnabledProperty); set => SetValue(IsTextSearchEnabledProperty, value); }

    /// <summary>What activates a row.</summary>
    [Category("Behavior")]
    [Description("What activates a row.")]
    public TreeDataGridActivationGestures RowActivationGestures { get => (TreeDataGridActivationGestures)GetValue(RowActivationGesturesProperty); set => SetValue(RowActivationGesturesProperty, value); }

    /// <summary>Runs when a row is activated.</summary>
    [Category("Action")]
    [Description("Runs when a row is activated.")]
    public ICommand? RowActivationCommand { get => (ICommand?)GetValue(RowActivationCommandProperty); set => SetValue(RowActivationCommandProperty, value); }

    /// <summary>What the command gets, without a value the item of the row.</summary>
    [Category("Action")]
    [Description("What the command gets, without a value the item of the row.")]
    public object? RowActivationCommandParameter { get => GetValue(RowActivationCommandParameterProperty); set => SetValue(RowActivationCommandParameterProperty, value); }

    /// <summary>How much the user can select.</summary>
    [Category("Behavior")]
    [Description("How much the user can select.")]
    public TreeDataGridSelectionMode SelectionMode { get => (TreeDataGridSelectionMode)GetValue(SelectionModeProperty); set => SetValue(SelectionModeProperty, value); }

    /// <summary>Whether the user selects rows or cells.</summary>
    [Category("Behavior")]
    [Description("Whether the user selects rows or cells.")]
    public TreeDataGridSelectionUnit SelectionUnit { get => (TreeDataGridSelectionUnit)GetValue(SelectionUnitProperty); set => SetValue(SelectionUnitProperty, value); }

    /// <summary>Whether the same items stay selected when other ones come in place of all.</summary>
    [Category("Behavior")]
    [Description("Whether the same items stay selected when other ones come in place of all.")]
    public bool PreserveSelectionOnSourceReset { get => (bool)GetValue(PreserveSelectionOnSourceResetProperty); set => SetValue(PreserveSelectionOnSourceResetProperty, value); }

    /// <summary>The item that was selected last, null for none. Setting it selects only this item, also below a closed row.</summary>
    [Browsable(false)]
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }

    /// <summary>
    ///  The items of the selected rows. A list of the application that can change is kept the same as the selection, both ways;
    ///  without one it is a new list after each change (which a binding gets with <c>Mode=TwoWay</c>).
    /// </summary>
    [Browsable(false)]
    public IList SelectedItems { get => (IList?)GetValue(SelectedItemsProperty) ?? Array.Empty<object>(); set => SetValue(SelectedItemsProperty, value); }

    /// <summary>The source that is shown: <see cref="Source"/>, or the grid's own with the items of <see cref="ItemsSource"/>.</summary>
    [Browsable(false)]
    public TreeDataGridSource ActualSource => _source;

    TreeDataGridSource ITreeDataGridView.Source => _source;

    /// <summary>The rows that show, from the top down.</summary>
    [Browsable(false)]
    public IReadOnlyList<TreeDataGridRow> Rows => _source.Rows;

    /// <summary>The columns. Empty: those of the <see cref="Source"/>.</summary>
    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [MergableProperty(false)]
    [Description("The columns.")]
    public TreeDataGridColumnCollection Columns { get; }

    /// <summary>Makes the cells, null for the usual ones: a class of the application can draw a cell its own way.</summary>
    [Browsable(false)]
    public Func<TreeDataGridColumn, TreeDataGridCell?>? CellFactory { get; set; }

    /// <summary>The selected rows.</summary>
    [Browsable(false)]
    public IReadOnlyList<TreeDataGridRow> SelectedRows => _source.SelectedRows;

    /// <summary>The selected cells, when cells are selected.</summary>
    [Browsable(false)]
    public IReadOnlyList<TreeDataGridCellInfo> SelectedCells => _source.SelectedCells;

    // ---- Doing it from code ----

    /// <summary>Scrolls until a row is in view. The rows above it are opened.</summary>
    /// <returns>False when the item isn't in the source or was filtered out.</returns>
    public bool ScrollIntoView(object item) => item is TreeDataGridRow row ? Show(row) : _source.FindRow(item) is { } found && Show(found);

    /// <summary>Scrolls until the row at a place of the hierarchy is in view. The rows above it are opened.</summary>
    public bool ScrollIntoView(TreeDataGridPath path) => _source.RowAt(path) is { } row && Show(row);

    private bool Show(TreeDataGridRow row)
    {
        if (!_source.Reveal(row))
        {
            return false;
        }

        ScrollTo(row, null);
        return true;
    }

    /// <summary>Lets the user change a cell.</summary>
    /// <returns>False when it can't be changed.</returns>
    public bool BeginEdit(TreeDataGridRow row, TreeDataGridColumn column)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(column);
        return Show(row) && _controller.BeginEdit(new TreeDataGridCellInfo(row, column.Definition));
    }

    /// <summary>The item gets what the user wrote.</summary>
    /// <returns>False when it didn't take it: the editor stays open.</returns>
    public bool CommitEdit() => _controller.EndEdit(cancel: false);

    /// <summary>Ends the editing and leaves the item as it was.</summary>
    public void CancelEdit() => _controller.EndEdit(cancel: true);

    /// <summary>Whether a cell is being edited.</summary>
    [Browsable(false)]
    public bool IsEditing => _controller.IsEditing;

    /// <summary>Copies the selected rows or cells as a table that a spreadsheet understands.</summary>
    public bool CopySelection() => _controller.Copy();

    // ---- Events ----

    /// <summary>Another <see cref="ActualSource"/> is shown.</summary>
    [Category("Data")]
    [Description("Another source is shown.")]
    public event EventHandler? SourceChanged;

    /// <summary>Other rows or cells are selected.</summary>
    [Category("Behavior")]
    [Description("Other rows or cells are selected.")]
    public event EventHandler<TreeDataGridSelectionChangedEventArgs>? SelectionChanged;

    /// <summary>The user activated a row, with a double click or Enter.</summary>
    [Category("Action")]
    [Description("The user activated a row, with a double click or Enter.")]
    public event EventHandler<TreeDataGridRowEventArgs>? RowActivated;

    /// <summary>The user expands a row.</summary>
    [Category("Behavior")]
    [Description("The user expands a row.")]
    public event EventHandler<TreeDataGridRowCancelEventArgs>? RowExpanding;

    /// <summary>A row was expanded.</summary>
    [Category("Behavior")]
    [Description("A row was expanded.")]
    public event EventHandler<TreeDataGridRowEventArgs>? RowExpanded;

    /// <summary>The user collapses a row.</summary>
    [Category("Behavior")]
    [Description("The user collapses a row.")]
    public event EventHandler<TreeDataGridRowCancelEventArgs>? RowCollapsing;

    /// <summary>A row was collapsed.</summary>
    [Category("Behavior")]
    [Description("A row was collapsed.")]
    public event EventHandler<TreeDataGridRowEventArgs>? RowCollapsed;

    /// <summary>The user orders the rows by a column.</summary>
    [Category("Behavior")]
    [Description("The user orders the rows by a column.")]
    public event EventHandler<TreeDataGridSortingEventArgs>? ColumnSorting;

    /// <summary>The rows are in another order.</summary>
    [Category("Behavior")]
    [Description("The rows are in another order.")]
    public event EventHandler? Sorted;

    /// <summary>The editing of a cell begins.</summary>
    [Category("Behavior")]
    [Description("The editing of a cell begins.")]
    public event EventHandler<TreeDataGridCellEditStartingEventArgs>? CellEditStarting;

    /// <summary>An item gets a value from the user.</summary>
    [Category("Behavior")]
    [Description("An item gets a value from the user.")]
    public event EventHandler<TreeDataGridCellEditEndingEventArgs>? CellEditEnding;

    /// <summary>The editing of a cell has ended; Cancel says that the item stayed as it was.</summary>
    [Category("Behavior")]
    [Description("The editing of a cell has ended; Cancel says that the item stayed as it was.")]
    public event EventHandler<TreeDataGridCellEditStartingEventArgs>? CellEditEnded;

    /// <summary>An item didn't take a value.</summary>
    [Category("Behavior")]
    [Description("An item didn't take a value.")]
    public event EventHandler<TreeDataGridCellEditFailedEventArgs>? CellEditFailed;

    /// <summary>The user starts to drag rows.</summary>
    [Category("Drag Drop")]
    [Description("The user starts to drag rows.")]
    public event EventHandler<TreeDataGridRowDragStartingEventArgs>? RowDragStarting;

    /// <summary>The user drags rows over a place.</summary>
    [Category("Drag Drop")]
    [Description("The user drags rows over a place.")]
    public event EventHandler<TreeDataGridRowDropEventArgs>? RowDragOver;

    /// <summary>The user drops rows.</summary>
    [Category("Drag Drop")]
    [Description("The user drops rows.")]
    public event EventHandler<TreeDataGridRowDropEventArgs>? RowDrop;

    /// <summary>A row comes into view.</summary>
    [Category("Appearance")]
    [Description("A row comes into view.")]
    public event EventHandler<TreeDataGridRowEventArgs>? RowPrepared;

    /// <summary>A row goes out of view.</summary>
    [Category("Appearance")]
    [Description("A row goes out of view.")]
    public event EventHandler<TreeDataGridRowEventArgs>? RowClearing;

    /// <summary>A cell begins to show a value.</summary>
    [Category("Appearance")]
    [Description("A cell begins to show a value.")]
    public event EventHandler<TreeDataGridCellEventArgs>? CellPrepared;

    /// <summary>A cell no longer shows a value, and is used for another one.</summary>
    [Category("Appearance")]
    [Description("A cell no longer shows a value, and is used for another one.")]
    public event EventHandler<TreeDataGridCellEventArgs>? CellClearing;

    /// <summary>A cell is about to be drawn: another text, color, weight or picture can be given.</summary>
    [Category("Appearance")]
    [Description("A cell is about to be drawn: another text, color, weight or picture can be given.")]
    public event EventHandler<TreeDataGridCellFormattingEventArgs>? CellFormatting;

    /// <summary>A cell is drawn. The application can draw it itself: with Handled the grid draws nothing more in it.</summary>
    [Category("Appearance")]
    [Description("A cell is drawn. The application can draw it itself: with Handled the grid draws nothing more in it.")]
    public event EventHandler<TreeDataGridCellPaintingEventArgs>? CellPainting;

    // ---- Changes of the properties ----

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        grid._own.Items = e.NewValue switch
        {
            null => null,
            IEnumerable items => items,
            IListSource list => list.GetList(),
            _ => throw new ArgumentException("Items are a list or a table."),
        };
        grid.TryPendingSelection();
    }

    private static void OnSourceSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        TreeDataGridSource next = (TreeDataGridSource?)e.NewValue ?? grid._own;
        grid._controller.EndEdit(cancel: true);
        grid._relay.End();
        grid._source = next;
        grid._relay = new Relay(grid, next);
        grid._body.SetVerticalOffset(0);
        grid.PushOptions();
        grid.OnColumnsChanged();
        if (!grid.TryPendingSelection())
        {
            grid.PublishSelection();
        }

        grid.SourceChanged?.Invoke(grid, EventArgs.Empty);
    }

    private static void OnPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        TreeDataGridAccessor? read = string.IsNullOrEmpty((string?)e.NewValue) ? null : TreeDataGridAccessor.FromPath((string)e.NewValue);
        if (e.Property == ChildrenMemberPathProperty)
        {
            grid._own.ChildrenSelector = read is null ? null : item => read.GetValue(item) as IEnumerable;
            grid.TryPendingSelection();
        }
        else if (e.Property == HasChildrenMemberPathProperty)
        {
            grid._own.HasChildrenSelector = read is null ? null : item => read.GetValue(item) is true;
        }
        else
        {
            grid._own.ExpandedAccessor = read;
        }
    }

    private static void OnFilterSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        if (!grid._syncing)
        {
            grid._source.Filter = (Func<object, bool>?)e.NewValue;
        }
    }

    private static void OnLayoutSet(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TreeDataGrid)d).ForgetSizes();

    private static void OnLookSet(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TreeDataGrid)d).Redraw();

    private static void OnStyleSet(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TreeDataGrid)d).DropElements();

    private static void OnReadOnlySet(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TreeDataGrid)d)._controller.CheckEdit();

    private static void OnSourceOptionSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        if (!grid._syncing)
        {
            grid._source.SelectionMode = grid.SelectionMode;
            grid._source.SelectionUnit = grid.SelectionUnit;
            grid._source.PreserveSelectionOnSourceReset = grid.PreserveSelectionOnSourceReset;
            grid.TryPendingSelection();
        }
    }

    /// <summary>What is set for the grid goes to a new source, what isn't comes from it.</summary>
    private void PushOptions()
    {
        Push(SelectionUnitProperty, () => _source.SelectionUnit, v => _source.SelectionUnit = (TreeDataGridSelectionUnit)v!);
        Push(SelectionModeProperty, () => _source.SelectionMode, v => _source.SelectionMode = (TreeDataGridSelectionMode)v!);
        Push(PreserveSelectionOnSourceResetProperty, () => _source.PreserveSelectionOnSourceReset, v => _source.PreserveSelectionOnSourceReset = (bool)v!);
        Push(FilterProperty, () => _source.Filter, v => _source.Filter = (Func<object, bool>?)v);

        void Push(DependencyProperty property, Func<object?> get, Action<object?> set)
        {
            if (DependencyPropertyHelper.GetValueSource(this, property).BaseValueSource == BaseValueSource.Default)
            {
                Publish(property, get());
            }
            else
            {
                set(GetValue(property));
            }
        }
    }

    private void Publish(DependencyProperty property, object? value)
    {
        bool was = _syncing;
        _syncing = true;
        try
        {
            SetCurrentValue(property, value);
        }
        finally
        {
            _syncing = was;
        }
    }

    // ---- The selection, both ways ----

    private static void OnSelectedItemSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        if (!grid._syncing)
        {
            grid._pendingSelection = e.NewValue;
            if (e.NewValue is null)
            {
                grid._source.SelectedItem = null;
            }
            else
            {
                grid.TryPendingSelection();
            }
        }
    }

    private static void OnSelectedItemsSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        TreeDataGrid grid = (TreeDataGrid)d;
        if (grid._selectedList is not null)
        {
            CollectionChangedEventManager.RemoveHandler(grid._selectedList, grid.OnSelectedListChanged);
        }

        grid._selectedList = e.NewValue as INotifyCollectionChanged;
        if (grid._selectedList is not null)
        {
            CollectionChangedEventManager.AddHandler(grid._selectedList, grid.OnSelectedListChanged);
        }

        if (grid._syncing)
        {
            return;
        }

        if (e.OldValue is null && e.NewValue is IList { Count: 0 })
        {
            // A new list, bound together with a selected item: it gets the selection, it doesn't clear it.
            if (grid._pendingSelection is null)
            {
                grid.PublishSelection();
            }

            return;
        }

        grid._pendingSelection = e.NewValue;
        grid.TryPendingSelection();
    }

    private void OnSelectedListChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_syncing)
        {
            _pendingSelection = SelectedItems;
            TryPendingSelection();
        }
    }

    /// <summary>Selects what a view model asked for. Its items may come later than the wish.</summary>
    private bool TryPendingSelection()
    {
        switch (_pendingSelection)
        {
            case null:
                return false;
            case IList list when list == SelectedItems:
                // (a copy: the list follows the selection)
                List<object> items = [.. list.Cast<object>()];
                if (items.Count > 0 && _source.Rows.Count == 0)
                {
                    return false;
                }

                _pendingSelection = null;
                _source.SelectItems(items);
                return true;
            case { } item when _source.FindRow(item) is not null:
                _pendingSelection = null;
                _source.SelectedItem = item;
                return true;
            default:
                return false;
        }
    }

    private void PublishSelection()
    {
        Publish(SelectedItemProperty, _source.SelectedItem);
        IReadOnlyList<object> now = _source.SelectedItems;
        if (SelectedItems is { IsReadOnly: false, IsFixedSize: false } own)
        {
            _syncing = true;
            try
            {
                HashSet<object> selected = new(now, TreeDataGridItemComparer.Instance);
                for (int i = own.Count - 1; i >= 0; i--)
                {
                    if (own[i] is not { } item || !selected.Remove(item))
                    {
                        own.RemoveAt(i);
                    }
                }

                foreach (object item in now)
                {
                    if (selected.Contains(item))
                    {
                        own.Add(item);
                    }
                }
            }
            finally
            {
                _syncing = false;
            }
        }
        else
        {
            Publish(SelectedItemsProperty, now.ToArray());
        }
    }

    // ---- What the source tells ----

    /// <summary>Hears the source for the grid, without holding it: a source of a view model can live longer.</summary>
    private sealed class Relay
    {
        private readonly WeakReference<TreeDataGrid> _grid;
        private readonly TreeDataGridSource _source;
        private readonly Func<bool> _mustSwitch;

        internal Relay(TreeDataGrid grid, TreeDataGridSource source)
        {
            _grid = new(grid);
            _source = source;
            Dispatcher dispatcher = grid.Dispatcher;
            _mustSwitch = () => !dispatcher.CheckAccess();
            source.Attach(_mustSwitch, action => dispatcher.BeginInvoke(DispatcherPriority.DataBind, action));
            WeakReference<TreeDataGrid> weak = _grid;
            source.ColumnOrder = () => weak.TryGetTarget(out TreeDataGrid? target) ? [.. target.VisibleColumns.Select(c => c.Definition)] : [];
            source.RowsChanged += OnRowsChanged;
            source.RowChanged += OnRowChanged;
            source.SortChanged += OnSortChanged;
            source.SelectionChanged += OnSelectionChanged;
            source.RowExpanding += OnRowExpanding;
            source.RowExpanded += OnRowExpanded;
            source.RowCollapsing += OnRowCollapsing;
            source.RowCollapsed += OnRowCollapsed;
            source.Columns.CollectionChanged += OnColumnsChanged;
        }

        internal void End()
        {
            _source.Detach(_mustSwitch);
            _source.RowsChanged -= OnRowsChanged;
            _source.RowChanged -= OnRowChanged;
            _source.SortChanged -= OnSortChanged;
            _source.SelectionChanged -= OnSelectionChanged;
            _source.RowExpanding -= OnRowExpanding;
            _source.RowExpanded -= OnRowExpanded;
            _source.RowCollapsing -= OnRowCollapsing;
            _source.RowCollapsed -= OnRowCollapsed;
            _source.Columns.CollectionChanged -= OnColumnsChanged;
        }

        private void Tell(Action<TreeDataGrid> action)
        {
            if (_grid.TryGetTarget(out TreeDataGrid? grid))
            {
                action(grid);
            }
            else
            {
                End();
            }
        }

        private void OnRowsChanged(object? sender, EventArgs e) => Tell(static g => g.OnSourceRowsChanged());

        private void OnRowChanged(object? sender, TreeDataGridRowEventArgs e) => Tell(g => g.OnSourceRowChanged(e.Row));

        private void OnSortChanged(object? sender, EventArgs e) => Tell(static g => g.OnSourceSortChanged());

        private void OnSelectionChanged(object? sender, TreeDataGridSelectionChangedEventArgs e) => Tell(g => g.OnSourceSelectionChanged(e));

        private void OnRowExpanding(object? sender, TreeDataGridRowCancelEventArgs e) => Tell(g => g.RowExpanding?.Invoke(g, e));

        private void OnRowExpanded(object? sender, TreeDataGridRowEventArgs e) => Tell(g => g.OnSourceRowToggled(e, g.RowExpanded));

        private void OnRowCollapsing(object? sender, TreeDataGridRowCancelEventArgs e) => Tell(g => g.RowCollapsing?.Invoke(g, e));

        private void OnRowCollapsed(object? sender, TreeDataGridRowEventArgs e) => Tell(g => g.OnSourceRowToggled(e, g.RowCollapsed));

        private void OnColumnsChanged(object? sender, EventArgs e) => Tell(static g => g.OnColumnsChanged());
    }

    private void OnSourceRowsChanged()
    {
        _controller.CheckEdit();
        _body.OnRowsChanged();
        TryPendingSelection();
        NotifyRows();
    }

    private void OnSourceRowChanged(TreeDataGridRow row)
    {
        _controller.CheckEdit();
        _body.OnRowChanged(row);
    }

    private void OnSourceSortChanged()
    {
        Redraw();
        Sorted?.Invoke(this, EventArgs.Empty);
    }

    private void OnSourceSelectionChanged(TreeDataGridSelectionChangedEventArgs e)
    {
        PublishSelection();
        Redraw();
        OnSelectionChanged(e);
        NotifySelection(e);
    }

    private void OnSourceRowToggled(TreeDataGridRowEventArgs e, EventHandler<TreeDataGridRowEventArgs>? handler)
    {
        handler?.Invoke(this, e);
        NotifyExpanded(e.Row);
    }

    /// <summary>Raises <see cref="SelectionChanged"/>.</summary>
    protected virtual void OnSelectionChanged(TreeDataGridSelectionChangedEventArgs e) => SelectionChanged?.Invoke(this, e);

    // ---- What the controller asks for ----

    IReadOnlyList<ITreeDataGridViewColumn> ITreeDataGridView.VisibleColumns => VisibleColumns;

    /// <summary>Raises <see cref="RowActivated"/>.</summary>
    protected virtual void OnRowActivated(TreeDataGridRowEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        RowActivated?.Invoke(this, e);
        object parameter = RowActivationCommandParameter ?? e.Item;
        if (RowActivationCommand is { } command && command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }

    void ITreeDataGridView.OnRowActivated(TreeDataGridRowEventArgs e) => OnRowActivated(e);

    void ITreeDataGridView.OnColumnSorting(TreeDataGridSortingEventArgs e) => ColumnSorting?.Invoke(this, e);

    void ITreeDataGridView.OnCellEditStarting(TreeDataGridCellEditStartingEventArgs e) => CellEditStarting?.Invoke(this, e);

    void ITreeDataGridView.OnCellEditEnding(TreeDataGridCellEditEndingEventArgs e) => CellEditEnding?.Invoke(this, e);

    void ITreeDataGridView.OnCellEditEnded(TreeDataGridCellEditStartingEventArgs e) => CellEditEnded?.Invoke(this, e);

    void ITreeDataGridView.OnCellEditFailed(TreeDataGridCellEditFailedEventArgs e) => CellEditFailed?.Invoke(this, e);

    void ITreeDataGridView.OnRowDragOver(TreeDataGridRowDropEventArgs e) => RowDragOver?.Invoke(this, e);

    void ITreeDataGridView.OnRowDrop(TreeDataGridRowDropEventArgs e) => RowDrop?.Invoke(this, e);

    void ITreeDataGridView.SetClipboard(string text) => Clipboard.SetText(text);

    void ITreeDataGridView.Announce(string text)
        => (UIElementAutomationPeer.FromElement(this) ?? (AutomationPeer.ListenerExists(AutomationEvents.Notification) ? UIElementAutomationPeer.CreatePeerForElement(this) : null))
            ?.RaiseNotificationEvent(Automation.AutomationNotificationKind.Other, Automation.AutomationNotificationProcessing.ImportantMostRecent, text, "TreeDataGrid");

    void ITreeDataGridView.Redraw() => Redraw();

    internal void OnRowPrepared(TreeDataGridRow row) => RowPrepared?.Invoke(this, new TreeDataGridRowEventArgs(row));

    internal void OnRowClearing(TreeDataGridRow row) => RowClearing?.Invoke(this, new TreeDataGridRowEventArgs(row));

    internal void OnCellPrepared(TreeDataGridCell cell) => CellPrepared?.Invoke(this, new TreeDataGridCellEventArgs(cell.Row!, cell));

    internal void OnCellClearing(TreeDataGridCell cell) => CellClearing?.Invoke(this, new TreeDataGridCellEventArgs(cell.Row!, cell));

    internal bool OnCellPainting(TreeDataGridCell cell, DrawingContext g, Rect content, Brush foreground)
    {
        if (CellPainting is null)
        {
            return false;
        }

        TreeDataGridCellPaintingEventArgs e = new(g, cell, content, foreground);
        CellPainting(this, e);
        return e.Handled;
    }

    internal TreeDataGridCellFormattingEventArgs Format(TreeDataGridRow row, TreeDataGridColumn column)
    {
        TreeDataGridColumnDefinition definition = column.Definition;
        TreeDataGridCellFormattingEventArgs e = new(row, column, definition.Kind == TreeDataGridColumnKind.RowHeader && definition.Accessor is null ? string.Empty
            : definition.Kind == TreeDataGridColumnKind.Template ? definition.TextSearchSelector?.Invoke(row.Item) ?? (definition.Accessor is null ? string.Empty : definition.GetText(row))
            : definition.GetText(row));
        CellFormatting?.Invoke(this, e);
        return e;
    }

    // ---- The theme ----

    private static readonly DependencyProperty[] s_watched = [.. Enumerable.Range(0, TreeDataGridPalette.Keys.Length + 3)
        .Select(i => DependencyProperty.RegisterAttached("Watched" + i, typeof(object), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnThemeChanged)))];

    private static readonly DependencyProperty s_windowBackProperty = DependencyProperty.RegisterAttached("WindowBack", typeof(Brush), typeof(TreeDataGrid), new FrameworkPropertyMetadata(null, OnThemeChanged));

    private TreeDataGridPalette? _palette;

    internal TreeDataGridPalette Palette => _palette ??= MakePalette();

    private static void OnThemeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as TreeDataGrid)?.ForgetPalette();

    private void ForgetPalette()
    {
        _palette = null;
        Redraw();
    }

    private void FollowTheme()
    {
        int keys = TreeDataGridPalette.Keys.Length;
        for (int i = 0; i < keys; i++)
        {
            SetResourceReference(s_watched[i], "TreeDataGrid." + TreeDataGridPalette.Keys[i]);
        }

        // Every theme of WPF NT gives the modern controls its accent; Microsoft's Fluent theme has its own name for it.
        SetResourceReference(s_watched[keys], "DataGridViewVisualCell.Primary");
        SetResourceReference(s_watched[keys + 1], "AccentFillColorDefaultBrush");
        SetResourceReference(s_watched[keys + 2], SystemColors.HighlightBrushKey);
        SetBinding(s_windowBackProperty, new Binding { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Window), 1), Path = new PropertyPath(BackgroundProperty), FallbackValue = null });
    }

    private TreeDataGridPalette MakePalette()
    {
        int keys = TreeDataGridPalette.Keys.Length;
        bool highContrast = SystemParameters.HighContrast;
        Color text = Solid(Foreground) ?? (ModernTheme.UsesDark(this) ? Colors.White : Colors.Black);
        bool dark = TreeDataGridPalette.IsLight(text);
        Color back;
        if (Solid(Background) is { A: 255 } own)
        {
            back = own;
        }
        else
        {
            back = Solid(GetValue(s_windowBackProperty)) is { A: 255 } window ? window : dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);

            // The place of the data is a little lighter than the window.
            back = highContrast ? back : TreeDataGridPalette.Mix(Colors.White, back, dark ? 0.05 : 0.65);
        }

        Color accent = highContrast ? SystemColors.HighlightColor
            : Solid(GetValue(s_watched[keys])) ?? Solid(GetValue(s_watched[keys + 1])) ?? Solid(GetValue(s_watched[keys + 2])) ?? SystemColors.HighlightColor;
        text = TreeDataGridPalette.Over(text, back);
        return new TreeDataGridPalette(name => GetValue(s_watched[Array.IndexOf(TreeDataGridPalette.Keys, name)]) switch
        {
            Brush brush => brush,
            Color color => TreeDataGridPalette.Freeze(color),
            _ => null,
        }, back, IsEnabled ? text : TreeDataGridPalette.Mix(text, back, 0.45), TreeDataGridPalette.Over(accent, back), highContrast);

        static Color? Solid(object? value) => TreeDataGridPalette.Solid(value);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_overlay is null)
        {
            return;
        }

        if (e.Property == ForegroundProperty || e.Property == BackgroundProperty || e.Property == BorderBrushProperty || e.Property == ModernTheme.IsDarkProperty || e.Property == IsEnabledProperty)
        {
            ForgetPalette();
            if (e.Property == IsEnabledProperty && !IsEnabled)
            {
                _controller.EndEdit(cancel: true);
                CancelPress();
            }
        }
        else if (e.Property == FontFamilyProperty || e.Property == FontSizeProperty || e.Property == FontStyleProperty || e.Property == FontWeightProperty || e.Property == FontStretchProperty
            || e.Property == FlowDirectionProperty || e.Property == TextOptions.TextFormattingModeProperty)
        {
            ForgetSizes();
        }
    }
}
