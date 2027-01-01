// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls.Suite;

// The list that drops down, and the search in it.
public partial class LookupBox
{
    private LookupDropDown? _dropDown;
    private Dictionary<object, string>? _texts;
    private Dictionary<string, object>? _byText;
    private LookupSearch? _search;
    private DispatcherTimer? _delay;
    private DispatcherTimer? _closeCheck;
    private CancellationTokenSource? _asked;
    private UIElement? _root;
    private Window? _window;
    private bool _searching;
    private bool _applying;
    private bool _selectedOnly;
    private bool _open;
    private bool _keepsTexts;
    private bool _waiting;
    private string? _failure;

    /// <summary>The list in the drop-down.</summary>
    internal LookupGrid List => _grid;

    /// <summary>The drop-down, once it was open.</summary>
    internal LookupDropDown? DropDown => _dropDown;

    /// <summary>Whether the list shows only what is selected.</summary>
    internal bool ShowsSelectedOnly => _selectedOnly;

    /// <summary>What was searched for, null when nothing was.</summary>
    internal LookupSearch? CurrentSearch => _search;

    private void OnIsDropDownOpenChanged()
    {
        if (IsDropDownOpen == _open)
        {
            return;
        }

        if (_open)
        {
            CloseList(settle: true);
        }
        else if (IsLoaded)
        {
            // (before that it opens when it is loaded)
            OpenList();
        }
    }

    private void SetOpen(bool open) => SetCurrentValue(IsDropDownOpenProperty, open);

    private void ToggleList() => SetOpen(!_open);

    private void OpenList()
    {
        if (!IsEnabled || IsReadOnly || !IsVisible || PresentationSource.FromVisual(this) is not { } source)
        {
            SetOpen(false);
            return;
        }

        if (!_box.IsKeyboardFocused)
        {
            _box.Focus();
        }

        _open = true;
        _currentToken = -1;
        OnDropDownOpened(EventArgs.Empty);
        if (!_open)
        {
            return;
        }

        // Items may have changed without telling.
        ForgetTexts();
        _grid.HeadersVisible = Columns.Count > 0 && ColumnHeadersVisible;
        if (_dropDown is null)
        {
            _dropDown = new LookupDropDown(this, _grid);
            AddLogicalChild(_dropDown.Popup);
            AddVisualChild(_dropDown.Popup);
        }

        if (SearchProvider is not null)
        {
            AskProvider(_searching ? _box.Text : string.Empty, wait: false);
        }

        ApplySearch();
        Follow(source.RootVisual as UIElement);
        _dropDown.Open();
        ShowCurrent();
        _button.InvalidateVisual();
        NotifyExpanded(true);
    }

    /// <param name="settle">Whether a text that was only searched for goes.</param>
    private void CloseList(bool settle)
    {
        if (!_open)
        {
            return;
        }

        _open = false;
        _selectedOnly = false;
        Follow(null);
        _dropDown?.Close();
        StopProvider();
        ApplySearch();
        if (settle)
        {
            Revert();
        }

        // (a hundred thousand of them aren't kept for a closed list)
        ForgetTexts();
        SetOpen(false);
        _button.InvalidateVisual();
        NotifyExpanded(false);
        OnDropDownClosed(EventArgs.Empty);
    }

    /// <summary>How many rows there can be, those that are closed too, up to a number.</summary>
    internal int CountItems(int most)
    {
        int rows = _grid.ActualSource.Rows.Count;
        return rows == 0 || rows >= most || !_grid.ActualSource.IsHierarchical ? Math.Min(rows, most) : Math.Max(rows, AllItems().Take(most).Count());
    }

    private void ForgetTexts()
    {
        _texts = null;
        _byText = null;
    }

    // ---- What closes the list from outside ----

    private void Follow(UIElement? root)
    {
        _closeCheck?.Stop();
        if (_root is not null)
        {
            _root.RemoveHandler(Mouse.PreviewMouseDownEvent, (MouseButtonEventHandler)OnRootMouseDown);
            _root.RemoveHandler(Mouse.PreviewMouseWheelEvent, (MouseWheelEventHandler)OnRootMouseWheel);
        }

        if (_window is not null)
        {
            _window.Deactivated -= OnWindowDeactivated;
            _window.LocationChanged -= OnWindowMoved;
            _window.SizeChanged -= OnWindowMoved;
        }

        _root = root;
        _window = root is null ? null : Window.GetWindow(this);
        if (_root is not null)
        {
            _root.AddHandler(Mouse.PreviewMouseDownEvent, (MouseButtonEventHandler)OnRootMouseDown, handledEventsToo: true);
            _root.AddHandler(Mouse.PreviewMouseWheelEvent, (MouseWheelEventHandler)OnRootMouseWheel, handledEventsToo: true);
        }

        if (_window is not null)
        {
            _window.Deactivated += OnWindowDeactivated;
            _window.LocationChanged += OnWindowMoved;
            _window.SizeChanged += OnWindowMoved;
        }
    }

    /// <summary>Whether an element is in the field or its list, wherever that is shown.</summary>
    private bool Has(DependencyObject? element)
    {
        for (DependencyObject? up = element; up is not null; up = (up is Visual ? VisualTreeHelper.GetParent(up) : null) ?? LogicalTreeHelper.GetParent(up))
        {
            if (up == this || (up is ContextMenu { PlacementTarget: { } target } && target == _box))
            {
                return true;
            }
        }

        return false;
    }

    private void OnRootMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!Has(e.OriginalSource as DependencyObject))
        {
            SetOpen(false);
        }
    }

    private void OnRootMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Has(e.OriginalSource as DependencyObject))
        {
            // The page scrolls away below the list.
            SetOpen(false);
        }
    }

    private void OnWindowMoved(object? sender, EventArgs e) => SetOpen(false);

    private void OnWindowDeactivated(object? sender, EventArgs e) => CloseSoon();

    /// <summary>On some desktops the window of the list gets the activation before the click arrives: looked at again a little later.</summary>
    private void CloseSoon()
    {
        if (!_open)
        {
            return;
        }

        if (_closeCheck is null)
        {
            _closeCheck = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
            _closeCheck.Tick += (_, _) =>
            {
                _closeCheck.Stop();
                if (_dropDown?.IsMouseOver != true && !(IsKeyboardFocusWithin && _window is null or { IsActive: true }))
                {
                    SetOpen(false);
                }
            };
        }

        _closeCheck.Stop();
        _closeCheck.Start();
    }

    private void CloseUnlessVisible()
    {
        if (!IsVisible)
        {
            CloseList(settle: true);
        }
    }

    // ---- The search ----

    /// <summary>The user wrote something.</summary>
    private void OnUserText()
    {
        _currentToken = -1;
        _searching = SelectionMode == LookupSelectionMode.Single || _box.Text.Length > 0;
        if (SelectionMode == LookupSelectionMode.Multiple && TakeParts())
        {
            return;
        }

        if (!_open)
        {
            // It asks for the items itself.
            SetOpen(true);
            return;
        }

        if (SearchProvider is not null)
        {
            AskProvider(_box.Text, wait: true);
        }

        ApplySearch();
        ShowCurrent();
    }

    /// <summary>The search is over; what it hid shows again when the list opens.</summary>
    private void StopSearch(bool keepText = false)
    {
        if (keepText)
        {
            // The next letter begins a new search.
            _box.SelectAll();
            return;
        }

        bool asks = _searching && _open && !_leaving && SelectionMode == LookupSelectionMode.Multiple && SearchProvider is not null && _box.Text.Length > 0;
        _searching = false;
        if (SelectionMode == LookupSelectionMode.Multiple)
        {
            Write(string.Empty);
        }

        if (asks)
        {
            AskProvider(string.Empty, wait: false);
        }

        if (_search is not null)
        {
            ApplySearch();
        }
    }

    /// <summary>The field shows what is selected, not what was written.</summary>
    private void Revert()
    {
        if (_searching)
        {
            StopSearch();
            ShowSelection();
        }
    }

    private void ApplySearch()
    {
        LookupSearch? search = _searching && _open && SearchMode != LookupSearchMode.None ? new LookupSearch(_box.Text, SearchMode) : null;
        _search = search is { IsEmpty: false } ? search : null;
        LookupSearch? finds = SearchProvider is null ? _search : null;
        Func<object, bool>? filter = Filter;
        bool selected = _open && _selectedOnly;
        _applying = true;
        try
        {
            _grid.ActualSource.Filter = finds is null && !selected ? filter
                : i => (filter is null || filter(i)) && (!selected || IsSelected(i)) && (finds is null || finds.Matches(FoldedOf(i)));
        }
        finally
        {
            _applying = false;
        }

        SyncEmptyText();
        _grid.Redraw();
        _dropDown?.Refresh();
    }

    private void SyncEmptyText()
        => _grid.EmptyText = _failure ?? SuiteText.Get(_waiting ? "Lookup_Searching" : _search is not null ? "Lookup_NotFound" : "Lookup_Empty");

    /// <summary>What of an item is searched: the columns with texts, or the text in the field.</summary>
    private string FoldedOf(object item)
    {
        _texts ??= new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        if (_texts.TryGetValue(item, out string? folded))
        {
            return folded;
        }

        string text = string.Empty;
        bool any = false;
        foreach (TreeDataGridColumn column in _grid.VisibleColumns)
        {
            TreeDataGridColumnDefinition definition = column.Definition;
            string? part = !definition.IsTextSearchEnabled ? null : definition.TextSearchSelector is { } selector ? selector(item) ?? string.Empty
                : definition.Kind == TreeDataGridColumnKind.Text ? definition.GetItemText(item) : null;
            if (part is not null)
            {
                text = any ? text + LookupSearch.Border + part : part;
                any = true;
            }
        }

        return _texts[item] = LookupSearch.Fold(any ? text : TextOf(item));
    }

    /// <summary>The item whose text is the one that was written.</summary>
    private object? FindByText(string text)
    {
        text = LookupSearch.Fold(text.Trim());
        if (text.Length == 0)
        {
            return null;
        }

        if (_byText is null || !(_open || _keepsTexts))
        {
            // Texts first: a value that is the text of another item is that item.
            _byText = [];
            List<(string, object)> values = [];
            foreach (object item in AllItems())
            {
                _byText.TryAdd(LookupSearch.Fold(TextOf(item)).Trim(), item);
                if (_value?.GetValue(item) is { } value)
                {
                    values.Add((LookupSearch.Fold(Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty), item));
                }
            }

            foreach ((string value, object item) in values)
            {
                _byText.TryAdd(value, item);
            }
        }

        return _byText.GetValueOrDefault(text) is { } found && CanTake(found) ? found : null;
    }

    private bool CanTake(object item) => (Filter?.Invoke(item) ?? true) && IsUsable(item);

    internal bool IsUsable(object item) => IsEnabledSelector?.Invoke(item) ?? true;

    /// <summary>The row that Enter takes: what is selected, or what fits best to the search.</summary>
    private void ShowCurrent()
    {
        if (!_open)
        {
            return;
        }

        IReadOnlyList<TreeDataGridRow> rows = _grid.ActualSource.Rows;
        TreeDataGridRow? found = null;
        if (_search is { } search)
        {
            string written = LookupSearch.Fold(_box.Text.Trim());
            foreach (TreeDataGridRow row in rows)
            {
                if (!_grid.IsRowUsable(row) || (SearchProvider is null && !row.MatchesFilter))
                {
                    // (it can be there only for one below it)
                    continue;
                }

                if (AllowNewItems)
                {
                    // Enter must be able to take what was written.
                    if (LookupSearch.Fold(TextOf(row.Item)) == written)
                    {
                        found = row;
                        break;
                    }

                    continue;
                }

                found ??= row;
                if (search.Begins(LookupSearch.Fold(TextOf(row.Item))))
                {
                    found = row;
                    break;
                }
            }
        }
        else if (_entries.Count > 0 && SelectionMode == LookupSelectionMode.Single && _entries[0].Item is { } item && !(_searching && _box.Text.Length == 0))
        {
            found = _grid.ActualSource.FindRow(item);
        }

        _grid.SetCurrent(found);
    }

    private void MoveInList(Key key)
    {
        _grid.TakeKey(key);
        if (_grid.CurrentItem is { } row)
        {
            Announce(SelectionMode == LookupSelectionMode.Multiple && IsSelected(row.Item) ? SuiteText.Format("Lookup_Checked", TextOf(row.Item)) : TextOf(row.Item));
        }
    }

    // ---- Taking items ----

    /// <summary>The user clicked a row.</summary>
    internal void OnRowClicked(TreeDataGridRow row)
    {
        if (_open && _grid.IsRowUsable(row))
        {
            Take(row.Item);
        }
    }

    private void TakeCurrent()
    {
        if (_grid.CurrentItem is { } row)
        {
            OnRowClicked(row);
        }
        else if (_searching && _box.Text.Length == 0)
        {
            Settle();
            SetOpen(false);
        }
        else
        {
            TakeNew(_box.Text);
        }
    }

    private void Take(object item)
    {
        if (SelectionMode == LookupSelectionMode.Single)
        {
            Change([EntryOf(item)], byUser: true);
            SetOpen(false);
            return;
        }

        object key = KeyOfItem(item);
        if (_keys.Contains(key))
        {
            if (AllowClear || _entries.Count > 1)
            {
                Change([.. _entries.Where(e => !KeyOf(e).Equals(key))], byUser: true);
                Announce(SuiteText.Format("Lookup_Removed", TextOf(item)));
            }
        }
        else if (MaxSelectionCount == 0 || _entries.Count < MaxSelectionCount)
        {
            Change([.. _entries, EntryOf(item)], byUser: true);
            Announce(SuiteText.Format("Lookup_Checked", TextOf(item)));
        }
    }

    private object? MakeItem(string text)
    {
        LookupNewItemEventArgs e = new(text);
        OnNewItemRequested(e);
        _byText = null;
        return e.Item;
    }

    /// <summary>What was written becomes an item, when the application makes one.</summary>
    /// <returns>Whether it did.</returns>
    internal bool TakeNew(string text)
    {
        text = text.Trim();
        if (!AllowNewItems || text.Length == 0)
        {
            return false;
        }

        if ((FindByText(text) ?? MakeItem(text)) is not { } item)
        {
            return false;
        }

        if (!IsSelected(item))
        {
            Take(item);
        }

        if (SelectionMode == LookupSelectionMode.Multiple)
        {
            StopSearch();
        }

        ShowSelection();
        return true;
    }

    /// <summary>Several items written or pasted with something between them.</summary>
    private bool TakeParts()
    {
        string text = _box.Text;
        char[] ends = [.. Separators ?? string.Empty, '\t', '\n', '\r'];
        if (text.LastIndexOfAny(ends) < 0)
        {
            return false;
        }

        List<Entry> entries = [.. _entries];
        HashSet<object> keys = [.. _keys];
        List<string> unknown = [];
        _byText = null;

        // (the texts are read once for all parts)
        _keepsTexts = true;
        try
        {
            foreach (string part in text.Split(ends, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                object? item = FindByText(part) ?? (AllowNewItems ? MakeItem(part) : null);
                if (item is null || (MaxSelectionCount > 0 && keys.Count >= MaxSelectionCount && !keys.Contains(KeyOfItem(item))))
                {
                    unknown.Add(part);
                }
                else if (keys.Add(KeyOfItem(item)))
                {
                    entries.Add(EntryOf(item));
                }
            }
        }
        finally
        {
            _keepsTexts = false;
        }

        // What wasn't found stays, so that the user sees it.
        if (entries.Count > _entries.Count)
        {
            Change(entries, byUser: true);
        }

        _searching = unknown.Count > 0;
        Write(string.Join(' ', unknown));
        _box.Select(_box.Text.Length, 0);
        if (_open && SearchProvider is not null)
        {
            AskProvider(_box.Text, wait: false);
        }

        ApplySearch();
        ShowCurrent();
        return true;
    }

    /// <summary>The user leaves the field, or presses Enter in it: what was written is an item, or it goes.</summary>
    private void Settle()
    {
        if (!_searching || IsReadOnly)
        {
            return;
        }

        string text = _box.Text;
        if (text.AsSpan().Trim().Length == 0)
        {
            StopSearch();
            if (SelectionMode == LookupSelectionMode.Single)
            {
                ClearByUser();
            }
        }
        else if (FindByText(text) is { } item)
        {
            if (!IsSelected(item))
            {
                Take(item);
            }

            StopSearch();
        }
        else if (!TakeNew(text))
        {
            StopSearch();
        }

        ShowSelection();
    }

    // ---- All, and only the selected ones ----

    /// <summary>Whether all (true), some (null) or none (false) of the rows in the list are selected.</summary>
    internal bool? AllState
    {
        get
        {
            bool some = false, all = true, any = false;
            foreach (TreeDataGridRow row in Offered())
            {
                any = true;
                if (_keys.Contains(KeyOfItem(row.Item)))
                {
                    some = true;
                }
                else
                {
                    all = false;
                }

                if (some && !all)
                {
                    break;
                }
            }

            return !any || !some ? false : all ? true : null;
        }
    }

    /// <summary>The rows that the search found and that can be taken.</summary>
    private IEnumerable<TreeDataGridRow> Offered()
        => _grid.ActualSource.Rows.Where(r => (_search is null || SearchProvider is not null || r.MatchesFilter) && _grid.IsRowUsable(r));

    internal int SelectedCount => _entries.Count;

    /// <summary>Takes all that the list shows, or takes them away when all are selected.</summary>
    internal void ToggleAll()
    {
        List<TreeDataGridRow> rows = [.. Offered()];
        if (rows.Count == 0 || SelectionMode == LookupSelectionMode.Single)
        {
            return;
        }

        if (AllState == true)
        {
            HashSet<object> gone = [.. rows.Select(r => KeyOfItem(r.Item))];
            List<Entry> rest = [.. _entries.Where(e => !gone.Contains(KeyOf(e)))];
            if (rest.Count > 0 || AllowClear)
            {
                Change(rest, byUser: true);
            }

            return;
        }

        List<Entry> entries = [.. _entries];
        HashSet<object> keys = [.. _keys];
        foreach (TreeDataGridRow row in rows)
        {
            if (MaxSelectionCount > 0 && keys.Count >= MaxSelectionCount)
            {
                break;
            }

            if (keys.Add(KeyOfItem(row.Item)))
            {
                entries.Add(EntryOf(row.Item));
            }
        }

        if (entries.Count > _entries.Count)
        {
            Change(entries, byUser: true);
        }
    }

    /// <summary>The list shows only what is selected, or all again.</summary>
    internal void ShowSelectedOnly()
    {
        bool show = !(_open && _selectedOnly);
        if (show && _entries.Count == 0)
        {
            return;
        }

        SetOpen(true);
        if (_open)
        {
            _selectedOnly = show;
            ApplySearch();
            ShowCurrent();
        }
    }

    /// <summary>The text for which a new item could be made, null for none.</summary>
    internal string? NewText => AllowNewItems && _searching && _box.Text.Trim() is { Length: > 0 } text && FindByText(text) is null ? text : null;

    // ---- Items from a server ----

    private void AskProvider(string text, bool wait)
    {
        StopProvider();
        _waiting = true;
        _failure = null;
        SyncEmptyText();
        if (wait && SearchDelay > 0)
        {
            if (_delay is null)
            {
                _delay = new DispatcherTimer(DispatcherPriority.Input, Dispatcher);
                _delay.Tick += (_, _) => Ask(_searching ? _box.Text : string.Empty);
            }

            _delay.Interval = TimeSpan.FromMilliseconds(SearchDelay);
            _delay.Start();
        }
        else
        {
            Ask(text);
        }
    }

    private void StopProvider()
    {
        _delay?.Stop();
        _asked?.Cancel();
        _asked = null;
        _waiting = false;
    }

    private async void Ask(string text)
    {
        _delay?.Stop();
        if (SearchProvider is not { } provider)
        {
            _waiting = false;
            return;
        }

        CancellationTokenSource asked = _asked = new CancellationTokenSource();
        IEnumerable? items = null;
        string? failure = null;
        try
        {
            items = await provider(text.Trim(), asked.Token);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // (one that was cancelled isn't looked at any more)
            failure = SuiteText.Format("Lookup_Failed", e.Message);
        }

        if (_asked != asked)
        {
            return;
        }

        _asked = null;
        _waiting = false;
        _failure = failure;
        _applying = true;
        try
        {
            SetItems(items as ICollection ?? items?.Cast<object>().ToList());
            ForgetTexts();
        }
        finally
        {
            _applying = false;
        }

        if (_entries.Exists(e => e.Item is null))
        {
            Refind();
        }

        ApplySearch();
        ShowCurrent();
    }
}
