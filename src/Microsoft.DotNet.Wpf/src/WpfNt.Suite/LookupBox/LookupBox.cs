// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A field that takes one or several items of a list: the list drops down with columns or as a tree, and what the user writes
///  searches in it. It keeps a value whose item isn't in the list (yet), and stays fast with hundreds of thousands of items.
/// </summary>
/// <remarks>
///  <para>
///   <see cref="ItemsSource"/> has the items, <see cref="DisplayMemberPath"/> says what the field shows of one, and
///   <see cref="ValueMemberPath"/> what <see cref="SelectedValue"/> is. With <see cref="SearchProvider"/> the items come from a
///   server while the user writes.
///  </para>
///  <para>
///   Keys: Down, F4 or Alt+Down open the list, the arrows move in it, Enter takes an item, Tab takes the one that was searched for
///   and goes on, Escape leaves all as it was. With several items Enter checks and the list stays open; Left goes to the tokens,
///   Delete and Backspace take one away.
///  </para>
/// </remarks>
/// <example>
/// <code>
/// &lt;suite:LookupBox xmlns:suite="urn:wpf-nt:suite" ItemsSource="{Binding People}" DisplayMemberPath="Name"
///                  ValueMemberPath="Id" SelectedValue="{Binding ManagerId}"&gt;
///   &lt;suite:TreeDataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*"/&gt;
///   &lt;suite:TreeDataGridTextColumn Header="City" Binding="{Binding City}" Width="110"/&gt;
/// &lt;/suite:LookupBox&gt;
/// </code>
/// </example>
[ToolboxItem(true)]
[DefaultProperty(nameof(ItemsSource))]
[DefaultEvent(nameof(SelectionChanged))]
[ContentProperty(nameof(Columns))]
[Description("A field that takes one or several items of a list with columns or of a tree, which is searched while the user writes.")]
public partial class LookupBox : Control
{
    /// <summary>A selected item, or a value whose item wasn't found yet.</summary>
    private sealed class Entry
    {
        internal object? Item;
        internal object? Value;
        internal bool IsFromValue;
        internal INotifyPropertyChanged? Watched;
    }

    /// <summary>Identifies the <see cref="ItemsSource"/> property.</summary>
    public static readonly DependencyProperty ItemsSourceProperty = Register<object?>(nameof(ItemsSource), null, static (b, _) => b.OnItemsSourceChanged(), static v => v is null or IEnumerable or IListSource);

    /// <summary>Identifies the <see cref="DisplayMemberPath"/> property.</summary>
    public static readonly DependencyProperty DisplayMemberPathProperty = Register<string?>(nameof(DisplayMemberPath), null, static (b, e) =>
    {
        b._display = string.IsNullOrEmpty((string?)e.NewValue) ? null : TreeDataGridAccessor.FromPath((string)e.NewValue);
        b.OnTextsChanged();
    });

    /// <summary>Identifies the <see cref="DisplaySelector"/> property.</summary>
    public static readonly DependencyProperty DisplaySelectorProperty = Register<Func<object, string?>?>(nameof(DisplaySelector), null, static (b, _) => b.OnTextsChanged());

    /// <summary>Identifies the <see cref="ValueMemberPath"/> property.</summary>
    public static readonly DependencyProperty ValueMemberPathProperty = Register<string?>(nameof(ValueMemberPath), null, static (b, e) => b.OnValuePathChanged((string?)e.NewValue));

    /// <summary>Identifies the <see cref="ChildrenMemberPath"/> property.</summary>
    public static readonly DependencyProperty ChildrenMemberPathProperty = Register<string?>(nameof(ChildrenMemberPath), null, static (b, e) =>
    {
        b._grid.ChildrenMemberPath = (string?)e.NewValue;
        b._renewed = true;
        b.Refind();
    });

    /// <summary>Identifies the <see cref="ColumnHeadersVisible"/> property.</summary>
    public static readonly DependencyProperty ColumnHeadersVisibleProperty = Register(nameof(ColumnHeadersVisible), true);

    /// <summary>Identifies the <see cref="Filter"/> property.</summary>
    public static readonly DependencyProperty FilterProperty = Register<Func<object, bool>?>(nameof(Filter), null, static (b, _) => b.ApplySearch());

    /// <summary>Identifies the <see cref="IsEnabledSelector"/> property.</summary>
    public static readonly DependencyProperty IsEnabledSelectorProperty = Register<Func<object, bool>?>(nameof(IsEnabledSelector), null, static (b, _) =>
    {
        b._grid.Redraw();
        b._dropDown?.Refresh();
    });

    /// <summary>Identifies the <see cref="SelectionMode"/> property.</summary>
    public static readonly DependencyProperty SelectionModeProperty = Register(nameof(SelectionMode), LookupSelectionMode.Single, static (b, _) => b.OnSelectionModeChanged());

    /// <summary>Identifies the <see cref="MaxSelectionCount"/> property.</summary>
    public static readonly DependencyProperty MaxSelectionCountProperty = Register(nameof(MaxSelectionCount), 0, null, static v => (int)v! >= 0);

    /// <summary>Identifies the <see cref="SelectedItem"/> property.</summary>
    public static readonly DependencyProperty SelectedItemProperty = RegisterSelection(nameof(SelectedItem), typeof(object), true, static (b, e) => b.Change(e.NewValue is null or DBNull ? [] : [b.EntryOf(e.NewValue)], byUser: false));

    /// <summary>Identifies the <see cref="SelectedValue"/> property.</summary>
    public static readonly DependencyProperty SelectedValueProperty = RegisterSelection(nameof(SelectedValue), typeof(object), true, static (b, e) => b.Change(e.NewValue is null or DBNull ? [] : [b.EntryOfValue(e.NewValue)], byUser: false));

    /// <summary>Identifies the <see cref="SelectedItems"/> property.</summary>
    public static readonly DependencyProperty SelectedItemsProperty = RegisterSelection(nameof(SelectedItems), typeof(IList), false, static (b, e) => b.OnListSet(e));

    /// <summary>Identifies the <see cref="SelectedValues"/> property.</summary>
    public static readonly DependencyProperty SelectedValuesProperty = RegisterSelection(nameof(SelectedValues), typeof(IList), false, static (b, e) => b.OnListSet(e));

    private static readonly DependencyPropertyKey s_textKey = DependencyProperty.RegisterReadOnly(nameof(Text), typeof(string), typeof(LookupBox), new FrameworkPropertyMetadata(string.Empty));

    /// <summary>Identifies the <see cref="Text"/> property.</summary>
    public static readonly DependencyProperty TextProperty = s_textKey.DependencyProperty;

    /// <summary>Identifies the <see cref="IsDropDownOpen"/> property.</summary>
    public static readonly DependencyProperty IsDropDownOpenProperty = DependencyProperty.Register(nameof(IsDropDownOpen), typeof(bool), typeof(LookupBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, static (d, _) => ((LookupBox)d).OnIsDropDownOpenChanged()));

    /// <summary>Identifies the <see cref="SearchMode"/> property.</summary>
    public static readonly DependencyProperty SearchModeProperty = Register(nameof(SearchMode), LookupSearchMode.Words, static (b, _) =>
    {
        b.Revert();
        b.SyncBox();
    });

    /// <summary>Identifies the <see cref="SearchProvider"/> property.</summary>
    public static readonly DependencyProperty SearchProviderProperty = Register<Func<string, CancellationToken, Task<IEnumerable>>?>(nameof(SearchProvider), null, static (b, _) => b.OnProviderChanged());

    /// <summary>Identifies the <see cref="SearchDelay"/> property.</summary>
    public static readonly DependencyProperty SearchDelayProperty = Register(nameof(SearchDelay), 250, null, static v => (int)v! >= 0);

    /// <summary>Identifies the <see cref="AllowNewItems"/> property.</summary>
    public static readonly DependencyProperty AllowNewItemsProperty = Register(nameof(AllowNewItems), false);

    /// <summary>Identifies the <see cref="AllowClear"/> property.</summary>
    public static readonly DependencyProperty AllowClearProperty = Register(nameof(AllowClear), true, static (b, _) => b.InvalidateField());

    /// <summary>Identifies the <see cref="Separators"/> property.</summary>
    public static readonly DependencyProperty SeparatorsProperty = Register<string?>(nameof(Separators), ";");

    /// <summary>Identifies the <see cref="IsReadOnly"/> property.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = Register(nameof(IsReadOnly), false, static (b, _) =>
    {
        b.SetCurrentValue(IsDropDownOpenProperty, false);
        b.Revert();
        b.SyncBox();
    });

    /// <summary>Identifies the <see cref="SelectionDisplay"/> property.</summary>
    public static readonly DependencyProperty SelectionDisplayProperty = Register(nameof(SelectionDisplay), LookupSelectionDisplay.Tokens, static (b, _) => b.InvalidateField());

    /// <summary>Identifies the <see cref="MaxTokenLines"/> property.</summary>
    public static readonly DependencyProperty MaxTokenLinesProperty = Register(nameof(MaxTokenLines), 1, static (b, _) => b.InvalidateField(), static v => (int)v! >= 1);

    /// <summary>Identifies the <see cref="PlaceholderText"/> property.</summary>
    public static readonly DependencyProperty PlaceholderTextProperty = Register<string?>(nameof(PlaceholderText), null, static (b, _) => b.ShowSelection());

    /// <summary>Identifies the <see cref="ShowClearButton"/> property.</summary>
    public static readonly DependencyProperty ShowClearButtonProperty = Register(nameof(ShowClearButton), false, static (b, _) => b.InvalidateField());

    /// <summary>Identifies the <see cref="MaxDropDownItems"/> property.</summary>
    public static readonly DependencyProperty MaxDropDownItemsProperty = Register(nameof(MaxDropDownItems), 10, null, static v => (int)v! >= 1);

    /// <summary>Identifies the <see cref="DropDownWidth"/> property.</summary>
    public static readonly DependencyProperty DropDownWidthProperty = Register(nameof(DropDownWidth), 0.0, null, static v => (double)v! >= 0 && double.IsFinite((double)v!));

    /// <summary>Identifies the <see cref="DropDownResizable"/> property.</summary>
    public static readonly DependencyProperty DropDownResizableProperty = Register(nameof(DropDownResizable), false);

    private static readonly object s_noValue = new();

    private readonly HashSet<object> _keys = [];
    private readonly LookupGrid _grid;
    private readonly LookupEdit _box;
    private List<Entry> _entries = [];
    private TreeDataGridAccessor? _display;
    private TreeDataGridAccessor? _value;
    private DependencyProperty? _given;
    private INotifyCollectionChanged? _followedItems;
    private INotifyCollectionChanged? _followedValues;
    private bool _syncing;
    private bool _lost;
    private bool _renewed;
    private bool _posted;

    static LookupBox()
    {
        FocusableProperty.OverrideMetadata(typeof(LookupBox), new FrameworkPropertyMetadata(true));
        IsTabStopProperty.OverrideMetadata(typeof(LookupBox), new FrameworkPropertyMetadata(false));
        FocusVisualStyleProperty.OverrideMetadata(typeof(LookupBox), new FrameworkPropertyMetadata(null));
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(LookupBox), new FrameworkPropertyMetadata(true));
        UseLayoutRoundingProperty.OverrideMetadata(typeof(LookupBox), new FrameworkPropertyMetadata(true));
        Input.KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(LookupBox), new FrameworkPropertyMetadata(Input.KeyboardNavigationMode.Local));
    }

    /// <summary>Creates an empty field.</summary>
    public LookupBox()
    {
        _grid = new LookupGrid(this);
        AddLogicalChild(_grid);
        _grid.ActualSource.Columns.Add(new TreeDataGridColumnDefinition(TreeDataGridColumnKind.Text)
        {
            Accessor = TreeDataGridAccessor.FromDelegate<object, string>(TextOf),
            Width = TreeDataGridLength.Star(),
        });
        _grid.ActualSource.RowsChanged += OnRowsChanged;
        _grid.ActualSource.RowChanged += OnRowChanged;
        _box = new LookupEdit(this);
        AddVisualChild(_box);
        _button = AddPart(LookupPartKind.Button);
        Loaded += (_, _) => OnLoaded();
        Unloaded += (_, _) => CloseList(settle: true);
        IsVisibleChanged += (_, _) => CloseUnlessVisible();
        IsEnabledChanged += (_, _) => OnEnabledChanged();
    }

    private static DependencyProperty Register<T>(string name, T value, Action<LookupBox, DependencyPropertyChangedEventArgs>? changed = null, ValidateValueCallback? check = null)
        => DependencyProperty.Register(name, typeof(T), typeof(LookupBox), new FrameworkPropertyMetadata(value, changed is null ? null : (d, e) => changed((LookupBox)d, e)),
            check ?? (typeof(T).IsEnum ? static v => Enum.IsDefined(typeof(T), v!) : null));

    private static DependencyProperty RegisterSelection(string name, Type type, bool twoWay, Action<LookupBox, DependencyPropertyChangedEventArgs> changed)
        => DependencyProperty.Register(name, type, typeof(LookupBox), new FrameworkPropertyMetadata(null, twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : FrameworkPropertyMetadataOptions.None,
            (d, e) =>
            {
                LookupBox box = (LookupBox)d;
                if (!box._syncing || e.Property == SelectedItemsProperty || e.Property == SelectedValuesProperty)
                {
                    changed(box, e);
                }
            }));

    // ---- The items ----

    /// <summary>The items to choose from: a list, a DataTable. Lists that tell of their changes are followed.</summary>
    [Category("Data")]
    [Description("The items to choose from: a list, a DataTable. Lists that tell of their changes are followed.")]
    public object? ItemsSource { get => GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }

    /// <summary>The property of an item that the field shows, also of an object in the item: <c>Customer.Name</c>. Empty for the first column, or the item itself.</summary>
    [Category("Data")]
    [Description("The property of an item that the field shows, also of an object in the item: Customer.Name. Empty for the first column, or the item itself.")]
    public string? DisplayMemberPath { get => (string?)GetValue(DisplayMemberPathProperty); set => SetValue(DisplayMemberPathProperty, value); }

    /// <summary>Makes the text of an item, null for <see cref="DisplayMemberPath"/>.</summary>
    [Browsable(false)]
    public Func<object, string?>? DisplaySelector { get => (Func<object, string?>?)GetValue(DisplaySelectorProperty); set => SetValue(DisplaySelectorProperty, value); }

    /// <summary>The property of an item that <see cref="SelectedValue"/> has. Empty for the item itself.</summary>
    [Category("Data")]
    [Description("The property of an item that SelectedValue has. Empty for the item itself.")]
    public string? ValueMemberPath { get => (string?)GetValue(ValueMemberPathProperty); set => SetValue(ValueMemberPathProperty, value); }

    /// <summary>The property of an item that has its children, empty for a list without a hierarchy.</summary>
    [Category("Data")]
    [Description("The property of an item that has its children, empty for a list without a hierarchy.")]
    public string? ChildrenMemberPath { get => (string?)GetValue(ChildrenMemberPathProperty); set => SetValue(ChildrenMemberPathProperty, value); }

    /// <summary>The columns of the list. Without any it has one, with the texts that the field shows.</summary>
    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [MergableProperty(false)]
    [Description("The columns of the list. Without any it has one, with the texts that the field shows.")]
    public TreeDataGridColumnCollection Columns => _grid.Columns;

    /// <summary>Whether the headers of <see cref="Columns"/> show.</summary>
    [Category("Appearance")]
    [Description("Whether the headers of the columns show.")]
    public bool ColumnHeadersVisible { get => (bool)GetValue(ColumnHeadersVisibleProperty); set => SetValue(ColumnHeadersVisibleProperty, value); }

    /// <summary>Which items the list has, null for all: those that go with what other fields say.</summary>
    [Browsable(false)]
    public Func<object, bool>? Filter { get => (Func<object, bool>?)GetValue(FilterProperty); set => SetValue(FilterProperty, value); }

    /// <summary>Says for each item whether the user can take it, null for all.</summary>
    [Browsable(false)]
    public Func<object, bool>? IsEnabledSelector { get => (Func<object, bool>?)GetValue(IsEnabledSelectorProperty); set => SetValue(IsEnabledSelectorProperty, value); }

    /// <summary>The text of an item.</summary>
    public string GetItemText(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return TextOf(item);
    }

    private string TextOf(object item)
    {
        if (DisplaySelector is { } selector)
        {
            return selector(item) ?? string.Empty;
        }

        if (_display is null)
        {
            foreach (TreeDataGridColumn column in Columns)
            {
                if (column is TreeDataGridTextColumn && column.Definition.Accessor is not null)
                {
                    return column.Definition.GetItemText(item);
                }
            }
        }

        return Convert.ToString(_display is null ? item : _display.GetValue(item), CultureInfo.CurrentCulture) ?? string.Empty;
    }

    private object? ValueOf(object item) => _value is null ? item : _value.GetValue(item);

    /// <summary>What two values are compared by: a number of a table is the same as that of a list, whatever its type.</summary>
    private static object KeyOf(object? value) => value switch
    {
        null or DBNull => s_noValue,
        byte or sbyte or short or ushort or int or uint or long or ulong => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        _ => value,
    };

    private object KeyOfItem(object item) => _value is null ? item : KeyOf(_value.GetValue(item));

    /// <summary>All items, also those below others.</summary>
    private IEnumerable<object> AllItems()
    {
        Stack<IEnumerator> open = new();
        if (_grid.ActualSource.Items is not { } top)
        {
            yield break;
        }

        open.Push(top.GetEnumerator());
        while (open.TryPeek(out IEnumerator? level))
        {
            if (!level.MoveNext())
            {
                open.Pop();
                (level as IDisposable)?.Dispose();
                continue;
            }

            if (level.Current is not { } item)
            {
                continue;
            }

            yield return item;
            if (_grid.ActualSource.ChildrenSelector?.Invoke(item) is { } children)
            {
                open.Push(children.GetEnumerator());
            }
        }
    }

    private void OnItemsSourceChanged()
    {
        _renewed = true;
        if (SearchProvider is null)
        {
            SetItems(ItemsSource);
        }

        Refind();
    }

    private void OnProviderChanged()
    {
        StopProvider();
        _failure = null;
        if (SearchProvider is null)
        {
            SetItems(ItemsSource);
            _renewed = true;
            Refind();
        }

        ApplySearch();
    }

    private void SetItems(object? items) => _grid.ActualSource.Items = items as IEnumerable ?? (items as IListSource)?.GetList();

    private void OnValuePathChanged(string? path)
    {
        _value = string.IsNullOrEmpty(path) ? null : TreeDataGridAccessor.FromPath(path);
        foreach (Entry entry in _entries)
        {
            if (entry.IsFromValue)
            {
                // It was given before the property was known.
                entry.Item = _value is null ? entry.Value : null;
            }
            else
            {
                entry.Value = ValueOf(entry.Item!);
            }
        }

        NoteKeys();
        _byText = null;
        if (_entries.Count > 0)
        {
            _renewed = true;
            Publish();
        }

        Refind();
    }

    // ---- The selection ----

    /// <summary>Whether the field takes one item or several.</summary>
    [Category("Behavior")]
    [Description("Whether the field takes one item or several.")]
    public LookupSelectionMode SelectionMode { get => (LookupSelectionMode)GetValue(SelectionModeProperty); set => SetValue(SelectionModeProperty, value); }

    /// <summary>The most items that the user can take, 0 for any number.</summary>
    [Category("Behavior")]
    [Description("The most items that the user can take, 0 for any number.")]
    public int MaxSelectionCount { get => (int)GetValue(MaxSelectionCountProperty); set => SetValue(MaxSelectionCountProperty, value); }

    /// <summary>
    ///  The item, the first of several, null for none. It is null too while the list doesn't have the item of
    ///  <see cref="SelectedValue"/>. An item that isn't in the list can be set.
    /// </summary>
    [Browsable(false)]
    public object? SelectedItem
    {
        get
        {
            FindItems();
            return GetValue(SelectedItemProperty);
        }
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>
    ///  The <see cref="ValueMemberPath"/> of the item, null for none. A value stays when the list doesn't have its item: it can be
    ///  set before the list, and a record isn't changed by a list that is too short.
    /// </summary>
    [Browsable(false)]
    public object? SelectedValue { get => GetValue(SelectedValueProperty); set => SetValue(SelectedValueProperty, value); }

    /// <summary>
    ///  The items, in the order in which they were taken. A list of the application that can change is kept the same as the
    ///  selection, both ways; without one it is a new list after each change (which a binding gets with <c>Mode=TwoWay</c>).
    /// </summary>
    [Browsable(false)]
    public IList SelectedItems
    {
        get
        {
            FindItems();
            return (IList?)GetValue(SelectedItemsProperty) ?? Array.Empty<object>();
        }
        set => SetValue(SelectedItemsProperty, value);
    }

    /// <summary>The <see cref="ValueMemberPath"/> of all items, in the order in which they were taken, with lists as in <see cref="SelectedItems"/>.</summary>
    [Browsable(false)]
    public IList SelectedValues { get => (IList?)GetValue(SelectedValuesProperty) ?? Array.Empty<object>(); set => SetValue(SelectedValuesProperty, value); }

    /// <summary>Whether an item is selected.</summary>
    public bool IsSelected(object item) => item is not null && _keys.Contains(KeyOfItem(item));

    /// <summary>Selects nothing.</summary>
    public void ClearSelection() => Change([], byUser: false);

    private Entry EntryOf(object item) => new() { Item = item, Value = ValueOf(item) };

    private Entry EntryOfValue(object value) => new() { Value = value, IsFromValue = true, Item = _value is null ? value : null };

    private object KeyOf(Entry entry) => _value is null ? entry.Item ?? s_noValue : KeyOf(entry.Value);

    private void NoteKeys()
    {
        _keys.Clear();
        foreach (Entry entry in _entries)
        {
            _keys.Add(KeyOf(entry));
        }
    }

    private void OnSelectionModeChanged()
    {
        CloseList(settle: false);
        StopSearch();
        Write(string.Empty);
        _currentToken = -1;
        _grid.OnColumnsChanged();
        if (SelectionMode == LookupSelectionMode.Single && _entries.Count > 1)
        {
            Change([_entries[0]], byUser: false);
        }
        else if (SelectionMode == LookupSelectionMode.Multiple && _given is { } given)
        {
            // The list came before the mode.
            TakeList(given);
        }

        ShowSelection();
    }

    private void OnListSet(DependencyPropertyChangedEventArgs e)
    {
        bool values = e.Property == SelectedValuesProperty;
        ref INotifyCollectionChanged? followed = ref values ? ref _followedValues : ref _followedItems;
        EventHandler<NotifyCollectionChangedEventArgs> handler = values ? OnValuesChanged : OnItemsChanged;
        if (followed is not null)
        {
            CollectionChangedEventManager.RemoveHandler(followed, handler);
        }

        followed = e.NewValue as INotifyCollectionChanged;
        if (followed is not null)
        {
            CollectionChangedEventManager.AddHandler(followed, handler);
        }

        if (_syncing)
        {
            return;
        }

        if (e.OldValue is null && e.NewValue is IList { Count: 0 } && _entries.Count > 0)
        {
            // A new list, bound together with a selected item or value: it gets the selection, it doesn't clear it.
            Publish();
            return;
        }

        TakeList(e.Property);
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => OnOwnListChanged(SelectedItemsProperty);

    private void OnValuesChanged(object? sender, NotifyCollectionChangedEventArgs e) => OnOwnListChanged(SelectedValuesProperty);

    private void OnOwnListChanged(DependencyProperty property)
    {
        if (!_syncing)
        {
            TakeList(property);
        }
    }

    /// <summary>What is in a list of the application is selected.</summary>
    private void TakeList(DependencyProperty property)
    {
        List<Entry> entries = [];
        foreach (object? value in (IList?)GetValue(property) ?? Array.Empty<object>())
        {
            if (value is not (null or DBNull))
            {
                entries.Add(property == SelectedValuesProperty ? EntryOfValue(value) : EntryOf(value));
            }
        }

        Change(entries, byUser: false, property);
    }

    /// <param name="entries">What is selected now.</param>
    /// <param name="byUser">Whether the user did it.</param>
    /// <param name="from">The list of the application that it comes from.</param>
    private void Change(List<Entry> entries, bool byUser, DependencyProperty? from = null)
    {
        _given = null;
        if (SelectionMode == LookupSelectionMode.Single && entries.Count > 1)
        {
            // Perhaps the mode comes later: nothing is taken out of the list of the application.
            _given = from;
            entries.RemoveRange(1, entries.Count - 1);
        }

        // Each one once.
        HashSet<object> seen = [];
        entries.RemoveAll(e => !seen.Add(KeyOf(e)));
        bool same = entries.Count == _entries.Count && !entries.Where((e, i) => !Equals(KeyOf(e), KeyOf(_entries[i]))).Any();
        if (!(same && entries.Zip(_entries).All(p => p.First.Item is null || ReferenceEquals(p.First.Item, p.Second.Item))))
        {
            HashSet<Entry> kept = [.. entries];
            foreach (Entry entry in _entries)
            {
                if (entry.Watched is not null && !kept.Contains(entry))
                {
                    Unwatch(entry);
                }
            }

            _entries = entries;
            _currentToken = -1;
            NoteKeys();
            _lost = _entries.Exists(e => e.Item is null);
        }

        StopSearch(keepText: byUser && !same && SelectionMode == LookupSelectionMode.Multiple);
        FindItems();
        List<Entry> now = _entries;
        Publish();
        ShowSelection();
        if (same || now != _entries)
        {
            // Another object for the same value, or the application has changed it again.
            return;
        }

        OnSelectionChanged(EventArgs.Empty);
        if (byUser)
        {
            OnSelectionChangeCommitted(EventArgs.Empty);
        }
    }

    /// <summary>The properties say what is selected.</summary>
    private void Publish()
    {
        if (_syncing)
        {
            return;
        }

        object? item = _entries.Count == 0 ? null : _entries[0].Item, value = _entries.Count == 0 ? null : _entries[0].Value;
        _syncing = true;
        try
        {
            SetCurrentValue(SelectedValueProperty, value);
            SetCurrentValue(SelectedItemProperty, item);
            PublishList(SelectedItemsProperty, _entries.Where(e => e.Item is not null).Select(e => e.Item!), static i => i);
            PublishList(SelectedValuesProperty, _entries.Where(e => e.Value is not null).Select(e => e.Value!), KeyOf);
        }
        finally
        {
            _syncing = false;
        }

        // A view model can answer with something else.
        if (!Equals(KeyOf(GetValue(SelectedValueProperty)), KeyOf(value)))
        {
            Change(GetValue(SelectedValueProperty) is null or DBNull ? [] : [EntryOfValue(GetValue(SelectedValueProperty))], byUser: false);
        }
        else if (!Equals(GetValue(SelectedItemProperty), item))
        {
            Change(GetValue(SelectedItemProperty) is { } other ? [EntryOf(other)] : [], byUser: false);
        }
    }

    private void PublishList(DependencyProperty property, IEnumerable<object> selected, Func<object, object> keyOf)
    {
        if (_given == property)
        {
            return;
        }

        List<object> now = [.. selected];
        IList? list = (IList?)GetValue(property);
        if (list is { IsReadOnly: false, IsFixedSize: false })
        {
            HashSet<object> missing = [.. now.Select(keyOf)];
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is not { } had || !missing.Remove(keyOf(had)))
                {
                    list.RemoveAt(i);
                }
            }

            foreach (object one in now)
            {
                if (missing.Contains(keyOf(one)))
                {
                    list.Add(one);
                }
            }

            return;
        }

        if (list is null ? now.Count > 0 : list.Count != now.Count || !list.Cast<object?>().SequenceEqual(now))
        {
            // An array of their type goes into a property of a view model that wants one.
            Type? type = now.Count > 0 ? now[0].GetType() : list?.GetType().GetElementType();
            Array array = Array.CreateInstance(type is null || now.Exists(o => o.GetType() != type) ? typeof(object) : type, now.Count);
            ((ICollection)now).CopyTo(array, 0);
            SetCurrentValue(property, array);
        }
    }

    private void Unwatch(Entry entry)
    {
        if (entry.Watched is { } watched)
        {
            PropertyChangedEventManager.RemoveHandler(watched, OnSelectedItemChanged, string.Empty);
            entry.Watched = null;
        }
    }

    /// <summary>An item in the field has another text now.</summary>
    private void OnSelectedItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            ShowSelection();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, ShowSelection);
        }
    }

    /// <summary>The list has other items: those of the values are looked for again, once, when they are needed.</summary>
    private void Refind()
    {
        _lost |= _renewed || _entries.Exists(e => e.Item is null);
        if (!_lost || _entries.Count == 0)
        {
            _lost = _renewed = false;
            return;
        }

        if (!_posted)
        {
            _posted = true;
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
            {
                _posted = false;
                ShowSelection();
            });
        }
    }

    private void FindItems()
    {
        if (!_lost)
        {
            return;
        }

        _lost = false;
        bool all = _renewed;
        _renewed = false;
        if (_value is null || _entries.Count == 0)
        {
            return;
        }

        Dictionary<object, Entry> wanted = [];
        foreach (Entry entry in _entries)
        {
            if (all || entry.Item is null)
            {
                wanted.TryAdd(KeyOf(entry), entry);
            }
        }

        bool found = false;
        foreach (object item in AllItems())
        {
            if (wanted.Count == 0)
            {
                break;
            }

            if (wanted.Remove(KeyOfItem(item), out Entry? entry) && !ReferenceEquals(entry.Item, item))
            {
                Unwatch(entry);
                entry.Item = item;
                found = true;
            }
        }

        if (found)
        {
            Publish();
        }
    }

    private void OnRowsChanged(object? sender, EventArgs e)
    {
        if (!_applying)
        {
            _texts = null;
            _byText = null;
            if (_entries.Exists(static entry => entry.Item is null))
            {
                Refind();
            }

            _dropDown?.Refresh();
        }
    }

    private void OnRowChanged(object? sender, TreeDataGridRowEventArgs e)
    {
        _texts?.Remove(e.Item);
        _byText = null;
    }

    private void OnTextsChanged()
    {
        _texts = null;
        _byText = null;
        _grid.OnColumnsChanged();
        ShowSelection();
    }

    private string TextOf(Entry entry)
        => entry.Item is { } item ? TextOf(item)
            // Before there is a list nobody can say what the value means.
            : _grid.ActualSource.Rows.Count > 0 || SearchProvider is not null ? Convert.ToString(entry.Value, CultureInfo.CurrentCulture) ?? string.Empty : string.Empty;

    // (nobody reads more than these)
    private const int ShownTexts = 1000;

    /// <summary>The field shows what is selected.</summary>
    private void ShowSelection()
    {
        FindItems();
        if (SelectionMode == LookupSelectionMode.Single && !_searching)
        {
            Write(_entries.Count == 0 ? string.Empty : TextOf(_entries[0]));
        }

        // (many can be selected with one click: only those are followed that the field can show)
        for (int i = 0; i < _entries.Count && i < 100; i++)
        {
            Entry entry = _entries[i];
            if (entry.Watched is null && entry.Item is INotifyPropertyChanged item)
            {
                PropertyChangedEventManager.AddHandler(item, OnSelectedItemChanged, string.Empty);
                entry.Watched = item;
            }
        }

        InvalidateField();
        _grid.Redraw();
        _dropDown?.Refresh();
        string text = _entries.Count switch
        {
            0 => string.Empty,
            1 => TextOf(_entries[0]),
            _ => string.Join(", ", _entries.Take(ShownTexts).Select(TextOf)) + (_entries.Count > ShownTexts ? ", ..." : string.Empty),
        };
        string before = (string)GetValue(TextProperty);
        if (text != before)
        {
            SetValue(s_textKey, text);
            NotifyValue(before, text);
        }
    }

    /// <summary>
    ///  The text of what is selected, with commas between several (the first 1,000). Setting it selects the item with this text;
    ///  without one nothing changes.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Text
    {
        get
        {
            if (_lost)
            {
                ShowSelection();
            }

            return (string)GetValue(TextProperty);
        }
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                ClearSelection();
            }
            else if (FindByText(value) is { } item)
            {
                SetCurrentValue(SelectedItemProperty, item);
            }
        }
    }

    // ---- Behavior and look ----

    /// <summary>Which items are found for what the user writes.</summary>
    [Category("Behavior")]
    [Description("Which items are found for what the user writes.")]
    public LookupSearchMode SearchMode { get => (LookupSearchMode)GetValue(SearchModeProperty); set => SetValue(SearchModeProperty, value); }

    /// <summary>
    ///  Finds the items for what the user writes, on a server or in a database, in place of <see cref="ItemsSource"/>. It is asked
    ///  with an empty text when the list opens. The token is cancelled when the user goes on writing.
    /// </summary>
    [Browsable(false)]
    public Func<string, CancellationToken, Task<IEnumerable>>? SearchProvider { get => (Func<string, CancellationToken, Task<IEnumerable>>?)GetValue(SearchProviderProperty); set => SetValue(SearchProviderProperty, value); }

    /// <summary>How long the user stops writing before <see cref="SearchProvider"/> is asked, in milliseconds.</summary>
    [Category("Behavior")]
    [Description("How long the user stops writing before the search provider is asked, in milliseconds.")]
    public int SearchDelay { get => (int)GetValue(SearchDelayProperty); set => SetValue(SearchDelayProperty, value); }

    /// <summary>Whether the user can write what isn't in the list: <see cref="NewItemRequested"/> makes the item for it.</summary>
    [Category("Behavior")]
    [Description("Whether the user can write what isn't in the list: NewItemRequested makes the item for it.")]
    public bool AllowNewItems { get => (bool)GetValue(AllowNewItemsProperty); set => SetValue(AllowNewItemsProperty, value); }

    /// <summary>Whether the user can select nothing.</summary>
    [Category("Behavior")]
    [Description("Whether the user can select nothing.")]
    public bool AllowClear { get => (bool)GetValue(AllowClearProperty); set => SetValue(AllowClearProperty, value); }

    /// <summary>Characters that end an item while several are written or pasted. The end of a line and a tab always do.</summary>
    [Category("Behavior")]
    [Description("Characters that end an item while several are written or pasted. The end of a line and a tab always do.")]
    public string? Separators { get => (string?)GetValue(SeparatorsProperty); set => SetValue(SeparatorsProperty, value); }

    /// <summary>Whether the user can't change what is selected.</summary>
    [Category("Behavior")]
    [Description("Whether the user can't change what is selected.")]
    public bool IsReadOnly { get => (bool)GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

    /// <summary>How several items are shown.</summary>
    [Category("Appearance")]
    [Description("How several items are shown.")]
    public LookupSelectionDisplay SelectionDisplay { get => (LookupSelectionDisplay)GetValue(SelectionDisplayProperty); set => SetValue(SelectionDisplayProperty, value); }

    /// <summary>How many lines of tokens there can be. The field gets as high as it needs; what has no place is counted at the end.</summary>
    [Category("Appearance")]
    [Description("How many lines of tokens there can be. The field gets as high as it needs.")]
    public int MaxTokenLines { get => (int)GetValue(MaxTokenLinesProperty); set => SetValue(MaxTokenLinesProperty, value); }

    /// <summary>What the field shows when nothing is selected.</summary>
    [Category("Appearance")]
    [Localizability(LocalizationCategory.Text)]
    [Description("What the field shows when nothing is selected.")]
    public string? PlaceholderText { get => (string?)GetValue(PlaceholderTextProperty); set => SetValue(PlaceholderTextProperty, value); }

    /// <summary>Whether there is a button that selects nothing.</summary>
    [Category("Appearance")]
    [Description("Whether there is a button that selects nothing.")]
    public bool ShowClearButton { get => (bool)GetValue(ShowClearButtonProperty); set => SetValue(ShowClearButtonProperty, value); }

    /// <summary>How many rows the list shows without scrolling.</summary>
    [Category("Behavior")]
    [Description("How many rows the list shows without scrolling.")]
    public int MaxDropDownItems { get => (int)GetValue(MaxDropDownItemsProperty); set => SetValue(MaxDropDownItemsProperty, value); }

    /// <summary>The width of the list, 0 for what its columns need. It is never narrower than the field.</summary>
    [Category("Layout")]
    [Description("The width of the list, 0 for what its columns need. It is never narrower than the field.")]
    public double DropDownWidth { get => (double)GetValue(DropDownWidthProperty); set => SetValue(DropDownWidthProperty, value); }

    /// <summary>Whether the user can give the list another size. It keeps it while the application runs.</summary>
    [Category("Behavior")]
    [Description("Whether the user can give the list another size.")]
    public bool DropDownResizable { get => (bool)GetValue(DropDownResizableProperty); set => SetValue(DropDownResizableProperty, value); }

    /// <summary>Whether the list is open.</summary>
    [Browsable(false)]
    public bool IsDropDownOpen { get => (bool)GetValue(IsDropDownOpenProperty); set => SetValue(IsDropDownOpenProperty, value); }

    // ---- Events ----

    /// <summary>Something else is selected.</summary>
    [Category("Behavior")]
    [Description("Something else is selected.")]
    public event EventHandler? SelectionChanged;

    /// <summary>The user selected something else. It isn't raised for what the application does.</summary>
    [Category("Behavior")]
    [Description("The user selected something else.")]
    public event EventHandler? SelectionChangeCommitted;

    /// <summary>The list opens. The application can still give it its items.</summary>
    [Category("Behavior")]
    [Description("The list opens. The application can still give it its items.")]
    public event EventHandler? DropDownOpened;

    /// <summary>The list has closed.</summary>
    [Category("Behavior")]
    [Description("The list has closed.")]
    public event EventHandler? DropDownClosed;

    /// <summary>The user wrote what isn't in the list, with <see cref="AllowNewItems"/>.</summary>
    [Category("Behavior")]
    [Description("The user wrote what isn't in the list, with AllowNewItems.")]
    public event EventHandler<LookupNewItemEventArgs>? NewItemRequested;

    /// <summary>Raises <see cref="SelectionChanged"/>.</summary>
    protected virtual void OnSelectionChanged(EventArgs e) => SelectionChanged?.Invoke(this, e);

    /// <summary>Raises <see cref="SelectionChangeCommitted"/>.</summary>
    protected virtual void OnSelectionChangeCommitted(EventArgs e) => SelectionChangeCommitted?.Invoke(this, e);

    /// <summary>Raises <see cref="DropDownOpened"/>.</summary>
    protected virtual void OnDropDownOpened(EventArgs e) => DropDownOpened?.Invoke(this, e);

    /// <summary>Raises <see cref="DropDownClosed"/>.</summary>
    protected virtual void OnDropDownClosed(EventArgs e) => DropDownClosed?.Invoke(this, e);

    /// <summary>Raises <see cref="NewItemRequested"/>.</summary>
    protected virtual void OnNewItemRequested(LookupNewItemEventArgs e) => NewItemRequested?.Invoke(this, e);
}
