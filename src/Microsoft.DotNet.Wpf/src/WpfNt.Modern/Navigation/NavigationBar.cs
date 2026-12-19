// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Navigation;

namespace System.Windows.Controls.Modern;

/// <summary>The size of a <see cref="NavigationBar"/>.</summary>
public enum NavigationBarSize
{
    /// <summary>One row: the title next to the back button (centered in the iOS look).</summary>
    Small,

    /// <summary>A second row with a larger title (Material 3's medium top app bar).</summary>
    Medium,

    /// <summary>A second row with a large title (Material 3's large top app bar, the iOS large title).</summary>
    Large,
}

/// <summary>When a <see cref="NavigationBar"/> shows its back button.</summary>
public enum NavigationBarBackButtonVisibility
{
    /// <summary>While the frame (or <see cref="NavigationShell"/>) it is in can go back.</summary>
    Auto,

    /// <summary>Always.</summary>
    Visible,

    /// <summary>Never.</summary>
    Collapsed,
}

/// <summary>
/// A top app bar: a title, a back button, custom content, primary commands and secondary commands in an overflow menu,
/// in the look of the theme in use (Material 3's small, medium and large top app bars, the iOS navigation bar with its
/// large title, a Fluent title bar).
/// </summary>
/// <remarks>
/// <code language="xml"><![CDATA[
/// <m:NavigationBar Title="Orders" Size="Large">
///   <m:NavigationBar.PrimaryCommands><Button Content="Add" /></m:NavigationBar.PrimaryCommands>
///   <m:NavigationBar.SecondaryCommands><MenuItem Header="Export" /></m:NavigationBar.SecondaryCommands>
/// </m:NavigationBar>
/// ]]></code>
/// <para>
/// The back button goes back in the <see cref="NavigationService"/> of the page it is on (a <see cref="Frame"/>'s, a
/// <see cref="NavigationWindow"/>'s), else in the <see cref="NavigationShell"/> around it, after
/// <see cref="BackRequested"/> (which can handle it instead). Secondary commands: <see cref="MenuItem"/>s as they are,
/// other values as menu item headers.
/// </para>
/// </remarks>
[ContentProperty(nameof(Content))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class NavigationBar : Control, IThemed
{
    /// <summary>The title.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(object), typeof(NavigationBar), new FrameworkPropertyMetadata(null, (d, e) => ((NavigationBar)d).UpdateLook()));

    /// <summary>Custom content between the title and the commands (a search box).</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(
        typeof(NavigationBar), new FrameworkPropertyMetadata(null, (d, e) => ((NavigationBar)d)._content.Content = e.NewValue));

    /// <summary>The size.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(NavigationBarSize), typeof(NavigationBar), new FrameworkPropertyMetadata(NavigationBarSize.Small, (d, e) => ((NavigationBar)d).UpdateLook()));

    /// <summary>When the back button is shown.</summary>
    public static readonly DependencyProperty BackButtonVisibilityProperty = DependencyProperty.Register(
        nameof(BackButtonVisibility), typeof(NavigationBarBackButtonVisibility), typeof(NavigationBar),
        new FrameworkPropertyMetadata(NavigationBarBackButtonVisibility.Auto, (d, e) => ((NavigationBar)d).UpdateBack()));

    private readonly Grid _root = new();
    private readonly NavigationIconButton _back;
    private readonly NavigationIconButton _overflow;
    private readonly ContentPresenter _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentPresenter _largeTitle = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly ContentPresenter _content = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _commands = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _background = new();
    private NavigationService _navigation;
    private NavigationShell _shell;

    static NavigationBar()
    {
        FocusableProperty.OverrideMetadata(typeof(NavigationBar), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(NavigationBar), new FrameworkPropertyMetadata(KeyboardNavigationMode.Local));
    }

    /// <summary>Initializes a new instance of the <see cref="NavigationBar"/> class.</summary>
    public NavigationBar()
    {
        var primary = new ObservableCollection<UIElement>();
        primary.CollectionChanged += (s, e) => UpdateCommands();
        PrimaryCommands = primary;
        var secondary = new ObservableCollection<object>();
        secondary.CollectionChanged += (s, e) => UpdateCommands();
        SecondaryCommands = secondary;

        _back = new NavigationIconButton(this, NavigationShell.BackIcon(), "Back") { Margin = new Thickness(4, 0, 0, 0) };
        _overflow = new NavigationIconButton(this, OverflowIcon(), "More options") { Margin = new Thickness(0, 0, 4, 0) };
        _back.Click += (s, e) => GoBack();
        _overflow.Click += (s, e) => OpenOverflow();

        // Row 0: back, title, content, commands, overflow. Row 1 (medium and large): the large title.
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumnSpan(_background, 5);
        Grid.SetRowSpan(_background, 2);
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(_content, 2);
        Grid.SetColumn(_commands, 3);
        Grid.SetColumn(_overflow, 4);
        Grid.SetRow(_largeTitle, 1);
        Grid.SetColumnSpan(_largeTitle, 5);
        _root.Children.Add(_background);
        _root.Children.Add(_back);
        _root.Children.Add(_title);
        _root.Children.Add(_content);
        _root.Children.Add(_commands);
        _root.Children.Add(_overflow);
        _root.Children.Add(_largeTitle);
        AddVisualChild(_root);
        AddLogicalChild(_root);
        NavigationTheme.Watch(this);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        UpdateCommands();
    }

    /// <summary>Raised when the back button is clicked; set <see cref="CancelEventArgs.Cancel"/> to go back yourself.</summary>
    public event EventHandler<CancelEventArgs> BackRequested;

    /// <summary>Gets or sets the title.</summary>
    public object Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Gets or sets custom content between the title and the commands.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>Gets or sets the size.</summary>
    public NavigationBarSize Size
    {
        get => (NavigationBarSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>Gets or sets when the back button is shown.</summary>
    public NavigationBarBackButtonVisibility BackButtonVisibility
    {
        get => (NavigationBarBackButtonVisibility)GetValue(BackButtonVisibilityProperty);
        set => SetValue(BackButtonVisibilityProperty, value);
    }

    /// <summary>Gets the commands shown in the bar (buttons, toggle buttons...).</summary>
    public IList<UIElement> PrimaryCommands { get; }

    /// <summary>Gets the commands of the overflow menu (<see cref="MenuItem"/>s, or headers).</summary>
    public IList SecondaryCommands { get; }

    /// <summary>Gets whether the back button would go somewhere.</summary>
    public bool CanGoBack => _navigation?.CanGoBack == true || _shell?.CanGoBack == true;

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _root : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _root }.GetEnumerator();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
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
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.ToolBar);

    void IThemed.OnThemeChanged() => UpdateLook();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            UpdateLook();
        }
    }

    private void UpdateLook()
    {
        NavigationLook look = NavigationTheme.Look(this);
        Brush titleBrush = NavigationTheme.Brush(this, "NavigationBar.Title", "#111827", "#F3F4F6");
        bool large = Size != NavigationBarSize.Small;
        double barHeight = look switch { NavigationLook.Material => 64, NavigationLook.Ios => 44, _ => 48 };
        _root.RowDefinitions[0].Height = new GridLength(barHeight);
        _background.Background = NavigationTheme.Brush(this, "NavigationBar.Background", "#FFFFFF", "#1E2430");
        _background.BorderBrush = NavigationTheme.Brush(this, "NavigationBar.Border", "#E5E7EB", "#2A303B");
        _background.BorderThickness = look == NavigationLook.Material ? default : new Thickness(0, 0, 0, 1);

        // The title in the bar (small), or in the second row (medium, large); iOS centers the small title.
        _title.Content = large ? null : Title;
        _largeTitle.Content = large ? Title : null;
        _largeTitle.Visibility = large ? Visibility.Visible : Visibility.Collapsed;
        bool centered = look == NavigationLook.Ios && !large;
        Grid.SetColumn(_title, centered ? 0 : 1);
        Grid.SetColumnSpan(_title, centered ? 5 : 1);
        _title.HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _title.Margin = new Thickness(centered ? 0 : (look == NavigationLook.Material ? 12 : 8), 0, 8, 0);
        _title.SetValue(TextElement.FontSizeProperty, look switch { NavigationLook.Material => 22.0, NavigationLook.Ios => 17.0, _ => 18.0 });
        _title.SetValue(TextElement.FontWeightProperty, look == NavigationLook.Ios ? FontWeights.SemiBold : FontWeights.Normal);
        _title.SetValue(TextElement.ForegroundProperty, titleBrush);
        (double largeSize, FontWeight largeWeight, Thickness largeMargin) = (look, Size) switch
        {
            (NavigationLook.Material, NavigationBarSize.Medium) => (28.0, FontWeights.Normal, new Thickness(16, 0, 16, 24)),
            (NavigationLook.Material, _) => (36.0, FontWeights.Normal, new Thickness(16, 0, 16, 28)),
            (NavigationLook.Ios, _) => (34.0, FontWeights.Bold, new Thickness(16, 0, 16, 8)),
            (_, NavigationBarSize.Medium) => (24.0, FontWeights.SemiBold, new Thickness(16, 0, 16, 12)),
            _ => (32.0, FontWeights.SemiBold, new Thickness(16, 0, 16, 16)),
        };
        _largeTitle.SetValue(TextElement.FontSizeProperty, largeSize);
        _largeTitle.SetValue(TextElement.FontWeightProperty, largeWeight);
        _largeTitle.SetValue(TextElement.ForegroundProperty, titleBrush);
        _largeTitle.Margin = largeMargin;
        _root.SetValue(TextElement.ForegroundProperty, titleBrush);
        UpdateBack();
    }

    private void UpdateCommands()
    {
        _commands.Children.Clear();
        foreach (UIElement command in PrimaryCommands)
        {
            if (command is FrameworkElement { Parent: Panel parent } && parent != _commands)
            {
                parent.Children.Remove(command);
            }

            _commands.Children.Add(command);
        }

        _overflow.Visibility = SecondaryCommands.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenOverflow()
    {
        var menu = new ContextMenu { PlacementTarget = _overflow, Placement = Primitives.PlacementMode.Bottom, DataContext = DataContext };
        foreach (object command in SecondaryCommands)
        {
            if (command is MenuItem item)
            {
                if (item.Parent is ItemsControl owner)
                {
                    owner.Items.Remove(item);
                }

                menu.Items.Add(item);
            }
            else if (command is Separator separator)
            {
                if (separator.Parent is ItemsControl owner)
                {
                    owner.Items.Remove(separator);
                }

                menu.Items.Add(separator);
            }
            else
            {
                menu.Items.Add(new MenuItem { Header = command });
            }
        }

        menu.IsOpen = true;
    }

    // ---- Back ------------------------------------------------------------------------------------------------------

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _navigation = NavigationService.GetNavigationService(this);
        if (_navigation is not null)
        {
            _navigation.Navigated += OnNavigated;
        }

        _shell = FindShell();
        if (_shell is not null)
        {
            DependencyPropertyDescriptor.FromProperty(NavigationShell.CanGoBackProperty, typeof(NavigationShell)).AddValueChanged(_shell, OnShellBackChanged);
        }

        UpdateLook();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_navigation is not null)
        {
            _navigation.Navigated -= OnNavigated;
            _navigation = null;
        }

        if (_shell is not null)
        {
            DependencyPropertyDescriptor.FromProperty(NavigationShell.CanGoBackProperty, typeof(NavigationShell)).RemoveValueChanged(_shell, OnShellBackChanged);
            _shell = null;
        }
    }

    private void OnNavigated(object sender, NavigationEventArgs e) => UpdateBack();

    private void OnShellBackChanged(object sender, EventArgs e) => UpdateBack();

    private NavigationShell FindShell()
    {
        for (DependencyObject node = this; node is not null; node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
        {
            if (node is NavigationShell shell)
            {
                return shell;
            }
        }

        return null;
    }

    private void UpdateBack()
    {
        bool show = BackButtonVisibility switch
        {
            NavigationBarBackButtonVisibility.Visible => true,
            NavigationBarBackButtonVisibility.Collapsed => false,
            _ => CanGoBack,
        };
        _back.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void GoBack()
    {
        var args = new CancelEventArgs();
        BackRequested?.Invoke(this, args);
        if (args.Cancel)
        {
            return;
        }

        if (_navigation?.CanGoBack == true)
        {
            _navigation.GoBack();
        }
        else
        {
            _shell?.GoBack();
        }

        UpdateBack();
    }

    private static System.Windows.Shapes.Path OverflowIcon() => new()
    {
        Data = Geometry.Parse("M12,5 A1.5,1.5 0 1 1 11.99,5 Z M12,12 A1.5,1.5 0 1 1 11.99,12 Z M12,19 A1.5,1.5 0 1 1 11.99,19 Z"),
        Width = 20, Height = 20, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
    };
}
