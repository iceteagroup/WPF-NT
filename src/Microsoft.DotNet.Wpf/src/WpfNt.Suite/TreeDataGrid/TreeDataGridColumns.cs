// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A column of a <see cref="TreeDataGrid"/>. Its properties can be bound: the columns have the DataContext of the grid.
/// </summary>
public abstract class TreeDataGridColumn : FrameworkContentElement, ITreeDataGridViewColumn
{
    // (first: the properties below note themselves here)
    private static (DependencyProperty Property, Func<TreeDataGridColumnDefinition, object?> Get)[] s_synced = [];

    /// <summary>Identifies the <see cref="Header"/> property.</summary>
    public static readonly DependencyProperty HeaderProperty = Register<object?>(nameof(Header), typeof(TreeDataGridColumn), null, d => d.Header, (d, v) => d.Header = v);

    /// <summary>Identifies the <see cref="Width"/> property.</summary>
    public static readonly DependencyProperty WidthProperty = Register(nameof(Width), typeof(TreeDataGridColumn), TreeDataGridLength.Auto, d => d.Width, (d, v) => d.Width = v);

    /// <summary>Identifies the <see cref="MinWidth"/> property.</summary>
    public static readonly DependencyProperty MinWidthProperty = Register(nameof(MinWidth), typeof(TreeDataGridColumn), 24.0, d => d.MinWidth, (d, v) => d.MinWidth = v);

    /// <summary>Identifies the <see cref="MaxWidth"/> property.</summary>
    public static readonly DependencyProperty MaxWidthProperty = Register(nameof(MaxWidth), typeof(TreeDataGridColumn), double.PositiveInfinity, d => d.MaxWidth, (d, v) => d.MaxWidth = v);

    /// <summary>Identifies the <see cref="IsVisible"/> property.</summary>
    public static readonly DependencyProperty IsVisibleProperty = Register(nameof(IsVisible), typeof(TreeDataGridColumn), true, d => d.IsVisible, (d, v) => d.IsVisible = v);

    /// <summary>Identifies the <see cref="ShowsExpander"/> property.</summary>
    public static readonly DependencyProperty ShowsExpanderProperty = Register(nameof(ShowsExpander), typeof(TreeDataGridColumn), false, d => d.ShowsExpander, (d, v) => d.ShowsExpander = v);

    /// <summary>Identifies the <see cref="TextAlignment"/> property.</summary>
    public static readonly DependencyProperty TextAlignmentProperty = Register(nameof(TextAlignment), typeof(TreeDataGridColumn), TreeDataGridTextAlignment.Start, d => d.TextAlignment, (d, v) => d.TextAlignment = v);

    /// <summary>Identifies the <see cref="CanUserResize"/> property.</summary>
    public static readonly DependencyProperty CanUserResizeProperty = Register(nameof(CanUserResize), typeof(TreeDataGridColumn), true, d => d.CanUserResize, (d, v) => d.CanUserResize = v);

    /// <summary>Identifies the <see cref="CanUserSort"/> property.</summary>
    public static readonly DependencyProperty CanUserSortProperty = Register(nameof(CanUserSort), typeof(TreeDataGridColumn), true, d => d.CanUserSort, (d, v) => d.CanUserSort = v);

    /// <summary>Identifies the <see cref="AllowTriStateSorting"/> property.</summary>
    public static readonly DependencyProperty AllowTriStateSortingProperty = Register<bool?>(nameof(AllowTriStateSorting), typeof(TreeDataGridColumn), null, d => d.AllowTriStateSorting, (d, v) => d.AllowTriStateSorting = v);

    /// <summary>Identifies the <see cref="SortMemberPath"/> property.</summary>
    public static readonly DependencyProperty SortMemberPathProperty = Register<string?>(nameof(SortMemberPath), typeof(TreeDataGridColumn), null, d => d.SortMemberPath, (d, v) => d.SortMemberPath = v);

    /// <summary>Identifies the <see cref="AutomationId"/> property.</summary>
    public static readonly DependencyProperty AutomationIdProperty = Register<string?>(nameof(AutomationId), typeof(TreeDataGridColumn), null, d => d.AutomationId, (d, v) => d.AutomationId = v);

    /// <summary>Identifies the <see cref="HeaderTemplate"/> property.</summary>
    public static readonly DependencyProperty HeaderTemplateProperty = DependencyProperty.Register(nameof(HeaderTemplate), typeof(DataTemplate), typeof(TreeDataGridColumn), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Identifies the <see cref="HeaderStyle"/> property.</summary>
    public static readonly DependencyProperty HeaderStyleProperty = DependencyProperty.Register(nameof(HeaderStyle), typeof(Style), typeof(TreeDataGridColumn), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Identifies the <see cref="CellStyle"/> property.</summary>
    public static readonly DependencyProperty CellStyleProperty = DependencyProperty.Register(nameof(CellStyle), typeof(Style), typeof(TreeDataGridColumn), new PropertyMetadata(null, OnLookChanged));

    private BindingBase? _isEnabledBinding;
    private bool _syncing;

    private protected TreeDataGridColumn(TreeDataGridColumnDefinition definition)
    {
        Definition = definition;
        foreach ((DependencyProperty property, Func<TreeDataGridColumnDefinition, object?> get) in s_synced)
        {
            Sync(property, get);
        }

        // (a definition of a view model doesn't hold the grids that show it)
        PropertyChangedEventManager.AddHandler(definition, OnDefinitionChanged, string.Empty);
    }

    private void OnDefinitionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Array.Find(s_synced, s => s.Property.Name == e.PropertyName && s.Property.OwnerType.IsInstanceOfType(this)) is { Property: not null } synced)
        {
            Sync(synced.Property, synced.Get);
        }

        Grid?.OnColumnChanged(this, e.PropertyName);
    }

    /// <summary>The definition may be one of a view model: the property follows, and keeps its binding.</summary>
    private void Sync(DependencyProperty property, Func<TreeDataGridColumnDefinition, object?> get)
    {
        if (property.OwnerType.IsInstanceOfType(this) && get(Definition) is var value && !Equals(GetValue(property), value))
        {
            _syncing = true;
            try
            {
                SetCurrentValue(property, value);
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    private protected static DependencyProperty Register<T>(string name, Type owner, T fallback, Func<TreeDataGridColumnDefinition, T> get, Action<TreeDataGridColumnDefinition, T> set)
    {
        DependencyProperty property = DependencyProperty.Register(name, typeof(T), owner, new FrameworkPropertyMetadata(fallback, (d, e) =>
        {
            TreeDataGridColumn column = (TreeDataGridColumn)d;
            if (!column._syncing)
            {
                set(column.Definition, (T)e.NewValue!);
            }
        }));
        s_synced = [.. s_synced, (property, d => get(d))];
        return property;
    }

    private protected static void OnLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((TreeDataGridColumn)d).Grid?.OnColumnChanged((TreeDataGridColumn)d, nameof(CellStyle));

    internal static TreeDataGridColumn From(TreeDataGridColumnDefinition definition) => definition.Kind switch
    {
        TreeDataGridColumnKind.CheckBox => new TreeDataGridCheckBoxColumn(definition),
        TreeDataGridColumnKind.Template => new TreeDataGridTemplateColumn(definition),
        TreeDataGridColumnKind.RowNumber => new TreeDataGridRowNumberColumn(definition),
        TreeDataGridColumnKind.RowHeader => new TreeDataGridRowHeaderColumn(definition),
        _ => new TreeDataGridTextColumn(definition),
    };

    /// <summary>What the column shows and how it behaves. The columns of a <see cref="TreeDataGridSource"/> are of this type.</summary>
    [Browsable(false)]
    public TreeDataGridColumnDefinition Definition { get; }

    /// <summary>The grid that shows the column.</summary>
    [Browsable(false)]
    public TreeDataGrid? Grid { get; internal set; }

    /// <summary>What is in the header.</summary>
    [Category("Appearance")]
    [Localizable(true)]
    [Description("What is in the header.")]
    public object? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }

    /// <summary>How the header is shown.</summary>
    [Category("Appearance")]
    [Description("How the header is shown.")]
    public DataTemplate? HeaderTemplate { get => (DataTemplate?)GetValue(HeaderTemplateProperty); set => SetValue(HeaderTemplateProperty, value); }

    /// <summary>The style of the <see cref="TreeDataGridColumnHeader"/>, null for that of the grid.</summary>
    [Category("Appearance")]
    [Description("The style of the header, without a value that of the grid.")]
    public Style? HeaderStyle { get => (Style?)GetValue(HeaderStyleProperty); set => SetValue(HeaderStyleProperty, value); }

    /// <summary>The style of each <see cref="TreeDataGridCell"/>, null for that of the grid. The item is the DataContext, so triggers can depend on it.</summary>
    [Category("Appearance")]
    [Description("The style of the cells, without a value that of the grid. The item is the DataContext, so triggers can depend on it.")]
    public Style? CellStyle { get => (Style?)GetValue(CellStyleProperty); set => SetValue(CellStyleProperty, value); }

    /// <summary>The width: Auto, a number, or a share of the free room such as 2*.</summary>
    [Category("Layout")]
    [Description("The width: Auto, a number, or a share of the free room such as 2*.")]
    public TreeDataGridLength Width { get => (TreeDataGridLength)GetValue(WidthProperty); set => SetValue(WidthProperty, value); }

    /// <summary>The least width.</summary>
    [Category("Layout")]
    [Description("The least width.")]
    public double MinWidth { get => (double)GetValue(MinWidthProperty); set => SetValue(MinWidthProperty, value); }

    /// <summary>The greatest width.</summary>
    [Category("Layout")]
    [Description("The greatest width.")]
    public double MaxWidth { get => (double)GetValue(MaxWidthProperty); set => SetValue(MaxWidthProperty, value); }

    /// <summary>The width that the column has now.</summary>
    [Browsable(false)]
    public double ActualWidth
    {
        get
        {
            Grid?.EnsureLayout();
            return ((ITreeDataGridViewColumn)this).ActualWidth;
        }
    }

    /// <summary>Whether the column shows.</summary>
    [Category("Appearance")]
    [Description("Whether the column shows.")]
    public bool IsVisible { get => (bool)GetValue(IsVisibleProperty); set => SetValue(IsVisibleProperty, value); }

    /// <summary>Whether the arrows of the hierarchy are in this column. When none says so, they are in the first one that can have them.</summary>
    [Category("Appearance")]
    [Description("Whether the arrows of the hierarchy are in this column. When none says so, they are in the first one that can have them.")]
    public bool ShowsExpander { get => (bool)GetValue(ShowsExpanderProperty); set => SetValue(ShowsExpanderProperty, value); }

    /// <summary>Where the texts and the header are.</summary>
    [Category("Appearance")]
    [Description("Where the texts and the header are, seen in the direction in which they are read.")]
    public TreeDataGridTextAlignment TextAlignment { get => (TreeDataGridTextAlignment)GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    /// <summary>Whether the user can change the width.</summary>
    [Category("Behavior")]
    [Description("Whether the user can change the width.")]
    public bool CanUserResize { get => (bool)GetValue(CanUserResizeProperty); set => SetValue(CanUserResizeProperty, value); }

    /// <summary>Whether a click on the header orders the rows.</summary>
    [Category("Behavior")]
    [Description("Whether a click on the header orders the rows.")]
    public bool CanUserSort { get => (bool)GetValue(CanUserSortProperty); set => SetValue(CanUserSortProperty, value); }

    /// <summary>Whether a third click on the header takes the order away; null as the grid says.</summary>
    [Category("Behavior")]
    [Description("Whether a third click on the header takes the order away; without a value as the grid says.")]
    public bool? AllowTriStateSorting { get => (bool?)GetValue(AllowTriStateSortingProperty); set => SetValue(AllowTriStateSortingProperty, value); }

    /// <summary>The property that the rows are ordered by, null for the one that the column shows.</summary>
    [Category("Data")]
    [Description("The property that the rows are ordered by, without a value the one that the column shows.")]
    public string? SortMemberPath { get => (string?)GetValue(SortMemberPathProperty); set => SetValue(SortMemberPathProperty, value); }

    /// <summary>A name for tests and screen readers.</summary>
    [Category("Automation")]
    [Description("A name for tests and screen readers.")]
    public string? AutomationId { get => (string?)GetValue(AutomationIdProperty); set => SetValue(AutomationIdProperty, value); }

    /// <summary>Compares the values when rows are ordered, null for their own order.</summary>
    [Browsable(false)]
    public IComparer? SortComparer { get => Definition.SortComparer; set => Definition.SortComparer = value; }

    /// <summary>Says for each item whether its cell can be used, null for all.</summary>
    [Browsable(false)]
    public Func<object, bool>? IsEnabledSelector { get => Definition.IsEnabledSelector; set => Definition.IsEnabledSelector = value; }

    /// <summary>A binding to an item that says whether its cell can be used.</summary>
    [Category("Behavior")]
    [DefaultValue(null)]
    [Description("A binding to an item that says whether its cell can be used.")]
    public BindingBase? IsEnabledBinding
    {
        get => _isEnabledBinding;
        set
        {
            _isEnabledBinding = value;
            TreeDataGridAccessor? read = TreeDataGridBinding.Read(value);
            IsEnabledSelector = read is null ? null : item => read.GetValue(item) is not false;
        }
    }

    double ITreeDataGridViewColumn.NaturalWidth { get; set; }

    double ITreeDataGridViewColumn.ActualWidth { get; set; }

    double ITreeDataGridViewColumn.Offset { get; set; }

    bool ITreeDataGridViewColumn.IsFrozen { get; set; }

    /// <inheritdoc/>
    public override string ToString() => $"{GetType().Name} {{ {Definition.HeaderText} }}";
}

/// <summary>A column with values of the items that the user can change: texts or check boxes.</summary>
public abstract class TreeDataGridBoundColumn : TreeDataGridColumn
{
    /// <summary>Identifies the <see cref="IsReadOnly"/> property.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), typeof(TreeDataGridBoundColumn), false, d => d.IsReadOnly, (d, v) => d.IsReadOnly = v);

    private BindingBase? _binding;

    // (so that the properties are there before the first column)
    static TreeDataGridBoundColumn()
    {
    }

    private protected TreeDataGridBoundColumn(TreeDataGridColumnDefinition definition) : base(definition)
    {
    }

    /// <summary>Whether the user can't change the values.</summary>
    [Category("Behavior")]
    [Description("Whether the user can't change the values.")]
    public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

    /// <summary>The value of an item that the column shows and changes.</summary>
    [Category("Data")]
    [DefaultValue(null)]
    [Description("The value of an item that the column shows and changes.")]
    public BindingBase? Binding
    {
        get => _binding;
        set
        {
            _binding = value;
            if (value is Binding { StringFormat: { Length: > 0 } format })
            {
                Definition.StringFormat = format;
            }

            if (value is Binding { ConverterCulture: { } culture })
            {
                Definition.Culture = culture;
            }

            Definition.Accessor = TreeDataGridBinding.Read(value);
        }
    }
}

/// <summary>A column of texts, which can be written.</summary>
public class TreeDataGridTextColumn : TreeDataGridBoundColumn
{
    /// <summary>Identifies the <see cref="StringFormat"/> property.</summary>
    public static readonly DependencyProperty StringFormatProperty = Register<string?>(nameof(StringFormat), typeof(TreeDataGridTextColumn), null, d => d.StringFormat, (d, v) => d.StringFormat = v);

    /// <summary>Identifies the <see cref="WrapsText"/> property.</summary>
    public static readonly DependencyProperty WrapsTextProperty = Register(nameof(WrapsText), typeof(TreeDataGridTextColumn), false, d => d.WrapsText, (d, v) => d.WrapsText = v);

    /// <summary>Identifies the <see cref="TrimsText"/> property.</summary>
    public static readonly DependencyProperty TrimsTextProperty = Register(nameof(TrimsText), typeof(TreeDataGridTextColumn), true, d => d.TrimsText, (d, v) => d.TrimsText = v);

    /// <summary>Identifies the <see cref="BeginEditGestures"/> property.</summary>
    public static readonly DependencyProperty BeginEditGesturesProperty = Register(nameof(BeginEditGestures), typeof(TreeDataGridTextColumn), TreeDataGridEditGestures.Default, d => d.BeginEditGestures, (d, v) => d.BeginEditGestures = v);

    /// <summary>Identifies the <see cref="IsTextSearchEnabled"/> property.</summary>
    public static readonly DependencyProperty IsTextSearchEnabledProperty = Register(nameof(IsTextSearchEnabled), typeof(TreeDataGridTextColumn), true, d => d.IsTextSearchEnabled, (d, v) => d.IsTextSearchEnabled = v);

    // (so that the properties are there before the first column)
    static TreeDataGridTextColumn()
    {
    }

    /// <summary>Creates a column.</summary>
    public TreeDataGridTextColumn() : this(new TreeDataGridColumnDefinition())
    {
    }

    /// <summary>Creates a column that shows a property.</summary>
    public TreeDataGridTextColumn(object? header, string path) : this() => (Header, Binding) = (header, new Binding(path));

    internal TreeDataGridTextColumn(TreeDataGridColumnDefinition definition) : base(definition)
    {
    }

    /// <summary>How the value is written: a format such as C2, or {}{0:C2} net.</summary>
    [Category("Appearance")]
    [Description("How the value is written: a format such as C2, or {}{0:C2} net.")]
    public string? StringFormat { get => (string?)GetValue(StringFormatProperty); set => SetValue(StringFormatProperty, value); }

    /// <summary>The culture for texts and what the user writes, null for the current one.</summary>
    [Browsable(false)]
    public CultureInfo? Culture { get => Definition.Culture; set => Definition.Culture = value; }

    /// <summary>Whether the texts go on in further lines. The rows get the height that they need.</summary>
    [Category("Appearance")]
    [Description("Whether the texts go on in further lines. The rows get the height that they need.")]
    public bool WrapsText { get => (bool)GetValue(WrapsTextProperty); set => SetValue(WrapsTextProperty, value); }

    /// <summary>Whether a text that is too long ends with dots.</summary>
    [Category("Appearance")]
    [Description("Whether a text that is too long ends with dots.")]
    public bool TrimsText { get => (bool)GetValue(TrimsTextProperty); set => SetValue(TrimsTextProperty, value); }

    /// <summary>What starts the editing.</summary>
    [Category("Behavior")]
    [Description("What starts the editing.")]
    public TreeDataGridEditGestures BeginEditGestures { get => (TreeDataGridEditGestures)GetValue(BeginEditGesturesProperty); set => SetValue(BeginEditGesturesProperty, value); }

    /// <summary>Whether letters that are typed search in this column.</summary>
    [Category("Behavior")]
    [Description("Whether letters that are typed search in this column.")]
    public bool IsTextSearchEnabled { get => (bool)GetValue(IsTextSearchEnabledProperty); set => SetValue(IsTextSearchEnabledProperty, value); }

    /// <summary>Finds the text of an item for the search, null for the one that the column shows.</summary>
    [Browsable(false)]
    public Func<object, string?>? TextSearchSelector { get => Definition.TextSearchSelector; set => Definition.TextSearchSelector = value; }
}

/// <summary>A column of check boxes.</summary>
public class TreeDataGridCheckBoxColumn : TreeDataGridBoundColumn
{
    /// <summary>Identifies the <see cref="IsThreeState"/> property.</summary>
    public static readonly DependencyProperty IsThreeStateProperty = Register(nameof(IsThreeState), typeof(TreeDataGridCheckBoxColumn), false, d => d.IsThreeState, (d, v) => d.IsThreeState = v);

    // (so that the properties are there before the first column)
    static TreeDataGridCheckBoxColumn()
    {
    }

    /// <summary>Creates a column.</summary>
    public TreeDataGridCheckBoxColumn() : this(new TreeDataGridColumnDefinition(TreeDataGridColumnKind.CheckBox))
    {
    }

    /// <summary>Creates a column that shows a property.</summary>
    public TreeDataGridCheckBoxColumn(object? header, string path) : this() => (Header, Binding) = (header, new Binding(path));

    internal TreeDataGridCheckBoxColumn(TreeDataGridColumnDefinition definition) : base(definition)
    {
    }

    /// <summary>Whether the user can also choose the third state, a null.</summary>
    [Category("Behavior")]
    [Description("Whether the user can also choose the third state, a null.")]
    public bool IsThreeState { get => (bool)GetValue(IsThreeStateProperty); set => SetValue(IsThreeStateProperty, value); }
}

/// <summary>A column whose cells are made by a template of the application.</summary>
public class TreeDataGridTemplateColumn : TreeDataGridColumn
{
    /// <summary>Identifies the <see cref="CellTemplate"/> property.</summary>
    public static readonly DependencyProperty CellTemplateProperty = DependencyProperty.Register(nameof(CellTemplate), typeof(DataTemplate), typeof(TreeDataGridTemplateColumn), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Identifies the <see cref="CellTemplateSelector"/> property.</summary>
    public static readonly DependencyProperty CellTemplateSelectorProperty = DependencyProperty.Register(nameof(CellTemplateSelector), typeof(DataTemplateSelector), typeof(TreeDataGridTemplateColumn), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Identifies the <see cref="CellEditingTemplate"/> property.</summary>
    public static readonly DependencyProperty CellEditingTemplateProperty = DependencyProperty.Register(nameof(CellEditingTemplate), typeof(DataTemplate), typeof(TreeDataGridTemplateColumn), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Identifies the <see cref="SizesRow"/> property.</summary>
    public static readonly DependencyProperty SizesRowProperty = DependencyProperty.Register(nameof(SizesRow), typeof(bool), typeof(TreeDataGridTemplateColumn), new PropertyMetadata(true, OnLookChanged));

    /// <summary>Identifies the <see cref="IsReadOnly"/> property.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), typeof(TreeDataGridTemplateColumn), false, d => d.IsReadOnly, (d, v) => d.IsReadOnly = v);

    /// <summary>Identifies the <see cref="BeginEditGestures"/> property.</summary>
    public static readonly DependencyProperty BeginEditGesturesProperty = Register(nameof(BeginEditGestures), typeof(TreeDataGridTemplateColumn), TreeDataGridEditGestures.Default, d => d.BeginEditGestures, (d, v) => d.BeginEditGestures = v);

    // (so that the properties are there before the first column)
    static TreeDataGridTemplateColumn()
    {
    }

    /// <summary>Creates a column.</summary>
    public TreeDataGridTemplateColumn() : this(new TreeDataGridColumnDefinition(TreeDataGridColumnKind.Template))
    {
    }

    internal TreeDataGridTemplateColumn(TreeDataGridColumnDefinition definition) : base(definition)
    {
    }

    /// <summary>What a cell shows. Its DataContext is the item.</summary>
    [Category("Appearance")]
    [Description("What a cell shows. Its DataContext is the item.")]
    public DataTemplate? CellTemplate { get => (DataTemplate?)GetValue(CellTemplateProperty); set => SetValue(CellTemplateProperty, value); }

    /// <summary>Chooses what a cell shows by its item.</summary>
    [Category("Appearance")]
    [Description("Chooses what a cell shows by its item.")]
    public DataTemplateSelector? CellTemplateSelector { get => (DataTemplateSelector?)GetValue(CellTemplateSelectorProperty); set => SetValue(CellTemplateSelectorProperty, value); }

    /// <summary>What a cell shows while the user edits it. It writes the item itself, with bindings.</summary>
    [Category("Appearance")]
    [Description("What a cell shows while the user edits it. It writes the item itself, with bindings.")]
    public DataTemplate? CellEditingTemplate { get => (DataTemplate?)GetValue(CellEditingTemplateProperty); set => SetValue(CellEditingTemplateProperty, value); }

    /// <summary>Whether the rows get the height that the template needs.</summary>
    [Category("Layout")]
    [Description("Whether the rows get the height that the template needs.")]
    public bool SizesRow { get => (bool)GetValue(SizesRowProperty); set => SetValue(SizesRowProperty, value); }

    /// <summary>Whether the user can't change the values with <see cref="CellEditingTemplate"/>.</summary>
    [Category("Behavior")]
    [Description("Whether the user can't change the values with the template for editing.")]
    public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

    /// <summary>What starts the editing.</summary>
    [Category("Behavior")]
    [Description("What starts the editing.")]
    public TreeDataGridEditGestures BeginEditGestures { get => (TreeDataGridEditGestures)GetValue(BeginEditGesturesProperty); set => SetValue(BeginEditGesturesProperty, value); }

    /// <summary>Finds the text of an item, for the search with letters, for copying and for screen readers.</summary>
    [Browsable(false)]
    public Func<object, string?>? TextSearchSelector { get => Definition.TextSearchSelector; set => Definition.TextSearchSelector = value; }

    /// <summary>The template: its own, or the one whose key a view model gave.</summary>
    internal DataTemplate? Template => CellTemplate ?? ByKey(Definition.TemplateKey);

    internal DataTemplate? EditingTemplate => CellEditingTemplate ?? ByKey(Definition.EditingTemplateKey);

    private DataTemplate? ByKey(string? key) => string.IsNullOrEmpty(key) ? null : Grid?.TryFindResource(key) as DataTemplate;
}

/// <summary>A column with the numbers of the rows, as they are shown.</summary>
public class TreeDataGridRowNumberColumn : TreeDataGridColumn
{
    /// <summary>Creates a column.</summary>
    public TreeDataGridRowNumberColumn() : this(new TreeDataGridColumnDefinition(TreeDataGridColumnKind.RowNumber))
    {
    }

    internal TreeDataGridRowNumberColumn(TreeDataGridColumnDefinition definition) : base(definition)
    {
    }
}

/// <summary>A column of row headers: a click selects the whole row, also when cells are selected.</summary>
public class TreeDataGridRowHeaderColumn : TreeDataGridColumn
{
    private BindingBase? _binding;

    /// <summary>Creates a column.</summary>
    public TreeDataGridRowHeaderColumn() : this(new TreeDataGridColumnDefinition(TreeDataGridColumnKind.RowHeader))
    {
    }

    internal TreeDataGridRowHeaderColumn(TreeDataGridColumnDefinition definition) : base(definition)
    {
    }

    /// <summary>The value of an item that is in its header, null for an empty one.</summary>
    [Category("Data")]
    [DefaultValue(null)]
    [Description("The value of an item that is in its header, without a value for an empty one.")]
    public BindingBase? Binding
    {
        get => _binding;
        set
        {
            _binding = value;
            Definition.Accessor = TreeDataGridBinding.Read(value);
        }
    }
}

/// <summary>The columns of a <see cref="TreeDataGrid"/>.</summary>
public sealed class TreeDataGridColumnCollection : ObservableCollection<TreeDataGridColumn>
{
    private readonly TreeDataGrid _grid;

    internal TreeDataGridColumnCollection(TreeDataGrid grid) => _grid = grid;

    /// <summary>The first column with an <see cref="TreeDataGridColumn.AutomationId"/>, a name or a header.</summary>
    public TreeDataGridColumn? this[string name] => this.FirstOrDefault(c => c.AutomationId == name || c.Name == name) ?? this.FirstOrDefault(c => c.Header as string == name);

    /// <summary>Adds a column of texts.</summary>
    public TreeDataGridTextColumn AddText(object? header, string path, TreeDataGridLength width = default)
    {
        TreeDataGridTextColumn column = new(header, path) { Width = width };
        Add(column);
        return column;
    }

    /// <summary>Adds a column of check boxes.</summary>
    public TreeDataGridCheckBoxColumn AddCheckBox(object? header, string path, TreeDataGridLength width = default)
    {
        TreeDataGridCheckBoxColumn column = new(header, path) { Width = width };
        Add(column);
        return column;
    }

    /// <summary>Adds a column with a template.</summary>
    public TreeDataGridTemplateColumn AddTemplate(object? header, DataTemplate cellTemplate, TreeDataGridLength width = default)
    {
        TreeDataGridTemplateColumn column = new() { Header = header, CellTemplate = cellTemplate, Width = width };
        Add(column);
        return column;
    }

    /// <inheritdoc/>
    protected override void InsertItem(int index, TreeDataGridColumn item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Grid is not null)
        {
            throw new ArgumentException("The column is in a grid already.", nameof(item));
        }

        base.InsertItem(index, item);
        _grid.OnColumnCame(item);
        _grid.OnColumnsChanged();
    }

    /// <inheritdoc/>
    protected override void RemoveItem(int index)
    {
        TreeDataGridColumn column = this[index];
        base.RemoveItem(index);
        _grid.OnColumnLeft(column);
        _grid.OnColumnsChanged();
    }

    /// <inheritdoc/>
    protected override void SetItem(int index, TreeDataGridColumn item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item == this[index])
        {
            return;
        }

        if (item.Grid is not null)
        {
            throw new ArgumentException("The column is in a grid already.", nameof(item));
        }

        TreeDataGridColumn old = this[index];
        base.SetItem(index, item);
        _grid.OnColumnLeft(old);
        _grid.OnColumnCame(item);
        _grid.OnColumnsChanged();
    }

    /// <inheritdoc/>
    protected override void MoveItem(int oldIndex, int newIndex)
    {
        base.MoveItem(oldIndex, newIndex);
        _grid.OnColumnsChanged();
    }

    /// <inheritdoc/>
    protected override void ClearItems()
    {
        List<TreeDataGridColumn> old = [.. this];
        base.ClearItems();
        old.ForEach(_grid.OnColumnLeft);
        _grid.OnColumnsChanged();
    }
}

/// <summary>Reads bindings without an element for each cell: a path is read directly, only what is more than that needs one.</summary>
internal static class TreeDataGridBinding
{
    private sealed class Probe : FrameworkElement
    {
        internal static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(object), typeof(Probe));

        /// <summary>For bindings with a format, which are written only for texts.</summary>
        internal static readonly DependencyProperty TextProperty = DependencyProperty.Register("Text", typeof(string), typeof(Probe));
    }

    internal static TreeDataGridAccessor? Read(BindingBase? binding)
    {
        if (binding is null)
        {
            return null;
        }

        if (binding is Binding { ElementName: null, Source: null, RelativeSource: null, XPath: null } simple && (simple.Path is null || simple.Path.PathParameters.Count == 0)
            && simple.FallbackValue == DependencyProperty.UnsetValue && simple.TargetNullValue == DependencyProperty.UnsetValue && simple.Path?.Path.Contains('(') != true)
        {
            string? path = simple.Path?.Path is { Length: > 0 } given and not "." ? given : null;
            TreeDataGridAccessor? raw = path is null ? null : TreeDataGridAccessor.FromPath(path);
            bool writes = raw is not null && simple.Mode is not (BindingMode.OneWay or BindingMode.OneTime);
            if (simple.Converter is not { } converter)
            {
                return raw is not null && writes ? raw : TreeDataGridAccessor.FromDelegate<object, object?>(i => raw is null ? i : raw.GetValue(i), null, path);
            }

            CultureInfo Culture() => simple.ConverterCulture ?? CultureInfo.CurrentCulture;
            return TreeDataGridAccessor.FromDelegate<object, object?>(
                i => converter.Convert(raw is null ? i : raw.GetValue(i), typeof(object), simple.ConverterParameter, Culture()) is var value && value != DependencyProperty.UnsetValue && value != Binding.DoNothing ? value : null,
                !writes ? null : (i, v) =>
                {
                    object? back = converter.ConvertBack(v, raw!.GetValueType(i) ?? typeof(object), simple.ConverterParameter, Culture());
                    if (back == DependencyProperty.UnsetValue)
                    {
                        throw new FormatException();
                    }

                    if (back != Binding.DoNothing)
                    {
                        raw.SetValue(i, back, Culture());
                    }
                }, path);
        }

        // (made when it is first read, on the thread of the grid)
        Probe? probe = null;
        DependencyProperty target = binding.StringFormat is null ? Probe.ValueProperty : Probe.TextProperty;
        return TreeDataGridAccessor.FromDelegate<object, object?>(i =>
        {
            if (probe is null)
            {
                probe = new Probe();
                BindingOperations.SetBinding(probe, target, binding);
            }

            probe.DataContext = i;
            object? value = probe.GetValue(target);
            probe.DataContext = null;
            return value;
        });
    }
}
