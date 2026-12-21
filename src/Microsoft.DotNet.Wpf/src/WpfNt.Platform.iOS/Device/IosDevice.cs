// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using UIKit;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  The native device features of iOS (<see cref="IPlatformDevice"/>, exposed by <see cref="Device"/>). Everything runs
///  on the main thread, which is also the WPF UI thread: system sheets and pickers are presented by the root view
///  controller and complete their tasks from their delegate callbacks, while the WinForms message loop keeps running.
/// </summary>
/// <remarks>
///  A sheet that is swiped away, or dismissed by <see cref="DismissPresented"/>, completes its task as
///  cancelled. Features that need a usage description in Info.plist (camera, photos, location) report
///  <see cref="PermissionStatus.Denied"/> when it is missing instead of letting iOS terminate the application.
/// </remarks>
internal sealed partial class IosDevice : IPlatformDevice
{
    private readonly IosPlatform _platform;
    private readonly IosMainThread _main;
    private Action? _cancelPresented;

    internal IosDevice(IosPlatform platform)
    {
        _platform = platform;
        Permissions = new IosPermissions(this);
        Launcher = new IosLauncher(this);
        Sharing = new IosSharing(this);
        Media = new IosMediaPicker(this);
        StatusBar = new IosStatusBar(platform);
        SecureStorage = new IosSecureStorage();
        Preferences = new IosPreferences();
        FileSystem = new IosFileSystem();
        Geolocation = new IosGeolocation(this);
        LocalNotifications = new IosNotifications(this);
        PushNotifications = new IosPushNotifications();
        AppLinks = new IosAppLinks();
        Contacts = new IosContacts(this);
        DateTimePicker = new IosDateTimePicker(platform);
        Authentication = new IosAuthentication();
        BarcodeScanner = new IosBarcodeScanner(this);
        Email = new IosEmail(this);
        Sms = new IosSms(this);
        PhoneDialer = new IosPhoneDialer();
        Map = new IosMap();
        Vibration = new IosVibration();
        HapticFeedback = new IosHapticFeedback();
        Sensors = new IosSensors();
        Flashlight = new IosFlashlight();
        Geocoding = new IosGeocoding();
        AppShortcuts = new IosAppShortcuts();
        if (OperatingSystem.IsIOSVersionAtLeast(26) && IosAI.IsPresent)
        {
            AI = new IosAI();
        }

        _main = new IosMainThread(this);
    }

    internal IosPlatform Platform => _platform;

    public IosPermissions Permissions { get; }

    public IosLauncher Launcher { get; }

    public IosSharing Sharing { get; }

    public IosMediaPicker Media { get; }

    public IosStatusBar StatusBar { get; }

    public IosSecureStorage SecureStorage { get; }

    public IosPreferences Preferences { get; }

    public IosFileSystem FileSystem { get; }

    public IosGeolocation Geolocation { get; }

    public IosNotifications LocalNotifications { get; }

    public IosPushNotifications PushNotifications { get; }

    public IosAppLinks AppLinks { get; }

    public IosContacts Contacts { get; }

    public IosAuthentication Authentication { get; }

    public IosBarcodeScanner BarcodeScanner { get; }

    public IosEmail Email { get; }

    public IosSms Sms { get; }

    public IosPhoneDialer PhoneDialer { get; }

    public IosMap Map { get; }

    public IosVibration Vibration { get; }

    public IosHapticFeedback HapticFeedback { get; }

    public IosSensors Sensors { get; }

    public IosFlashlight Flashlight { get; }

    public IosGeocoding Geocoding { get; }

    public IosAppShortcuts AppShortcuts { get; }

    /// <summary>Apple Intelligence (iOS 26 or later), or <see langword="null"/>. Thread-safe: not wrapped by <see cref="IosMainThread"/>.</summary>
    public IPlatformAI? AI { get; }

    IPlatformPermissions? IPlatformDevice.Permissions => _main.Permissions;

    IPlatformLauncher? IPlatformDevice.Launcher => _main.Launcher;

    IPlatformSharing? IPlatformDevice.Sharing => _main.Sharing;

    IPlatformMediaPicker? IPlatformDevice.Media => _main.Media;

    IPlatformStatusBar? IPlatformDevice.StatusBar => _main.StatusBar;

    IPlatformSecureStorage? IPlatformDevice.SecureStorage => SecureStorage;

    IPlatformPreferences? IPlatformDevice.Preferences => Preferences;

    IPlatformFileSystem? IPlatformDevice.FileSystem => FileSystem;

    IPlatformGeolocation? IPlatformDevice.Geolocation => _main.Geolocation;

    IPlatformLocalNotifications? IPlatformDevice.LocalNotifications => _main.LocalNotifications;

    IPushNotificationProvider? IPlatformDevice.PushNotifications => _main.PushNotifications;

    IPlatformAppLinks? IPlatformDevice.AppLinks => AppLinks;

    IPlatformContacts? IPlatformDevice.Contacts => _main.Contacts;

    // Shows its sheet on the main thread itself.
    IPlatformDateTimePicker? IPlatformDevice.DateTimePicker => DateTimePicker;

    internal IosDateTimePicker DateTimePicker { get; }

    IPlatformAuthentication? IPlatformDevice.Authentication => _main.Authentication;

    IPlatformBarcodeScanner? IPlatformDevice.BarcodeScanner => _main.BarcodeScanner;

    IPlatformEmail? IPlatformDevice.Email => _main.Email;

    IPlatformSms? IPlatformDevice.Sms => _main.Sms;

    IPlatformPhoneDialer? IPlatformDevice.PhoneDialer => _main.PhoneDialer;

    IPlatformMap? IPlatformDevice.Map => _main.Map;

    IPlatformVibration? IPlatformDevice.Vibration => _main.Vibration;

    IPlatformHapticFeedback? IPlatformDevice.HapticFeedback => _main.HapticFeedback;

    IPlatformSensors? IPlatformDevice.Sensors => _main.Sensors;

    IPlatformFlashlight? IPlatformDevice.Flashlight => _main.Flashlight;

    IPlatformGeocoding? IPlatformDevice.Geocoding => _main.Geocoding;

    IPlatformAppShortcuts? IPlatformDevice.AppShortcuts => _main.AppShortcuts;

    IPlatformAI? IPlatformDevice.AI => AI;

    internal static void Log(string message) => IosLog.Info(message);

    /// <summary>Whether Info.plist declares <paramref name="key"/> (a usage description).</summary>
    internal static bool HasInfoKey(string key)
    {
        if (NSBundle.MainBundle.ObjectForInfoDictionary(key) is not null)
        {
            return true;
        }

        Log($"Info.plist has no {key}: the feature is denied");
        return false;
    }

    /// <summary>
    ///  Presents a system view controller (sheet, picker) above the forms. <paramref name="onCancel"/> runs when it is
    ///  swiped away or dismissed by <see cref="DismissPresented"/> (the task completes as cancelled; it must be
    ///  idempotent, the controller's own callback may also run).
    /// </summary>
    internal void Present(UIViewController controller, Action onCancel)
    {
        _cancelPresented = onCancel;
        if (controller.PresentationController is { } presentation)
        {
            presentation.Delegate = new DismissDelegate(onCancel);
        }

        if (_platform.PresentingController is { } presenting)
        {
            presenting.PresentViewController(controller, true, null);
        }
        else
        {
            onCancel();
        }
    }

    /// <summary>Dismisses the presented sheet or picker as if the user cancelled it.</summary>
    internal bool DismissPresented()
    {
        UIViewController? presented = _platform.View.Window?.RootViewController?.PresentedViewController;
        Action? cancel = _cancelPresented;
        _cancelPresented = null;
        if (presented is null)
        {
            return false;
        }

        presented.DismissViewController(true, () => cancel?.Invoke());
        return true;
    }

    /// <summary>A sheet was closed by its controller (Done, Cancel, a choice): nothing to cancel any more.</summary>
    internal void OnPresentedFinished() => _cancelPresented = null;

    /// <summary>From <see cref="WpfNtAppDelegate.FinishedLaunching"/>: the launch URL and notification.</summary>
    internal void OnLaunching(NSDictionary? options)
    {
        LocalNotifications.Initialize();
        IosPushNotifications.OnLaunching(options);
        if (options?[UIApplication.LaunchOptionsUrlKey] is NSUrl url)
        {
            IosAppLinks.OnLink(url.AbsoluteString, launch: true);
        }
    }

    /// <summary>A directory of the caches (created).</summary>
    internal static string CacheDirectory(string name)
    {
        string path = Path.Combine(IosFileSystem.Caches, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A file name that does not exist yet in <paramref name="directory"/>.</summary>
    internal static string UniquePath(string directory, string name)
    {
        string path = Path.Combine(directory, name);
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        for (int i = 1; File.Exists(path) || Directory.Exists(path); i++)
        {
            path = Path.Combine(directory, $"{stem} ({i}){extension}");
        }

        return path;
    }

    private sealed class DismissDelegate : UIAdaptivePresentationControllerDelegate
    {
        private readonly Action _onCancel;

        internal DismissDelegate(Action onCancel) => _onCancel = onCancel;

        public override void DidDismiss(UIPresentationController presentationController) => _onCancel();
    }
}

/// <summary>Deep links: custom URL schemes (<c>CFBundleURLTypes</c>), the launch link of the process.</summary>
internal sealed class IosAppLinks : IPlatformAppLinks
{
    private static Uri? s_launchUri;

    public Uri? LaunchUri => s_launchUri;

    /// <summary>
    ///  Called by the application delegate with the URL it was launched with (<paramref name="launch"/>: only recorded,
    ///  iOS then also calls <c>application:openURL:options:</c>) or opened with (raises the event).
    /// </summary>
    internal static void OnLink(string? data, bool launch)
    {
        if (string.IsNullOrEmpty(data) || !Uri.TryCreate(data, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        if (launch)
        {
            s_launchUri ??= uri;
            return;
        }

        PlatformDeviceEvents.RaiseLinkReceived(uri);
    }
}
