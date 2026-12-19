// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The device modules of <see cref="IosDevice"/> as WPF calls them: on its own UI thread, while UIKit (pickers, sheets,
/// Core Location, feedback generators, <c>UIApplication</c>) belongs to the main thread. Each call goes to the main
/// thread: an asynchronous one starts there and its task completes from there, a synchronous one waits for the main
/// thread (which never waits for the UI thread). The secure storage, preferences, folders and links are thread-safe and
/// are not wrapped.
/// </summary>
internal sealed class IosMainThread
{
    private readonly IosPlatform _platform;

    internal IosMainThread(IosDevice device)
    {
        _platform = device.Platform;
        Permissions = new MainPermissions(this, device.Permissions);
        Launcher = new MainLauncher(this, device.Launcher);
        Sharing = new MainSharing(this, device.Sharing);
        Media = new MainMedia(this, device.Media);
        StatusBar = new MainStatusBar(this, device.StatusBar);
        Geolocation = new MainGeolocation(this, device.Geolocation);
        LocalNotifications = new MainNotifications(this, device.LocalNotifications);
        PushNotifications = new MainPush(this, device.PushNotifications);
        Contacts = new MainContacts(this, device.Contacts);
        Authentication = new MainAuthentication(this, device.Authentication);
        BarcodeScanner = new MainBarcodeScanner(this, device.BarcodeScanner);
        Email = new MainEmail(this, device.Email);
        Sms = new MainSms(this, device.Sms);
        PhoneDialer = new MainPhoneDialer(this, device.PhoneDialer);
        Map = new MainMap(this, device.Map);
        Vibration = new MainVibration(this, device.Vibration);
        HapticFeedback = new MainHapticFeedback(this, device.HapticFeedback);
        Sensors = new MainSensors(this, device.Sensors);
        Flashlight = new MainFlashlight(this, device.Flashlight);
        Geocoding = new MainGeocoding(this, device.Geocoding);
        AppShortcuts = new MainAppShortcuts(this, device.AppShortcuts);
    }

    internal IPlatformPermissions Permissions { get; }

    internal IPlatformLauncher Launcher { get; }

    internal IPlatformSharing Sharing { get; }

    internal IPlatformMediaPicker Media { get; }

    internal IPlatformStatusBar StatusBar { get; }

    internal IPlatformGeolocation Geolocation { get; }

    internal IPlatformLocalNotifications LocalNotifications { get; }

    internal IPushNotificationProvider PushNotifications { get; }

    internal IPlatformContacts Contacts { get; }

    internal IPlatformAuthentication Authentication { get; }

    internal IPlatformBarcodeScanner BarcodeScanner { get; }

    internal IPlatformEmail Email { get; }

    internal IPlatformSms Sms { get; }

    internal IPlatformPhoneDialer PhoneDialer { get; }

    internal IPlatformMap Map { get; }

    internal IPlatformVibration Vibration { get; }

    internal IPlatformHapticFeedback HapticFeedback { get; }

    internal IPlatformSensors Sensors { get; }

    internal IPlatformFlashlight Flashlight { get; }

    internal IPlatformGeocoding Geocoding { get; }

    internal IPlatformAppShortcuts AppShortcuts { get; }

    /// <summary>Runs <paramref name="function"/> on the main thread and waits for its result.</summary>
    private T Sync<T>(Func<T> function) => _platform.InvokeOnMainThread(function);

    /// <summary>Runs <paramref name="action"/> on the main thread and waits for it.</summary>
    private void Do(Action action) => _platform.InvokeOnMainThread(() =>
    {
        action();
        return true;
    });

    /// <summary>Starts <paramref name="start"/> on the main thread; the task completes with its task (from any thread).</summary>
    private Task<T> Async<T>(Func<Task<T>> start)
    {
        TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.RunOnMainThread(() =>
        {
            Task<T> task;
            try
            {
                task = start();
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
                return;
            }

            task.ContinueWith(
                t =>
                {
                    if (t.IsCanceled)
                    {
                        completion.TrySetCanceled();
                    }
                    else if (t.IsFaulted)
                    {
                        completion.TrySetException(t.Exception!.InnerExceptions);
                    }
                    else
                    {
                        completion.TrySetResult(t.Result);
                    }
                },
                TaskScheduler.Default);
        });
        return completion.Task;
    }

    private Task Async(Func<Task> start) => Async(async () =>
    {
        await start().ConfigureAwait(false);
        return true;
    });

    private sealed class MainPermissions(IosMainThread main, IPlatformPermissions inner) : IPlatformPermissions
    {
        public PermissionStatus Check(PermissionType permission) => main.Sync(() => inner.Check(permission));

        public Task<PermissionStatus> RequestAsync(PermissionType permission) => main.Async(() => inner.RequestAsync(permission));

        public bool ShouldShowRationale(PermissionType permission) => main.Sync(() => inner.ShouldShowRationale(permission));

        public bool OpenAppSettings() => main.Sync(inner.OpenAppSettings);
    }

    private sealed class MainLauncher(IosMainThread main, IPlatformLauncher inner) : IPlatformLauncher
    {
        public Task<bool> CanOpenAsync(Uri uri) => main.Async(() => inner.CanOpenAsync(uri));

        public Task<bool> OpenAsync(Uri uri) => main.Async(() => inner.OpenAsync(uri));

        public Task<bool> OpenFileAsync(string path, string? contentType) => main.Async(() => inner.OpenFileAsync(path, contentType));
    }

    private sealed class MainSharing(IosMainThread main, IPlatformSharing inner) : IPlatformSharing
    {
        public Task<bool> ShareAsync(PlatformShareRequest request) => main.Async(() => inner.ShareAsync(request));
    }

    private sealed class MainMedia(IosMainThread main, IPlatformMediaPicker inner) : IPlatformMediaPicker
    {
        public bool CaptureSupported => main.Sync(() => inner.CaptureSupported);

        public Task<IReadOnlyList<FileResult>?> PickAsync(PlatformMediaKind kind, int maximumCount) => main.Async(() => inner.PickAsync(kind, maximumCount));

        public Task<FileResult?> CaptureAsync(PlatformMediaKind kind) => main.Async(() => inner.CaptureAsync(kind));
    }

    private sealed class MainStatusBar(IosMainThread main, IPlatformStatusBar inner) : IPlatformStatusBar
    {
        public System.Drawing.Color BackColor
        {
            get => main.Sync(() => inner.BackColor);
            set => main.Do(() => inner.BackColor = value);
        }

        public StatusBarTextColor TextColor
        {
            get => main.Sync(() => inner.TextColor);
            set => main.Do(() => inner.TextColor = value);
        }

        public bool Visible
        {
            get => main.Sync(() => inner.Visible);
            set => main.Do(() => inner.Visible = value);
        }
    }

    private sealed class MainGeolocation(IosMainThread main, IPlatformGeolocation inner) : IPlatformGeolocation
    {
        public Location? GetLastKnownLocation() => main.Sync(inner.GetLastKnownLocation);

        public Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken) => main.Async(() => inner.GetLocationAsync(request, cancellationToken));

        public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed) => main.Sync(() => inner.StartListening(request, changed, failed));

        public void StopListening() => main.Do(inner.StopListening);
    }

    private sealed class MainNotifications(IosMainThread main, IPlatformLocalNotifications inner) : IPlatformLocalNotifications
    {
        public bool Show(PlatformNotification notification) => main.Sync(() => inner.Show(notification));

        public bool Schedule(PlatformNotification notification, DateTime when) => main.Sync(() => inner.Schedule(notification, when));

        public void Cancel(int id) => main.Do(() => inner.Cancel(id));

        public void CancelAll() => main.Do(inner.CancelAll);

        public void CreateChannel(string id, string name, bool important) => main.Do(() => inner.CreateChannel(id, name, important));
    }

    private sealed class MainPush(IosMainThread main, IPushNotificationProvider inner) : IPushNotificationProvider
    {
        public string Name => inner.Name;

        public Task<string> RegisterAsync() => main.Async(inner.RegisterAsync);

        public Task UnregisterAsync() => main.Async(inner.UnregisterAsync);
    }

    private sealed class MainContacts(IosMainThread main, IPlatformContacts inner) : IPlatformContacts
    {
        public Task<Contact?> PickContactAsync() => main.Async(inner.PickContactAsync);
    }

    private sealed class MainAuthentication(IosMainThread main, IPlatformAuthentication inner) : IPlatformAuthentication
    {
        public BiometricKind Kind => main.Sync(() => inner.Kind);

        public BiometricAvailability GetAvailability(bool allowDeviceCredential) => main.Sync(() => inner.GetAvailability(allowDeviceCredential));

        public Task<BiometricResult> AuthenticateAsync(BiometricRequest request, CancellationToken cancellationToken) => main.Async(() => inner.AuthenticateAsync(request, cancellationToken));
    }

    private sealed class MainBarcodeScanner(IosMainThread main, IPlatformBarcodeScanner inner) : IPlatformBarcodeScanner
    {
        public bool HasCamera => main.Sync(() => inner.HasCamera);

        public bool NeedsDecoder => inner.NeedsDecoder;

        public Task<BarcodeResult?> ScanAsync(PlatformBarcodeScanRequest request, CancellationToken cancellationToken) => main.Async(() => inner.ScanAsync(request, cancellationToken));

        public Task<IReadOnlyList<BarcodeResult>> DecodeImageAsync(string path, BarcodeFormat formats) => main.Async(() => inner.DecodeImageAsync(path, formats));
    }

    private sealed class MainEmail(IosMainThread main, IPlatformEmail inner) : IPlatformEmail
    {
        public bool IsComposeSupported => main.Sync(() => inner.IsComposeSupported);

        public Task<bool> ComposeAsync(EmailMessage message) => main.Async(() => inner.ComposeAsync(message));
    }

    private sealed class MainSms(IosMainThread main, IPlatformSms inner) : IPlatformSms
    {
        public bool IsComposeSupported => main.Sync(() => inner.IsComposeSupported);

        public Task<bool> ComposeAsync(SmsMessage message) => main.Async(() => inner.ComposeAsync(message));
    }

    private sealed class MainPhoneDialer(IosMainThread main, IPlatformPhoneDialer inner) : IPlatformPhoneDialer
    {
        public bool IsSupported => main.Sync(() => inner.IsSupported);

        public Task<bool> OpenAsync(string number) => main.Async(() => inner.OpenAsync(number));
    }

    private sealed class MainMap(IosMainThread main, IPlatformMap inner) : IPlatformMap
    {
        public Task<bool> OpenAsync(PlatformMapRequest request) => main.Async(() => inner.OpenAsync(request));
    }

    private sealed class MainVibration(IosMainThread main, IPlatformVibration inner) : IPlatformVibration
    {
        public bool IsSupported => main.Sync(() => inner.IsSupported);

        public void Vibrate(TimeSpan duration) => main.Do(() => inner.Vibrate(duration));

        public void Cancel() => main.Do(inner.Cancel);
    }

    private sealed class MainHapticFeedback(IosMainThread main, IPlatformHapticFeedback inner) : IPlatformHapticFeedback
    {
        public bool IsSupported => main.Sync(() => inner.IsSupported);

        public void Perform(HapticFeedbackType type) => main.Do(() => inner.Perform(type));
    }

    private sealed class MainSensors(IosMainThread main, IPlatformSensors inner) : IPlatformSensors
    {
        public bool IsSupported(SensorType sensor) => main.Sync(() => inner.IsSupported(sensor));

        public bool Start(SensorType sensor, SensorSpeed speed, Action<SensorSample> changed) => main.Sync(() => inner.Start(sensor, speed, changed));

        public void Stop(SensorType sensor) => main.Do(() => inner.Stop(sensor));
    }

    private sealed class MainFlashlight(IosMainThread main, IPlatformFlashlight inner) : IPlatformFlashlight
    {
        public bool IsSupported => main.Sync(() => inner.IsSupported);

        public bool IsOn => main.Sync(() => inner.IsOn);

        public bool Switch(bool on) => main.Sync(() => inner.Switch(on));
    }

    private sealed class MainAppShortcuts(IosMainThread main, IPlatformAppShortcuts inner) : IPlatformAppShortcuts
    {
        public bool IsSupported => inner.IsSupported;

        public IReadOnlyList<AppShortcut> Get() => main.Sync(inner.Get);

        public bool Set(IReadOnlyList<AppShortcut> shortcuts) => main.Sync(() => inner.Set(shortcuts));
    }

    private sealed class MainGeocoding(IosMainThread main, IPlatformGeocoding inner) : IPlatformGeocoding
    {
        public Task<IReadOnlyList<Location>> GetLocationsAsync(string address, CancellationToken cancellationToken) => main.Async(() => inner.GetLocationsAsync(address, cancellationToken));

        public Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(double latitude, double longitude, CancellationToken cancellationToken) => main.Async(() => inner.GetPlacemarksAsync(latitude, longitude, cancellationToken));
    }
}
