# Remote backend: an application on a server, shown in a web browser

The remote backend runs a WPF NT application on a server and shows it in a web browser. The application is unchanged:
the same build that runs on the desktop, a .NET process on the server with its own files, database connections and
native libraries. The browser receives pixels and sends input; nothing of the application, neither its assemblies nor
its data, goes to the client. `ShowDialog` and `MessageBox.Show` block as on the desktop, and a browser that loses its
connection or reloads comes back to its running instance.

```bash
wpf-nt serve path/to/App.dll                                    # http://127.0.0.1:8080/: every browser gets its own instance
wpf-nt serve --app /northwind=Northwind.dll --app /crm=RelayCrm.dll   # two applications on one port; the root lists them
wpf-nt serve --host 0.0.0.0 --token auto --cert site.pfx App.dll
```

`wpf-nt serve` (the runner, [RUNNER.md](RUNNER.md)) serves **both kinds of application**: a compiled Windows WPF build
(`net6.0-windows` ... `net10.0-windows`, started as `wpf-nt run` starts it, on the WPF NT desktop runtime with the Win32
compatibility layer) and an application built on WPF NT. Neither needs a reference, code or a rebuild.

The backend is a port of WinForms-NT's remote backend (its docs/REMOTE.md has the full design): the same wire
protocol, frames, session handling, client keys and broker. It complements the [browser backend](WASM.md), which runs
the application *inside* the page as WebAssembly:

| | Browser backend (WASM) | Remote backend |
|---|---|---|
| Where the application runs | In the browser tab | On the server, one process per session |
| What the client downloads | The runtime and the application (MBs) | The display client (three scripts, about 100 KB) |
| `ShowDialog`, `MessageBox.Show` | Need JSPI, or the asynchronous forms | Block as on the desktop |
| Files, databases, native libraries | The browser's sandbox | The server's |
| Compiled Windows builds | No | Yes, through the runner |
| Server cost | Static files | A process (memory, CPU) per session |

## Use it

```bash
WPFNT_PLATFORM=remote dotnet App.dll                    # one user, without serve: the application serves http://127.0.0.1:8090/
WPFNT_PLATFORM=remote WPFNT_REMOTE=127.0.0.1:9000 dotnet App.dll
```

The backend is `WpfNt.Platform.Remote` (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Remote`). Every desktop
application built in this repository gets it next to it (`eng/WPF-NT/WpfNtApp.targets`, `WpfNtRemoteBackend=false`
leaves it out; in prebuilt mode it is `optional/WpfNt.Platform.Remote.dll`), and the desktop runtime carries it in its
framework (`eng/WPF-NT/make-desktop-runtime.sh`). It is never chosen by default: only `WPFNT_PLATFORM=remote` (any
case; serve sets it), the AppContext switch `WpfNt.Platform`, or `PlatformServices.Use(new RemotePlatform())`.

| Variable | Meaning |
|---|---|
| `WPFNT_PLATFORM=remote` | The remote backend (serve sets it) |
| `WPFNT_REMOTE` | Where browsers come from: `127.0.0.1:8090` (the default; `http://host:port` or a port also work), or `unix:/path.sock` (set by serve) |
| `WPFNT_REMOTE_TOKEN` | Without serve: the page needs `?token=`. Required for an address other than loopback |
| `WPFNT_REMOTE_KEEP` | Minutes the application waits for its browser after a lost connection (default 10; then it shuts down; serve's `--keep`) |
| `WPFNT_REMOTE_LEAVE` | Seconds the application waits after its page was closed or reloaded (default 10; serve's `--leave`) |
| `WPFNT_REMOTE_WAIT` | Minutes to wait for the first browser (default: forever; serve sets 2) |
| `WPFNT_REMOTE_MAX_UPLOAD` | Megabytes the page uploads at once (default 40) |
| `WPFNT_REMOTE_CULTURE=server` | The application keeps the server's culture and time zone instead of the browser's |
| `WPFNT_REMOTE_CLIENT_KEY` | `required` (default): the session is bound to a key of its browser and every message of the page is signed; `optional`; `off` |
| `WPFNT_REMOTE_PAGE_MODE=0` | The main window floats on the page like the others, instead of being the page |
| `WPFNT_REMOTE_TOUCH_UI=1` / `0` | Force the touch-first look (mobile scroll bars) instead of what the browser says |
| `WPFNT_REMOTEFILES=Server` | The file dialogs are WPF NT's own, over the server's files, instead of uploads and downloads (`NativeUI.RemoteFiles`, [NATIVE-UI.md](NATIVE-UI.md)) |
| `WPFNT_REMOTE_TRACE=1` | Every page event and frame on the standard error |
| `WPFNT_REMOTE_STATS=1` | A line per wheel event, present and frame on the standard error: times, sizes, operations, managed memory ("Frames", "Measuring") |
| `WPFNT_REMOTE_BROKER` | Set by serve: its process id; the session ends when serve ends, even killed |

`Remote` (`WpfNt.Platform.Remote`; it was `RemoteOptions`) has what only a remote application decides: the same as
properties (`MainWindowIsPage`, `TouchUserInterface` and `IsTouchUserInterface`, `EndPageText`), the hooks on what goes to the
user's computer (`Uploading`, `Downloading`, `OpeningUri`, `WritingClipboard`; a handler refuses by setting `Cancel`)
and what an application may call: `Download(name, bytes)`, `OpenUri(uri)`, `Beep()`. What is about the page is the
browser API, the same for the WebAssembly backend ("The browser API" below).

## The browser API

`WpfNt.Web.Browser` (in `WpfNt.Platform`) is the web page the application is shown in, implemented by the remote and
the WebAssembly backends alike (`IPlatformBrowser`, `IPlatform.Browser`; WinForms-NT's `Browser`):

| Member | What it gives |
|---|---|
| `IsAvailable` | Whether the application is shown in a page (false on the desktop and on phones, where the members below refuse) |
| `Info` (`BrowserInfo`), `UserAgent`, `Url`, `QueryParameters` | The user agent, the page's address and its query, the referrer, the operating system the browser reports, the languages, the time zone, whether it is a phone or a tablet, and its device features (`vibrate`, `share`, `geolocation`), which `Device` reports |
| `Culture`, `TimeZone` | The culture of the browser's first language .NET knows, the browser's time zone (the remote backend: with the browser's hour cycle, as the application's culture) |
| `EvalAsync(script)` | Runs JavaScript in the page's global scope (an indirect `eval`): the value of its last statement as JSON, awaited when it is a promise, or null for `undefined`; a script that throws faults the task with `BrowserScriptException`. Remote: the script goes to the page and its value comes back in a signed `eval` message; a script still running when the page goes faults. The page's Content Security Policy allows `eval` for it (`script-src 'self' 'unsafe-eval'`); inline scripts stay blocked |
| `Storage` (`BrowserStorage`) | The application's part of the page's `localStorage` (keys prefixed with `wpf-nt:<the page's path>:`, so the applications of one site do not share them). Remote: the page sends its entries with its hello (at most 48 KB, within serve's 64 KB for a hello) and the server keeps a copy for the session, so reads are synchronous; writes change the copy and are written in the page (kept for a page that connects again) |
| `Download(name, bytes)` | The browser downloads it (remote: unless `Remote.Downloading` refuses it) |

`WpfNt.Devices.Device` (WinForms-NT's `Device` API, [DEVICE.md](DEVICE.md)) has the features of the device; in a page
they are the page's, written once (`WebDeviceModules`, which `PlatformServices.Device` gives any platform with a page),
so they work alike in both backends and run in the user's browser, never on the server: `Valid` is true; `Launcher`
(http and https links in a new tab; mailto, tel, sms and geo in the user's apps; a file of the application downloaded;
nothing else, so no `javascript:`), `Sharing` (`navigator.share`: title, text, link), `Geolocation`
(`navigator.geolocation.getCurrentPosition`, the browser asks the user; no listening), `Vibration` and `HapticFeedback`
(`navigator.vibrate`), `Preferences` (the application's `localStorage` under `preferences/`, typed values and named
stores: kept by the user's browser, not in a file on the server that every user would share) and `Sms` (an `sms:`
link; `IsComposeSupported` on a phone or a tablet). `Email`, `PhoneDialer` and `Map` open `mailto:`, `tel:` and map web
links in the page too. The rest (`Media`, `SecureStorage`, `LocalNotification`, `Contacts`, `BarcodeScanner` scanning,
`Authentication`, `Permissions`) is not supported in a page and says so (`IsSupported` false, `NotAvailable`, `Unknown`).
tests/remote/browser.js checks every module the page implements against the page itself.

`Remote.IsTouchUserInterface` tells whether the page behaves as a touch-first device now: `TouchUserInterface` when
the application set it, else what the browser says (a coarse pointer that cannot hover), as WinForms-NT's.

## How serve starts a session

serve (`src/Microsoft.DotNet.Wpf/src/WpfNt.Runner/Serve`) serves the page and its scripts, accepts the WebSocket,
checks the token and the origin, starts one application process per session with `WPFNT_PLATFORM=remote` and the
session's Unix socket (`WPFNT_REMOTE=unix:...`, in a directory only the user can open), and relays the browser's
messages to it. The application never opens a network port.

- **A compiled Windows build** (no `WpfNt.Platform.dll` next to it): `wpf-nt run -- App.dll` on the desktop runtime
  (`--runtime`, `WPFNT_RUNTIME`, or the runner's own), whose framework has `WpfNt.Platform.Remote.dll`.
- **An application built on WPF NT**: its own process (its apphost, or `dotnet App.dll`) with its own WPF NT, as
  `wpf-nt run` starts it. The backend is the application's own when it has it; without it, the runner's copy (the
  desktop runtime's, or `remote/` next to the runner: `-p:WpfNtRemoteBackendDll=` when the runner is built) is loaded
  as a startup hook (`DOTNET_STARTUP_HOOKS`), which answers WPF NT's request for `WpfNt.Platform.Remote` by name.

serve refuses an application it could not give the backend, and a session whose application does not start the
backend within a minute ends with a message in serve's log.

**No process until a page's hello.** A WebSocket that names no running session must send its first message, the
page's hello, within 10 seconds, as text of at most 64 KB, and the hello must pass the check the application makes
(`RemoteClientKeys.CheckHello` with the policy of `WPFNT_REMOTE_CLIENT_KEY`: by default its public key and its
signature). Only then does serve start the application, and the hello it read is the application's first message
from the relay, exactly as the page sent it (serve's check binds nothing; the application binds the key). A
connection that never says hello (a script, a scanner) or sends something else closes with 1008 "No hello."; a hello
the application would refuse closes with its 4401 and text ("This application needs a secure connection (HTTPS)."
for a page without a key). Neither starts a process or holds a place in `--max-sessions`. A page that comes back to
a running session (its routing id) goes to the application as before, which checks its hello itself.

**Limits.** `--max-sessions` sessions of each application at once (default 20; a browser over the limit is told the
server is busy and tries again). A connection has 15 seconds for its TLS handshake and its request line and headers.
serve takes at most as many connections at once as its file handles allow: RLIMIT_NOFILE (on Linux the "Max open
files" of `/proc/self/limits`, unlimited counting as 65536; 16384 on Windows; else 1024) less 64 for the runtime and
less 8 for each possible session (the sum of `--max-sessions`), between 16 and 4096; the system queues the next ones
until one ends. Running out of handles would make the runtime's socket layer fail where serve cannot catch it.
`RemoteServeLimits` (`Transport/`, compiled into the runner) has these numbers.

**serve does not end on an error.** A connection that fails (garbage, a request cut short, a WebSocket that breaks)
ends that connection: the expected errors silently, anything else with "a connection failed: ..." in the log. A
failed accept (the system out of sockets or file handles) is logged and retried after a pause of 50 ms per failure in
a row, at most 5 seconds. A session whose process cannot be started is refused (4404, "The application could not be
started."); the end of a session (a process killed from outside included), the sweep of abandoned sessions, killing a
session and the cleanup at exit catch what they meet. A log line that cannot be written (a closed terminal, a pipe
whose reader is gone) is dropped. The stop signals (SIGINT, SIGTERM, SIGHUP, SIGQUIT) end the sessions and serve
with exit code 0; a signal after the sessions have ended is the runtime's shutdown (exit code 143 for SIGTERM).
Anything else is logged ("unexpected error") and is a bug: at startup it is exit code 125.

## Components

1. **The backend** (`WpfNt.Platform.Remote`): `RemotePlatform` and `RemoteWindow` started as a copy of the browser
   backend's `BrowserPlatform` and `BrowserWindow` (the page is the main window, floating windows get a title bar the
   page draws, popups are bare canvases, z-order, activation, modal disabling), with `RemoteTouchInput` and
   `RemoteTextInput` (touch, the soft keyboard) from the browser backend too. They call the page through
   `RemoteInterop` (the names of `BrowserInterop`), which goes to `RemoteHost`: it sends each call as a message, keeps
   the page's state for a page that connects again, answers the calls with a result (the screen, the events, the
   wait) and turns the pixels into frames (`RemoteFrames`). `RemoteServer` listens (loopback HTTP, or serve's socket).
   `Transport/` (HTTP, a client's socket, frames, the page's key, the locale) is WinForms-NT's, unchanged but for its
   namespace and the pixel conversion (WPF's premultiplied BGRA; transparent windows get straight alpha).
2. **The broker**, `wpf-nt serve`: a port of `winforms-nt serve` (same options, sessions, relay, limits). It compiles
   the backend's `RemoteHttp.cs`, `RemoteClientKey.cs`, `RemoteSessionEnvironment.cs` and `RemoteServeLimits.cs`
   and embeds the client files, so the runner still builds without WPF NT.
3. **The display client** (`client/`): `wpf-nt.js` (the browser backend's script without its WebAssembly parts: the
   windows, the DOM events as numbers, the IME text field, touch, the soft keyboard, plus drops, uploads, the
   clipboard read and the status line from WinForms-NT's client), `wpf-nt-remote.js` (WinForms-NT's connection: the
   calls, the frames, the queued events, reconnecting, the end page), `remote-scroll.js` (local scrolling) and `remote-key.js` (WinForms-NT's, the key of
   the session and the signatures), with `index.html`.

## The protocol

As WinForms-NT's: text messages are JSON calls of `wpf-nt.js` from the server (`{"c": "setBounds", "a": [...]}`) and,
from the page, `hello` (screen `[width, height, devicePixelRatio, dark, reduced motion, touch]`, locale, key), `input`
(eight numbers per event, the texts they refer to, uploaded files), `ack` and `leave`, every one signed with the
session's key (`{epoch}.{sequence}.{signature}` and a line end before the JSON); binary messages are frames of 64×64
tiles (solid, XOR-ed, raw, indexed, rows copied for a scroll; "Frames" below), at most three unacknowledged. serve adds
`__session`, the routing id that resumes the session after a reload.

What differs: the calls are the browser backend's (`createWindow(id, kind, transparent, decorated, title)`,
`setBounds` in CSS pixels with the canvas in device pixels, `setDecorated`, `setTitle(id, title, page)`,
`setPageIcon`, `setCursor(css)`, `setTextInput(x, y, height)`, `setKeyboard`, `setTouchTarget`...), and so are the
events: the page's points are CSS pixels of the page (the platform finds the window, as the browser backend does), keys
are Windows virtual keys with WPF's modifiers, `RESIZE`, `COLORSCHEME` and `TOUCHUI` carry the page's screen. Added:
`FILESPICKED` (16), `DRAG` (17), `DROP` (18), `CLIPBOARDREAD` (19) and `FLING` (20, a step of the page's fling); touch,
wheel and fling events carry a sequence number in their last slot ("Local scrolling").

## Frames

WPF NT renders a window into its back buffer as on a desktop and calls `RemoteWindow.Present(pixels, dirty)` on the
render thread with the changed rectangles (`RemoteFrames`, `Transport/RemoteFrames.cs`):

1. **Capture (render thread, fast).** The 64×64 tiles that hold the dirty rectangles (all of the frame after a resize)
   are copied out of the back buffer, converted from premultiplied BGRA to straight RGBA, into pooled tile buffers that
   wait for the encoder. A tile drawn again before it is sent is overwritten, so damage not yet sent merges. The render
   thread never waits for encoding or for the network.
2. **Encode (one encoder thread per session).** A waiting tile equal to what the client has is skipped. The rows that
   moved (a scroll) are found first: in each column of tiles with waiting tiles, the distance is voted by the rows
   whose content is unique in both pictures (row hashes against the client's picture), the longest run at that
   distance is checked row by row, and at least 24 rows that moved are sent as a **copy** of rows the client has
   (neighbouring columns that moved alike are one copy). The other tiles are **solid** (one color), **XOR** (the tile
   XOR-ed with the client's) or **raw** (the tile as it is), whichever of XOR and raw has fewer pixels unlike the one
   before them (what deflate pays for: new content XOR-ed with unrelated old content has the details of both). A raw or
   XOR tile with 256 colors or fewer is **indexed**: a palette and a byte per pixel.
3. **Send.** One binary message per window update: the sequence number and the window id (u32), the surface size (u16
   each), then the operations deflated together (raw deflate, `CompressionLevel.Optimal`; the page inflates with
   `DecompressionStream("deflate-raw")`). Each operation is a kind (1 solid, 2 XOR, 3 copy, 4 raw), x, y, width and
   height (u16), then a color (RGBA, solid), the row the rows come from (u16, copy) or the pixels. With the kind's bit
   0x80 (XOR and raw), the pixels are indexed: a count less one (u8), that many RGBA colors, then an index (u8) per
   pixel. At most three frames wait for the page's acknowledgement; damage made meanwhile waits as tiles and is merged,
   so a slow link shows fewer frames instead of falling behind.

**Memory.** Besides the back buffer WPF NT draws into, a window keeps one whole image: the shadow, what the client
has. A tile that is not waiting is what the shadow holds, so the window's current picture is the shadow with the
waiting tiles over it; a page that connects again (a reload, a lost connection) is sent every tile from there. Waiting
tiles are a frame's worth at most, and only until they are sent. At 1280×800, scale 1, the shadow is 4 MB.

**Dragging.** The page's points are CSS pixels of the page, not of a window's canvas, and the server converts them with
where the window is on the server; the window a button went down in gets the pointer until the release. A window that
WPF moves under the pointer (`DragMove`) therefore does not jump on a slow link while the page still shows it at its
old place (WinForms-NT's page measures from the canvas and needs the position at the press for that). The title bar
the page draws for a floating window moves it in the page itself and tells the server the new place.

**Measuring.** `WPFNT_REMOTE_STATS=1` writes a line per wheel event, present and frame to the standard error
(`WPFNT-STATS t=<ms> ...`): how long the wheel took to handle; the tiles presented and how long the copy took; each
frame's operations by kind (and how many indexed), its size before and after deflate, the encode and deflate times,
the frames in flight and the managed memory (heap, allocated so far, committed at the last GC, collections). serve
passes it on to the sessions.

Measured through `wpf-nt serve` in Chromium (1280×800, scale 1; 20 wheel notches 75 ms apart over the grid; a notch
scrolls 3 rows, about 160 pixels): the Northwind dashboard's first page is about 120 KB of frames and 75 KB of scripts,
Relay CRM's (with its sign-in dialog) 56 KB; 20 notches over the Northwind orders grid are 1.6–1.7 MB, over the
Relay CRM contacts 1.8–2.1 MB, almost all of it the rows that came in (every notch is a copy of the rows that moved,
one per run of alike columns, then about 50 raw and 50 XOR tiles, most of them indexed; encode 15–50 ms, deflate
3–20 ms). At 1 Mbit/s (Chrome's network emulation, 40 ms latency) the frames merge: about 0.42 and 0.52 MB, the last
frame 3.3–3.5 and 4.5–4.9 s after the last notch. Indexed tiles made the first pages 7–12% smaller; on these grids' scrolls they save
0–3% (WPF's text and the grids' avatars and badges deflate about as well as RGBA), and 4–5% at 1 Mbit/s.
Compared in WinForms-NT and not worth it there either: PNG-style row filters before deflate, leaving the alpha out,
the highest deflate level, WebP.

### Local scrolling

The wheel or a finger over a scroll viewer moves it in the page at once, before the server answers: every scroll used
to wait a round trip for the server's pixels. The page scrolls the pixels it already has; the server's frames then bring
the rows that came in. WinForms-NT's design (its docs/REMOTE.md, "Local scrolling"), on WPF NT's own types.

`remote-scroll.js` and `RemoteFrames.Regions.cs` (the wire format) are the same in WinForms-NT, WPF NT and MAUI NT: change
them in all three. What differs (when a press becomes a pan, the release velocity, the curve of a fling) is in the rules
each remote client gives the script, so each stack flings as it does on the desktop.

- **The regions.** With its pixels, a frame carries the window's scroll regions when they or the input applied changed
  (operation 5, `RemoteFrames.ScrollRegion`, collected by `RemoteScrollRegions`): every visible `ScrollViewer` whose
  `ScrollContentPresenter` or text (`TextBox`, `RichTextBox`) scrolls by pixels or whose `VirtualizingStackPanel` scrolls by
  pixels or by items (`ListBox`, `ListView`, `DataGrid`; by items the position counts them, and the heights of the items
  around the first one go with it; in a list with groups or a tree, the rows are the headers and the items as they are
  shown) and has something to scroll, with its viewport, its offsets and their largest values (device pixels), the axes a finger pans
  it on (`ScrollChaining.GetTouchAxes`), whether a pan at its end goes on to the region around it (the scroll chaining
  properties), what a wheel event scrolls (WPF scrolls 48 logical units per event, whatever its delta), its fling's
  deceleration (`PanningDeceleration`), and the parts of it where something else takes the wheel or the finger: a
  list the page cannot follow, a control that scrolls itself without saying how (`IScrollChainElement` alone) or handles
  the wheel itself, scroll bars, thumbs and sliders. The page predicts nothing there.
- **Controls that scroll themselves** say what moves (`IScrollAreaElement.GetScrollAreas`: the viewport, the offsets, the
  wheel's step, headers that move on one axis, the thumbs drawn over the content, the bars the mouse drags): the timelines and lists over
  `WorkflowControl`, `SchedulerView`, `GanttView`, `OrgChart`, `HeatmapCalendar`, and `KanbanBoard` with a region for the
  board and one for each lane. A `MapView` pans and zooms on the server.
- **A dragged scroll bar.** A region says where the thumbs of its scroll bars are and where they run (a viewer's bars beside
  the content, and the bars of the controls that scroll themselves): the page moves the thumb with the mouse and the
  content with it, at the same share of the track. The arrows and the track wait for the server.
- **The keys.** The viewer with the keyboard says how many presses of an arrow key only move the selection of its `ListBox`,
  `ListView` or `DataGrid` before it scrolls, and what an arrow and a page key then scroll (`RemoteFrames.ScrollKeys`): the
  page counts the presses the server has not answered yet. The selection itself is drawn by the server. With the focus on
  an element in a plain viewer the arrows may move the focus instead, so there the page predicts only PageUp, PageDown and
  Home and End with Control. Sideways keys, trees, groups and text boxes wait for the server.
- **Numbered mouse and key input.** A `SEQ` event (25) after a dragged mouse move or a scroll key numbers it.
- **The focused text box on a phone or tablet** lies under the browser's own text field, which scrolls by itself, at
  once: the page moves the box's pixels to the field's position (`onTextScroll`) and sends it (`TEXTSCROLL`, numbered);
  the server's position goes to the field only after it rested for a second (`MIRROR_REST_MS`), so a late answer never
  pulls it back.
  A finger elsewhere may take the focus from the box, which the page learns a round trip later: until then (at most a
  second) the field lets taps through (`suspendMirror`), so a quick tap back on the box reaches the server and the keyboard
  stays open.
- **Regions with their pixels.** WPF NT renders on its own thread, so the scroll viewers' offsets on the UI thread can be
  ahead of the pixels being presented. The UI thread captures the regions and the input applied each time it commits a
  frame's changes to the composition (`CompositionFrames.Committing`, called by the channel's commit), the capture
  travels with the batch, and `RemoteWindow.Present` reads it back for the pixels that batch made
  (`CompositionFrames.Presenting`). The tiles of one present and its regions are encoded together (the window's frame
  lock is held across its dirty rectangles).
- **Under the wheel.** A wheel event goes to the server as before. The page also picks the region the server will
  scroll: the one the last wheel events scrolled while the wheel keeps turning (WPF NT's wheel transaction, 400 ms),
  else the innermost one at the point that can still scroll that way (scroll chaining), and moves its target by the
  wheel step; the position shown follows the target (most of the way each animation frame, a step in about 100 ms).
  The window's pixels stay what the server sent: the region is drawn on the canvas from them, moved by the distance
  between the position shown and the frame's position.
- **The strip that came in.** What the server has not sent yet has the region's background color at first (the most
  common color in it), so nothing flickers on a fast link; when its rows are later than 150 ms (`LATE_MS`) it shimmers, a
  light that crosses the region, until they come (a plain tint with reduced motion). RDP shows the old pixels twice there.
- **What stays in place.** Headers and frozen columns are parts of the region that move on one axis or not at all; scroll
  indicators drawn over the content are drawn again where they are.
- **Under a finger** the page applies the server's rules (`RemoteTouchInput`, `TouchPress`, `ScrollChain`): a press
  becomes a pan after 8 CSS pixels unless the finger was held still 450 ms, the first movement's direction locks the
  pan to an axis (within about 26 degrees), each axis latches to the innermost region at the point where the finger
  went down that can scroll that way and stays with it to its end, and the content moves by whole device pixels with the
  rest kept; the position shown is the finger's, at once.
- **The fling.** After the lift the page runs the fling (the release velocity of `TouchPress`, the curve of
  `TouchFling` with the latched region's deceleration) and sends each animation frame's step as a numbered `FLING`
  event (20: the finger's pointer id, dx, dy in CSS pixels, its sequence number). At the lift the server only records
  what the finger panned (the window and the `TouchScrollTarget`, latched, rails included) and applies each step to it as
  it applied the moves; it runs no fling clock of its own. One curve, so the frames that come back show what the page
  predicted, however late they come (with a curve on each side, on different clocks, the content jumps back during a
  fling on a slow link). A step that is not taken ends the fling (the content bounces, `TouchOverscroll`), and so does
  a new touch. Content pulled past its end springs back on the server, and the page does not fling.
- **Where the page cannot tell.** The page's check answers three ways: taken, at the end, or unknown (an element there
  scrolls itself, or there is no region). The fling runs unless the answer is "at the end": over a list inside a page
  the page runs it, predicts nothing, and the server's frames show the list moving (with a yes/no answer such a list
  stopped dead at the lift).
- **Reconciliation.** The page's touch, wheel and fling events carry a sequence number (their last slot); the server
  applies them in order and sends, with each window's regions, the last one it applied as of the frame's pixels
  (`RemotePlatform.AppliedInput`). The page keeps each local scroll with the number of the event it predicts and shows
  the frame's position plus the local scrolls the frame does not include yet. So a wrong guess (the server scrolled
  another element, or nothing, or further) lasts one round trip, and the gap shown is never more than the input in
  flight uncovers. A local scroll no frame acknowledges (the server did not repaint) is forgotten after four times the
  measured acknowledgement time (0.5 to 4 s).
- **Lists by items.** A finger scrolls the items of the viewport over its height, a ratio that `ScrollChaining` and the
  page both keep for a whole gesture (as `ScrollViewer`'s own panning does), so they agree when items differ in height. A
  list lays its items out in a frame after the one that applied the scroll: the page keeps what it predicted for up to
  150 ms (`HOLD_MS`) before it goes to the server's position.
- Not predicted: horizontal lists that scroll by items, a `MapView`, touchpad momentum beyond what the wheel events say.

Measured in Chromium with Playwright (`Input.dispatchTouchEvent`), the content offset of the page's canvas recorded
every animation frame by matching rows (Northwind's overview at iPhone 13 and Pixel 7 sizes; a slow drag of 300 CSS
pixels in 1.5 s, a fling of 250 CSS pixels in 100 ms). Before, on the deployed server (Railway): the content was 26 to 233
device pixels behind the finger on average during a slow drag (59 to 641 at most), the fling after the lift was the server's own
estimate (989 device pixels where the finger's speed gives 485). Now, behind a local proxy of 40 and of 100 ms each
way: at most one move behind the finger (10 device pixels), no frame went backwards, and the fling after the lift moved
exactly what the finger's speed gives (327 of 327, 535 of 535). `tests/remote/scroll.js` checks it, and
`tests/remote/lists.js` the lists, grids, text boxes, trees and modern controls.

### The soft keyboard

iPhone Safari opens the on-screen keyboard only for a focus made synchronously while the page handles the user's tap
(pointerup, touchend), and a quick tap (60 to 120 ms) on a far link lifts before the server's answer to its touch
arrives. So the page decides on the tap itself:

- **The text areas.** Each window tells the page where its elements that take text are, when that changes
  (`setTextAreas(id, rects, modes)`: x, y, width, height in CSS pixels of its canvas, and inputmode and enterkeyhint,
  each). They are those `RemoteTextInput.EditableAt` and `Describe` accept (visible, enabled text boxes that are not
  read-only, password boxes), clipped by the scroll viewers around them, computed on the UI thread when the composition
  commits a frame's changes (as the scroll regions, never on the render thread), and kept for a page that connects
  again. A tap (under 8 CSS pixels of movement, under 450 ms) that lifts on one of the window it went down in focuses
  the page's input for the keyboard there and then. The server's answer to the touch (`setTouchTarget`) still decides
  when it comes in time; a keyboard opened for a tap no element took the focus for closes again after a second.
- **The touch ups.** The server's keyboard calls carry the touch ups (lifts and cancels) it has applied
  (`setKeyboard(..., touchUps)`, `RemoteTouchInput.TouchUps`); the page counts those it sent. A close decided before
  the server saw the tap that opened the keyboard (the focus leaving what had it) does not close it: it did, and the
  reopening that followed, outside the tap, was refused.
- **touchend too.** A keyboard the tap asked for in pointerup is asked for again (blur, focus) in the same tap's
  touchend: Safari does not honor pointerup in every version.
- **A focus moved by code** after a touch (a search opened by a button) asks for the keyboard too. Chrome honors a new
  focus while the user's activation lasts; Safari ignores it, but opens the keyboard when the inputmode of the focused
  field changes from `none` to a keyboard. So on iPhone and iPad (`iPhone`, `iPad` or `iPod` in the user agent, or
  `MacIntel` with more than one touch point), when the page's input has the focus, only its inputmode and enterkeyhint
  change: no blur, no focus. There is no `navigator.userActivation` gate.
- **The tap's focus.** That works only once the input got its focus inside a tap; it has it by code from the page's
  start, so the first keyboard after the load (the search button as the first action) did not open until a text box
  had been tapped. The touchend of the first tap, and of the first after the input lost its focus (a `blur` listener
  clears the flag), blurs and focuses it, inputmode as it is (`none`: no keyboard).
- **Closing.** On iPhone inputmode `none` does not close the keyboard (it stayed open with nothing edited): it closes
  by a blur, and the input takes the focus back at once for a hardware keyboard; the next tap gives it the tap's focus
  again.
- **A resize keeps the picture.** The keyboard's suggestions change the visible part of the page as one types, so a
  popup that follows it (the search palette) resizes again and again. A resized canvas is cleared: `setBounds` copies
  it to a temporary canvas and draws it back at its top left, so the old picture stays until the server's frame at the
  new size comes. The page's copy of the window's pixels (what frames are applied to) starts blank at the new size: the
  server sends the window again as differences from its cleared copy (kept old pixels drew garbage: WinForms-NT
  01cd69c).

Measured in Chromium with Playwright (iPhone 13 emulation, Northwind's orders, behind a proxy of 150 ms each way; a
60 ms tap with `Input.dispatchTouchEvent`, every focus of the page's input logged). Before: the input was focused once,
from the WebSocket's message handler 418 to 425 ms after the touch started (Safari refuses that), and a tap on the
search box right after a tap on a button closed the keyboard (421 ms) and reopened it outside the tap (566 ms). Now:
once, inputmode `text`, from the pointerup handler 65 to 97 ms after the touch started (and again in its touchend), and
no close. The search button as the first action after the load: before, nothing in its touchend, then from the
message handler 600 ms after the touch an inputmode `text`, a blur and a focus (Safari: no keyboard); now a blur and a
focus with inputmode `none` in its touchend (83 ms), then only the inputmode, `text`, when the palette's box takes the
focus. Typing in the palette while the viewport's height changed (11 resizes of the palette and the main window):
before, each canvas was blank at its first frame after the new size; now each keeps its picture, and the main window
shows the application's pixels afterwards. `tests/remote/keyboard.js` checks it all (logging every focus, blur and
inputmode change of the input with its stack); a real iPhone is the final check.

## Features

| Feature | Remote backend |
|---|---|
| Windows | The main window is the page (it fills the viewport, only code closes it); other windows float with a page-drawn title bar, kept inside the page and no larger than it ("Dialogs and other windows"); popups (menus, combo boxes, tooltips) are canvases above them, transparent ones with alpha |
| Modal dialogs | `ShowDialog`, `MessageBox.Show` block as on a desktop |
| Mouse, wheel, keyboard, IME | As the browser backend's page: captured by the page, interpreted on the server |
| Touch, soft keyboard | As the browser backend's: WPF touch and manipulations, pans of scroll viewers with a fling (scrolled in the page at once, the fling run by the page: "Local scrolling"), overscroll (a rubber band at the ends, [WASM.md](WASM.md#how-it-works-now)), long press menus |
| Clipboard | Text: copy writes the browser's clipboard; Ctrl+V and Shift+Insert paste the browser's; a paste without the key reads it once the page lost the focus (the browser asks for permission) |
| File dialogs | Open: the browser's file picker, the files uploaded into a folder of the session; Save: the written file is downloaded; folders: WPF NT's own dialog |
| Drag and drop from the user's computer | Files and text onto the element under the pointer (DragEnter, DragOver, DragLeave, Drop), uploaded at the drop |
| Locale | The browser's first language .NET knows (with its hour cycle) and its time zone (`TZ`, Linux and macOS) |
| Dark mode, reduced motion | From the page, followed |
| Reconnect, leave | A reload or a lost connection returns to the running instance; closing the tab ends it |
| Web views, media sound, notify icons, accessibility | Not yet: `WebView2` uses the server's engine, media is decoded on the server without sound |
| System sounds | WPF's beeps, `MessageBeep` and `System.Media.SystemSounds` ([FEATURES.md](FEATURES.md#audio-and-video)): a short tone per sound in the page, as in the browser backend's (wpf-nt.js `playSystemSound`), silent before the user's first interaction with the page; `Remote.Beep()` plays the default one |
| Links (`Process.Start` of a URL) | Not yet routed to the page; `Remote.OpenUri` and `Device.Launcher` open one |
| The page | `Browser` (information, scripts, storage, downloads) and `Device` ("The browser API", [DEVICE.md](DEVICE.md)) |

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

## Security

As WinForms-NT's: the token and TLS belong to serve (`--token`, `--cert`, or a reverse proxy; another address than
loopback needs a token or `--insecure`), sessions are bound to an ECDSA key of the browser and every message is signed
(a page off loopback needs HTTPS), one process per session, the application opens no listener, only http, https,
mailto, tel, sms and geo links open on the client, uploads are limited, and the page is served with a Content Security
Policy that allows its own scripts only, and `eval` for `Browser.EvalAsync` (the application can run script in its own
page; inline scripts and other sites' scripts stay blocked).

## Hosting

`deploy/Dockerfile` builds an image with the runner, the Northwind dashboard at `/northwind/` and Relay CRM at
`/relaycrm/` (or the applications of the `APPS` build argument), for Railway or any Docker host:
[deploy/README.md](../deploy/README.md). The image creates the `app` user's `~/.local/share` and `~/.config`: .NET
gives an empty path for a special folder that does not exist.

**Memory per session.** Each session is a process. serve starts it with a first-generation GC budget of 4 MB
(`DOTNET_GCgen0size=0x400000`, unless serve's environment sets `DOTNET_GCgen0size` or `COMPlus_GCgen0size`;
`RemoteSessionEnvironment`): by default the GC lets tens of MB of garbage pile up before it collects (its budget is
sized from the CPU cache, not from the number of processes). Private memory of the session process
(`/proc/<pid>/smaps_rollup`, `Private_Clean` + `Private_Dirty`; not the RSS of serve), measured as under "Frames":

| | Loaded | 40 notches scrolled | and 40 more at 1 Mbit/s |
|---|---|---|---|
| Northwind, default budget | 140 MB | 246 MB | 304 MB |
| Northwind, 4 MB | 111 MB | 196 MB | 214 MB |
| Relay CRM, default budget | 127 MB | 276 MB | 335 MB |
| Relay CRM, 4 MB | 121 MB | 227 MB | 244 MB |

No slower: the scrolls settle as soon (at 1 Mbit/s a little sooner, with the indexed tiles). What remains after a
scroll is mostly the application's (the managed heap of the stats lines is about 90 MB then). Measure the session's
own build: an application's own copy of WPF NT and of the backend (next to it) wins over the runner's, so rebuild
the application, not only the runner. WPF NT reads the installed fonts' names from an index (`FontIndexCache`) and
loads a font only when it is used, so a session does not hold every system font.

**The scroll layer of each session.** A viewport that scrolls keeps a pre-painted scroll layer (PERFORMANCE.md
"Scroll layers"): with a finger, one viewport above and below; with the mouse wheel of the page, a quarter of a viewport
(`RemotePlatform` notes the wheel, `ScrollInput.NoteWheel`), since a wheel step uncovers a few lines; a finger on that
viewport widens it. Measured with `wpf-nt serve` and Chromium at 1280x800: the Northwind overview's layer is 4.5 MB
instead of 9.0 MB, Relay CRM's contacts 3.5 MB instead of 6.9 MB, and the wheel's frames are as before (Northwind: 76
of 78 scroll frames copied their strip from the layer either way, the same pixels redrawn, render time median 4.3 ms
and worst 45 ms, before 4.2 and 40 ms on a loaded machine).

## Tests

`tests/WPF-NT/Modern/Core/RemoteBackendTests.cs`: frames applied as the page applies them end equal to what WPF
presented, a small change sends only its tiles, transparent windows get straight alpha; every operation round-trips
(solid, XOR, raw, indexed, a scroll as a copy); at most three frames wait for acknowledgements and what is presented
meanwhile is one frame of the latest pixels; a page that connects again is rebuilt from the shadow and the waiting
tiles; serve's GC budget for sessions (kept when set); a window WPF moves during a press gets the page's points
converted with where it is now, and the page's title bar drag moves it; a session over a WebSocket (the
page's screen and locale from the hello, the page's state given again to a page that reconnects, the text indices of
two batches); a window's round trip (the page's pointer, key and text events reach its client at its own coordinates
and scale, and its frames reach the page); serve's limits (the connection limit from the file handles and
`--max-sessions`, `/proc/self/limits` read, the pause after failed accepts), its hello check (as the application's,
binding nothing; the hello it forwards is accepted and binds the key in the application), a hello over 64 KB, and a
page without a hello closed with 1008. `PlatformSelectionTests`: `remote` is a name, never a default candidate.

`RemoteScrollingTests`: the scroll regions go with the pixels of their present, once, and again when the input applied
changes; the regions of a page with a list and a slider in it (viewport, position, wheel step, deceleration, where the
page predicts nothing, scroll chaining); what the UI thread captured at a commit reaches the present of its pixels; the
sequence numbers of touch, wheel and fling events are the input applied. `RemoteKeyboardTests`: the text areas of a
window (which boxes, their keyboard, clipped by a scrolled viewer, in CSS pixels) and the touch ups counted.
`BrowserApiTests`: no page on the desktop,
the page's info, the remote page's hello, scripts and storage over a WebSocket.

`tests/remote/run.sh [northwind leave keys hello features scroll lists browser compat ilspy keyboard]`: the end-to-end tests of serve in headless Chromium
(Playwright), checked from the server side through each session's MCP: Northwind as the page with the application's
pixels, clicks, a reload to the same instance and the end (`e2e.js`); closing the tab ends the session, a reload does
not (`leave.js`); the key of the session, another browser and a replay refused, an insecure page (`keys.js`); the
hello rule and serve going on after garbage and a killed session (`hello.js`); several applications on one port and
typing in Relay CRM (`features.js`); local scrolling behind a link of 100 ms each way in iPhone and Pixel emulation, on
`tests/remote/apps/RemoteProbe` (a slow drag, a fling on the page and on a list inside it, a wheel notch: `scroll.js`); on
`tests/remote/apps/ScrollProbe` a page, lists by items and by pixels, a list with columns, a grid, text boxes, trees and
the modern controls that scroll themselves (`lists.js`);
the browser API in a session, compared with the page's own answers (26 checks: `browser.js`);
an unmodified Windows build (`tests/remote/apps/WindowsBuild`, net10.0-windows)
on the desktop runtime (`compat.js`; the runtime is made when `artifacts/desktop-runtime` has none); ILSpy's official
Windows release as `deploy/Dockerfile` serves it, on a desktop runtime with the Windows Forms add-on: its assembly
list, the tree, its search, decompiled C# and File > Open (`ilspy.js`; skipped without the unzipped release in
`artifacts/ilspy` or `ILSPY_DIR`, or without the add-on); the soft keyboard on a quick tap behind a link of 150 ms each way in
iPhone emulation, opened in the lift's handler before the server's answer, and not closed by a close decided before
the tap (`keyboard.js`).
