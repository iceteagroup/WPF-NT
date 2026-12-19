// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using WpfNt.Web;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The page of the remote backend (<see cref="Browser"/>): what its hello said, scripts run in it over the connection,
/// its localStorage (a copy kept for the session, so reads are synchronous), downloads and links (unless
/// <see cref="Remote.Downloading"/> or <see cref="Remote.OpeningUri"/> refuses them).
/// </summary>
internal sealed class RemoteBrowser : IPlatformBrowser
{
    /// <inheritdoc/>
    public bool IsTouchUserInterface => Remote.IsTouchUserInterface;

    public BrowserInfo Info => RemoteInterop.Remote?.Browser ?? BrowserInfo.Empty;

    /// <summary>
    /// Gets the culture of the browser's languages, with its hour cycle (it is the application's culture from the start,
    /// unless <c>WPFNT_REMOTE_CULTURE=server</c>).
    /// </summary>
    public CultureInfo? Culture => RemoteInterop.Remote?.Locale?.CreateCulture();

    /// <summary>
    /// Gets the browser's time zone, or null when the server does not know it. On Linux and macOS it is also the
    /// application's <see cref="TimeZoneInfo.Local"/> (through <c>TZ</c>, set when the platform starts).
    /// </summary>
    public TimeZoneInfo? TimeZone => RemoteInterop.Remote?.Locale?.FindTimeZone();

    public Task<string?> EvalAsync(string script)
        => RemoteInterop.Remote?.EvalAsync(script) ?? Task.FromException<string?>(new InvalidOperationException("WPF NT: no page is connected."));

    public bool Download(string fileName, byte[] data, string contentType) => Remote.Download(fileName, data, contentType);

    public bool OpenUri(string uri) => Remote.OpenUri(uri);

    public string? GetStorageItem(string key) => RemoteInterop.Remote?.GetStorageItem(key);

    public void SetStorageItem(string key, string? value) => RemoteInterop.Remote?.SetStorageItem(key, value);

    public IReadOnlyList<string> StorageKeys => RemoteInterop.Remote?.StorageKeys ?? [];
}
