// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform;

/// <summary>
///  Optional platform capability: the native device features of a mobile platform (system pickers and sheets,
///  permissions, sensors, OS services), exposed to applications by <c>WpfNt.Devices.Device</c> (PresentationFramework). A
///  platform returns it from <see cref="IPlatform.Device"/>; each module is <see langword="null"/> when the platform does
///  not have it (the defaults), and <c>Device</c> then reports the module as unsupported or uses a desktop fallback. A
///  platform that shows the application in a web page (<see cref="IPlatform.Browser"/>) gets the page's modules without
///  implementing it (<see cref="PlatformServices.Device"/>).
/// </summary>
/// <remarks>
///  <para>
///  Threading: the members are called on a WPF UI thread. Asynchronous members must not block it: they start
///  the native work (on the platform's own main thread, for example the Android main thread) and complete their task
///  from any thread; <c>Device</c> resumes the caller on its UI thread. A user cancellation completes the task
///  with <see langword="null"/>/<see langword="false"/> (or cancels it), never with an exception.
///  </para>
///  <para>
///  Unsolicited events (a deep link, a tapped notification) are reported with <see cref="PlatformDeviceEvents"/>.
///  </para>
/// </remarks>
public interface IPlatformDevice
{
    /// <summary>Runtime permissions (<c>Device.Permissions</c>).</summary>
    IPlatformPermissions? Permissions => null;

    /// <summary>Opening URLs and other apps (<c>Device.Launcher</c>). Without it, the shell opens the link.</summary>
    IPlatformLauncher? Launcher => null;

    /// <summary>The share sheet (<c>Device.Sharing</c>).</summary>
    IPlatformSharing? Sharing => null;

    /// <summary>Photo/video pickers and camera capture (<c>Device.Media</c>).</summary>
    IPlatformMediaPicker? Media => null;

    /// <summary>The status bar (<c>Device.StatusBar</c>).</summary>
    IPlatformStatusBar? StatusBar => null;

    /// <summary>Encrypted key/value storage (<c>Device.SecureStorage</c>).</summary>
    IPlatformSecureStorage? SecureStorage => null;

    /// <summary>Application preferences (<c>Device.Preferences</c>). Without it, a JSON file is used.</summary>
    IPlatformPreferences? Preferences => null;

    /// <summary>The application's folders and packaged files (<c>Device.FileSystem</c>). Without it, the standard folders are used.</summary>
    IPlatformFileSystem? FileSystem => null;

    /// <summary>Location (<c>Device.Geolocation</c>).</summary>
    IPlatformGeolocation? Geolocation => null;

    /// <summary>Local notifications (<c>Device.LocalNotification</c>).</summary>
    IPlatformLocalNotifications? LocalNotifications => null;

    /// <summary>
    ///  The platform's push service (<c>Device.PushNotifications</c>; iOS: APNs). The application can set another
    ///  one (<c>Device.PushNotifications.Provider</c>).
    /// </summary>
    IPushNotificationProvider? PushNotifications => null;

    /// <summary>Deep links (<c>Device.AppLinks</c>).</summary>
    IPlatformAppLinks? AppLinks => null;

    /// <summary>
    ///  The system date and time pickers, for <c>DatePicker</c> and <c>TimePicker</c> (Android's dialogs, iOS's
    ///  <c>UIDatePicker</c>, a phone or tablet browser's own); null where the drawn calendar and clock are used (a
    ///  desktop, a desktop browser). <see cref="NativeUI.DateTimePicker"/> set to <see cref="NativeUIMode.Nt"/> keeps
    ///  the drawn ones everywhere.
    /// </summary>
    IPlatformDateTimePicker? DateTimePicker => null;

    /// <summary>The contact picker (<c>Device.Contacts</c>).</summary>
    IPlatformContacts? Contacts => null;

    /// <summary>Biometric authentication (<c>Device.Authentication</c>).</summary>
    IPlatformAuthentication? Authentication => null;

    /// <summary>The barcode scanner (<c>Device.BarcodeScanner</c>).</summary>
    IPlatformBarcodeScanner? BarcodeScanner => null;

    /// <summary>The e-mail composer (<c>Device.Email</c>). Without it, a <c>mailto:</c> link is opened.</summary>
    IPlatformEmail? Email => null;

    /// <summary>The text message composer (<c>Device.Sms</c>).</summary>
    IPlatformSms? Sms => null;

    /// <summary>The phone dialer (<c>Device.PhoneDialer</c>). Without it, a <c>tel:</c> link is opened.</summary>
    IPlatformPhoneDialer? PhoneDialer => null;

    /// <summary>The map application (<c>Device.Map</c>). Without it, a map web page is opened.</summary>
    IPlatformMap? Map => null;

    /// <summary>The vibration motor (<c>Device.Vibration</c>).</summary>
    IPlatformVibration? Vibration => null;

    /// <summary>Haptic feedback (<c>Device.HapticFeedback</c>).</summary>
    IPlatformHapticFeedback? HapticFeedback => null;

    /// <summary>
    ///  The motion and environment sensors (<c>Device.Accelerometer</c>, <c>Device.Gyroscope</c>, <c>Device.Magnetometer</c>,
    ///  <c>Device.Compass</c>, <c>Device.Barometer</c>, <c>Device.OrientationSensor</c>).
    /// </summary>
    IPlatformSensors? Sensors => null;

    /// <summary>The flashlight (<c>Device.Flashlight</c>).</summary>
    IPlatformFlashlight? Flashlight => null;

    /// <summary>Geocoding (<c>Device.Geocoding</c>). The application can set its own service instead.</summary>
    IPlatformGeocoding? Geocoding => null;

    /// <summary>The shortcuts of the application on the home screen (<c>Device.AppShortcuts</c>).</summary>
    IPlatformAppShortcuts? AppShortcuts => null;

    /// <summary>The on-device language model (<c>Device.AI</c>).</summary>
    IPlatformAI? AI => null;
}

/// <summary>Runtime permissions. See <c>Device.Permissions</c>.</summary>
public interface IPlatformPermissions
{
    /// <summary>The current status of a permission, without asking the user.</summary>
    PermissionStatus Check(PermissionType permission);

    /// <summary>Shows the system permission prompt (if needed) and completes with the resulting status.</summary>
    Task<PermissionStatus> RequestAsync(PermissionType permission);

    /// <summary>Whether the application should explain why it needs the permission before requesting it.</summary>
    bool ShouldShowRationale(PermissionType permission);

    /// <summary>Opens the settings page of the application. Returns whether it could be opened.</summary>
    bool OpenAppSettings();
}

/// <summary>Opening URLs and other apps. See <c>Device.Launcher</c>.</summary>
public interface IPlatformLauncher
{
    /// <summary>Whether an app can open the link.</summary>
    Task<bool> CanOpenAsync(Uri uri);

    /// <summary>Opens the link with the app that handles it. Completes with whether an app was found.</summary>
    Task<bool> OpenAsync(Uri uri);

    /// <summary>Opens a local file with the app associated with its type.</summary>
    Task<bool> OpenFileAsync(string path, string? contentType);
}

/// <summary>What to share with <see cref="IPlatformSharing"/>.</summary>
public sealed class PlatformShareRequest
{
    /// <summary>The title of the share sheet (and the subject, for apps that use one).</summary>
    public string? Title { get; init; }

    /// <summary>Gets the text.</summary>
    public string? Text { get; init; }

    /// <summary>Gets the uri.</summary>
    public Uri? Uri { get; init; }

    /// <summary>Local files to share, with their content type (or <see langword="null"/> to infer it from the extension).</summary>
    public IReadOnlyList<(string Path, string? ContentType)> Files { get; init; } = [];
}

/// <summary>The share sheet. See <c>Device.Sharing</c>.</summary>
public interface IPlatformSharing
{
    /// <summary>Shows the share sheet. Completes with whether it was shown.</summary>
    Task<bool> ShareAsync(PlatformShareRequest request);
}

/// <summary>Kinds of media for <see cref="IPlatformMediaPicker"/>.</summary>
[Flags]
public enum PlatformMediaKind
{
    /// <summary>Photo.</summary>
    Photo = 1,
    /// <summary>Video.</summary>
    Video = 2,
}

/// <summary>Photo/video pickers and the camera. See <c>Device.Media</c>.</summary>
public interface IPlatformMediaPicker
{
    /// <summary>Whether the device has a camera app that can capture photos and videos.</summary>
    bool CaptureSupported { get; }

    /// <summary>
    ///  Shows the system photo/video picker. Completes with the chosen files (copied to local paths), or
    ///  <see langword="null"/> when the user cancelled.
    /// </summary>
    Task<IReadOnlyList<FileResult>?> PickAsync(PlatformMediaKind kind, int maximumCount);

    /// <summary>Opens the camera. Completes with the captured file, or <see langword="null"/> when the user cancelled.</summary>
    Task<FileResult?> CaptureAsync(PlatformMediaKind kind);
}

/// <summary>The system date and time pickers. See <see cref="IPlatformDevice.DateTimePicker"/>.</summary>
public interface IPlatformDateTimePicker
{
    /// <summary>Shows the date picker. Completes with the chosen date, or <see langword="null"/> when cancelled.</summary>
    Task<DateTime?> PickDateAsync(DateTime value, DateTime minimum, DateTime maximum);

    /// <summary>Shows the time picker. Completes with the chosen time of day, or <see langword="null"/> when cancelled.</summary>
    Task<TimeSpan?> PickTimeAsync(TimeSpan value, bool is24Hour);
}

/// <summary>The status bar. See <c>Device.StatusBar</c>.</summary>
public interface IPlatformStatusBar
{
    /// <summary>Gets or sets the color behind the status bar; <see cref="Color.Empty"/>: the default (the window's background).</summary>
    Color BackColor { get; set; }

    /// <summary>Gets or sets the color of the icons and text of the status bar.</summary>
    StatusBarTextColor TextColor { get; set; }

    /// <summary>Gets or sets whether the status bar is shown.</summary>
    bool Visible { get; set; }
}

/// <summary>Encrypted key/value storage. See <c>Device.SecureStorage</c>.</summary>
public interface IPlatformSecureStorage
{
    /// <summary>The value stored under the key, or <see langword="null"/>.</summary>
    string? Get(string key);

    /// <summary>Stores a value under the key.</summary>
    void Set(string key, string value);

    /// <summary>Removes the value of the key. Returns whether there was one.</summary>
    bool Remove(string key);

    /// <summary>Removes all the values.</summary>
    void RemoveAll();
}

/// <summary>
///  Application preferences, stored as invariant strings (<c>Device.Preferences</c> converts the values).
///  The <c>sharedName</c> of a member selects a named store (<see langword="null"/>: the default one).
/// </summary>
public interface IPlatformPreferences
{
    /// <summary>The value of the key, or <see langword="null"/>.</summary>
    string? Get(string key, string? sharedName);

    /// <summary>Stores a value (<see langword="null"/> removes the key).</summary>
    void Set(string key, string? value, string? sharedName);

    /// <summary>Whether a value is stored under the key.</summary>
    bool ContainsKey(string key, string? sharedName);

    /// <summary>Removes the value of the key.</summary>
    void Remove(string key, string? sharedName);

    /// <summary>Removes all the values of the store.</summary>
    void Clear(string? sharedName);
}

/// <summary>The application's folders and packaged files. See <c>Device.FileSystem</c>.</summary>
public interface IPlatformFileSystem
{
    /// <summary>The private folder of the application for data that is kept (backed up).</summary>
    string AppDataDirectory { get; }

    /// <summary>The private folder for data that the system may delete.</summary>
    string CacheDirectory { get; }

    /// <summary>Opens a file packaged with the application (an Android asset, an iOS bundle resource).</summary>
    Stream OpenAppPackageFile(string fileName);

    /// <summary>Whether a file is packaged with the application.</summary>
    bool AppPackageFileExists(string fileName);
}

/// <summary>Location. See <c>Device.Geolocation</c>. Callers check the location permission first.</summary>
public interface IPlatformGeolocation
{
    /// <summary>The last known location, without waiting, or <see langword="null"/>.</summary>
    Location? GetLastKnownLocation();

    /// <summary>A current location. Completes with <see langword="null"/> on timeout or cancellation.</summary>
    Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken);

    /// <summary>
    ///  Starts listening for location changes. <paramref name="changed"/> and <paramref name="failed"/> may be called
    ///  on any thread. Returns whether listening started.
    /// </summary>
    bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed);

    /// <summary>Stops listening.</summary>
    void StopListening();
}

/// <summary>A notification for <see cref="IPlatformLocalNotifications"/>.</summary>
public sealed class PlatformNotification
{
    /// <summary>Gets the id.</summary>
    public int Id { get; init; }

    /// <summary>Gets the title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the body.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Application data returned with the tap (<see cref="LocalNotificationEventArgs.Data"/>).</summary>
    public string? Data { get; init; }

    /// <summary>The badge number, or -1 for none.</summary>
    public int Badge { get; init; } = -1;

    /// <summary>The notification channel (Android 8+), or <see langword="null"/> for the default channel.</summary>
    public string? ChannelId { get; init; }
}

/// <summary>
///  Local notifications. A tap on one reaches the application with
///  <see cref="PlatformDeviceEvents.RaiseNotificationResponded"/>. See <c>Device.LocalNotification</c>.
/// </summary>
public interface IPlatformLocalNotifications
{
    /// <summary>Shows the notification now. Returns whether it was posted (notifications may be disabled).</summary>
    bool Show(PlatformNotification notification);

    /// <summary>Shows the notification at <paramref name="when"/> (local time), even if the application is not running.</summary>
    bool Schedule(PlatformNotification notification, DateTime when);

    /// <summary>Removes a shown notification or cancels a scheduled one.</summary>
    void Cancel(int id);

    /// <summary>Removes all the notifications of the application and cancels the scheduled ones.</summary>
    void CancelAll();

    /// <summary>Creates (or updates) a notification channel (Android 8+; ignored elsewhere).</summary>
    void CreateChannel(string id, string name, bool important);
}

/// <summary>Deep links: the platform reports links with <see cref="PlatformDeviceEvents.RaiseLinkReceived"/>.</summary>
public interface IPlatformAppLinks
{
    /// <summary>The link that launched the application, or <see langword="null"/>.</summary>
    Uri? LaunchUri { get; }
}

/// <summary>The contact picker. See <c>Device.Contacts</c>.</summary>
public interface IPlatformContacts
{
    /// <summary>Shows the system contact picker. Completes with the chosen contact, or <see langword="null"/> when cancelled.</summary>
    Task<Contact?> PickContactAsync();
}

/// <summary>Biometric authentication. See <c>Device.Authentication</c>.</summary>
public interface IPlatformAuthentication
{
    /// <summary>The kind of biometric sensor (also when nothing is enrolled).</summary>
    BiometricKind Kind { get; }

    /// <summary>Whether biometrics can be used now.</summary>
    BiometricAvailability GetAvailability(bool allowDeviceCredential);

    /// <summary>
    ///  Shows the biometric prompt. Completes with the result (<see cref="BiometricResult.Canceled"/> when
    ///  <paramref name="cancellationToken"/> dismisses it).
    /// </summary>
    Task<BiometricResult> AuthenticateAsync(BiometricRequest request, CancellationToken cancellationToken);
}

/// <summary>A scan request for <see cref="IPlatformBarcodeScanner"/>.</summary>
public sealed class PlatformBarcodeScanRequest
{
    /// <summary>Gets the formats.</summary>
    public BarcodeFormat Formats { get; init; } = BarcodeFormat.All;

    /// <summary>A hint shown in the scanner (for example "Scan the QR code of the ticket").</summary>
    public string? Prompt { get; init; }

    /// <summary>The decoder registered by the application (<c>Device.BarcodeScanner.Decoder</c>), if any.</summary>
    public IBarcodeDecoder? Decoder { get; init; }
}

/// <summary>
///  The barcode scanner: a camera preview of the system (iOS VisionKit or AVFoundation) or of the platform package
///  (Android Camera2) that decodes the frames with the system reader or with the application's
///  <see cref="IBarcodeDecoder"/>. See <c>Device.BarcodeScanner</c>.
/// </summary>
public interface IPlatformBarcodeScanner
{
    /// <summary>Whether the device has a camera the scanner can use.</summary>
    bool HasCamera { get; }

    /// <summary>
    ///  Whether the platform has no barcode reader of its own: scanning needs an application decoder
    ///  (<see cref="PlatformBarcodeScanRequest.Decoder"/>), and <see cref="DecodeImageAsync"/> is not called (the
    ///  decoder reads the pictures).
    /// </summary>
    bool NeedsDecoder { get; }

    /// <summary>Shows the scanner. Completes with the first code read, or <see langword="null"/> when cancelled.</summary>
    Task<BarcodeResult?> ScanAsync(PlatformBarcodeScanRequest request, CancellationToken cancellationToken);

    /// <summary>Reads the codes of a picture with the system reader (platforms that have one).</summary>
    Task<IReadOnlyList<BarcodeResult>> DecodeImageAsync(string path, BarcodeFormat formats);
}

/// <summary>The e-mail composer. See <c>Device.Email</c>.</summary>
public interface IPlatformEmail
{
    /// <summary>Whether an e-mail can be composed (a mail account or a mail app).</summary>
    bool IsComposeSupported { get; }

    /// <summary>
    ///  Shows the composer with <paramref name="message"/>. Completes with <see langword="true"/> when the message was
    ///  handed to the composer (iOS: sent or saved as a draft; Android: a mail app was opened).
    /// </summary>
    Task<bool> ComposeAsync(EmailMessage message);
}

/// <summary>The text message composer. See <c>Device.Sms</c>.</summary>
public interface IPlatformSms
{
    /// <summary>Gets whether a text message can be composed now.</summary>
    bool IsComposeSupported { get; }

    /// <summary>Shows the composer. Completes like <see cref="IPlatformEmail.ComposeAsync"/>.</summary>
    Task<bool> ComposeAsync(SmsMessage message);
}

/// <summary>The phone dialer. See <c>Device.PhoneDialer</c>.</summary>
public interface IPlatformPhoneDialer
{
    /// <summary>Whether the device can place calls (a dialer app).</summary>
    bool IsSupported { get; }

    /// <summary>Opens the dialer with <paramref name="number"/> (the user starts the call). Completes with whether it opened.</summary>
    Task<bool> OpenAsync(string number);
}

/// <summary>A place to show with <see cref="IPlatformMap"/>: coordinates or an address.</summary>
public sealed class PlatformMapRequest
{
    /// <summary>Gets the latitude.</summary>
    public double? Latitude { get; init; }

    /// <summary>Gets the longitude.</summary>
    public double? Longitude { get; init; }

    /// <summary>The address when there are no coordinates.</summary>
    public string? Address { get; init; }

    /// <summary>Gets the name.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the navigation mode.</summary>
    public NavigationMode NavigationMode { get; init; }

    /// <summary>Whether the request has coordinates.</summary>
    public bool HasCoordinates => Latitude is not null && Longitude is not null;
}

/// <summary>The map application. See <c>Device.Map</c>.</summary>
public interface IPlatformMap
{
    /// <summary>Opens the map application at the place (or with directions to it). Completes with whether it opened.</summary>
    Task<bool> OpenAsync(PlatformMapRequest request);
}

/// <summary>The vibration motor. See <c>Device.Vibration</c>.</summary>
public interface IPlatformVibration
{
    /// <summary>Gets whether the device can vibrate.</summary>
    bool IsSupported { get; }

    /// <summary>Vibrates for a time.</summary>
    void Vibrate(TimeSpan duration);

    /// <summary>Stops the vibration.</summary>
    void Cancel();
}

/// <summary>Haptic feedback. See <c>Device.HapticFeedback</c>.</summary>
public interface IPlatformHapticFeedback
{
    /// <summary>Gets whether the device has haptic feedback.</summary>
    bool IsSupported { get; }

    /// <summary>Performs haptic feedback of a kind.</summary>
    void Perform(HapticFeedbackType type);
}


/// <summary>
///  Events that the native side reports to <c>WpfNt.Devices.Device</c>: deep links, notification taps, push messages and
///  tokens. Callable from any thread, also before the application uses <c>Device</c> or has a UI thread: the events are
///  kept until then, and raised on the UI thread.
/// </summary>
public static class PlatformDeviceEvents
{
    // The events reported before Device received them (bounded: an application that never uses Device keeps few).
    private const int MaxPending = 256;
    private static readonly Queue<Action<IDeviceEventSink>> s_pending = new();
    private static readonly object s_lock = new();
    private static IDeviceEventSink? s_sink;

    /// <summary>The application was opened with a link (a deep link, while running or at launch).</summary>
    public static void RaiseLinkReceived(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Deliver(sink => sink.LinkReceived(uri));
    }

    /// <summary>
    ///  The user picked a shortcut of the application on the home screen (<paramref name="launched"/>: it started the
    ///  application).
    /// </summary>
    public static void RaiseAppShortcutActivated(string id, bool launched = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        Deliver(sink => sink.AppShortcutActivated(new AppShortcutActivatedEventArgs(id, launched)));
    }

    /// <summary>The user tapped a notification of the application.</summary>
    public static void RaiseNotificationResponded(int id, string? title, string? body, string? data)
        => Deliver(sink => sink.NotificationResponded(new LocalNotificationEventArgs(id, title ?? string.Empty, body ?? string.Empty, data)));

    /// <summary>A notification of the application was shown while it runs.</summary>
    public static void RaiseNotificationPresented(int id, string? title, string? body, string? data)
        => Deliver(sink => sink.NotificationPresented(new LocalNotificationEventArgs(id, title ?? string.Empty, body ?? string.Empty, data)));

    /// <summary>
    ///  The push service gave a device token (registration or refresh; <c>Device.PushNotifications.TokenChanged</c> is
    ///  raised when it differs from the known one).
    /// </summary>
    public static void RaisePushTokenChanged(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        Deliver(sink => sink.PushTokenChanged(token));
    }

    /// <summary>The registration with the push service failed, or the token could not be refreshed.</summary>
    public static void RaisePushRegistrationFailed(string error)
        => Deliver(sink => sink.PushRegistrationFailed(error ?? string.Empty));

    /// <summary>A push notification or data message was received while the application runs.</summary>
    public static void RaisePushMessageReceived(PushNotificationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Deliver(sink => sink.PushMessageReceived(new PushNotificationEventArgs(message)));
    }

    /// <summary>The user tapped a push notification (<paramref name="launched"/>: the tap started the application).</summary>
    public static void RaisePushNotificationTapped(PushNotificationMessage message, bool launched = false)
    {
        ArgumentNullException.ThrowIfNull(message);
        Deliver(sink => sink.PushNotificationTapped(new PushNotificationEventArgs(message, launched)));
    }

    /// <summary>
    ///  Called by <c>Device</c> when it is first used (on its UI thread): it receives the events from now on, and those
    ///  reported before. A sink posts them to its UI thread.
    /// </summary>
    internal static void Attach(IDeviceEventSink sink)
    {
        Action<IDeviceEventSink>[] pending;
        lock (s_lock)
        {
            s_sink = sink;
            pending = [.. s_pending];
            s_pending.Clear();
        }

        foreach (Action<IDeviceEventSink> action in pending)
        {
            action(sink);
        }
    }

    private static void Deliver(Action<IDeviceEventSink> action)
    {
        IDeviceEventSink? sink;
        lock (s_lock)
        {
            sink = s_sink;
            if (sink is null)
            {
                if (s_pending.Count >= MaxPending)
                {
                    s_pending.Dequeue();
                }

                s_pending.Enqueue(action);
                return;
            }
        }

        action(sink);
    }
}

/// <summary>Receives <see cref="PlatformDeviceEvents"/> (<c>WpfNt.Devices.Device</c>), from any thread.</summary>
internal interface IDeviceEventSink
{
    void LinkReceived(Uri uri);

    void AppShortcutActivated(AppShortcutActivatedEventArgs e);

    void NotificationResponded(LocalNotificationEventArgs e);

    void NotificationPresented(LocalNotificationEventArgs e);

    void PushTokenChanged(string token);

    void PushRegistrationFailed(string error);

    void PushMessageReceived(PushNotificationEventArgs e);

    void PushNotificationTapped(PushNotificationEventArgs e);
}
