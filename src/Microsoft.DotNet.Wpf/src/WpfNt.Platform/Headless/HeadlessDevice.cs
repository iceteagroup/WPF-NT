// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform.Headless;

/// <summary>
///  Scriptable fakes of the native device features, for tests (<see cref="HeadlessPlatform.Device"/>; <c>WpfNt.Devices.Device</c> uses it). Each picker or
///  prompt calls a handler that the test sets (the default handlers behave like a user who cancels) and records its
///  request; the stores are in memory; events are injected with <see cref="OpenLink"/>, <see cref="TapNotification"/>,
///  <see cref="HeadlessGeolocation.Move"/> and the methods of <see cref="HeadlessPushNotifications"/>.
/// </summary>
public sealed class HeadlessDevice : IPlatformDevice
{
    /// <summary>Creates an instance.</summary>
    public HeadlessDevice()
    {
        string root = Path.Combine(Path.GetTempPath(), "wpfnt-headless-device", Guid.NewGuid().ToString("N"));
        FileSystem = new HeadlessFileSystem(Path.Combine(root, "files"), Path.Combine(root, "cache"));
    }

    /// <summary>Gets the permissions.</summary>
    public HeadlessPermissions Permissions { get; } = new();

    /// <summary>Gets the launcher.</summary>
    public HeadlessLauncher Launcher { get; } = new();

    /// <summary>Gets the sharing.</summary>
    public HeadlessSharing Sharing { get; } = new();

    /// <summary>Gets the media.</summary>
    public HeadlessMediaPicker Media { get; } = new();

    /// <summary>Gets the status bar.</summary>
    public HeadlessStatusBar StatusBar { get; } = new();

    /// <summary>Gets the secure storage.</summary>
    public HeadlessSecureStorage SecureStorage { get; } = new();

    /// <summary>Gets the preferences.</summary>
    public HeadlessPreferences Preferences { get; } = new();

    /// <summary>Gets the file system.</summary>
    public HeadlessFileSystem FileSystem { get; }

    /// <summary>Gets the geolocation.</summary>
    public HeadlessGeolocation Geolocation { get; } = new();

    /// <summary>Gets the local notifications.</summary>
    public HeadlessLocalNotifications LocalNotifications { get; } = new();

    /// <summary>Gets the push notifications.</summary>
    public HeadlessPushNotifications PushNotifications { get; } = new();

    /// <summary>Gets the app links.</summary>
    public HeadlessAppLinks AppLinks { get; } = new();

    /// <summary>Gets the contacts.</summary>
    public HeadlessContacts Contacts { get; } = new();

    /// <summary>Gets the authentication.</summary>
    public HeadlessAuthentication Authentication { get; } = new();

    /// <summary>Gets the barcode scanner.</summary>
    public HeadlessBarcodeScanner BarcodeScanner { get; } = new();

    /// <summary>Gets the email.</summary>
    public HeadlessEmail Email { get; } = new();

    /// <summary>Gets the sms.</summary>
    public HeadlessSms Sms { get; } = new();

    /// <summary>Gets the phone dialer.</summary>
    public HeadlessPhoneDialer PhoneDialer { get; } = new();

    /// <summary>Gets the map.</summary>
    public HeadlessMap Map { get; } = new();

    /// <summary>Gets the vibration.</summary>
    public HeadlessVibration Vibration { get; } = new();

    /// <summary>Gets the haptic feedback.</summary>
    public HeadlessHapticFeedback HapticFeedback { get; } = new();

    /// <summary>Gets the motion and environment sensors.</summary>
    public HeadlessSensors Sensors { get; } = new();

    /// <summary>Gets the flashlight.</summary>
    public HeadlessFlashlight Flashlight { get; } = new();

    /// <summary>Gets the geocoding.</summary>
    public HeadlessGeocoding Geocoding { get; } = new();

    /// <summary>Gets the shortcuts of the application.</summary>
    public HeadlessAppShortcuts AppShortcuts { get; } = new();

    IPlatformPermissions? IPlatformDevice.Permissions => Permissions;

    IPlatformLauncher? IPlatformDevice.Launcher => Launcher;

    IPlatformSharing? IPlatformDevice.Sharing => Sharing;

    IPlatformMediaPicker? IPlatformDevice.Media => Media;

    IPlatformStatusBar? IPlatformDevice.StatusBar => StatusBar;

    IPlatformSecureStorage? IPlatformDevice.SecureStorage => SecureStorage;

    IPlatformPreferences? IPlatformDevice.Preferences => Preferences;

    IPlatformFileSystem? IPlatformDevice.FileSystem => FileSystem;

    IPlatformGeolocation? IPlatformDevice.Geolocation => Geolocation;

    IPlatformLocalNotifications? IPlatformDevice.LocalNotifications => LocalNotifications;

    IPushNotificationProvider? IPlatformDevice.PushNotifications => PushNotifications;

    IPlatformAppLinks? IPlatformDevice.AppLinks => AppLinks;

    IPlatformContacts? IPlatformDevice.Contacts => Contacts;

    IPlatformAuthentication? IPlatformDevice.Authentication => Authentication;

    IPlatformBarcodeScanner? IPlatformDevice.BarcodeScanner => BarcodeScanner;

    IPlatformEmail? IPlatformDevice.Email => Email;

    IPlatformSms? IPlatformDevice.Sms => Sms;

    IPlatformPhoneDialer? IPlatformDevice.PhoneDialer => PhoneDialer;

    IPlatformMap? IPlatformDevice.Map => Map;

    IPlatformVibration? IPlatformDevice.Vibration => Vibration;

    IPlatformHapticFeedback? IPlatformDevice.HapticFeedback => HapticFeedback;

    IPlatformSensors? IPlatformDevice.Sensors => Sensors;

    IPlatformFlashlight? IPlatformDevice.Flashlight => Flashlight;

    IPlatformGeocoding? IPlatformDevice.Geocoding => Geocoding;

    IPlatformAppShortcuts? IPlatformDevice.AppShortcuts => AppShortcuts;

    /// <summary>Simulates opening the application with a deep link.</summary>
    public void OpenLink(Uri uri) => PlatformDeviceEvents.RaiseLinkReceived(uri);

    /// <summary>Simulates a tap on a notification that was shown or scheduled.</summary>
    public void TapNotification(int id)
    {
        PlatformNotification? notification = LocalNotifications.Shown.Concat(LocalNotifications.Scheduled.Select(s => s.Notification)).LastOrDefault(n => n.Id == id);
        PlatformDeviceEvents.RaiseNotificationResponded(id, notification?.Title, notification?.Body, notification?.Data);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformPermissions"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessPermissions : IPlatformPermissions
{
    /// <summary>The current statuses (missing: <see cref="PermissionStatus.Unknown"/>).</summary>
    public Dictionary<PermissionType, PermissionStatus> Statuses { get; } = [];

    /// <summary>The answer of the user to a request (default: grants).</summary>
    public Func<PermissionType, Task<PermissionStatus>> RequestHandler { get; set; } = _ => Task.FromResult(PermissionStatus.Granted);

    /// <summary>Gets the requests.</summary>
    public List<PermissionType> Requests { get; } = [];

    /// <summary>Gets the rationale.</summary>
    public HashSet<PermissionType> Rationale { get; } = [];

    /// <summary>Gets or sets the settings opened.</summary>
    public int SettingsOpened { get; private set; }

    /// <inheritdoc/>
    public PermissionStatus Check(PermissionType permission) => Statuses.TryGetValue(permission, out PermissionStatus status) ? status : PermissionStatus.Unknown;

    /// <inheritdoc/>
    public async Task<PermissionStatus> RequestAsync(PermissionType permission)
    {
        Requests.Add(permission);
        PermissionStatus status = await RequestHandler(permission).ConfigureAwait(false);
        Statuses[permission] = status;
        return status;
    }

    /// <inheritdoc/>
    public bool ShouldShowRationale(PermissionType permission) => Rationale.Contains(permission);

    /// <inheritdoc/>
    public bool OpenAppSettings()
    {
        SettingsOpened++;
        return true;
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformLauncher"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessLauncher : IPlatformLauncher
{
    /// <summary>Gets the opened.</summary>
    public List<Uri> Opened { get; } = [];

    /// <summary>Gets the opened files.</summary>
    public List<string> OpenedFiles { get; } = [];

    /// <summary>Which links an app can open (default: http, https, mailto, tel, geo).</summary>
    public Func<Uri, bool> CanOpen { get; set; } = uri => uri.Scheme is "http" or "https" or "mailto" or "tel" or "geo";

    /// <inheritdoc/>
    public Task<bool> CanOpenAsync(Uri uri) => Task.FromResult(CanOpen(uri));

    /// <inheritdoc/>
    public Task<bool> OpenAsync(Uri uri)
    {
        if (!CanOpen(uri))
        {
            return Task.FromResult(false);
        }

        Opened.Add(uri);
        return Task.FromResult(true);
    }

    /// <inheritdoc/>
    public Task<bool> OpenFileAsync(string path, string? contentType)
    {
        OpenedFiles.Add(path);
        return Task.FromResult(File.Exists(path));
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformSharing"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessSharing : IPlatformSharing
{
    /// <summary>Gets the requests.</summary>
    public List<PlatformShareRequest> Requests { get; } = [];

    /// <summary>Gets or sets the handler.</summary>
    public Func<PlatformShareRequest, Task<bool>> Handler { get; set; } = _ => Task.FromResult(true);

    /// <inheritdoc/>
    public Task<bool> ShareAsync(PlatformShareRequest request)
    {
        Requests.Add(request);
        return Handler(request);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformMediaPicker"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessMediaPicker : IPlatformMediaPicker
{
    /// <summary>Gets or sets the capture supported.</summary>
    public bool CaptureSupported { get; set; } = true;

    /// <summary>Gets the pick requests.</summary>
    public List<(PlatformMediaKind Kind, int MaximumCount)> PickRequests { get; } = [];

    /// <summary>Gets the capture requests.</summary>
    public List<PlatformMediaKind> CaptureRequests { get; } = [];

    /// <summary>The picker (default: the user cancels).</summary>
    public Func<PlatformMediaKind, int, Task<IReadOnlyList<FileResult>?>> PickHandler { get; set; } = (_, _) => Task.FromResult<IReadOnlyList<FileResult>?>(null);

    /// <summary>The camera (default: the user cancels).</summary>
    public Func<PlatformMediaKind, Task<FileResult?>> CaptureHandler { get; set; } = _ => Task.FromResult<FileResult?>(null);

    /// <inheritdoc/>
    public Task<IReadOnlyList<FileResult>?> PickAsync(PlatformMediaKind kind, int maximumCount)
    {
        PickRequests.Add((kind, maximumCount));
        return PickHandler(kind, maximumCount);
    }

    /// <inheritdoc/>
    public Task<FileResult?> CaptureAsync(PlatformMediaKind kind)
    {
        CaptureRequests.Add(kind);
        return CaptureHandler(kind);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformStatusBar"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessStatusBar : IPlatformStatusBar
{
    /// <summary>Gets or sets the back color.</summary>
    public Color BackColor { get; set; }

    /// <summary>Gets or sets the text color.</summary>
    public StatusBarTextColor TextColor { get; set; }

    /// <summary>Gets or sets the visible.</summary>
    public bool Visible { get; set; } = true;
}

/// <summary>The scriptable fake of <see cref="IPlatformSecureStorage"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessSecureStorage : IPlatformSecureStorage
{
    /// <summary>Gets the values.</summary>
    public Dictionary<string, string> Values { get; } = [];

    /// <inheritdoc/>
    public string? Get(string key) => Values.TryGetValue(key, out string? value) ? value : null;

    /// <inheritdoc/>
    public void Set(string key, string value) => Values[key] = value;

    /// <inheritdoc/>
    public bool Remove(string key) => Values.Remove(key);

    /// <inheritdoc/>
    public void RemoveAll() => Values.Clear();
}

/// <summary>The scriptable fake of <see cref="IPlatformPreferences"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessPreferences : IPlatformPreferences
{
    /// <summary>Gets the stores.</summary>
    public Dictionary<string, Dictionary<string, string>> Stores { get; } = [];

    private Dictionary<string, string> Store(string? sharedName)
    {
        string name = sharedName ?? string.Empty;
        if (!Stores.TryGetValue(name, out Dictionary<string, string>? store))
        {
            Stores[name] = store = [];
        }

        return store;
    }

    /// <inheritdoc/>
    public string? Get(string key, string? sharedName) => Store(sharedName).TryGetValue(key, out string? value) ? value : null;

    /// <inheritdoc/>
    public void Set(string key, string? value, string? sharedName)
    {
        if (value is null)
        {
            Store(sharedName).Remove(key);
        }
        else
        {
            Store(sharedName)[key] = value;
        }
    }

    /// <inheritdoc/>
    public bool ContainsKey(string key, string? sharedName) => Store(sharedName).ContainsKey(key);

    /// <inheritdoc/>
    public void Remove(string key, string? sharedName) => Store(sharedName).Remove(key);

    /// <inheritdoc/>
    public void Clear(string? sharedName) => Store(sharedName).Clear();
}

/// <summary>The scriptable fake of <see cref="IPlatformFileSystem"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessFileSystem : IPlatformFileSystem
{
    /// <summary>Creates an instance.</summary>
    public HeadlessFileSystem(string appDataDirectory, string cacheDirectory)
    {
        AppDataDirectory = appDataDirectory;
        CacheDirectory = cacheDirectory;
    }

    /// <summary>Gets the app data directory.</summary>
    public string AppDataDirectory { get; }

    /// <summary>Gets the cache directory.</summary>
    public string CacheDirectory { get; }

    /// <summary>The packaged files (name → content).</summary>
    public Dictionary<string, byte[]> PackageFiles { get; } = [];

    /// <inheritdoc/>
    public Stream OpenAppPackageFile(string fileName)
        => PackageFiles.TryGetValue(fileName, out byte[]? content) ? new MemoryStream(content, writable: false) : throw new FileNotFoundException(fileName);

    /// <inheritdoc/>
    public bool AppPackageFileExists(string fileName) => PackageFiles.ContainsKey(fileName);
}

/// <summary>The scriptable fake of <see cref="IPlatformGeolocation"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessGeolocation : IPlatformGeolocation
{
    private Action<Location>? _changed;
    private Action<string>? _failed;

    /// <summary>The location the device reports (<see langword="null"/>: none, the request times out).</summary>
    public Location? Location { get; set; }

    /// <summary>Gets the requests.</summary>
    public List<GeolocationRequest> Requests { get; } = [];

    public bool Listening => _changed is not null;

    /// <inheritdoc/>
    public Location? GetLastKnownLocation() => Location;

    /// <inheritdoc/>
    public async Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (Location is { } location)
        {
            return location;
        }

        try
        {
            await Task.Delay(request.Timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TaskCanceledException)
        {
        }

        return null;
    }

    /// <inheritdoc/>
    public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed)
    {
        _changed = changed;
        _failed = failed;
        return true;
    }

    /// <inheritdoc/>
    public void StopListening()
    {
        _changed = null;
        _failed = null;
    }

    /// <summary>Simulates a new location (reported to the listener from another thread, like a real provider).</summary>
    public void Move(Location location)
    {
        Location = location;
        Action<Location>? changed = _changed;
        if (changed is not null)
        {
            Task.Run(() => changed(location)).Wait();
        }
    }

    /// <summary>Simulates a provider error.</summary>
    public void Fail(string error) => _failed?.Invoke(error);
}

/// <summary>The scriptable fake of <see cref="IPlatformLocalNotifications"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessLocalNotifications : IPlatformLocalNotifications
{
    /// <summary>Gets the shown.</summary>
    public List<PlatformNotification> Shown { get; } = [];

    /// <summary>Gets the scheduled.</summary>
    public List<(PlatformNotification Notification, DateTime When)> Scheduled { get; } = [];

    /// <summary>Gets the cancelled.</summary>
    public List<int> Cancelled { get; } = [];

    /// <summary>Gets the channels.</summary>
    public Dictionary<string, (string Name, bool Important)> Channels { get; } = [];

    /// <inheritdoc/>
    public bool Show(PlatformNotification notification)
    {
        Shown.Add(notification);
        PlatformDeviceEvents.RaiseNotificationPresented(notification.Id, notification.Title, notification.Body, notification.Data);
        return true;
    }

    /// <inheritdoc/>
    public bool Schedule(PlatformNotification notification, DateTime when)
    {
        Scheduled.Add((notification, when));
        return true;
    }

    /// <inheritdoc/>
    public void Cancel(int id)
    {
        Cancelled.Add(id);
        Shown.RemoveAll(n => n.Id == id);
        Scheduled.RemoveAll(s => s.Notification.Id == id);
    }

    /// <inheritdoc/>
    public void CancelAll()
    {
        Shown.Clear();
        Scheduled.Clear();
    }

    /// <inheritdoc/>
    public void CreateChannel(string id, string name, bool important) => Channels[id] = (name, important);
}

/// <summary>
///  A scriptable push service: <see cref="RegisterHandler"/> answers the registrations (default: the token
///  <see cref="Token"/>); <see cref="Receive"/>, <see cref="Tap"/>, <see cref="RefreshToken"/> and <see cref="Fail"/> inject
///  what the service would report.
/// </summary>
public sealed class HeadlessPushNotifications : IPushNotificationProvider
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = "Headless";

    /// <summary>The token the default handler registers with.</summary>
    public string Token { get; set; } = "headless-push-token";

    /// <summary>Answers <see cref="RegisterAsync"/> (throw for a failed registration).</summary>
    public Func<Task<string>>? RegisterHandler { get; set; }

    /// <summary>Gets or sets the registrations.</summary>
    public int Registrations { get; private set; }

    /// <summary>Gets or sets the unregistrations.</summary>
    public int Unregistrations { get; private set; }

    /// <inheritdoc/>
    public Task<string> RegisterAsync()
    {
        Registrations++;
        return RegisterHandler?.Invoke() ?? Task.FromResult(Token);
    }

    /// <inheritdoc/>
    public Task UnregisterAsync()
    {
        Unregistrations++;
        return Task.CompletedTask;
    }

    /// <summary>The service gives a new token.</summary>
    public void RefreshToken(string token)
    {
        Token = token;
        PlatformDeviceEvents.RaisePushTokenChanged(token);
    }

    /// <summary>The service reports a failure (for example the token could not be refreshed).</summary>
    public void Fail(string error) => PlatformDeviceEvents.RaisePushRegistrationFailed(error);

    /// <summary>A message arrives while the application runs.</summary>
    public void Receive(PushNotificationMessage message) => PlatformDeviceEvents.RaisePushMessageReceived(message);

    /// <summary>The user taps a notification (<paramref name="launched"/>: it starts the application).</summary>
    public void Tap(PushNotificationMessage message, bool launched = false) => PlatformDeviceEvents.RaisePushNotificationTapped(message, launched);
}

/// <summary>The scriptable fake of <see cref="IPlatformAppLinks"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessAppLinks : IPlatformAppLinks
{
    /// <summary>Gets or sets the launch uri.</summary>
    public Uri? LaunchUri { get; set; }
}

/// <summary>The scriptable fake of <see cref="IPlatformContacts"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessContacts : IPlatformContacts
{
    /// <summary>Gets or sets the requests.</summary>
    public int Requests { get; private set; }

    /// <summary>The picker (default: the user cancels).</summary>
    public Func<Task<Contact?>> Handler { get; set; } = () => Task.FromResult<Contact?>(null);

    /// <inheritdoc/>
    public Task<Contact?> PickContactAsync()
    {
        Requests++;
        return Handler();
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformAuthentication"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessAuthentication : IPlatformAuthentication
{
    /// <summary>Gets or sets the kind.</summary>
    public BiometricKind Kind { get; set; } = BiometricKind.Fingerprint;

    /// <summary>Gets or sets the availability.</summary>
    public BiometricAvailability Availability { get; set; } = BiometricAvailability.Available;

    /// <summary>Gets the requests.</summary>
    public List<BiometricRequest> Requests { get; } = [];

    /// <summary>
    ///  The prompt (default: succeeds when <see cref="Availability"/> is available, else reports it). The token is the
    ///  caller's: a handler that waits should observe it.
    /// </summary>
    public Func<BiometricRequest, CancellationToken, Task<BiometricResult>> Handler { get; set; }

    /// <summary>Creates an instance.</summary>
    public HeadlessAuthentication()
    {
        Handler = (_, _) => Task.FromResult(Availability switch
        {
            BiometricAvailability.Available => BiometricResult.Succeeded,
            BiometricAvailability.NotEnrolled => BiometricResult.NotEnrolled,
            BiometricAvailability.Lockout => BiometricResult.Lockout,
            _ => BiometricResult.NotAvailable,
        });
    }

    /// <inheritdoc/>
    public BiometricAvailability GetAvailability(bool allowDeviceCredential) => Availability;

    /// <inheritdoc/>
    public Task<BiometricResult> AuthenticateAsync(BiometricRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Handler(request, cancellationToken);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformBarcodeScanner"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessBarcodeScanner : IPlatformBarcodeScanner
{
    /// <summary>Gets or sets the has camera.</summary>
    public bool HasCamera { get; set; } = true;

    /// <summary>Like Android (default): the frames are decoded by the application decoder.</summary>
    public bool NeedsDecoder { get; set; } = true;

    /// <summary>Gets the requests.</summary>
    public List<PlatformBarcodeScanRequest> Requests { get; } = [];

    /// <summary>
    ///  The camera frames the scanner "sees" (default: none). With <see cref="NeedsDecoder"/>, the default handler
    ///  hands them to the request's decoder, like the Android scanner, and completes with the first code.
    /// </summary>
    public List<BarcodeLuminanceImage> Frames { get; } = [];

    /// <summary>The scanner (default: decodes <see cref="Frames"/>, else the user cancels).</summary>
    public Func<PlatformBarcodeScanRequest, CancellationToken, Task<BarcodeResult?>> Handler { get; set; }

    /// <summary>The system reader of pictures (when <see cref="NeedsDecoder"/> is false).</summary>
    public Func<string, BarcodeFormat, Task<IReadOnlyList<BarcodeResult>>> ImageHandler { get; set; } = (_, _) => Task.FromResult<IReadOnlyList<BarcodeResult>>([]);

    /// <summary>Creates an instance.</summary>
    public HeadlessBarcodeScanner()
    {
        Handler = (request, token) => Task.Run(() =>
        {
            foreach (BarcodeLuminanceImage frame in Frames)
            {
                token.ThrowIfCancellationRequested();
                if (request.Decoder?.Decode(frame, request.Formats) is { } result)
                {
                    return result;
                }
            }

            return (BarcodeResult?)null;
        });
    }

    /// <inheritdoc/>
    public Task<BarcodeResult?> ScanAsync(PlatformBarcodeScanRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Handler(request, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<BarcodeResult>> DecodeImageAsync(string path, BarcodeFormat formats) => ImageHandler(path, formats);
}

/// <summary>The scriptable fake of <see cref="IPlatformEmail"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessEmail : IPlatformEmail
{
    /// <summary>Gets or sets the is compose supported.</summary>
    public bool IsComposeSupported { get; set; } = true;

    /// <summary>Gets the messages.</summary>
    public List<EmailMessage> Messages { get; } = [];

    /// <summary>The composer (default: the message is handed over).</summary>
    public Func<EmailMessage, Task<bool>> Handler { get; set; } = _ => Task.FromResult(true);

    /// <inheritdoc/>
    public Task<bool> ComposeAsync(EmailMessage message)
    {
        Messages.Add(message);
        return Handler(message);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformSms"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessSms : IPlatformSms
{
    /// <summary>Gets or sets the is compose supported.</summary>
    public bool IsComposeSupported { get; set; } = true;

    /// <summary>Gets the messages.</summary>
    public List<SmsMessage> Messages { get; } = [];

    /// <summary>Gets or sets the handler.</summary>
    public Func<SmsMessage, Task<bool>> Handler { get; set; } = _ => Task.FromResult(true);

    /// <inheritdoc/>
    public Task<bool> ComposeAsync(SmsMessage message)
    {
        Messages.Add(message);
        return Handler(message);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformPhoneDialer"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessPhoneDialer : IPlatformPhoneDialer
{
    /// <summary>Gets or sets the is supported.</summary>
    public bool IsSupported { get; set; } = true;

    /// <summary>Gets the numbers.</summary>
    public List<string> Numbers { get; } = [];

    /// <inheritdoc/>
    public Task<bool> OpenAsync(string number)
    {
        Numbers.Add(number);
        return Task.FromResult(IsSupported);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformMap"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessMap : IPlatformMap
{
    /// <summary>Gets the requests.</summary>
    public List<PlatformMapRequest> Requests { get; } = [];

    /// <inheritdoc/>
    public Task<bool> OpenAsync(PlatformMapRequest request)
    {
        Requests.Add(request);
        return Task.FromResult(true);
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformVibration"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessVibration : IPlatformVibration
{
    /// <summary>Gets or sets the is supported.</summary>
    public bool IsSupported { get; set; } = true;

    /// <summary>Gets the vibrations.</summary>
    public List<TimeSpan> Vibrations { get; } = [];

    /// <summary>Gets or sets the cancellations.</summary>
    public int Cancellations { get; private set; }

    /// <inheritdoc/>
    public void Vibrate(TimeSpan duration) => Vibrations.Add(duration);

    /// <inheritdoc/>
    public void Cancel() => Cancellations++;
}

/// <summary>The scriptable fake of <see cref="IPlatformHapticFeedback"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessHapticFeedback : IPlatformHapticFeedback
{
    /// <summary>Gets or sets the is supported.</summary>
    public bool IsSupported { get; set; } = true;

    /// <summary>Gets the performed.</summary>
    public List<HapticFeedbackType> Performed { get; } = [];

    /// <inheritdoc/>
    public void Perform(HapticFeedbackType type) => Performed.Add(type);
}
