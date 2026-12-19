// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace System.Windows.Controls.Modern;

/// <summary>Why the text of an <see cref="AutoSuggestBox"/> changed (the WinUI name, with its "Suggestion").</summary>
public enum AutoSuggestionBoxTextChangeReason
{
    /// <summary>The user typed or edited the text.</summary>
    UserInput,

    /// <summary>The application set <see cref="AutoSuggestBox.Text"/> (or the typed text was restored).</summary>
    ProgrammaticChange,

    /// <summary>A suggestion was chosen (with <see cref="AutoSuggestBox.UpdateTextOnSelect"/>).</summary>
    SuggestionChosen,
}

/// <summary>The data of <see cref="AutoSuggestBox.TextChanged"/>.</summary>
public sealed class AutoSuggestBoxTextChangedEventArgs : EventArgs
{
    private readonly AutoSuggestBox _owner;
    private readonly string _text;

    /// <summary>Initializes a new instance of the <see cref="AutoSuggestBoxTextChangedEventArgs"/> class.</summary>
    public AutoSuggestBoxTextChangedEventArgs()
    {
    }

    internal AutoSuggestBoxTextChangedEventArgs(AutoSuggestBox owner, string text, AutoSuggestionBoxTextChangeReason reason)
    {
        _owner = owner;
        _text = text;
        Reason = reason;
    }

    /// <summary>Gets or sets why the text changed.</summary>
    public AutoSuggestionBoxTextChangeReason Reason { get; set; }

    /// <summary>Whether the text is still the one this event was raised for (no later change).</summary>
    public bool CheckCurrent() => _owner is null || string.Equals(_owner.Text, _text, StringComparison.Ordinal);
}

/// <summary>The data of <see cref="AutoSuggestBox.SuggestionChosen"/>.</summary>
public sealed class AutoSuggestBoxSuggestionChosenEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the <see cref="AutoSuggestBoxSuggestionChosenEventArgs"/> class.</summary>
    public AutoSuggestBoxSuggestionChosenEventArgs()
    {
    }

    internal AutoSuggestBoxSuggestionChosenEventArgs(object selectedItem) => SelectedItem = selectedItem;

    /// <summary>Gets the chosen suggestion.</summary>
    public object SelectedItem { get; }
}

/// <summary>The data of <see cref="AutoSuggestBox.QuerySubmitted"/>.</summary>
public sealed class AutoSuggestBoxQuerySubmittedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the <see cref="AutoSuggestBoxQuerySubmittedEventArgs"/> class.</summary>
    public AutoSuggestBoxQuerySubmittedEventArgs()
    {
    }

    internal AutoSuggestBoxQuerySubmittedEventArgs(string queryText, object chosenSuggestion)
    {
        QueryText = queryText;
        ChosenSuggestion = chosenSuggestion;
    }

    /// <summary>Gets the text of the query.</summary>
    public string QueryText { get; }

    /// <summary>Gets the suggestion that was chosen (null when the text was submitted as typed).</summary>
    public object ChosenSuggestion { get; }
}

/// <summary>The handler of <see cref="AutoSuggestBox.TextChanged"/> (WinUI's typed sender).</summary>
public delegate void AutoSuggestBoxTextChangedEventHandler(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args);

/// <summary>The handler of <see cref="AutoSuggestBox.SuggestionChosen"/> (WinUI's typed sender).</summary>
public delegate void AutoSuggestBoxSuggestionChosenEventHandler(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args);

/// <summary>The handler of <see cref="AutoSuggestBox.QuerySubmitted"/> (WinUI's typed sender).</summary>
public delegate void AutoSuggestBoxQuerySubmittedEventHandler(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args);

/// <summary>
/// A text box with suggestions in a list below it, WinUI's <c>AutoSuggestBox</c>: the application fills
/// <see cref="ItemsSource"/> from <see cref="TextChanged"/> (when <see cref="AutoSuggestBoxTextChangedEventArgs.Reason"/>
/// is <see cref="AutoSuggestionBoxTextChangeReason.UserInput"/>), the list opens while the box has the focus and there
/// are suggestions, and <see cref="QuerySubmitted"/> reports the query.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:AutoSuggestBox PlaceholderText="Search" QueryIcon="Find" TextChanged="OnTextChanged" QuerySubmitted="OnQuerySubmitted" /&gt;</c>.
/// The events keep WinUI's typed senders (<c>void OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)</c>).
/// </para>
/// <para>
/// Up and Down move through the suggestions (raising <see cref="SuggestionChosen"/> and, with
/// <see cref="UpdateTextOnSelect"/>, showing the suggestion's text); past either end the typed text comes back. Enter
/// submits the text (with the suggestion moved to, if any) and closes the list; Escape closes it and restores the typed
/// text. A click on a suggestion chooses and submits it; a click on the query icon submits the text. The text box is the
/// theme's; the list is the theme's list box in a card. UI Automation: a group with the expand and collapse pattern.
/// </para>
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class AutoSuggestBox : Control, IThemed
{
    /// <summary>The text.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(AutoSuggestBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnTextPropertyChanged, (d, v) => v ?? string.Empty, false, UpdateSourceTrigger.PropertyChanged));

    /// <summary>The text shown while the box is empty.</summary>
    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(AutoSuggestBox),
        new FrameworkPropertyMetadata(null, (d, e) => WpfNt.Windows.Controls.TextInput.SetPlaceholder(((AutoSuggestBox)d)._text, (string)e.NewValue)));

    /// <summary>The header (above the box).</summary>
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(null, (d, e) => ((AutoSuggestBox)d).UpdateParts()));

    /// <summary>The template of the header.</summary>
    public static readonly DependencyProperty HeaderTemplateProperty = DependencyProperty.Register(
        nameof(HeaderTemplate), typeof(DataTemplate), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(null, (d, e) => ((AutoSuggestBox)d)._header.ContentTemplate = (DataTemplate)e.NewValue));

    /// <summary>The suggestions.</summary>
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(object), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(null, (d, e) => ((AutoSuggestBox)d).OnItemsSourceChanged(e.NewValue)));

    /// <summary>The template of a suggestion.</summary>
    public static readonly DependencyProperty ItemTemplateProperty = DependencyProperty.Register(
        nameof(ItemTemplate), typeof(DataTemplate), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(null, (d, e) => ((AutoSuggestBox)d)._list.ItemTemplate = (DataTemplate)e.NewValue));

    /// <summary>The template selector of the suggestions.</summary>
    public static readonly DependencyProperty ItemTemplateSelectorProperty = DependencyProperty.Register(
        nameof(ItemTemplateSelector), typeof(DataTemplateSelector), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(null, (d, e) => ((AutoSuggestBox)d)._list.ItemTemplateSelector = (DataTemplateSelector)e.NewValue));

    /// <summary>The property of a suggestion shown in the list (without <see cref="ItemTemplate"/>).</summary>
    public static readonly DependencyProperty DisplayMemberPathProperty = DependencyProperty.Register(
        nameof(DisplayMemberPath), typeof(string), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(string.Empty, (d, e) => ((AutoSuggestBox)d)._list.DisplayMemberPath = (string)e.NewValue));

    /// <summary>The property of a suggestion that becomes the text when it is chosen (else its text).</summary>
    public static readonly DependencyProperty TextMemberPathProperty = DependencyProperty.Register(
        nameof(TextMemberPath), typeof(string), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(string.Empty));

    /// <summary>Whether the list of suggestions is open.</summary>
    public static readonly DependencyProperty IsSuggestionListOpenProperty = DependencyProperty.Register(
        nameof(IsSuggestionListOpen), typeof(bool), typeof(AutoSuggestBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((AutoSuggestBox)d).OnIsSuggestionListOpenChanged((bool)e.NewValue)));

    /// <summary>The largest height of the list of suggestions.</summary>
    public static readonly DependencyProperty MaxSuggestionListHeightProperty = DependencyProperty.Register(
        nameof(MaxSuggestionListHeight), typeof(double), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(360.0, (d, e) => ((AutoSuggestBox)d).UpdatePopupSize()));

    /// <summary>Whether moving to a suggestion with the keyboard shows its text in the box.</summary>
    public static readonly DependencyProperty UpdateTextOnSelectProperty = DependencyProperty.Register(
        nameof(UpdateTextOnSelect), typeof(bool), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(true));

    /// <summary>
    /// The icon of the query button at the end of the box: a <see cref="Symbol"/> (or its name, <c>QueryIcon="Find"</c>), an
    /// <see cref="IconElement"/>, a <see cref="Geometry"/>, an image; null: no button.
    /// </summary>
    public static readonly DependencyProperty QueryIconProperty = DependencyProperty.Register(
        nameof(QueryIcon), typeof(object), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(null, (d, e) => ((AutoSuggestBox)d).UpdateParts()));

    /// <summary>Whether the suggestion area may grow to the window's height (kept for WinUI; not used).</summary>
    public static readonly DependencyProperty AutoMaximizeSuggestionAreaProperty = DependencyProperty.Register(
        nameof(AutoMaximizeSuggestionArea), typeof(bool), typeof(AutoSuggestBox), new FrameworkPropertyMetadata(true));

    private const double IconRoom = 32;

    private readonly Grid _layout = new();
    private readonly ContentPresenter _header = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _text = new() { VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 64 };
    private readonly QueryButton _query;
    private readonly ListBox _list = new() { Focusable = false, BorderThickness = default, Background = Brushes.Transparent };
    private readonly Border _card = new() { Padding = new Thickness(0, 4, 0, 4) };
    private readonly Popup _popup;
    private string _userText = string.Empty;
    private AutoSuggestionBoxTextChangeReason? _reason;
    private bool _syncing;
    private bool _choosing;
    private Thickness? _paddingApplied;
    private ListBoxItem _pressed;
    private Window _window;
    private Windows.Threading.DispatcherTimer _closeCheck;

    static AutoSuggestBox()
    {
        FocusableProperty.OverrideMetadata(typeof(AutoSuggestBox), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(AutoSuggestBox), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes a new instance of the <see cref="AutoSuggestBox"/> class.</summary>
    public AutoSuggestBox()
    {
        _query = new QueryButton(this);
        _query.Click += (s, e) => Submit(null);
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_text, 1);
        Grid.SetRow(_query, 1);
        _query.HorizontalAlignment = HorizontalAlignment.Right;
        _query.VerticalAlignment = VerticalAlignment.Center;
        _query.Margin = new Thickness(0, 0, 4, 0);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _card.Child = _list;
        _popup = new Popup
        {
            StaysOpen = true,
            AllowsTransparency = true,
            Placement = PlacementMode.Bottom,
            PlacementTarget = _text,
            HorizontalOffset = -8,
            VerticalOffset = -4,
            Focusable = false,
            Child = new Border { Padding = new Thickness(8), Child = _card },
        };
        Grid.SetRow(_popup, 1);
        _layout.Children.Add(_header);
        _layout.Children.Add(_text);
        _layout.Children.Add(_query);
        _layout.Children.Add(_popup);

        _text.TextChanged += (s, e) =>
        {
            if (!_syncing)
            {
                SetText(_text.Text, AutoSuggestionBoxTextChangeReason.UserInput);
            }
        };
        _text.SizeChanged += (s, e) => UpdatePopupSize();
        ((INotifyCollectionChanged)_list.Items).CollectionChanged += (s, e) => OnItemsChanged();
        _list.PreviewMouseLeftButtonDown += OnListMouseDown;
        _list.PreviewMouseLeftButtonUp += OnListMouseUp;
        AutomationProperties.SetName(_list, "Suggestions");
        AddVisualChild(_layout);
        AddLogicalChild(_layout);
        NavigationTheme.Watch(this);
        Loaded += (s, e) =>
        {
            Attach(Window.GetWindow(this));
            UpdateParts();
        };
        Unloaded += (s, e) =>
        {
            Attach(null);
            SetCurrentValue(IsSuggestionListOpenProperty, false);
        };
        UpdateParts();
    }

    /// <summary>Raised after <see cref="Text"/> changed (typed, set by the application, or by a chosen suggestion).</summary>
    public event AutoSuggestBoxTextChangedEventHandler TextChanged;

    /// <summary>Raised when the user moves to or clicks a suggestion.</summary>
    public event AutoSuggestBoxSuggestionChosenEventHandler SuggestionChosen;

    /// <summary>Raised on Enter, a click on a suggestion or on the query icon.</summary>
    public event AutoSuggestBoxQuerySubmittedEventHandler QuerySubmitted;

    /// <summary>Gets or sets the text.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets the text shown while the box is empty.</summary>
    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    /// <summary>Gets or sets the header.</summary>
    public object Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Gets or sets the template of the header.</summary>
    public DataTemplate HeaderTemplate
    {
        get => (DataTemplate)GetValue(HeaderTemplateProperty);
        set => SetValue(HeaderTemplateProperty, value);
    }

    /// <summary>Gets or sets the suggestions (an enumerable).</summary>
    public object ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Gets the suggestions in the list (the items of <see cref="ItemsSource"/>, or added here without one).</summary>
    public ItemCollection Items => _list.Items;

    /// <summary>Gets or sets the template of a suggestion.</summary>
    public DataTemplate ItemTemplate
    {
        get => (DataTemplate)GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <summary>Gets or sets the template selector of the suggestions.</summary>
    public DataTemplateSelector ItemTemplateSelector
    {
        get => (DataTemplateSelector)GetValue(ItemTemplateSelectorProperty);
        set => SetValue(ItemTemplateSelectorProperty, value);
    }

    /// <summary>Gets or sets the property of a suggestion shown in the list.</summary>
    public string DisplayMemberPath
    {
        get => (string)GetValue(DisplayMemberPathProperty);
        set => SetValue(DisplayMemberPathProperty, value);
    }

    /// <summary>Gets or sets the property of a suggestion that becomes the text when it is chosen.</summary>
    public string TextMemberPath
    {
        get => (string)GetValue(TextMemberPathProperty);
        set => SetValue(TextMemberPathProperty, value);
    }

    /// <summary>Gets or sets whether the list of suggestions is open.</summary>
    public bool IsSuggestionListOpen
    {
        get => (bool)GetValue(IsSuggestionListOpenProperty);
        set => SetValue(IsSuggestionListOpenProperty, value);
    }

    /// <summary>Gets or sets the largest height of the list of suggestions.</summary>
    public double MaxSuggestionListHeight
    {
        get => (double)GetValue(MaxSuggestionListHeightProperty);
        set => SetValue(MaxSuggestionListHeightProperty, value);
    }

    /// <summary>Gets or sets whether moving to a suggestion with the keyboard shows its text in the box.</summary>
    public bool UpdateTextOnSelect
    {
        get => (bool)GetValue(UpdateTextOnSelectProperty);
        set => SetValue(UpdateTextOnSelectProperty, value);
    }

    /// <summary>Gets or sets the icon of the query button (null: none).</summary>
    public object QueryIcon
    {
        get => GetValue(QueryIconProperty);
        set => SetValue(QueryIconProperty, value);
    }

    /// <summary>Gets or sets whether the suggestion area may grow (kept for WinUI; not used).</summary>
    public bool AutoMaximizeSuggestionArea
    {
        get => (bool)GetValue(AutoMaximizeSuggestionAreaProperty);
        set => SetValue(AutoMaximizeSuggestionAreaProperty, value);
    }

    /// <summary>Gets the text box.</summary>
    public TextBox TextBox => _text;

    /// <summary>Gets the list of suggestions (in the popup).</summary>
    internal ListBox SuggestionList => _list;

    /// <summary>Gets the query button (shown when <see cref="QueryIcon"/> is set).</summary>
    internal ButtonBase QueryButtonElement => _query;

    /// <summary>Gets the popup of the list.</summary>
    internal Popup SuggestionPopup => _popup;

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _layout }.GetEnumerator();

    /// <summary>The text a suggestion puts into the box: its <see cref="TextMemberPath"/> property, else its text.</summary>
    public string TextOf(object item)
    {
        if (item is null)
        {
            return string.Empty;
        }

        string path = !string.IsNullOrEmpty(TextMemberPath) ? TextMemberPath : DisplayMemberPath;
        object value = item;
        if (!string.IsNullOrEmpty(path))
        {
            foreach (string part in path.Split('.'))
            {
                if (value is null)
                {
                    break;
                }

                value = TypeDescriptor.GetProperties(value)[part]?.GetValue(value);
            }
        }

        return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
    }

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _layout : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        _layout.Measure(constraint);
        return _layout.DesiredSize;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _layout.Arrange(new Rect(arrangeBounds));
        return arrangeBounds;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new AutoSuggestBoxAutomationPeer(this);

    void IThemed.OnThemeChanged() => Dispatcher.BeginInvoke(new Action(UpdateParts), Windows.Threading.DispatcherPriority.Loaded);

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty || e.Property == IsEnabledProperty)
        {
            UpdateParts();
        }
    }

    /// <inheritdoc />
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus == this)
        {
            _text.Focus();
        }
    }

    /// <inheritdoc />
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if (!(bool)e.NewValue)
        {
            CloseUnlessClicked();
        }
    }

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
            case Key.Up:
                if (_list.Items.Count == 0)
                {
                    return;
                }

                if (!IsSuggestionListOpen)
                {
                    SetCurrentValue(IsSuggestionListOpenProperty, true);
                }
                else
                {
                    Move(e.Key == Key.Down ? 1 : -1);
                }

                break;
            case Key.Enter:
                Submit(IsSuggestionListOpen ? _list.SelectedItem : null);
                break;
            case Key.Escape:
                if (!IsSuggestionListOpen)
                {
                    return;
                }

                if (_list.SelectedIndex >= 0 && !string.Equals(Text, _userText, StringComparison.Ordinal))
                {
                    SetText(_userText, AutoSuggestionBoxTextChangeReason.ProgrammaticChange);
                }

                SetCurrentValue(IsSuggestionListOpenProperty, false);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((AutoSuggestBox)d).OnTextChanged((string)e.NewValue);

    private void OnTextChanged(string text)
    {
        AutoSuggestionBoxTextChangeReason reason = _reason ?? AutoSuggestionBoxTextChangeReason.ProgrammaticChange;
        if (!string.Equals(_text.Text, text, StringComparison.Ordinal))
        {
            _syncing = true;
            try
            {
                _text.Text = text;
                _text.CaretIndex = text.Length;
            }
            finally
            {
                _syncing = false;
            }
        }

        // The typed text (restored past the ends of the list and on Escape): not a suggestion's text, nor the text a
        // SuggestionChosen handler sets (WinUI applications often set Text there).
        if (reason != AutoSuggestionBoxTextChangeReason.SuggestionChosen && !_choosing)
        {
            _userText = text;
        }

        if (reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            _list.SelectedIndex = -1;
        }

        if (UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.InvalidatePeer();
        }

        TextChanged?.Invoke(this, new AutoSuggestBoxTextChangedEventArgs(this, text, reason));
        if (reason == AutoSuggestionBoxTextChangeReason.UserInput && _list.Items.Count > 0 && IsKeyboardFocusWithin)
        {
            SetCurrentValue(IsSuggestionListOpenProperty, true);
        }
    }

    private void SetText(string text, AutoSuggestionBoxTextChangeReason reason)
    {
        AutoSuggestionBoxTextChangeReason? before = _reason;
        _reason = reason;
        try
        {
            SetCurrentValue(TextProperty, text);
        }
        finally
        {
            _reason = before;
        }
    }

    // Up and Down: the next or previous suggestion; past either end, the typed text.
    private void Move(int delta)
    {
        int count = _list.Items.Count;
        int index = _list.SelectedIndex + delta;
        if (index >= count)
        {
            index = -1;
        }
        else if (index < -1)
        {
            index = count - 1;
        }

        _list.SelectedIndex = index;
        if (index < 0)
        {
            SetText(_userText, AutoSuggestionBoxTextChangeReason.ProgrammaticChange);
            return;
        }

        object item = _list.Items[index];
        _list.ScrollIntoView(item);
        _choosing = true;
        try
        {
            SuggestionChosen?.Invoke(this, new AutoSuggestBoxSuggestionChosenEventArgs(item));
            if (UpdateTextOnSelect)
            {
                SetText(TextOf(item), AutoSuggestionBoxTextChangeReason.SuggestionChosen);
            }
        }
        finally
        {
            _choosing = false;
        }
    }

    private void Submit(object chosen)
    {
        SetCurrentValue(IsSuggestionListOpenProperty, false);
        QuerySubmitted?.Invoke(this, new AutoSuggestBoxQuerySubmittedEventArgs(Text, chosen));
    }

    private void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        // The focus stays in the text box: the list neither selects nor takes the focus on a press.
        _pressed = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (_pressed is not null)
        {
            e.Handled = true;
        }
    }

    private void OnListMouseUp(object sender, MouseButtonEventArgs e)
    {
        ListBoxItem pressed = _pressed;
        _pressed = null;
        if (pressed is null || ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) != pressed)
        {
            return;
        }

        e.Handled = true;
        object item = _list.ItemContainerGenerator.ItemFromContainer(pressed);
        if (item == DependencyProperty.UnsetValue)
        {
            return;
        }

        _choosing = true;
        try
        {
            SuggestionChosen?.Invoke(this, new AutoSuggestBoxSuggestionChosenEventArgs(item));
            SetText(TextOf(item), AutoSuggestionBoxTextChangeReason.SuggestionChosen);
        }
        finally
        {
            _choosing = false;
        }

        _userText = Text;
        Submit(item);
        if (!_text.IsKeyboardFocused)
        {
            _text.Focus();
        }
    }

    private void OnItemsSourceChanged(object source)
    {
        if (source is null)
        {
            _list.ClearValue(ItemsControl.ItemsSourceProperty);
        }
        else
        {
            _list.ItemsSource = source as IEnumerable ?? new[] { source };
        }
    }

    private void OnItemsChanged()
    {
        _list.SelectedIndex = -1;
        if (_list.Items.Count == 0)
        {
            _popup.IsOpen = false;
            SetCurrentValue(IsSuggestionListOpenProperty, false);
        }
        else if (IsKeyboardFocusWithin && IsEnabled)
        {
            SetCurrentValue(IsSuggestionListOpenProperty, true);
            _popup.IsOpen = true;
        }
    }

    private void OnIsSuggestionListOpenChanged(bool open)
    {
        if (!open)
        {
            _list.SelectedIndex = -1;
        }

        if (open)
        {
            UpdateLook();
            UpdatePopupSize();
        }

        _popup.IsOpen = open && _list.Items.Count > 0 && IsLoaded;
        AutomationPeer peer = UIElementAutomationPeer.FromElement(this);
        peer?.RaisePropertyChangedEvent(
            ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
            open ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded,
            open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
    }

    // The list closes when the window is left, moved or clicked outside the box.
    private void Attach(Window window)
    {
        if (_window == window)
        {
            return;
        }

        if (_window is not null)
        {
            _window.Deactivated -= OnWindowDeactivated;
            _window.LocationChanged -= OnWindowLeft;
            _window.PreviewMouseDown -= OnWindowMouseDown;
        }

        _window = window;
        if (window is not null)
        {
            window.Deactivated += OnWindowDeactivated;
            window.LocationChanged += OnWindowLeft;
            window.PreviewMouseDown += OnWindowMouseDown;
        }
    }

    private void OnWindowLeft(object sender, EventArgs e) => SetCurrentValue(IsSuggestionListOpenProperty, false);

    private void OnWindowDeactivated(object sender, EventArgs e) => CloseUnlessClicked();

    // The focus or the window is left: the list closes, unless the pointer is on it (a click on a suggestion: on desktop
    // backends the popup's window may take the activation or the focus before the press arrives). Then it is checked
    // again a moment later, when the click has chosen a suggestion (and closed the list) or not.
    private void CloseUnlessClicked()
    {
        if (!_popup.IsOpen || !_card.IsMouseOver)
        {
            SetCurrentValue(IsSuggestionListOpenProperty, false);
            return;
        }

        _closeCheck ??= new Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(300), Windows.Threading.DispatcherPriority.Input, (s, e) =>
        {
            _closeCheck.Stop();
            if (_pressed is null && !(IsKeyboardFocusWithin && (_window is null || _window.IsActive)))
            {
                SetCurrentValue(IsSuggestionListOpenProperty, false);
            }
        }, Dispatcher);
        _closeCheck.Stop();
        _closeCheck.Start();
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        // A press outside the box and its list (which some backends show inside the window) closes the list.
        if (IsSuggestionListOpen && !(e.OriginalSource is Visual source && (IsAncestorOf(source) || _card.IsAncestorOf(source))))
        {
            SetCurrentValue(IsSuggestionListOpenProperty, false);
        }
    }

    private void UpdatePopupSize()
    {
        _card.Width = Math.Max(_text.ActualWidth, 64);
        _list.MaxHeight = Math.Max(48, MaxSuggestionListHeight);
    }

    private void UpdateLook()
    {
        NavigationLook look = NavigationTheme.Look(this);
        _card.Background = NavigationTheme.Brush(this, "AutoSuggestBox.ListBackground", "#FFFFFF", "#2A2F3A");
        _card.BorderBrush = NavigationTheme.Brush(this, "AutoSuggestBox.ListBorder", "#E5E7EB", "#3A404C");
        _card.BorderThickness = look == NavigationLook.Material ? default : new Thickness(1);
        _card.CornerRadius = new CornerRadius(look switch { NavigationLook.Material => 4, NavigationLook.Ios => 10, _ => 8 });
        _card.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.18, Direction = 270 };
        _list.Foreground = NavigationTheme.Brush(this, "AutoSuggestBox.ListText", "#1F2937", "#E5E7EB");
        _card.SetValue(TextElement.ForegroundProperty, _list.Foreground);
        ModernTheme.SetIsDark(_card, ModernTheme.UsesDark(this));
    }

    private void UpdateParts()
    {
        _header.Content = Header;
        _header.Visibility = Header is null ? Visibility.Collapsed : Visibility.Visible;
        _header.SetValue(TextElement.ForegroundProperty, NavigationTheme.Brush(this, "AutoSuggestBox.Header", "#1F2937", "#E5E7EB"));

        object icon = QueryIcon is string name && Enum.TryParse(name, true, out Symbol symbol) ? symbol : QueryIcon;
        _query.Icon = NavigationTheme.CreateIcon(icon, 16, NavigationTheme.Brush(this, "AutoSuggestBox.Icon", "#4B5563", "#D1D5DB"));
        _query.Visibility = _query.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        _query.InvalidateVisual();

        // Room for the query button at the end of the text: the theme's padding and more.
        Thickness padding = _text.Padding;
        if (_paddingApplied is { } applied && padding == applied)
        {
            padding.Right -= IconRoom;
        }

        if (_query.Icon is not null)
        {
            padding.Right += IconRoom;
            _paddingApplied = padding;
            _text.SetCurrentValue(Control.PaddingProperty, padding);
        }
        else if (_paddingApplied is not null)
        {
            _paddingApplied = null;
            _text.SetCurrentValue(Control.PaddingProperty, padding);
        }

        if (IsSuggestionListOpen)
        {
            UpdateLook();
        }
    }

    /// <summary>The query button at the end of the box: an icon drawn over a hover background.</summary>
    private sealed class QueryButton : ButtonBase, IThemed
    {
        private readonly AutoSuggestBox _owner;
        private FrameworkElement _icon;

        static QueryButton()
        {
            FocusableProperty.OverrideMetadata(typeof(QueryButton), new FrameworkPropertyMetadata(false));
            OverridesDefaultStyleProperty.OverrideMetadata(typeof(QueryButton), new FrameworkPropertyMetadata(true));
        }

        public QueryButton(AutoSuggestBox owner)
        {
            _owner = owner;
            Style = new Style(typeof(QueryButton)); // no implicit or theme style: drawn by OnRender
            Template = null;
            Cursor = Cursors.Arrow;
            Width = 28;
            Height = 28;
            AutomationProperties.SetName(this, "Search");
            NavigationTheme.Watch(this);
        }

        public FrameworkElement Icon
        {
            get => _icon;
            set
            {
                if (_icon == value)
                {
                    return;
                }

                if (_icon is not null)
                {
                    RemoveVisualChild(_icon);
                }

                _icon = value;
                if (value is not null)
                {
                    if (VisualTreeHelper.GetParent(value) is null)
                    {
                        AddVisualChild(value);
                    }
                    else
                    {
                        _icon = null;
                    }
                }

                InvalidateMeasure();
            }
        }

        protected override int VisualChildrenCount => _icon is null ? 0 : 1;

        void IThemed.OnThemeChanged() => InvalidateVisual();

        protected override Visual GetVisualChild(int index) => index == 0 && _icon is not null ? _icon : throw new ArgumentOutOfRangeException(nameof(index));

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsEnabledProperty)
            {
                InvalidateVisual();
            }
        }

        protected override Size MeasureOverride(Size constraint)
        {
            _icon?.Measure(new Size(16, 16));
            return new Size(28, 28);
        }

        protected override Size ArrangeOverride(Size arrangeBounds)
        {
            _icon?.Arrange(new Rect((arrangeBounds.Width - 16) / 2, (arrangeBounds.Height - 16) / 2, 16, 16));
            return arrangeBounds;
        }

        protected override void OnRender(DrawingContext dc)
        {
            Brush back = !IsEnabled ? Brushes.Transparent
                : IsPressed ? NavigationTheme.Brush(_owner, "AutoSuggestBox.ButtonPressed", "#E5E7EB", "#4B5563")
                : IsMouseOver ? NavigationTheme.Brush(_owner, "AutoSuggestBox.ButtonHover", "#F3F4F6", "#374151")
                : Brushes.Transparent;
            dc.DrawRoundedRectangle(back, null, new Rect(RenderSize), 4, 4);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new ButtonBaseAutomationPeer(this);
    }

    private sealed class ButtonBaseAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public ButtonBaseAutomationPeer(ButtonBase owner)
            : base(owner)
        {
        }

        public void Invoke()
        {
            var button = (ButtonBase)Owner;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        }

        public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => "QueryButton";
    }

    private sealed class AutoSuggestBoxAutomationPeer : ModernAutomationPeer, IExpandCollapseProvider, IValueProvider
    {
        private readonly AutoSuggestBox _owner;

        public AutoSuggestBoxAutomationPeer(AutoSuggestBox owner)
            : base(owner, AutomationControlType.Group)
        {
            _owner = owner;
        }

        public ExpandCollapseState ExpandCollapseState => _owner.IsSuggestionListOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public string Value => _owner.Text;

        public bool IsReadOnly => !_owner.IsEnabled;

        internal override string DefaultName => _owner.Header as string ?? _owner.PlaceholderText;

        public void Expand() => _owner.SetCurrentValue(IsSuggestionListOpenProperty, true);

        public void Collapse() => _owner.SetCurrentValue(IsSuggestionListOpenProperty, false);

        public void SetValue(string value)
        {
            if (!_owner.IsEnabled)
            {
                throw new ElementNotEnabledException();
            }

            _owner.SetText(value ?? string.Empty, AutoSuggestionBoxTextChangeReason.ProgrammaticChange);
        }

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.ExpandCollapse => this,
            PatternInterface.Value => this,
            _ => null,
        };
    }
}
