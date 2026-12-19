// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Collections;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using WpfNt.Platform.Input;

namespace System.Windows.Controls.Modern;

/// <summary>How a <see cref="NavigationShell"/> shows its items.</summary>
public enum NavigationShellDisplayMode
{
    /// <summary>By the shell's width: <see cref="Bottom"/> below <see cref="NavigationShell.CompactModeThresholdWidth"/>, <see cref="LeftCompact"/> below <see cref="NavigationShell.ExpandedModeThresholdWidth"/>, else <see cref="Left"/> (also when the shell is sized to its content, with no width given).</summary>
    Auto,

    /// <summary>A side pane next to the content (it can be collapsed to a compact strip).</summary>
    Left,

    /// <summary>A compact strip of icons; opened, the pane covers the content.</summary>
    LeftCompact,

    /// <summary>No pane until opened with the menu button; opened, it covers the content.</summary>
    LeftMinimal,

    /// <summary>A bottom bar (Material 3's navigation bar, the iOS tab bar).</summary>
    Bottom,
}

/// <summary>When a <see cref="NavigationShell"/> shows its back button.</summary>
public enum NavigationShellBackButtonVisibility
{
    /// <summary>While it can go back (<see cref="NavigationShell.CanGoBack"/>).</summary>
    Auto,

    /// <summary>Always (disabled when it cannot go back).</summary>
    Visible,

    /// <summary>Never.</summary>
    Collapsed,
}

/// <summary>The arguments of <see cref="NavigationShell.SelectionChanged"/>.</summary>
public sealed class NavigationShellSelectionChangedEventArgs : EventArgs
{
    internal NavigationShellSelectionChangedEventArgs(object selectedItem, NavigationShellItem container)
    {
        SelectedItem = selectedItem;
        SelectedContainer = container;
    }

    /// <summary>Gets the selected item (a data item of <see cref="NavigationShell.MenuItemsSource"/>, or the <see cref="NavigationShellItem"/>).</summary>
    public object SelectedItem { get; }

    /// <summary>Gets the selected item's container.</summary>
    public NavigationShellItem SelectedContainer { get; }

    /// <summary>Gets whether the settings item is selected.</summary>
    public bool IsSettingsSelected => SelectedContainer?.IsSettingsItem == true;
}

/// <summary>The arguments of <see cref="NavigationShell.ItemInvoked"/> (a click, a tap, Enter: also on the selected item).</summary>
public sealed class NavigationShellItemInvokedEventArgs : EventArgs
{
    internal NavigationShellItemInvokedEventArgs(object item, NavigationShellItem container)
    {
        InvokedItem = item;
        InvokedContainer = container;
    }

    /// <summary>Gets the invoked item.</summary>
    public object InvokedItem { get; }

    /// <summary>Gets the invoked item's container.</summary>
    public NavigationShellItem InvokedContainer { get; }
}

/// <summary>The arguments of <see cref="NavigationShell.BackRequested"/>: <see cref="Handled"/> stops the shell's own back navigation.</summary>
public sealed class NavigationShellBackRequestedEventArgs : EventArgs
{
    /// <summary>Gets or sets whether the application went back itself.</summary>
    public bool Handled { get; set; }
}

/// <summary>
/// An application's navigation frame: a side pane on wide windows (expanded, compact or minimal), a bottom bar on narrow
/// ones, sections with back histories of their own, a back button, a header, footer and settings items and a
/// floating action button, in the look of the theme in use.
/// </summary>
/// <remarks>
/// <code language="xml"><![CDATA[
/// <m:NavigationShell IsSettingsVisible="True" Header="Inbox">
///   <m:NavigationShellItem Icon="{StaticResource InboxIcon}" Content="Inbox" PageType="{x:Type local:InboxPage}" Badge="4" />
///   <m:NavigationShellItem Icon="{StaticResource PeopleIcon}" Content="People" PageType="{x:Type local:PeoplePage}" />
/// </m:NavigationShell>
/// ]]></code>
/// <para>
/// <see cref="DisplayMode"/> <see cref="NavigationShellDisplayMode.Auto"/> follows the shell's width. Each item with a
/// <see cref="NavigationShellItem.PageType"/> or <see cref="NavigationShellItem.Source"/> has a <see cref="Frame"/> of its
/// own (<see cref="JournalOwnership.OwnsJournal"/>: nested frames otherwise share their parent's journal), kept while
/// other sections are shown. <see cref="GoBack"/> (the back button, <see cref="NavigationCommands.BrowseBack"/>,
/// Android's Back through <see cref="SystemBack"/>) raises <see cref="BackRequested"/>, then goes back in the selected
/// section, then to the previously selected section. Items: <see cref="MenuItems"/> (or <see cref="MenuItemsSource"/>
/// with <see cref="MenuItemTemplate"/> and <see cref="MenuItemContainerStyle"/>), <see cref="FooterItems"/>, and a
/// settings item (<see cref="IsSettingsVisible"/>).
/// </para>
/// </remarks>
[ContentProperty(nameof(MenuItems))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class NavigationShell : Control, IThemed
{
    /// <summary>How the shell shows its items.</summary>
    public static readonly DependencyProperty DisplayModeProperty = DependencyProperty.Register(
        nameof(DisplayMode), typeof(NavigationShellDisplayMode), typeof(NavigationShell), new FrameworkPropertyMetadata(NavigationShellDisplayMode.Auto, (d, e) => ((NavigationShell)d).ApplyMode()));

    private static readonly DependencyPropertyKey ActualDisplayModePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ActualDisplayMode), typeof(NavigationShellDisplayMode), typeof(NavigationShell), new FrameworkPropertyMetadata(NavigationShellDisplayMode.Left));

    /// <summary>The mode in use (<see cref="DisplayMode"/>, resolved by the width for <see cref="NavigationShellDisplayMode.Auto"/>).</summary>
    public static readonly DependencyProperty ActualDisplayModeProperty = ActualDisplayModePropertyKey.DependencyProperty;

    /// <summary>The width below which <see cref="NavigationShellDisplayMode.Auto"/> uses the bottom bar.</summary>
    public static readonly DependencyProperty CompactModeThresholdWidthProperty = DependencyProperty.Register(
        nameof(CompactModeThresholdWidth), typeof(double), typeof(NavigationShell), new FrameworkPropertyMetadata(641.0, (d, e) => ((NavigationShell)d).ApplyMode()));

    /// <summary>The width from which <see cref="NavigationShellDisplayMode.Auto"/> uses the expanded pane.</summary>
    public static readonly DependencyProperty ExpandedModeThresholdWidthProperty = DependencyProperty.Register(
        nameof(ExpandedModeThresholdWidth), typeof(double), typeof(NavigationShell), new FrameworkPropertyMetadata(1008.0, (d, e) => ((NavigationShell)d).ApplyMode()));

    /// <summary>Whether the pane is open.</summary>
    public static readonly DependencyProperty IsPaneOpenProperty = DependencyProperty.Register(
        nameof(IsPaneOpen), typeof(bool), typeof(NavigationShell),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((NavigationShell)d).UpdatePresentation()));

    /// <summary>The open pane's width.</summary>
    public static readonly DependencyProperty OpenPaneLengthProperty = DependencyProperty.Register(
        nameof(OpenPaneLength), typeof(double), typeof(NavigationShell), new FrameworkPropertyMetadata(320.0));

    /// <summary>The content shown when the selected item has no section of its own.</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(
        typeof(NavigationShell), new FrameworkPropertyMetadata(null, (d, e) => ((NavigationShell)d).OnShellChildChanged(e, true)));

    /// <summary>The header above the content (a page title).</summary>
    public static readonly DependencyProperty HeaderProperty = HeaderedContentControl.HeaderProperty.AddOwner(
        typeof(NavigationShell), new FrameworkPropertyMetadata(null, (d, e) => ((NavigationShell)d).OnShellChildChanged(e, false)));

    /// <summary>Content at the top of the pane (an account, a logo).</summary>
    public static readonly DependencyProperty PaneHeaderProperty = DependencyProperty.Register(
        nameof(PaneHeader), typeof(object), typeof(NavigationShell), new FrameworkPropertyMetadata(null, (d, e) => ((NavigationShell)d).OnShellChildChanged(e, false)));

    /// <summary>A floating action button: at the top of the pane, over the content's bottom right corner with the bottom bar.</summary>
    public static readonly DependencyProperty FloatingActionButtonProperty = DependencyProperty.Register(
        nameof(FloatingActionButton), typeof(object), typeof(NavigationShell), new FrameworkPropertyMetadata(null, (d, e) => ((NavigationShell)d).OnShellChildChanged(e, false)));

    /// <summary>Whether the settings item is shown (in the pane's footer).</summary>
    public static readonly DependencyProperty IsSettingsVisibleProperty = DependencyProperty.Register(
        nameof(IsSettingsVisible), typeof(bool), typeof(NavigationShell), new FrameworkPropertyMetadata(false, (d, e) => ((NavigationShell)d).ApplyMode()));

    /// <summary>When the back button is shown.</summary>
    public static readonly DependencyProperty IsBackButtonVisibleProperty = DependencyProperty.Register(
        nameof(IsBackButtonVisible), typeof(NavigationShellBackButtonVisibility), typeof(NavigationShell),
        new FrameworkPropertyMetadata(NavigationShellBackButtonVisibility.Auto, (d, e) => ((NavigationShell)d).UpdateBack()));

    private static readonly DependencyPropertyKey CanGoBackPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(CanGoBack), typeof(bool), typeof(NavigationShell), new FrameworkPropertyMetadata(false));

    /// <summary>Whether <see cref="GoBack"/> has somewhere to go.</summary>
    public static readonly DependencyProperty CanGoBackProperty = CanGoBackPropertyKey.DependencyProperty;

    /// <summary>The selected item (a data item of <see cref="MenuItemsSource"/>, or a <see cref="NavigationShellItem"/>).</summary>
    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem), typeof(object), typeof(NavigationShell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((NavigationShell)d).OnSelectedItemChanged(e.NewValue)));

    private readonly Grid _root = new();
    private readonly SplitView _split = new() { DisplayMode = SplitViewDisplayMode.CompactInline };
    private readonly DockPanel _pane = new() { LastChildFill = true };
    private readonly StackPanel _paneTop = new();
    private readonly ScrollViewer _menuScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly NavigationItemsHost _menu;
    private readonly NavigationItemsHost _footer;
    private readonly NavigationShellItem _settings;
    private readonly StackPanel _paneFooter = new();
    private readonly Grid _content = new();
    private readonly Grid _headerRow = new();
    private readonly ContentPresenter _header = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentPresenter _sectionPresenter = new();
    private readonly ContentPresenter _paneHeader = new();
    private readonly ContentPresenter _fabInPane = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 4, 12, 8) };
    private readonly ContentPresenter _fabOverContent = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16) };
    private readonly Border _bottomBar = new();
    private readonly NavigationIconButton _toggle;
    private readonly NavigationIconButton _back;
    private readonly NavigationIconButton _toggleInHeader;
    private readonly NavigationIconButton _backInHeader;
    private readonly List<NavigationShellItem> _history = new();
    private NavigationShellItem _selected;
    private bool _syncing;
    private bool _goingBack;

    static NavigationShell()
    {
        FocusableProperty.OverrideMetadata(typeof(NavigationShell), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes a new instance of the <see cref="NavigationShell"/> class.</summary>
    public NavigationShell()
    {
        _menu = new NavigationItemsHost(this);
        _footer = new NavigationItemsHost(this);
        _settings = new NavigationShellItem { Content = "Settings", Icon = GearIcon(), IsSettingsItem = true, Shell = this };
        _toggle = new NavigationIconButton(this, MenuIcon(), "Navigation") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 4, 0, 4) };
        _back = new NavigationIconButton(this, BackIcon(), "Back") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 4, 0, 0) };
        _toggleInHeader = new NavigationIconButton(this, MenuIcon(), "Navigation") { Margin = new Thickness(4, 0, 0, 0) };
        _backInHeader = new NavigationIconButton(this, BackIcon(), "Back") { Margin = new Thickness(4, 0, 0, 0) };
        _toggle.Click += (s, e) => IsPaneOpen = !IsPaneOpen;
        _toggleInHeader.Click += (s, e) => IsPaneOpen = !IsPaneOpen;
        _back.Click += (s, e) => GoBack();
        _backInHeader.Click += (s, e) => GoBack();

        // The pane: buttons, header and action button at the top, the footer and settings at the bottom, the items between.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _toggle, _back } };
        _paneTop.Children.Add(buttons);
        _paneTop.Children.Add(_paneHeader);
        _paneTop.Children.Add(_fabInPane);
        DockPanel.SetDock(_paneTop, Dock.Top);
        _paneFooter.Children.Add(_footer);
        _paneFooter.Children.Add(_settings);
        DockPanel.SetDock(_paneFooter, Dock.Bottom);
        _menuScroll.Content = _menu;
        _pane.Children.Add(_paneTop);
        _pane.Children.Add(_paneFooter);
        _pane.Children.Add(_menuScroll);

        // The content: a header row (menu and back buttons in the minimal and bottom modes, the header), the section.
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_backInHeader, 1);
        Grid.SetColumn(_header, 2);
        _header.Margin = new Thickness(16, 8, 16, 8);
        _headerRow.Children.Add(_toggleInHeader);
        _headerRow.Children.Add(_backInHeader);
        _headerRow.Children.Add(_header);
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_sectionPresenter, 1);
        Grid.SetRow(_fabOverContent, 1);
        _content.Children.Add(_headerRow);
        _content.Children.Add(_sectionPresenter);
        _content.Children.Add(_fabOverContent);

        _split.Pane = _pane;
        _split.Content = _content;
        _split.SetBinding(SplitView.IsPaneOpenProperty, new Data.Binding(nameof(IsPaneOpen)) { Source = this, Mode = Data.BindingMode.TwoWay });
        _split.SetBinding(SplitView.OpenPaneLengthProperty, new Data.Binding(nameof(OpenPaneLength)) { Source = this });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_bottomBar, 1);
        _root.Children.Add(_split);
        _root.Children.Add(_bottomBar);
        AddVisualChild(_root);
        AddLogicalChild(_root);

        CommandBindings.Add(new CommandBinding(NavigationCommands.BrowseBack, (s, e) => e.Handled = GoBack(), (s, e) =>
        {
            e.CanExecute = CanGoBack;
            e.Handled = true;
        }));
        SizeChanged += (s, e) =>
        {
            if (e.WidthChanged && DisplayMode == NavigationShellDisplayMode.Auto)
            {
                ApplyMode();
            }
        };
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _menu.ItemContainerGenerator.StatusChanged += (s, e) => SyncSelectionFromItem();
        NavigationTheme.Watch(this);
        ApplyMode();
    }

    /// <summary>Raised when the selected item changes.</summary>
    public event EventHandler<NavigationShellSelectionChangedEventArgs> SelectionChanged;

    /// <summary>Raised when an item is clicked, tapped or activated with the keyboard (also the selected one).</summary>
    public event EventHandler<NavigationShellItemInvokedEventArgs> ItemInvoked;

    /// <summary>Raised before the shell goes back (<see cref="GoBack"/>); set <see cref="NavigationShellBackRequestedEventArgs.Handled"/> to go back yourself.</summary>
    public event EventHandler<NavigationShellBackRequestedEventArgs> BackRequested;

    /// <summary>Gets the menu items (<see cref="NavigationShellItem"/>s, or data items with <see cref="MenuItemTemplate"/>).</summary>
    public ItemCollection MenuItems => _menu.Items;

    /// <summary>Gets or sets the source of the menu items.</summary>
    public IEnumerable MenuItemsSource
    {
        get => _menu.ItemsSource;
        set => _menu.ItemsSource = value;
    }

    /// <summary>Gets or sets the template of data menu items' labels.</summary>
    public DataTemplate MenuItemTemplate
    {
        get => _menu.ItemTemplate;
        set => _menu.ItemTemplate = value;
    }

    /// <summary>Gets or sets the style of the menu items' containers (<see cref="NavigationShellItem"/>: bind their icon, badge, page type).</summary>
    public Style MenuItemContainerStyle
    {
        get => _menu.ItemContainerStyle;
        set => _menu.ItemContainerStyle = value;
    }

    /// <summary>Gets the footer items (above the settings item).</summary>
    public ItemCollection FooterItems => _footer.Items;

    /// <summary>Gets the settings item.</summary>
    public NavigationShellItem SettingsItem => _settings;

    /// <summary>Gets or sets how the shell shows its items.</summary>
    public NavigationShellDisplayMode DisplayMode
    {
        get => (NavigationShellDisplayMode)GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    /// <summary>Gets the mode in use.</summary>
    public NavigationShellDisplayMode ActualDisplayMode => (NavigationShellDisplayMode)GetValue(ActualDisplayModeProperty);

    /// <summary>Gets or sets the width below which <see cref="NavigationShellDisplayMode.Auto"/> uses the bottom bar.</summary>
    public double CompactModeThresholdWidth
    {
        get => (double)GetValue(CompactModeThresholdWidthProperty);
        set => SetValue(CompactModeThresholdWidthProperty, value);
    }

    /// <summary>Gets or sets the width from which <see cref="NavigationShellDisplayMode.Auto"/> uses the expanded pane.</summary>
    public double ExpandedModeThresholdWidth
    {
        get => (double)GetValue(ExpandedModeThresholdWidthProperty);
        set => SetValue(ExpandedModeThresholdWidthProperty, value);
    }

    /// <summary>Gets or sets whether the pane is open.</summary>
    public bool IsPaneOpen
    {
        get => (bool)GetValue(IsPaneOpenProperty);
        set => SetValue(IsPaneOpenProperty, value);
    }

    /// <summary>Gets or sets the open pane's width.</summary>
    public double OpenPaneLength
    {
        get => (double)GetValue(OpenPaneLengthProperty);
        set => SetValue(OpenPaneLengthProperty, value);
    }

    /// <summary>Gets or sets the content shown when the selected item has no section of its own.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>Gets or sets the header above the content.</summary>
    public object Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Gets or sets the content at the top of the pane.</summary>
    public object PaneHeader
    {
        get => GetValue(PaneHeaderProperty);
        set => SetValue(PaneHeaderProperty, value);
    }

    /// <summary>Gets or sets the floating action button.</summary>
    public object FloatingActionButton
    {
        get => GetValue(FloatingActionButtonProperty);
        set => SetValue(FloatingActionButtonProperty, value);
    }

    /// <summary>Gets or sets whether the settings item is shown.</summary>
    public bool IsSettingsVisible
    {
        get => (bool)GetValue(IsSettingsVisibleProperty);
        set => SetValue(IsSettingsVisibleProperty, value);
    }

    /// <summary>Gets or sets when the back button is shown.</summary>
    public NavigationShellBackButtonVisibility IsBackButtonVisible
    {
        get => (NavigationShellBackButtonVisibility)GetValue(IsBackButtonVisibleProperty);
        set => SetValue(IsBackButtonVisibleProperty, value);
    }

    /// <summary>Gets whether <see cref="GoBack"/> has somewhere to go.</summary>
    public bool CanGoBack => (bool)GetValue(CanGoBackProperty);

    /// <summary>Gets or sets the selected item.</summary>
    public object SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>Gets the selected item's container.</summary>
    public NavigationShellItem SelectedContainer => _selected;

    /// <summary>Gets the selected section's frame (null when it has none).</summary>
    public Frame CurrentFrame => _selected?.Frame;

    /// <summary>
    /// Goes back: raises <see cref="BackRequested"/>, then goes back in the selected section's frame, then selects the
    /// previously selected section. Returns whether it went back.
    /// </summary>
    public bool GoBack()
    {
        var args = new NavigationShellBackRequestedEventArgs();
        BackRequested?.Invoke(this, args);
        if (args.Handled)
        {
            return true;
        }

        if (CurrentFrame is { CanGoBack: true } frame)
        {
            frame.GoBack();
            UpdateBack();
            return true;
        }

        while (_history.Count > 0)
        {
            NavigationShellItem previous = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (previous.IsVisible || previous.IsSettingsItem || ItemOf(previous) is not null)
            {
                _goingBack = true;
                try
                {
                    Select(previous);
                }
                finally
                {
                    _goingBack = false;
                }

                return true;
            }
        }

        UpdateBack();
        return false;
    }

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _root : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _root }.GetEnumerator();

    private bool _widthUnbounded;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        // Sized to its content (no width given: a horizontal StackPanel, a ScrollViewer): the automatic mode cannot follow
        // the shell's own width, which then follows the mode (the two would change each other without end).
        bool unbounded = double.IsPositiveInfinity(constraint.Width);
        if (unbounded != _widthUnbounded)
        {
            _widthUnbounded = unbounded;
            if (DisplayMode == NavigationShellDisplayMode.Auto)
            {
                ApplyMode();
            }
        }

        _root.Measure(constraint);
        return _root.DesiredSize;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        _root.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Pane);

    void IThemed.OnThemeChanged() => ApplyMode();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            ApplyMode();
        }
    }

    // ---- Modes -----------------------------------------------------------------------------------------------------

    private NavigationShellDisplayMode ResolveMode()
    {
        if (DisplayMode != NavigationShellDisplayMode.Auto)
        {
            return DisplayMode;
        }

        double width = ActualWidth;
        if (width <= 0 || _widthUnbounded)
        {
            return NavigationShellDisplayMode.Left;
        }

        return width < CompactModeThresholdWidth ? NavigationShellDisplayMode.Bottom
            : width < ExpandedModeThresholdWidth ? NavigationShellDisplayMode.LeftCompact
            : NavigationShellDisplayMode.Left;
    }

    private void ApplyMode()
    {
        NavigationShellDisplayMode mode = ResolveMode();
        bool changed = mode != ActualDisplayMode;
        SetValue(ActualDisplayModePropertyKey, mode);
        NavigationLook look = NavigationTheme.Look(this);
        bool bottom = mode == NavigationShellDisplayMode.Bottom;

        _split.DisplayMode = mode switch
        {
            NavigationShellDisplayMode.Left => SplitViewDisplayMode.CompactInline,
            NavigationShellDisplayMode.LeftCompact => SplitViewDisplayMode.CompactOverlay,
            _ => SplitViewDisplayMode.Overlay,
        };
        _split.CompactPaneLength = look == NavigationLook.Material ? 80 : 48;
        _split.PaneBackground = NavigationTheme.Brush(this, "NavigationShell.Pane", "#F8FAFC", "#171B22");
        if (changed)
        {
            SetCurrentValue(IsPaneOpenProperty, mode == NavigationShellDisplayMode.Left);
        }

        // The items: in the pane, or in the bottom bar (the same host: its containers and selection are kept).
        if (bottom && _menu.Parent != _bottomBar)
        {
            _menuScroll.Content = null;
            _bottomBar.Child = _menu;
        }
        else if (!bottom && _menu.Parent != _menuScroll)
        {
            _bottomBar.Child = null;
            _menuScroll.Content = _menu;
        }

        _menu.ItemsPanel = TabBar.Panel(bottom, Orientation.Vertical);
        _bottomBar.Visibility = bottom ? Visibility.Visible : Visibility.Collapsed;
        _bottomBar.Background = NavigationTheme.Brush(this, "NavigationShell.Bar", "#FFFFFF", "#1E2430");
        _bottomBar.BorderBrush = NavigationTheme.Brush(this, "NavigationShell.Border", "#E5E7EB", "#2A303B");
        _bottomBar.BorderThickness = look == NavigationLook.Material ? default : new Thickness(0, 1, 0, 0);
        _settings.Visibility = IsSettingsVisible && !bottom ? Visibility.Visible : Visibility.Collapsed;
        _footer.Visibility = bottom ? Visibility.Collapsed : Visibility.Visible;

        // The menu button: in the pane (expanded and compact), in the header row (minimal); none with the bottom bar.
        _toggle.Visibility = mode is NavigationShellDisplayMode.Left or NavigationShellDisplayMode.LeftCompact ? Visibility.Visible : Visibility.Collapsed;
        _toggleInHeader.Visibility = mode == NavigationShellDisplayMode.LeftMinimal ? Visibility.Visible : Visibility.Collapsed;
        _header.SetValue(TextElement.FontSizeProperty, look == NavigationLook.Ios ? 17.0 : 20.0);
        _header.SetValue(TextElement.FontWeightProperty, look == NavigationLook.Ios ? FontWeights.SemiBold : FontWeights.Normal);
        _header.SetValue(TextElement.ForegroundProperty, NavigationTheme.Brush(this, "NavigationShell.Title", "#111827", "#F3F4F6"));
        UpdateFab();
        UpdateBack();
        UpdatePresentation();
    }

    // Each item's presentation: expanded rows in an open pane, icons in a closed compact pane, cells in the bottom bar.
    private void UpdatePresentation()
    {
        NavigationShellDisplayMode mode = ActualDisplayMode;
        NavigationItemPresentation presentation = mode == NavigationShellDisplayMode.Bottom ? NavigationItemPresentation.BottomBar
            : IsPaneOpen || mode == NavigationShellDisplayMode.LeftMinimal ? NavigationItemPresentation.PaneExpanded
            : NavigationItemPresentation.PaneCompact;
        foreach (NavigationShellItem item in AllContainers())
        {
            item.SetPresentation(item.IsSettingsItem || _footer.ItemContainerGenerator.IndexFromContainer(item) >= 0
                ? (presentation == NavigationItemPresentation.BottomBar ? NavigationItemPresentation.PaneExpanded : presentation)
                : presentation);
        }

        _menu.Presentation = presentation;
        _footer.Presentation = presentation == NavigationItemPresentation.BottomBar ? NavigationItemPresentation.PaneExpanded : presentation;
        _paneHeader.Visibility = presentation == NavigationItemPresentation.PaneExpanded ? Visibility.Visible : Visibility.Collapsed;
        UpdateFab();
    }

    private void UpdateFab()
    {
        bool bottom = ActualDisplayMode == NavigationShellDisplayMode.Bottom;
        object fab = FloatingActionButton;
        _fabInPane.Content = bottom ? null : fab;
        _fabOverContent.Content = bottom ? fab : null;
        _fabInPane.Visibility = !bottom && fab is not null ? Visibility.Visible : Visibility.Collapsed;
        _fabOverContent.Visibility = bottom && fab is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<NavigationShellItem> AllContainers()
    {
        foreach (NavigationItemsHost host in new[] { _menu, _footer })
        {
            for (int i = 0; i < host.Items.Count; i++)
            {
                if (host.ItemContainerGenerator.ContainerFromIndex(i) is NavigationShellItem item)
                {
                    yield return item;
                }
            }
        }

        yield return _settings;
    }

    // ---- Selection and sections ------------------------------------------------------------------------------------

    internal void OnItemInvoked(NavigationShellItem container)
    {
        ItemInvoked?.Invoke(this, new NavigationShellItemInvokedEventArgs(ItemOf(container) ?? container, container));
        Select(container);
        if (ActualDisplayMode is NavigationShellDisplayMode.LeftCompact or NavigationShellDisplayMode.LeftMinimal)
        {
            IsPaneOpen = false;
        }
    }

    // The data item of a container (the container itself when it is its own item; null for the settings item).
    private object ItemOf(NavigationShellItem container)
    {
        foreach (NavigationItemsHost host in new[] { _menu, _footer })
        {
            object item = host.ItemContainerGenerator.ItemFromContainer(container);
            if (item != DependencyProperty.UnsetValue)
            {
                return item;
            }
        }

        return container.IsSettingsItem ? container : null;
    }

    private void Select(NavigationShellItem container)
    {
        if (container == _selected)
        {
            return;
        }

        if (_selected is not null && !_goingBack)
        {
            _history.Remove(_selected);
            _history.Add(_selected);
        }

        _selected = container;
        _syncing = true;
        try
        {
            foreach (NavigationShellItem item in AllContainers())
            {
                item.IsSelected = item == container;
            }

            _menu.SelectedItem = _menu.ItemContainerGenerator.ItemFromContainer(container) is var m && m != DependencyProperty.UnsetValue ? m : null;
            _footer.SelectedItem = _footer.ItemContainerGenerator.ItemFromContainer(container) is var f && f != DependencyProperty.UnsetValue ? f : null;
            SetCurrentValue(SelectedItemProperty, ItemOf(container));
        }
        finally
        {
            _syncing = false;
        }

        ShowSection();
        SelectionChanged?.Invoke(this, new NavigationShellSelectionChangedEventArgs(SelectedItem, container));
    }

    private void OnSelectedItemChanged(object item)
    {
        if (_syncing)
        {
            return;
        }

        NavigationShellItem container = ContainerOf(item);
        if (container is not null)
        {
            Select(container);
        }
        else if (item is null)
        {
            _selected = null;
            foreach (NavigationShellItem each in AllContainers())
            {
                each.IsSelected = false;
            }

            ShowSection();
        }
    }

    private NavigationShellItem ContainerOf(object item)
    {
        if (item is null)
        {
            return null;
        }

        if (item == _settings)
        {
            return _settings;
        }

        return (_menu.ItemContainerGenerator.ContainerFromItem(item) ?? _footer.ItemContainerGenerator.ContainerFromItem(item)) as NavigationShellItem;
    }

    // The containers exist after the first layout: select the item set before, or the first one.
    private void SyncSelectionFromItem()
    {
        if (_menu.ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated)
        {
            return;
        }

        foreach (NavigationShellItem item in AllContainers())
        {
            item.Shell = this;
        }

        if (_selected is null)
        {
            NavigationShellItem container = SelectedItem is not null ? ContainerOf(SelectedItem)
                : _menu.Items.Count > 0 ? _menu.ItemContainerGenerator.ContainerFromIndex(0) as NavigationShellItem : null;
            if (container is not null)
            {
                Select(container);
            }
        }

        UpdatePresentation();
    }

    private void ShowSection()
    {
        NavigationShellItem section = _selected;
        object shown;
        if (section is null || !section.HasSection)
        {
            shown = Content;
        }
        else if (section.SectionContent is not null)
        {
            shown = section.SectionContent;
        }
        else
        {
            section.Frame ??= CreateFrame(section);
            shown = section.Frame;
        }

        if (!ReferenceEquals(_sectionPresenter.Content, shown))
        {
            _sectionPresenter.Content = shown;
        }

        UpdateBack();
    }

    private Frame CreateFrame(NavigationShellItem section)
    {
        var frame = new Frame { NavigationUIVisibility = NavigationUIVisibility.Hidden, JournalOwnership = JournalOwnership.OwnsJournal, Focusable = false };
        frame.Navigated += (s, e) => UpdateBack();
        if (section.PageType is not null)
        {
            frame.Navigate(Navigator.CreateView(section.PageType));
        }
        else
        {
            frame.Navigate(section.Source);
        }

        return frame;
    }

    private void OnShellChildChanged(DependencyPropertyChangedEventArgs e, bool content)
    {
        if (e.Property == HeaderProperty)
        {
            _header.Content = e.NewValue;
            _header.Visibility = e.NewValue is null ? Visibility.Collapsed : Visibility.Visible;
        }
        else if (e.Property == PaneHeaderProperty)
        {
            _paneHeader.Content = e.NewValue;
        }
        else if (e.Property == FloatingActionButtonProperty)
        {
            UpdateFab();
        }

        if (content)
        {
            ShowSection();
        }

        UpdateHeaderRow();
    }

    // ---- Back --------------------------------------------------------------------------------------------------------

    private void UpdateBack()
    {
        bool can = CurrentFrame is { CanGoBack: true } || _history.Count > 0;
        SetValue(CanGoBackPropertyKey, can);
        bool show = IsBackButtonVisible switch
        {
            NavigationShellBackButtonVisibility.Visible => true,
            NavigationShellBackButtonVisibility.Collapsed => false,
            _ => can,
        };
        bool inPane = ActualDisplayMode is NavigationShellDisplayMode.Left or NavigationShellDisplayMode.LeftCompact;
        _back.Visibility = show && inPane ? Visibility.Visible : Visibility.Collapsed;
        _backInHeader.Visibility = show && !inPane ? Visibility.Visible : Visibility.Collapsed;
        _back.IsEnabled = _backInHeader.IsEnabled = can;
        if (IsLoaded)
        {
            SystemBack.CanGoBack = can;
        }

        CommandManager.InvalidateRequerySuggested();
        UpdateHeaderRow();
    }

    private void UpdateHeaderRow() =>
        _headerRow.Visibility = _header.Content is not null || _toggleInHeader.Visibility == Visibility.Visible || _backInHeader.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SystemBack.Requested += OnSystemBack;
        ApplyMode();
        SyncSelectionFromItem();
        UpdateBack();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SystemBack.Requested -= OnSystemBack;
        SystemBack.CanGoBack = false;
    }

    private void OnSystemBack(object sender, EventArgs e) => GoBack();

    // ---- Icons -------------------------------------------------------------------------------------------------------

    private static Path StrokeIcon(string data) => new()
    {
        Data = Geometry.Parse(data), Width = 20, Height = 20, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
    };

    internal static Path MenuIcon() => StrokeIcon("M3,6 L21,6 M3,12 L21,12 M3,18 L21,18");

    internal static Path BackIcon() => StrokeIcon("M20,12 L4,12 M10,6 L4,12 L10,18");

    internal static Path GearIcon() => StrokeIcon(
        "M12,8.5 A3.5,3.5 0 1 1 11.99,8.5 Z M12,2 L12,4.5 M12,19.5 L12,22 M2,12 L4.5,12 M19.5,12 L22,12 " +
        "M4.9,4.9 L6.7,6.7 M17.3,17.3 L19.1,19.1 M4.9,19.1 L6.7,17.3 M17.3,6.7 L19.1,4.9");

    /// <summary>A host of the shell's items (menu or footer): a selector of <see cref="NavigationShellItem"/>s.</summary>
    private sealed class NavigationItemsHost : Selector
    {
        private readonly NavigationShell _shell;

        static NavigationItemsHost()
        {
            var presenter = new FrameworkElementFactory(typeof(ItemsPresenter));
            TemplateProperty.OverrideMetadata(typeof(NavigationItemsHost), new FrameworkPropertyMetadata(new ControlTemplate(typeof(NavigationItemsHost)) { VisualTree = presenter }));
            KeyboardNavigation.DirectionalNavigationProperty.OverrideMetadata(typeof(NavigationItemsHost), new FrameworkPropertyMetadata(KeyboardNavigationMode.Contained));
            KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(NavigationItemsHost), new FrameworkPropertyMetadata(KeyboardNavigationMode.Once));
            FocusableProperty.OverrideMetadata(typeof(NavigationItemsHost), new FrameworkPropertyMetadata(false));
        }

        public NavigationItemsHost(NavigationShell shell)
        {
            _shell = shell;
            ItemsPanel = TabBar.Panel(false, Orientation.Vertical);
        }

        public NavigationItemPresentation Presentation { get; set; }

        protected override bool IsItemItsOwnContainerOverride(object item) => item is NavigationShellItem;

        protected override DependencyObject GetContainerForItemOverride() => new NavigationShellItem();

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            base.PrepareContainerForItemOverride(element, item);
            var container = (NavigationShellItem)element;
            container.Shell = _shell;
            if (container != item)
            {
                container.Content = item;
                if (ItemTemplate is not null)
                {
                    container.ContentTemplate = ItemTemplate;
                }
            }

            container.SetPresentation(Presentation);
            container.IsSelected = _shell.SelectedItem is not null && Equals(item, _shell.SelectedItem);
        }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e)
        {
            base.OnSelectionChanged(e);
            if (!_shell._syncing && SelectedItem is not null && ItemContainerGenerator.ContainerFromItem(SelectedItem) is NavigationShellItem container)
            {
                _shell.Select(container);
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new NavigationListAutomationPeer(this, AutomationControlType.List);
    }
}

/// <summary>The navigation controls' icon buttons (menu, back, overflow): an icon on a round hover fill.</summary>
internal sealed class NavigationIconButton : ButtonBase, IThemed
{
    private readonly FrameworkElement _shell;
    private readonly Path _icon;

    public NavigationIconButton(FrameworkElement shell, Path icon, string name)
    {
        _shell = shell;
        _icon = icon;
        Width = Height = 40;
        Automation.AutomationProperties.SetName(this, name);
        ToolTip = name;
        var root = new Border { CornerRadius = new CornerRadius(20), Child = _icon };
        _icon.HorizontalAlignment = HorizontalAlignment.Center;
        _icon.VerticalAlignment = VerticalAlignment.Center;
        Template = new ControlTemplate(typeof(NavigationIconButton)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        Content = root;
        NavigationTheme.Watch(this);
        Loaded += (s, e) => Update();
    }

    void IThemed.OnThemeChanged() => Update();

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsEnabledProperty)
        {
            Update();
        }
    }

    private void Update()
    {
        _icon.Stroke = IsEnabled ? NavigationTheme.Brush(_shell, "NavigationShell.Icon", "#374151", "#D1D5DB") : NavigationTheme.Brush(_shell, "NavigationItem.Disabled", "#9CA3AF", "#6B7280");
        if (Content is Border root)
        {
            root.Background = IsMouseOver && IsEnabled ? NavigationTheme.Brush(_shell, "NavigationItem.Hover", "#F1F5F9", "#252B36") : Brushes.Transparent;
        }
    }
}
