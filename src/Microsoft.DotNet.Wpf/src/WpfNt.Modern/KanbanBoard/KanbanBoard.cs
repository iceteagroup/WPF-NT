// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Data;

namespace System.Windows.Controls;

/// <summary>
/// Displays bound records in draggable status lanes with cancellable moves and work-in-progress limits.
/// </summary>
/// <remarks>
/// StatusMember must name a writable property for moves. OrderMember, when specified, is rewritten
/// to consecutive zero-based positions in affected lanes. Without it, moves use a session-local order
/// until the source is replaced. Unmapped records remain in the source but are not displayed.
/// IBindingList, INotifyCollectionChanged and INotifyPropertyChanged notifications refresh the board; call
/// RefreshData for plain lists.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	var board = new KanbanBoard { StatusMember = "Status", TitleMember = "Title" };
///	board.Columns.Add(new KanbanColumn { Text = "Backlog", Value = "todo" });
///	board.Columns.Add(new KanbanColumn { Text = "In progress", Value = "doing", WipLimit = 3 });
///	board.DataSource = jobs; // An IList, an IListSource or a collection view.
///	board.CardMoving += (sender, e) => e.Cancel = !MayMove(e.Item);
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(DataSource)), DefaultEvent(nameof(CardClick))]
[Description("Bound status board with draggable cards and work limits.")]
[System.Windows.Markup.ContentProperty(nameof(Columns))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class KanbanBoard : ModernControl
{
    #region Constructors

    static KanbanBoard()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(KanbanBoard), new FrameworkPropertyMetadata(typeof(KanbanBoard)));
        FocusableProperty.OverrideMetadata(typeof(KanbanBoard), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(KanbanBoard), new FrameworkPropertyMetadata(true));
    }

    /// <summary>
    /// Creates an empty board with draggable cards and four-column-friendly default geometry.
    /// </summary>
    public KanbanBoard()
    {
        Columns = new KanbanColumnCollection();
        Columns.Changed += ColumnsChanged;
        InitializeView();
    }

    #endregion

    #region Events

    /// <summary>
    /// Occurs before a permitted move is committed. Set Cancel to reject it.
    /// </summary>
    [Category("Action"), Description("Raised before a move; Cancel rejects it.")]
    public event EventHandler<KanbanCardMoveEventArgs> CardMoving;

    /// <summary>
    /// Raises CardMoving for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCardMoving(KanbanCardMoveEventArgs e) => CardMoving?.Invoke(this, e);

    /// <summary>
    /// Occurs after status and order changes have been committed.
    /// </summary>
    [Category("Action"), Description("Raised after a move is committed.")]
    public event EventHandler<KanbanCardMoveEventArgs> CardMoved;

    /// <summary>
    /// Raises CardMoved for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCardMoved(KanbanCardMoveEventArgs e) => CardMoved?.Invoke(this, e);

    /// <summary>
    /// Occurs when a card is clicked or activated with Enter or Space.
    /// </summary>
    [Category("Action"), Description("Raised when a card is activated.")]
    public event EventHandler<KanbanCardEventArgs> CardClick;

    /// <summary>
    /// Raises CardClick for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCardClick(KanbanCardEventArgs e) => CardClick?.Invoke(this, e);

    /// <summary>
    /// Occurs when a card is double-clicked.
    /// </summary>
    [Category("Action"), Description("Raised when a card is double-clicked.")]
    public event EventHandler<KanbanCardEventArgs> CardDoubleClick;

    /// <summary>
    /// Raises CardDoubleClick for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCardDoubleClick(KanbanCardEventArgs e) => CardDoubleClick?.Invoke(this, e);

    /// <summary>
    /// Occurs when the destination limit rejects a move. The record is unchanged.
    /// </summary>
    [Category("Action"), Description("Raised when the destination work limit rejects a move.")]
    public event EventHandler<KanbanCardMoveEventArgs> WipLimitExceeded;

    /// <summary>
    /// Raises WipLimitExceeded for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnWipLimitExceeded(KanbanCardMoveEventArgs e) => WipLimitExceeded?.Invoke(this, e);

    #endregion

    #region Dependency properties

    private static FrameworkPropertyMetadata Member(string value) =>
        new(value, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((KanbanBoard)d).InvalidateBoard(), (_, v) => v ?? "");

    private static FrameworkPropertyMetadata LayoutValue(object value) =>
        new(value, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((KanbanBoard)d).InvalidateLayout());

    /// <summary>Identifies the <see cref="DataSource"/> dependency property.</summary>
    public static readonly DependencyProperty DataSourceProperty = DependencyProperty.Register(
        nameof(DataSource), typeof(object), typeof(KanbanBoard),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((KanbanBoard)d).OnDataSourceChanged(e.NewValue), (_, v) =>
        {
            ValidateRecords(ResolveList(v)); // Rejects the value before it is stored.
            return v;
        }));

    /// <summary>Identifies the <see cref="CardTemplate"/> dependency property.</summary>
    public static readonly DependencyProperty CardTemplateProperty = DependencyProperty.Register(
        nameof(CardTemplate), typeof(Type), typeof(KanbanBoard),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => { var b = (KanbanBoard)d; b.DisposeTemplates(); b.InvalidateBoard(); }),
        TemplateTypes.IsValid);

    /// <summary>Identifies the <see cref="StatusMember"/> dependency property.</summary>
    public static readonly DependencyProperty StatusMemberProperty = DependencyProperty.Register(nameof(StatusMember), typeof(string), typeof(KanbanBoard), Member("Status"));

    /// <summary>Identifies the <see cref="OrderMember"/> dependency property.</summary>
    public static readonly DependencyProperty OrderMemberProperty = DependencyProperty.Register(nameof(OrderMember), typeof(string), typeof(KanbanBoard), Member(""));

    /// <summary>Identifies the <see cref="TitleMember"/> dependency property.</summary>
    public static readonly DependencyProperty TitleMemberProperty = DependencyProperty.Register(nameof(TitleMember), typeof(string), typeof(KanbanBoard), Member("Title"));

    /// <summary>Identifies the <see cref="TagMember"/> dependency property.</summary>
    public static readonly DependencyProperty TagMemberProperty = DependencyProperty.Register(nameof(TagMember), typeof(string), typeof(KanbanBoard), Member(""));

    /// <summary>Identifies the <see cref="TagToneMember"/> dependency property.</summary>
    public static readonly DependencyProperty TagToneMemberProperty = DependencyProperty.Register(nameof(TagToneMember), typeof(string), typeof(KanbanBoard), Member(""));

    /// <summary>Identifies the <see cref="AvatarMember"/> dependency property.</summary>
    public static readonly DependencyProperty AvatarMemberProperty = DependencyProperty.Register(nameof(AvatarMember), typeof(string), typeof(KanbanBoard), Member(""));

    /// <summary>Identifies the <see cref="MetaMember"/> dependency property.</summary>
    public static readonly DependencyProperty MetaMemberProperty = DependencyProperty.Register(nameof(MetaMember), typeof(string), typeof(KanbanBoard), Member(""));

    /// <summary>Identifies the <see cref="ProgressMember"/> dependency property.</summary>
    public static readonly DependencyProperty ProgressMemberProperty = DependencyProperty.Register(nameof(ProgressMember), typeof(string), typeof(KanbanBoard), Member(""));

    /// <summary>Identifies the <see cref="AllowDrag"/> dependency property.</summary>
    public static readonly DependencyProperty AllowDragProperty = DependencyProperty.Register(nameof(AllowDrag), typeof(bool), typeof(KanbanBoard), LayoutValue(true));

    /// <summary>Identifies the <see cref="AllowReorder"/> dependency property.</summary>
    public static readonly DependencyProperty AllowReorderProperty = DependencyProperty.Register(nameof(AllowReorder), typeof(bool), typeof(KanbanBoard), LayoutValue(true));

    /// <summary>Identifies the <see cref="ColumnWidth"/> dependency property.</summary>
    public static readonly DependencyProperty ColumnWidthProperty = DependencyProperty.Register(nameof(ColumnWidth), typeof(int), typeof(KanbanBoard), LayoutValue(260), v => (int)v >= 120);

    /// <summary>Identifies the <see cref="AutoSizeColumns"/> dependency property.</summary>
    public static readonly DependencyProperty AutoSizeColumnsProperty = DependencyProperty.Register(nameof(AutoSizeColumns), typeof(bool), typeof(KanbanBoard), LayoutValue(true));

    /// <summary>Identifies the <see cref="MaxVisibleCards"/> dependency property.</summary>
    public static readonly DependencyProperty MaxVisibleCardsProperty = DependencyProperty.Register(
        nameof(MaxVisibleCards), typeof(int), typeof(KanbanBoard),
        new FrameworkPropertyMetadata(20, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((KanbanBoard)d).InvalidateBoard()), v => (int)v >= 1);

    /// <summary>Identifies the <see cref="MoreItemText"/> dependency property.</summary>
    public static readonly DependencyProperty MoreItemTextProperty = DependencyProperty.Register(nameof(MoreItemText), typeof(string), typeof(KanbanBoard), LayoutValue(null));

    /// <summary>Identifies the <see cref="MoreItemsText"/> dependency property.</summary>
    public static readonly DependencyProperty MoreItemsTextProperty = DependencyProperty.Register(nameof(MoreItemsText), typeof(string), typeof(KanbanBoard), LayoutValue(null));

    #endregion

    #region Properties

    /// <summary>
    /// Gets the ordered status columns. Values must be unique when data is displayed or moved.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Ordered status columns.")]
    public KanbanColumnCollection Columns { get; }

    /// <summary>
    /// Gets or sets the IList, IListSource (DataTable), or collection view supplying records.
    /// </summary>
    /// <remarks>
    /// Null clears the board. Records must be non-null reference objects and cannot occur twice.
    /// Replacing the source drops all custom templates and resets session-local ordering.
    /// </remarks>
    [DefaultValue(null), Category("Data"), Description("List supplying card records.")]
    public object DataSource
    {
        get => GetValue(DataSourceProperty);
        set => SetValue(DataSourceProperty, value);
    }

    /// <summary>
    /// Gets or sets a concrete UserControl type with a public parameterless constructor.
    /// </summary>
    /// <remarks>
    /// Null uses built-in cards. Instances are created only for visible cards, owned by the board,
    /// and dropped when no longer visible. Tag and DataContext receive the record. Implement IKanbanCardTemplate
    /// to receive DataItem during creation and refresh; interactive children handle their own input.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///	board.CardTemplate = typeof(MyJobCard); // UserControl implementing IKanbanCardTemplate.
    /// ]]>
    /// </code>
    /// </example>
    [DefaultValue(null), Category("Appearance"), Description("Optional owned UserControl type for each visible card.")]
    [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type CardTemplate
    {
        get => TemplateTypes.Annotated(GetValue(CardTemplateProperty));
        set => SetValue(CardTemplateProperty, value);
    }

    /// <summary>
    /// Gets or sets the writable property mapped to column Value.
    /// </summary>
    [DefaultValue("Status"), Category("Data"), Description("Writable status property mapped to column Value.")]
    public string StatusMember
    {
        get => (string)GetValue(StatusMemberProperty);
        set => SetValue(StatusMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the optional writable numeric sort property. Empty retains session-local order.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Optional writable numeric ordering property.")]
    public string OrderMember
    {
        get => (string)GetValue(OrderMemberProperty);
        set => SetValue(OrderMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the literal card title property.
    /// </summary>
    [DefaultValue("Title"), Category("Data"), Description("Property supplying the card title.")]
    public string TitleMember
    {
        get => (string)GetValue(TitleMemberProperty);
        set => SetValue(TitleMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the optional card tag text property.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Optional property supplying tag text.")]
    public string TagMember
    {
        get => (string)GetValue(TagMemberProperty);
        set => SetValue(TagMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the optional MeterTone name or value property for card tags.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Optional property supplying the tag MeterTone.")]
    public string TagToneMember
    {
        get => (string)GetValue(TagToneMemberProperty);
        set => SetValue(TagToneMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the optional person-name property displayed as initials.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Optional person-name property rendered as initials.")]
    public string AvatarMember
    {
        get => (string)GetValue(AvatarMemberProperty);
        set => SetValue(AvatarMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the optional secondary text property.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Optional secondary text property.")]
    public string MetaMember
    {
        get => (string)GetValue(MetaMemberProperty);
        set => SetValue(MetaMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the optional finite percentage property, clamped to zero through 100 for display.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Optional percentage property, displayed between zero and 100.")]
    public string ProgressMember
    {
        get => (string)GetValue(ProgressMemberProperty);
        set => SetValue(ProgressMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets whether drag and keyboard move requests are accepted.
    /// </summary>
    /// <remarks>
    /// The board surface itself is not draggable; programmatic MoveCard calls are still allowed.
    /// </remarks>
    [DefaultValue(true), Category("Behavior"), Description("Allows drag and keyboard moves.")]
    public bool AllowDrag
    {
        get => (bool)GetValue(AllowDragProperty);
        set => SetValue(AllowDragProperty, value);
    }

    /// <summary>
    /// Gets or sets whether cards may be reordered within their current column.
    /// </summary>
    [DefaultValue(true), Category("Behavior"), Description("Allows reordering within the current column.")]
    public bool AllowReorder
    {
        get => (bool)GetValue(AllowReorderProperty);
        set => SetValue(AllowReorderProperty, value);
    }

    /// <summary>
    /// Gets or sets the fixed or minimum lane width in pixels.
    /// </summary>
    [DefaultValue(260), Category("Layout"), Description("Fixed or minimum column width in pixels.")]
    public int ColumnWidth
    {
        get => (int)GetValue(ColumnWidthProperty);
        set => SetValue(ColumnWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets whether columns share available width while retaining ColumnWidth as their minimum.
    /// </summary>
    [DefaultValue(true), Category("Layout"), Description("Columns share available width while retaining their minimum.")]
    public bool AutoSizeColumns
    {
        get => (bool)GetValue(AutoSizeColumnsProperty);
        set => SetValue(AutoSizeColumnsProperty, value);
    }

    /// <summary>
    /// Gets or sets the initial visible cards per column. The More button expands that column.
    /// </summary>
    [DefaultValue(20), Category("Behavior"), Description("Initial visible cards per column before the More action.")]
    public int MaxVisibleCards
    {
        get => (int)GetValue(MaxVisibleCardsProperty);
        set => SetValue(MaxVisibleCardsProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "+ {0} more" text (one hidden card).
    /// </summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text.
    /// {0} is the hidden card count. Literal braces can be written as <c>{{</c> and <c>}}</c>.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “+ {0} more”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string MoreItemText
    {
        get => (string)GetValue(MoreItemTextProperty);
        set => SetValue(MoreItemTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "+ {0} more" text (several hidden cards).
    /// </summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text.
    /// {0} is the hidden card count. Literal braces can be written as <c>{{</c> and <c>}}</c>.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “+ {0} more”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string MoreItemsText
    {
        get => (string)GetValue(MoreItemsTextProperty);
        set => SetValue(MoreItemsTextProperty, value);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Refreshes the bound list, template records, and the board after plain-list changes.
    /// </summary>
    public void RefreshData()
    {
        if (moving)
        {
            return;
        }

        IList next = ResolveList(DataSource);
        ValidateRecords(next);
        UnwireSource();
        boundList = next;
        WireSource();
        var current = new HashSet<object>(boundList?.Cast<object>() ?? Enumerable.Empty<object>(), ReferenceEqualityComparer.Instance);
        foreach (object record in localOrder.Keys.Where(x => !current.Contains(x)).ToArray())
        {
            localOrder.Remove(record);
        }

        foreach (KeyValuePair<object, FrameworkElement> pair in templates)
        {
            if (pair.Value is IKanbanCardTemplate template)
            {
                template.DataItem = pair.Key;
            }
        }

        InvalidateBoard();
    }

    /// <summary>
    /// Refreshes the presentation of a source record without replacing the source.
    /// </summary>
    /// <param name="item">Record belonging to DataSource.</param>
    public void RefreshCard(object item)
    {
        RequireItem(item);
        if (templates.TryGetValue(item, out FrameworkElement control) && control is IKanbanCardTemplate template)
        {
            template.DataItem = item;
        }

        InvalidateBoard();
    }

    /// <summary>
    /// Requests a move, validates the destination, and writes the bound status and optional order.
    /// </summary>
    /// <remarks>
    /// Index is the destination position after removing the moving card; -1 appends. False indicates
    /// cancellation, a disabled destination, a WIP rejection, or a forbidden same-column reorder.
    /// Programmatic moves do not require AllowDrag. Read-only or incompatible data members throw.
    /// Property setter failures attempt to restore prior values; source setters should support rollback.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///	bool accepted = board.MoveCard(job, board.Columns[1], 0);
    /// ]]>
    /// </code>
    /// </example>
    /// <param name="item">Record in DataSource.</param>
    /// <param name="column">Destination owned by this board.</param>
    /// <param name="index">Zero-based position, or -1 to append.</param>
    /// <returns>True when the move is committed or already at that position.</returns>
    public bool MoveCard(object item, KanbanColumn column, int index = -1)
    {
        RequireItem(item);
        if (moving || validating)
        {
            throw new InvalidOperationException("A move is already in progress.");
        }

        if (!Columns.Contains(column))
        {
            throw new ArgumentException("Column does not belong to this board.", nameof(column));
        }

        ValidateColumns();
        KanbanColumn oldColumn = FindColumn(item);
        List<object> destination = Records(column).Where(x => !ReferenceEquals(x, item)).ToList();
        if (index == -1)
        {
            index = destination.Count;
        }

        if (index < 0 || index > destination.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var args = new KanbanCardMoveEventArgs(item, oldColumn, column, index);
        if (!IsEnabled || !column.AllowDrop || (ReferenceEquals(oldColumn, column) && !AllowReorder))
        {
            return false;
        }

        if (!ReferenceEquals(oldColumn, column) && column.WipLimit > 0 && destination.Count >= column.WipLimit)
        {
            OnWipLimitExceeded(args);
            return false;
        }

        int before = revision;
        validating = true;
        try
        {
            OnCardMoving(args);
        }
        finally
        {
            validating = false;
        }

        if (args.Cancel || before != revision || !IsEnabled)
        {
            return false;
        }

        // Recheck source membership and values: event handlers may mutate a plain list without notifications.
        RequireItem(item);
        if (!ReferenceEquals(FindColumn(item), oldColumn) || !column.AllowDrop)
        {
            return false;
        }

        destination = Records(column).Where(x => !ReferenceEquals(x, item)).ToList();
        if (index > destination.Count)
        {
            return false;
        }

        if (!ReferenceEquals(oldColumn, column) && column.WipLimit > 0 && destination.Count >= column.WipLimit)
        {
            OnWipLimitExceeded(args);
            return false;
        }

        destination.Insert(index, item);
        var writes = new List<(object Record, PropertyDescriptor Property, object Old, object New)>();
        PropertyDescriptor status = Writable(item, StatusMember);
        writes.Add((item, status, status.GetValue(item), ConvertValue(column.Value, status.PropertyType)));
        List<object> source = oldColumn == null || ReferenceEquals(oldColumn, column) ? new List<object>() : Records(oldColumn).Where(x => !ReferenceEquals(x, item)).ToList();
        if (OrderMember.Length != 0)
        {
            foreach (List<object> lane in new[] { source, destination })
            {
                for (int i = 0; i < lane.Count; i++)
                {
                    PropertyDescriptor property = Writable(lane[i], OrderMember);
                    writes.Add((lane[i], property, property.GetValue(lane[i]), ConvertValue(i, property.PropertyType)));
                }
            }
        }

        moving = true;
        int applied = 0;
        try
        {
            foreach ((object record, PropertyDescriptor property, _, object value) in writes)
            {
                applied++;
                property.SetValue(record, value);
            }

            if (OrderMember.Length == 0)
            {
                foreach (List<object> lane in new[] { source, destination })
                {
                    for (int i = 0; i < lane.Count; i++)
                    {
                        localOrder[lane[i]] = i;
                    }
                }
            }
        }
        catch
        {
            for (int i = applied - 1; i >= 0; i--)
            {
                try
                {
                    writes[i].Property.SetValue(writes[i].Record, writes[i].Old);
                }
                catch
                {
                    // Preserve the original binding error.
                }
            }

            throw;
        }
        finally
        {
            moving = false;
            InvalidateBoard();
        }

        OnCardMoved(args);
        return true;
    }

    #endregion

    #region Implementation

    private IList boundList;
    private int revision;
    private bool moving, validating, buildingTemplates;
    private readonly Dictionary<object, int> localOrder = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, FrameworkElement> templates = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<KanbanColumn> expanded = new();
    private readonly List<INotifyPropertyChanged> observed = new();
    private readonly Dictionary<(Type, string), PropertyDescriptor> descriptors = new();


    private void OnDataSourceChanged(object value)
    {
        IList next = ResolveList(value);
        UnwireSource();
        boundList = next;
        localOrder.Clear();
        WireSource();
        RefreshData();
    }

    private void InvalidateBoard()
    {
        unchecked
        {
            revision++;
        }

        ReconcileTemplates();
        InvalidateLayout();
    }

    private static IList ResolveList(object value)
    {
        if (value == null)
        {
            return null;
        }

        if (value is IListSource listSource)
        {
            value = listSource.GetList();
        }

        if (value is CollectionView view && view is not IList)
        {
            value = view.SourceCollection;
        }

        return value as IList ?? throw new ArgumentException("DataSource must resolve to an IList.");
    }

    private static void ValidateRecords(IList list)
    {
        if (list == null)
        {
            return;
        }

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (object record in list)
        {
            if (record == null || record.GetType().IsValueType || !seen.Add(record))
            {
                throw new ArgumentException("Records must be distinct non-null reference objects.");
            }
        }
    }

    private void ValidateColumns()
    {
        if (Columns.Select(c => c.Value).Distinct(StringComparer.Ordinal).Count() != Columns.Count)
        {
            throw new InvalidOperationException("Kanban column values must be unique.");
        }
    }

    private void RequireItem(object item)
    {
        if (item == null || boundList == null || !boundList.Cast<object>().Any(x => ReferenceEquals(x, item)))
        {
            throw new ArgumentException("Item does not belong to DataSource.", nameof(item));
        }
    }

    private PropertyDescriptor Descriptor(object item, string member)
    {
        // Plain CLR records share one descriptor per type; typed records (DataRowView) are looked up each time.
        if (item is ICustomTypeDescriptor)
        {
            return System.Windows.Controls.Modern.DataMembers.Of(item).Find(member, true);
        }

        Type type = item.GetType();
        if (!descriptors.TryGetValue((type, member), out PropertyDescriptor property))
        {
            property = System.Windows.Controls.Modern.DataMembers.Of(item).Find(member, true);
            descriptors[(type, member)] = property;
        }

        return property;
    }

    private object Read(object item, string member)
    {
        if (member.Length == 0)
        {
            return null;
        }

        PropertyDescriptor property = Descriptor(item, member) ?? throw new ArgumentException("Data member not found: " + member);
        object value = property.GetValue(item);
        return value == DBNull.Value ? null : value;
    }

    private PropertyDescriptor Writable(object item, string member)
    {
        PropertyDescriptor property = Descriptor(item, member);
        if (property == null || property.IsReadOnly)
        {
            throw new InvalidOperationException("A writable data member is required: " + member);
        }

        return property;
    }

    private static object ConvertValue(object value, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(object) || type.IsInstanceOfType(value))
        {
            return value;
        }

        if (type.IsEnum)
        {
            return Enum.Parse(type, Convert.ToString(value, CultureInfo.InvariantCulture), true);
        }

        return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }

    private KanbanColumn FindColumn(object item)
    {
        string status = Convert.ToString(Read(item, StatusMember), CultureInfo.InvariantCulture);
        foreach (KanbanColumn column in Columns)
        {
            if (column.Value == status)
            {
                return column;
            }
        }

        return null;
    }

    private List<object> Records(KanbanColumn column) => GroupRecords().TryGetValue(column, out List<object> list) ? list : new List<object>();

    /// <summary>The records of every column in display order (one pass over the source).</summary>
    private Dictionary<KanbanColumn, List<object>> GroupRecords()
    {
        var lanes = new Dictionary<KanbanColumn, List<(object Record, int Index, double Order)>>();
        if (boundList != null)
        {
            int index = 0;
            foreach (object record in boundList)
            {
                KanbanColumn column = FindColumn(record);
                if (column != null)
                {
                    double order = OrderMember.Length == 0 ? (localOrder.TryGetValue(record, out int local) ? local : index) : Convert.ToDouble(Read(record, OrderMember) ?? 0, CultureInfo.InvariantCulture);
                    if (!lanes.TryGetValue(column, out var list))
                    {
                        lanes[column] = list = new();
                    }

                    list.Add((record, index, order));
                }

                index++;
            }
        }

        return lanes.ToDictionary(p => p.Key, p => p.Value.OrderBy(x => x.Order).ThenBy(x => x.Index).Select(x => x.Record).ToList());
    }

    private void ColumnsChanged(object sender, EventArgs e)
    {
        expanded.RemoveWhere(c => !Columns.Contains(c));
        InvalidateBoard();
    }

    private void SourceChanged(object sender, ListChangedEventArgs e) => RefreshData();

    private void CollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => RefreshData();

    private void RecordChanged(object sender, PropertyChangedEventArgs e)
    {
        if (!moving)
        {
            InvalidateBoard();
        }
    }

    private void WireSource()
    {
        if (boundList is IBindingList binding)
        {
            binding.ListChanged += SourceChanged;
        }
        else
        {
            if (boundList is INotifyCollectionChanged notify)
            {
                notify.CollectionChanged += CollectionChanged;
            }

            if (boundList != null)
            {
                foreach (INotifyPropertyChanged record in boundList.OfType<INotifyPropertyChanged>())
                {
                    observed.Add(record);
                    record.PropertyChanged += RecordChanged;
                }
            }
        }
    }

    private void UnwireSource()
    {
        if (boundList is IBindingList binding)
        {
            binding.ListChanged -= SourceChanged;
        }

        if (boundList is INotifyCollectionChanged notify)
        {
            notify.CollectionChanged -= CollectionChanged;
        }

        foreach (INotifyPropertyChanged record in observed)
        {
            record.PropertyChanged -= RecordChanged;
        }

        observed.Clear();
    }

    private void DisposeTemplates()
    {
        foreach (FrameworkElement control in templates.Values)
        {
            RemoveVisualChild(control);
            (control as IDisposable)?.Dispose();
        }

        templates.Clear();
    }

    private void ReconcileTemplates()
    {
        if (buildingTemplates)
        {
            return;
        }

        buildingTemplates = true;
        try
        {
            var visible = new HashSet<object>(ReferenceEqualityComparer.Instance);
            if (CardTemplate != null && boundList != null)
            {
                foreach (KeyValuePair<KanbanColumn, List<object>> lane in GroupRecords())
                {
                    foreach (object record in lane.Value.Take(expanded.Contains(lane.Key) ? int.MaxValue : MaxVisibleCards))
                    {
                        visible.Add(record);
                        if (templates.ContainsKey(record))
                        {
                            continue;
                        }

                        var template = TemplateTypes.Create(CardTemplate);
                        template.Tag = record;
                        template.DataContext = record;
                        if (template is IKanbanCardTemplate bound)
                        {
                            bound.DataItem = record;
                        }

                        templates.Add(record, template);
                        AddVisualChild(template);
                    }
                }
            }

            foreach (object record in templates.Keys.Where(x => !visible.Contains(x)).ToArray())
            {
                FrameworkElement template = templates[record];
                templates.Remove(record);
                RemoveVisualChild(template);
                (template as IDisposable)?.Dispose();
            }
        }
        finally
        {
            buildingTemplates = false;
        }
    }

    #endregion
}
