// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Threading.Tasks;
using WpfNt.Web;

namespace WpfNt.Platform;

/// <summary>
/// Optional platform capability: the web page the application is shown in, for <see cref="Browser"/>. The browser
/// backend (WebAssembly: the application runs in the page) and the remote backend (the application runs on a server and
/// the page shows it) implement it; a platform returns it from <see cref="IPlatform.Browser"/>.
/// </summary>
/// <remarks>Members are called on the UI thread; <see cref="EvalAsync"/> completes from any thread.</remarks>
public interface IPlatformBrowser
{
    /// <summary>Gets what the browser says about itself and the page (as of the page's connection, for the remote backend).</summary>
    BrowserInfo Info { get; }

    /// <summary>Gets the culture of the browser's languages (the first one .NET knows), or null.</summary>
    System.Globalization.CultureInfo? Culture => Info.Culture();

    /// <summary>Gets the browser's time zone, or null when this system does not know it.</summary>
    System.TimeZoneInfo? TimeZone => Info.FindTimeZone();

    /// <summary>
    /// Runs a script in the page, in its global scope (an indirect <c>eval</c>): the value of its last statement, awaited
    /// when it is a promise, as JSON (<c>JSON.stringify</c>), or null for <c>undefined</c>. A script that throws, or whose
    /// value cannot be serialized, faults the task with a <see cref="BrowserScriptException"/>.
    /// </summary>
    Task<string?> EvalAsync(string script);

    /// <summary>
    /// Gets whether the page behaves as a phone or a tablet now (its primary pointer is coarse and cannot hover, or the
    /// browser says it is mobile): its date and time pickers are the browser's own.
    /// </summary>
    bool IsTouchUserInterface => Info.IsMobile;

    /// <summary>Downloads data in the browser as a file of this name; false when it was refused.</summary>
    bool Download(string fileName, byte[] data, string contentType);

    /// <summary>Opens a link in the page (a new tab, or the mail, phone or messages app); false when it was refused.</summary>
    bool OpenUri(string uri);

    /// <summary>
    /// Gets the value of a key in the application's part of the page's <c>localStorage</c> (its keys are prefixed with
    /// the application's path, so the applications of one site do not share them), or null.
    /// </summary>
    string? GetStorageItem(string key);

    /// <summary>Sets (or, with null, removes) a key in the application's <c>localStorage</c>.</summary>
    void SetStorageItem(string key, string? value);

    /// <summary>Gets the keys of the application's <c>localStorage</c>.</summary>
    IReadOnlyList<string> StorageKeys { get; }
}
