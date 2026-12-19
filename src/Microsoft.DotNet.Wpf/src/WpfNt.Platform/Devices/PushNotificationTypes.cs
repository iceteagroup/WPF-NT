// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace WpfNt.Devices;

/// <summary>
///  A push service for <c>Device.PushNotifications</c>: the platform's (<see cref="WpfNt.Platform.IPlatformDevice.PushNotifications"/>,
///  iOS APNs) or the application's (<c>Device.PushNotifications.Provider</c>, for example over Firebase Cloud
///  Messaging on Android). It reports tokens, messages and taps with <see cref="WpfNt.Platform.PlatformDeviceEvents"/>.
/// </summary>
public interface IPushNotificationProvider
{
    /// <summary>The name of the service (<c>APNs</c>, <c>FCM</c>...).</summary>
    string Name { get; }

    /// <summary>
    ///  Registers the device with the service and completes, on any thread, with its token; fails (throws) with the
    ///  reason when the registration fails.
    /// </summary>
    Task<string> RegisterAsync();

    /// <summary>Unregisters the device (deletes the token).</summary>
    Task UnregisterAsync();
}

/// <summary>A push notification or data message (<c>Device.PushNotifications</c>).</summary>
public sealed class PushNotificationMessage
{
    /// <summary>Creates a message.</summary>
    public PushNotificationMessage(string? title, string? body, IReadOnlyDictionary<string, string>? data = null, string? messageId = null, string? payload = null)
    {
        Title = title;
        Body = body;
        Data = data ?? ReadOnlyDictionary<string, string>.Empty;
        MessageId = messageId;
        Payload = payload;
    }

    /// <summary>The title shown, or <see langword="null"/> (a data-only message).</summary>
    public string? Title { get; }

    /// <summary>The text shown, or <see langword="null"/>.</summary>
    public string? Body { get; }

    /// <summary>
    ///  The custom data of the message: the keys of the payload outside <c>aps</c> on iOS (values that are not strings as
    ///  JSON), the data of an FCM message on Android.
    /// </summary>
    public IReadOnlyDictionary<string, string> Data { get; }

    /// <summary>The identifier of the message given by the service, or <see langword="null"/>.</summary>
    public string? MessageId { get; }

    /// <summary>The whole payload as JSON when the platform has one (iOS: the notification's user info), or <see langword="null"/>.</summary>
    public string? Payload { get; }

    /// <summary>Whether the message is shown to the user (has a title or a body), as opposed to a data-only message.</summary>
    public bool HasAlert => !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Body);
}

/// <summary>Provides data for <c>Device.PushNotifications.MessageReceived</c> and <c>Device.PushNotifications.NotificationTapped</c>.</summary>
public sealed class PushNotificationEventArgs : EventArgs
{
    /// <summary>Creates an instance.</summary>
    public PushNotificationEventArgs(PushNotificationMessage message, bool launched = false)
    {
        Message = message ?? throw new ArgumentNullException(nameof(message));
        Launched = launched;
    }

    /// <summary>Gets the message.</summary>
    public PushNotificationMessage Message { get; }

    /// <summary>For a tap: whether it launched the application (it was not running).</summary>
    public bool Launched { get; }

    /// <summary>The same as <see cref="PushNotificationMessage.Title"/>.</summary>
    public string? Title => Message.Title;

    /// <summary>The same as <see cref="PushNotificationMessage.Body"/>.</summary>
    public string? Body => Message.Body;

    /// <summary>The same as <see cref="PushNotificationMessage.Data"/>.</summary>
    public IReadOnlyDictionary<string, string> Data => Message.Data;
}

/// <summary>Provides data for <c>Device.PushNotifications.TokenChanged</c>.</summary>
public sealed class PushTokenChangedEventArgs : EventArgs
{
    /// <summary>Creates an instance.</summary>
    public PushTokenChangedEventArgs(string token, string? previousToken, string? service)
    {
        Token = token;
        PreviousToken = previousToken;
        Service = service;
    }

    /// <summary>The new device token (APNs: hexadecimal; FCM: the registration token).</summary>
    public string Token { get; }

    /// <summary>The token known before (also from a previous run), or <see langword="null"/>.</summary>
    public string? PreviousToken { get; }

    /// <summary>The name of the push service.</summary>
    public string? Service { get; }
}

/// <summary>Provides data for <c>Device.PushNotifications.RegistrationFailed</c>.</summary>
public sealed class PushRegistrationFailedEventArgs : EventArgs
{
    /// <summary>Creates an instance.</summary>
    public PushRegistrationFailedEventArgs(string error, string? service)
    {
        Error = error;
        Service = service;
    }

    /// <summary>The reason given by the platform (for example a missing <c>aps-environment</c> entitlement).</summary>
    public string Error { get; }

    /// <summary>The name of the push service.</summary>
    public string? Service { get; }
}
