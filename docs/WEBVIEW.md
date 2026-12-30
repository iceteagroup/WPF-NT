# WebView2

Applications that show web content with Microsoft's WebView2 (Microsoft Edge in a control) get WPF NT's stand-in on
Linux, macOS, iOS and Android: assemblies with the names and public key of the WebView2 SDK's
(`Microsoft.Web.WebView2.Core`, `Microsoft.Web.WebView2.Wpf`, `Microsoft.Web.WebView2.WinForms`) whose web engine is
the platform's own. Code written against the SDK compiles and binds unchanged; the subset of the API below works,
the rest throws `NotSupportedException` with a message saying why. On Windows applications keep Microsoft's WebView2:
the stand-in is not meant to replace it there.

It was written from Microsoft's public WebView2 API reference (learn.microsoft.com) and the documented behaviour, for
running unmodified WPF applications such as LINQPad, whose query results are a WebView2 page.

## Engines

| Platform | Engine | How the page reaches the window | Status |
|---|---|---|---|
| Linux (and the BSDs) | WebKitGTK (webkit2gtk-4.1, GTK 3), `WpfNt.Platform.Web.WebKitGtk` | Off screen: a GTK offscreen window; its damage is copied (cairo) into a frame buffer that the WPF control draws; WPF's pointer, wheel, keyboard, text and focus input is replayed as GDK events | Verified (Xvfb, X11 backend): see "Tests" |
| macOS | WKWebView, `WpfNt.Platform.MacOS.MacWebEngine` | Native view: the `WKWebView` is placed above the window's content view, over the control | Compiles; not run (no Mac here) |
| iOS | WKWebView, `WpfNt.Platform.iOS.IosWebEngine` | Native view in the host view, over the control | Written against the Microsoft.iOS bindings; not compiled here (`eng/WPF-NT/ios-compile-check.sh` in CI checks it) and not run |
| Android | `android.webkit.WebView`, `WpfNt.Platform.Android.AndroidWebEngine` | Native view above the WPF surface, over the control | Written against the Android bindings; not compiled here (the Android CI job builds the backend) and not run |
| Windows | Microsoft's WebView2 | | The stand-in is not shipped |
| Headless | `HeadlessWebEngine`: no scripts, no network; custom schemes answered by the application, frames of the background color | Frames | The headless platform's default (tests) |

Selection (`WpfNt.Platform.Web.PlatformWeb`, as `PlatformMedia` for media): `PlatformWeb.Use(...)`; else
`NativeUI.WebView` (the `WpfNt.WebView` AppContext switch or the `WPFNT_WEBVIEW` environment variable: `WebKitGTK`,
`Headless`, `None`; `Native`, the default, goes on); else the platform backend's engine
(`IPlatform.Web`: WKWebView on macOS and iOS, Android's WebView); else the operating system's default (WebKitGTK on
Linux). `CoreWebView2Environment.CreateAsync` throws `WebView2RuntimeNotFoundException` (as with a missing Edge
runtime) when the engine cannot run, with the reason: WebKitGTK not installed (`apt install libwebkit2gtk-4.1-0`,
`dnf install webkit2gtk4.1`), older than 2.40, or no display.

### Linux: installing WebKitGTK

WPF NT's WebView2 needs WebKitGTK 4.1 (`libwebkit2gtk-4.1.so.0`, the GTK 3 build of WebKit; WebKitGTK 6.0, the
GTK 4 build, is not used: WPF NT draws the page from a GTK 3 offscreen window). It is not part of WPF NT and not
always installed: Ubuntu 24.04 server and container images do not have it, and a desktop install has it only when
another application pulled it in. Install it with the distribution's package:

```sh
sudo apt install libwebkit2gtk-4.1-0     # Debian, Ubuntu
sudo dnf install webkit2gtk4.1           # Fedora
sudo pacman -S webkit2gtk-4.1            # Arch
```

Without it, nothing is loaded and the application keeps running: `CoreWebView2Environment.CreateAsync` (and so
`EnsureCoreWebView2Async` and setting `Source`) throws `WebView2RuntimeNotFoundException` with the message
"WPF NT: WebView2 needs WebKitGTK 4.1 (libwebkit2gtk-4.1.so.0), which is not installed. Install it with your package
manager: 'sudo apt install libwebkit2gtk-4.1-0' (Debian, Ubuntu), ...", as Microsoft's WebView2 does when the Edge
runtime is missing; the WPF control reports it in `CoreWebView2InitializationCompleted` and shows no page. `wpf-nt
check` (docs/RUNNER.md) reports whether it is installed.

### WebKit's sandbox

WebKitGTK can run web pages in a sandbox made with bubblewrap (`bwrap`), which keeps the user's files and the network
from a page that breaks out of the engine. It is off by default, as in WebKitGTK 4.1 itself, so that web views work on
every distribution. `NativeUI.WebViewSandbox = true` (or `WpfNt.WebViewSandbox`, `WPFNT_WEBVIEWSANDBOX=1`), set before
the first web view, turns it on for the application: consider it when the application shows pages it does not control.

The sandbox needs unprivileged user namespaces. Ubuntu 24.04 does not allow them (AppArmor,
`kernel.apparmor_restrict_unprivileged_userns`), and WebKit then ends the whole process. WPF NT tests the sandbox
first and throws `WebView2RuntimeNotFoundException` with the reason and what to do. Ubuntu's own profile allows it,
once per computer:

```sh
sudo apt install apparmor-profiles
sudo cp /usr/share/apparmor/extra-profiles/bwrap-userns-restrict /etc/apparmor.d/
sudo apparmor_parser -r /etc/apparmor.d/bwrap-userns-restrict
```

### WebKitGTK: why off screen

The alternative, a native child window in the X11 backend's window at the control's bounds, would have been simpler
and faster but works with the X11 backend only (not SDL on Wayland), draws above every WPF pixel (the "airspace"
problem of HwndHost), needs cross-connection focus handling, and is invisible to WPF snapshots. Off screen, the page
is ordinary WPF content: it is clipped, transformed, faded and captured like an image, works with every desktop
backend, and pops up WPF's own menus. The cost is a copy of the damaged area per frame (cairo into the frame buffer,
then `WriteableBitmap.WritePixels`), fine for documents and result grids, heavier for full-screen video.

Threads: GTK and WebKit run on a thread of their own ("WPF NT WebKitGTK", `gtk_main`); every GTK call is queued there
(`g_idle_add_full`), and WebKit's notifications are posted to the controller's synchronization context (the WPF
dispatcher), where WebView2's events are raised. Requests that need an answer (navigation decisions, custom scheme
requests, permissions, credentials, `<select>` lists) are held in WebKit (referenced policy decisions and requests)
until the WPF thread answers, so neither thread waits for the other. HiDPI: the offscreen window has the control's
size in device pixels and WebKit's zoom is `ZoomFactor` times the window's scale, so CSS pixels are WPF's device
independent units.

Input: mouse buttons (with double and triple clicks), moves, enter and leave, the wheel (smooth deltas; Ctrl+wheel
zooms the control when `IsZoomControlEnabled`), keys that type no text (arrows, Enter, Tab, Backspace, Delete,
Home/End, Page Up/Down, F1 to F24, Escape, modifiers) and character keys with Control, Alt or Meta (Ctrl+C, Ctrl+A,
...) as key events; typed text from WPF's `TextInput`. The pointer is captured while a button is down. The cursor
follows the page (hand over links, I-beam over editable text). `<select>` lists open as a WPF `ContextMenu` at the
element. Not forwarded: input method compositions (CJK input methods type into WPF, not into the page), drag and drop,
touch. WebKit's own context menu is not shown (a GTK menu would open at the offscreen window's position).

### Native-view engines

On macOS, iOS and Android the engine's view is a native child view placed at the control's bounds whenever WPF lays
the control out (`CoreWebView2Controller` gets the position in the window and the size). As with HwndHost on Windows,
it is above every WPF pixel (WPF content cannot overlap it), is not clipped by WPF parents, and is not in WPF
snapshots. Input goes to it directly. Android has no document-start script API: the bridge and the document-created
scripts run when a page starts, and are put first in HTML documents the application answers through
`WebResourceRequested`; messages from the page arrive through `prompt()`.

## API

The public surface follows the WebView2 SDK (version 1.0.3296.44, the one LINQPad 9 references): the same namespaces,
type names, member names, signatures and enum values.

| Type | Supported | Not supported (throws `NotSupportedException`) or without effect |
|---|---|---|
| `CoreWebView2Environment` | `CreateAsync(browserFolder, userDataFolder, options)` (`browserFolder` ignored), `CreateWithOptionsAsync`, `GetAvailableBrowserVersionString`, `CompareBrowserVersions`, `BrowserVersionString` ("WebKitGTK 2.52.6"), `UserDataFolder`, `CreateCoreWebView2ControllerOptions`, `CreateCoreWebView2ControllerAsync(parentWindow)` (a controller that is not shown: navigation and scripts work), `CreateWebResourceResponse`, `CreateWebResourceRequest`, `CreatePrintSettings` | `CreateCoreWebView2CompositionControllerAsync`, `CreateCoreWebView2PointerInfo` (throw); `NewBrowserVersionAvailable`, `BrowserProcessExited`, `ProcessInfosChanged` (never raised) |
| `CoreWebView2EnvironmentOptions` | `Language`, `CustomSchemeRegistrations` | `AdditionalBrowserArguments` (Chromium switches), `TargetCompatibleBrowserVersion`, `AllowSingleSignOnUsingOSPrimaryAccount`, `ExclusiveUserDataFolderAccess`, ... (kept, ignored) |
| `CoreWebView2CustomSchemeRegistration` | `SchemeName`, `TreatAsSecure` (a secure context), `AllowedOrigins` (the scheme is CORS-enabled), `HasAuthorityComponent` | |
| `CoreWebView2ControllerOptions` | `ProfileName` (a profile of its own: cookies and storage in `<user data>/EBWebView/<profile>`), `IsInPrivateModeEnabled` (nothing stored) | `ScriptLocale` (ignored) |
| `CoreWebView2Controller` | `CoreWebView2`, `IsVisible`, `Bounds`, `ZoomFactor`, `ZoomFactorChanged`, `DefaultBackgroundColor` (opaque or transparent), `RasterizationScale`, `MoveFocus`, `GotFocus`, `LostFocus`, `Close`, `SetBoundsAndZoomFactor`, `NotifyParentWindowPositionChanged`, `ParentWindow` (kept) | `AllowExternalDrop` (drops are not forwarded), `MoveFocusRequested` and `AcceleratorKeyPressed` (raised by WPF NT's controls for keys WPF sees first) |
| `CoreWebView2` navigation | `Navigate`, `NavigateToString` (origin `about:blank`), `NavigateWithWebResourceRequest` (GET without a body), `Reload`, `Stop`, `GoBack`, `GoForward`, `Source`, `DocumentTitle`, `CanGoBack`, `CanGoForward`; events `NavigationStarting` (`Cancel` cancels: `NavigationCompleted` then reports `OperationCanceled`), `FrameNavigationStarting`, `SourceChanged` (`IsNewDocument` false for fragments and the History API), `ContentLoading`, `HistoryChanged`, `DOMContentLoaded`, `NavigationCompleted` (`IsSuccess` false for HTTP status 400 and above, `HttpStatusCode`, `WebErrorStatus`), `DocumentTitleChanged`, `NewWindowRequested` (`NewWindow` navigates the given web view; not handled: the URI opens in the system's browser), `WindowCloseRequested`, `StatusBarText` and `StatusBarTextChanged` (the link under the pointer) | `FrameNavigationCompleted`, `ContainsFullScreenElementChanged`, `FaviconChanged`, `ScriptDialogOpening` (the engines show their own dialogs), `IsMutedChanged`, `DownloadStarting` and the other events of newer SDKs that are not declared: never raised |
| `CoreWebView2` scripts and messages | `ExecuteScriptAsync` (JSON of the last statement's value; "null" for undefined, values without JSON form and exceptions; promises are not awaited, as in WebView2), `AddScriptToExecuteOnDocumentCreatedAsync` (every frame, before the page's scripts), `RemoveScriptToExecuteOnDocumentCreated`, `PostWebMessageAsJson`, `PostWebMessageAsString`, `WebMessageReceived` (`WebMessageAsJson`, `TryGetWebMessageAsString`, `Source`); in the page `window.chrome.webview.postMessage`, `addEventListener('message', e => e.data)`, `removeEventListener` | `AddHostObjectToScript`, `RemoveHostObjectFromScript` (COM `IDispatch` proxies), `chrome.webview.hostObjects` (empty), shared buffers |
| `CoreWebView2` resources | `AddWebResourceRequestedFilter` (both overloads; `*` and `?` wildcards), `RemoveWebResourceRequestedFilter`, `WebResourceRequested` with `Request` (`Uri`, `Method`, `Headers`, `Content`), `Response` (status, reason, headers, content), `ResourceContext`, `GetDeferral()` | Requests of `http`, `https` and `file` URIs do not reach `WebResourceRequested` on WebKitGTK and WKWebView (their APIs only let applications answer custom schemes); Android's WebView lets the application answer every request, but WPF NT routes only custom schemes there for now. `SetVirtualHostNameToFolderMapping` throws: use a custom scheme. |
| `CoreWebView2` other | `Settings`, `CookieManager`, `Profile`, `Environment`, `OpenDevToolsWindow` (WebKit's Web Inspector on Linux; see "Developer tools"), `CapturePreviewAsync` (PNG, frame-presenting engines), `CallDevToolsProtocolMethodAsync` for `Browser.getVersion` and `Runtime.evaluate`, `TrySuspendAsync` (false), `Resume`, `BrowserProcessId` | `OpenDevToolsWindow` on macOS, iOS and Android (no API opens the inspector from code: throws, see "Developer tools"), `CallDevToolsProtocolMethodAsync` for other methods and `GetDevToolsProtocolEventReceiver` (no Chrome DevTools Protocol), `PrintToPdfAsync`, `OpenTaskManagerWindow`, `CapturePreviewAsync` with JPEG |
| `CoreWebView2Settings` | `IsScriptEnabled`, `IsWebMessageEnabled`, `AreDevToolsEnabled` (true by default; see "Developer tools"), `UserAgent`, `IsZoomControlEnabled`, `AreBrowserAcceleratorKeysEnabled` (F12 and Ctrl+Shift+I in the WPF control) | Kept without effect: `AreDefaultContextMenusEnabled` (no engine context menu in WPF NT's WebKitGTK views either way), `AreDefaultScriptDialogsEnabled`, `IsStatusBarEnabled`, `AreHostObjectsAllowed`, `IsBuiltInErrorPageEnabled` (the engine's error page shows), `IsPasswordAutosaveEnabled`, `IsGeneralAutofillEnabled`, `IsPinchZoomEnabled`, `IsSwipeNavigationEnabled` |
| `CoreWebView2CookieManager`, `CoreWebView2Cookie` | `CreateCookie`, `CopyCookie`, `CreateCookieWithSystemNetCookie`, `GetCookiesAsync` (all cookies for an empty URI), `AddOrUpdateCookie`, `DeleteCookie`, `DeleteCookies`, `DeleteCookiesWithDomainAndPath`, `DeleteAllCookies`; `Name`, `Value`, `Domain`, `Path`, `Expires`, `IsHttpOnly`, `SameSite`, `IsSecure`, `IsSession`, `ToSystemNetCookie` | Android's cookie store reports names and values only |
| Event arguments | `CoreWebView2NavigationStartingEventArgs`, `...NavigationCompletedEventArgs`, `...ContentLoadingEventArgs`, `...SourceChangedEventArgs`, `...DOMContentLoadedEventArgs`, `...WebMessageReceivedEventArgs`, `...WebResourceRequestedEventArgs`, `...NewWindowRequestedEventArgs`, `...PermissionRequestedEventArgs` (see [Permissions](#permissions)), `...BasicAuthenticationRequestedEventArgs` (HTTP basic and digest), `...ProcessFailedEventArgs` (the web content process: `RenderProcessExited`, reason crashed, out of memory, terminated), `...InitializationCompletedEventArgs`, `CoreWebView2Deferral` | |

The WPF control `Microsoft.Web.WebView2.Wpf.WebView2` derives from `HwndHost`, as Microsoft's (applications override
its members and call `HwndHost`'s through it), and implements `IWebView2`, as Microsoft's, so its members are
virtual (LINQPad's browser control satisfies an interface of its own with the inherited `Source`; without that the
type does not load). It creates no child window on WPF NT: `Source`, `CoreWebView2`,
`EnsureCoreWebView2Async(environment)`, `EnsureCoreWebView2Async(environment, controllerOptions)`,
`CreationProperties` (`CoreWebView2CreationProperties`: user data folder, language, profile, InPrivate),
`ZoomFactor`, `DefaultBackgroundColor`, `CanGoBack`, `CanGoForward`, `ExecuteScriptAsync`, `NavigateToString`,
`GoBack`, `GoForward`, `Reload`, `Stop`, the events `CoreWebView2InitializationCompleted`, `NavigationStarting`,
`NavigationCompleted`, `SourceChanged`, `ContentLoading`, `WebMessageReceived`, `ZoomFactorChanged`, and `Dispose`.
Setting `Source` before the initialization starts it (with `CreationProperties`), as in WebView2. The Windows Forms
control `Microsoft.Web.WebView2.WinForms.WebView2` (winforms-nt, docs/INTEROP.md) is a thin variant with the same
members: it paints the frames of frame-presenting engines and forwards mouse, wheel and keyboard input; native-view
engines are not shown in it; F12 and Ctrl+Shift+I open the developer tools in it too. It compiles against the
IceTeaGroup.WinForms-NT package (eng/WPF-NT/WinFormsNt.targets).

Diagnostics: `WPFNT_WEBVIEW_TRACE=1` writes navigation decisions, resource requests, unsupported DevTools protocol
calls and `OpenDevToolsWindow` calls ignored because `AreDevToolsEnabled` is false to standard error.

### Permissions

`CoreWebView2.PermissionRequested` lets the application allow or deny what a page asks for: the clipboard
(`navigator.clipboard.read`), the microphone and the camera (`getUserMedia`), the location, notifications.

```csharp
webView.CoreWebView2.PermissionRequested += async (_, e) =>
{
    if (e.Uri != "https://editor.example.com/")
        return;                                     // Default: the engine decides
    if (e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead)
        e.State = CoreWebView2PermissionState.Allow;
    else if (e.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera)
    {
        using CoreWebView2Deferral deferral = e.GetDeferral();
        e.State = await AskUserAsync(e.PermissionKind)   // a dialog of the application
            ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
    }
};
```

- The event is raised on the UI thread, with the page's origin in `Uri`. The answer is read when the handlers return, or
  when the deferral completes (on any thread). Each request is answered once; closing the view denies those that wait.
- Without a handler, or with `State` left at `Default`, the engine does what it does without the event.
- A page that asks for the microphone and the camera together raises `Microphone`, then, if that was allowed, `Camera`:
  it gets them only if both are allowed.
- A page asks only from a secure address (https, `localhost`, or a scheme registered with `TreatAsSecure`): not the HTML
  of `NavigateToString`.
- Per engine:
  - **Linux (WebKitGTK).** Without an answer every request is denied. The clipboard needs WebKitGTK 2.42 or later
    (earlier versions deny it without asking) and a user gesture: call `navigator.clipboard.read()` in a click
    handler. The page's scripts stand still until the request is answered, so show a dialog, but don't wait for the
    page. A page may read what it copied itself without a request. The microphone and the camera need GStreamer's
    capture plugins (`gstreamer1.0-plugins-good`, `-bad` on Debian and Ubuntu). For a request of an `<iframe>`,
    `Uri` is the top page's: WebKitGTK doesn't tell the frame's.
  - **macOS (WKWebView).** The microphone and the camera, on macOS 12 and later; Default shows WebKit's own prompt. The
    application's `Info.plist` needs `NSMicrophoneUsageDescription` and `NSCameraUsageDescription`: macOS ends an
    application that captures without them, and it asks the user once for the application as well. WebKit has no public
    API for the clipboard: it decides itself (it shows its Paste button), and the event is not raised for it.
  - **Android.** The microphone and the camera only; Default denies. The
    application needs the matching Android permission too.
  - **iOS.** Requests are not forwarded: the event is not raised, and WebKit decides.
  - **Windows.** Applications use Microsoft's WebView2, with its own event and prompt.

### Developer tools

`CoreWebView2Settings.AreDevToolsEnabled` is true by default, as in Microsoft's WebView2. WebView2 gives its settings
to the engine when it creates the view and again on every change, so the value read is the engine's:

| Engine | `AreDevToolsEnabled` is | `OpenDevToolsWindow()` |
|---|---|---|
| WebKitGTK (Linux) | WebKit's developer extras (`webkit_settings_set_enable_developer_extras`; WebKit's own default is off) | Opens WebKit's Web Inspector (`webkit_web_inspector_show`) in a window of its own (WPF NT keeps it from attaching inside the offscreen window). F12 and Ctrl+Shift+I in the WPF control open it too, as in Edge, while `AreBrowserAcceleratorKeysEnabled` is true |
| WKWebView (macOS 13.3+, iOS 16.4+) | `isInspectable` (earlier versions: applications' web views are never inspectable) | Throws `NotSupportedException`: WebKit has no public API that opens the Web Inspector from code. Inspect the page from Safari's Develop menu (on a Mac, also for iOS) |
| Android WebView | Web contents debugging (`WebView.setWebContentsDebuggingEnabled`, for all web views of the process) | Throws `NotSupportedException`: there is no inspector window; inspect the page from `chrome://inspect` in Chrome on a computer connected with adb |
| Headless (tests) | Recorded (`HeadlessWebView.Settings`, `AppliedSettings`) | Counted (`HeadlessWebView.DevToolsOpenCount`) |

While `AreDevToolsEnabled` is false, `OpenDevToolsWindow()` opens nothing and F12 goes to the page.

winforms-nt's own controls (`System.Windows.Forms.WebBrowser`) on the WPF/WinForms bridge get this engine through
`WinFormsNtWebViews` (docs/INTEROP.md, "Web views"), and the same developer tools: winforms-nt's
`IPlatformWebView.DevToolsEnabled` is the view's `AreDevToolsEnabled` (true by default), `OpenDevTools()` its
`OpenDevToolsWindow()`, and F12 and Ctrl+Shift+I in the control (winforms-nt forwards its keys to the view) open them
while `AreDevToolsEnabled` and `AreBrowserAcceleratorKeysEnabled` are true. As winforms-nt's interface asks,
`OpenDevTools()` does nothing where the engine cannot open them (written to standard error with
`WPFNT_WEBVIEW_TRACE=1`) or after the view is disposed. The same holds for WPF NT's Windows Forms
`Microsoft.Web.WebView2.WinForms.WebView2`. On Windows
applications use Microsoft's WebView2 (Edge), whose DevTools follow Microsoft's defaults. The remote and
WebAssembly backends have no web engine of their own (a remote application gets the server's engine, if it has one).

## Assembly identity

| Assembly | Name, version | Public key token | Depends on |
|---|---|---|---|
| `Microsoft.Web.WebView2.Core` | 1.0.60000.0 | `2a8ab48044d2601e` (the SDK's) | `WpfNt.Platform` |
| `Microsoft.Web.WebView2.Wpf` | 1.0.60000.0 | `2a8ab48044d2601e` | Core, WPF NT |
| `Microsoft.Web.WebView2.WinForms` | 1.0.60000.0 | `2a8ab48044d2601e` | Core, winforms-nt |

The names and the public key token are those the SDK's assemblies have (read from the assembly references and
definitions in LINQPad's metadata and the SDK package's metadata). The assemblies are public-signed with the SDK's
public key (`src/Microsoft.DotNet.Wpf/src/WpfNt.WebView2/WebView2.PublicKey.snk` holds only the public key), as
dotnet/wpf's assemblies are public-signed with Microsoft's: .NET does not check strong-name signatures, and the
reference `Microsoft.Web.WebView2.Core, Version=1.0.3296.44, PublicKeyToken=2a8ab48044d2601e` binds to them.

The version, 1.0.60000.0, is above every SDK version (1.0.<build>.<revision>, builds in the low thousands): a
reference to any SDK version binds to it, and wherever the host meets the same assembly twice it keeps the higher
version.

### Making the stand-in win over the application's copy

Applications ship Microsoft's WebView2 assemblies next to their executable (or embedded, as LINQPad does), so the
stand-in must be found first. What decides it, in .NET's default load context:

1. **The framework's deps.json (the TPA list).** When the shared framework that WPF NT provides as
   `Microsoft.WindowsDesktop.App` lists the three assemblies in its `Microsoft.WindowsDesktop.App.deps.json`
   (`runtime` assets with `assemblyVersion` 1.0.60000.0), the host puts them on the trusted platform assemblies list.
   A name on that list is bound from there, before any `AssemblyLoadContext.Resolving` or `AppDomain.AssemblyResolve`
   handler runs, so an application that loads its embedded copy from such a handler (LINQPad) never sees its copy
   asked for.
2. **The application's deps.json lists the SDK package.** The host then has the assembly from both the application
   and the framework and keeps the higher assembly version (then the higher file version): 1.0.60000.0 wins over
   1.0.x.y of the package.
3. **No deps.json, the DLLs in the application folder.** The host adds the application folder's assemblies to the
   TPA list as well; the same version rule applies.
4. **`Assembly.LoadFrom` / `LoadFile` of the application's copy, or a custom `AssemblyLoadContext`.** Explicit loads
   of a path are not redirected; WPF NT does nothing about them (applications that do this have to be adapted).
   `AssemblyLoadContext.Default.Resolving` cannot help either: it only runs when the default binding fails, which it
   no longer does once the stand-in is on the TPA list.

Measured with the desktop runtime on Linux x64: a test application referencing a `Microsoft.Web.WebView2.Core` with
the SDK's identity (version 1.0.3296.44, the SDK's public key; a dummy, no Microsoft code) next to it binds WPF NT's
1.0.60000.0 from the framework both when its deps.json lists the copy (case 2) and when it has no deps.json (case 3).

So the redirect needs no code: **the framework layout (the compat layer's `Microsoft.WindowsDesktop.App`) must
include `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Wpf.dll` and `Microsoft.Web.WebView2.WinForms.dll`
(in the Windows Forms add-on) and list them in its deps.json with assembly version 1.0.60000.0.** On Windows the
framework must not include them (Microsoft's WebView2 runtime exists there; the facade's engines do not).

## Tests

- `tests/WPF-NT/Modern/Core/WebKitSandboxTests.cs`: `NativeUI.WebViewSandbox` off by default, and the test of the sandbox.
- `tests/WPF-NT/Modern/Core/WebView2Tests.cs` (in `WpfNt.Modern.Tests`): the facade over the headless engine
  (environment, events and their order, custom schemes answered with and without deferrals, filters, a canceled
  navigation, messages both ways, `IsWebMessageEnabled`, scripts, cookies, unsupported members, `AreDevToolsEnabled`
  true by default and given to the engine at creation and on every change, `OpenDevToolsWindow` routed to the engine,
  ignored while disabled and throwing where the engine cannot open the tools, F12 and Ctrl+Shift+I in the control, the
  missing-WebKitGTK message naming the package), the helpers (filter
  wildcards, headers, content types, key names, the page bridge script), the WPF control in a headless window (frames
  drawn in the background color, pointer, wheel, text and key input forwarded, zoom, `Source`, disposal), and, where
  WebKitGTK and a display exist, a custom scheme page posting a message, scripts and frames on WebKitGTK itself, and
  the developer extras following `AreDevToolsEnabled` with `OpenDevToolsWindow` showing the Web Inspector in a mapped
  window of its own.
- `tests/WPF-NT/Interop/WebBrowserTests.cs` (in `WpfNt.Interop.Tests`, with winforms-nt): winforms-nt's `WebBrowser`
  on this engine, and its developer tools (`DevToolsEnabled` true by default and reaching the engine,
  `OpenDevTools` routed to it and quiet where unsupported or disposed, F12 and Ctrl+Shift+I in the control) and, where
  WebKitGTK and a display exist, F12 in the control showing the Web Inspector in a mapped window of its own.
- `tests/WPF-NT/Apps/WebViewProbe`: a WPF window with the control on the platform's engine. It prints `CHECK name=ok`
  lines and `RESULT=PASS` (exit code 0):

  ```sh
  dotnet build tests/WPF-NT/Apps/WebViewProbe -c Release -p:Platform=x64
  DISPLAY=:99 dotnet artifacts/bin/WebViewProbe/x64/Release/net10.0/WebViewProbe.dll --out /tmp/probe --input [--hold 5]
  ```

  Checks: `NavigateToString` and the title; `ExecuteScriptAsync` returning a string, a number, an object, undefined
  and a thrown exception (`"null"`); WebView2's event order (NavigationStarting, SourceChanged, ContentLoading,
  DOMContentLoaded, NavigationCompleted); a custom scheme page whose HTML, stylesheet, script and `fetch()`ed JSON are
  answered by `WebResourceRequested` (the JSON with a deferral), with `ResourceContext` Document, Stylesheet, Script;
  the page's message to the host and the host's reply (`PostWebMessageAsJson`, `PostWebMessageAsString`); a
  document-created script; a navigation canceled in NavigationStarting (`OperationCanceled`, the source unchanged); a
  404 answer (`IsSuccess` false, `HttpStatusCode` 404); history (`CanGoBack`, `GoBack`); a cookie set and read back;
  `ZoomFactor` 1.25 (the page's `innerWidth` 608 of 760); with `--input` (X11, xdotool) a click into a text box, typed
  text with a space and backspaces, a button click and a `<select>` choice through the WPF menu; and the page's
  background color in a `RenderTargetBitmap` of the window (the page is WPF content); last, `AreDevToolsEnabled` true
  and `OpenDevToolsWindow` opening the Web Inspector (on Linux; elsewhere throwing `NotSupportedException`).

  Verified on Linux x64 under Xvfb with the X11 backend, WebKitGTK 2.52.6 (Ubuntu 24.04): all checks pass.

  ![WebViewProbe on Linux X11: a custom scheme page in a WPF window, typed into through xdotool](images/webview/webviewprobe-x11.png)

Not verified: macOS, iOS and Android (no devices here; the macOS engine compiles with its backend, the iOS and Android
engines were not compiled in this environment: the iOS compile check and the Android job of CI build them), Wayland sessions (GTK then opens its offscreen windows on
the Wayland display; the design does not depend on X11), HiDPI scales other than 1.

## CI

- `wpfnt-ci.yml` (Linux): install `libwebkit2gtk-4.1-0`, build `tests/WPF-NT/Apps/WebViewProbe` and run it under Xvfb
  with `--input` (xdotool); the modern tests' `WebView2Tests.WebKitGtkRunsScriptsAndCustomSchemes` runs when `DISPLAY`
  is set and WebKitGTK is installed (it is skipped otherwise).
- `wpfnt-macos.yml`: run WebViewProbe on the macOS backend (WKWebView; the typed-input part needs a macOS input tool
  instead of xdotool and is skipped there).

## LINQPad 9

Run with `tests/WPF-NT/Compat/LinqPad/run-linqpad.sh` on a desktop runtime made with the stand-in (and, at the time as `--extra`, now in the Windows Forms add-on,
WindowsFormsIntegration and the Windows Forms stand-in built against winforms-nt), Linux x64, X11 under Xvfb:

- The stand-in is bound: LINQPad's `SimpleWebBrowser2` (a subclass of `Microsoft.Web.WebView2.Wpf.WebView2`) loads
  from WPF NT's assembly, not LINQPad's embedded copy. The first run found a type load failure (`get_Source` of
  LINQPad's control had no implementation, because the SDK control's members are virtual through `IWebView2`); fixed.
- With the compatibility layer's query processes (docs/COMPATIBILITY.md, "LINQPad") a query runs (F5) and
  LINQPad's HTML results render through this engine, but not through the WebView2 stand-in: LINQPad requests no
  `CoreWebView2Environment`, controller or navigation (`WPFNT_WEBVIEW_TRACE=1` logs nothing from the stand-in's
  control) and shows its results in a Windows Forms `WebBrowser` (`LINQPad.UI.ResultsWebBrowser`), its path for
  machines without the WebView2 runtime (it looks for the runtime's folders itself; COMPATIBILITY.md, "LINQPad").
  "Web content is not available on this platform", which that panel showed, was winforms-nt's placeholder for a
  `WebBrowser` without an engine, not a message of LINQPad. The WPF/WinForms bridge now gives winforms-nt's
  `WebBrowser` this engine (`WinFormsNtWebViews` in Microsoft.Web.WebView2.WinForms: a `CoreWebView2Controller`
  behind winforms-nt's offscreen web view interface; COMPATIBILITY.md, "Web views for winforms-nt's controls"), and
  the pages LINQPad writes for the control are drawn by WebKitGTK, in its light and dark themes.

### Signals

JavaScriptCore is loaded into the application's process with WebKitGTK (the page's scripts run in WebKit's web
process, but the UI process's library initializes too) and installs signal handlers: for SIGSEGV and SIGBUS
(WebAssembly's fault handling) and a signal that interrupts its threads (VM traps). .NET handles SIGSEGV itself
(null references in managed code, and the faults the debugger's data access library takes on purpose), and with
JavaScriptCore's handler in front such a fault ended the process: LINQPad, which inspects its query processes with
ClrMD in the GUI process, died at its first query with "stack smashing detected" or a crash inside
`libjavascriptcoregtk`. Before it loads WebKitGTK, the engine sets `JSC_useWasmFaultSignalHandler=0` and
`JSC_usePollingTraps=1` (`WebKitApi.KeepJavaScriptCoreOffSignals`; values already in the environment are kept).
WebKit's web processes inherit them: WebAssembly there checks bounds explicitly, and scripts are interrupted by
polling.
