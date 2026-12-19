// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace System.Windows.Controls.Modern;

/// <summary>Where a flyout opens relative to its target.</summary>
public enum FlyoutPlacementMode
{
    /// <summary>Below the target (above when there is no room).</summary>
    Auto,

    /// <summary>Above the target.</summary>
    Top,

    /// <summary>Below the target.</summary>
    Bottom,

    /// <summary>At the target's start side.</summary>
    Left,

    /// <summary>At the target's end side.</summary>
    Right,
}

/// <summary>
/// Flyouts on any element, as attached properties (WPF's <see cref="ContextMenu"/> and <see cref="Popup"/> are unchanged):
/// <c>m:Flyouts.Flyout</c> opens when a button is clicked, <c>m:Flyouts.ContextFlyout</c> on a context request
/// (right click, Shift+F10, the Menu key, press and hold).
/// </summary>
/// <remarks>
/// <code language="xml"><![CDATA[
/// <Button Content="Sort">
///   <m:Flyouts.Flyout>
///     <m:MenuFlyout>
///       <m:RadioMenuFlyoutItem Text="By name" GroupName="Sort" IsChecked="True" Command="{Binding SortByName}" />
///       <m:RadioMenuFlyoutItem Text="By date" GroupName="Sort" Command="{Binding SortByDate}" />
///     </m:MenuFlyout>
///   </m:Flyouts.Flyout>
/// </Button>
/// ]]></code>
/// Bindings in a flyout and its items resolve against the target's <see cref="FrameworkElement.DataContext"/>.
/// </remarks>
public static class Flyouts
{
    /// <summary>The flyout a button opens when clicked.</summary>
    public static readonly DependencyProperty FlyoutProperty = DependencyProperty.RegisterAttached(
        "Flyout", typeof(FlyoutBase), typeof(Flyouts), new PropertyMetadata(null, OnFlyoutChanged));

    /// <summary>The flyout an element opens on a context request.</summary>
    public static readonly DependencyProperty ContextFlyoutProperty = DependencyProperty.RegisterAttached(
        "ContextFlyout", typeof(FlyoutBase), typeof(Flyouts), new PropertyMetadata(null, OnContextFlyoutChanged));

    /// <summary>Gets <see cref="FlyoutProperty"/>.</summary>
    public static FlyoutBase GetFlyout(DependencyObject element) => (FlyoutBase)element.GetValue(FlyoutProperty);

    /// <summary>Sets <see cref="FlyoutProperty"/>.</summary>
    public static void SetFlyout(DependencyObject element, FlyoutBase value) => element.SetValue(FlyoutProperty, value);

    /// <summary>Gets <see cref="ContextFlyoutProperty"/>.</summary>
    public static FlyoutBase GetContextFlyout(DependencyObject element) => (FlyoutBase)element.GetValue(ContextFlyoutProperty);

    /// <summary>Sets <see cref="ContextFlyoutProperty"/>.</summary>
    public static void SetContextFlyout(DependencyObject element, FlyoutBase value) => element.SetValue(ContextFlyoutProperty, value);

    private static void OnFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ButtonBase button)
        {
            button.Click -= OnButtonClick;
            if (e.NewValue is FlyoutBase flyout)
            {
                button.Click += OnButtonClick;
                flyout.FollowDataContextOf(button);
            }
        }
    }

    private static void OnButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement target && GetFlyout(target) is { } flyout)
        {
            flyout.ShowAt(target);
        }
    }

    private static void OnContextFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.ContextMenuOpening -= OnContextMenuOpening;
            if (e.NewValue is FlyoutBase flyout)
            {
                element.ContextMenuOpening += OnContextMenuOpening;
                flyout.FollowDataContextOf(element);
            }
        }
    }

    private static void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is FrameworkElement target && GetContextFlyout(target) is { } flyout && !e.Handled)
        {
            e.Handled = true;
            Point? at = e.CursorLeft >= 0 && e.CursorTop >= 0 ? new Point(e.CursorLeft, e.CursorTop) : null;
            flyout.ShowAt(target, at);
        }
    }
}

/// <summary>The base of <see cref="Flyout"/> and <see cref="MenuFlyout"/>: shown at a target, light-dismissed.</summary>
/// <remarks>
/// A flyout is an element outside the visual tree (so its properties and its content's can be bound); its
/// <see cref="FrameworkElement.DataContext"/> follows its target's unless set.
/// </remarks>
public abstract class FlyoutBase : FrameworkElement
{
    /// <summary>Where it opens relative to its target.</summary>
    public static readonly DependencyProperty PlacementProperty = DependencyProperty.Register(
        nameof(Placement), typeof(FlyoutPlacementMode), typeof(FlyoutBase), new FrameworkPropertyMetadata(FlyoutPlacementMode.Auto));

    /// <summary>Raised before it opens.</summary>
    public event EventHandler Opening;

    /// <summary>Raised after it opened.</summary>
    public event EventHandler Opened;

    /// <summary>Raised before it closes; can be cancelled (not for light dismiss).</summary>
    public event EventHandler<CancelEventArgs> Closing;

    /// <summary>Raised after it closed.</summary>
    public event EventHandler Closed;

    /// <summary>Gets or sets where it opens relative to its target.</summary>
    public FlyoutPlacementMode Placement
    {
        get => (FlyoutPlacementMode)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    /// <summary>Gets the element it was last shown at.</summary>
    public FrameworkElement Target { get; private set; }

    /// <summary>Gets whether it is open.</summary>
    public abstract bool IsOpen { get; }

    /// <summary>Shows it at <paramref name="target"/> (at <paramref name="position"/>, in the target's coordinates, when given).</summary>
    public void ShowAt(FrameworkElement target, Point? position = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (IsOpen)
        {
            HideCore();
        }

        Target = target;
        FollowDataContextOf(target);
        Opening?.Invoke(this, EventArgs.Empty);
        ShowCore(target, position);
        Opened?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closes it (after <see cref="Closing"/>).</summary>
    public void Hide()
    {
        if (!IsOpen)
        {
            return;
        }

        var closing = new CancelEventArgs();
        Closing?.Invoke(this, closing);
        if (!closing.Cancel)
        {
            HideCore();
        }
    }

    internal void FollowDataContextOf(FrameworkElement target)
    {
        ValueSource source = DependencyPropertyHelper.GetValueSource(this, DataContextProperty);
        if (source.BaseValueSource == BaseValueSource.Default || (source.IsExpression && BindingOperations.GetBinding(this, DataContextProperty)?.Source is FrameworkElement))
        {
            SetBinding(DataContextProperty, new Binding(nameof(DataContext)) { Source = target });
        }
    }

    /// <summary>Raises <see cref="Closed"/>.</summary>
    protected void OnClosed() => Closed?.Invoke(this, EventArgs.Empty);

    /// <summary>Shows the flyout's presenter.</summary>
    protected abstract void ShowCore(FrameworkElement target, Point? position);

    /// <summary>Closes the flyout's presenter.</summary>
    protected abstract void HideCore();

    /// <summary>The popup placement of a flyout placement.</summary>
    protected static PlacementMode ToPlacement(FlyoutPlacementMode mode) => mode switch
    {
        FlyoutPlacementMode.Top => PlacementMode.Top,
        FlyoutPlacementMode.Left => PlacementMode.Left,
        FlyoutPlacementMode.Right => PlacementMode.Right,
        _ => PlacementMode.Bottom,
    };
}

/// <summary>A flyout of arbitrary content in a card (in the look of the theme in use).</summary>
[ContentProperty(nameof(Content))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public partial class Flyout : FlyoutBase, IThemed
{
    /// <summary>The content.</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(typeof(Flyout));

    private Popup _popup;
    private Border _card;

    /// <summary>Gets or sets the content.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <inheritdoc />
    public override bool IsOpen => _popup is { IsOpen: true };

    /// <inheritdoc />
    protected override void ShowCore(FrameworkElement target, Point? position)
    {
        _card ??= new Border { Child = new ContentPresenter(), Focusable = true, FocusVisualStyle = null };
        ((ContentPresenter)_card.Child).Content = Content;
        _popup ??= CreatePopup();
        _popup.DataContext = DataContext;
        _popup.SetBinding(DataContextProperty, new Binding(nameof(DataContext)) { Source = this });
        _popup.PlacementTarget = target;
        if (position is { } p)
        {
            _popup.Placement = PlacementMode.Relative;
            _popup.HorizontalOffset = p.X;
            _popup.VerticalOffset = p.Y;
        }
        else
        {
            _popup.Placement = ToPlacement(Placement);
            _popup.HorizontalOffset = 0;
            _popup.VerticalOffset = Placement is FlyoutPlacementMode.Top ? -4 : 4;
        }

        UpdateLook(target);
        _popup.IsOpen = true;
        // The focus moves into the content, or onto the card when nothing in it takes the focus (so Escape closes it).
        _card.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_card.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)) || !_card.IsKeyboardFocusWithin)
            {
                _card.Focus();
            }
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <inheritdoc />
    protected override void HideCore()
    {
        if (_popup is not null)
        {
            _popup.IsOpen = false;
        }
    }

    void IThemed.OnThemeChanged()
    {
        if (Target is not null)
        {
            UpdateLook(Target);
        }
    }

    private Popup CreatePopup()
    {
        var popup = new Popup { StaysOpen = false, AllowsTransparency = true, Child = new Border { Padding = new Thickness(8), Child = _card } };
        popup.Closed += (s, e) => OnClosed();
        _card.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Hide();
            }
        };
        return popup;
    }

    private void UpdateLook(FrameworkElement themed)
    {
        NavigationLook look = NavigationTheme.Look(themed);
        _card.Background = NavigationTheme.Brush(themed, "Flyout.Background", "#FFFFFF", "#2A2F3A");
        _card.BorderBrush = NavigationTheme.Brush(themed, "Flyout.Border", "#E5E7EB", "#3A404C");
        _card.BorderThickness = look == NavigationLook.Material ? default : new Thickness(1);
        _card.CornerRadius = new CornerRadius(look switch { NavigationLook.Material => 12, NavigationLook.Ios => 14, _ => 8 });
        _card.Padding = new Thickness(look == NavigationLook.Material ? 16 : 12);
        _card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.2, Direction = 270 };
        _card.SetValue(Documents.TextElement.ForegroundProperty, NavigationTheme.Brush(themed, "Flyout.Text", "#1F2937", "#E5E7EB"));
        if (themed.TryFindResource("ModernTheme.IsDark") is bool dark)
        {
            ModernTheme.SetIsDark(_card, dark);
        }
    }
}

/// <summary>The base of the items of a <see cref="MenuFlyout"/>.</summary>
public abstract class MenuFlyoutItemBase : FrameworkElement
{
}

/// <summary>A command item of a <see cref="MenuFlyout"/>: text, an icon, a command or a click handler, a shortcut's text.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class MenuFlyoutItem : MenuFlyoutItemBase
{
    /// <summary>The text.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MenuFlyoutItem));

    /// <summary>The icon (an <see cref="IconElement"/>, a <see cref="Symbol"/>, a <see cref="Geometry"/>, an image...).</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(object), typeof(MenuFlyoutItem));

    /// <summary>The command.</summary>
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(MenuFlyoutItem));

    /// <summary>The command parameter.</summary>
    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(nameof(CommandParameter), typeof(object), typeof(MenuFlyoutItem));

    /// <summary>The shortcut's text (shown at the end).</summary>
    public static readonly DependencyProperty KeyboardAcceleratorTextOverrideProperty = DependencyProperty.Register(nameof(KeyboardAcceleratorTextOverride), typeof(string), typeof(MenuFlyoutItem));

    /// <summary>Raised when the item is clicked.</summary>
    public event RoutedEventHandler Click;

    /// <summary>Gets or sets the text.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets the icon.</summary>
    public object Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Gets or sets the command.</summary>
    public ICommand Command
    {
        get => (ICommand)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>Gets or sets the command parameter.</summary>
    public object CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>Gets or sets the shortcut's text.</summary>
    public string KeyboardAcceleratorTextOverride
    {
        get => (string)GetValue(KeyboardAcceleratorTextOverrideProperty);
        set => SetValue(KeyboardAcceleratorTextOverrideProperty, value);
    }

    internal virtual void OnClick(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);
}

/// <summary>An item with a check mark that toggles.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class ToggleMenuFlyoutItem : MenuFlyoutItem
{
    /// <summary>Whether it is checked.</summary>
    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(
        nameof(IsChecked), typeof(bool), typeof(ToggleMenuFlyoutItem), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Gets or sets whether it is checked.</summary>
    public bool IsChecked
    {
        get => (bool)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }
}

/// <summary>An item of a group (<see cref="GroupName"/>) of which one is checked.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class RadioMenuFlyoutItem : ToggleMenuFlyoutItem
{
    /// <summary>The group's name (items of the same menu with the same name).</summary>
    public static readonly DependencyProperty GroupNameProperty = DependencyProperty.Register(nameof(GroupName), typeof(string), typeof(RadioMenuFlyoutItem));

    /// <summary>Gets or sets the group's name.</summary>
    public string GroupName
    {
        get => (string)GetValue(GroupNameProperty);
        set => SetValue(GroupNameProperty, value);
    }
}

/// <summary>A separator line.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class MenuFlyoutSeparator : MenuFlyoutItemBase
{
}

/// <summary>An item that opens a submenu.</summary>
[ContentProperty(nameof(Items))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class MenuFlyoutSubItem : MenuFlyoutItemBase
{
    /// <summary>The text.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MenuFlyoutSubItem));

    /// <summary>The icon.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(object), typeof(MenuFlyoutSubItem));

    /// <summary>Gets or sets the text.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets the icon.</summary>
    public object Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Gets the submenu's items.</summary>
    public ObservableCollection<MenuFlyoutItemBase> Items { get; } = new();
}

/// <summary>
/// A flyout menu: items with icons, check marks, radio groups, submenus and separators, shown as a menu of the theme in
/// use (WPF's <see cref="ContextMenu"/>, styled by every theme).
/// </summary>
[ContentProperty(nameof(Items))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public partial class MenuFlyout : FlyoutBase
{
    private ContextMenu _menu;

    /// <summary>Gets the items.</summary>
    public ObservableCollection<MenuFlyoutItemBase> Items { get; } = new();

    /// <summary>Gets the menu shown (null before the first time).</summary>
    public ContextMenu Menu => _menu;

    /// <inheritdoc />
    public override bool IsOpen => _menu is { IsOpen: true };

    /// <inheritdoc />
    protected override void ShowCore(FrameworkElement target, Point? position)
    {
        _menu = new ContextMenu { PlacementTarget = target, DataContext = DataContext };
        _menu.Closed += (s, e) => OnClosed();
        if (position is { } p)
        {
            _menu.Placement = PlacementMode.Relative;
            _menu.HorizontalOffset = p.X;
            _menu.VerticalOffset = p.Y;
        }
        else
        {
            _menu.Placement = ToPlacement(Placement);
        }

        Fill(_menu.Items, Items);
        _menu.IsOpen = true;
    }

    /// <inheritdoc />
    protected override void HideCore()
    {
        if (_menu is not null)
        {
            _menu.IsOpen = false;
        }
    }

    private void Fill(ItemCollection target, IEnumerable<MenuFlyoutItemBase> items)
    {
        foreach (MenuFlyoutItemBase item in items)
        {
            // The item's bindings resolve against the flyout's data context.
            if (DependencyPropertyHelper.GetValueSource(item, DataContextProperty).BaseValueSource == BaseValueSource.Default)
            {
                item.SetBinding(DataContextProperty, new Binding(nameof(DataContext)) { Source = this });
            }

            switch (item)
            {
                case MenuFlyoutSeparator:
                    target.Add(new Separator());
                    break;
                case MenuFlyoutSubItem sub:
                {
                    var menuItem = new MenuItem { Header = sub.Text, Icon = Icon(sub.Icon) };
                    Bind(menuItem, IsEnabledProperty, sub, IsEnabledProperty);
                    Bind(menuItem, VisibilityProperty, sub, VisibilityProperty);
                    Fill(menuItem.Items, sub.Items);
                    target.Add(menuItem);
                    break;
                }

                case MenuFlyoutItem command:
                {
                    var menuItem = new MenuItem { Header = command.Text, Icon = Icon(command.Icon), InputGestureText = command.KeyboardAcceleratorTextOverride ?? string.Empty };
                    Bind(menuItem, MenuItem.CommandProperty, command, MenuFlyoutItem.CommandProperty);
                    Bind(menuItem, MenuItem.CommandParameterProperty, command, MenuFlyoutItem.CommandParameterProperty);
                    Bind(menuItem, IsEnabledProperty, command, IsEnabledProperty, BindingMode.OneWay, command.Command is null);
                    Bind(menuItem, VisibilityProperty, command, VisibilityProperty);
                    if (command is ToggleMenuFlyoutItem toggle)
                    {
                        menuItem.IsCheckable = toggle is not RadioMenuFlyoutItem;
                        menuItem.IsChecked = toggle.IsChecked;
                    }

                    menuItem.Click += (s, e) =>
                    {
                        if (command is RadioMenuFlyoutItem radio)
                        {
                            CheckInGroup(radio);
                        }
                        else if (command is ToggleMenuFlyoutItem toggled)
                        {
                            toggled.IsChecked = menuItem.IsChecked;
                        }

                        command.OnClick(command, e);
                    };
                    target.Add(menuItem);
                    break;
                }
            }
        }
    }

    // A radio item checked: the others of its group (in the whole menu) unchecked.
    private void CheckInGroup(RadioMenuFlyoutItem radio)
    {
        foreach (RadioMenuFlyoutItem other in All(Items).OfType<RadioMenuFlyoutItem>())
        {
            if (other.GroupName == radio.GroupName)
            {
                other.IsChecked = other == radio;
            }
        }
    }

    private static IEnumerable<MenuFlyoutItemBase> All(IEnumerable<MenuFlyoutItemBase> items)
    {
        foreach (MenuFlyoutItemBase item in items)
        {
            yield return item;
            if (item is MenuFlyoutSubItem sub)
            {
                foreach (MenuFlyoutItemBase inner in All(sub.Items))
                {
                    yield return inner;
                }
            }
        }
    }

    private static object Icon(object icon) => icon is null ? null : NavigationTheme.CreateIcon(icon, 16, null) is { } element ? Detach(element) : null;

    // An icon element can be in one menu at a time: a new one for icons given as elements is not possible, so it moves.
    private static FrameworkElement Detach(FrameworkElement element)
    {
        if (element.Parent is MenuItem owner)
        {
            owner.Icon = null;
        }

        if (element is IconElement icon)
        {
            icon.ClearValue(IconElement.ForegroundProperty);
            icon.Width = icon.Height = 16;
        }

        return element;
    }

    private static void Bind(DependencyObject target, DependencyProperty property, DependencyObject source, DependencyProperty sourceProperty, BindingMode mode = BindingMode.OneWay, bool when = true)
    {
        if (when)
        {
            BindingOperations.SetBinding(target, property, new Binding { Source = source, Path = new PropertyPath(sourceProperty), Mode = mode });
        }
    }
}
