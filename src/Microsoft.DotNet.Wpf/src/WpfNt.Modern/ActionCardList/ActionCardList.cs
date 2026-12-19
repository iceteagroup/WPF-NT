// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Globalization;
using System.Linq;

namespace System.Windows.Controls
{

    /// <summary>
    /// Displays a data-bound, fixed-height virtual window of ActionCard controls.
    /// </summary>
    /// <remarks>
    /// Only WindowSize cards exist at once; scrolling disposes outgoing cards and creates incoming cards.
    /// This virtualizes controls, not source data: the full IList remains available on the server.
    /// Use CardCreated to attach actions and content, storing persistent state in the source record.
    /// Content created for a card is disposed with that card when it leaves the window.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var list = new ActionCardList { Dock = DockStyle.Fill, ItemHeight = 108 };
    ///    list.DisplayMembers.Title = "Name";
    ///    list.CardCreated += (sender, e) =>
    ///    {
    ///        e.Card.Actions.Add(new CardAction { Name = "open", Text = "Open" });
    ///        e.Card.ActionClick += (s, a) => MessageBox.Show(e.DataItem.ToString());
    ///    };
    ///    list.DataSource = jobs; // IList, BindingList, DataTable, or BindingSource.
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(DataSource)), DefaultEvent(nameof(ItemClick))]
    [ComplexBindingProperties(nameof(DataSource), nameof(DataMember))]
    [Description("Displays a data-bound virtual window of fixed-height ActionCards.")]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class ActionCardList : WorkflowControl
    {

        #region Dependency properties

        /// <summary>Identifies the <see cref="ItemSpacing"/> dependency property.</summary>
        public static readonly DependencyProperty ItemSpacingProperty = ViewProperty<ActionCardList>(nameof(ItemSpacing), typeof(int), 8, (d, e) => ((ActionCardList)d).InvalidateView(), v => v is int i && i >= 0 && i <= 256);

        /// <summary>Identifies the <see cref="ItemHeight"/> dependency property.</summary>
        public static readonly DependencyProperty ItemHeightProperty = ViewProperty<ActionCardList>(nameof(ItemHeight), typeof(int), 108, (d, e) =>
        {
            var list = (ActionCardList)d;
            foreach (var card in list.cards.Values) card.Height = (int)e.NewValue;
            list.InvalidateView();
        }, v => v is int i && i >= 32 && i <= 4096);

        /// <summary>Identifies the <see cref="DataSource"/> dependency property.</summary>
        public static readonly DependencyProperty DataSourceProperty = DependencyProperty.Register(nameof(DataSource), typeof(object), typeof(ActionCardList),
            new FrameworkPropertyMetadata(null, (d, e) => ((ActionCardList)d).OnDataSourcePropertyChanged(e.OldValue, e.NewValue)));

        #endregion

        #region Constructors

        static ActionCardList()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ActionCardList), new FrameworkPropertyMetadata(typeof(ActionCardList)));
        }

        /// <summary>
        /// Initializes an empty virtual list with a 32-card window.
        /// </summary>
        public ActionCardList()
        {
            DisplayMembers = new ActionCardDisplayMembers();
            DisplayMembers.PropertyChanged += MappingChanged;
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs after a card is created and mapped, before it enters the displayed window.
        /// </summary>
        /// <remarks>
        /// Add commands, content, and event handlers here. Do not retain the transient card after it leaves the
        /// window. Changing the source from this callback is not supported.
        /// </remarks>
        [Category("Data"), Description("Occurs when a transient card has been created and mapped.")]
        public event EventHandler<ActionCardListItemEventArgs> CardCreated;

        /// <summary>
        /// Occurs when a materialized card header is invoked.
        /// </summary>
        [Category("Action"), Description("Occurs when a visible card header is invoked.")]
        public event EventHandler<ActionCardListItemEventArgs> ItemClick;

        /// <summary>
        /// Occurs after DataSource changes.
        /// </summary>
        [Category("Property Changed"), Description("Occurs after DataSource changes.")]
        public event EventHandler DataSourceChanged;

        /// <summary>
        /// Raises CardCreated independently of event subscriptions.
        /// </summary>
        /// <param name="e">New card and source record.</param>
        protected virtual void OnCardCreated(ActionCardListItemEventArgs e) => CardCreated?.Invoke(this, e);

        /// <summary>
        /// Raises ItemClick.
        /// </summary>
        /// <param name="e">Clicked card and source record.</param>
        protected virtual void OnItemClick(ActionCardListItemEventArgs e) => ItemClick?.Invoke(this, e);

        /// <summary>
        /// Raises DataSourceChanged.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnDataSourceChanged(EventArgs e) => DataSourceChanged?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the source list, list source, BindingSource, or object resolved through DataMember.
        /// </summary>
        /// <remarks>
        /// Binding-list and collection notifications rebuild the current window. Plain lists require RefreshData.
        /// Source notifications must occur in the owning Wisej session. No data is sent beyond the materialized window.
        /// </remarks>
        [Category("Data"), DefaultValue(null), AttributeProvider(typeof(IListSource))]
        [Description("The data source resolved to an IList.")]
        public object DataSource
        {
            get => GetValue(DataSourceProperty);
            set => SetValue(DataSourceProperty, value);
        }

        /// <summary>
        /// Gets or sets the list-valued member resolved from DataSource. Empty uses the source directly.
        /// </summary>
        [Category("Data"), DefaultValue("")]
        [Description("The list-valued member of DataSource.")]
        public string DataMember
        {
            get => dataMember;
            set
            {
                value ??= "";
                if (dataMember == value) return;
                EnsureNotBuilding();
                var next = ResolveList(DataSource, value);
                var cards = BuildWindow(next, 0);
                UnwireSource();
                dataMember = value;
                boundList = next;
                WireSource();
                CommitWindow(cards, 0, true);
            }
        }

        /// <summary>
        /// Gets the source property mappings. Set mappings before DataSource when possible.
        /// </summary>
        [Category("Data"), MergableProperty(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        [Description("The source property mappings used by generated cards.")]
        public ActionCardDisplayMembers DisplayMembers { get; }

        /// <summary>
        /// Gets or sets each card's fixed height in pixels. The default is 108.
        /// </summary>
        /// <remarks>
        /// Fixed geometry permits accurate virtual scrolling. Choose a height that contains all card text and content.
        /// </remarks>
        [Category("Appearance"), DefaultValue(108)]
        [Description("The fixed card height in pixels.")]
        public int ItemHeight
        {
            get => (int)GetValue(ItemHeightProperty);
            set
            {
                if (value < 32 || value > 4096) throw new ArgumentOutOfRangeException(nameof(value), "Height must be between 32 and 4096 pixels.");
                SetValue(ItemHeightProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the gap between cards in pixels. The default is 8.
        /// </summary>
        [Category("Appearance"), DefaultValue(8)]
        [Description("The gap between cards in pixels.")]
        public int ItemSpacing
        {
            get => (int)GetValue(ItemSpacingProperty);
            set
            {
                if (value < 0 || value > 256) throw new ArgumentOutOfRangeException(nameof(value));
                SetValue(ItemSpacingProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the maximum number of materialized cards, from 1 through 200. The default is 32.
        /// </summary>
        /// <remarks>
        /// The window must cover the viewport plus several offscreen rows. Increasing it reduces scroll requests
        /// at the cost of more server controls and DOM widgets; it never changes the source collection.
        /// </remarks>
        [Category("Behavior"), DefaultValue(32)]
        [Description("The maximum number of materialized cards, from 1 through 200.")]
        public int WindowSize
        {
            get => windowSize;
            set
            {
                if (value < 1 || value > 200) throw new ArgumentOutOfRangeException(nameof(value));
                if (windowSize == value) return;
                EnsureNotBuilding();
                int old = windowSize;
                windowSize = value;
                try { RefreshData(); }
                catch { windowSize = old; throw; }
            }
        }

        /// <summary>
        /// Gets the current number of source records.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int ItemCount => boundList?.Count ?? 0;

        /// <summary>
        /// Gets the current number of instantiated cards, never exceeding WindowSize.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int MaterializedCount => cards.Count;

        internal override double DefaultWidth => 540;

        #endregion

        #region Methods

        /// <summary>
        /// Rebuilds the current window after a plain source list or its records change.
        /// </summary>
        /// <remarks>
        /// Existing cards and content are disposed, and CardCreated runs for the refreshed window.
        /// The current scroll position is retained and clamped when the source becomes shorter.
        /// </remarks>
        public void RefreshData()
        {
            EnsureNotBuilding();
            var next = ResolveList(DataSource, DataMember);
            int start = ClampStart(windowStart, next?.Count ?? 0);
            var replacement = BuildWindow(next, start);
            UnwireSource();
            boundList = next;
            WireSource();
            CommitWindow(replacement, start, true);
        }


        #endregion

        #region Implementation

        private object dataSource;
        private bool revertingDataSource;

        private void OnDataSourcePropertyChanged(object oldValue, object value)
        {
            if (revertingDataSource || ReferenceEquals(dataSource, value)) return;
            try
            {
                EnsureNotBuilding();
                var next = ResolveList(value, DataMember);
                var built = BuildWindow(next, 0);
                UnwireSource();
                dataSource = value;
                boundList = next;
                WireSource();
                CommitWindow(built, 0, true);
            }
            catch
            {
                revertingDataSource = true;
                try { SetCurrentValue(DataSourceProperty, oldValue); }
                finally { revertingDataSource = false; }
                throw;
            }
            OnDataSourceChanged(EventArgs.Empty);
        }
        private IList boundList;
        private string dataMember = "";
        private int windowSize = 32, windowStart, revision, lastRequest;
        private bool building;
        private Dictionary<int, ActionCard> cards = new Dictionary<int, ActionCard>();
        private readonly List<INotifyPropertyChanged> observedRecords = new List<INotifyPropertyChanged>();

        private static IList ResolveList(object source, string member)
        {
            if (source == null) return null;
            return WorkflowBinding.ResolveList(source, member);
        }

        private int ClampStart(int start, int count) => Math.Max(0, Math.Min(start, Math.Max(0, count - WindowSize)));
        private void EnsureNotBuilding() { if (building) throw new InvalidOperationException("Do not change the list while CardCreated is running."); }
        private void InvalidateView() { unchecked { revision++; } lastRequest = 0; UpdateView(); }
        private void MappingChanged(object sender, PropertyChangedEventArgs e) => RefreshData();
        private void SourceChanged(object sender, ListChangedEventArgs e) => RefreshData();
        private void CollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => RefreshData();
        private void RecordChanged(object sender, PropertyChangedEventArgs e) => RefreshData();

        private Dictionary<int, ActionCard> BuildWindow(IList source, int start)
        {
            var result = new Dictionary<int, ActionCard>();
            building = true;
            try
            {
                int count = source?.Count ?? 0;
                for (int i = start; i < Math.Min(count, start + WindowSize); i++)
                {
                    object record = source[i] ?? throw new ArgumentException("DataSource cannot contain null records.");
                    var card = new ActionCard { Height = ItemHeight };
                    result.Add(i, card);
                    MapCard(card, record);
                    var args = new ActionCardListItemEventArgs(card, i, record);
                    card.Click += (s, e) => { if (cards.TryGetValue(args.Index, out var current) && ReferenceEquals(current, card)) OnItemClick(args); };
                    OnCardCreated(args);
                }
                return result;
            }
            catch { throw; }
            finally { building = false; }
        }

        private void MapCard(ActionCard card, object record)
        {
            var properties = System.Windows.Controls.Modern.DataMembers.Of(record);
            object Read(string name, string conventional)
            {
                var property = properties.Find(string.IsNullOrEmpty(name) ? conventional : name, true);
                if (property == null && name.Length != 0) throw new ArgumentException("Data member not found: " + name);
                object value = property?.GetValue(record);
                return value == DBNull.Value ? null : value;
            }
            card.Title = Convert.ToString(Read(DisplayMembers.Title, "Title"), CultureInfo.CurrentCulture);
            card.Description = Convert.ToString(Read(DisplayMembers.Description, "Description"), CultureInfo.CurrentCulture);
            card.Meta = Convert.ToString(Read(DisplayMembers.Meta, "Meta"), CultureInfo.CurrentCulture);
            card.Icon = Convert.ToString(Read(DisplayMembers.Icon, "Icon"), CultureInfo.CurrentCulture);
            card.Badge = Convert.ToString(Read(DisplayMembers.Badge, "Badge"), CultureInfo.CurrentCulture);
            object iconTone = Read(DisplayMembers.IconTone, "IconTone"), badgeTone = Read(DisplayMembers.BadgeTone, "BadgeTone");
            if (iconTone != null) card.IconTone = Enum.Parse<ActionCardTone>(Convert.ToString(iconTone, CultureInfo.InvariantCulture), true);
            if (badgeTone != null) card.BadgeTone = Enum.Parse<ActionCardTone>(Convert.ToString(badgeTone, CultureInfo.InvariantCulture), true);
        }

        private void CommitWindow(Dictionary<int, ActionCard> next, int start, bool invalidate)
        {
            var old = cards;
            cards = next;
            windowStart = start;
            foreach (var card in old.Values)
                if (!next.ContainsValue(card)) Unhost(card);
            foreach (var pair in next)
            {
                System.Windows.Input.KeyboardNavigation.SetTabIndex(pair.Value, pair.Key - start + 1);
                Host(pair.Value);
            }
            if (invalidate) InvalidateView(); else UpdateView();
        }

        private void WireSource()
        {
                        if (boundList is IBindingList binding) binding.ListChanged += SourceChanged;
            else
            {
                if (boundList is INotifyCollectionChanged observable) observable.CollectionChanged += CollectionChanged;
                if (boundList != null)
                    foreach (var record in boundList.OfType<INotifyPropertyChanged>().Distinct<INotifyPropertyChanged>(ReferenceEqualityComparer.Instance))
                    {
                        observedRecords.Add(record);
                        record.PropertyChanged += RecordChanged;
                    }
            }
        }

        private void UnwireSource()
        {
                        if (boundList is IBindingList binding) binding.ListChanged -= SourceChanged;
            if (boundList is INotifyCollectionChanged observable) observable.CollectionChanged -= CollectionChanged;
            foreach (var record in observedRecords) record.PropertyChanged -= RecordChanged;
            observedRecords.Clear();
        }

        // The web widget's "rangeChanged" event: the scroll position needs the window to start at another record.
        private void ProcessRange(int start)
        {
            int request = lastRequest + 1;
            if (!IsEnabled || building || start < 0 || (start >= ItemCount && !(start == 0 && ItemCount == 0)))
                return;
            start = ClampStart(start, ItemCount);
            if (start == windowStart) { lastRequest = request; UpdateView(); return; }
            // Build only missing cards, keeping overlapping controls and their local state alive.
            var next = new Dictionary<int, ActionCard>();
            var created = new List<ActionCard>();
            building = true;
            try
            {
                for (int i = start; i < Math.Min(ItemCount, start + WindowSize); i++)
                {
                    if (!cards.TryGetValue(i, out var card))
                    {
                        object record = boundList[i] ?? throw new ArgumentException("DataSource cannot contain null records.");
                        card = new ActionCard { Height = ItemHeight };
                        created.Add(card);
                        MapCard(card, record);
                        var eventArgs = new ActionCardListItemEventArgs(card, i, record);
                        card.Click += (s, a) => { if (cards.TryGetValue(eventArgs.Index, out var current) && ReferenceEquals(current, eventArgs.Card)) OnItemClick(eventArgs); };
                        OnCardCreated(eventArgs);
                    }
                    next.Add(i, card);
                }
            }
            catch { throw; }
            finally { building = false; }
            lastRequest = request;
            CommitWindow(next, start, false);
        }

        #endregion


    }
}
