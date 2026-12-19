// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace System.Windows.Controls.Modern;

/// <summary>The kind of message of an <see cref="InfoBar"/> (and a notification).</summary>
public enum InfoBarSeverity
{
    /// <summary>Information.</summary>
    Informational,

    /// <summary>Something succeeded.</summary>
    Success,

    /// <summary>Something needs attention.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>Why an <see cref="InfoBar"/> closes.</summary>
public enum InfoBarCloseReason
{
    /// <summary>The close button.</summary>
    CloseButton,

    /// <summary><see cref="InfoBar.IsOpen"/> set to false.</summary>
    Programmatic,
}

/// <summary>The arguments of <see cref="InfoBar.Closing"/>: <see cref="CancelEventArgs.Cancel"/> keeps it open.</summary>
public sealed class InfoBarClosingEventArgs : CancelEventArgs
{
    internal InfoBarClosingEventArgs(InfoBarCloseReason reason) => Reason = reason;

    /// <summary>Gets why it closes.</summary>
    public InfoBarCloseReason Reason { get; }
}

/// <summary>
/// An inline message: a severity (icon and color), a title, a message, an action button, optional content and a close
/// button, in the look of the theme in use.
/// </summary>
/// <remarks>
/// <c>&lt;m:InfoBar IsOpen="True" Severity="Warning" Title="Offline" Message="Changes are saved when you are back online." /&gt;</c>.
/// Not shown while <see cref="IsOpen"/> is false (the default). UI Automation: a status bar named by its title, its
/// message as help text.
/// </remarks>
[ContentProperty(nameof(Content))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class InfoBar : Control, IThemed
{
    /// <summary>Whether it is shown.</summary>
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(InfoBar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsOpenChanged));

    /// <summary>The severity.</summary>
    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity), typeof(InfoBarSeverity), typeof(InfoBar), new FrameworkPropertyMetadata(InfoBarSeverity.Informational, (d, e) => ((InfoBar)d).UpdateParts()));

    /// <summary>The title (bold, before the message).</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(InfoBar), new FrameworkPropertyMetadata(null, (d, e) => ((InfoBar)d).UpdateParts()));

    /// <summary>The message.</summary>
    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(InfoBar), new FrameworkPropertyMetadata(null, (d, e) => ((InfoBar)d).UpdateParts()));

    /// <summary>Whether the close button is shown.</summary>
    public static readonly DependencyProperty IsClosableProperty = DependencyProperty.Register(
        nameof(IsClosable), typeof(bool), typeof(InfoBar), new FrameworkPropertyMetadata(true, (d, e) => ((InfoBar)d).UpdateParts()));

    /// <summary>Whether the severity icon is shown.</summary>
    public static readonly DependencyProperty IsIconVisibleProperty = DependencyProperty.Register(
        nameof(IsIconVisible), typeof(bool), typeof(InfoBar), new FrameworkPropertyMetadata(true, (d, e) => ((InfoBar)d).UpdateParts()));

    /// <summary>An action button (after the message).</summary>
    public static readonly DependencyProperty ActionButtonProperty = DependencyProperty.Register(
        nameof(ActionButton), typeof(ButtonBase), typeof(InfoBar), new FrameworkPropertyMetadata(null, (d, e) => ((InfoBar)d).UpdateParts()));

    /// <summary>Content below the message.</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(
        typeof(InfoBar), new FrameworkPropertyMetadata(null, (d, e) => ((InfoBar)d).UpdateParts()));

    private readonly Border _card = new() { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(16, 10, 8, 10) };
    private readonly Grid _layout = new();
    private readonly SeverityIcon _icon;
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 4, 12, 4) };
    private readonly ContentPresenter _action = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ContentPresenter _content = new() { Margin = new Thickness(0, 4, 8, 4) };
    private readonly NavigationIconButton _closeButton;
    private bool _reverting;
    private InfoBarCloseReason _closeReason = InfoBarCloseReason.Programmatic;

    static InfoBar()
    {
        FocusableProperty.OverrideMetadata(typeof(InfoBar), new FrameworkPropertyMetadata(false));
        VisibilityProperty.OverrideMetadata(typeof(InfoBar), new FrameworkPropertyMetadata(Visibility.Collapsed));
    }

    /// <summary>Initializes a new instance of the <see cref="InfoBar"/> class.</summary>
    public InfoBar()
    {
        _icon = new SeverityIcon(this) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) };
        _closeButton = new NavigationIconButton(this, new Path { Data = SymbolIcon.GetGeometry(Symbol.Cancel), Width = 12, Height = 12, Stretch = Stretch.Uniform, StrokeThickness = 1.6 }, "Close")
        {
            Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Top,
        };
        _closeButton.Click += (s, e) => Close(InfoBarCloseReason.CloseButton);
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(_text, 1);
        Grid.SetColumn(_action, 2);
        Grid.SetColumn(_closeButton, 3);
        Grid.SetRow(_content, 1);
        Grid.SetColumn(_content, 1);
        Grid.SetColumnSpan(_content, 3);
        _layout.Children.Add(_icon);
        _layout.Children.Add(_text);
        _layout.Children.Add(_action);
        _layout.Children.Add(_closeButton);
        _layout.Children.Add(_content);
        _card.Child = _layout;
        AddVisualChild(_card);
        AddLogicalChild(_card);
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateParts();
    }

    /// <summary>Raised when the close button is clicked (before <see cref="Closing"/>).</summary>
    public event EventHandler CloseButtonClick;

    /// <summary>Raised before it closes; can be cancelled.</summary>
    public event EventHandler<InfoBarClosingEventArgs> Closing;

    /// <summary>Raised after it closed.</summary>
    public event EventHandler Closed;

    /// <summary>Gets or sets whether it is shown.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>Gets or sets the severity.</summary>
    public InfoBarSeverity Severity
    {
        get => (InfoBarSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    /// <summary>Gets or sets the title.</summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Gets or sets the message.</summary>
    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    /// <summary>Gets or sets whether the close button is shown.</summary>
    public bool IsClosable
    {
        get => (bool)GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    /// <summary>Gets or sets whether the severity icon is shown.</summary>
    public bool IsIconVisible
    {
        get => (bool)GetValue(IsIconVisibleProperty);
        set => SetValue(IsIconVisibleProperty, value);
    }

    /// <summary>Gets or sets the action button.</summary>
    public ButtonBase ActionButton
    {
        get => (ButtonBase)GetValue(ActionButtonProperty);
        set => SetValue(ActionButtonProperty, value);
    }

    /// <summary>Gets or sets content below the message.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _card : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _card }.GetEnumerator();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        _card.Measure(constraint);
        return _card.DesiredSize;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        _card.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new InfoBarAutomationPeer(this);

    void IThemed.OnThemeChanged() => UpdateParts();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            UpdateParts();
        }
    }

    // The strong (icon) and soft (background) colors of a severity.
    internal static (Color Strong, Color Soft) SeverityColors(FrameworkElement element, InfoBarSeverity severity) => severity switch
    {
        InfoBarSeverity.Success => (NavigationTheme.Color(element, "InfoBar.Success", "#16A34A", "#4ADE80"), NavigationTheme.Color(element, "InfoBar.SuccessSoft", "#DCFCE7", "#14301F")),
        InfoBarSeverity.Warning => (NavigationTheme.Color(element, "InfoBar.Warning", "#D97706", "#FBBF24"), NavigationTheme.Color(element, "InfoBar.WarningSoft", "#FEF3C7", "#3A2C10")),
        InfoBarSeverity.Error => (NavigationTheme.Color(element, "InfoBar.Error", "#DC2626", "#F87171"), NavigationTheme.Color(element, "InfoBar.ErrorSoft", "#FEE2E2", "#3B1C1F")),
        _ => (NavigationTheme.Accent(element, "InfoBar.Informational", "#2563EB", "#60A5FA"), NavigationTheme.Color(element, "InfoBar.InformationalSoft", "#EFF6FF", "#1C2738")),
    };

    private void UpdateParts()
    {
        NavigationLook look = NavigationTheme.Look(this);
        (Color strong, Color soft) = SeverityColors(this, Severity);
        _card.Background = new SolidColorBrush(soft);
        _card.BorderBrush = look == NavigationLook.Fluent ? NavigationTheme.Brush(this, "InfoBar.Border", "#E5E7EB", "#30363F") : null;
        _card.BorderThickness = look == NavigationLook.Fluent ? new Thickness(1) : default;
        _card.CornerRadius = new CornerRadius(look switch { NavigationLook.Material => 12, NavigationLook.Ios => 10, _ => 4 });
        _icon.Color = strong;
        _icon.Visibility = IsIconVisible ? Visibility.Visible : Visibility.Collapsed;
        Brush text = NavigationTheme.Brush(this, "InfoBar.Text", "#1F2937", "#E5E7EB");
        _text.Foreground = text;
        _text.Inlines.Clear();
        if (!string.IsNullOrEmpty(Title))
        {
            _text.Inlines.Add(new Run(Title) { FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(Message))
            {
                _text.Inlines.Add(new Run("  "));
            }
        }

        if (!string.IsNullOrEmpty(Message))
        {
            _text.Inlines.Add(new Run(Message));
        }

        _action.Content = ActionButton;
        _action.Visibility = ActionButton is null ? Visibility.Collapsed : Visibility.Visible;
        _content.Content = Content;
        _content.Visibility = Content is null ? Visibility.Collapsed : Visibility.Visible;
        _content.SetValue(TextElement.ForegroundProperty, text);
        _closeButton.Visibility = IsClosable ? Visibility.Visible : Visibility.Collapsed;
        _icon.InvalidateVisual();
    }

    private void Close(InfoBarCloseReason reason)
    {
        if (reason == InfoBarCloseReason.CloseButton)
        {
            CloseButtonClick?.Invoke(this, EventArgs.Empty);
        }

        if (IsOpen)
        {
            _closeReason = reason;
            try
            {
                SetCurrentValue(IsOpenProperty, false);
            }
            finally
            {
                _closeReason = InfoBarCloseReason.Programmatic;
            }
        }
    }

    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (InfoBar)d;
        if (bar._reverting)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            bar.SetCurrentValue(VisibilityProperty, Visibility.Visible);
            bar.UpdateParts();
            return;
        }

        var closing = new InfoBarClosingEventArgs(bar._closeReason);
        bar.Closing?.Invoke(bar, closing);
        if (closing.Cancel)
        {
            bar._reverting = true;
            try
            {
                bar.SetCurrentValue(IsOpenProperty, true);
            }
            finally
            {
                bar._reverting = false;
            }

            return;
        }

        bar.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        bar.Closed?.Invoke(bar, EventArgs.Empty);
    }

    /// <summary>The severity icon: a filled circle with a mark (i, check, !, x).</summary>
    internal sealed class SeverityIcon : FrameworkElement
    {
        private static readonly Geometry Info = Geometry.Parse("M10,9 L10,14.5 M10,5.8 L10,6");
        private static readonly Geometry Check = Geometry.Parse("M6,10.2 L8.8,13 L14,7.5");
        private static readonly Geometry Bang = Geometry.Parse("M10,5.5 L10,11 M10,14 L10,14.2");
        private static readonly Geometry Cross = Geometry.Parse("M7,7 L13,13 M13,7 L7,13");
        private readonly InfoBar _bar;

        public SeverityIcon(InfoBar bar)
        {
            _bar = bar;
            Width = Height = 20;
        }

        public Color Color { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            var fill = new SolidColorBrush(Color);
            var mark = new Pen(Brushes.White, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawEllipse(fill, null, new Point(10, 10), 10, 10);
            dc.DrawGeometry(null, mark, _bar.Severity switch
            {
                InfoBarSeverity.Success => Check,
                InfoBarSeverity.Warning => Bang,
                InfoBarSeverity.Error => Cross,
                _ => Info,
            });
        }
    }

    private sealed class InfoBarAutomationPeer : ModernAutomationPeer
    {
        private readonly InfoBar _bar;

        public InfoBarAutomationPeer(InfoBar owner)
            : base(owner, AutomationControlType.StatusBar) => _bar = owner;

        internal override string DefaultName => _bar.Title ?? _bar.Message;

        internal override string DefaultHelpText => _bar.Title is null ? null : _bar.Message;

        internal override string DefaultItemStatus => _bar.Severity.ToString();
    }
}
