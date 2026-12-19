// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Devices;
using WpfNt.Platform;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The base of the device tests: each test runs with a fresh <see cref="HeadlessDevice"/> as the headless platform's
/// device features (<see cref="HeadlessPlatform.Device"/>) and forgets the modules' state after (docs/DEVICE.md).
/// </summary>
public abstract class DeviceTest : ModernTest
{
    /// <summary>
    /// Runs <paramref name="test"/> with a fresh fake device (null: none, as on a desktop), in the dispatcher's
    /// synchronization context, as the code of a WPF application runs (its event handlers).
    /// </summary>
    protected static void WithDevice(Action<HeadlessDevice> test, bool device = true)
    {
        HeadlessDevice fake = new();
        Device.ResetForTests();
        Platform.Device = device ? fake : null;
        SynchronizationContext previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            test(fake);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Platform.Device = null;
            Device.ResetForTests();
        }
    }

    /// <summary>Pumps the dispatcher until <paramref name="task"/> completes (5 s at most) and returns its result.</summary>
    protected static T Run<T>(Task<T> task)
    {
        long end = Environment.TickCount64 + 5000;
        while (!task.IsCompleted && Environment.TickCount64 < end)
        {
            Pump();
            if (!task.IsCompleted)
            {
                Thread.Sleep(5);
            }
        }

        True(task.IsCompleted, "The task did not complete.");
        return task.GetAwaiter().GetResult();
    }

    /// <summary>Runs the work queued on the dispatcher (the events the device posts).</summary>
    protected static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    protected static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(actual))] string expression = null)
        => Equal(string.Join(" | ", expected), string.Join(" | ", actual), expression);

    protected static string TempFile(HeadlessDevice device, string name, string content)
    {
        string path = Path.Combine(device.FileSystem.CacheDirectory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content);
        return path;
    }
}

/// <summary>
/// WpfNt.Devices.Device with the scriptable fakes of <see cref="HeadlessDevice"/> (WinForms-NT's DeviceTests): async and
/// cancellation semantics, the stores, notifications, deep links and location; the desktop without a platform device.
/// </summary>
public sealed class DeviceTests : DeviceTest
{
    [Test]
    public void WithoutPlatformDevice_ModulesAreUnsupportedOrFallBack() => WithDevice(none =>
    {
        True(!Device.Valid, "not valid on a desktop");
        True(!Device.Media.IsSupported && !Device.Sharing.IsSupported && !Device.SecureStorage.IsSupported, "no media, sharing, secure storage");
        True(!Device.Geolocation.IsSupported && !Device.LocalNotification.IsSupported, "no location, notifications");
        Throws<PlatformNotSupportedException>(() => _ = Device.Media.PickPhotoAsync());
        Throws<PlatformNotSupportedException>(() => _ = Device.Sharing.ShareTextAsync("t", "x"));
        Throws<PlatformNotSupportedException>(() => Device.SecureStorage.Get("k"));
        Throws<PlatformNotSupportedException>(() => Device.LocalNotification.Show("a", "b"));
        Equal(PermissionStatus.Unknown, Device.Permissions.Check(PermissionType.Camera));
        Equal(PermissionStatus.Unknown, Run(Device.Permissions.RequestAsync(PermissionType.Camera)));
        True(Device.Launcher.IsSupported, "the shell opens links");
        True(Run(Device.Launcher.CanOpenAsync("https://example.com")), "a web link");
        True(!Run(Device.Launcher.CanOpenAsync("not a url")), "not a link");
        True(Directory.Exists(Device.FileSystem.AppDataDirectory) && Directory.Exists(Device.FileSystem.CacheDirectory), "the standard folders");
        True(Device.Preferences.IsSupported, "preferences in a JSON file");

        // The status bar keeps its values.
        Device.StatusBar.BackColor = Colors.Red;
        Equal(Colors.Red, Device.StatusBar.BackColor);
        Device.StatusBar.BackColor = null;
        Equal(null, Device.StatusBar.BackColor);
        True(Device.AppLinks.LaunchUri is null, "no launch link");
    }, device: false);

    [Test]
    public void DesktopPreferences_AreAJsonFilePerStore()
    {
        string directory = Path.Combine(Path.GetTempPath(), "wpfnt-prefs-" + Guid.NewGuid().ToString("N"));
        try
        {
            JsonPreferences store = new(directory);
            store.Set("name", "Ada \"quoted\"", null);
            store.Set("count", "3", "other");
            True(File.Exists(Path.Combine(directory, "preferences.json")), "the default store");
            True(File.Exists(Path.Combine(directory, "preferences.other.json")), "a named store");

            JsonPreferences reloaded = new(directory);
            Equal("Ada \"quoted\"", reloaded.Get("name", null));
            Equal("3", reloaded.Get("count", "other"));
            True(!reloaded.ContainsKey("count", null), "the stores are separate");
            reloaded.Clear("other");
            Equal(null, new JsonPreferences(directory).Get("count", "other"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PickPhotoAsync_CompletesOnTheUIThread_AfterTheCaller() => WithDevice(device =>
    {
        string path = TempFile(device, "photo.png", "png");
        device.Media.PickHandler = (kind, max) => Task.Run(() => (IReadOnlyList<FileResult>)[new FileResult(path, "image/png")]);
        Thread completedOn = null;

        Task<FileResult> task = Device.Media.PickPhotoAsync();
        task.ContinueWith(_ => completedOn = Thread.CurrentThread, TaskContinuationOptions.ExecuteSynchronously);
        True(!task.IsCompleted, "completes later");

        FileResult result = Run(task);
        Equal(path, result.FullPath);
        Equal("photo.png", result.FileName);
        Equal("image/png", result.ContentType);
        Equal(3L, result.Length);
        Equal(Thread.CurrentThread, completedOn);
        Sequence([(PlatformMediaKind.Photo, 1)], device.Media.PickRequests);
    });

    [Test]
    public void Cancellation_CompletesWithNullOrFalse_NotAnException() => WithDevice(device =>
    {
        device.Media.PickHandler = (_, _) => Task.FromCanceled<IReadOnlyList<FileResult>>(new CancellationToken(true));
        Equal(null, Run(Device.Media.PickPhotoAsync()));

        device.Media.CaptureHandler = _ => Task.FromException<FileResult>(new OperationCanceledException());
        Equal(null, Run(Device.Media.CapturePhotoAsync()));

        // The default fake: the user closes the picker.
        device.Media.PickHandler = (_, _) => Task.FromResult<IReadOnlyList<FileResult>>(null);
        Equal(0, Run(Device.Media.PickMultipleAsync(photos: true, videos: true, maximumCount: 5)).Count);
        Equal((PlatformMediaKind.Photo | PlatformMediaKind.Video, 5), device.Media.PickRequests[^1]);

        device.Sharing.Handler = _ => Task.FromCanceled<bool>(new CancellationToken(true));
        True(!Run(Device.Sharing.ShareTextAsync("Title", "Hello")), "a dismissed share sheet");
    });

    [Test]
    public void WithoutAContext_CompletesWithoutTheDispatcher()
    {
        // The asynchronous Main of a web page, before Application.RunAsync starts the dispatcher: no synchronization
        // context, and nothing pumps the dispatcher; the task must complete all the same.
        HeadlessDevice fake = new();
        Device.ResetForTests();
        Platform.Device = fake;
        SynchronizationContext previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            Task<bool> task = Device.Launcher.CanOpenAsync("tel:123");
            True(task.Wait(TimeSpan.FromSeconds(5)) && task.Result, "completed without the dispatcher");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Platform.Device = null;
            Device.ResetForTests();
        }
    }

    [Test]
    public void PlatformErrors_AreRethrown() => WithDevice(device =>
    {
        device.Media.CaptureHandler = _ => Task.FromException<FileResult>(new IOException("no camera"));
        Task<FileResult> task = Device.Media.CaptureVideoAsync();
        long end = Environment.TickCount64 + 2000;
        while (!task.IsCompleted && Environment.TickCount64 < end)
        {
            Pump();
        }

        True(task.Exception?.InnerException is IOException, "the platform's exception");
    });

    [Test]
    public void Request_WaitsInANestedFrame_WhileTheUIThreadKeepsRunning() => WithDevice(device =>
    {
        bool posted = false;
        device.Permissions.RequestHandler = async permission =>
        {
            await Task.Delay(100).ConfigureAwait(false);
            return PermissionStatus.Granted;
        };
        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => posted = true));

        Equal(PermissionStatus.Granted, Device.Permissions.Request(PermissionType.Camera));
        True(posted, "the dispatcher ran while waiting");
        Equal(PermissionStatus.Granted, Device.Permissions.Check(PermissionType.Camera));
        Sequence([PermissionType.Camera], device.Permissions.Requests);
        True(Device.Permissions.OpenAppSettings(), "the settings opened");
    });

    [Test]
    public void Request_WhereBlockingIsNotSupported_Throws() => WithDevice(device =>
    {
        device.Permissions.RequestHandler = async _ =>
        {
            await Task.Delay(50).ConfigureAwait(false);
            return PermissionStatus.Granted;
        };
        Platform.NoNestedLoops = true;
        try
        {
            Throws<PlatformNotSupportedException>(() => Device.Permissions.Request(PermissionType.Camera));
        }
        finally
        {
            Platform.NoNestedLoops = false;
        }

        // The asynchronous form works everywhere.
        Equal(PermissionStatus.Granted, Run(Device.Permissions.RequestAsync(PermissionType.Camera)));
    });

    [Test]
    public void Sharing_SendsTextUrisAndFiles() => WithDevice(device =>
    {
        True(Run(Device.Sharing.ShareTextAsync("Title", "Hello")), "text");
        True(Run(Device.Sharing.ShareUriAsync("Link", "https://example.com/a")), "a link");
        string path = TempFile(device, "doc.txt", "text");
        True(Run(Device.Sharing.ShareFileAsync("File", path)), "a file");
        True(Run(Device.Sharing.ShareFilesAsync("Streams", new Dictionary<string, Stream> { ["a.txt"] = new MemoryStream([1, 2, 3]) })), "streams");

        Equal("Hello", device.Sharing.Requests[0].Text);
        Equal(new Uri("https://example.com/a"), device.Sharing.Requests[1].Uri);
        Equal(path, device.Sharing.Requests[2].Files[0].Path);
        string streamed = device.Sharing.Requests[3].Files[0].Path;
        Equal("a.txt", Path.GetFileName(streamed));
        Sequence(new byte[] { 1, 2, 3 }, File.ReadAllBytes(streamed));
        True(streamed.StartsWith(device.FileSystem.CacheDirectory, StringComparison.Ordinal), "in the cache folder");
    });

    [Test]
    public void Launcher_UsesThePlatform() => WithDevice(device =>
    {
        True(Run(Device.Launcher.CanOpenAsync("geo:0,0?q=Rome")), "geo");
        True(!Run(Device.Launcher.CanOpenAsync("lyft://ride")), "no app");
        True(Device.Launcher.Open("https://example.com"), "opened");
        True(!Device.Launcher.Open("lyft://ride"), "not opened");
        Sequence([new Uri("https://example.com")], device.Launcher.Opened);
        True(Device.Launcher.Open("Report", "report.txt", [65]), "a file written to the cache and opened");
        True(device.Launcher.OpenedFiles[0].EndsWith("report.txt", StringComparison.Ordinal), device.Launcher.OpenedFiles[0]);
    });

    [Test]
    public void SecureStorage_And_Preferences_RoundTrip() => WithDevice(device =>
    {
        Device.SecureStorage.Set("token", "s3cret");
        Equal("s3cret", Device.SecureStorage.Get("token"));
        True(Device.SecureStorage.Remove("token"), "removed");
        Equal(null, Device.SecureStorage.Get("token"));

        Device.Preferences.Set("count", 42);
        Device.Preferences.Set("ratio", 0.25);
        Device.Preferences.Set("on", true);
        DateTime when = new(2026, 11, 15, 10, 30, 0, DateTimeKind.Utc);
        Device.Preferences.Set("when", when);
        Device.Preferences.Set("name", "Ada", "profile");
        Equal(42, Device.Preferences.Get("count", 0));
        Equal(0.25, Device.Preferences.Get("ratio", 0.0));
        True(Device.Preferences.Get("on", false), "a bool");
        Equal(when, Device.Preferences.Get("when", DateTime.MinValue));
        Equal("Ada", Device.Preferences.Get("name", "", "profile"));
        Equal("none", Device.Preferences.Get("name", "none"));
        Equal(7, Device.Preferences.Get("name", 7, "profile"));
        Device.Preferences.Remove("count");
        True(!Device.Preferences.ContainsKey("count"), "removed");
    });

    [Test]
    public void FileSystem_UsesTheAppSandbox() => WithDevice(device =>
    {
        Equal(device.FileSystem.AppDataDirectory, Device.FileSystem.AppDataDirectory);
        Equal(device.FileSystem.AppDataDirectory, Device.FileSystem.MyDocuments);

        device.FileSystem.PackageFiles["data/seed.txt"] = "seed"u8.ToArray();
        True(Device.FileSystem.AppPackageFileExists("data/seed.txt"), "packaged");
        using StreamReader reader = new(Run(Device.FileSystem.OpenAppPackageFileAsync("data/seed.txt")));
        Equal("seed", reader.ReadToEnd());

        Device.FileSystem.WriteText("notes.txt", "hello");
        Equal("hello", File.ReadAllText(Path.Combine(device.FileSystem.AppDataDirectory, "notes.txt")));
        Equal("hello", Device.FileSystem.ReadText("notes.txt"));
    });

    [Test]
    public void StatusBar_GoesToThePlatform() => WithDevice(device =>
    {
        Device.StatusBar.BackColor = Colors.Teal;
        Device.StatusBar.TextColor = StatusBarTextColor.White;
        Device.StatusBar.Visible = false;
        Equal(System.Drawing.Color.FromArgb(255, 0, 128, 128), device.StatusBar.BackColor);
        Equal(Colors.Teal, Device.StatusBar.BackColor);
        Equal(StatusBarTextColor.White, device.StatusBar.TextColor);
        True(!device.StatusBar.Visible, "hidden");
        True(Device.StatusBar.IsSupported, "supported");
        Device.StatusBar.BackColor = null;
        True(device.StatusBar.BackColor.IsEmpty, "the default");
    });

    [Test]
    public void Notification_TapRaisesResponded_WithItsData() => WithDevice(device =>
    {
        List<string> events = [];
        Device.LocalNotification.Presented += (s, e) => events.Add($"presented {e.Title}");
        Device.LocalNotification.Responded += (s, e) => events.Add($"responded {e.Id == 0} {e.Title} {e.Data}");

        int id = Device.LocalNotification.Show("Hello", "Body", data: "order:42");
        Pump();
        device.TapNotification(id);
        Pump();
        Sequence(["presented Hello", "responded False Hello order:42"], events);

        int scheduled = Device.LocalNotification.Schedule("Later", "In 10 s", DateTime.Now.AddSeconds(10));
        True(id != scheduled, "a new identifier");
        Equal(scheduled, device.LocalNotifications.Scheduled.Single().Notification.Id);
        Device.LocalNotification.Cancel(scheduled);
        Equal(0, device.LocalNotifications.Scheduled.Count);
    });

    [Test]
    public void Notification_TapBeforeAHandler_IsDeliveredToTheFirstHandler() => WithDevice(none =>
    {
        PlatformDeviceEvents.RaiseNotificationResponded(7, "Launch", "Body", null);
        Pump();
        LocalNotificationEventArgs received = null;
        Device.LocalNotification.Responded += (s, e) => received = e;
        Pump();
        Equal(7, received?.Id);
    });

    [Test]
    public void DeepLink_RaisesLinkReceived_OnTheUIThread() => WithDevice(device =>
    {
        device.AppLinks.LaunchUri = new Uri("wpfnt://gallery/start");
        Equal(new Uri("wpfnt://gallery/start"), Device.AppLinks.LaunchUri);

        Uri received = null;
        Thread thread = null;
        Device.AppLinks.LinkReceived += (s, e) =>
        {
            received = e.Uri;
            thread = Thread.CurrentThread;
        };

        Task.Run(() => device.OpenLink(new Uri("wpfnt://gallery/device?tab=2"))).Wait();
        Equal(null, received);
        Pump();
        Equal(new Uri("wpfnt://gallery/device?tab=2"), received);
        Equal(Thread.CurrentThread, thread);
        Equal(received, Device.AppLinks.LastUri);
    });

    [Test]
    public void Geolocation_RequestsThePermission_AndListens() => WithDevice(device =>
    {
        device.Geolocation.Location = new Location(41.9, 12.5) { Accuracy = 10 };
        Location location = Run(Device.Geolocation.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(5))));
        Equal(41.9, location?.Latitude);
        Sequence([PermissionType.LocationWhenInUse], device.Permissions.Requests);

        List<double> latitudes = [];
        Device.Geolocation.LocationChanged += (s, e) => latitudes.Add(e.Location.Latitude);
        True(Run(Device.Geolocation.StartListeningForegroundAsync()), "listening");
        True(Device.Geolocation.IsListening, "IsListening");
        device.Geolocation.Move(new Location(45.0, 7.6));
        Pump();
        Sequence([45.0], latitudes);

        string failure = null;
        Device.Geolocation.ListeningFailed += (s, e) => failure = e.Error;
        device.Geolocation.Fail("provider disabled");
        Pump();
        Equal("provider disabled", failure);
        True(!Device.Geolocation.IsListening && !device.Geolocation.Listening, "stopped after the failure");
    });

    [Test]
    public void Geolocation_Denied_ReturnsNull() => WithDevice(device =>
    {
        device.Permissions.RequestHandler = _ => Task.FromResult(PermissionStatus.Denied);
        device.Geolocation.Location = new Location(1, 2);
        Equal(null, Run(Device.Geolocation.GetLocationAsync()));
        Equal(null, Device.Geolocation.GetLastKnownLocation());
        True(!Run(Device.Geolocation.StartListeningForegroundAsync()), "not listening");
    });

    [Test]
    public void Geolocation_Timeout_ReturnsNull() => WithDevice(device =>
    {
        device.Permissions.Statuses[PermissionType.LocationWhenInUse] = PermissionStatus.Granted;
        Equal(null, Run(Device.Geolocation.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Best, TimeSpan.FromMilliseconds(50)))));
        double distance = Location.CalculateDistance(new Location(48.8566, 2.3522), new Location(41.9028, 12.4964));
        True(distance is > 1090 and < 1120, distance.ToString(System.Globalization.CultureInfo.InvariantCulture));
    });
}
