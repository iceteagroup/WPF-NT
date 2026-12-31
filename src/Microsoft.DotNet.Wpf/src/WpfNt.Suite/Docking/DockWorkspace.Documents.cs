// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Windows.Data;

namespace System.Windows.Controls.Suite;

// The documents from a collection of the application (MVVM).
public partial class DockWorkspace
{
    /// <summary>Identifies the <see cref="DocumentsSource"/> property.</summary>
    public static readonly DependencyProperty DocumentsSourceProperty = DependencyProperty.Register(nameof(DocumentsSource), typeof(IEnumerable), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, e) => ((DockWorkspace)d).OnDocumentsSourceChanged((IEnumerable?)e.OldValue, (IEnumerable?)e.NewValue)));

    /// <summary>Identifies the <see cref="DocumentTemplate"/> property.</summary>
    public static readonly DependencyProperty DocumentTemplateProperty = DependencyProperty.Register(nameof(DocumentTemplate), typeof(DataTemplate), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, _) => ((DockWorkspace)d).PrepareDocuments()));

    /// <summary>Identifies the <see cref="DocumentTemplateSelector"/> property.</summary>
    public static readonly DependencyProperty DocumentTemplateSelectorProperty = DependencyProperty.Register(nameof(DocumentTemplateSelector), typeof(DataTemplateSelector), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, _) => ((DockWorkspace)d).PrepareDocuments()));

    /// <summary>Identifies the <see cref="DocumentStyle"/> property.</summary>
    public static readonly DependencyProperty DocumentStyleProperty = DependencyProperty.Register(nameof(DocumentStyle), typeof(Style), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, _) => ((DockWorkspace)d).PrepareDocuments()));

    /// <summary>Identifies the <see cref="DocumentTextPath"/> property.</summary>
    public static readonly DependencyProperty DocumentTextPathProperty = DependencyProperty.Register(nameof(DocumentTextPath), typeof(string), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, _) => ((DockWorkspace)d).PrepareDocuments()));

    /// <summary>Identifies the <see cref="ActiveDocumentItem"/> property.</summary>
    public static readonly DependencyProperty ActiveDocumentItemProperty = DependencyProperty.Register(nameof(ActiveDocumentItem), typeof(object), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((DockWorkspace)d).OnActiveDocumentItemSet(e.NewValue)));

    private readonly Dictionary<object, DockPane> _itemPanes = new(new ItemComparer());
    private bool _syncingItems;
    private bool _notingItem;

    /// <summary>
    ///  The documents of the application: each item is a document, with the item as its data context. A document the user
    ///  closes is removed from the collection, if it allows that. An item that is a <see cref="DockPane"/> is the document itself.
    /// </summary>
    [Category("Documents")]
    [Description("The collection of the application whose items are the documents.")]
    [Bindable(true)]
    public IEnumerable? DocumentsSource
    {
        get => (IEnumerable?)GetValue(DocumentsSourceProperty);
        set => SetValue(DocumentsSourceProperty, value);
    }

    /// <summary>The template that shows an item of <see cref="DocumentsSource"/>.</summary>
    [Category("Documents")]
    [Description("The template that shows an item of DocumentsSource.")]
    public DataTemplate? DocumentTemplate
    {
        get => (DataTemplate?)GetValue(DocumentTemplateProperty);
        set => SetValue(DocumentTemplateProperty, value);
    }

    /// <summary>Chooses the template that shows an item of <see cref="DocumentsSource"/>.</summary>
    [Category("Documents")]
    [Description("Chooses the template that shows an item of DocumentsSource.")]
    public DataTemplateSelector? DocumentTemplateSelector
    {
        get => (DataTemplateSelector?)GetValue(DocumentTemplateSelectorProperty);
        set => SetValue(DocumentTemplateSelectorProperty, value);
    }

    /// <summary>The style of the panes of <see cref="DocumentsSource"/>: it binds their properties to the item, <see cref="DockPane.LayoutName"/> for example.</summary>
    [Category("Documents")]
    [Description("The style of the panes made for the items of DocumentsSource.")]
    public Style? DocumentStyle
    {
        get => (Style?)GetValue(DocumentStyleProperty);
        set => SetValue(DocumentStyleProperty, value);
    }

    /// <summary>The property of an item of <see cref="DocumentsSource"/> that is the title of its document.</summary>
    [Category("Documents")]
    [Description("The property of an item of DocumentsSource that is the title of its document.")]
    public string? DocumentTextPath
    {
        get => (string?)GetValue(DocumentTextPathProperty);
        set => SetValue(DocumentTextPathProperty, value);
    }

    /// <summary>The item of <see cref="DocumentsSource"/> of the active document. Setting it shows the document.</summary>
    [Category("Documents")]
    [Description("The item of DocumentsSource of the active document.")]
    [Bindable(true)]
    public object? ActiveDocumentItem
    {
        get => GetValue(ActiveDocumentItemProperty);
        set => SetValue(ActiveDocumentItemProperty, value);
    }

    /// <summary>The pane of an item of <see cref="DocumentsSource"/>, or null.</summary>
    public DockPane? PaneOfItem(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _itemPanes.GetValueOrDefault(item);
    }

    private void OnDocumentsSourceChanged(IEnumerable? old, IEnumerable? source)
    {
        if (old is INotifyCollectionChanged oldChanges)
        {
            CollectionChangedEventManager.RemoveHandler(oldChanges, OnItemsChanged);
        }

        if (source is INotifyCollectionChanged changes)
        {
            CollectionChangedEventManager.AddHandler(changes, OnItemsChanged);
        }

        SyncItems();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Move)
        {
            SyncItems(e.Action == NotifyCollectionChangedAction.Add ? e.NewItems : null);
        }
    }

    /// <summary>Makes the documents match the collection; <paramref name="added"/>: these came, and nothing else changed.</summary>
    private void SyncItems(IList? added = null)
    {
        BeginUpdate();
        _syncingItems = true;
        try
        {
            object[] items = [.. (added ?? DocumentsSource ?? Array.Empty<object>()).Cast<object?>().OfType<object>()];
            if (added is null && _itemPanes.Count > 0)
            {
                HashSet<object> now = new(items, _itemPanes.Comparer);
                foreach ((object item, DockPane pane) in _itemPanes.ToArray())
                {
                    if (!now.Contains(item))
                    {
                        _itemPanes.Remove(item);
                        Panes.Remove(pane);
                        Unprepare(pane);
                    }
                }
            }

            foreach (object item in items)
            {
                if (!_itemPanes.ContainsKey(item))
                {
                    DockPane pane = item as DockPane ?? new DockPane { Kind = DockPaneKind.Document };
                    pane.Item = item;
                    Prepare(pane);
                    _itemPanes.Add(item, pane);
                    if (pane.Workspace != this)
                    {
                        Panes.Add(pane);
                    }
                }
            }
        }
        finally
        {
            _syncingItems = false;
            EndUpdate();
        }

        // The item may have been chosen before it came.
        if (ReadLocalValue(ActiveDocumentItemProperty) != DependencyProperty.UnsetValue && ActiveDocumentItem is { } wanted && PaneOfItem(wanted) is { } chosen && chosen != ActiveDocument)
        {
            Activate(chosen);
        }

        NoteActiveDocument();
    }

    private void PrepareDocuments()
    {
        foreach (DockPane pane in _itemPanes.Values)
        {
            Prepare(pane);
        }
    }

    private void Prepare(DockPane pane)
    {
        if (pane.Item is not { } item || item == pane)
        {
            return;
        }

        // First, so that the bindings of the style have their value before the pane gets its place.
        pane.DataContext = item;
        pane.Content = item;
        pane.ContentTemplate = DocumentTemplate;
        pane.ContentTemplateSelector = DocumentTemplateSelector;
        if (DocumentStyle is { } style)
        {
            pane.Style = style;
        }
        else
        {
            pane.ClearValue(StyleProperty);
        }

        if (DocumentTextPath is { Length: > 0 } path)
        {
            pane.SetBinding(DockPane.TextProperty, new Binding(path) { Source = item, Mode = BindingMode.OneWay });
        }
        else if (DocumentStyle is null)
        {
            pane.Text = item.ToString() ?? string.Empty;
        }
        else
        {
            pane.ClearValue(DockPane.TextProperty);
        }
    }

    private static void Unprepare(DockPane pane)
    {
        if (pane.Item != pane)
        {
            // The item can live on in the application: nothing of the pane stays bound to it.
            BindingOperations.ClearBinding(pane, DockPane.TextProperty);
            pane.Content = null;
            pane.ClearValue(DataContextProperty);
        }

        pane.Item = null;
    }

    /// <summary>A pane was closed or taken out: its item goes out of the collection.</summary>
    private void OnItemPaneRemoved(DockPane pane)
    {
        if (_syncingItems || pane.Item is not { } item || !_itemPanes.Remove(item))
        {
            return;
        }

        Unprepare(pane);
        switch (DocumentsSource)
        {
            case IEditableCollectionView { CanRemove: true } view:
                view.Remove(item);
                break;
            case IList { IsReadOnly: false, IsFixedSize: false } list:
                list.Remove(item);
                break;
        }
    }

    /// <summary>Tells the application which document is the active one now.</summary>
    private void NoteActiveDocument()
    {
        if (_syncingItems || _notingItem || DocumentsSource is null)
        {
            return;
        }

        _notingItem = true;
        try
        {
            object? item = ActiveDocument?.Item;
            if (!Equals(item, ActiveDocumentItem))
            {
                SetCurrentValue(ActiveDocumentItemProperty, item);
            }
        }
        finally
        {
            _notingItem = false;
        }
    }

    private void OnActiveDocumentItemSet(object? item)
    {
        if (!_notingItem && item is not null && PaneOfItem(item) is { } pane && pane != ActiveDocument)
        {
            Activate(pane);
        }
    }

    /// <summary>Items are told apart as objects; text and values by what they are.</summary>
    private sealed class ItemComparer : IEqualityComparer<object>
    {
        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y) || (x is string or ValueType && x.Equals(y));

        public int GetHashCode([DisallowNull] object obj) => obj is string or ValueType ? obj.GetHashCode() : Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
