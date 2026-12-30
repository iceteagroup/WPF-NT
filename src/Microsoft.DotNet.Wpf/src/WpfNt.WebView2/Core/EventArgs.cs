// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;

namespace Microsoft.Web.WebView2.Core;

/// <summary>Lets an event handler answer later: the request waits until <see cref="Complete"/>.</summary>
public class CoreWebView2Deferral
{
    private Action? _complete;

    internal CoreWebView2Deferral(Action complete) => _complete = complete;

    /// <summary>Completes the deferred event.</summary>
    public void Complete() => Interlocked.Exchange(ref _complete, null)?.Invoke();
}

/// <summary>Deferral bookkeeping of an event's arguments: the request waits until every deferral completes.</summary>
internal sealed class DeferralState
{
    private int _deferrals;
    private Action? _resume;

    internal CoreWebView2Deferral Get()
    {
        Interlocked.Increment(ref _deferrals);
        return new CoreWebView2Deferral(Release);
    }

    /// <summary>After the handlers ran: runs <paramref name="resume"/> now, or when the last deferral completes.</summary>
    internal void WhenComplete(Action resume)
    {
        _resume = resume;
        Release();
    }

    private void Release()
    {
        if (Interlocked.Decrement(ref _deferrals) < 0)
        {
            Interlocked.Exchange(ref _resume, null)?.Invoke();
        }
    }
}

/// <summary>A navigation is about to start.</summary>
public class CoreWebView2NavigationStartingEventArgs : EventArgs
{
    internal CoreWebView2NavigationStartingEventArgs(string uri, bool isUserInitiated, bool isRedirected, ulong navigationId, CoreWebView2HttpRequestHeaders headers)
    {
        Uri = uri;
        IsUserInitiated = isUserInitiated;
        IsRedirected = isRedirected;
        NavigationId = navigationId;
        RequestHeaders = headers;
    }

    /// <summary>Gets the URI.</summary>
    public string Uri { get; }

    /// <summary>Gets whether a user gesture started it.</summary>
    public bool IsUserInitiated { get; }

    /// <summary>Gets whether it is a redirect.</summary>
    public bool IsRedirected { get; }

    /// <summary>Gets the request headers (changes are not sent).</summary>
    public CoreWebView2HttpRequestHeaders RequestHeaders { get; }

    /// <summary>Gets or sets whether the navigation is canceled.</summary>
    public bool Cancel { get; set; }

    /// <summary>Gets the navigation's identifier.</summary>
    public ulong NavigationId { get; }

    /// <summary>Gets or sets additional allowed frame ancestors (ignored).</summary>
    public string AdditionalAllowedFrameAncestors { get; set; } = "";

    /// <summary>Gets the kind of navigation (reported as a new document).</summary>
    public CoreWebView2NavigationKind NavigationKind => CoreWebView2NavigationKind.NewDocument;
}

/// <summary>A navigation's response arrived; the new document is loading.</summary>
public class CoreWebView2ContentLoadingEventArgs : EventArgs
{
    internal CoreWebView2ContentLoadingEventArgs(ulong navigationId) => NavigationId = navigationId;

    /// <summary>Gets whether the content is an error page.</summary>
    public bool IsErrorPage { get; init; }

    /// <summary>Gets the navigation's identifier.</summary>
    public ulong NavigationId { get; }
}

/// <summary>The source URI changed.</summary>
public class CoreWebView2SourceChangedEventArgs : EventArgs
{
    internal CoreWebView2SourceChangedEventArgs(bool isNewDocument) => IsNewDocument = isNewDocument;

    /// <summary>Gets whether a new document was loaded (false for in-page navigations).</summary>
    public bool IsNewDocument { get; }
}

/// <summary>The document's DOMContentLoaded event ran.</summary>
public class CoreWebView2DOMContentLoadedEventArgs : EventArgs
{
    internal CoreWebView2DOMContentLoadedEventArgs(ulong navigationId) => NavigationId = navigationId;

    /// <summary>Gets the navigation's identifier.</summary>
    public ulong NavigationId { get; }
}

/// <summary>A navigation ended.</summary>
public class CoreWebView2NavigationCompletedEventArgs : EventArgs
{
    internal CoreWebView2NavigationCompletedEventArgs(bool isSuccess, CoreWebView2WebErrorStatus status, ulong navigationId, int httpStatusCode)
    {
        IsSuccess = isSuccess;
        WebErrorStatus = status;
        NavigationId = navigationId;
        HttpStatusCode = httpStatusCode;
    }

    /// <summary>Gets whether the navigation succeeded.</summary>
    public bool IsSuccess { get; }

    /// <summary>Gets why it failed.</summary>
    public CoreWebView2WebErrorStatus WebErrorStatus { get; }

    /// <summary>Gets the navigation's identifier.</summary>
    public ulong NavigationId { get; }

    /// <summary>Gets the HTTP status code of the main document (0 when there was no HTTP response).</summary>
    public int HttpStatusCode { get; }
}

/// <summary>The page sent a message with <c>window.chrome.webview.postMessage</c>.</summary>
public class CoreWebView2WebMessageReceivedEventArgs : EventArgs
{
    internal CoreWebView2WebMessageReceivedEventArgs(string source, string json)
    {
        Source = source;
        WebMessageAsJson = json;
    }

    /// <summary>Gets the URI of the document that sent the message.</summary>
    public string Source { get; }

    /// <summary>Gets the message as JSON.</summary>
    public string WebMessageAsJson { get; }

    /// <summary>Gets the message as a string; throws <see cref="ArgumentException"/> when the message is not a string.</summary>
    public string TryGetWebMessageAsString()
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(WebMessageAsJson);
            if (document.RootElement.ValueKind == JsonValueKind.String)
            {
                return document.RootElement.GetString()!;
            }
        }
        catch (JsonException)
        {
        }

        throw new ArgumentException("The web message is not a string.");
    }

    /// <summary>Gets the additional objects (none: postMessageWithAdditionalObjects sends the message only).</summary>
    public IReadOnlyList<object> AdditionalObjects => Array.Empty<object>();
}

/// <summary>The page opens a new window.</summary>
public class CoreWebView2NewWindowRequestedEventArgs : EventArgs
{
    internal readonly DeferralState Deferrals = new();

    /// <summary>Takes a deferral: the request waits until it completes.</summary>
    public CoreWebView2Deferral GetDeferral() => Deferrals.Get();

    internal CoreWebView2NewWindowRequestedEventArgs(string uri, bool isUserInitiated)
    {
        Uri = uri;
        IsUserInitiated = isUserInitiated;
    }

    /// <summary>Gets the URI.</summary>
    public string Uri { get; }

    /// <summary>Gets or sets the web view to open the URI in (it navigates there; the opener relation is not kept).</summary>
    public CoreWebView2? NewWindow { get; set; }

    /// <summary>Gets or sets whether the application handled the request. Unhandled requests open the URI in the system's browser.</summary>
    public bool Handled { get; set; }

    /// <summary>Gets whether a user gesture opened it.</summary>
    public bool IsUserInitiated { get; }

    /// <summary>Gets the window's name (not reported: empty).</summary>
    public string Name => "";

    /// <summary>Gets the requested window features (not reported: defaults).</summary>
    public CoreWebView2WindowFeatures WindowFeatures { get; } = new();
}

/// <summary>Window features of a <see cref="CoreWebView2NewWindowRequestedEventArgs"/>.</summary>
public class CoreWebView2WindowFeatures
{
    internal CoreWebView2WindowFeatures()
    {
    }

    public bool HasPosition => false;

    public bool HasSize => false;

    public uint Left => 0;

    public uint Top => 0;

    public uint Width => 0;

    public uint Height => 0;

    public bool ShouldDisplayMenuBar => true;

    public bool ShouldDisplayStatus => true;

    public bool ShouldDisplayToolbar => true;

    public bool ShouldDisplayScrollBars => true;
}

/// <summary>The page asks for a permission.</summary>
public class CoreWebView2PermissionRequestedEventArgs : EventArgs
{
    internal readonly DeferralState Deferrals = new();

    /// <summary>Takes a deferral: the request waits until it completes.</summary>
    public CoreWebView2Deferral GetDeferral() => Deferrals.Get();

    internal CoreWebView2PermissionRequestedEventArgs(string uri, CoreWebView2PermissionKind kind, bool isUserInitiated)
    {
        Uri = uri;
        PermissionKind = kind;
        IsUserInitiated = isUserInitiated;
    }

    /// <summary>Gets the origin of the page (<c>https://example.com/</c>).</summary>
    public string Uri { get; }

    /// <summary>Gets the permission.</summary>
    public CoreWebView2PermissionKind PermissionKind { get; }

    /// <summary>Gets whether a user gesture asked; false where the engine does not tell.</summary>
    public bool IsUserInitiated { get; }

    /// <summary>
    /// Gets or sets the answer; <see cref="CoreWebView2PermissionState.Default"/> is the engine's own: WebKitGTK and Android
    /// deny, WKWebView asks the user.
    /// </summary>
    public CoreWebView2PermissionState State { get; set; }

    /// <summary>Gets or sets whether the request was handled.</summary>
    public bool Handled { get; set; }

    /// <summary>Gets or sets whether the answer is remembered (ignored).</summary>
    public bool SavesInProfile { get; set; } = true;
}

/// <summary>A server asks for HTTP credentials.</summary>
public class CoreWebView2BasicAuthenticationRequestedEventArgs : EventArgs
{
    internal readonly DeferralState Deferrals = new();

    /// <summary>Takes a deferral: the request waits until it completes.</summary>
    public CoreWebView2Deferral GetDeferral() => Deferrals.Get();

    internal CoreWebView2BasicAuthenticationRequestedEventArgs(string uri, string challenge)
    {
        Uri = uri;
        Challenge = challenge;
    }

    /// <summary>Gets the URI (the server's origin).</summary>
    public string Uri { get; }

    /// <summary>Gets the challenge (the realm).</summary>
    public string Challenge { get; }

    /// <summary>Gets the response the handler fills in.</summary>
    public CoreWebView2BasicAuthenticationResponse Response { get; } = new();

    /// <summary>Gets or sets whether the request is canceled.</summary>
    public bool Cancel { get; set; }
}

/// <summary>The credentials of a <see cref="CoreWebView2BasicAuthenticationRequestedEventArgs"/>.</summary>
public class CoreWebView2BasicAuthenticationResponse
{
    internal CoreWebView2BasicAuthenticationResponse()
    {
    }

    /// <summary>Gets or sets the user name.</summary>
    public string? UserName { get; set; }

    /// <summary>Gets or sets the password.</summary>
    public string? Password { get; set; }
}

/// <summary>A process of the engine failed.</summary>
public class CoreWebView2ProcessFailedEventArgs : EventArgs
{
    internal CoreWebView2ProcessFailedEventArgs(CoreWebView2ProcessFailedKind kind, CoreWebView2ProcessFailedReason reason)
    {
        ProcessFailedKind = kind;
        Reason = reason;
    }

    /// <summary>Gets which process failed (the web content process: <see cref="CoreWebView2ProcessFailedKind.RenderProcessExited"/>).</summary>
    public CoreWebView2ProcessFailedKind ProcessFailedKind { get; }

    /// <summary>Gets why.</summary>
    public CoreWebView2ProcessFailedReason Reason { get; }

    /// <summary>Gets the exit code (not reported: 1).</summary>
    public int ExitCode => 1;

    /// <summary>Gets the process description.</summary>
    public string ProcessDescription => "web content process";

    /// <summary>Gets the failing module (not reported: empty).</summary>
    public string FailureSourceModulePath => "";

    /// <summary>Gets the frames of the failed process (not reported: empty).</summary>
    public IReadOnlyList<object> FrameInfosForFailedProcess => Array.Empty<object>();
}

/// <summary>Not raised on WPF NT: the engine runs in the application's process.</summary>
public class CoreWebView2BrowserProcessExitedEventArgs : EventArgs
{
    internal CoreWebView2BrowserProcessExitedEventArgs()
    {
    }

    public int BrowserProcessId => Environment.ProcessId;
}

/// <summary>The control's CoreWebView2 initialization ended.</summary>
public class CoreWebView2InitializationCompletedEventArgs : EventArgs
{
    /// <summary>Creates the arguments.</summary>
    public CoreWebView2InitializationCompletedEventArgs(Exception? ex = null) => InitializationException = ex;

    /// <summary>Gets whether initialization succeeded.</summary>
    public bool IsSuccess => InitializationException is null;

    /// <summary>Gets the error, or null.</summary>
    public Exception? InitializationException { get; }
}

/// <summary>The page called <c>window.close()</c> (the <see cref="CoreWebView2.WindowCloseRequested"/> event has object arguments in the SDK).</summary>
internal static class WindowCloseRequestedArgs
{
    internal static readonly object Instance = new();
}

/// <summary>The status bar text changed (arguments of <see cref="CoreWebView2.StatusBarTextChanged"/>).</summary>
internal static class StatusBarArgs
{
    internal static readonly object Instance = new();
}

/// <summary>A key event the web view did not handle, offered to the host (WPF NT raises it for keys WPF sees first).</summary>
public class CoreWebView2AcceleratorKeyPressedEventArgs : EventArgs
{
    internal CoreWebView2AcceleratorKeyPressedEventArgs(CoreWebView2KeyEventKind kind, uint virtualKey)
    {
        KeyEventKind = kind;
        VirtualKey = virtualKey;
    }

    public CoreWebView2KeyEventKind KeyEventKind { get; }

    public uint VirtualKey { get; }

    public int KeyEventLParam => 0;

    public bool Handled { get; set; }

    public bool IsBrowserAcceleratorKeyEnabled { get; set; } = true;
}

/// <summary>The web view wants the focus to move out (Tab past its last element).</summary>
public class CoreWebView2MoveFocusRequestedEventArgs : EventArgs
{
    internal CoreWebView2MoveFocusRequestedEventArgs(CoreWebView2MoveFocusReason reason) => Reason = reason;

    public CoreWebView2MoveFocusReason Reason { get; }

    public bool Handled { get; set; }
}

/// <summary>A JavaScript dialog opens (raised only when <see cref="CoreWebView2Settings.AreDefaultScriptDialogsEnabled"/> is false; not raised by WPF NT's engines yet).</summary>
public class CoreWebView2ScriptDialogOpeningEventArgs : EventArgs
{
    internal readonly DeferralState Deferrals = new();

    /// <summary>Takes a deferral: the request waits until it completes.</summary>
    public CoreWebView2Deferral GetDeferral() => Deferrals.Get();

    internal CoreWebView2ScriptDialogOpeningEventArgs()
    {
    }

    public string Uri => "";

    public CoreWebView2ScriptDialogKind Kind => CoreWebView2ScriptDialogKind.Alert;

    public string Message => "";

    public string DefaultText => "";

    public string ResultText { get; set; } = "";

    public void Accept()
    {
    }
}
