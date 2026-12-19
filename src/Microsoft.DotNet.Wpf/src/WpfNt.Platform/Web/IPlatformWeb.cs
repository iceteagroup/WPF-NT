// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Web;

/// <summary>
/// A web engine (docs/WEBVIEW.md): what WPF NT's WebView2 stand-in (<c>Microsoft.Web.WebView2.Core</c>,
/// <c>.Wpf</c>, <c>.WinForms</c>) uses instead of Microsoft Edge. The engines are the system's: WebKitGTK on Linux,
/// WKWebView on macOS and iOS, Android's WebView.
/// </summary>
public interface IPlatformWebEngine
{
    /// <summary>Gets the name of the engine, such as "WebKitGTK".</summary>
    string Name { get; }

    /// <summary>Gets the engine's version (the browser version string), or null when it cannot be loaded.</summary>
    string? Version { get; }

    /// <summary>
    /// Checks that the engine can run here (its libraries are installed, a display is available); otherwise returns
    /// false with a message that says what is missing.
    /// </summary>
    bool IsAvailable(out string? reason);

    /// <summary>
    /// Creates a browsing context (WebView2's environment and profile): its data folder, cookies and custom schemes.
    /// Throws <see cref="PlatformNotSupportedException"/> when the engine is not available.
    /// </summary>
    IPlatformWebContext CreateContext(PlatformWebContextOptions options);
}

/// <summary>Options of a browsing context.</summary>
public sealed class PlatformWebContextOptions
{
    /// <summary>Gets or sets the folder for persistent data (cookies, caches, local storage), or null for the engine's default.</summary>
    public string? DataFolder { get; set; }

    /// <summary>Gets or sets whether nothing is stored on disk (WebView2's InPrivate mode).</summary>
    public bool Ephemeral { get; set; }

    /// <summary>Gets or sets the preferred languages (for example "en-US"), or null for the system's.</summary>
    public string? Language { get; set; }

    /// <summary>Gets the custom URI schemes whose requests go to <see cref="IPlatformWebViewClient.OnResourceRequested"/>.</summary>
    public List<PlatformWebScheme> Schemes { get; } = new();
}

/// <summary>A custom URI scheme (WebView2's <c>CoreWebView2CustomSchemeRegistration</c>).</summary>
public sealed class PlatformWebScheme
{
    /// <summary>Creates a scheme registration.</summary>
    public PlatformWebScheme(string name) => Name = name;

    /// <summary>Gets the scheme name, without the colon.</summary>
    public string Name { get; }

    /// <summary>Gets or sets whether pages of the scheme are a secure context (as https).</summary>
    public bool TreatAsSecure { get; set; }

    /// <summary>Gets the origins allowed to load the scheme's resources ("*" for all).</summary>
    public List<string> AllowedOrigins { get; } = new();

    /// <summary>Gets or sets whether the scheme's URIs have an authority (<c>scheme://host/path</c>).</summary>
    public bool HasAuthorityComponent { get; set; }
}

/// <summary>A browsing context: creates views that share cookies, caches and custom schemes.</summary>
public interface IPlatformWebContext : IDisposable
{
    /// <summary>Creates a view. Its notifications go to <paramref name="client"/>, on the engine's thread.</summary>
    IPlatformWebView CreateView(IPlatformWebViewClient client);

    /// <summary>Gets the cookies sent to <paramref name="uri"/>, or all cookies when it is null or empty.</summary>
    Task<IReadOnlyList<PlatformWebCookie>> GetCookiesAsync(string? uri);

    /// <summary>Adds a cookie, or replaces the one with the same name, domain and path.</summary>
    Task SetCookieAsync(PlatformWebCookie cookie);

    /// <summary>Deletes a cookie (matched by name, domain and path).</summary>
    Task DeleteCookieAsync(PlatformWebCookie cookie);

    /// <summary>Deletes every cookie of the context.</summary>
    Task DeleteAllCookiesAsync();
}

/// <summary>A cookie.</summary>
public sealed class PlatformWebCookie
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Gets or sets the value.</summary>
    public string Value { get; set; } = "";

    /// <summary>Gets or sets the domain.</summary>
    public string Domain { get; set; } = "";

    /// <summary>Gets or sets the path.</summary>
    public string Path { get; set; } = "/";

    /// <summary>Gets or sets the expiry (UTC), or null for a session cookie.</summary>
    public DateTime? Expires { get; set; }

    /// <summary>Gets or sets whether scripts cannot read it.</summary>
    public bool HttpOnly { get; set; }

    /// <summary>Gets or sets whether it is sent over secure connections only.</summary>
    public bool Secure { get; set; }

    /// <summary>Gets or sets the SameSite policy: 0 none, 1 lax, 2 strict.</summary>
    public int SameSite { get; set; } = 1;
}

/// <summary>How a view's pixels reach the window.</summary>
public enum PlatformWebPresentation
{
    /// <summary>The engine renders off screen and hands over frames (<see cref="IPlatformWebView.ReadFrame"/>); WPF draws them and forwards input.</summary>
    Frames,

    /// <summary>The engine's own view is a child of the window's native view, placed over the element (<see cref="IPlatformWebView.SetHost"/>).</summary>
    NativeView,
}

/// <summary>Reads a frame: premultiplied BGRA pixels, top-down rows of <paramref name="stride"/> bytes.</summary>
public delegate void PlatformWebFrameReader(nint pixels, int width, int height, int stride, PixelRect dirty);

/// <summary>
/// One web view. Called on the thread that created it (the WPF thread); implementations that run the engine on a
/// thread of its own marshal the calls there.
/// </summary>
public interface IPlatformWebView : IDisposable
{
    /// <summary>Gets how the view's pixels reach the window.</summary>
    PlatformWebPresentation Presentation { get; }

    /// <summary>Navigates to an absolute URI.</summary>
    void Navigate(string uri);

    /// <summary>Shows an HTML document (origin <c>about:blank</c>, as WebView2's <c>NavigateToString</c>).</summary>
    void LoadHtml(string html);

    /// <summary>Reloads the page.</summary>
    void Reload();

    /// <summary>Stops loading.</summary>
    void Stop();

    /// <summary>Goes back in the history.</summary>
    void GoBack();

    /// <summary>Goes forward in the history.</summary>
    void GoForward();

    /// <summary>
    /// Runs a script in the main frame and returns its result as JSON ("null" for undefined, a thrown exception, or a
    /// value that has no JSON form).
    /// </summary>
    Task<string> ExecuteScriptAsync(string script);

    /// <summary>Adds a script that runs in every frame when its document is created, before the page's scripts.</summary>
    void AddUserScript(string id, string source);

    /// <summary>Removes a script added with <see cref="AddUserScript"/>.</summary>
    void RemoveUserScript(string id);

    /// <summary>Sends a message to the page: <c>chrome.webview</c>'s <c>message</c> event with <c>data</c> parsed from <paramref name="json"/>.</summary>
    void PostWebMessage(string json);

    /// <summary>
    /// Applies settings. WebView2 calls it when it creates the view (so the engine starts with WebView2's defaults,
    /// such as <see cref="PlatformWebSettings.DevToolsEnabled"/> true) and on every change of its settings.
    /// </summary>
    void ApplySettings(PlatformWebSettings settings);

    /// <summary>Gets the user agent string the engine sends.</summary>
    string UserAgent { get; }

    /// <summary>Sets the page zoom (1 is 100%).</summary>
    void SetZoom(double zoom);

    /// <summary>Sets the color behind the page (ARGB; alpha 0 makes the view transparent where the page draws nothing).</summary>
    void SetBackgroundColor(uint argb);

    /// <summary>
    /// Places the view: its size in logical units and the window's scale (device pixels per logical unit); for
    /// <see cref="PlatformWebPresentation.NativeView"/> also its position in the window's client area (logical units).
    /// </summary>
    void SetBounds(double x, double y, double width, double height, double scale);

    /// <summary>Shows or hides the view.</summary>
    void SetVisible(bool visible);

    /// <summary>
    /// For <see cref="PlatformWebPresentation.NativeView"/>: makes the view a child of the window's native view (null
    /// removes it from its window). Ignored by frame-presenting engines.
    /// </summary>
    void SetHost(IPlatformWindow? window);

    /// <summary>
    /// For <see cref="PlatformWebPresentation.Frames"/>: reads the newest frame (under the engine's frame lock) and
    /// clears its dirty area. Returns false when there is no frame yet.
    /// </summary>
    bool ReadFrame(PlatformWebFrameReader reader);

    /// <summary>For frames: a pointer event at a point of the view (logical units).</summary>
    void SendPointer(PlatformWebPointerEvent e);

    /// <summary>For frames: a key going down or up.</summary>
    void SendKey(PlatformWebKeyEvent e);

    /// <summary>For frames: text typed (after the key's down event).</summary>
    void SendText(string text);

    /// <summary>Gives the view the keyboard focus or takes it away.</summary>
    void SetFocus(bool focused);

    /// <summary>
    /// Opens the engine's developer tools (WebView2's <c>CoreWebView2.OpenDevToolsWindow</c>; called only while
    /// <see cref="PlatformWebSettings.DevToolsEnabled"/> is on). An engine that cannot open them from code throws
    /// <see cref="NotSupportedException"/> whose message says how they are opened there instead.
    /// </summary>
    void OpenDevTools();

    /// <summary>
    /// Renders the visible page into <paramref name="png"/> as a PNG image; false when the engine cannot (WebView2's
    /// <c>CapturePreviewAsync</c>).
    /// </summary>
    Task<bool> CapturePngAsync(Stream png);
}

/// <summary>Settings of a view (WebView2's <c>CoreWebView2Settings</c> that engines can apply).</summary>
public sealed class PlatformWebSettings
{
    /// <summary>Gets or sets whether scripts run.</summary>
    public bool ScriptEnabled { get; set; } = true;

    /// <summary>Gets or sets whether <c>chrome.webview.postMessage</c> and posted messages work.</summary>
    public bool WebMessageEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the engine's developer tools may open (true by default, as Microsoft's WebView2): WebKit's
    /// developer extras, WKWebView's <c>isInspectable</c>, Android's web contents debugging.
    /// </summary>
    public bool DevToolsEnabled { get; set; } = true;

    /// <summary>Gets or sets whether the engine's context menu opens.</summary>
    public bool ContextMenusEnabled { get; set; } = true;

    /// <summary>Gets or sets whether <c>alert</c>, <c>confirm</c> and <c>prompt</c> show the engine's dialogs.</summary>
    public bool ScriptDialogsEnabled { get; set; } = true;

    /// <summary>Gets or sets the user agent, or null for the engine's.</summary>
    public string? UserAgent { get; set; }
}

/// <summary>The kind of a pointer event.</summary>
public enum PlatformWebPointerKind
{
    /// <summary>The pointer moved.</summary>
    Move,

    /// <summary>A button went down.</summary>
    Down,

    /// <summary>A button went up.</summary>
    Up,

    /// <summary>The wheel turned.</summary>
    Wheel,

    /// <summary>The pointer entered the view.</summary>
    Enter,

    /// <summary>The pointer left the view.</summary>
    Leave,
}

/// <summary>Modifier keys and pressed buttons.</summary>
[Flags]
public enum PlatformWebModifiers
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Shift.</summary>
    Shift = 1,

    /// <summary>Control.</summary>
    Control = 2,

    /// <summary>Alt (Option).</summary>
    Alt = 4,

    /// <summary>The Windows, Super or Command key.</summary>
    Meta = 8,

    /// <summary>The left button is down.</summary>
    LeftButton = 16,

    /// <summary>The middle button is down.</summary>
    MiddleButton = 32,

    /// <summary>The right button is down.</summary>
    RightButton = 64,
}

/// <summary>A pointer event of a frame-presenting view.</summary>
public readonly record struct PlatformWebPointerEvent(
    PlatformWebPointerKind Kind,
    double X,
    double Y,
    int Button,
    int ClickCount,
    double WheelX,
    double WheelY,
    PlatformWebModifiers Modifiers);

/// <summary>
/// A key event of a frame-presenting view. <see cref="Key"/> is a key name of the W3C <c>KeyboardEvent.key</c>
/// values for keys that type no text ("Enter", "ArrowLeft", "F5", "Backspace", ...) or the character for character
/// keys pressed with Control, Alt or Meta ("c" for Ctrl+C).
/// </summary>
public readonly record struct PlatformWebKeyEvent(string Key, bool IsDown, bool IsRepeat, PlatformWebModifiers Modifiers);

/// <summary>A navigation about to start.</summary>
public sealed class PlatformWebNavigation
{
    /// <summary>Gets or sets the engine's identifier of the navigation.</summary>
    public ulong Id { get; init; }

    /// <summary>Gets or sets the URI.</summary>
    public string Uri { get; init; } = "";

    /// <summary>Gets or sets whether a user gesture started it.</summary>
    public bool IsUserInitiated { get; init; }

    /// <summary>Gets or sets whether it is a redirect.</summary>
    public bool IsRedirected { get; init; }

    /// <summary>Gets or sets whether it is the main frame's (false: a child frame's).</summary>
    public bool IsMainFrame { get; init; } = true;

    /// <summary>Gets or sets the HTTP method.</summary>
    public string Method { get; init; } = "GET";

    /// <summary>Gets the request headers.</summary>
    public List<KeyValuePair<string, string>> Headers { get; init; } = new();
}

/// <summary>Why a navigation failed (WebView2's <c>CoreWebView2WebErrorStatus</c> values).</summary>
public enum PlatformWebError
{
    /// <summary>No error, or unknown.</summary>
    Unknown = 0,

    /// <summary>The certificate's name does not match.</summary>
    CertificateCommonNameIsIncorrect = 1,

    /// <summary>The certificate expired.</summary>
    CertificateExpired = 2,

    /// <summary>The client certificate has errors.</summary>
    ClientCertificateContainsErrors = 3,

    /// <summary>The certificate was revoked.</summary>
    CertificateRevoked = 4,

    /// <summary>The certificate is invalid.</summary>
    CertificateIsInvalid = 5,

    /// <summary>The server cannot be reached.</summary>
    ServerUnreachable = 6,

    /// <summary>The connection timed out.</summary>
    Timeout = 7,

    /// <summary>The server's response is invalid.</summary>
    ErrorHttpInvalidServerResponse = 8,

    /// <summary>The connection was aborted.</summary>
    ConnectionAborted = 9,

    /// <summary>The connection was reset.</summary>
    ConnectionReset = 10,

    /// <summary>The network is down.</summary>
    Disconnected = 11,

    /// <summary>No connection could be made.</summary>
    CannotConnect = 12,

    /// <summary>The host name was not found.</summary>
    HostNameNotResolved = 13,

    /// <summary>The navigation was canceled (stopped, replaced, or canceled in NavigationStarting).</summary>
    OperationCanceled = 14,

    /// <summary>A redirect failed.</summary>
    RedirectFailed = 15,

    /// <summary>Another error.</summary>
    UnexpectedError = 16,
}

/// <summary>A request for a resource of a custom scheme.</summary>
public sealed class PlatformWebRequest
{
    /// <summary>Gets or sets the URI.</summary>
    public string Uri { get; init; } = "";

    /// <summary>Gets or sets the HTTP method.</summary>
    public string Method { get; init; } = "GET";

    /// <summary>Gets the request headers.</summary>
    public List<KeyValuePair<string, string>> Headers { get; init; } = new();

    /// <summary>Gets or sets the body, or null.</summary>
    public byte[]? Body { get; init; }

    /// <summary>Gets or sets whether the request loads the main frame's document.</summary>
    public bool IsMainFrameDocument { get; init; }
}

/// <summary>The response to a <see cref="PlatformWebRequest"/>.</summary>
public sealed class PlatformWebResponse
{
    /// <summary>Gets or sets the HTTP status code.</summary>
    public int StatusCode { get; set; } = 200;

    /// <summary>Gets or sets the reason phrase.</summary>
    public string ReasonPhrase { get; set; } = "OK";

    /// <summary>Gets the headers.</summary>
    public List<KeyValuePair<string, string>> Headers { get; } = new();

    /// <summary>Gets or sets the body.</summary>
    public byte[] Body { get; set; } = Array.Empty<byte>();

    /// <summary>Gets the Content-Type header's value, or null.</summary>
    public string? ContentType
    {
        get
        {
            foreach (KeyValuePair<string, string> header in Headers)
            {
                if (string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    return header.Value;
                }
            }

            return null;
        }
    }
}

/// <summary>The kind of a permission request.</summary>
public enum PlatformWebPermission
{
    /// <summary>Another permission.</summary>
    Unknown = 0,

    /// <summary>The microphone.</summary>
    Microphone = 1,

    /// <summary>The camera.</summary>
    Camera = 2,

    /// <summary>The location.</summary>
    Geolocation = 3,

    /// <summary>Notifications.</summary>
    Notifications = 4,

    /// <summary>Other sensors.</summary>
    OtherSensors = 5,

    /// <summary>Reading the clipboard.</summary>
    ClipboardRead = 6,
}

/// <summary>Why the engine's process ended.</summary>
public enum PlatformWebProcessFailure
{
    /// <summary>It crashed.</summary>
    Crashed,

    /// <summary>It used too much memory.</summary>
    OutOfMemory,

    /// <summary>It was terminated.</summary>
    Terminated,

    /// <summary>It stopped responding.</summary>
    Unresponsive,
}

/// <summary>The cursor the page asks for (frame-presenting views).</summary>
public enum PlatformWebCursor
{
    /// <summary>The arrow.</summary>
    Arrow,

    /// <summary>A hand (links).</summary>
    Hand,

    /// <summary>The text beam (editable or selectable text).</summary>
    IBeam,
}

/// <summary>An item of a <c>&lt;select&gt;</c> popup.</summary>
public readonly record struct PlatformWebMenuItem(string Label, bool IsEnabled, bool IsSelected, bool IsGroupLabel);

/// <summary>
/// Receives a view's notifications, on the engine's thread (which may not be the WPF thread). Methods with a
/// callback may answer later, from any thread; an engine waits for the answer before it continues the request.
/// </summary>
public interface IPlatformWebViewClient
{
    /// <summary>A navigation starts; answer true to let it go on, false to cancel it.</summary>
    void OnNavigationStarting(PlatformWebNavigation navigation, Action<bool> decide);

    /// <summary>The navigation's response arrived and the new document starts loading.</summary>
    void OnContentLoading(ulong navigationId);

    /// <summary>The URI of the view changed; <paramref name="isNewDocument"/> is false for in-page navigations.</summary>
    void OnSourceChanged(string uri, bool isNewDocument);

    /// <summary>The history changed (back and forward availability).</summary>
    void OnHistoryChanged(bool canGoBack, bool canGoForward);

    /// <summary>The document's DOMContentLoaded event ran.</summary>
    void OnDomContentLoaded(ulong navigationId);

    /// <summary>A navigation ended.</summary>
    void OnNavigationCompleted(ulong navigationId, bool success, int httpStatusCode, PlatformWebError error);

    /// <summary>The document's title changed.</summary>
    void OnTitleChanged(string title);

    /// <summary>The page sent a message with <c>chrome.webview.postMessage</c> (its JSON form) from a page at <paramref name="sourceUri"/>.</summary>
    void OnWebMessage(string json, string sourceUri);

    /// <summary>A resource of a custom scheme is requested; answer the response (null: 404).</summary>
    void OnResourceRequested(PlatformWebRequest request, Action<PlatformWebResponse?> respond);

    /// <summary>The page opens a window (<c>window.open</c>, a link with a target); answer true when the host handled it.</summary>
    void OnNewWindowRequested(string uri, bool isUserInitiated, Action<bool> handled);

    /// <summary>The page asks for a permission; answer true (allow), false (deny) or null (the engine's default).</summary>
    void OnPermissionRequested(PlatformWebPermission permission, string uri, bool isUserInitiated, Action<bool?> decide);

    /// <summary>A server asks for credentials (HTTP basic or digest); answer them, or null to cancel.</summary>
    void OnAuthenticationRequested(string uri, string realm, Action<(string UserName, string Password)?> respond);

    /// <summary>The page called <c>window.close()</c>.</summary>
    void OnCloseRequested();

    /// <summary>The engine's web content process ended.</summary>
    void OnProcessFailed(PlatformWebProcessFailure failure);

    /// <summary>For frames: a new frame is ready (<see cref="IPlatformWebView.ReadFrame"/>).</summary>
    void OnFrameReady();

    /// <summary>For frames: the cursor changed.</summary>
    void OnCursorChanged(PlatformWebCursor cursor);

    /// <summary>The text of the status bar changed (the URI under the pointer).</summary>
    void OnStatusTextChanged(string text);

    /// <summary>
    /// For frames: a <c>&lt;select&gt;</c> opens its list at <paramref name="bounds"/> (logical units, view
    /// coordinates). Answer the chosen index, or -1 when the list was dismissed.
    /// </summary>
    void OnShowOptionMenu(IReadOnlyList<PlatformWebMenuItem> items, PlatformWebRect bounds, Action<int> choose);
}

/// <summary>A rectangle in logical units.</summary>
public readonly record struct PlatformWebRect(double X, double Y, double Width, double Height);
