// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The remote backend's settings and hooks (docs/REMOTE.md): what only a remote application decides. What is about the
/// page (its address, scripts, storage, the browser's culture and time zone) is <see cref="WpfNt.Web.Browser"/>, the same
/// for the WebAssembly backend.
/// The environment variables set the defaults; an application that references the backend can change them before its
/// first window, and see and refuse what goes between the server and its user's computer (the hooks, raised on the UI
/// thread before anything is written or sent).
/// </summary>
public static class Remote
{
    /// <summary>
    /// Gets or sets whether the application's main window is the page: it fills the browser's viewport, without a
    /// frame, and only code closes it (the default; <c>WPFNT_REMOTE_PAGE_MODE=0</c> turns it off). False: the main
    /// window floats on the page like the other windows, with a title bar the page draws. Read when the platform starts.
    /// </summary>
    public static bool MainWindowIsPage { get; set; } = Environment.GetEnvironmentVariable("WPFNT_REMOTE_PAGE_MODE") != "0";

    /// <summary>Gets or sets what the page shows when the application has ended.</summary>
    public static string EndPageText { get; set; } = "The application has ended. You can close this tab.";

    /// <summary>
    /// Gets or sets the touch-first look (the mobile scroll bars) instead of what the browser says
    /// (<c>WPFNT_REMOTE_TOUCH_UI=1</c> or <c>0</c>); null: the browser decides (a coarse pointer that cannot hover).
    /// </summary>
    public static bool? TouchUserInterface { get; set; } = Environment.GetEnvironmentVariable("WPFNT_REMOTE_TOUCH_UI") switch
    {
        "1" => true,
        "0" => false,
        _ => null,
    };

    /// <summary>
    /// Gets whether the page behaves as a touch-first device now: <see cref="TouchUserInterface"/> when it is set, else
    /// what the browser says (its primary pointer is coarse and cannot hover: a phone or a tablet); false before a page
    /// has connected.
    /// </summary>
    public static bool IsTouchUserInterface
    {
        get
        {
            if (TouchUserInterface is { } forced)
            {
                return forced;
            }

            double[]? screen = RemoteInterop.Remote?.ScreenInfo();
            return screen is { Length: > 5 } && screen[5] != 0;
        }
    }

    /// <summary>
    /// Raised before files from the user's computer are written on the server. Cancelled: the open dialog is cancelled
    /// or nothing is dropped, and the page says that the application refused the upload.
    /// </summary>
    public static event EventHandler<RemoteUploadEventArgs>? Uploading;

    /// <summary>Raised before a file is sent to the browser as a download. Cancelled: nothing is sent.</summary>
    public static event EventHandler<RemoteDownloadEventArgs>? Downloading;

    /// <summary>Raised before a link is opened in a new tab of the browser (<see cref="OpenUri"/>). Cancelled: nothing opens.</summary>
    public static event EventHandler<RemoteUriEventArgs>? OpeningUri;

    /// <summary>
    /// Raised before what the application copied is written to the browser's clipboard (the user's computer).
    /// Cancelled: it stays on the application's clipboard (a paste inside the application still gets it).
    /// </summary>
    public static event EventHandler<RemoteClipboardEventArgs>? WritingClipboard;

    /// <summary>Raised for an exception that a handler of the page's events threw (it is also written to the standard error).</summary>
    public static event Action<Exception>? UnhandledException;

    internal static bool AllowUpload(IReadOnlyList<string> names, IReadOnlyList<long> sizes) => Allow(Uploading, new RemoteUploadEventArgs(names, sizes));

    internal static bool AllowDownload(string name, long size) => Allow(Downloading, new RemoteDownloadEventArgs(name, size));

    internal static bool AllowUri(string uri) => Allow(OpeningUri, new RemoteUriEventArgs(uri));

    internal static bool AllowClipboard(string? text) => Allow(WritingClipboard, new RemoteClipboardEventArgs(text, false));

    private static bool Allow<T>(EventHandler<T>? handler, T e)
        where T : CancelEventArgs
    {
        if (handler is null)
        {
            return true;
        }

        try
        {
            handler(null, e);
            return !e.Cancel;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"wpf-nt: a Remote handler failed; refused: {ex}");
            return false;
        }
    }

    /// <summary>Has the browser download a file the application made (unless <see cref="Downloading"/> refuses it); false when refused.</summary>
    public static bool Download(string fileName, byte[] data, string contentType = "application/octet-stream")
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        if (!AllowDownload(fileName, data.LongLength))
        {
            return false;
        }

        RemoteInterop.Download(fileName, data, contentType);
        return true;
    }

    /// <summary>
    /// Opens a link in the browser (http and https in a new tab; mailto, tel, sms and geo in the app of the user's
    /// computer or phone), unless <see cref="OpeningUri"/> refuses it; false when refused or of another kind.
    /// </summary>
    public static bool OpenUri(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!IsPageLink(uri) || !AllowUri(uri))
        {
            return false;
        }

        RemoteInterop.OpenUri(uri);
        return true;
    }

    /// <summary>The links the page opens (client/wpf-nt-remote.js checks the same): nothing that runs anything.</summary>
    internal static bool IsPageLink(string uri)
        => Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.Scheme is "http" or "https" or "mailto" or "tel" or "sms" or "geo";

    /// <summary>Plays a short tone in the browser: the default system sound (<see cref="PlatformSystemSound.Beep"/>).</summary>
    public static void Beep() => RemoteInterop.PlaySystemSound((int)PlatformSystemSound.Beep);

    /// <summary>
    /// Turns off the browser's locale (<c>WPFNT_REMOTE_CULTURE=server</c>): the application keeps the server's culture
    /// and time zone.
    /// </summary>
    internal const string CultureVariable = "WPFNT_REMOTE_CULTURE";

    /// <summary>Makes the browser's locale the application's (the platform starts).</summary>
    internal static void ApplyLocale(RemoteHost host) => RemoteLocale.Apply(host.Locale, CultureVariable);

    /// <summary>Writes an exception of a page event's handler; the application goes on.</summary>
    internal static bool ReportUnhandled(Exception e)
    {
        Console.Error.WriteLine("WPF NT: unhandled exception: " + e);
        try
        {
            UnhandledException?.Invoke(e);
        }
        catch (Exception)
        {
        }

        return true;
    }

    /// <summary>Ends the application, as its user closing it would (Application.Shutdown on its dispatcher).</summary>
    internal static void ShutDownApplication()
    {
        System.Windows.Application? application = System.Windows.Application.Current;
        if (application is null)
        {
            Environment.Exit(0);
            return;
        }

        application.Dispatcher.BeginInvoke(() => application.Shutdown());
    }
}

/// <summary>Files from the user's computer about to be written on the server (<see cref="Remote.Uploading"/>).</summary>
public sealed class RemoteUploadEventArgs(IReadOnlyList<string> names, IReadOnlyList<long> sizes) : CancelEventArgs
{
    /// <summary>Gets the names of the files, as on the user's computer (without folders).</summary>
    public IReadOnlyList<string> Names { get; } = names;

    /// <summary>Gets the sizes of the files, in bytes.</summary>
    public IReadOnlyList<long> Sizes { get; } = sizes;
}

/// <summary>A file about to be downloaded by the browser (<see cref="Remote.Downloading"/>).</summary>
public sealed class RemoteDownloadEventArgs(string name, long size) : CancelEventArgs
{
    /// <summary>Gets the name the browser saves the file under.</summary>
    public string Name { get; } = name;

    /// <summary>Gets the size of the file, in bytes.</summary>
    public long Size { get; } = size;
}

/// <summary>A link about to be opened in the browser (<see cref="Remote.OpeningUri"/>).</summary>
public sealed class RemoteUriEventArgs(string uri) : CancelEventArgs
{
    /// <summary>Gets the link.</summary>
    public string Uri { get; } = uri;
}

/// <summary>What the application copied, about to be written to the browser's clipboard (<see cref="Remote.WritingClipboard"/>).</summary>
public sealed class RemoteClipboardEventArgs(string? text, bool isImage) : CancelEventArgs
{
    /// <summary>Gets the text, or null for an image.</summary>
    public string? Text { get; } = text;

    /// <summary>Gets whether an image is written instead of text.</summary>
    public bool IsImage { get; } = isImage;
}
