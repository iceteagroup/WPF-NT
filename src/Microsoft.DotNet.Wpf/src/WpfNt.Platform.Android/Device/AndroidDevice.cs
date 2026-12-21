// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AActivityNotFoundException = Android.Content.ActivityNotFoundException;
using AContext = Android.Content.Context;
using AIntent = Android.Content.Intent;
using AResult = Android.App.Result;

namespace WpfNt.Platform.Android;

/// <summary>
///  The native device features of Android (<see cref="IPlatformDevice"/>, exposed by <see cref="Device"/>). The
///  members are called on the WPF UI thread; the native work runs on the Android main thread (intents, dialogs,
///  location callbacks) or on the thread pool (copying documents), and the tasks complete from there.
/// </summary>
/// <remarks>
///  Activity results and permission results come back through <see cref="WpfNtActivity"/>
///  (<c>OnActivityResult</c>, <c>OnRequestPermissionsResult</c>). Files are shared with other apps through
///  <see cref="WpfNtFileProvider"/> (declared by this package in the app manifest).
/// </remarks>
internal sealed partial class AndroidDevice : IPlatformDevice
{
    // Request codes of startActivityForResult and requestPermissions: 16 bits, apart from AndroidDialogs' (0x5750...).
    private const int FirstRequestCode = 0x6000;
    private const int LastRequestCode = 0x7FFF;

    private readonly AndroidPlatform _platform;
    private readonly object _lock = new();
    private readonly Dictionary<int, TaskCompletionSource<(AResult Result, AIntent? Data)>> _activityResults = [];
    private readonly Dictionary<int, TaskCompletionSource<bool>> _permissionResults = [];
    private int _nextRequestCode = FirstRequestCode;

    internal AndroidDevice(AndroidPlatform platform)
    {
        _platform = platform;
        Permissions = new AndroidPermissions(this);
        Launcher = new AndroidLauncher(this);
        Sharing = new AndroidSharing(this);
        Media = new AndroidMediaPicker(this);
        StatusBar = new AndroidStatusBar(platform);
        SecureStorage = new AndroidSecureStorage(this);
        Preferences = new AndroidPreferences(this);
        FileSystem = new AndroidFileSystem(this);
        Geolocation = new AndroidGeolocation(this);
        LocalNotifications = new AndroidNotifications(this);
        AppLinks = new AndroidAppLinks();
        Contacts = new AndroidContacts(this);
        DateTimePicker = new AndroidDateTimePicker(this);
        Authentication = new AndroidAuthentication(this);
        BarcodeScanner = new AndroidBarcodeScanner(this);
        Email = new AndroidEmail(this);
        Sms = new AndroidSms(this);
        PhoneDialer = new AndroidPhoneDialer(this);
        Map = new AndroidMap(this);
        Vibration = new AndroidVibration(this);
        HapticFeedback = new AndroidHapticFeedback(this);
        Sensors = new AndroidSensors(this);
        Flashlight = new AndroidFlashlight(this);
        Geocoding = new AndroidGeocoding(this);
        AppShortcuts = new AndroidAppShortcuts(this);
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            AI = new AndroidAI();
        }
    }

    internal AndroidPlatform Platform => _platform;

    /// <summary>The application context (outlives the activities).</summary>
    internal AContext Context => _platform.Context;

    /// <summary>The activity that shows the windows (pickers and prompts start from it).</summary>
    internal global::Android.App.Activity Activity
        => _platform.CurrentActivity ?? throw new InvalidOperationException("WPF NT: no activity shows the application now.");

    public AndroidPermissions Permissions { get; }

    public AndroidLauncher Launcher { get; }

    public AndroidSharing Sharing { get; }

    public AndroidMediaPicker Media { get; }

    public AndroidStatusBar StatusBar { get; }

    public AndroidSecureStorage SecureStorage { get; }

    public AndroidPreferences Preferences { get; }

    public AndroidFileSystem FileSystem { get; }

    public AndroidGeolocation Geolocation { get; }

    public AndroidNotifications LocalNotifications { get; }

    public AndroidAppLinks AppLinks { get; }

    public AndroidContacts Contacts { get; }

    public AndroidAuthentication Authentication { get; }

    public AndroidBarcodeScanner BarcodeScanner { get; }

    public AndroidEmail Email { get; }

    public AndroidSms Sms { get; }

    public AndroidPhoneDialer PhoneDialer { get; }

    public AndroidMap Map { get; }

    public AndroidVibration Vibration { get; }

    public AndroidHapticFeedback HapticFeedback { get; }

    public AndroidSensors Sensors { get; }

    public AndroidFlashlight Flashlight { get; }

    public AndroidGeocoding Geocoding { get; }

    public AndroidAppShortcuts AppShortcuts { get; }

    /// <summary>Gemini Nano (API 26 or later), or <see langword="null"/>.</summary>
    public IPlatformAI? AI { get; }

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

    IPlatformAppLinks? IPlatformDevice.AppLinks => AppLinks;

    IPlatformContacts? IPlatformDevice.Contacts => Contacts;

    IPlatformDateTimePicker? IPlatformDevice.DateTimePicker => DateTimePicker;

    public AndroidDateTimePicker DateTimePicker { get; }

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

    IPlatformGeocoding? IPlatformDevice.Geocoding => AndroidGeocoding.IsPresent ? Geocoding : null;

    IPlatformAppShortcuts? IPlatformDevice.AppShortcuts => AppShortcuts;

    IPlatformAI? IPlatformDevice.AI => AI;

    internal static int SdkInt => (int)global::Android.OS.Build.VERSION.SdkInt;

    internal static void Log(string message) => global::Android.Util.Log.Info("WpfNt", message);

    internal void RunOnMainThread(Action action) => _platform.RunOnMainThread(action);

    /// <summary>Whether an activity handles <paramref name="intent"/> (Android 11+: only the apps declared in <c>&lt;queries&gt;</c>).</summary>
    internal bool CanStart(AIntent intent)
    {
        try
        {
            return intent.ResolveActivity(Context.PackageManager!) is not null;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }

    /// <summary>Starts <paramref name="intent"/> on the main thread. Completes with whether an activity was started.</summary>
    internal Task<bool> StartActivityAsync(AIntent intent)
    {
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RunOnMainThread(() =>
        {
            try
            {
                Activity.StartActivity(intent);
                completion.TrySetResult(true);
            }
            catch (Java.Lang.Exception ex)
            {
                Log($"No activity for {intent.Action} {intent.DataString}: {ex.Message}");
                completion.TrySetResult(false);
            }
        });
        return completion.Task;
    }

    /// <summary>Whether the app manifest declares <paramref name="permission"/> (uses-permission).</summary>
    internal bool IsDeclared(string permission) => Permissions.IsDeclared(permission);

    private int NextRequestCode()
    {
        lock (_lock)
        {
            int code = _nextRequestCode++;
            if (_nextRequestCode > LastRequestCode)
            {
                _nextRequestCode = FirstRequestCode;
            }

            return code;
        }
    }

    /// <summary>
    ///  Starts <paramref name="intent"/> for a result (<c>startActivityForResult</c> on the main thread). Completes with
    ///  the result code and data; <see cref="AResult.Canceled"/> when no app handles the intent.
    /// </summary>
    internal Task<(AResult Result, AIntent? Data)> StartForResultAsync(AIntent intent)
    {
        int code = NextRequestCode();
        TaskCompletionSource<(AResult, AIntent?)> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _activityResults[code] = completion;
        }

        RunOnMainThread(() =>
        {
            try
            {
                Activity.StartActivityForResult(intent, code);
            }
            catch (AActivityNotFoundException ex)
            {
                Log($"No activity for {intent.Action}: {ex.Message}");
                Complete(code, AResult.Canceled, null);
            }
            catch (Java.Lang.Exception ex)
            {
                Log($"Cannot start {intent.Action}: {ex.Message}");
                Complete(code, AResult.Canceled, null);
            }
        });
        return completion.Task;
    }

    /// <summary>From <see cref="WpfNtActivity"/>: an activity started by <see cref="StartForResultAsync"/> finished.</summary>
    internal bool OnActivityResult(int requestCode, AResult resultCode, AIntent? data) => Complete(requestCode, resultCode, data);

    private bool Complete(int requestCode, AResult resultCode, AIntent? data)
    {
        TaskCompletionSource<(AResult, AIntent?)>? completion;
        lock (_lock)
        {
            if (!_activityResults.Remove(requestCode, out completion))
            {
                return false;
            }
        }

        completion.TrySetResult((resultCode, data));
        return true;
    }

    /// <summary>Shows the system permission prompt for <paramref name="permissions"/>; completes when the user answered.</summary>
    internal Task<bool> RequestPermissionsAsync(string[] permissions)
    {
        int code = NextRequestCode();
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _permissionResults[code] = completion;
        }

        RunOnMainThread(() =>
        {
            try
            {
                Activity.RequestPermissions(permissions, code);
            }
            catch (Java.Lang.Exception ex)
            {
                Log($"Cannot request permissions: {ex.Message}");
                OnRequestPermissionsResult(code);
            }
        });
        return completion.Task;
    }

    /// <summary>From <see cref="WpfNtActivity"/>: the user answered a permission prompt.</summary>
    internal bool OnRequestPermissionsResult(int requestCode)
    {
        TaskCompletionSource<bool>? completion;
        lock (_lock)
        {
            if (!_permissionResults.Remove(requestCode, out completion))
            {
                return false;
            }
        }

        completion.TrySetResult(true);
        return true;
    }

    /// <summary>The activity was destroyed: pending requests complete as cancelled.</summary>
    internal void CancelPending()
    {
        List<TaskCompletionSource<(AResult, AIntent?)>> results;
        List<TaskCompletionSource<bool>> permissions;
        lock (_lock)
        {
            results = [.. _activityResults.Values];
            permissions = [.. _permissionResults.Values];
            _activityResults.Clear();
            _permissionResults.Clear();
        }

        foreach (TaskCompletionSource<(AResult, AIntent?)> completion in results)
        {
            completion.TrySetResult((AResult.Canceled, null));
        }

        foreach (TaskCompletionSource<bool> completion in permissions)
        {
            completion.TrySetResult(false);
        }
    }
}

/// <summary>Deep links: the launch link of the process (read by <see cref="WpfNtActivity"/>).</summary>
internal sealed class AndroidAppLinks : IPlatformAppLinks
{
    private static Uri? s_launchUri;

    public Uri? LaunchUri => s_launchUri;

    /// <summary>Called by the activity with the ACTION_VIEW link it was created or resumed with.</summary>
    internal static void OnLink(string? data, bool launch)
    {
        if (string.IsNullOrEmpty(data) || !Uri.TryCreate(data, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        if (launch)
        {
            s_launchUri ??= uri;
        }

        PlatformDeviceEvents.RaiseLinkReceived(uri);
    }
}
