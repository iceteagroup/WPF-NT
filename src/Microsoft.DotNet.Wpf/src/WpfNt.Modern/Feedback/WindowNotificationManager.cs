// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;

namespace System.Windows.Controls.Modern;

/// <summary>The kind of a notification shown by a <see cref="WindowNotificationManager"/>.</summary>
public enum NotificationType
{
    /// <summary>Information.</summary>
    Information,

    /// <summary>Success.</summary>
    Success,

    /// <summary>A warning.</summary>
    Warning,

    /// <summary>An error.</summary>
    Error,
}

/// <summary>
/// A window's notifications declared in XAML (<c>&lt;m:WindowNotificationManager x:Name="Notifications" Position="TopRight" /&gt;</c>)
/// and shown from code (<c>Notifications.Show("Saved", NotificationType.Success)</c>): the API of the selector-style
/// dialects' notification manager over WPF NT's <see cref="NotificationHost"/> of the element's window.
/// </summary>
/// <remarks>The element takes no room (it is collapsed); the notifications are stacked over the window's content.</remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public sealed class WindowNotificationManager : FrameworkElement
{
    /// <summary>Where the notifications are stacked.</summary>
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(NotificationPosition), typeof(WindowNotificationManager), new PropertyMetadata(NotificationPosition.TopRight, (d, e) => ((WindowNotificationManager)d).Apply()));

    /// <summary>How many notifications are shown at a time.</summary>
    public static readonly DependencyProperty MaxItemsProperty = DependencyProperty.Register(
        nameof(MaxItems), typeof(int), typeof(WindowNotificationManager), new PropertyMetadata(3, (d, e) => ((WindowNotificationManager)d).Apply()));

    private readonly DependencyObject _anchor;

    /// <summary>Initializes a manager.</summary>
    public WindowNotificationManager()
    {
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Initializes a manager for a window, in code (it need not be in the window's content).</summary>
    /// <param name="window">The window, or an element in it.</param>
    public WindowNotificationManager(DependencyObject window)
        : this()
    {
        ArgumentNullException.ThrowIfNull(window);
        _anchor = window;
    }

    /// <summary>Gets or sets where the notifications are stacked.</summary>
    public NotificationPosition Position
    {
        get => (NotificationPosition)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>Gets or sets how many notifications are shown at a time (the others wait).</summary>
    public int MaxItems
    {
        get => (int)GetValue(MaxItemsProperty);
        set => SetValue(MaxItemsProperty, value);
    }

    /// <summary>Shows a notification (its content as the message).</summary>
    public Notification Show(object content, NotificationType type = NotificationType.Information, TimeSpan? expiration = null, Action onClick = null, Action onClose = null)
        => Show(string.Empty, content?.ToString() ?? string.Empty, type, expiration, onClick, onClose);

    /// <summary>Shows a notification with a title.</summary>
    public Notification Show(string title, string message, NotificationType type = NotificationType.Information, TimeSpan? expiration = null, Action onClick = null, Action onClose = null)
    {
        return Host().Show(title, message, Severity(type), expiration, onClick, onClose);
    }

    /// <summary>Shows a notification made with its constructor.</summary>
    /// <param name="notification">The notification.</param>
    public void Show(Notification notification) => Host().Show(notification);

    /// <summary>Closes the notifications shown.</summary>
    public void CloseAll()
    {
        if (Anchor() is null)
        {
            return;
        }

        NotificationHost host = Host();
        foreach (Notification notification in host.Shown.ToList())
        {
            notification.Close();
        }
    }

    /// <summary>A list, as the notification host it stands for (the element itself is never shown).</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.List);

    internal static InfoBarSeverity Severity(NotificationType type) => type switch
    {
        NotificationType.Success => InfoBarSeverity.Success,
        NotificationType.Warning => InfoBarSeverity.Warning,
        NotificationType.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    // The window (or the element in it) with the notifications, once it has content.
    private DependencyObject Anchor()
    {
        DependencyObject anchor = _anchor ?? Window.GetWindow(this);
        return anchor is not null && OverlayHost.Root(anchor) is not null ? anchor : null;
    }

    private NotificationHost Host()
    {
        NotificationHost host = NotificationHost.For(_anchor ?? (DependencyObject)Window.GetWindow(this) ?? this);
        host.Position = Position;
        host.MaxItems = MaxItems;
        return host;
    }

    private void Apply()
    {
        if (Anchor() is not null)
        {
            Host();
        }
    }
}
