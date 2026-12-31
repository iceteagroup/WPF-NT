# WPF NT in the browser (WebAssembly)

WPF NT runs in a web page on .NET's `browser-wasm` runtime (Mono's interpreter by default; the hot assemblies can be
compiled ahead of time), drawn by the same managed renderer as everywhere else into `<canvas>` elements. The
application's main window is the page. The backend is `WpfNt.Platform.Browser`, in the `IceTeaGroup.WPF-NT` package: a project
that uses the package as its SDK builds a web page when its `RuntimeIdentifier` is `browser-wasm`
([An application of your own](#an-application-of-your-own)). The samples are `samples/HelloWasm` and
`samples/NorthwindDashboard.Browser`.

![The Northwind dashboard in Chromium, as WebAssembly](images/wasm/northwind-overview.png)

Contents: [Status](#status) · [How winforms-nt does it](#how-winforms-nt-does-it) · [Design](#wpf-nts-design) ·
[The main window is the page](#the-main-window-is-the-page) ·
[Touch and the soft keyboard](#touch-and-the-soft-keyboard) · [The asynchronous API](#the-asynchronous-api) ·
[Build, serve, debug](#build-serve-debug) · [An application of your own](#an-application-of-your-own) ·
[Sizes and timings](#sizes-and-timings) · [Startup](#startup) · [AOT](#aot) ·
[Assemblies loaded after startup](#assemblies-loaded-after-startup) · [Files](#files) · [Tests](#tests) ·
[Limits and what is next](#limits-and-what-is-next) · [Source files](#source-files)

## Status

Everything below was run in headless Chromium 153 (Playwright's build) on a 4-core Linux cloud VM; nothing is claimed
for a browser it was not run in.

- **HelloWasm** (a window with a menu, text box, combo box, check box, buttons, a timer-driven progress bar, a modal
  dialog and message boxes) passes its smoke test in both modes: with JavaScript Promise Integration (JSPI) the
  blocking calls work (`MessageBox.Show`, `Window.ShowDialog`, a nested `Dispatcher.PushFrame`); with JSPI removed from
  the page they throw `PlatformNotSupportedException` naming the asynchronous form, and the asynchronous calls
  (`Application.RunAsync`, `MessageBox.ShowAsync`, `ShowDialogAsync`) work in both.
- **The Northwind dashboard** runs in both modes: all seven views, the modal order dialog opened from the grid, wheel
  scrolling, the Inter font, SVG icons, charts and gauges.
- **The modern test suite** runs in the page (the tests that need no desktop backend): see [Tests](#tests).
- **An application built against the `IceTeaGroup.WPF-NT` package** outside the repository's build (`tests/WPF-NT/Packaging/BrowserApp`)
  runs in both modes.
- **Phones, emulated** (Playwright's Pixel 7 and iPhone 14 in Chromium, real touch sequences): finger panning with
  fling, taps, long presses, the soft keyboard's focus rule and kinds, the mobile scroll bars
  ([Touch and the soft keyboard](#touch-and-the-soft-keyboard)); no real device yet.
- **Also run in Chromium**: high-DPI pages (`devicePixelRatio` 2 and 3), touch (taps), an input method composition,
  the browser's file picker for `OpenFileDialog`, a download for `SaveFileDialog`, and AOT builds of both samples
  (the hot assemblies).
- **Not run**: Firefox, WebKit/Safari and mobile browsers (Playwright has neither Firefox nor WebKit on the build
  machine: `eng/WPF-NT/wasm/input.js` skips them; the mode they would use, without JSPI, is what was run in Chromium
  with JSPI removed), the real save picker of the File System Access API (headless Chromium cannot show it; a
  stand-in with its interface was used), pen input.

| | |
|---|---|
| ![HelloWasm](images/wasm/hello-main.png) | ![A combo box drop-down](images/wasm/hello-combobox.png) |
| ![MessageBox.ShowAsync](images/wasm/hello-messagebox.png) | ![ShowDialogAsync](images/wasm/hello-dialog.png) |

## How winforms-nt does it

winforms-nt (the sibling project, same renderer: System.Drawing.Managed) was the model. What it does:

- **Backend.** An `IPlatform` in a plain `net10.0` library (`System.Windows.Forms.Browser`, `[JSImport]` calls into
  one JavaScript module). Every top-level surface (form, menu, tooltip) is an absolutely positioned element with its
  own `<canvas>`; the browser composes them, so moving, stacking and fading windows costs no repaint.
- **Pixels.** The dirty rectangle of the back buffer is converted (BGRA to RGBA, SIMD) into a buffer in WebAssembly
  memory; JavaScript wraps that memory in an `ImageData` (a view, no copy) and `putImageData` copies only the dirty
  rectangle. One conversion and one copy per dirty pixel.
- **Input.** DOM events are never handled by .NET inside the event handler: the script queues them as numbers and the
  loop reads the queue. Pointer events with pointer capture, the wheel, keys mapped from `KeyboardEvent`, text and IME
  compositions from a hidden `<textarea>`, the clipboard through `navigator.clipboard` and the page's paste event, CSS
  cursors, `devicePixelRatio` with live changes.
- **The loop.** Three ways were tried. (1) *JSPI*: the message loop runs inside one call made through
  `WebAssembly.promising`; when it has nothing to do it calls an import wrapped with `WebAssembly.Suspending`, which
  returns a promise, and the whole WebAssembly stack is suspended until an event or a timer resolves it. Nested loops
  (`ShowDialog`, `MessageBox.Show`, `DoEvents`) are deeper stacks that suspend the same way, so unmodified
  applications run. (2) *The UI on a web worker thread*: probed and rejected (the page cannot reach a blocked worker,
  frames would need copies, COOP/COEP headers, an experimental runtime). (3) *A loop driven by the browser* (the page
  calls one pass per event and timer): works in every browser for code that never blocks; added as the second mode,
  with asynchronous forms of the blocking calls (`Application.RunAsync`, `ShowDialogAsync`, `MessageBox.ShowAsync`,
  `DoEventsAsync`, `DoDragDropAsync`).
- **Blocking calls without JSPI** throw `PlatformNotSupportedException` at once, with a message naming the
  asynchronous replacement, and leave nothing half shown; `Application.CanBlock` tells which mode runs. They are not
  annotated as unsupported in browsers (they work with JSPI). A switch forces the mode on the headless backend, and the
  unit tests run the asynchronous paths that way.
- **Threads.** One thread; `Task.Run` runs on it when the loop waits; a loop that never waits yields to the browser
  every 30 ms. SDM's parallel rendering falls back to one thread.
- **Build.** `Microsoft.NET.Sdk.WebAssembly` application projects, `RunAOTCompilation` in Release (about 5 times faster
  drawing, twice the download), the interpreter for fast builds, `PublishTrimmed` with `TrimMode=partial`, SIMD on. Its
  suspending wait is a C function linked into `dotnet.native.wasm`, so even interpreter builds need the `wasm-tools`
  workload.
- **Fonts.** A page has no system fonts: fonts are fetched from the page's folder before the application starts and
  registered in memory.
- **Tests.** Its unit tests run on the desktop (both modes on the headless backend). In the browser the samples are
  driven in headless Chromium with Playwright (smoke scenarios with and without JSPI, the latter by removing
  `WebAssembly.Suspending`/`promising` from the page).

## WPF NT's design

```
 page: index.html + main.js (the application's) + wpf-nt.js (the backend's JavaScript)
   desktop <div> (fills the page)
     window <div> per platform window: [title bar <div>] + <canvas> (device pixels)
   hidden <textarea> (keyboard focus, text input, IME, paste)
 .NET (WebAssembly): WPF -> PlatformPresentationSource -> BrowserPlatform / BrowserWindow -> [JSImport]
```

### Backend (`WpfNt.Platform.Browser`)

- **Windows.** One element with a `<canvas>` per `IPlatformWindow`, composed by the browser (winforms-nt's finding;
  the mobile backends compose their windows into one surface themselves, which a page does not need). The
  application's main window is the page ([The main window is the page](#the-main-window-is-the-page)). Other
  top-level windows float, centered unless positioned, and when decorated get a title bar drawn by the page (title,
  close button, drag to move): WPF NT expects decorations from the platform, and a page has none. Popups (menus, combo box
  lists, tooltips, `Popup`) are bare canvases above the top-level windows; transparent ones (shadows, rounded corners)
  are canvases with alpha. `Screens` is the page's viewport.
- **Pixels.** WPF's renderer presents premultiplied BGRA frames with dirty rectangles (`IPlatformSurface.Present`).
  `BrowserWindow` converts each dirty rectangle to RGBA (a `Vector128` shuffle for opaque windows; un-premultiplied
  for transparent ones) in bands of at most 1 MB (`PresentBands`) into one buffer in WebAssembly memory that every
  window shares, and `present()` puts each band on the canvas (`putImageData` of an `ImageData` that is a view of that
  memory, no copy). A window keeps no RGBA copy of its surface: WebAssembly memory never shrinks, so a full-size copy
  per window (8 MB at 1920x1080, and again for each dialog or popup that was ever that large) stayed allocated after
  the window closed or shrank. One conversion and one copy per dirty pixel, as before. Measured with the Northwind
  dashboard in Chromium (the memory's size after a minute): at 2560x1440 it loads in 138.0 MB of WebAssembly memory
  instead of 165.6 MB (a growth step lower); at 1920x1080 and 1280x800 the copy it no longer keeps (8.3 and 4.1 MB)
  fitted in the same growth step (138.0 MB either way); after visiting every page, 238.5 and 198.8 MB either way.
- **Input.** Queued in JavaScript as numbers (moves coalesced), read by the dispatcher loop as its platform events
  and routed in managed code: the window holding WPF's capture, else the one the button went down in, else the
  topmost one under the pointer; activation and z-order (owned windows above their owner, popups above all) as a
  window manager; double clicks counted by the backend; the wheel in notches; keys mapped to Win32 virtual keys; text
  and IME compositions through the hidden textarea (`OnTextInput`, `OnComposition`); Ctrl+V held until the page's
  paste event has given the clipboard text; copies written with `navigator.clipboard.writeText`; CSS cursors; page
  focus, visibility, resize and `devicePixelRatio` changes; `prefers-color-scheme` and `prefers-reduced-motion` as
  system settings.
- **The dispatcher loop** (`BrowserDispatcherLoop`, a `ManagedDispatcherLoop`): platform events are the queued DOM
  events. With JSPI its wait suspends the WebAssembly stack; without, nothing waits: the page calls
  `ManagedDispatcherLoop.Pump` for every event, wake-up and due timer (through a `MessageChannel`, so the browser
  renders between passes).

### Two modes: blocking and asynchronous

| | Browsers with JSPI | Browsers without JSPI |
|---|---|---|
| Which | Chrome and Edge 137 and later (on by default; 123 to 136 behind `chrome://flags/#enable-experimental-webassembly-jspi`) | Firefox (behind `javascript.options.wasm_js_promise_integration`), Safari, the browsers of iOS, older Chromium |
| `PlatformServices.BlockingCallsSupported` | `true` | `false` |
| `Application.Run`, `Window.ShowDialog`, `MessageBox.Show`, `Dispatcher.PushFrame`, `DragDrop.DoDragDrop`, `OpenFileDialog.ShowDialog`, `DispatcherOperation.Wait` | work: the loop suspends through JSPI while the page stays live | throw `PlatformNotSupportedException` naming the asynchronous form |
| The asynchronous forms | work (the same code) | work |
| Who drives the dispatcher | its own loop, suspended in the wait | the page: one pump per event, wake-up and timer |

An application asks `WpfNt.Platform.PlatformServices.BlockingCallsSupported` (or
`BrowserApplication.BlockingCallsSupported` before the platform exists); code written with the asynchronous forms
need not ask. `?nojspi` on a page of the samples makes the backend behave as in a browser without JSPI.

**JSPI with and without a native build.** The loop suspends by calling one import that `wpf-nt.js` wrapped with
`WebAssembly.Suspending` when the module was instantiated. Which import depends on the build:

- *A native build* (`dotnet.native.wasm` is linked: AOT, and every trimmed Release publish on a machine with the
  `wasm-tools` workload, which the WebAssembly SDK links by default) links WPF NT's own wait, as winforms-nt does:
  `native/wpfnt_browser.c` (`wpfnt_wait`, a P/Invoke) calls the import `wpfnt_js_wait` of an Emscripten library, which
  marks it so that `wpf-nt.js` finds it whatever its name is after the link. `WpfNtBrowserNativeWait=false` keeps the
  other path.
- *The runtime as it ships* (no workload) has no such import. There WPF NT uses an import the runtime already has:

  `wpf-nt.js` hooks `WebAssembly.instantiate(Streaming)` before the runtime starts and wraps
  `env.mono_wasm_console_clear` (`Console.Clear()`, which managed code can call on demand and a WPF application has
  no use for): when the backend armed a wait (`armWait`), the wrapper returns the wait's promise instead of clearing
  the console, and the stack suspends. (The runtime's general import for `[JSImport]` calls cannot be the one: a
  suspending import throws when it is called outside a `WebAssembly.promising` call, and `[JSImport]` calls happen
  everywhere.) An application must not call `Console.Clear()` itself in such a build.

In both builds:

- `BrowserInterop.Suspend` calls the build's import (`wpf-nt.js` tells which: `waitKind`).
- It keeps the raw export `mono_wasm_invoke_jsexport` and calls the loop's entry point (a `[JSExport]`, whose method
  handle it learns by intercepting one call) through `WebAssembly.promising` with its own argument buffer: the
  runtime's JavaScript wrapper would restore the shadow stack pointer under the suspended frames.
- Re-entrance follows winforms-nt's rules: while the loop is suspended, the runtime's own callbacks (thread pool,
  `Task.Delay`, finalizers) run to completion on top of the suspended stack and cannot suspend (a blocking call there
  throws, with a message that says why). Dispatcher work always runs inside the loop.
- A loop that never waits (a nested frame with continuous work) suspends for a zero delay every 30 ms, so the
  runtime's timers and thread pool, the network and the page's rendering progress.
- If the hooks cannot be installed (a runtime whose import or export names changed), the backend runs in the
  asynchronous mode.

### Threads

One thread (no `SharedArrayBuffer`, no COOP/COEP headers). What WPF NT does with threads elsewhere, and in a page:

| Place | Elsewhere | In a page |
|---|---|---|
| Composition (`Partition`) | Its own thread | "Pumped": its work runs from a callback posted to the dispatcher at `Send` priority, right after the commit. The frame-presented notification is delivered at `ContextIdle` priority, so that animations take the time that is free and lower-priority work is not starved. `WPFNT_SINGLE_THREAD=1` selects this mode on any platform (tests) |
| Scroll layers pre-painted while idle | Composition thread | Not pre-painted (strips are painted when they scroll in) |
| Renderer band threads, image resampling, blur | `Parallel.For` | The runtime runs them on the one thread |
| Font index prefetch, startup warm-up | Thread pool | Run on the one thread when the loop waits |
| `Dispatcher.Invoke` from another thread | Blocks the caller | There is no other thread |
| `DispatcherOperation.Wait`, `Dispatcher.Invoke` below `Send` on the dispatcher thread | Nested frame | Nested frame with JSPI; throws without (await the operation) |
| `Thread.Sleep`, `WaitHandle` and `Monitor` waits, `Task.Wait` on an incomplete task | Block | Throw or spin (the runtime's behaviour): `await Task.Delay`, `await` the task |
| `new Thread`, `BackgroundWorker` threads | Run | `Thread.Start` throws; `Task.Run` runs on the one thread when the loop waits or yields |
| File and font I/O | Synchronous | Synchronous over the in-memory file system; the network through `HttpClient` (asynchronous) |

### What WPF needed changed

- **LineServices callbacks.** WPF hands the line breaker a structure of delegates through native memory
  (`Marshal.StructureToPtr`), which makes function pointers of them; the interpreter cannot (the page crashed in the
  first `TextBlock`). WPF NT's managed LineServices now takes the two inline-object delegates from WPF's callbacks
  object directly, everywhere.
- **`System.Net.WebRequest`.** WPF reads pack URIs through `PackWebRequest`, a `WebRequest`; in a page the base
  class's constructor throws. Resource dictionaries (`ResourceDictionary.Source`, so merged dictionaries and themes),
  images, fonts and cursors of pack and file URIs are read from their package part or file directly there
  (`WpfWebRequestHelper.TryOpenWithoutRequest`). `Frame` navigation to a XAML URI, `XmlDataProvider.Source` and
  http(s) image URIs still go through `WebRequest` and do not work in a page yet.
- **The markup compiler's `Main`.** An `ApplicationDefinition` gets a generated `App.Main` that calls the blocking
  `Run`; a page starts in its own `Main` (`StartupObject`).

### Fonts, resources, images

A page has no system fonts. `BrowserApplication.LoadFontsAsync(urls)` fetches font files the application serves and
writes them to the in-memory file system (`/usr/share/fonts/wpfnt`), where WPF NT's font index finds them as the
system's; the Windows family names WPF's themes ask for resolve through WPF NT's substitutions (Segoe UI and Arial to
Liberation Sans, symbols to DejaVu Sans). The samples serve Liberation Sans and DejaVu Sans (1.1 MB, 0.5 MB with
brotli); the dashboard adds Inter (three weights, 1.25 MB / 0.48 MB). A missing weight is synthesized (the bold
headings of HelloWasm). XAML resources and images embedded in assemblies (`pack://application`) work as elsewhere;
the bitmap and SVG decoders are managed. `BrowserApplication.LoadFilesAsync` puts other served files into the
in-memory file system for code that reads paths.

## The main window is the page

In a browser the application's main window (`Application.MainWindow`) is the page, by default. The browser platform
decides it (`IPlatformWindow.IsApplicationSurface`: the mechanism is in the platform layer, as the full-screen main
window of the Android and iOS backends; `Window` has no browser code), and the page presents the window in one way:

| | Behaviour |
|---|---|
| Size and frame | The window fills the browser's viewport exactly and follows its size. No title bar, borders, caption buttons, resize edges or system menu, whatever `WindowStyle`, `ResizeMode`, `WindowState`, `Width`/`Height`, `Left`/`Top`, `WindowStartupLocation`, `MinWidth`/`MaxWidth`, `SizeToContent` or `WindowChrome` say. `WindowStyle`, `ResizeMode` and the other properties keep the values the application set; `ActualWidth`/`ActualHeight` are the viewport's. A title bar the application draws itself stays as content; dragging it (`DragMove`) does not move the window, and a double click does not restore it |
| Moving, resizing, minimizing, restoring | Not possible, for the user or the code: `WindowState = Minimized` or `Normal` and `SystemCommands.MinimizeWindow`/`RestoreWindow`/`MaximizeWindow` change nothing. **`WindowState` reports `Maximized`** (it goes back to it right after an assignment, as when a window manager refuses a state) |
| Hiding | Ignored: after `Hide()` or `Visibility = Hidden`/`Collapsed` the page still shows the window, input keeps working, **`IsVisible` stays true and `Visibility` stays `Visible`** |
| Closing by the user | There is nothing to close it with: Alt+F4 and `SystemCommands.CloseWindow` do nothing |
| Closing by code | `Close()` or `Application.Shutdown()` (`Closing` can cancel as usual). When the page's window is closed and no window is left, the application has ended: the page calls `window.close()`. **Browsers honour that only for tabs a script opened** (`window.open`); in a tab the user opened it does nothing. If the tab is still open, the canvases are removed and a neutral page says "The application has ended. You can close this tab." (`BrowserApplication.EndPageText`), or the page navigates to `BrowserApplication.ExitUrl` when that is set |
| The user closes the tab or leaves the page | `Closing` is raised on the main window from the page's `beforeunload`. A handler that sets `e.Cancel = true` gets the browser's own "Leave site?" prompt; that is all a page may do (no text of its own, and browsers show the prompt only after the user has interacted with the page). `Closed` is not raised: the page is gone. The handler runs inside the browser's event, so it cannot wait (`await`, a message box) |
| Title and icon | The tab's title follows `Window.Title`, its icon `Window.Icon` |
| A reassigned `Application.MainWindow` | The new main window becomes the page, and the old one a window like the others (its own size, a title bar, it can be hidden and closed): a login or splash window first, then the real main window |
| Other windows | Dialogs, owned windows, tool windows and popups are windows above the page, as before |

`BrowserApplication.MainWindowIsPage = false` before `Run`/`RunAsync` (or the environment variable
`WPFNT_BROWSER_PAGE_MODE=0`, in a page `?env.WPFNT_BROWSER_PAGE_MODE=0`) turns this off: the main window is then a
window on the page's desktop with a title bar and a close button, which can be minimized, hidden and closed like any
other, and nothing ends the page.

| | |
|---|---|
| ![The main window is the page](images/wasm/pagemode-main.png) | ![The end page](images/wasm/pagemode-ended.png) |
| ![MainWindowIsPage = false](images/wasm/pagemode-windowed.png) | |

`eng/WPF-NT/wasm/pagemode.js` checks all of it in Chromium with `samples/HelloWasm` (whose main window says
`WindowStyle="SingleBorderWindow" WindowState="Normal"`): the frameless window filling the viewport and following a
resize, a dialog above it, Alt+F4, `Hide()`, `WindowState = Minimized` and the system commands changing nothing, a
canceled `Closing`, the `beforeunload` prompt, `Close()` closing a tab opened with `window.open` and showing the end
page in a tab opened directly, the end text, the exit URL, and both forms of the opt-out.
`tests/WPF-NT/Modern/Core/PageModeTests.cs` tests the WPF side on the headless platform
(`HeadlessWindowing.ApplicationSurface`). Limits: the page's window cannot be transparent to the page behind it in
any useful way (it covers it); `Topmost`, `ShowInTaskbar` and the taskbar item mean nothing to a tab.

## Dialogs and other windows

A page can be as small as a phone's (390 CSS pixels wide on an iPhone 13), smaller than the dialogs of an application
written for a desktop. The browser and remote backends say so (`IWindowingPlatform.KeepsWindowsOnScreen`), and WPF NT
keeps their top-level windows on the screen (`PlatformWindowHost.KeepOnScreen.cs`, the design of WinForms NT's
`Form.NT.KeepOnScreen.cs`): dialogs, owned and other windows (not the page itself, nor a maximized window)

- open no larger than the work area less the page-drawn title bar: the window's size is set to fit, so its content lays
  out at the narrower width (a window sized to its content takes the width it gets and is no taller than the page),
  as far as `MinWidth`/`MinHeight` allow (the minimum wins, with the window's top-left corner, its caption, on screen);
- open where they would (`WindowStartupLocation`), moved inside the page, and centered when they had to be made
  smaller or did not fit there; a window the application placed (`Manual` with `Left`/`Top`) is only moved inside;
- are fitted again when the page changes its size (a phone rotated, a narrower browser window): centered again if they
  were centered, growing back to the size the application asked for (`Width`/`Height`, or the user's resize) when the
  page grows. `Width`, `Height`, `Left` and `Top` set by code are kept inside the page too.

`tests/WPF-NT/Modern/Core/KeepOnScreenTests.cs` tests it on the headless platform
(`HeadlessWindowing.KeepsWindowsOnScreen`); `tests/remote/features.js` opens Relay CRM's sign-in dialog at an
iPhone 13's size.

## Touch and the soft keyboard

Phones and tablets use the same page. A finger pans what scrolls, taps click, a long press opens a context menu,
tapping a text box opens the on-screen keyboard, and on touch-first devices the scroll bars behave as on a phone.

| | |
|---|---|
| ![HelloWasm on a phone, panned](images/wasm/touch-hello-scrolling.png) | ![The Orders grid on a phone, a field focused](images/wasm/touch-northwind-field.png) |

### How winforms-nt does it

winforms-nt's browser backend (`System.Windows.Forms.Browser`: `winforms-nt.js`, `BrowserPlatform.Touch.cs`) was
read for both problems:

- **Touch.** The desktop and every canvas have `touch-action: none`, so the browser neither scrolls nor zooms the page
  for a finger and sends no `pointercancel`; `pointerdown` calls `preventDefault()` and takes the pointer capture.
  Pointer events of type `touch` (the primary finger only) are queued with their `timeStamp` and handled by the
  backend in .NET, not as the mouse: over something that scrolls (`GetTouchPanTarget`) the press is held back (a tap
  becomes a click on release, a move past an 8 px slop pans it through the control's pre-painted scroll margin, a lift
  while moving flings it, one step per `requestAnimationFrame`, a long press becomes a drag or a right click);
  elsewhere the finger is the left mouse button at once. The wheel listener is `passive: false`.
- **Soft keyboard.** A hidden `<textarea>` (1×1 px, opacity 0, font-size 16 px so iOS does not zoom,
  `autocorrect`/`autocapitalize` off) keeps the focus at all times; every `pointerdown` focuses it synchronously
  (`focus({ preventScroll: true })`), which is inside the user's gesture. Its `inputmode` is `none` at rest and `text`
  while a text box is edited (`setTextInput`, called when the focus moves), and it is moved over the caret. It does
  nothing with `visualViewport`, `enterkeyhint` or keyboard kinds, and it does not blur to hide the keyboard (it
  relies on `inputmode="none"`).

### What was wrong in WPF NT

- **Touch did not scroll.** The desktop already had `touch-action: none` and non-passive handlers, so the browser
  delivered every move; but a finger was sent to WPF as the left mouse button (`EV.POINTER` with a pointer type
  nobody read). A mouse drag does not pan a `ScrollViewer` in WPF, so a drag selected items or did nothing. The Android and iOS backends never send a
  finger as the mouse over a scrollable area: they hold the press back and pan the scroll viewer themselves.
- **No keyboard.** The hidden textarea is focused when the page starts (outside any gesture: no keyboard) and stays
  focused; tapping a text box called `focus()` on an element that already had the focus, which does nothing, and the
  only other focus calls happened after a round trip through the dispatcher, outside the gesture. Mobile browsers
  open the keyboard only for a focus made inside the handler of the user's gesture (iOS: synchronously in
  `touchend`/`pointerup`/`click`; Chrome on Android: while the page has the user's activation), so none ever opened.
  Nothing hid it either, and the textarea had no `inputmode`.

### How it works now

- **Fingers** are queued as their own events (`EV.TOUCH`, every finger with its pointer id) and handled by
  `BrowserTouchInput` (`WpfNt.Platform.Browser`), a port of the Android and iOS backends' touch input: every finger is
  a WPF touch device (`TouchDown`/`TouchMove`/`TouchUp`, manipulations on elements with `IsManipulationEnabled`); the
  first finger is also the mouse, except over a scrollable area (the scroll chain under the finger, see
  [Scroll chaining](#scroll-chaining): scroll viewers whatever their `PanningMode`, text boxes included, and the modern
  controls that scroll themselves; not over scroll bar thumbs, thumbs and sliders), where the press
  is held back: a lift is a tap (a click sent with the time the finger went down; two taps whose presses are less
  than 400 ms apart are a double click, `TouchTaps`, whatever the time between their releases), a move past 8 px pans by whole device pixels
  (the renderer shifts what stays visible and paints the strip that comes in), a lift while moving flings
  (`TouchFling`, WPF's `PanningDeceleration`, stepped on `CompositionTarget.Rendering`), holding still 450 ms and then
  moving is a mouse drag, holding still 600 ms on a text box or an element with a `ContextMenu` is a right click.
  Item-based scrolling (virtualizing lists and grids) converts the pan with the viewport's ratio, as on Android: it
  moves by whole items. Mouse and pen keep the desktop behaviour.
- **Overscroll** (a rubber band, as in the browsers of phones and iOS; `TouchOverscroll`,
  `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Mobile`, the browser, remote, Android and iOS backends opt in
  with `TouchOverscroll.Supported`; `WPFNT_OVERSCROLL=off` turns it off). Android and iOS end the pull when the finger
  is lifted or the pan cancelled (`ITouchScrollTarget.End`, `SpringsBack`: no fling from a pull) and stop their native
  fling when a step is not taken, so the bounce takes over (WinForms-NT 1203a84; built here only for the desktop and
  browser targets: the Android and iOS backends were not compiled in this environment). A pan step that the scroll
  chain does not take (every element under the finger is at its end that way) pulls the outermost scroll viewer that is
  at its end on that axis, with UIScrollView's resistance: a finger `x` past the edge of a viewport `d` long shows
  `(1 - 1 / (x * 0.55 / d + 1)) * d` (about 0.55 x at first, never `d`). A step back first takes back the pull; what is
  left scrolls again. Lifted (or cancelled), the content springs back, critically damped (`omega` 0.016 per ms: under
  5% of the pull after 300 ms), and no fling starts. A fling step that is not taken (the fling reached the end) makes
  `TouchScrollTarget.ScrollBy` return false: the backend stops the fling and the content bounces at the fling's speed
  (at most 2.2 units per ms). The scroll position does not change: the content of the scroll viewer's
  `ScrollContentPresenter` gets a `TranslateTransform` by whole device pixels, which the renderer takes as a scroll of
  the viewport (it shifts the pixels in the back buffer and draws only the strip that comes in), so the gap shows what
  is really behind the content (the scroll viewer's or the window's background) and every frame is a complete surface
  (no copy of the back buffer, no tile of a backend's present left transparent). An element whose content the
  application transforms itself is not pulled. WPF's own `ManipulationBoundaryFeedback` (which `Window` answers by
  moving the native window) stays with WPF's manipulation (desktop touch screens): a page cannot be moved.
  `OverscrollTests` covers the curve, the step back, the spring's timing, the fling's hand-off, the off switch and the
  gap's color (opaque, and every frame equal to a whole redraw).
- **The keyboard.** The textarea has `inputmode="none"` at rest. When a finger goes down, the backend hit-tests it
  while the finger is still down (the loop handles the down event long before a tap is lifted) and tells the page
  whether it is on something that takes text (`setTouchTarget`: a `TextBox`, `PasswordBox`, `RichTextBox` or the text
  of an editable `ComboBox`, enabled and not read-only) and which keyboard: `inputmode` from the element's
  `InputScope` (`Number`/`Digits`/date and time parts: `numeric`, `CurrencyAmount`: `decimal`, telephone: `tel`,
  e-mail: `email`, `Url`: `url`, otherwise `text`), `enterkeyhint` (`enter` with `AcceptsReturn`, else `done`),
  `autocapitalize` (sentences in multi-line text). The page's `pointerup` handler (and `touchend`, for iOS) then sets
  them and blurs and focuses the textarea synchronously, inside the gesture. The keyboard focus is followed
  (`BrowserTextInput`, class handlers as on Android): a focus that leaves the editable elements sets `inputmode="none"`
  and blurs the textarea (the keyboard closes) and focuses it again for a hardware keyboard; a focus moved into a text
  box by code after a touch opens the keyboard while the user's activation lasts (Chrome). Soft keyboards' Backspace
  and Delete (keyCode 229 and an edit of the empty textarea) reach WPF as the keys.
- **The visible area.** The page's height is the visual viewport's (which the keyboard shrinks on iOS, and in Chrome
  unless the page's viewport says `interactive-widget=resizes-content`, which the template and the samples now do):
  the desktop follows `visualViewport` (`resize`, `scroll`), WPF lays the page out above the keyboard, and when the
  height shrinks the focused text box is brought into view (`BringIntoView`).
- **Mobile scroll bars.** On a touch-first device the scroll bars are thin thumbs over the content (they take no
  layout space), hidden at rest, shown while the content scrolls and faded out about a second after it stops; the
  theme stays the application's. "Touch-first" is detected by capability, not by the user agent: a primary pointer
  that is coarse and cannot hover (`(pointer: coarse)` and `(hover: none)`), or `navigator.userAgentData.mobile`; a
  laptop with a touch screen (a fine primary pointer) stays desktop. It follows changes of the media queries (a tablet
  that gets a mouse). `BrowserApplication.TouchUserInterface = true/false` (or `?env.WPFNT_BROWSER_TOUCH_UI=1`/`0`)
  forces it, null detects it; `BrowserApplication.IsTouchUserInterface` tells the current state. The mechanism is
  `MobileScrollBars` (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Mobile`, shared with the Android and iOS backends,
  WPF-level, no code in WPF's controls): every `ScrollViewer` whose template follows WPF's parts gets its content
  presenter spanned under the bars and thin bar templates; turning it off restores the theme's bars. The Android and
  iOS backends do not turn it on: their themes (Material, iOS) already draw thin overlay bars, which stay visible
  (dimmed) at rest.

| At rest | While a finger pans | The keyboard area (a shorter page) |
|---|---|---|
| ![At rest](images/wasm/touch-hello-rest.png) | ![Panning](images/wasm/touch-hello-scrolling.png) | ![A field focused above the keyboard](images/wasm/touch-hello-keyboard.png) |
| ![Orders at rest](images/wasm/touch-northwind-rest.png) | ![Orders after a pan and a fling](images/wasm/touch-northwind-scrolled.png) | ![The quantity box focused](images/wasm/touch-hello-field.png) |

Seen on the phone-sized screenshots (390 to 412 CSS pixels wide, portrait), not changed here: HelloWasm is a desktop
layout (its name row, a 260 px text box, a combo box and a check box, is cut at the right edge; buttons about 24 px
high, list items about 20 px, the menu bar about 20 px: below the 44 to 48 px touch targets phones recommend); the
Northwind dashboard switches to its phone profile (hamburger menu, three grid columns) but its ORDER column cuts the
dates ("May 6, 1") and long customer names are cut without an ellipsis; the Orders grid pans by whole rows (54 px,
item-based scrolling). The page cannot be pinch-zoomed (`user-scalable=no`, `touch-action: none`).

### Scroll chaining

A phone owner reported that containers that scroll (a list, a text box, a tree, a grid in a page) did not pan and kept
the page around them from panning, while the Orders grid panned well. What was found:

- **Text boxes blocked everything.** The scroll target was looked up from the element under the finger upwards, and a
  `TextBoxBase` or `PasswordBox` anywhere on that path ended the search with "nothing scrolls here": a drag on a
  multi-line text box, a rich text box, a single-line field in a page, or any template with a text box in it (an
  editable combo box, a date picker) neither scrolled it nor the page. So did any `RangeBase` (a `ProgressBar` or a
  meter in a list item) and any `Thumb`. Now only what a finger drags is excluded (`ScrollBar`, `Thumb`, `Slider`):
  a text box pans its text (a single-line box passes vertical pans to the page), a tap still places the caret and a
  long press still selects or opens the context menu.
- **Controls with their own scrolling became wheel notches.** The modern controls that scroll themselves (Gantt,
  scheduler, org chart, Kanban, heatmap calendar, timelines and card lists) were panned by turning the pan into
  wheel notches (one per 40 px), and their wheel handlers marked every notch handled, at their ends too. They are now
  chained elements (`IScrollChainElement`) that pan by the pixel and pass on what they cannot use.
- **`PanningMode` was not the cause.** The backends never asked WPF's manipulation to pan (they release the
  scroll viewer's touch capture and pan it themselves), so a `PanningMode` of `None` (WPF's default, kept by plain
  scroll viewers and `ItemsControl` templates) did not stop panning. It is now a documented rule: on the touch-first
  backends every scroll viewer pans along both axes, unless the application set `PanningMode` itself (a local value or
  one of its styles, on the scroll viewer or on the control whose template holds it) to `None`, `HorizontalOnly` or
  `VerticalOnly`, which is honoured. The themes' values (`Both`, `VerticalFirst`) pan both axes. Desktop mouse
  behaviour does not change (a mouse drag selects, it does not pan).
- **Why the Orders grid worked:** it is the page's only scroller (nothing around it to chain to), its cells are text
  blocks (no text box, no thumb, no range control on the path), and it is a scroll viewer.
- In Playwright's emulated phones (Chromium), a plain `ListBox` in HelloWasm's page did pan before this change; what
  differs on the owner's phone and was not reproduced is listed under "what only a device can confirm".

**The mechanism** (`WpfNt.Windows.Controls.ScrollChaining` and `ScrollChain` in PresentationFramework, used by
`ScrollViewer`, `FlowDocumentScrollViewer`, the modern controls and the shared touch code
`WpfNt.Platform.Mobile/TouchScrollTarget.cs` of the Android, iOS and browser backends): "scroll this element by a
delta, return what it did not use", over the scrollable elements from the one under the pointer outwards.

- **Touch: what the platform does natively** (the table below). Two policies, chosen by the platform layer
  (`ISystemSettings.TouchScrollChaining`, a `TouchScrollChainingPolicy`; no platform code in WPF's controls), both
  per axis, both starting from the innermost element under the finger:
  - **Latched** (the browsers on every operating system, iOS, the desktops): when the pan starts (past the 8 px slop),
    each axis is latched to the innermost element that can scroll in the direction of the pan's first movement along
    that axis: a horizontal list in a vertical page passes vertical pans to the page at once, a list at its top passes
    a downward pan to the page. The pan then stays with that element to its end; the rest of that pan is not handed
    over, and the next pan at the end chains on. A fling continues in what the pan was latched to and stops at its end.
  - **Handed over** (Android; Windows touch screens through WPF's manipulation): every move goes to the innermost
    element first and what it cannot use goes on outwards in the same pan: a list dragged past its end takes the page
    with it, and dragging back scrolls the list again first. A fling that reaches the end of the list goes on in the
    page with the rest of its velocity (the same deceleration curve continues, so the page covers what the list could
    not), and a fling that starts at the list's end goes to the page at once.

  A pan within about 26 degrees of an axis is locked to it (rails), so a vertical pan does not drift a horizontal list
  sideways. Item-based scrolling (virtualizing lists and grids) moves by the items the pan covers; edge feedback: the
  rubber band (Overscroll above) on every touch-first backend; UIKit's and Android's own glow/stretch are not drawn.
  **Overrides:** `ScrollChaining.TouchPolicyOverride = TouchScrollChainingPolicy.Latch` (or `HandOver`, or
  `new(handOverDuringPan, handOverFling)`) in code, or the runtime option
  `<RuntimeHostConfigurationOption Include="WpfNt.Input.TouchScrollHandOver" Value="Latch" />` (`Latch`, `HandOver`,
  `HandOverPan`, `HandOverFling`), replace the platform's choice when a pan starts. **Opt-out per element:** the attached
  properties `ScrollChaining.IsVerticalScrollChainingEnabled` / `IsHorizontalScrollChainingEnabled` set to false on a
  scroll viewer, a control whose template holds one (a list box) or a chained control keep pans, flings and (vertical)
  wheel notches from going beyond it (CSS's `overscroll-behavior: contain`, WinUI's `IsVerticalScrollChainingEnabled`).
- **The wheel (every platform).** A notch that the scroll viewer under the pointer cannot use (at its end in that
  direction, or not scrollable vertically: a horizontal list) is left unhandled and scrolls the scroll viewer around it;
  a notch it can use scrolls it, to its end at most. While the wheel turns, the scroll viewer that took the last
  notch keeps the wheel for 400 ms after each notch even when an inner list comes under the pointer (the wheel
  transaction of browsers: a list the page scrolls under the pointer does not take the wheel over). This changes
  WPF's behaviour, where a scroll viewer marks every notch handled (WPF's `TextBoxBase` already passed notches on at
  its ends): `<RuntimeHostConfigurationOption Include="WpfNt.Input.WheelScrollChaining" Value="false" />` or
  `AppContext.SetSwitch("WpfNt.Input.WheelScrollChaining", false)` restores it. The wheel reaches WPF as vertical
  deltas only (horizontal wheel deltas are not delivered by WPF NT yet).
- **Touchpads and smooth-scrolling mice (every platform).** A touchpad sends many small deltas (in a browser, a few
  CSS pixels each; 100 are a notch), and WPF's scroll viewer scrolled a whole notch (48 px) for each of them: the
  content raced past many times faster than the fingers, to its end in a short swipe. A delta that is not whole notches
  now scrolls by its share of a notch (pixel scrolling, on whole device pixels; item scrolling adds the deltas up and
  scrolls a notch for each whole one), and the part of a delta smaller than one unit (1/120 of a notch) is kept for the
  next instead of being lost or read as a step up. Text boxes, which take the wheel themselves, do the same. Whole notches
  (a mouse wheel) scroll as in WPF.
  `AppContext.SetSwitch("WpfNt.Input.WheelNotchesOnly", true)` restores WPF's behaviour.
- **WPF's touch manipulation (desktop touch screens).** Where WPF manipulates a scroll viewer itself (a touch screen
  on Windows, X11 or the headless platform), the platform's policy applies. Windows hands over: the touched scroll
  viewer scrolls while it can, and what it cannot use at its end goes to the elements around it in the same
  manipulation, the inertia too (as DirectManipulation chains WinUI's nested scroll viewers); WPF's boundary feedback
  (the window bounce) shows only when none of them can use it. Latched (X11, headless): an axis the touched scroll
  viewer cannot scroll in the direction the pan starts goes to the elements around it, the inertia too; the touched
  viewer keeps WPF's boundary feedback on its own axes. `WpfNt.Input.TouchScrollChaining=false` restores WPF's
  behaviour (the touched viewer only).

#### Scroll hand-over per platform

What each platform's own nested scrolling does when the element under the finger (or the pointer) reaches its end,
and what WPF NT does there. The owner's decision: "hand over at edge: do whatever is considered native".

| Platform and input | Native behaviour (source) | WPF NT |
|---|---|---|
| Android app, touch (`WpfNt.Platform.Android`) | AndroidX nested scrolling (`NestedScrollingChild3`/`NestedScrollingParent3`, implemented by `RecyclerView` and `NestedScrollView`): the child scrolls first and passes what it did not consume to its parent during the same drag (`dispatchNestedPreScroll`/`dispatchNestedScroll` with the unconsumed deltas); a fling at the child's edge goes on in the parent (`dispatchNestedPreFling`/`dispatchNestedFling`, and since AndroidX core 1.5 the fling's unconsumed distance as `TYPE_NON_TOUCH` nested scrolls, which `NestedScrollView` consumes). | Handed over, pan and fling (`TouchScrollChainingPolicy.HandOver`). |
| iOS app, touch (`WpfNt.Platform.iOS`) | UIKit: nested `UIScrollView`s of the same direction do not hand a pan over; the inner one's pan gesture recognizer takes the gesture and rubber-bands at its edge (`bounces`), its deceleration stays in it; the outer one scrolls when the inner cannot scroll that way (a horizontal collection view in a vertical page, or content that fits without `alwaysBounceVertical`). | Latched. A pan that starts at the inner end goes to the outer one (as WebKit on iOS chains a scroller at its end), rather than doing nothing; at the outer end the content rubber-bands and a fling bounces (Overscroll above). |
| Browser, touch, every operating system incl. Android and iOS (`WpfNt.Platform.Browser`) | The web platform's scroll latching: Chrome (scroll latching of a gesture scroll sequence, `overscroll-behavior` spec), Safari and Firefox keep a touch gesture and its fling on the scroller it started on; the next gesture chains; `overscroll-behavior: contain` stops chaining. | Latched, unchanged; `ScrollChaining.IsVerticalScrollChainingEnabled=false` is the `contain` opt-out. |
| Windows app, touch screen (WPF's manipulation) | DirectManipulation chaining: a manipulation that reaches a viewport's boundary is chained to the parent viewport during the manipulation, inertia included (WinUI/UWP `ScrollViewer.IsVerticalScrollChainingEnabled`/`IsHorizontalScrollChainingEnabled`, true by default; WinUI 3 `ScrollView.VerticalScrollChainMode`; the legacy Edge engine's `-ms-scroll-chaining: chained`, "the nearest scrollable parent begins scrolling when the user hits a scroll limit during a manipulation"). | Handed over, pan and inertia (it was latched before). |
| Linux (X11) and macOS, touch | No platform convention for nested touch scrolling in WPF-like toolkits (GTK and Qt kinetic scrolling do not chain); browsers latch. macOS has no touch screens. | Latched. |
| Wheel, Windows | Win32 sends the wheel to the window under the pointer and lets unhandled messages bubble; WinUI's `ScrollViewer` passes a wheel delta it cannot use (at its end) to the parent; Edge and Chrome chain at the edge with a wheel transaction (latching for a short time). | Chain at the edge, 400 ms wheel transaction (unchanged). |
| Wheel and trackpad, macOS | AppKit's `NSScrollView` passes a scroll event it cannot use on to the next responder; a trackpad's phased gesture and its momentum are latched to one scroll view (Safari latches the same way). | Unchanged: WPF NT receives vertical wheel notches only (no phases or momentum yet); the 400 ms wheel transaction stands in for the latching of a gesture. |
| Wheel, Linux | GTK and Qt: the scrolled window under the pointer takes the wheel, at its end the event propagates to the parent; browsers chain with a wheel transaction. | Chain at the edge, 400 ms wheel transaction (unchanged). |

Android's hand-over is checked on the emulator by `eng/WPF-NT/android-input-test.sh` (the `nested` page of the
Northwind Android app: a slow drag on a list in a page past the list's end, and a fling; `nested-drag-handover`,
`nested-fling-handover`), in the `android_input` run of `wpfnt-ci.yml`.

`tests/WPF-NT/Modern/Core/ScrollChainingTests.cs` (19 headless tests) covers nested scroll viewers, a list box (item
scrolling) and a DataGrid in a page, a horizontal list in a vertical page, text boxes, a modern control, the latching
and the fling, the wheel transaction, `PanningMode` set by the application, WPF's manipulation, and both switches;
the hand-over policy (the rest of a pan to the page, innermost first when the pan comes back, a fling that goes on in
the page with the rest of its distance, per axis), the application's override and the runtime option, the per-element
opt-out under both policies, and WPF's manipulation handed over (Windows) and latched.

### Verified, and what only a device can confirm

`eng/WPF-NT/wasm/touch.js` drives HelloWasm (a list of 60 items, a quantity box with `InputScope="Number"`, a
horizontal list, a multi-line text box, the page in a `ScrollViewer`) and the Northwind Orders and Customers views in
Playwright's emulated Pixel 7 (with JSPI) and iPhone 14
(without JSPI, as Safari; in Chromium, as Playwright has no WebKit here), with real touch sequences
(`Input.dispatchTouchEvent`: `touchStart`, `touchMove`s, `touchEnd`), and a desktop context. Checked: a drag pans the
page, the list and the Orders grid by the distance moved (the first step past the slop is not scrolled), a fast swipe
flings, a finger that rested before the lift does not, a tap clicks a button and selects a list item, a long press on
a text box opens its context menu, tapping a text box focuses the textarea inside the `pointerup` handler (recorded by
the page's own listeners: the `focusin` happens while `pointerup` is being dispatched, with the user's activation)
with `inputmode` `numeric` or `text`, tapping a button closes it (`inputmode` back to `none`), a shorter page keeps the
focused field visible, the mobile scroll bars are hidden at rest, shown while panning and faded after, and on the
desktop the theme's scroll bars stay and a mouse drag does not pan. Scroll chaining: pans in the list scroll it to
its top and leave the page where it is (latched), the next pan at the list's top scrolls the page; a vertical pan on
the horizontal list scrolls the page and a horizontal one the list; a pan in the multi-line text box scrolls its text;
on the Customers view a pan down on the grid at its top scrolls the page and one up scrolls the grid; in the desktop
context the wheel scrolls the list to its end and then the page.
`tests/WPF-NT/Modern/Core/MobileScrollBarsTests.cs` tests the scroll bars on the headless platform,
`ScrollChainingTests.cs` the chaining.

Headless Chromium shows no on-screen keyboard, so whether the keyboard really opens was not seen: the tests check the
condition browsers apply (a focus inside the gesture's handler). Only a real phone or tablet can confirm the keyboard
opening and closing, the keyboard kinds, iOS Safari's handling of `pointerup` versus `touchend` focus, how the page
behaves while iOS scrolls the visual viewport, and the feel of panning and flinging. Firefox and WebKit were not run.
The owner's report that lists did not pan on a phone was not reproduced in the emulated phones for a plain `ListBox`
(it panned before this change too); the causes found and fixed are those of [Scroll chaining](#scroll-chaining) (text
boxes, range controls and thumbs on the path, controls with their own scrolling). A real device must confirm that
lists, trees, combo box drop-downs and text boxes now pan, and the feel of the latching (a pan that reaches a list's
end stops there; the next one moves the page: the browsers' behaviour on phones too, see "Scroll hand-over per
platform").

## The asynchronous API

All of it works on every platform (the desktop too), so one code base runs everywhere:

```csharp
// Program.cs (in a page: inside BrowserApplication.RunAsync, see "An application of your own")
await app.RunAsync(new MainWindow());

// In the application
private async void OnDelete(object sender, RoutedEventArgs e)
{
    if (await MessageBox.ShowAsync(this, "Delete?", "Northwind", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
    {
        return;
    }

    bool? saved = await new EditOrderWindow { Owner = this }.ShowDialogAsync();
}
```

| Blocking | Asynchronous | Notes |
|---|---|---|
| `Application.Run()`, `Run(Window)` | `Application.RunAsync()`, `RunAsync(Window)`: `Task<int>` (the exit code) | Where the thread may block (the desktop, mobile, a browser with JSPI) the loop runs inside the call and the task is complete on return; otherwise it returns at once and completes at shutdown |
| `Window.ShowDialog()` | `Window.ShowDialogAsync()`: `Task<bool?>` | Modal without a nested frame (also the extension `WpfNt.Windows.WindowExtensions.ShowDialogAsync`) |
| `MessageBox.Show(...)` (18 overloads) | `MessageBox.ShowAsync(...)` (the same 18): `Task<MessageBoxResult>` | The platform's message box, or WPF NT's own window |
| `Dispatcher.PushFrame(frame)` | `Dispatcher.PushFrameAsync(frame)`: `Task` | Completes when `frame.Continue` becomes false, on `ExitAllFrames`, at shutdown |
| The "DoEvents" idiom (a frame ended by a posted callback) | `dispatcher.DoEventsAsync(priority)` | Completes after the work queued at that priority and above (default `Background`); `Dispatcher.Yield` also exists |
| `Dispatcher.Invoke` below `Send`, `DispatcherOperation.Wait()` on the dispatcher thread | `await dispatcher.InvokeAsync(...)` | Upstream API |
| `DragDrop.DoDragDrop(...)` | `DragDrop.DoDragDropAsync(...)`: `Task<DragDropEffects>` | No nested frame for drags inside the application; a system drag loop (Win32, X11, macOS) still runs inside the call, and the task is then complete on return |
| `OpenFileDialog`/`SaveFileDialog`/`OpenFolderDialog.ShowDialog()`, `ShowDialog(owner)` | `CommonDialog.ShowDialogAsync()`, `ShowDialogAsync(owner)`: `Task<bool?>` | The overwrite, create and file-not-found prompts are awaited too |
| | `PlatformServices.BlockingCallsSupported` | Whether the left column works here |
| | `ManagedDispatcherLoop.Pump()` | For hosts that drive a dispatcher themselves |

Menus, context menus, combo box drop-downs, `Popup`, tooltips, `Window.Show` and `Window.DragMove` never ran nested
loops in WPF NT: nothing to change. A text box's drag of selected text uses `DoDragDropAsync` where the thread cannot
block. `PrintDialog` is a stub on every platform but Windows.

**Where the left column throws** (`BlockingCallsSupported` false): at once, before anything is shown, with
`PlatformNotSupportedException` whose message names the replacement. The methods are not marked
`[UnsupportedOSPlatform("browser")]`, because they work in browsers with JSPI; an analyzer that suggests the
asynchronous form in projects that target the browser is a possible addition. Guidance: write new code with the
asynchronous forms; they cost nothing on the desktop.

**Migration.** `ShowDialog()` in an event handler becomes `await ShowDialogAsync()` in an `async void` handler; a
method that returned the dialog's result becomes `async Task<T>`; a `Dispatcher.PushFrame` "wait until" loop becomes
an awaited `TaskCompletionSource`; `Thread.Sleep` becomes `await Task.Delay`. Code after an `await` continues from
the dispatcher's loop, so, unlike with a nested frame, the caller's caller has returned: state the caller relied on
across the dialog must live in the continuation.

**The proof without a browser.** `HeadlessPlatform.NoNestedLoops = true` makes the headless platform refuse blocking
calls exactly as a page without JSPI (the outermost frame, the test's own pump, still runs).
`tests/WPF-NT/Modern/Core/AsyncModalTests.cs` runs an application with a menu bar and submenu, a context menu, combo
boxes, a popup, a tooltip, a modal dialog, message boxes and drags in that mode; any nested frame anywhere in WPF
fails the test. `Application.RunAsync` is tested in a process of its own, driven by `ManagedDispatcherLoop.Pump` as the
page drives it.

## The page: Browser and Device

`WpfNt.Web.Browser` and `WpfNt.Devices.Device` are the same API as in the remote backend
([REMOTE.md](REMOTE.md#the-browser-api); every module and backend in [DEVICE.md](DEVICE.md)): the browser backend
implements `IPlatformBrowser` with `BrowserPage` (`WpfNt.Platform.Browser`) over `wpf-nt.js`: `browserInfo` (the page's
information, read each time), `evalScript` (an indirect `eval`, its value or error as JSON: `Browser.EvalAsync`), the
application's `localStorage` (keys prefixed with `wpf-nt:<the page's path>:`: `Browser.Storage`, `Device.Preferences`),
`download` and `openUri`; `Device`'s modules are the page's (`WebDeviceModules`, shared with the remote backend: links,
`navigator.share`, `navigator.geolocation`, `navigator.vibrate`, the preferences, `sms:`), through `PlatformServices.Device`.
`Device`'s synchronous methods (`Permissions.Request`, `Geolocation.GetLocation`...) need JavaScript Promise
Integration like every blocking call; their `Async` forms work everywhere. `eng/WPF-NT/wasm/browser-api.js` checks it
with samples/HelloWasm (`?test&browserApi`: the information, the query, scripts, an exception, the storage, the
preferences (a typed value too), `Device.Valid`, the launcher's links, the location the page gives (the context's
position) and the share sheet (recorded); 13 checks); the remote backend's side is `tests/remote/browser.js`. A page
served with a Content Security Policy must allow `'unsafe-eval'` for `Browser.EvalAsync`.

## Build, serve, debug

Needs the .NET 10 SDK; no workload for the interpreter (`dotnet workload install wasm-tools` for [AOT](#aot)). Node
with Playwright only for the scripted runs.

```bash
eng/WPF-NT/make-prebuilt.sh                                            # once: WPF NT's assemblies and markup compiler
dotnet publish samples/HelloWasm -c Release                             # about 1 minute; trimmed (the framework only)
node eng/WPF-NT/wasm/serve.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot 8080   # then http://127.0.0.1:8080/
dotnet publish samples/NorthwindDashboard.Browser -c Release
node eng/WPF-NT/wasm/serve.js artifacts/bin/NorthwindDashboard.Browser/Release/net10.0/publish/wwwroot 8080
```

- Any static file server works; `serve.js` serves the precompressed `.br`/`.gz` files the SDK writes and the
  `application/wasm` type. No special headers are needed.
- The samples reference WPF NT from a prebuilt folder (`WpfNtPrebuilt`, `WPFNT_PREBUILT`, default
  `artifacts/prebuilt`) and build the browser backend and the modern controls from source
  (`samples/Browser.Common.props` and `.targets`). `-p:PublishTrimmed=false` skips trimming (a faster publish, a
  larger download).
- Query strings (every page that starts with `wpfnt.start`): `?nojspi` (behave as without JSPI), `?trace` (the
  backend's calls and events in the console), `?env.NAME=value` (an environment variable of the application, such as
  `WPFNT_STARTUP_PREFETCH=0`), `?rtopt=--trace=N:Namespace` (a Mono runtime option: the interpreter's method trace
  found the LineServices crash), `?nojiterpreter`; other keys become `--key value` arguments of `Main`. HelloWasm:
  `?test` (the smoke test's console lines), `?blocking` (Main with the blocking `Application.Run` inside
  `BrowserApplication.Run`, as an unmodified application: runs with JSPI, and shows the exception without it); NorthwindDashboard: `?view=Sales`, `?onlineMaps`, `?test`.
- Debugging: the browser's developer tools show the console (`Console.WriteLine`, unhandled exceptions with managed
  stacks; a failure that ends `Main` is also shown on the page). A Debug publish (`-c Debug`) can be debugged from the
  browser's tools through the SDK's debug proxy, as any .NET WebAssembly application.
- Build switches (MSBuild properties, for the samples and for projects on the package alike):

  | Property | Default | What |
  |---|---|---|
  | `RunAOTCompilation` | `false` | `true`: the hot assemblies are compiled ahead of time ([AOT](#aot)); needs the `wasm-tools` workload |
  | `WpfNtAotAssemblies` | the hot list | The assemblies AOT compiles (`A;B;C`), or `*` for all of them (which does not start yet, see [AOT](#aot)) |
  | `PublishTrimmed` | `true` | `false`: no trimming (a faster publish, about 3 MB more to download); AOT requires trimming |
  | `WpfNtBrowserLazyLoad` | `true`; `false` with AOT | `false`: every assembly is part of the startup download ([Assemblies loaded after startup](#assemblies-loaded-after-startup)) |
  | `WpfNtBrowserLazyAssembly` (items) | themes, printing, ... | `Remove` keeps an assembly in the startup download, `Include` adds one |
  | `WpfNtBrowserNativeWait` | `true` in native builds | `false`: JSPI through the import behind `Console.Clear()` in native builds too |
  | `InvariantGlobalization` | `false` | `true` leaves out the ICU data (the page downloads one of three files, 0.14 to 0.25 MB); formatting and comparison then use the invariant culture. Not measured as a build |
  | `WasmEnableSIMD`, `WasmEnableExceptionHandling` | `true` (the runtime's defaults) | Left on: the frame conversion and the renderer use `Vector128`, and the runtime as it ships is built with both; turning one off needs the workload and a native build |
  | `WasmNativeWorkload=false` | | Builds as on a machine without the workload although it is installed |

## An application of your own

From the `IceTeaGroup.WPF-NT` package ([PACKAGING.md](PACKAGING.md)): the project of a desktop application, plus the
`RuntimeIdentifier` `browser-wasm`. Nothing else is needed, and nothing refers to this repository:

```xml
<Project Sdk="IceTeaGroup.WPF-NT/1.0.0-preview.1">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
```

…with `App.xaml` (an `Application` with `StartupUri`) and `MainWindow.xaml`/`.cs` next to it, as in a WPF project on
Windows (`tests/WPF-NT/Packaging/BrowserApp` is exactly this). The same project without the `RuntimeIdentifier` line
is the desktop application, so one project serves both: `dotnet publish -c Release -r browser-wasm` builds the page.

```bash
dotnet publish -c Release                          # bin/Release/net10.0/publish/wwwroot: any static file server serves it
dotnet publish -c Release -p:RunAOTCompilation=true   # with the wasm-tools workload: the hot assemblies ahead of time
```

What the SDK does for a browser project (`Sdk/WpfNt.Browser.props` and `.targets` of the package):

- It builds the project as a `Microsoft.NET.Sdk.WebAssembly` application (that SDK's props and targets are imported
  around `Microsoft.NET.Sdk`'s once the project's `RuntimeIdentifier` is known) and references the browser backend
  (`backends/browser/WpfNt.Platform.Browser.dll`) instead of the desktop backends, SDL3 and the accessibility bridges.
- **The entry point.** The markup compiler's `App.Main` calls the blocking `Application.Run`, which only browsers
  with JSPI can run. Unless the project sets a `StartupObject`, the SDK generates the page's entry point
  (`WpfNtBrowserProgram`, in `obj/`): it loads the fonts, then creates the application class of `App.xaml`
  (its `x:Class`), calls `InitializeComponent()` and awaits `Application.RunAsync()`. So an application with a
  `StartupUri` runs in every browser as it is. A project with its own `Main` sets `StartupObject` and calls
  `BrowserApplication.RunAsync` itself (below); `WpfNtBrowserGenerateMain=false` turns the generation off.
- **The page.** `index.html`, `main.js` and `wpf-nt.js` come from the package (`backends/browser/template`,
  `wwwroot`); a project with its own `wwwroot/index.html` or `wwwroot/main.js` uses those instead (copy the
  package's to start from).
- **Fonts.** Liberation Sans and DejaVu Sans come from the package (`backends/browser/fonts`, with their licenses),
  are served from `wwwroot/fonts` and loaded by the generated entry point. A project adds its own with
  `<WpfNtBrowserFont Include="Fonts/Inter-Regular.ttf" />`; `WpfNtBrowserDefaultFonts=false` leaves the two out.
- **Trimming** is on and limited to the framework (`TrimMode=partial`; the WPF NT assemblies and the application
  stay whole, with the trimming roots of `Sdk/WpfNt.Trimming.targets`), and the build switches of
  [Build, serve, debug](#build-serve-debug) apply (`RunAOTCompilation`, `WpfNtAotAssemblies`, `WpfNtBrowserLazyLoad`...).

An entry point of your own (a `StartupObject`), for code before the application starts or the blocking form:

```csharp
public static async Task Main(string[] args)
{
    await BrowserApplication.LoadFontsAsync("fonts/LiberationSans-Regular.ttf", "fonts/DejaVuSans.ttf");

    // Every browser (the application uses the asynchronous calls):
    BrowserApplication.RunAsync(async () =>
    {
        var app = new App();
        app.InitializeComponent();
        await app.RunAsync(new MainWindow());
    });

    // Or, for an unmodified application, browsers with JSPI only:
    // BrowserApplication.Run(() => { var app = new App(); app.InitializeComponent(); app.Run(new MainWindow()); });
}
```

`BrowserApplication` also has `MainWindowIsPage`, `EndPageText`, `ExitUrl` and `End()`
([The main window is the page](#the-main-window-is-the-page)), `LoadFilesAsync`, `Download`, `OpenUri`
([Files](#files)), `LazyAssemblies` and `LoadAssembliesAsync`
([Assemblies loaded after startup](#assemblies-loaded-after-startup)), `Mark` ([Startup](#startup)) and
`UnhandledException`.

The samples of this repository are not built from the package (it would have to be packed first): they are
`Microsoft.NET.Sdk.WebAssembly` projects that take WPF NT from a prebuilt folder and the backend from source
(`samples/Browser.Common.props`/`.targets`), with the same backend targets
(`WpfNt.Platform.Browser/build/WpfNt.Platform.Browser.targets`) the package's SDK imports.

## Sizes and timings

Headless Chromium 153 on a 4-core Linux cloud VM shared with other builds, served from localhost (no network time:
the download rows are what a network adds), device scale 1, .NET 10.0.15 runtime packs, one thread, with JavaScript
Promise Integration. "Before" is the state before this round of work (the interpreter, no workload), measured the
same way; "interpreter" and "AOT" are the defaults now (`dotnet publish -c Release`, and with
`-p:RunAOTCompilation=true`), both published on a machine with the `wasm-tools` workload. Medians (startup: of
5 fresh browsers; frames: of 20 inputs in each); the machine's load moves the startup times by 10 to 20 %
between sessions, so differences of that size between columns measured hours apart mean nothing.
`eng/WPF-NT/wasm/bench.js` produces all of it.

| | HelloWasm: before | interpreter | AOT | Northwind: before | interpreter | AOT |
|---|---:|---:|---:|---:|---:|---:|
| Download before the first frame (brotli) | 10.2 MB | 9.2 MB | 14.7 MB | 11.2 MB | 10.2 MB | 16.3 MB |
| Whole download (brotli / raw) | 10.2 MB / 34.9 MB | 10.2 MB / 35.1 MB | 14.7 MB / 61.1 MB | 11.2 MB / 38.4 MB | 11.2 MB / 38.6 MB | 16.3 MB / 68.0 MB |
| of which `dotnet.native.wasm` (brotli) | 0.9 MB | 0.9 MB | 6.3 MB | 0.9 MB | 0.9 MB | 7.0 MB |
| Navigation to runtime ready | 0.8 s | 0.7 s | 1.2 s | 1.0 s | 0.7 s | 1.2 s |
| Navigation to the first frame | 3.4 s | 2.7 s | 2.9 s | 6.5 s | 5.6 s | 4.8 s |
| First view switch (Sales: click to shown) |  |  |  | 1.8 s | 1.8 s | 1.2 s |
| The six views, each shown the first time |  |  |  | 1.8, 1.5, 0.7, 1.5, 1.1, 1.0 s | 1.8, 1.7, 0.7, 1.6, 1.1, 1.0 s | 1.2, 1.2, 0.5, 1.2, 0.8, 0.7 s |
| A view shown again |  |  |  | 464 ms | 401 ms | 312 ms |
| Wheel notch to its frame (Orders grid, median) |  |  |  | 154 ms | 144 ms | 91 ms |
| Pointer move to its frame (hover, median) | 18 ms | 18 ms | 8 ms | 50 ms | 54 ms | 35 ms |
| Click to its frame (a button, median) | 15 ms | 17 ms | 9 ms |  |  |  |
| A modal dialog (click to loaded) | 183 ms | 180 ms | 159 ms |  |  |  |
| Publish (clean, trimmed) | 75 s | 103 s | 398 s | 238 s | 279 s | 638 s |

What the numbers say:

- **Against before**: the first frame comes 0.7 to 0.9 s sooner (the classification tables, see [Startup](#startup)),
  and 1 MB less is downloaded before it (the [assemblies loaded after startup](#assemblies-loaded-after-startup)).
  Frame times of the interpreter are unchanged: nothing in the renderer was changed.
- **The interpreter is the default because of the download and the build.** AOT of the hot assemblies makes frames 1.5 to 2
  times faster (a wheel notch on the Orders grid 144 ms to 91 ms, a view shown again 401 ms to
  312 ms), and first views by about a third, for 4.5 to 5.1 MB more to download and 2 to 4 times the publish time.
  The first frame comes about as fast either way from localhost: AOT starts the bigger module 0.5 s later and
  then runs the startup code faster. On a real network the interpreter shows the first frame sooner; an
  application whose users keep it open and scroll, edit and switch views wants AOT.
- **Without JSPI** the same interpreter build measures the same within noise (first frame 5.4 s, views
  1.7, 2.3, 0.7, 1.8, 1.6, 1.1 s, again 394 ms, wheel 145 ms, hover 54 ms).
- **The largest downloads** (brotli, the interpreter): PresentationFramework 1.7 MB, PresentationCore 1.1 MB, the
  runtime (`dotnet.native.wasm`) 0.9 MB, SDM 0.7 MB, System.Private.CoreLib 0.7 MB (trimmed),
  System.Private.Xml 0.6 MB. The WPF NT assemblies are not trimmed (WPF finds what it runs by reflection). With AOT,
  `dotnet.native.wasm` holds the compiled code: 7.0 MB (brotli) for the dashboard.
- **Presenting a frame** costs little: `putImageData` from a view of WebAssembly memory took about 7 ms per
  megapixel (HelloWasm: 75 presents, 1.09 million pixels, 7.3 ms in all), and only the dirty rectangles are copied, so a hover or a caret blink copies a few
  thousand pixels. It is the path winforms-nt uses with the same renderer; alternatives (a WebGL texture upload,
  which copies the same pixels; an `OffscreenCanvas` on a worker, which needs threads) were not tried, because the
  copy is a few percent of a frame: nothing was changed here.

## Startup

Where the time to the first frame goes (the interpreter, from the marks of `wpf-nt.js`:
`globalThis.__wpfnt.marks`, on the browser's performance timeline as `wpfnt:<name>`; `BrowserApplication.Mark` adds
an application's own; `?env.WPFNT_TRACE_STARTUP=1` prints WPF NT's own steps to the console):

| Step | HelloWasm | Northwind dashboard |
|---|---:|---:|
| Download, WebAssembly compile, runtime start, assemblies loaded (navigation to `runtime-ready`) | 0.7 s | 0.7 s |
| Fonts fetched and written to the file system, `Main` (to `loop-entered`) | 0.1 s | 0.2 s |
| `App` and its resources, the main window's XAML and constructor (to `first-window`) | 1.0 s | 1.9 s |
| Theme styles, first layout (to WPF NT's `layout` step) | 0.5 s | 2.1 s |
| First render and present (to `first-frame`) | 0.4 s | 0.7 s |
| **First frame** | **2.7 s** | **5.6 s** |

- From localhost the download is a small part (the files arrive, the module is compiled and the runtime starts in
  0.7 s); everything after `runtime-ready` is
  interpreted startup code: XAML and BAML loading, style and template application, layout, the first render. That is
  what AOT of the hot assemblies shortens (the dashboard: window 1.9 s to 1.7 s, layout and first render 2.8 s to 1.7 s).
- **The Unicode classification tables** were 0.5 to 0.8 s of every start (0.4 s of one core on the desktop): WPF's text
  stack reads a table of every code point's class, which WPF NT builds from the Unicode database at the first text.
  The 16 supplementary planes are now built when a character of theirs is first classified (an emoji, a rare
  ideograph: one plane, 65 536 lookups); the Basic Multilingual Plane, which is what text normally is, takes 60 to 75 ms interpreted.
  This is the one startup change that is not specific to the browser.
- The font index is built over the fonts the application loaded (two to five files: a few milliseconds); the theme
  dictionary takes 90 to 100 ms.
- Not done: a snapshot of the started runtime (the .NET runtime has none for WebAssembly), compiled XAML beyond BAML.

## AOT

`-p:RunAOTCompilation=true` (the `wasm-tools` workload, a Release publish) compiles **the hot assemblies** ahead of
time and leaves the rest to the interpreter: PresentationCore (the renderer, text, layout core, input), WindowsBase,
System.Drawing.Managed (SDM: the rasterizer), WpfNt.Platform and its browser backend, WpfNt.Modern (the modern controls), and
System.Private.CoreLib (always: the other images call its wrappers). `WpfNtAotAssemblies` names another set
(`-p:WpfNtAotAssemblies="PresentationCore;System.Drawing.Managed;MyApp"`); an application adds its own assembly when its code is hot.

| | Interpreter | AOT, the hot assemblies | AOT, every assembly (`WpfNtAotAssemblies=*`) |
|---|---|---|---|
| HelloWasm: whole download (brotli) | 10.2 MB | 14.7 MB | 21.5 MB |
| HelloWasm: publish | 103 s | 398 s | 790 to 830 s |
| Runs | yes | yes (both samples, both modes) | **no**: the page stalls before its first window |

- **Compiling everything does not work yet.** The build succeeds (PresentationUI excepted, see below), the runtime
  starts, WPF NT's startup reaches the theme dictionary and the font tables, and then no window is created and no
  exception is reported; the cause was not found. The same happens as soon as PresentationFramework and System.Xaml
  join the hot list (the dashboard, 4 of 4 starts), so it is in the compiled code of one of those two. It would also double the hot set's extra download for code that
  runs once (XAML loading, property system setup).
- **PresentationUI** (the XPS viewer's signing and rights dialogs) is built on Windows Forms, which a page does not
  have; the AOT compiler refuses its unresolved references, so the interpreter runs it in every AOT build, as on
  Android and iOS.
- **No assemblies loaded after startup with AOT**: an AOT image binds the assemblies it references while it is
  loaded, and waiting for a download there trapped the page ("null function") in about half of the starts of the
  dashboard. AOT builds therefore download everything at startup (`WpfNtBrowserLazyLoad` is false with AOT).
- Other levers looked at: `WasmStripILAfterAOT` is on by default in .NET 10 (the IL of compiled methods is already
  stripped); SIMD and WebAssembly exception handling are on by default and the shipped runtime is built with them
  (the frame conversion and the renderer use `Vector128`; the interpreter runs those intrinsics too); a recorded AOT
  profile (`WasmAotProfilePath`) needs the runtime's profiler build and was not tried: the assembly list gets most of
  it with nothing to record.

## Assemblies loaded after startup

What an application rarely needs is not part of the startup download (the interpreter; not with AOT, see above):
the other themes (Aero, Aero Lite, Classic, Luna, Royale, Fluent, Android, iOS: Aero2 is the default theme and
stays), ReachFramework (printing and XPS), UIAutomationClient, System.Windows.Presentation, the data-binding
helpers for System.Data, System.Core and System.Drawing, and framework assemblies WPF references and a page seldom
runs (System.Data.Common, System.Drawing.Common, System.Security.Cryptography.Xml and .Pkcs, ...). They are the
project's `WpfNtBrowserLazyAssembly` items, 1.0 MB with brotli for the samples (22 files).

- The page downloads them in the background once the runtime runs (done 0.6 s after the first frame of the
  dashboard, from localhost) and keeps the bytes; the runtime loads one from those bytes when code first needs it
  (an assembly resolver of the backend), synchronously, in every browser.
- Code that needs one before its download has finished waits for it where the loop can suspend (JSPI); without JSPI
  the load fails (`FileNotFoundException`) and the console says what to do: `await BrowserApplication.LoadAssembliesAsync("PresentationFramework.Fluent")`
  before the code that needs it (setting `ThemeMode` in the first window, for example), or keep the assembly in the
  startup download with `<WpfNtBrowserLazyAssembly Remove="PresentationFramework.Fluent" />`.
- `WpfNtBrowserLazyLoad=false` turns it off. Neither sample needs any of these assemblies in its scenarios;
  `eng/WPF-NT/wasm/lazy.js` runs the paths with HelloWasm (`?load=PresentationFramework.Luna`): the background
  download, the wait with JSPI, the failure without it, and `LoadAssembliesAsync`.
- Considered and not done: fonts loaded on demand (DejaVu Sans, 0.29 MB with brotli, is the fallback for symbols and
  scripts; WPF NT's font index would have to learn fonts that arrive later) and font subsetting (the application
  chooses the fonts it serves: `WpfNtBrowserDefaultFonts=false` and its own files).

## Files

A page cannot see the computer's files; it gets the files the user picks and gives files back as downloads. The
common dialogs do that (`BrowserDialogs`; `NativeUI.Dialogs = NativeUIMode.Nt`, [NATIVE-UI.md](NATIVE-UI.md), turns it off):

| Dialog | In a page |
|---|---|
| `OpenFileDialog` | The browser's file picker (every browser). The picked files are copied into the page's in-memory file system (`/tmp/wpfnt-files/<n>/<name>`) and `FileName`/`FileNames` are those paths: the application reads them as files. `Filter` becomes the picker's accepted extensions, `Multiselect` its multiple selection |
| `SaveFileDialog` | Chromium (File System Access API): the browser's save picker, with `FileName` as the suggested name and the filter's extensions; the dialog returns a path in the in-memory file system, and what the application writes there is written to the picked file (after the file has been unchanged for a quarter of a second, and again after later changes). Other browsers, when the application proposed a `FileName`: the file the application writes is downloaded under that name |
| `OpenFolderDialog`, a save dialog without a name where there is no save picker, a dialog opened without a user's action | WPF NT's own dialog over the in-memory file system (the fallback, as before) |

Use `ShowDialogAsync` (every browser) or `ShowDialog` (JSPI). The pickers open only from a user's action (the click
or key that led to the dialog, within a few seconds). `BrowserApplication.Download(name, bytes)` downloads a file
directly, `LoadFilesAsync` puts served files into the in-memory file system. Files live until the page is closed
(no OPFS persistence).

## Tests

| What | Where | Result here |
|---|---|---|
| The asynchronous API and the no-nested-loops mode | `tests/WPF-NT/Modern/Core/AsyncModalTests.cs` (headless, every desktop OS) | Part of the modern suite: 566 of 566 pass on Linux |
| Single-thread composition on Linux | `WPFNT_SINGLE_THREAD=1` with the modern suite | 550 of 555: the 5 failures are the scroll-layer pre-paint tests (idle painting needs the composition thread) |
| HelloWasm in Chromium, with JSPI and with JSPI removed | `eng/WPF-NT/wasm/smoke.js` | 16 of 16 checks in each mode (the interpreter with and without the workload, and AOT) |
| The main window is the page | `eng/WPF-NT/wasm/pagemode.js`; `tests/WPF-NT/Modern/Core/PageModeTests.cs` (headless) | 22 of 22 checks; 6 of 6 tests |
| High-DPI pages, touch, an input method composition | `eng/WPF-NT/wasm/input.js` | 12 of 12 checks; Firefox and WebKit skipped (not installed) |
| Touch on phones: panning, flings, taps, long press, the soft keyboard, the visible area, mobile scroll bars, scroll chaining | `eng/WPF-NT/wasm/touch.js` (HelloWasm, and Northwind with `--northwind`); `tests/WPF-NT/Modern/Core/MobileScrollBarsTests.cs` | 47 of 47 checks (Pixel 7 with JSPI, iPhone 14 without, in Chromium; a desktop context with the wheel; the Orders and Customers grids), scroll chaining included; 1 of 1 test |
| Accessibility: roles, names and states in Chromium's accessibility tree, focus, typing, clicks of assistive technologies | `eng/WPF-NT/wasm/accessibility.js` | 77 of 77 checks in each mode |
| `OpenFileDialog`, `SaveFileDialog` | `eng/WPF-NT/wasm/files.js` | 7 of 7 checks (the save picker is a stand-in) |
| An application built against the `IceTeaGroup.WPF-NT` package | `tests/WPF-NT/Packaging/BrowserApp`, `eng/WPF-NT/wasm/packaged.js` | 6 of 6 checks in each mode |
| The assemblies loaded after startup | `eng/WPF-NT/wasm/lazy.js` | 5 of 5 checks |
| The Northwind dashboard in Chromium, both modes | `eng/WPF-NT/wasm/northwind.js` | 6 of 6 checks in each mode |
| The modern suite in the page | `tests/WPF-NT/Wasm`, `eng/WPF-NT/wasm/tests.js` | 349 of 363 pass in 285 s (2 more skipped); the 14 failures are listed below (run before this round of work; not run again) |
| Sizes and timings | `eng/WPF-NT/wasm/bench.js hello\|northwind <wwwroot>` | [Sizes and timings](#sizes-and-timings) |

```bash
node eng/WPF-NT/wasm/smoke.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot [screenshot folder]
node eng/WPF-NT/wasm/northwind.js artifacts/bin/NorthwindDashboard.Browser/Release/net10.0/publish/wwwroot [screenshot folder]
node eng/WPF-NT/wasm/pagemode.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot [screenshot folder]
node eng/WPF-NT/wasm/input.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot [screenshot folder]
node eng/WPF-NT/wasm/touch.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot [screenshot folder] \
  --northwind artifacts/bin/NorthwindDashboard.Browser/Release/net10.0/publish/wwwroot
node eng/WPF-NT/wasm/accessibility.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot [screenshot folder]
node eng/WPF-NT/wasm/files.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot
node eng/WPF-NT/wasm/lazy.js artifacts/bin/HelloWasm/Release/net10.0/publish/wwwroot
node eng/WPF-NT/wasm/bench.js northwind artifacts/bin/NorthwindDashboard.Browser/Release/net10.0/publish/wwwroot --runs 5
dotnet publish tests/WPF-NT/Wasm -c Release
node eng/WPF-NT/wasm/tests.js artifacts/bin/WpfNt.Modern.Tests.Browser/Release/net10.0/publish/wwwroot [filter...]
```

- The smoke test drives the page like a user (clicks and keys at the positions the sample prints with `?test`):
  button, text box with editing keys, check box, a combo box drop-down chosen with the keyboard, a menu,
  `MessageBox.ShowAsync` answered by a click and by the keyboard, `ShowDialogAsync` (typing in the dialog, its combo
  box, the owner taking no input, the timer-driven progress bar still animating), then the blocking calls: with JSPI
  they must work, without it they must throw naming the asynchronous form. A second page (`?blocking`) starts with
  the blocking `Application.Run`: with JSPI the application runs and takes input; without it the page must show the
  exception, which names `Application.RunAsync`.
- "Without JSPI" removes `WebAssembly.Suspending` and `WebAssembly.promising` from the page before any script runs,
  which is what the backend tests for.
- The modern suite in the page is the desktop suite's sources (the same `TestRunner`) compiled for `browser-wasm`,
  without the tests of the desktop backends, the Win32 compatibility layer, processes, media and web engines. It runs
  on the headless platform inside the page's loop: the tests pump nested dispatcher frames, which wait through JSPI
  (`HeadlessPlatform.DispatcherLoopFactory`, `BrowserApplication.CreateWaitLoop`).
- The 14 failures of the suite in the page: 4 read files of the repository (three shader files, a GeoJSON file);
  5 are the scroll-layer pre-paint tests (no composition thread, as with `WPFNT_SINGLE_THREAD=1` on Linux); 2 need
  threads (`PenTests.Pen_InkCanvas_CollectsStrokesWithPressure_AndErases`,
  `WpfNtCoreTests.DispatcherSynchronizationContext_WaitsUnderLockContention`); 1 is a time limit the interpreter
  misses (3000 Gantt tasks added in 3.9 s, limit 3 s); 1 reads the desktop's settings as the SDL backend does
  (`MotionTests.ReducedMotion_DesktopSettingsForSdl`); 1 is a real difference to look at
  (`LineServicesTests.NumberSubstitution_DrawsNativeDigits`: Arabic-Indic digits are not substituted in the page,
  where the culture data is the runtime's reduced ICU set).
- `input.js`: the input method test drives Chromium's input method interface through the DevTools protocol
  (`Input.imeSetComposition` for the preedit text, `Input.insertText` for the commit), which is the path a real input
  method takes inside the browser; no operating system input method was used. Touch is Playwright's touch screen
  (pointer events of type touch). High-DPI is Chromium's device scale emulation.
- CI: `.github/workflows/wpfnt-wasm.yml`, started by hand: builds the prebuilt folder, publishes HelloWasm (no
  workload), runs the smoke test in both modes, the page mode test, the input, accessibility and file dialog tests; packs the package
  and runs the application built against it; optionally the Northwind scenario, the tests in the page and an AOT
  build (which installs the workload); uploads the screenshots.

## Limits and what is next

- **Speed.** The interpreter is the default; AOT of the hot assemblies is opt-in ([AOT](#aot)). Compiling every
  assembly does not start yet. First views of a complex application take 1 to 2 s interpreted.
- **Browsers.** Run in Chromium only. Firefox and WebKit were not available to Playwright on the build machine; the
  mode they would use (no JSPI) was run in Chromium with JSPI removed. Mobile browsers were run only
  as Playwright's emulated phones in Chromium (no real soft keyboard).
- **`System.Net.WebRequest` paths**: `Frame`/`NavigationWindow` navigation to XAML URIs, `XmlDataProvider.Source`,
  images from http(s) URIs (download with `HttpClient` and set `BitmapImage.StreamSource`), sounds and XPS documents
  by URI.
- **Windows**: floating windows (dialogs, owned windows) cannot be resized by the user (no resize borders), have no
  minimize/maximize buttons, and their title bar is not themed by WPF; `WindowChrome` is not applied to them; one
  "screen" (the page). The main window is the page and has no frame at all.
- **Scroll layers** are not pre-painted (no composition thread): scrolling paints the strips that come in.
- **Files**: no folder picker, no persistence (OPFS); the save picker of the File System Access API was run with a
  stand-in only; a saved file is delivered a quarter of a second after the application last wrote it.
- **Clipboard**: text only; a Paste command without the Ctrl+V key reads the last text the page saw (the browser's
  asynchronous read needs a permission prompt), except the Paste of the text boxes' context menu, which reads the
  system clipboard first (`IPlatformClipboard.RefreshThen`; the browser may ask once, and a refused read pastes what
  the page saw last). Images on the clipboard are not transferred.
- **Accessibility**: ARIA elements over the canvases, on request; not heard with a screen reader yet
  ([ACCESSIBILITY.md](ACCESSIBILITY.md#browser-aria)).
- **Not in the page (v1)**: media (`MediaElement`: a `<video>` behind `IPlatformMedia` is the plan), the
  WebView2 stand-in (an `<iframe>` engine is the plan), printing, drags out of the page and files dropped from the
  desktop, Windows Forms interop, the Win32 compatibility layer.
- **Not run**: pen input; pinch; a real phone or tablet (the soft keyboard itself, iOS Safari); an operating
  system's input method.
- **Touch**: virtualizing lists and grids pan by whole items (item-based scrolling, as on Android and iOS); a second
  finger only feeds WPF's touch devices (no pinch zoom of the page).
- **Digit substitution**: `LineServicesTests.NumberSubstitution_DrawsNativeDigits` fails in the page (Arabic-Indic
  digits are not substituted, where the culture data is the runtime's reduced ICU set); not looked at.
- **`Console.Clear()`** is the suspending import in builds without the workload: an application must not call it
  there.
- **Runtime internals**: the JSPI hook of builds without the workload relies on two names of the .NET 10 runtime
  (`mono_wasm_console_clear`, `mono_wasm_invoke_jsexport`), native builds on the second; if a runtime changes them
  the backend falls back to the asynchronous mode.
- **The package**: no `dotnet new` template; a migrated Windows project (a `-windows` target framework) has not been
  built for the browser.

## Source files

| Path | What |
|---|---|
| `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Browser/BrowserPlatform.cs` | `IPlatform`/`IWindowingPlatform`: events, routing, activation and z-order, screens, settings, clipboard; the dispatcher loops |
| `.../BrowserWindow.cs` | `IPlatformWindow`/`IPlatformSurface`: bounds, the page mode, the frame conversion and present, cursors, text input area |
| `.../BrowserApplication.cs` | `Run`, `RunAsync`, `LoadFontsAsync`, `LoadFilesAsync`, `Download`, `CreateWaitLoop`; the page mode's settings and `End`; the resolver of the assemblies loaded after startup; `Mark` |
| `.../BrowserDialogs.cs` | `OpenFileDialog` and `SaveFileDialog` through the browser |
| `.../BrowserTouchInput.cs`, `BrowserTextInput.cs` | Fingers (WPF touch devices, panning, flings, taps, long presses), the soft keyboard (what takes text, its kind) and the visible area |
| `src/.../WpfNt.Platform.Mobile/MobileScrollBars.cs` | The mobile scroll bars (shared with the Android and iOS backends) |
| `src/.../WpfNt.Platform.Mobile/TouchScrollTarget.cs` | What a finger pans: the scroll chain under it (shared with the Android and iOS backends) |
| `src/.../PresentationFramework/WpfNt/Controls/ScrollChaining.cs` | Scroll chaining for the wheel, touch and WPF's manipulation (`ScrollChaining`, `ScrollChain`, `IScrollChainElement`) |
| `.../native/wpfnt_browser.c`, `wpfnt_browser.lib.js` | The suspending wait of native builds |
| `.../template/index.html`, `main.js` | The page the package's SDK uses unless the project has its own |
| `.../BrowserInterop.cs`, `wwwroot/wpf-nt.js` | The `[JSImport]`/`[JSExport]` surface and the page side: JSPI hooks, the pump, windows, input, text input, files |
| `.../build/WpfNt.Platform.Browser.targets` | Adds `wpf-nt.js` to an application's `wwwroot`; the native wait, the AOT selection, the assemblies loaded after startup |
| `eng/WPF-NT/sdk/WPF-NT/Sdk/WpfNt.Browser.props`, `.targets` | The package's project SDK for `browser-wasm`: the WebAssembly SDK, the page, the fonts, the generated entry point |
| `src/.../WpfNt.Platform/Windowing/IWindowingPlatform.cs` (`IsApplicationSurface`, `SetApplicationMain`, `OnCloseQuery`), `PresentationFramework/WpfNt/Hosting/PlatformWindowHost.cs` | The main window as the application's surface, in the platform layer and in WPF |
| `src/.../PresentationCore/WpfNt/Text/ClassificationTables.cs` | The classification tables, a plane at a time |
| `src/.../WpfNt.Platform/Threading/ManagedDispatcherLoop.cs` (`Pump`), `IPlatform.cs` (`BlockingCallsSupported`), `Headless/HeadlessPlatform.cs` (`NoNestedLoops`, `DispatcherLoopFactory`) | The platform layer's part |
| `src/.../PresentationCore/WpfNt/Composition/Partition.cs` | The pumped (single-thread) composition partition |
| `samples/HelloWasm`, `samples/NorthwindDashboard.Browser`, `samples/Browser.Common.props`/`.targets` | The samples and their shared build settings |
| `tests/WPF-NT/Wasm` | The modern suite for the page |
| `tests/WPF-NT/Packaging/BrowserApp` | An application on the package, for the browser |
| `eng/WPF-NT/wasm/` | `serve.js`, `page.js` (Playwright helpers), `smoke.js`, `northwind.js`, `tests.js`, `pagemode.js`, `input.js`, `touch.js`, `accessibility.js`, `files.js`, `lazy.js`, `packaged.js`, `bench.js` |
