// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Collections;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace System.Windows.Controls.Modern;

/// <summary>Where a <see cref="NotificationHost"/> stacks its notifications.</summary>
public enum NotificationPosition
{
    /// <summary>The top right corner (top left in right-to-left).</summary>
    TopRight,

    /// <summary>The top left corner.</summary>
    TopLeft,

    /// <summary>The bottom right corner.</summary>
    BottomRight,

    /// <summary>The bottom left corner.</summary>
    BottomLeft,

    /// <summary>The top, centered.</summary>
    TopCenter,

    /// <summary>The bottom, centered.</summary>
    BottomCenter,
}

/// <summary>A notification shown by a <see cref="NotificationHost"/>.</summary>
public sealed class Notification
{
    private readonly NotificationHost _host;

    /// <summary>Initializes an information without text, for an object initializer.</summary>
    public Notification()
        : this(null, null)
    {
    }

    /// <summary>
    /// Initializes a notification to show with <see cref="WindowNotificationManager.Show(Notification)"/>.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="type">The kind of message.</param>
    /// <param name="expiration">How long it is shown (null: 5 seconds; <see cref="TimeSpan.Zero"/>: until closed).</param>
    /// <param name="onClick">Called when it is clicked (it then closes).</param>
    /// <param name="onClose">Called when it closes (expired, closed, clicked).</param>
    public Notification(string title, string message, NotificationType type = NotificationType.Information, TimeSpan? expiration = null, Action onClick = null, Action onClose = null)
        : this(null, title, message, WindowNotificationManager.Severity(type), expiration ?? TimeSpan.FromSeconds(5), onClick, onClose)
    {
    }

    internal Notification(NotificationHost host, string title, string message, InfoBarSeverity severity, TimeSpan expiration, Action onClick, Action onClose)
    {
        _host = host;
        Title = title;
        Message = message;
        Severity = severity;
        Expiration = expiration;
        OnClick = onClick;
        OnClose = onClose;
    }

    /// <summary>Gets or sets the title (before it is shown).</summary>
    public string Title { get; set; }

    /// <summary>Gets or sets the message (before it is shown).</summary>
    public string Message { get; set; }

    /// <summary>Gets or sets the kind of message, as <see cref="Severity"/> (before it is shown).</summary>
    public NotificationType Type
    {
        get => Severity switch
        {
            InfoBarSeverity.Success => NotificationType.Success,
            InfoBarSeverity.Warning => NotificationType.Warning,
            InfoBarSeverity.Error => NotificationType.Error,
            _ => NotificationType.Information,
        };
        set => Severity = WindowNotificationManager.Severity(value);
    }

    /// <summary>Gets the severity.</summary>
    public InfoBarSeverity Severity { get; private set; }

    /// <summary>Gets or sets how long it is shown (<see cref="TimeSpan.Zero"/>: until closed; before it is shown).</summary>
    public TimeSpan Expiration { get; set; }

    /// <summary>Gets whether it is shown (false while queued, and after it closed).</summary>
    public bool IsShown => Card is not null;

    /// <summary>Gets whether it closed (or expired).</summary>
    public bool IsClosed { get; internal set; }

    /// <summary>Gets or sets what is called when it is clicked (it then closes).</summary>
    public Action OnClick { get; set; }

    /// <summary>Gets or sets what is called when it closes (expired, closed, clicked).</summary>
    public Action OnClose { get; set; }

    internal InfoBar Card { get; set; }

    // The host that shows a notification made with the public constructor.
    internal NotificationHost Host { get; set; }

    internal DispatcherTimer Timer { get; set; }

    /// <summary>Closes it (or removes it from the queue).</summary>
    public void Close() => (Host ?? _host)?.Close(this);
}

/// <summary>
/// A window's notifications: cards (in the <see cref="InfoBar"/> look) stacked in a corner over the content, at most
/// <see cref="MaxItems"/> at a time (the others wait in a queue), each closing after its expiration (paused while the
/// pointer is over it), on its close button, or when clicked (after its click action).
/// </summary>
/// <remarks>
/// <code language="csharp"><![CDATA[
/// NotificationHost host = NotificationHost.For(window);
/// host.Show("Saved", "The order was saved.", InfoBarSeverity.Success);
/// host.Show("Sync failed", "Tap to retry.", InfoBarSeverity.Error, TimeSpan.Zero, onClick: Retry);
/// ]]></code>
/// The host is shown over the window's content (<see cref="OverlayHost"/>, not modal: the rest of the window takes the
/// pointer as before).
/// </remarks>
[Category("Modern")]
public sealed partial class NotificationHost : FrameworkElement
{
    private static readonly DependencyProperty HostProperty = DependencyProperty.RegisterAttached(
        "Host", typeof(NotificationHost), typeof(NotificationHost), new PropertyMetadata(null));

    private readonly StackPanel _stack = new() { Width = 360 };
    private readonly List<Notification> _shown = new();
    private readonly Queue<Notification> _queue = new();
    private NotificationPosition _position = NotificationPosition.TopRight;
    private Overlay _overlay;

    private NotificationHost(DependencyObject anchor)
    {
        AddVisualChild(_stack);
        AddLogicalChild(_stack);
        Anchor = anchor;
        ApplyPosition();
    }

    /// <summary>Gets or sets where the notifications are stacked.</summary>
    public NotificationPosition Position
    {
        get => _position;
        set
        {
            _position = value;
            ApplyPosition();
        }
    }

    /// <summary>Gets or sets how many notifications are shown at a time (the others wait).</summary>
    public int MaxItems { get; set; } = 3;

    /// <summary>Gets or sets the expiration of notifications shown without one.</summary>
    public TimeSpan DefaultExpiration { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets the notifications shown, top to bottom of the stack.</summary>
    public IReadOnlyList<Notification> Shown => _shown;

    /// <summary>Gets the notifications waiting.</summary>
    public int QueuedCount => _queue.Count;

    private DependencyObject Anchor { get; }

    /// <summary>The notification host of the window <paramref name="anchor"/> is in (created on first use).</summary>
    public static NotificationHost For(DependencyObject anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        UIElement root = OverlayHost.Root(anchor) ?? throw new InvalidOperationException("The anchor is not in a window with content.");
        if (root.GetValue(HostProperty) is not NotificationHost host)
        {
            host = new NotificationHost(root);
            root.SetValue(HostProperty, host);
        }

        return host;
    }

    /// <summary>
    /// Shows a notification (or queues it while <see cref="MaxItems"/> are shown).
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="severity">The kind of message.</param>
    /// <param name="expiration">How long it is shown (null: <see cref="DefaultExpiration"/>; <see cref="TimeSpan.Zero"/>: until closed).</param>
    /// <param name="onClick">Called when it is clicked (it then closes).</param>
    /// <param name="onClose">Called when it closes (expired, closed, clicked).</param>
    public Notification Show(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational, TimeSpan? expiration = null, Action onClick = null, Action onClose = null)
    {
        var notification = new Notification(this, title, message, severity, expiration ?? DefaultExpiration, onClick, onClose);
        Add(notification);
        return notification;
    }

    /// <summary>Shows a notification made with its constructor (or queues it); one shown before is shown again.</summary>
    /// <param name="notification">The notification.</param>
    public void Show(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        notification.Close();
        notification.IsClosed = false;
        notification.Host = this;
        Add(notification);
    }

    private void Add(Notification notification)
    {
        if (_shown.Count >= Math.Max(1, MaxItems))
        {
            _queue.Enqueue(notification);
        }
        else
        {
            Display(notification);
        }
    }

    internal void Close(Notification notification)
    {
        if (notification.IsClosed)
        {
            return;
        }

        notification.IsClosed = true;
        notification.Timer?.Stop();
        if (notification.Card is { } card)
        {
            _stack.Children.Remove(card);
            notification.Card = null;
            _shown.Remove(notification);
        }
        else
        {
            var rest = _queue.Where(n => n != notification).ToList();
            _queue.Clear();
            foreach (Notification n in rest)
            {
                _queue.Enqueue(n);
            }
        }

        notification.OnClose?.Invoke();
        while (_shown.Count < Math.Max(1, MaxItems) && _queue.Count > 0)
        {
            Display(_queue.Dequeue());
        }

        if (_shown.Count == 0 && _overlay is not null)
        {
            _overlay.Close();
            _overlay = null;
        }
    }

    private void Display(Notification notification)
    {
        var card = new InfoBar
        {
            Title = notification.Title,
            Message = notification.Message,
            Severity = notification.Severity,
            IsOpen = true,
            Margin = new Thickness(0, 0, 0, 8),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.18, Direction = 270 },
            Cursor = notification.OnClick is null ? null : Cursors.Hand,
        };
        card.Closed += (s, e) => Close(notification);
        card.MouseLeftButtonUp += (s, e) =>
        {
            if (notification.OnClick is not null && !e.Handled)
            {
                e.Handled = true;
                notification.OnClick();
                Close(notification);
            }
        };
        notification.Card = card;
        bool top = _position is NotificationPosition.TopLeft or NotificationPosition.TopRight or NotificationPosition.TopCenter;
        if (top)
        {
            _stack.Children.Add(card);
            _shown.Add(notification);
        }
        else
        {
            _stack.Children.Insert(0, card);
            _shown.Insert(0, notification);
        }

        if (notification.Expiration > TimeSpan.Zero)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = notification.Expiration };
            timer.Tick += (s, e) => Close(notification);
            card.MouseEnter += (s, e) => timer.Stop();
            card.MouseLeave += (s, e) =>
            {
                if (!notification.IsClosed)
                {
                    timer.Start();
                }
            };
            notification.Timer = timer;
            timer.Start();
        }

        _overlay ??= OverlayHost.Show(Anchor, this, modal: false);
    }

    private void ApplyPosition()
    {
        HorizontalAlignment = _position switch
        {
            NotificationPosition.TopLeft or NotificationPosition.BottomLeft => HorizontalAlignment.Left,
            NotificationPosition.TopCenter or NotificationPosition.BottomCenter => HorizontalAlignment.Center,
            _ => HorizontalAlignment.Right,
        };
        VerticalAlignment = _position is NotificationPosition.BottomLeft or NotificationPosition.BottomRight or NotificationPosition.BottomCenter
            ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Margin = new Thickness(16);
    }

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _stack : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _stack }.GetEnumerator();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        _stack.Width = Math.Min(360, Math.Max(0, constraint.Width));
        _stack.Measure(constraint);
        return _stack.DesiredSize;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        _stack.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.List);
}

/// <summary>
/// A short message at the bottom of the window with an optional action (Material 3's snackbar), one at a time:
/// <see cref="Show"/> queues the next until the current one goes.
/// </summary>
/// <remarks>
/// <c>Snackbar.Show(this, "Message archived", "Undo", Undo);</c>. It goes after its duration (4 seconds; longer with an
/// action), on its action, or with <see cref="Hide"/>.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class Snackbar : Control, IThemed
{
    private static readonly DependencyProperty QueueProperty = DependencyProperty.RegisterAttached(
        "Queue", typeof(Queue<Snackbar>), typeof(Snackbar), new PropertyMetadata(null));

    private readonly Border _card = new() { CornerRadius = new CornerRadius(4), Padding = new Thickness(16, 6, 8, 6), MinHeight = 48 };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 12, 8) };
    private readonly Button _action = new() { VerticalAlignment = VerticalAlignment.Center };
    private Overlay _overlay;
    private DispatcherTimer _timer;
    private UIElement _root;

    static Snackbar()
    {
        FocusableProperty.OverrideMetadata(typeof(Snackbar), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes a new instance of the <see cref="Snackbar"/> class.</summary>
    public Snackbar()
    {
        var layout = new DockPanel();
        DockPanel.SetDock(_action, Dock.Right);
        layout.Children.Add(_action);
        layout.Children.Add(_text);
        _card.Child = layout;
        AddVisualChild(_card);
        AddLogicalChild(_card);
        _action.Click += (s, e) =>
        {
            Action?.Invoke();
            Hide();
        };
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(16, 16, 16, 24);
        MaxWidth = 560;
        MinWidth = 288;
        NavigationTheme.Watch(this);
    }

    /// <summary>Gets or sets the message.</summary>
    public string Message { get; set; }

    /// <summary>Gets or sets the action's label (null: no action).</summary>
    public string ActionText { get; set; }

    /// <summary>Gets or sets the action.</summary>
    public Action Action { get; set; }

    /// <summary>Gets or sets how long it is shown (null: 4 seconds, 8 with an action).</summary>
    public TimeSpan? Duration { get; set; }

    /// <summary>Gets whether it is shown.</summary>
    public bool IsOpen => _overlay is { IsOpen: true };

    /// <summary>Raised after it went.</summary>
    public event EventHandler Closed;

    /// <summary>Shows a snackbar in the window <paramref name="anchor"/> is in (after the one shown, if any).</summary>
    public static Snackbar Show(DependencyObject anchor, string message, string actionText = null, Action action = null, TimeSpan? duration = null)
    {
        var bar = new Snackbar { Message = message, ActionText = actionText, Action = action, Duration = duration };
        bar.ShowIn(anchor);
        return bar;
    }

    /// <summary>Shows this snackbar in the window <paramref name="anchor"/> is in (after the one shown, if any).</summary>
    public void ShowIn(DependencyObject anchor)
    {
        _root = OverlayHost.Root(anchor) ?? throw new InvalidOperationException("The anchor is not in a window with content.");
        if (_root.GetValue(QueueProperty) is not Queue<Snackbar> queue)
        {
            queue = new Queue<Snackbar>();
            _root.SetValue(QueueProperty, queue);
        }

        queue.Enqueue(this);
        if (queue.Count == 1)
        {
            Open();
        }
    }

    /// <summary>Hides it (the next queued one shows).</summary>
    public void Hide()
    {
        _timer?.Stop();
        if (_overlay is null)
        {
            return;
        }

        _overlay.Close();
        _overlay = null;
        if (_root?.GetValue(QueueProperty) is Queue<Snackbar> queue && queue.Count > 0 && queue.Peek() == this)
        {
            queue.Dequeue();
            if (queue.Count > 0)
            {
                queue.Peek().Open();
            }
        }

        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Open()
    {
        UpdateParts();
        _overlay = OverlayHost.Show(_root, this, modal: false);
        _timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = Duration ?? TimeSpan.FromSeconds(ActionText is null ? 4 : 8) };
        _timer.Tick += (s, e) => Hide();
        _timer.Start();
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
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.StatusBar);

    void IThemed.OnThemeChanged() => UpdateParts();

    private void UpdateParts()
    {
        NavigationLook look = NavigationTheme.Look(this);
        _card.Background = NavigationTheme.Brush(this, "Snackbar.Background", "#313131", "#E5E7EB");
        _card.CornerRadius = new CornerRadius(look switch { NavigationLook.Ios => 14, NavigationLook.Material => 4, _ => 6 });
        _card.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.25, Direction = 270 };
        _text.Text = Message;
        _text.Foreground = NavigationTheme.Brush(this, "Snackbar.Text", "#F3F4F6", "#1F2937");
        _text.FontSize = 14;
        _action.Content = ActionText;
        _action.Visibility = ActionText is null ? Visibility.Collapsed : Visibility.Visible;
        _action.Foreground = NavigationTheme.Brush(this, "Snackbar.Action", "#93C5FD", "#1D4ED8");
        _action.Background = Brushes.Transparent;
        _action.BorderThickness = default;
        _action.Padding = new Thickness(12, 6, 12, 6);
        _action.FontWeight = FontWeights.SemiBold;
        _action.Template = TextButtonTemplate();
        Automation.AutomationProperties.SetName(this, Message);
    }

    private static ControlTemplate TextButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        template.Seal();
        return template;
    }
}
