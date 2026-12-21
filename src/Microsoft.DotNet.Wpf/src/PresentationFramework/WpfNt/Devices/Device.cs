// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.ComponentModel;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>
/// The native features of the device: system pickers and sheets, permissions, location, notifications, secure
/// storage... One module per area, with the module and member names of Wisej.NET Hybrid (<c>Wisej.Hybrid.Device</c>)
/// and WinForms-NT (<c>System.Windows.Forms.Devices.Device</c>), so that code moves between them unchanged.
/// </summary>
/// <remarks>
/// <para>
/// The modules are implemented by the platform (<see cref="IPlatform.Device"/>: the Android and iOS backends; in a web
/// page, the browser and remote backends, the page's own: links, the share sheet, the location, vibration, preferences in
/// the browser's storage, text messages). On a platform without a module, its <c>IsSupported</c> is
/// <see langword="false"/> and its action methods throw <see cref="PlatformNotSupportedException"/>, except where a
/// desktop fallback exists: <see cref="Launcher"/> (the shell), <see cref="FileSystem"/> (the standard folders),
/// <see cref="Preferences"/> (a JSON file), <see cref="Permissions"/> (reports <see cref="PermissionStatus.Unknown"/>),
/// <see cref="StatusBar"/> (keeps its values), <see cref="AppLinks"/> (no link), <see cref="Email"/>,
/// <see cref="PhoneDialer"/> and <see cref="Map"/> (<c>mailto:</c>, <c>tel:</c> and map web links opened by the shell),
/// <see cref="Authentication"/> (reports <see cref="BiometricAvailability.NotAvailable"/>) and
/// <see cref="DeviceBarcodeScanner.DecodeImageAsync"/> (with an application decoder).
/// </para>
/// <para>
/// Asynchronous methods never block the UI thread and complete in the synchronization context of their caller (the
/// dispatcher of the UI thread that called them, as an <see langword="await"/> continues); a user cancellation completes
/// them with <see langword="null"/> or <see langword="false"/>, not with an exception. The
/// synchronous variants that wait for the user (<see cref="DevicePermissions.Request"/>,
/// <see cref="DeviceGeolocation.GetLocation"/>...) run a nested dispatcher frame like <see cref="Window.ShowDialog"/>
/// (where blocking calls are not supported, a web page without JavaScript Promise Integration, they throw
/// <see cref="PlatformNotSupportedException"/>: use the asynchronous ones). Events are raised on the application's UI
/// thread.
/// </para>
/// <para>
/// The types the platform backends share with the modules (<see cref="Location"/>, <see cref="PermissionStatus"/>,
/// <see cref="FileResult"/>...) are in the same namespace, in <c>WpfNt.Platform.dll</c>, which is not CLS-compliant (nor,
/// therefore, are the modules).
/// </para>
/// </remarks>
[CLSCompliant(false)]
public static class Device
{
    private static DevicePermissions? s_permissions;
    private static DeviceLauncher? s_launcher;
    private static DeviceSharing? s_sharing;
    private static DeviceMedia? s_media;
    private static DeviceStatusBar? s_statusBar;
    private static DeviceSecureStorage? s_secureStorage;
    private static DevicePreferences? s_preferences;
    private static DeviceFileSystem? s_fileSystem;
    private static DeviceGeolocation? s_geolocation;
    private static DeviceLocalNotification? s_localNotification;
    private static DevicePushNotifications? s_pushNotifications;
    private static DeviceAppLinks? s_appLinks;
    private static DeviceContacts? s_contacts;
    private static DeviceAuthentication? s_authentication;
    private static DeviceBarcodeScanner? s_barcodeScanner;
    private static DeviceEmail? s_email;
    private static DeviceSms? s_sms;
    private static DevicePhoneDialer? s_phoneDialer;
    private static DeviceMap? s_map;
    private static DeviceVibration? s_vibration;
    private static DeviceHapticFeedback? s_hapticFeedback;
    private static DeviceAccelerometer? s_accelerometer;
    private static DeviceSensor<GyroscopeReading>? s_gyroscope;
    private static DeviceSensor<MagnetometerReading>? s_magnetometer;
    private static DeviceCompass? s_compass;
    private static DeviceSensor<BarometerReading>? s_barometer;
    private static DeviceSensor<OrientationReading>? s_orientationSensor;
    private static DeviceFlashlight? s_flashlight;
    private static DeviceGeocoding? s_geocoding;
    private static DeviceAppShortcuts? s_appShortcuts;
    private static DeviceAI? s_ai;
    private static Dispatcher? s_dispatcher;

    static Device()
    {
        s_dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
        PlatformDeviceEvents.Attach(new EventSink());
    }

    /// <summary>
    /// Gets whether the application runs on a platform with native device features (a mobile platform, or a web page),
    /// as Wisej.NET Hybrid's <c>Device.Valid</c> tells whether the application runs in the mobile container.
    /// </summary>
    public static bool Valid => Native is not null;

    /// <summary>Gets the runtime permissions: check, request, rationale, app settings.</summary>
    public static DevicePermissions Permissions => s_permissions ??= new();

    /// <summary>Gets the opening of URLs and other apps.</summary>
    public static DeviceLauncher Launcher => s_launcher ??= new();

    /// <summary>Gets the share sheet: text, links and files.</summary>
    public static DeviceSharing Sharing => s_sharing ??= new();

    /// <summary>Gets the same as <see cref="Sharing"/>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static DeviceSharing Share => Sharing;

    /// <summary>Gets the photo and video pickers, camera capture.</summary>
    public static DeviceMedia Media => s_media ??= new();

    /// <summary>Gets the status bar: color, icons, visibility.</summary>
    public static DeviceStatusBar StatusBar => s_statusBar ??= new();

    /// <summary>Gets the encrypted key/value storage for secrets.</summary>
    public static DeviceSecureStorage SecureStorage => s_secureStorage ??= new();

    /// <summary>Gets the application preferences (settings).</summary>
    public static DevicePreferences Preferences => s_preferences ??= new();

    /// <summary>Gets the application folders and packaged files.</summary>
    public static DeviceFileSystem FileSystem => s_fileSystem ??= new();

    /// <summary>Gets the location of the device.</summary>
    public static DeviceGeolocation Geolocation => s_geolocation ??= new();

    /// <summary>Gets the local notifications.</summary>
    public static DeviceLocalNotification LocalNotification => s_localNotification ??= new();

    /// <summary>Gets the remote (push) notifications: registration, device token, received and tapped notifications.</summary>
    public static DevicePushNotifications PushNotifications => s_pushNotifications ??= new();

    /// <summary>Gets the deep links.</summary>
    public static DeviceAppLinks AppLinks => s_appLinks ??= new();

    /// <summary>Gets the contact picker.</summary>
    public static DeviceContacts Contacts => s_contacts ??= new();

    /// <summary>Gets the biometric authentication (fingerprint, face).</summary>
    public static DeviceAuthentication Authentication => s_authentication ??= new();

    /// <summary>Gets the barcode and QR code scanner.</summary>
    public static DeviceBarcodeScanner BarcodeScanner => s_barcodeScanner ??= new();

    /// <summary>Gets the e-mail composer.</summary>
    public static DeviceEmail Email => s_email ??= new();

    /// <summary>Gets the text message composer.</summary>
    public static DeviceSms Sms => s_sms ??= new();

    /// <summary>Gets the phone dialer.</summary>
    public static DevicePhoneDialer PhoneDialer => s_phoneDialer ??= new();

    /// <summary>Gets the map application.</summary>
    public static DeviceMap Map => s_map ??= new();

    /// <summary>Gets the vibration motor.</summary>
    public static DeviceVibration Vibration => s_vibration ??= new();

    /// <summary>Gets the haptic feedback.</summary>
    public static DeviceHapticFeedback HapticFeedback => s_hapticFeedback ??= new();

    /// <summary>Gets the accelerometer: the acceleration of the device (in g) and shakes.</summary>
    public static DeviceAccelerometer Accelerometer => s_accelerometer ??= new();

    /// <summary>Gets the gyroscope: the rotation speed of the device (radians per second).</summary>
    public static DeviceSensor<GyroscopeReading> Gyroscope
        => s_gyroscope ??= new(SensorType.Gyroscope, static s => new GyroscopeReading(new Vector3(s.Values.X, s.Values.Y, s.Values.Z), s.Timestamp));

    /// <summary>Gets the magnetometer: the magnetic field around the device (microteslas).</summary>
    public static DeviceSensor<MagnetometerReading> Magnetometer
        => s_magnetometer ??= new(SensorType.Magnetometer, static s => new MagnetometerReading(new Vector3(s.Values.X, s.Values.Y, s.Values.Z), s.Timestamp));

    /// <summary>Gets the compass: the heading of the device from the magnetic north (degrees).</summary>
    public static DeviceCompass Compass => s_compass ??= new();

    /// <summary>Gets the barometer: the air pressure (hectopascals).</summary>
    public static DeviceSensor<BarometerReading> Barometer
        => s_barometer ??= new(SensorType.Barometer, static s => new BarometerReading(s.Values.X, s.Timestamp));

    /// <summary>Gets the orientation sensor: the orientation of the device in space (a quaternion).</summary>
    public static DeviceSensor<OrientationReading> OrientationSensor
        => s_orientationSensor ??= new(SensorType.OrientationSensor, static s => new OrientationReading(new Quaternion(s.Values.X, s.Values.Y, s.Values.Z, s.Values.W), s.Timestamp));

    /// <summary>Gets the flashlight (the torch of the camera).</summary>
    public static DeviceFlashlight Flashlight => s_flashlight ??= new();

    /// <summary>Gets the geocoding: the locations of an address and the addresses at a location.</summary>
    public static DeviceGeocoding Geocoding => s_geocoding ??= new();

    /// <summary>Gets the shortcuts of the application on the home screen.</summary>
    public static DeviceAppShortcuts AppShortcuts => s_appShortcuts ??= new();

    /// <summary>Gets the on-device language model (Gemini Nano on Android, Apple Intelligence on iOS) as an <c>IChatClient</c>.</summary>
    public static DeviceAI AI => s_ai ??= new();

    /// <summary>The device features of the current platform (in a web page, the page's), or <see langword="null"/>.</summary>
    internal static IPlatformDevice? Native => PlatformServices.Device;

    /// <summary>The name of the current platform, for messages.</summary>
    internal static string PlatformName
    {
        get
        {
            try
            {
                return PlatformServices.Current.Name;
            }
            catch (InvalidOperationException)
            {
                return "current";
            }
        }
    }

    /// <summary>
    /// The dispatcher the events are raised on: the application's, else that of the thread that first used
    /// <see cref="Device"/>.
    /// </summary>
    internal static Dispatcher? UIDispatcher
    {
        get
        {
            Dispatcher? dispatcher = Application.Current?.Dispatcher ?? s_dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted)
            {
                s_dispatcher = dispatcher = Dispatcher.FromThread(Thread.CurrentThread) ?? dispatcher;
            }

            return dispatcher;
        }
    }

    /// <summary>Runs <paramref name="action"/> later on the UI thread (<see cref="UIDispatcher"/>); without one, now.</summary>
    internal static void Post(Action action)
    {
        if (UIDispatcher is { HasShutdownStarted: false } dispatcher)
        {
            dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
        else
        {
            action();
        }
    }

    /// <summary>Only for tests: forgets the state of the modules (events, listeners, the desktop preferences).</summary>
    internal static void ResetForTests()
    {
        s_permissions = null;
        s_launcher = null;
        s_sharing = null;
        s_media = null;
        s_statusBar = null;
        s_secureStorage = null;
        s_preferences = null;
        s_fileSystem = null;
        s_geolocation?.StopListening();
        s_geolocation = null;
        s_localNotification = null;
        s_pushNotifications = null;
        s_appLinks = null;
        s_contacts = null;
        s_authentication = null;
        s_barcodeScanner = null;
        s_email = null;
        s_sms = null;
        s_phoneDialer = null;
        s_map = null;
        s_vibration = null;
        s_hapticFeedback = null;
        s_accelerometer?.Stop();
        s_accelerometer = null;
        s_gyroscope?.Stop();
        s_gyroscope = null;
        s_magnetometer?.Stop();
        s_magnetometer = null;
        s_compass?.Stop();
        s_compass = null;
        s_barometer?.Stop();
        s_barometer = null;
        s_orientationSensor?.Stop();
        s_orientationSensor = null;
        s_flashlight = null;
        s_geocoding = null;
        s_appShortcuts = null;
        s_ai = null;
    }

    internal static PlatformNotSupportedException NotSupported(string module)
        => new($"Device.{module} is not supported on the {PlatformName} platform. Check Device.{module}.IsSupported.");

    /// <summary>Receives the platform's events (<see cref="PlatformDeviceEvents"/>, any thread) and raises them on the UI thread.</summary>
    private sealed class EventSink : IDeviceEventSink
    {
        public void LinkReceived(Uri uri) => Post(() => AppLinks.OnLinkReceived(uri));

        public void AppShortcutActivated(AppShortcutActivatedEventArgs e) => Post(() => AppShortcuts.OnActivated(e));

        public void NotificationResponded(LocalNotificationEventArgs e) => Post(() => LocalNotification.OnResponded(e));

        public void NotificationPresented(LocalNotificationEventArgs e) => Post(() => LocalNotification.OnPresented(e));

        public void PushTokenChanged(string token) => Post(() => PushNotifications.OnTokenReceived(token));

        public void PushRegistrationFailed(string error) => Post(() => PushNotifications.OnRegistrationFailed(error));

        public void PushMessageReceived(PushNotificationEventArgs e) => Post(() => PushNotifications.OnMessageReceived(e));

        public void PushNotificationTapped(PushNotificationEventArgs e) => Post(() => PushNotifications.OnNotificationTapped(e));
    }
}

/// <summary>
/// The asynchronous plumbing of the device modules: platform tasks complete on any thread; the module tasks complete on
/// the caller's synchronization context (its UI thread), with the default result on cancellation.
/// </summary>
internal static class DeviceTasks
{
    /// <summary>
    /// A task that completes in the synchronization context of the caller (on a WPF UI thread, its dispatcher; without
    /// one, on the thread pool, as an <see langword="await"/> would) with the result of <paramref name="platformTask"/>,
    /// or with <paramref name="cancelled"/> when it was cancelled.
    /// </summary>
    /// <remarks>
    /// The context, not the thread's dispatcher: code that runs before the dispatcher does (the asynchronous Main of a
    /// web page, before <c>Application.RunAsync</c>) would wait forever for a dispatcher that it starts itself.
    /// </remarks>
    internal static Task<T> OnUIThread<T>(Task<T> platformTask, T cancelled)
    {
        SynchronizationContext? context = SynchronizationContext.Current;
        TaskCompletionSource<T> completion = new();

        // Completed through the context's queue (also when the platform task is already complete), so that the code
        // after the call runs first, as with a real picker.
        platformTask.ContinueWith(
            t =>
            {
                void Complete()
                {
                    if (t.IsCanceled || (t.IsFaulted && t.Exception!.InnerException is OperationCanceledException))
                    {
                        completion.TrySetResult(cancelled);
                    }
                    else if (t.IsFaulted)
                    {
                        completion.TrySetException(t.Exception!.InnerExceptions);
                    }
                    else
                    {
                        completion.TrySetResult(t.Result);
                    }
                }

                if (context is not null)
                {
                    context.Post(static state => ((Action)state!)(), (Action)Complete);
                }
                else
                {
                    Complete();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return completion.Task;
    }

    /// <summary>
    /// Waits for <paramref name="task"/> on a dispatcher thread in a nested frame (the windows keep rendering, input and
    /// timers keep running), like <see cref="Window.ShowDialog"/>; on another thread, blocks.
    /// </summary>
    internal static T Wait<T>(Task<T> task)
    {
        Dispatcher? dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
        if (dispatcher is null)
        {
            return task.GetAwaiter().GetResult();
        }

        if (!task.IsCompleted)
        {
            PlatformServices.ThrowIfBlockingUnsupported("This synchronous method of Device", "its asynchronous counterpart (the method with the Async suffix)");
            DispatcherFrame frame = new();
            task.ContinueWith(_ => dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)(() => frame.Continue = false)), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            if (!task.IsCompleted)
            {
                // The dispatcher shut down and ended the frame.
                return default!;
            }
        }

        return task.GetAwaiter().GetResult();
    }
}
