// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Media;
using System;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>
///  Runtime permissions (Wisej.NET Hybrid's <c>DevicePermissions</c>). Without platform permissions (desktop),
///  <see cref="Check"/> and <see cref="RequestAsync"/> report <see cref="PermissionStatus.Unknown"/>.
/// </summary>
[CLSCompliant(false)]
public sealed class DevicePermissions
{
    internal DevicePermissions()
    {
    }

    private static IPlatformPermissions? Native => Device.Native?.Permissions;

    /// <summary>Whether the platform has runtime permissions.</summary>
    public bool IsSupported => Native is not null;

    /// <summary>The current status of <paramref name="type"/>, without asking the user.</summary>
    public PermissionStatus Check(PermissionType type) => Native?.Check(type) ?? PermissionStatus.Unknown;

    /// <summary>
    ///  Asks the user for <paramref name="type"/> (the system prompt, unless already granted or permanently denied)
    ///  and completes on the UI thread with the resulting status.
    /// </summary>
    public Task<PermissionStatus> RequestAsync(PermissionType type)
        => Native is { } native
            ? DeviceTasks.OnUIThread(native.RequestAsync(type), PermissionStatus.Denied)
            : Task.FromResult(PermissionStatus.Unknown);

    /// <summary>Like <see cref="RequestAsync"/>, waiting in a modal loop.</summary>
    public PermissionStatus Request(PermissionType type) => DeviceTasks.Wait(RequestAsync(type));

    /// <summary>
    ///  Whether the application should explain why it needs <paramref name="type"/> before requesting it (the user
    ///  denied it once, without "don't ask again").
    /// </summary>
    public bool ShouldShowRationale(PermissionType type) => Native?.ShouldShowRationale(type) ?? false;

    /// <summary>Opens the system settings page of the application (to grant a permission denied for good).</summary>
    public bool OpenAppSettings() => Native?.OpenAppSettings() ?? false;
}

/// <summary>
///  Opens URLs and other apps (Wisej.NET Hybrid's <c>DeviceLauncher</c>). On desktop, the shell (<c>Process.Start</c>
///  with <c>UseShellExecute</c>: <c>xdg-open</c> on Linux) opens the link; in a web page, http and https links open in a
///  new tab and mailto, tel, sms and geo links in the user's apps, and a file is downloaded.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceLauncher
{
    internal DeviceLauncher()
    {
    }

    private static IPlatformLauncher? Native => Device.Native?.Launcher;

    /// <summary>Always <see langword="true"/>: desktops open links with the shell.</summary>
    public bool IsSupported => true;

    /// <summary>Whether an app can open <paramref name="url"/> (for example <c>"geo:0,0"</c> or <c>"lyft://"</c>).</summary>
    public Task<bool> CanOpenAsync(string url)
    {
        if (!TryParse(url, out Uri? uri))
        {
            return Task.FromResult(false);
        }

        return Native is { } native
            ? DeviceTasks.OnUIThread(native.CanOpenAsync(uri), false)
            : Task.FromResult(uri.IsFile || uri.Scheme is "http" or "https" or "mailto" or "ftp");
    }

    /// <summary>Opens <paramref name="url"/> with the app that handles it. Returns whether an app was found.</summary>
    public bool Open(string url) => DeviceTasks.Wait(OpenAsync(url));

    /// <summary>Opens <paramref name="url"/> with the app that handles it. Completes with whether an app was found.</summary>
    public Task<bool> OpenAsync(string url)
    {
        if (!TryParse(url, out Uri? uri))
        {
            return Task.FromResult(false);
        }

        if (Native is { } native)
        {
            return DeviceTasks.OnUIThread(native.OpenAsync(uri), false);
        }

        return Task.FromResult(OpenWithShell(uri.IsFile ? uri.LocalPath : uri.ToString()));
    }

    /// <summary>The same as <see cref="OpenAsync(string)"/>.</summary>
    public Task<bool> TryOpenAsync(string url) => OpenAsync(url);

    /// <summary>Opens a local file with the app associated with its type (a viewer chooser on mobile).</summary>
    public Task<bool> OpenFileAsync(string path, string? contentType = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (Native is { } native)
        {
            return DeviceTasks.OnUIThread(native.OpenFileAsync(Path.GetFullPath(path), contentType), false);
        }

        return Task.FromResult(OpenWithShell(Path.GetFullPath(path)));
    }

    /// <summary>
    ///  Writes <paramref name="fileData"/> to a cache file named <paramref name="fileName"/> and opens it with the app
    ///  associated with its type (Wisej.NET Hybrid's <c>Open(popoverTitle, fileName, fileData)</c>).
    /// </summary>
    public bool Open(string popoverTitle, string fileName, byte[] fileData)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(fileData);
        string directory = Path.Combine(Device.FileSystem.CacheDirectory, "open");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Path.GetFileName(fileName));
        File.WriteAllBytes(path, fileData);
        return DeviceTasks.Wait(OpenFileAsync(path));
    }

    private static bool TryParse(string url, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        return !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri);
    }

    /// <summary>
    ///  Opens a link or a local file with the shell; in a web page (the browser and remote backends), opens the link in the
    ///  page (a new tab, or the user's mail, phone or map app), never on the server.
    /// </summary>
    internal static bool OpenWithShell(string target)
    {
        if (global::WpfNt.Web.Browser.IsAvailable)
        {
            // The scheme as text: a mailto: link with several recipients is not a System.Uri.
            int colon = target.IndexOf(':', StringComparison.Ordinal);
            string scheme = colon > 0 ? target[..colon].ToLowerInvariant() : string.Empty;
            return scheme is "http" or "https" or "mailto" or "tel" or "sms" or "geo" && global::WpfNt.Web.Browser.Required.OpenUri(target);
        }

        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException or FileNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>
///  The share sheet (Wisej.NET Hybrid's <c>DeviceSharing</c>): text, links and files to other apps. Not supported on
///  desktop (the methods throw <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceSharing
{
    internal DeviceSharing()
    {
    }

    private static IPlatformSharing Native => Device.Native?.Sharing ?? throw Device.NotSupported(nameof(Device.Sharing));

    /// <summary>Whether the platform has a share sheet.</summary>
    public bool IsSupported => Device.Native?.Sharing is not null;

    /// <summary>Shares <paramref name="text"/>. Completes with whether the share sheet was shown.</summary>
    public Task<bool> ShareTextAsync(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return DeviceTasks.OnUIThread(Native.ShareAsync(new PlatformShareRequest { Title = title, Text = text }), false);
    }

    /// <summary>Shares a link.</summary>
    public Task<bool> ShareUriAsync(string title, string uri)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        return DeviceTasks.OnUIThread(Native.ShareAsync(new PlatformShareRequest { Title = title, Uri = new Uri(uri, UriKind.Absolute), Text = uri }), false);
    }

    /// <summary>Shares a local file (an image, a document...).</summary>
    public Task<bool> ShareFileAsync(string title, string path, string? contentType = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return DeviceTasks.OnUIThread(Native.ShareAsync(new PlatformShareRequest { Title = title, Files = [(Path.GetFullPath(path), contentType)] }), false);
    }

    /// <summary>Shares local files.</summary>
    public Task<bool> ShareFilesAsync(string title, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        List<(string, string?)> files = [.. paths.Select(p => (Path.GetFullPath(p), (string?)null))];
        return DeviceTasks.OnUIThread(Native.ShareAsync(new PlatformShareRequest { Title = title, Files = files }), false);
    }

    /// <summary>
    ///  Shares files given as streams (the key is the file name): they are written to the cache folder first
    ///  (Wisej.NET Hybrid's <c>ShareFiles(title, files)</c>).
    /// </summary>
    public Task<bool> ShareFilesAsync(string title, IDictionary<string, Stream> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        IPlatformSharing native = Native;
        string directory = Path.Combine(Device.FileSystem.CacheDirectory, "share", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        List<(string, string?)> paths = [];
        foreach (KeyValuePair<string, Stream> pair in files)
        {
            string path = Path.Combine(directory, Path.GetFileName(pair.Key));
            using (FileStream output = File.Create(path))
            {
                pair.Value.CopyTo(output);
            }

            paths.Add((path, null));
        }

        return DeviceTasks.OnUIThread(native.ShareAsync(new PlatformShareRequest { Title = title, Files = paths }), false);
    }

    /// <summary>Shares <paramref name="text"/> (Wisej.NET Hybrid's <c>ShareText</c>; does not wait).</summary>
    public void ShareText(string title, string text) => _ = ShareTextAsync(title, text);

    /// <summary>Shares a link (Wisej.NET Hybrid's <c>ShareUri</c>; does not wait).</summary>
    public void ShareUri(string title, string uri) => _ = ShareUriAsync(title, uri);

    /// <summary>Shares files given as streams (Wisej.NET Hybrid's <c>ShareFiles</c>; does not wait).</summary>
    public void ShareFiles(string title, IDictionary<string, Stream> files) => _ = ShareFilesAsync(title, files);
}

/// <summary>
///  Photo and video pickers and the camera (Wisej.NET Hybrid's <c>DeviceMedia</c>). The results are local copies
///  (<see cref="FileResult"/>). Not supported on desktop and in a web page (use <see cref="Microsoft.Win32.OpenFileDialog"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceMedia
{
    internal DeviceMedia()
    {
    }

    private static IPlatformMediaPicker Native => Device.Native?.Media ?? throw Device.NotSupported(nameof(Device.Media));

    /// <summary>Whether the platform has photo/video pickers.</summary>
    public bool IsSupported => Device.Native?.Media is not null;

    /// <summary>Whether the device can capture photos and videos (a camera app is available).</summary>
    public bool CaptureSupported => Device.Native?.Media?.CaptureSupported ?? false;

    /// <summary>Picks a photo (the Android Photo Picker, or the document picker on older versions). <see langword="null"/>: cancelled.</summary>
    public Task<FileResult?> PickPhotoAsync() => PickOne(PlatformMediaKind.Photo);

    /// <summary>Picks a video. <see langword="null"/>: cancelled.</summary>
    public Task<FileResult?> PickVideoAsync() => PickOne(PlatformMediaKind.Video);

    /// <summary>
    ///  Picks up to <paramref name="maximumCount"/> photos and/or videos. Completes with an empty list when cancelled.
    /// </summary>
    public Task<IReadOnlyList<FileResult>> PickMultipleAsync(bool photos = true, bool videos = false, int maximumCount = 10)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCount, 1);
        PlatformMediaKind kind = (photos ? PlatformMediaKind.Photo : 0) | (videos ? PlatformMediaKind.Video : 0);
        if (kind == 0)
        {
            throw new ArgumentException("Pick photos, videos or both.");
        }

        return DeviceTasks.OnUIThread(All(Native.PickAsync(kind, maximumCount)), []);

        static async Task<IReadOnlyList<FileResult>> All(Task<IReadOnlyList<FileResult>?> pick)
            => await pick.ConfigureAwait(false) ?? [];
    }

    /// <summary>Takes a photo with the camera. <see langword="null"/>: cancelled.</summary>
    public Task<FileResult?> CapturePhotoAsync() => DeviceTasks.OnUIThread(Native.CaptureAsync(PlatformMediaKind.Photo), null);

    /// <summary>Records a video with the camera. <see langword="null"/>: cancelled.</summary>
    public Task<FileResult?> CaptureVideoAsync() => DeviceTasks.OnUIThread(Native.CaptureAsync(PlatformMediaKind.Video), null);

    /// <summary>Like <see cref="PickPhotoAsync"/>, waiting in a modal loop.</summary>
    public FileResult? PickPhoto() => DeviceTasks.Wait(PickPhotoAsync());

    /// <summary>Like <see cref="CapturePhotoAsync"/>, waiting in a modal loop.</summary>
    public FileResult? CapturePhoto() => DeviceTasks.Wait(CapturePhotoAsync());

    private static Task<FileResult?> PickOne(PlatformMediaKind kind)
    {
        return DeviceTasks.OnUIThread(First(Native.PickAsync(kind, 1)), null);

        static async Task<FileResult?> First(Task<IReadOnlyList<FileResult>?> pick)
            => await pick.ConfigureAwait(false) is { Count: > 0 } files ? files[0] : null;
    }
}

/// <summary>
///  The status bar (Wisej.NET Hybrid's <c>DeviceStatusBar</c>). On Android and iOS the windows are laid out edge to
///  edge: the status bar shows <see cref="BackColor"/> above the safe area. Without a platform status bar the properties keep
///  their values and have no effect.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceStatusBar
{
    private Color? _backColor;
    private StatusBarTextColor _textColor;
    private bool _visible = true;

    internal DeviceStatusBar()
    {
    }

    private static IPlatformStatusBar? Native => Device.Native?.StatusBar;

    /// <summary>Whether the platform has a status bar that the application can change.</summary>
    public bool IsSupported => Native is not null;

    /// <summary>Gets or sets the color behind the status bar (<see langword="null"/>: the default, the window's background).</summary>
    public Color? BackColor
    {
        get => Native is { } native ? FromPlatform(native.BackColor) : _backColor;
        set
        {
            _backColor = value;
            if (Native is { } native)
            {
                native.BackColor = value is { } color ? System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B) : System.Drawing.Color.Empty;
            }
        }
    }

    /// <summary>Gets or sets the color of the icons and text of the status bar.</summary>
    public StatusBarTextColor TextColor
    {
        get => Native?.TextColor ?? _textColor;
        set
        {
            _textColor = value;
            if (Native is { } native)
            {
                native.TextColor = value;
            }
        }
    }

    /// <summary>Gets or sets whether the status bar is shown (hidden: the windows use its space).</summary>
    public bool Visible
    {
        get => Native?.Visible ?? _visible;
        set
        {
            _visible = value;
            if (Native is { } native)
            {
                native.Visible = value;
            }
        }
    }

    private static Color? FromPlatform(System.Drawing.Color color) => color.IsEmpty ? null : Color.FromArgb(color.A, color.R, color.G, color.B);
}

/// <summary>
///  Deep links (Wisej.NET Hybrid's <c>DeviceAppLinks</c>): the application declares the links it handles (Android:
///  an intent filter on its activity; iOS: a URL scheme or associated domains, see docs/DEVICE.md) and receives them with <see cref="LinkReceived"/>.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceAppLinks
{
    private Uri? _lastUri;

    internal DeviceAppLinks()
    {
    }

    /// <summary>Whether the platform delivers deep links.</summary>
    public bool IsSupported => Device.Native?.AppLinks is not null;

    /// <summary>The link that launched the application, or <see langword="null"/>.</summary>
    public Uri? LaunchUri => Device.Native?.AppLinks?.LaunchUri;

    /// <summary>The last link received (the launch link included), or <see langword="null"/>.</summary>
    public Uri? LastUri => _lastUri ?? LaunchUri;

    /// <summary>
    ///  Raised on the UI thread when the application is opened with a link: at launch (once a handler is attached
    ///  after the start, check <see cref="LaunchUri"/>) or while it runs.
    /// </summary>
    public event EventHandler<AppLinkReceivedEventArgs>? LinkReceived;

    internal void OnLinkReceived(Uri uri)
    {
        _lastUri = uri;
        LinkReceived?.Invoke(this, new AppLinkReceivedEventArgs(uri));
    }
}
