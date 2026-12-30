# MCP: driving running applications from an AI agent

**Status: implemented on Linux (headless and X11), verified by tests; see [Status](#status) for what is not yet verified.**

WPF NT applications can expose themselves to an AI agent through the Model Context Protocol (MCP). The agent sees one
MCP server, `wpf-nt`, and through it discovers, launches, inspects and drives every WPF NT application of the user, on
every backend, headless included. The same operations are available from a command line, and a small script language
drives any WPF NT application unattended.

- **In the application:** `Application.EnableMcp(string? name = null)`, or the environment variable `WPF_NT_MCP=1`
  (or `=<name>`). Off otherwise.
- **For the agent:** the `wpf-nt` tool (the [runner](RUNNER.md), `src/Microsoft.DotNet.Wpf/src/WpfNt.Runner`),
  registered once with the agent as a stdio MCP server: `claude mcp add wpf-nt -- wpf-nt mcp`. It finds the
  applications, pings them and forwards the requests.
- **From a shell or CI:** `wpf-nt mcp <command> ...`, the same operations.
- **Scripts:** every WPF NT application accepts `--script <file>`, `--do "<command>"`, `--shot <png>`, `--out <dir>`,
  `--stay` and `--timeout <s>` on its own command line ([Scripts](#scripts)).

The design is WinForms-NT's ([iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT), branch `mcp`,
`docs/MCP.md`): the same registry, wire format, tool catalog (names and arguments), CLI and script language, so one
agent drives both frameworks the same way. The code is ported from there and mapped onto WPF NT's own infrastructure.

Goals: simple, cross-platform, open source (MIT), secure. No development server, no compilation, no code generation,
no IDE, no new packages. It reuses what the framework already has.

## Contents

- [What it builds on](#what-it-builds-on)
- [Components](#components)
- [Transport and discovery](#transport-and-discovery)
- [The wpf-nt command](#the-wpf-nt-command)
- [Tools](#tools)
- [Targets and property paths](#targets-and-property-paths)
- [Attached mode](#attached-mode)
- [Options and hooks](#options-and-hooks)
- [Actions](#actions)
- [Reading data](#reading-data)
- [The automation API](#the-automation-api)
- [The modern controls](#the-modern-controls)
- [Modal dialogs](#modal-dialogs)
- [Scripts](#scripts)
- [Design points](#design-points)
- [Security](#security)
- [Browser, Android, iOS](#browser-android-ios)
- [Framework changes](#framework-changes)
- [Decisions](#decisions)
- [Status](#status)

## What it builds on

Each piece of WinForms-NT's design, and what it is in WPF NT:

| WinForms-NT | WPF NT | Where |
|---|---|---|
| The platform layer, `NTPlatform.Current` | `PlatformServices.Current` (`IPlatform`): Windows, X11, macOS, SDL, Android, iOS, Browser, Headless | `WpfNt.Platform/PlatformServices.cs` |
| The window manager, `NTWindowManager.Windows` (forms, dialogs, menus, popups, tooltips) | `PlatformPresentationSource`'s list of shown sources (top-level windows and popups, z-order: most recently shown last); `Application.Windows` for the `Window`s | `PresentationCore/WpfNt/Hosting/PlatformPresentationSource.cs` |
| `NTDispatcher.Post` (also runs inside nested modal loops) | `Dispatcher.BeginInvoke`: work posted to the dispatcher runs in every frame it pushes, `ShowDialog`'s nested frame included | `WindowsBase/.../Dispatcher.cs` |
| `Application.NTModalDepth` (nested message loops) | `Dispatcher.WpfNtFrameDepth`: the depth of `PushFrame` (1 inside `Application.Run`, 2 in a `ShowDialog`, a `MessageBox`, a nested `PushFrame`) | new internal accessor |
| `IPlatformWindowSink` (`NTTopLevelWindow`): the path of real input on every backend | `IPlatformWindowClient`, implemented by `PlatformPresentationSource`: `OnPointer`, `OnKey`, `OnTextInput`, `OnComposition`. Every backend delivers its input there | `WpfNt.Platform/Windowing/IWindowingPlatform.cs` |
| `NTSyntheticInput` (modifiers, buttons, pointer position of simulated input) | `InputState`, the platform layer's `GetKeyState`/`GetCursorPos` state that `Keyboard.Modifiers`, `Mouse` button state and `Mouse.GetPosition` read outside Win32, with a simulated overlay | `WpfNt.Platform/Input/InputState.cs` |
| `NTTopLevelWindow.Surface` (the managed bitmap each window paints) | The back buffer each window's composition target renders into and presents (`WindowRenderTargetResource`), copied on request (`PlatformFrameCapture`) after a synchronous render (`PlatformWindowTarget.RenderNow`) | `PresentationCore/WpfNt/Composition/Resources/RenderTargetResources.cs` |
| `IPlatformScreenCapture` (X11, Win32) | The same optional interface on `IPlatform`; X11 implements it (`XGetImage` of the root window) | `WpfNt.Platform/IPlatformScreenCapture.cs` |
| `HeadlessPlatform.Screens`, `WindowScale`, `ResizeSurface` | `HeadlessPlatform.Screens` (now changeable at run time, `SetScreens`), `HeadlessWindowing.Scale` and `HeadlessWindow.ChangeScale` (a DPI change, `WM_DPICHANGED`); `WPFNT_HEADLESS_SCALE` and the new `WPFNT_HEADLESS_SCREEN=WIDTHxHEIGHT` at start | `WpfNt.Platform/Headless` |
| `Application.OnThreadException` observer | `Dispatcher.WpfNtExceptionObserver`: every exception a dispatcher's operation throws, before the application's `DispatcherUnhandledException` handlers run (they still decide) | `WindowsBase/.../Dispatcher.cs` |
| Idle: `NTDispatcher.HasPendingWork`, `NTWindowManager.HasPendingPaint` | A probe at `DispatcherPriority.ApplicationIdle` (it runs only when no input, layout, render or data binding work is queued) and `RenderStatus.IsIdle` (every change rendered and presented), for a quiet period | `WpfNt.Platform/Windowing/RenderStatus.cs` |
| `ScriptRunner` of the runner (`CompatHost.cs`) | None: WPF NT had no script engine. The engine is new, in the framework (`McpScript`, `McpEngine`) | `PresentationFramework/WpfNt/Mcp/Agent` |
| The runner `winforms-nt` | The runner `wpf-nt` (Linux, macOS: unmodified Windows builds on WPF NT; `wpf-nt check`), now with the commands `run` and `mcp` | `WpfNt.Runner` |
| Theme: `Application.SetTheme`, `WINFORMS_NT_THEME` | `Application.ThemeMode` (Fluent's `Light`/`Dark`/`System`, `Android`, `iOS`, `Bootstrap`, `Breeze`, `Neumorphic`, `Native`; [themes](themes/README.md)); `WPFNT_THEME` at start | `PresentationFramework/.../ThemeMode.cs` |
| Controls, properties, text | `FrameworkElement` (`Name`, `AutomationProperties.AutomationId`), the logical tree (`LogicalTreeHelper`) and the visual tree (`VisualTreeHelper`), dependency properties, automation peers (`UIElementAutomationPeer`) and their patterns | WPF |
| PNG pictures (`Bitmap.Save`) | `PngBitmapEncoder` (WPF NT's managed WIC) | `PresentationCore/WpfNt/Imaging` |

## Components

```
src/Microsoft.DotNet.Wpf/src/PresentationFramework/WpfNt/
  Mcp/Agent/         the in-app agent and the script engine: PresentationFramework's own source (it needs internals)
  Mcp/Protocol/      registry entry, framing, tool catalog (names, schemas, CLI aliases), bridge address; also
                     compiled into the wpf-nt tool (WpfNt.Runner links it)
  Automation/        the automation API and the controls' actions and data
src/Microsoft.DotNet.Wpf/src/WpfNt.Runner/
  Mcp/               "wpf-nt mcp": the stdio MCP server, the CLI, the hub, the launcher, the bridge
```

- **Agent.** Inside the application, in PresentationFramework (namespace `MS.Internal.WpfNt.Mcp`). Inactive until
  `EnableMcp` or `WPF_NT_MCP`. Then it opens a pipe, writes a registry entry and serves requests on the UI thread. It
  reaches PresentationCore's and WindowsBase's internals through their existing `InternalsVisibleTo` for
  PresentationFramework.
- **Script engine.** In the same place (`McpScript` on `McpEngine`), used by the `run` tool, by `wpf-nt run --script`
  and by every application's own `--script`.
- **wpf-nt mcp.** Discovery and process management (list, wait, launch, restart, terminate) are its own; every other
  tool is forwarded to the chosen application.
- **Catalog.** A plain table, written once: tool name, description, JSON schema of the arguments, CLI name and
  positional arguments. The MCP `tools/list` and the CLI help are built from it at run time (no code generation).

## Transport and discovery

- **Pipe.** `System.IO.Pipes.NamedPipeServerStream` with `PipeOptions.CurrentUserOnly`. On Windows a named pipe; on Unix
  .NET makes it a Unix domain socket and checks the peer's credentials. Random name: `wpfnt-mcp-<pid>-<random>`.
- **Registry directory.** Per user:
  - Windows: `%LOCALAPPDATA%\WPF-NT\mcp`
  - Linux, FreeBSD, macOS: `$XDG_RUNTIME_DIR/wpf-nt/mcp`, else `~/.local/state/wpf-nt/mcp`
  - `WPF_NT_MCP_DIR` overrides it (tests, isolated sessions).

  Created with mode 0700; a directory others can write is not read.
- **Registry entry.** One JSON file per running application, `<id>.json`, written atomically (a temporary file renamed,
  mode 0600): id, name, pid, process start time (against a reused pid), pipe, a 32-byte random token, protocol version,
  platform, versions, read-only, the command line to start it again, the working directory, the `WPF_NT_*` and
  `WPFNT_*` variables (and `DISPLAY`, `LANG`...), and the launch id it was started with. The application deletes it when
  it ends; `wpf-nt mcp` deletes the entries of processes that are gone.
- **Exit record.** When the application ends it writes `<id>.exit.json`: exit code, exceptions, the last lines of its
  output; also when it dies of an unhandled exception, and on SIGTERM, SIGINT and SIGQUIT (exit code 128 + the signal:
  143, 130, 131), which skip `ProcessExit` (`PosixSignalRegistration`). `exceptions` and `logs` still answer from it.
- **Protocol.** JSON-RPC 2.0, one message per line (UTF-8). A connection starts with `hello` (the token, the protocol
  version, the client's name: `wpf-nt <version>`; over the bridge `bridge`). Then `call` (a tool name and its arguments, the shape of an MCP tool call), `ping` and `exit`. Images are
  base64 PNG; `wpf-nt mcp` turns them into MCP image content. Requests are served concurrently.
- **Any startup order.** Nothing keeps a connection: each call reads the directory (cheap). Applications and `wpf-nt mcp`
  start, end and restart in any order.
- **Several instances.** One pipe and one entry each, shown as `name`, `name#2`... in start order. Tools take an optional
  `app`: a name, `name#2`, a pid or an id. Without it: the only application running, else the last one used.
- **A busy UI thread.** The pipe thread answers `ping` itself, so a hung application answers "busy" instead of timing out.

## The wpf-nt command

The MCP lives in the existing runner, `wpf-nt`: one tool to install, and it already knows how to start applications.
Its first argument is a command:

```
wpf-nt run [options] <App.dll | App.exe | folder> [arguments]   # start an application
wpf-nt mcp                                                      # the stdio MCP server, registered once with the agent
wpf-nt mcp <command> [--app <app>] ...                          # the same tools from a shell or CI
wpf-nt mcp --app <pid|id|name>                                  # the server attached to one application
wpf-nt mcp bridge [--port <n>]                                  # the loopback bridge (browser, mobile)
wpf-nt check <app>, wpf-nt --info, --version, --help            # as before
```

- `run` takes the runner's options (`--backend`, `--trace`, `--addon`...) and adds `--mcp[=<name>]` (sets
  `WPF_NT_MCP`), `--script`, `--do`, `--shot`, `--out`, `--stay`, `--timeout` (passed to the application, which runs
  them itself).
- The bare form `wpf-nt App.exe` goes away: it fails with exit code 2 and says to use `wpf-nt run App.exe`.
- `apps_launch` uses the same code as `run`, in a child process.

### Two kinds of application

| | A compiled Windows build (`net*-windows`) | A WPF NT application (`net10.0`, the IceTeaGroup.WPF-NT SDK) |
|---|---|---|
| Recognised by | `Microsoft.WindowsDesktop.App` in its runtimeconfig, no `WpfNt.Platform.dll` next to it | `WpfNt.Platform.dll` next to the application (it carries WPF NT) |
| Started | through the private .NET root with WPF NT's desktop runtime (Linux, macOS), as today | as its own process (its apphost, or `dotnet App.dll`), with **its own** WPF NT; on every operating system |
| Options | variables: `WPFNT_PLATFORM`, `WPF_NT_MCP`, `WPFNT_HEADLESS_SCALE`... | the same variables |

## Tools

Every tool is also a CLI command (`wpf-nt mcp screenshot --app Northwind -o shot.png`). Names and arguments are
WinForms-NT's (`PresentationFramework/WpfNt/Mcp/Protocol/McpCatalog.cs`); where WPF differs, the description says so.

| Tool | What it does |
|---|---|
| `apps_list` | Discovers and pings the applications: state, backend, windows, uptime; applications that ended recently |
| `apps_wait` | Waits until an application with a name registers itself (started by someone else) |
| `apps_launch` | Starts an application with MCP enabled and returns it once its UI is ready. Options: `platform` (headless too), `scale`, `screen` (headless), `theme`, `culture`, `env`, `cwd`, `name`, `wait` |
| `apps_restart` | Ends the application and starts it again with the command line, directory and variables of its registry entry |
| `apps_terminate` | Asks for `Application.Shutdown`, waits, then ends the process; `force` ends it at once |
| `app_info` | Backend, screens, scale, theme, culture, windows, focus, idle |
| `windows_list` | Top-level windows and popups: id, kind (`window`, `dialog`, `menu`, `popup`, `tooltip`, `dropdown`), title, bounds, scale, owner, modal, active, z-order |
| `tree` | The logical tree of a window or element; the visual tree with `visual`; depth and properties to include. Stable ids per process (`#c42`) |
| `audit` | Accessibility issues (missing names, low contrast, small targets, keyboard reachability, images without text) in a window or below `target`; `rules` narrows them, `min_contrast` changes the AA threshold |
| `find` | Elements by selector ([Targets](#targets-and-property-paths)) |
| `props_list`, `props_get`, `props_set` | Property paths (`Items.0.Content`, `SelectedItem.Name`, `(Grid.Row)`); dependency properties included; values through `TypeConverter` with the invariant culture (`"Red"`, `"10,20"`), or JSON |
| `actions` | What `invoke` can do with an element: the application's published actions, the control's own, the input every element takes; each with its arguments (a JSON schema) and where it comes from ([Actions](#actions)) |
| `invoke` | An action by name, with `arguments` (an object) or `value`: the application's ([`[AutomationAction]`](#the-automation-api), its `IAutomationActions`), the control's (`select`, `select_cell`, `sort`, `edit_cell`, `click_item`...), the input (`click`, `double_click`, `right_click`, `focus`, `scroll_into_view`, `menu` (`File > Open`), `close`, `command`; the automation patterns `invoke`, `toggle`, `select_item`, `set_value`, `default_action`), else a public method of the element (not with `PublishedActionsOnly`) |
| `data` | The content of a data control or what the application published, a page at a time: columns, rows as shown, optionally the underlying values, details (current cell, selection, sort), `count`, `offset`, `returned`, `more`, `sources` ([Reading data](#reading-data)) |
| `mouse` | `move`, `down`, `up`, `click`, `double_click`, `wheel`, `drag` (with points on the way; a drag-and-drop that it starts, `DragDrop.DoDragDrop`, gets them and the release, and is over when the call answers); target, coordinates, button, modifiers |
| `keyboard` | Strokes with modifiers (`Control+S`, by the names of `System.Windows.Input.Key`), key down and up, text |
| `screenshot` | All windows, one window or one element (cropped). Source `surface` (default, every backend) or `screen` (where the backend reads the screen back: X11). Optional maximum size |
| `display` | Headless: virtual screens (bounds, scale, primary), the windows' scale (a DPI change) and the screen size, at run time. Every backend: `theme` and `color_mode` (`Application.ThemeMode`) |
| `exceptions` | Exceptions of dispatchers (before the application's handlers), unhandled, unobserved tasks; with their stacks. Also after the process died |
| `logs` | The recent console and trace output |
| `wait` | `ready` (a window shown and idle), `idle`, `window` / `no_window` (by name, class or title; `form` / `no_form` are accepted as WinForms-NT's names), `property`, `exit` |
| `run` | A list of `{tool, args}` or a [script](#scripts); waits for idle between steps; one result per step; optional `stop_on_error` |

Every result also carries `new_exceptions` when the application recorded exceptions during the call. The results of
`invoke`, `mouse`, `keyboard` and `props_set` say what the action changed on screen once the UI is idle again (at most
1 s): `opened` and `closed` windows (dialogs, message boxes, menus, described as in [Modal dialogs](#modal-dialogs)),
`added` and `removed` elements directly on a window that was open before and after (a notification or an overlay on its
adorner layer, a child of its root panel), each with its id, its text and its window (`parent`).

## Targets and property paths

A target is looked for in the shown windows and popups, the most recently shown first (a dialog before the window
behind it, an open menu first):

1. `#c12`: an id from `tree`, `find` or `windows_list`;
2. a window by its `Name`, its class name or its title;
3. a path `MainWindow/settings/nameBox`: a window (or element), then a descendant by name or text at each step;
4. `type:ClassName`: the first element of that class or a class derived from it (`type:TreeView`); also as a step of
   a path (`MainWindow/type:DataGrid`, `settingsPage/type:CheckBox`);
5. an element by its `Name` (`x:Name`) or `AutomationProperties.AutomationId` (not case-sensitive); what is shown
   (visible, in visible parents, in a shown window) before what is hidden, so an element of the same name on a page that
   is not selected does not win over the one on screen (also for `type:` and texts);
6. otherwise by its text, without the `_` of an access key and without a trailing `.`, `:` or space: the `Content`
   or `Header` when it is text, `Text` (`TextBlock`, `TextBox`), a `Window`'s `Title`.

`find` returns the first match; with `all`, every match (`find mainWindow/type:TabItem --all`).

Descendants are the logical children (content that is not shown, such as the pages of a `TabControl` that are not
selected) and the visual children (templates, generated item containers), each once.

A property path goes through properties and, with a number, into a list or an items control: `Items.0.Content`,
`SelectedItem.Name`, `Columns.2.Header`. A name in parentheses is an attached dependency property:
`(Grid.Row)`, `(AutomationProperties.Name)`. A name that is no CLR property but a dependency property registered for
the element's type is read with `GetValue` and written with `SetValue`. Values are converted from text with the
property type's `TypeConverter` and the invariant culture, from JSON numbers and booleans directly, and compared as
text (`Convert.ToString` with the invariant culture).

## Attached mode

`wpf-nt mcp --app <pid|id|name>` (or `WPF_NT_MCP_APP`) is a server for one application: an assistant that the
application itself starts, with its own pid.

- Every tool acts on that application; the schemas have no `app` argument; the `apps_*` tools are not listed (and
  refused); a call that names another application is refused; the instructions name it.
- The first call waits up to 15 s for the application to register (it may start after the assistant), and fails at once
  when the pid is given and that process is gone. An ended application is reported from its exit record; `exceptions`
  and `logs` still answer for it.
- `WPF_NT_MCP_APP` is also the CLI's default application (`wpf-nt mcp info` without `--app`).

## Options and hooks

```csharp
Application.EnableMcp(new McpOptions
{
    Name = "Northwind",
    ReadOnly = false,                 // no props_set, invoke, mouse, keyboard, display or run
    PublishedActionsOnly = false,     // invoke runs no public method but the actions
    BeforeCall = call =>
    {
        if (call.Tool == "props_set" && call.Arguments["path"]?.ToString() == "Phone")
            call.Refuse("private data");
    },
    AfterCall = call => Trace.WriteLine($"MCP #{call.CallId} {call.Client}: {call.Tool} {call.Outcome}"),
});
```

`Application.EnableMcp()`, `EnableMcp(string name)` and `EnableMcp(McpOptions)` (public, in `System.Windows`, with
`McpOptions`, `McpCall` and `McpCallResult`); `WPF_NT_MCP=1|<name>` with no code (no hooks then).

- **Restrictions add up.** `ReadOnly` and `PublishedActionsOnly` add to the switches and variables
  (`WPF_NT_MCP_READONLY`, `System.Windows.Mcp.ReadOnly`, `WPF_NT_MCP_ACTIONS=published`,
  `System.Windows.Mcp.PublishedActionsOnly`): whichever asks for one, it holds; neither side lifts the other's.
- **`McpCall`**: `CallId`, `Tool`, `Arguments` (an editable `JsonObject`: the call runs with what the hook leaves),
  `Client` (from `hello`: `wpf-nt <version>`, or `bridge`; `script` for a script of the application itself), `Time`;
  `Refuse(reason)`; `Handled` with `Result` answers without running the tool.
- **`McpCallResult`**: the same, plus `Outcome` (`ran`, `handled`, `refused`; also refused by read-only), `Duration`,
  and `Result` and `Error`, both replaceable: setting `Error` fails the call, setting `Result` (and clearing `Error`)
  answers a failed one.
- **Every call** goes through the hooks: from the MCP server, the CLI and the bridge; each step of a `run` with steps
  (and the run itself); a `run` with a script as one call; and `exit` (the graceful end of `apps_terminate`).
- **On the UI thread.** No call starts while `BeforeCall` runs, so it may ask the user (a message box), and the agent
  cannot click that question away. Fail closed: a `BeforeCall` that throws refuses the call, an `AfterCall` that throws
  fails it.
- The Northwind sample audits every call in its trace output (the `logs` tool shows it) and refuses changes to private
  data (phone numbers, addresses, contacts, salaries).

## Actions

`actions <target>` lists, and `invoke <target> <action>` runs, in this order:

1. **The application's**: methods marked `[AutomationAction]` on the element's class, and its own implementation of
   `IAutomationActions` (a control of the application that implements it, or derives from a WPF NT control and
   re-implements it). Arguments by name (`arguments: {"product": "Chai", "units": 4}`) or in order (`args`), converted
   as property values are; the schema comes from the parameters (types, defaults, required).
2. **The control's**: WPF NT's data controls implement `IAutomationActions` explicitly (they do not add public members):

   | Control | Actions |
   |---|---|
   | every `ItemsControl` | `click_item` (a real click on the item's container), `scroll_to` |
   | `Selector` (`ListBox`, `ListView`, `ComboBox`, `TabControl`...) | `select` (by index, text or path) |
   | `ListBox`, `ListView` | `select_items` (several), `ensure_visible` |
   | `ComboBox` | `click_item` (opens the drop-down, clicks the item), `expand`, `collapse`, `type` (editable) |
   | `TabControl` | `click_tab` (a real click on the header) |
   | `TreeView` | `select`, `expand`, `collapse`, `click_node` (a real click on the header), `ensure_visible`; nodes by path `0/1` or texts `Documents/Reports` |
   | `DataGrid` | `select` (a row), `select_cell`, `select_rows`, `sort` (real clicks on the column header until the direction asked for), `edit_cell` (begins the edit, types into the cell's editor, Enter commits), `click_cell`, `scroll_to`; with `DataGridFilter`: `filter` (a condition, or values as displayed), `clear_filter`, `search`, `filter_values` (a column's values and their number of rows), `open_filter` (a real click); with `DataGridTotals`: `set_total` (what a column shows in the row of totals) |
   | `TextBox` | `type` (real typing), `select_text` |
   | `PasswordBox` | `type`, `clear` |
   | `ListBox`, `TreeView` (and their items) | `check` (the item's check box, by real clicks) |
   | `ToggleButton` (`CheckBox`, `RadioButton`) | `check`, `uncheck`, `toggle` (real clicks) |
   | `Expander` | `expand`, `collapse` (a real click on the header) |
   | `Slider`, `ScrollBar` (`RangeBase`; data also for `ProgressBar`) | `set_value`, `increase`, `decrease` (`times`, `large`) |
   | `DatePicker` | `select_date`, `type` (real keys, Enter), `expand`, `collapse` |
   | `Calendar` | `select_date`, `select_dates`, `show_month`, `click_day` (a real click on the day) |
   | `RichTextBox` | `type`, `select_all`, `clear` |
   | `ListBoxItem`, `TabItem`, `TreeViewItem` | `select`; a tree item also `expand`, `collapse`, `check` |
   | `MenuItem` | `expand`, `collapse` (its submenu), `check` (a checkable item, real click), `click_item` |
   | WpfNt.Modern | see [The modern controls](#the-modern-controls) |

   Rows and items by index, by the text shown or by a cell's text (`row: "Alfreds"`); columns by index, header or
   bound property. What the user would do is done with real input where it can be (`click_*`, `sort`, `edit_cell`,
   `type`), so the application's handlers run as for the user.
3. **The input** every element takes: `click`, `double_click`, `right_click`, `focus`, `scroll_into_view`,
   `default_action`, `close` (a window), `menu` (a window's menu path), `command` (its `ICommandSource.Command` or a
   routed command), and the generic automation patterns `invoke`, `toggle`, `select_item`, `set_value`. Nothing in the
   agent knows a control's type: `select`, `expand`, `collapse`, `check` and the rest are the controls' own.
4. **Any other public method** of the element, unless `PublishedActionsOnly` is on: the AppContext switch
   `System.Windows.Mcp.PublishedActionsOnly` (MSBuild property `WpfNtMcpPublishedActionsOnly=true`) or the variable
   `WPF_NT_MCP_ACTIONS=published`.

A request a control cannot do (a row out of range, an unknown column) is the tool's error, with the reason; it is not
recorded as an exception of the application. An exception the application's own action throws is (with its stack).

## Reading data

`data <target>` answers with the first of:

1. the application's own `IAutomationData` of the element;
2. its `[AutomationData]` properties (lists: one column per public property of the items);
3. the control's `IAutomationData` (WPF NT's data controls implement it explicitly);
4. the list behind a bound `ItemsSource` (`source: "items_source"`).

When there are several, the answer lists them in `sources` and `source` picks one. The answer:

| Field | |
|---|---|
| `columns` | names, and for a grid: index, header, property, column type, sort direction, read-only |
| `rows` | the values as the user sees them (a grid's displayed texts, formatted by the binding's `StringFormat`); numbers and booleans as they are |
| `values` | with `values: true`: the underlying values (the bound properties) |
| `count`, `offset`, `returned`, `more` | paging (`offset`, `limit`: default 100, at most 1000) |
| details | `kind` (`grid`, `list_view`, `tree`, `tabs`, the class of another items control, `published`, `items_source`, or the application's), the current cell, the selected rows or path, the period of a dashboard... |

What each control gives: `DataGrid` (the visible columns, displayed texts, current cell, selected rows, the filters and the search of `DataGridFilter`, the totals of `DataGridTotals`), `ListView`
with a `GridView` (its columns), `ListBox`/`ComboBox`/any `ItemsControl` (`Text`, `Selected`), `TabControl` (`Text`,
`Name`, `Selected`, `Enabled`), `TreeView` (flat rows: `Path`, `Text`, `Level`, `Children`, `Expanded`, `Checked`,
`Selected`), `Slider`/`ScrollBar`/`ProgressBar` (`Value`, `Minimum`, `Maximum`, `SmallChange`, `LargeChange`),
`DatePicker` (`SelectedDate`, `Text`), `Calendar` (the days of the month shown: `Date`, `Selected`, `Today`,
`Blackout`), `RichTextBox` (its blocks: `Index`, `Kind`, `Text`); WpfNt.Modern's in
[The modern controls](#the-modern-controls). `columns: [...]` reads only some.

## The automation API

Public, in PresentationFramework (namespace `System.Windows.Automation`, in the reference assembly), as WinForms-NT's:

```csharp
[AutomationAction("Creates the purchase order a reorder card suggests.")]
public string Reorder(string product) { ... }

[AutomationData("The reorder suggestions, most urgent first.")]
public IReadOnlyList<ReorderCard> ReorderCards => ...;

public interface IAutomationActions
{
    IReadOnlyList<AutomationActionInfo> GetActions();
    object? Invoke(string action, IReadOnlyDictionary<string, object?> arguments);
}

public interface IAutomationData
{
    AutomationDataPage GetData(int offset, int limit);
    AutomationDataPage GetData(int offset, int limit, AutomationDataOptions options) => GetData(offset, limit);
}
```

`AutomationActionInfo` (name, description, `AutomationActionParameter`s), `AutomationDataOptions` (columns, underlying
values), `AutomationDataPage` (`Columns`, `Rows`, `Count`, `Values`, `Details`). The attributes and interfaces do
nothing by themselves: they describe what an agent may read and do. The Northwind sample publishes its reorder cards and
their command (`ProductsView`) and its headline metrics (`OverviewView` implements `IAutomationData`).

The controls' implementations share internal helpers (`PlatformAutomation`, `AutomationActionTable`) and the real input
(`PlatformAutomationInput`, moved from the agent into the framework); a request they cannot do throws the internal
`AutomationException`, which the tools turn into their error.

## The modern controls

WpfNt.Modern's controls implement the same interfaces, explicitly, each in a `<Control>.Automation.cs` next to it
(`Stepper.AutomationActions.cs`, since `Stepper.Automation.cs` is its UI Automation peer). WpfNt.Modern sees
PresentationFramework's internals, so they share `PlatformAutomation` and `AutomationActionTable`. Most of them draw their
items: a `click_*` action finds the item's rectangle with the control's own layout and hit-test code, scrolls it into
view (the control's scroll bars, a map's pan and zoom, a virtual list's window), and clicks its centre with real input
(`PlatformAutomation.ClickAt`), so the control's events fire as for the user. A move or a step the application's rules
refuse (a WIP limit, a cancelling `CardMoving` or `Validating` handler) answers `moved: false` with the reason; a request
that cannot be done (an unknown item, a disabled part) is an `AutomationException`.

| Control | Actions | Data (`kind`) |
|---|---|---|
| `ActionCard` | `click`, `click_action`, `select` | its buttons (`card`) |
| `ActionCardList` | `click_item`, `click_action`, `scroll_to` | every record: Title, Description, Meta, Badge (`cards`) |
| `KanbanBoard` | `click_card`, `move_card` (what a drop does), `show_more`, `scroll_to` | Column, Position, Title, Tag, Meta, Avatar, Progress, Shown; lanes (`kanban`) |
| `ActivityTimeline` | `click_item`, `load_more`, `scroll_to` | Time, Title, Description, Group, Tone, Tag (`timeline`) |
| `ApprovalTrail` | `click_step`, `click_comment`, `approve`, `reject` | Text, SubText, State, Date, Comment, Pending (`approval_trail`) |
| `Stepper` | `next`, `previous`, `go_to`, `click_step` | Text, Description, State, Optional, Active, Clickable (`steps`) |
| `OrgChart` | `select`, `click_node`, `expand`, `collapse`, `ensure_visible`, `move_node` | flat tree: Path, Text, SubText, Id, Level, Children, Expanded, Shown, Selected (`org_chart`) |
| `Avatar`, `ChipLabel`, `EmptyState` | `click`; `close`, `select`; `click_action`, `click_secondary_action` | (their texts are their automation names) |
| `AvatarGroup` | `click_item`, `click_overflow` | Text, Label, SubLabel, Presence, Shown (`avatars`) |
| `SegmentedButton`, `ChipGroup` | `select`, `select_items`, `check`, `click_item`; chips also `remove` | Text, Value, Count, Enabled, Selected (`segments`, `chips`) |
| `NavigationShell` | `navigate`, `select`, `back`, `expand`, `collapse` (the pane) | Text, Area, Selected, Enabled, Badge, Page (`navigation`) |
| `NavigationBar` | `back`, `click_command`, `more` | Text, Area, Enabled (`navigation_bar`) |
| `ChartView` | `click_point`, `click_legend`, `zoom`, `reset_zoom` | Series, Index, Category, X, Y, Value, Label, Visible; axes, series (`chart`) |
| `Sparkline` | `hover_point` (moves the real pointer) | Index, Value, Text (`sparkline`) |
| `HeatmapCalendar` | `click_day`, `select_range` (a real drag), `scroll_to` | Date, Value, Level, Text (`heatmap`) |
| `MeterBar`, `RadialGauge` | — | segments and thresholds; value and range (`meter`, `gauge`) |
| `KpiPanel` | `click`, `click_icon` | Title, Value, Trend, Caption, Tone (`kpi`) |
| `GanttView` | `click_task`, `select`, `move_task`, `resize_task`, `set_progress`, `link_tasks`, `expand`, `collapse`, `scroll_to`, `set_scale` | Id, Text, Start, End, Progress, Milestone, Parent, Dependencies, Critical, Shown, Level, Tone (`gantt`) |
| `SchedulerView` | `click_appointment`, `click_slot`, `set_view`, `navigate`, `go_to_date`, `move_appointment`, `resize_appointment`, `create_appointment` | the occurrences shown: Id, Subject, Start, End, Resource, AllDay, Recurring, Tone (`scheduler`) |
| `MapView` | `click_marker`, `click_region`, `click_map`, `zoom_in`, `zoom_out`, `zoom`, `pan`, `center`, `fit_bounds` | markers and regions: Kind, Id, Text, Badge, Latitude, Longitude, Value, Shown, Tone (`map`) |
| `MediaPlayerView` | `play`, `pause`, `stop`, `seek`, `set_volume`, `mute`, `set_speed`, `click_button` | Source, State, Position, Duration, Playing, Volume, Muted, Speed (`media`) |
| `NumericUpDown` | `type` (real keys, Enter), `up`, `down` (real clicks, `times`) | Value, Minimum, Maximum, Text (`number`) |
| `AutoSuggestBox` | `type`, `submit`, `choose_suggestion`, `select`, `expand`, `collapse` | the suggestions: Text, Selected (`suggestions`) |
| `ColorPicker`, `ColorPickerButton` | `set_color`/`select`, `pick`, `set_hue`; `open`, `close`, `set_color` | Hex, R, G, B, A (`color`) |
| `ToggleSwitch`, `RatingControl` | `toggle`, `check`; `rate` | On, Header, Text; Value, MaxRating, Caption |
| `CommandPalette` (its popup view while open) | `open`, `filter`, `run_command`, `select`, `submit`, `close` | Text, Shortcut, Group, Description, Enabled, Selected (`commands`) |
| `QueryBuilder` | `add_rule`, `set_rule`, `remove_rule`, `add_group`, `remove_group`, `set_combinator` | Group, Rule, Field, Operator, Value, Combinator; the expression (`query`) |
| `DiffViewer` | `next_change`, `previous_change`, `click_field`, `revert`, `show_unchanged` | Field, Old, New, Changed (`diff`) |
| `ChatBox` | `send` (types and clicks), `attach_files` (what a drop does), `remove_attachment`, `stop`, `click_suggestion`, `click_tool`, `click_link`, `click_attachment`, `scroll_to_message` | Sender, Time, Text, Status; the title, the input, its attachments, suggestions, who is typing, tools (`chat`) |
| `MarkdownView`, `HtmlView` | `click_link`, `select_text` | Text (a row per line); links (`formatted text`) |
| `DropZone` | `add_files` (what a drop does), `browse`, `click_file`, `remove_file`, `upload`, `cancel_upload`, `clear` | Name, Size, Type, Status, Message (`files`) |
| `ContentDialog`, `InfoBar` | `primary`, `secondary`, `close`; `close`, `click_action` | title, content, buttons; severity, title, message |
| `Flyout`, `MenuFlyout` | `open`, `close`; `click_item` (`Export > PDF`) | content; the menu as a flat tree (`menu`) |
| `NotificationHost`, `Snackbar`, `ProgressRing` | `click_item`, `close`; `click_action`, `close`; — | the notifications; message; value |
| painted `DataGrid` cells (DataGridView*Column) | `click_part`; actions cells `click_action` (also from the overflow menu) | Part, Name, Enabled (`cell`) |

Not real input: a grid's `filter`, `clear_filter` and `search` set the filters; `move_task`, `resize_task`, `move_appointment`, `resize_appointment`, `move_card`, `move_node`,
`add_files` and `attach_files` go through the controls' own commit paths (what their drag or drop ends with), so their events
(`TaskMoving`, `CardMoved`, `FilesAdded`...) fire, but no pointer drag runs; QueryBuilder's drop-downs step with real
Down/Up keys. Components outside the visual tree (`CommandPalette` while closed, a `Flyout` not shown) answer through
direct calls and scripts only.

## Scripts

The script language is WinForms-NT's ([RUNNER.md, Scripts](https://github.com/iceteagroup/WinForms-NT/blob/main/docs/RUNNER.md#scripts)),
with WPF's names:

```
# Open the settings, change the name, check and take a picture.
expect-title Demo
click Settings
expect-window SettingsWindow
set nameBox Around the Corner
key Tab
expect nameBox Text Around the Corner
shot $OUT/settings.png
click OK
expect-no-window SettingsWindow
```

- One command per line; empty lines and lines starting with `#` are ignored. A line is split at white space;
  `"double quotes"` keep words together; the *last* argument of most commands is the rest of the line. `$OUT` is the
  folder of `--out` (default: the current directory). Command names are not case-sensitive.
- The script starts 300 ms after the application shows its first window. The commands run one after the other, each
  once the UI has taken the previous one in (idle). A command that opens a modal dialog does not block the script: the
  next commands run inside the dialog's frame and address the dialog.
- A failed command is reported with its step number and the script goes on; the exit code is 3 at the end. After the
  last command the application is shut down, unless `--stay`. `--timeout <s>` (default 120) ends the run with exit
  code 5.

| Command | What it does |
|---|---|
| `click <target>`, `doubleclick <target>` | A real press and release in the middle of the element, through the window's input path (every backend); an element that is not shown: its automation `Invoke` |
| `click-at <target> <x> <y>` | A click at a point of the element (logical units; negative: from the right or bottom edge) |
| `menu <Item> > <Item> > ...` | Opens the menu items of a window's `Menu` (or an open context menu) by their headers and clicks the last |
| `type <text>` | Types into the focused element (key and text input) |
| `key <Key>[+<Key>...]` | One key stroke with modifiers, by the names of `System.Windows.Input.Key`: `key Enter`, `key Control+S` |
| `set <target> <text>` | Sets the text: `Text` (`TextBox`, `ComboBox`, `PasswordBox`'s `Password`), else `Content` |
| `select <target> <what>` | `TabControl`, `ListBox`, `ComboBox`, `ListView`, `DataGrid` (any `Selector`): the item by index or text; `TreeView`: the path of indexes or texts, `2/0/1` |
| `expect <target> <Property.Path> <value>` | The property, as text with the invariant culture, must equal the value |
| `expect-text <target> <text>` | The element's text must contain the text |
| `expect-title <text>` | A shown window's title must contain the text |
| `expect-window <window>`, `expect-no-window <window>` | A window with that name, class name or title must (not) be shown: dialogs and message boxes included (`expect-form`, `expect-no-form` are accepted) |
| `print <target> <Property.Path>` | Writes `target.Property = value` to the standard output |
| `shot <png>` | A picture of all shown windows |
| `wait <ms>` | Postpones the next command |
| `wait-for <target> <Property.Path> <value>` | Waits until the property has the value (15 seconds at most) |
| `close [window]` | Closes the window (default: the one shown last) as the user would: `Closing` runs |
| `exit` | Shuts the application down now |

The options are read from the application's own command line (`Environment.GetCommandLineArgs`) when the framework
starts (the `Application` constructor, or the first window of an application without one); no environment variable.
They are left out of `StartupEventArgs.Args`. The application's `Main` still sees them.

## Modal dialogs

WPF shows a modal dialog in two ways, and both answer the agent:

- **Blocking** (`ShowDialog`, `MessageBox.Show`): the dialog runs a nested dispatcher frame, and the action returns
  only when it closes. Every action runs through the dispatcher; meanwhile a small check is queued every 100 ms. When
  the check runs while the action (or what it queued: a menu item's `Click` is raised after rendering) has not finished
  and the frame depth rose since the action started, the call answers at once:

  ```json
  {"modal": {"id": "c2", "type": "SettingsWindow", "name": "settingsWindow", "kind": "dialog", "title": "Settings", "modal": true,
             "buttons": [{"id": "c4", "type": "Button", "name": "okButton", "text": "OK", "default": true},
                         {"id": "c5", "type": "Button", "name": "cancelButton", "text": "Cancel", "cancel": true}]},
   "pending": "the action (or what it queued) continues when the dialog closes"}
  ```

  The next calls run inside that frame and address the dialog. A dialog opened from a dialog answers again. A nested
  frame without a window (a `PushFrame`, a drag started without the `drag` action, a system dialog that remains) answers `{"type": "modal-loop"}`.
- **Asynchronous** (`ShowDialogAsync`, `MessageBox.ShowAsync`; the only way in a browser without JavaScript Promise
  Integration): no nested frame runs and the action returns at once. Its result lists the dialog under `opened`, with
  `"modal": true` and the same description. The calls that follow address it as any window.

A dialog is described so that the agent can act on it without another call: id, type, name, title, kind, `modal`, and
its visible buttons (at most 12) with the default one (`IsDefault`, Enter) and the cancel one (`IsCancel`, Escape)
marked. A message box (shown or shown asynchronously) also gives its caption, text, icon (Error, Warning, Information,
Question, None) and its buttons in display order, each with the `MessageBoxResult` it gives:

```json
"message_box": {"caption": "Confirm", "text": "Delete 3 files?", "icon": "Question",
                "buttons": [{"id": "c66", "type": "Button", "name": "ButtonYes", "text": "Yes", "result": "Yes"},
                            {"id": "c67", "type": "Button", "name": "ButtonNo", "text": "No", "result": "No", "default": true},
                            {"id": "c68", "type": "Button", "name": "ButtonCancel", "text": "Cancel", "result": "Cancel", "cancel": true}]}
```

The same description is in `modal`, in `opened` and in `windows_list`. `invoke #c67 click` answers it.

While an agent drives the application (MCP on, or a script of the command line running), message boxes and file and
folder dialogs are WPF NT's own, drawn by WPF, instead of the system's (Windows' and macOS' native message boxes and
pickers, the XDG portal's file chooser): an agent cannot work a system dialog. `NativeUI.McpNativeDialogs` (the
`WpfNt.Mcp.NativeDialogs` AppContext switch, `WPFNT_MCP_NATIVEDIALOGS`, the `WpfNtMcpNativeDialogs` MSBuild property)
keeps the system's ([NATIVE-UI.md](NATIVE-UI.md)).

## Design points

1. **Modal dialogs**: see [Modal dialogs](#modal-dialogs).
2. **Synthetic input state.** Injected input goes through the same input providers as real input, which record keys,
   buttons and the pointer in `InputState`. Native backends can report the operating system's state meanwhile; a
   simulated overlay keeps what simulated input holds (keys and buttons until released, the pointer for 2 s after it
   moved), which `Keyboard.Modifiers`, `Mouse.LeftButton` and `Mouse.GetPosition` report. It is reset when the last
   connection closes.
3. **Idle and ready.** Idle: a probe at `ApplicationIdle` priority runs (nothing more urgent is queued) and the renderer
   is idle (`RenderStatus`), for a quiet period; or, while something animates, frames keep being presented after the
   work was done. Repeating timers do not count. Ready: a window shown and idle.
4. **Exceptions.** `Dispatcher.WpfNtExceptionObserver` records every exception of a dispatcher's operation; the
   application's `DispatcherUnhandledException` handlers still decide whether it is handled. `AppDomain.UnhandledException`
   writes the exit record before the process ends.
5. **Input fidelity.** Input through `IPlatformWindowClient` tests everything from the framework up, the same way on
   every backend, without focus or a visible screen (CI, locked sessions). It does not test a backend's translation of
   native events; that is the price of being identical everywhere.
6. **Several UI threads.** Requests run on the application's dispatcher (`Application.Current.Dispatcher`, else the
   dispatcher of the first window). Windows of other UI threads are listed; their elements are not driven.

## Security

- Off unless the application calls `EnableMcp` or the variable is set.
- Feature switches trim the agent and the script engine out of a shipped application: `System.Windows.Mcp.IsSupported`
  (MSBuild property `WpfNtMcp=false`) and `System.Windows.Scripts.IsSupported` (`WpfNtScripts=false`); the variable and
  the options then do nothing.
- Pipes for the current user only, a private registry directory, a per-instance token checked by `hello` in constant
  time.
- No network listener on the desktop; the bridge is the only one, opt-in and on the loopback interface.
- Reflection only on the public instance members of the target, values converted from text or JSON; no static members,
  no construction of arbitrary types.
- Read-only mode: `WPF_NT_MCP_READONLY=1` (or the AppContext switch `System.Windows.Mcp.ReadOnly`, MSBuild property
  `WpfNtMcpReadOnly=true`) turns off `props_set`, `invoke`, `mouse`, `keyboard`, `display` and `run`.
- Published actions only: `WpfNtMcpPublishedActionsOnly=true` (`System.Windows.Mcp.PublishedActionsOnly`,
  `WPF_NT_MCP_ACTIONS=published`): `invoke` runs the published, the controls' and the input actions, no other public
  method.
- MCP over stdio implemented directly with `System.Text.Json` (`JsonNode`, `Utf8JsonWriter`): no SDK, no source
  generator. Numbers are read from their JSON text (`McpWire.Number`), not with `GetValue<double>`, which needs the
  reflection-based serializer that trimmed applications may not have.

## Browser, Android, iOS

These cannot serve a pipe, and the browser cannot accept a connection at all. The agent is the same; only the transport
differs: the application dials back over a WebSocket to `ws://127.0.0.1:<port>/<token>`, which `wpf-nt mcp bridge`
opens only when asked and prints. The address is given to the application as `WPF_NT_MCP_BRIDGE` (environment
variable, or AppContext data of that name in the browser and on iOS). The browser connects directly, Android through
`adb reverse`, the iOS simulator directly (it shares the host's loopback). For each connected application the bridge
serves a local stand-in pipe and writes a registry entry, so the hub, the CLI and the MCP server reach it like any other.
Physical iOS devices are out of scope. Setting `WPF_NT_MCP_BRIDGE` on a desktop application uses the bridge too (tests).

## Framework changes

Small hooks only:

- `Application.EnableMcp(string? name = null)` (public, in the reference assembly); `WPF_NT_MCP` and the script options
  read when the framework starts (`Application`'s constructor, or the first window).
- `Dispatcher.WpfNtFrameDepth` (the modal depth) and `Dispatcher.WpfNtExceptionObserver` (WindowsBase, internal).
- The simulated overlay of `InputState` (`SetSimulatedKey`, `SetSimulatedCursor`, `ResetSimulated`).
- `PlatformFrameCapture` (PresentationCore, internal): a copy of a window's last presented frame.
- `MessageBoxWindow.Request` (the message box's caption, text, icon and buttons) and `PlatformDialogHost` using WPF NT's
  own dialogs while an agent drives the application (`NativeUI.McpNativeDialogs`).
- `IPlatformScreenCapture` (WpfNt.Platform, optional), implemented by the X11 backend.
- Headless: `HeadlessPlatform.SetScreens` (screens changed at run time, `Changed` raised) and `WPFNT_HEADLESS_SCREEN`.
- `WPFNT_THEME`: the `ThemeMode` of an application started with a theme (`apps_launch theme`).
- `WpfNtApp.targets`: the MSBuild properties `WpfNtMcp`, `WpfNtScripts`, `WpfNtMcpReadOnly`,
  `WpfNtMcpPublishedActionsOnly` and `WpfNtMcpNativeDialogs` for the switches.
- The automation API ([above](#the-automation-api)), public; `ItemsControl`, `TextBox`, `PasswordBox`,
  `ToggleButton`, `Expander`, `RangeBase`, `DatePicker`, `Calendar`, `RichTextBox`, `ListBoxItem` and `TabItem`
  implement it explicitly (also in the reference assembly), in partial files under `WpfNt/Automation`
  (`ItemsControl.Automation.cs`, `TextBox.Automation.cs`, `Controls.Automation.cs`); the upstream sources only became
  `partial`. WpfNt.Modern's controls do the same in their own folders.
- PresentationFramework's internals are visible to WpfNt.Modern (`InternalsVisibleTo`), for the shared helpers; 20
  overrides of `protected internal` members in WpfNt.Modern became `protected internal override` for that.
- `PlatformAutomation`, `AutomationActionTable`, `PlatformAutomationInput` and `AutomationException` (internal).
- A picture does not render: `PlatformFrameCapture` copies the last presented frame after the tools waited for idle, so
  taking it raises none of the application's events (`CompositionTarget.Rendering`, `LayoutUpdated`).
- `wpf-nt` gives an application's apphost the .NET it runs on (`DOTNET_ROOT`) when none is set, so a private .NET
  install is found.
- `Application.EnableMcp(McpOptions)`, `McpOptions`, `McpCall`, `McpCallResult` (public, `System.Windows`; the agent's
  `WpfNt/Mcp/Agent/McpOptions.cs`, `McpHooks.cs`).
- `.mcp.json` at the repository root registers `wpf-nt mcp` for Claude Code in this repository.

## Decisions

1. **Agent and engine source:** `PresentationFramework/WpfNt/Mcp/Agent` (with `Mcp/Protocol`), PresentationFramework's
   own source like the rest of its `WpfNt/` folder, as WinForms-NT compiles them into System.Windows.Forms; only the
   `wpf-nt` tool links the protocol's files. A separate assembly is not possible: the agent needs PresentationFramework's
   internals, and PresentationFramework calls it (`EnableMcp`, `McpOptions`, the dialogs, startup). PresentationFramework already sees the internals of
   PresentationCore, WindowsBase and WpfNt.Platform that the agent needs.
2. **Names of the variables:** the MCP's are WinForms-NT's with `WPF_NT_` (`WPF_NT_MCP`, `WPF_NT_MCP_READONLY`,
   `WPF_NT_MCP_DIR`, `WPF_NT_MCP_BRIDGE`, `WPF_NT_MCP_LAUNCH`), as asked; the framework's own keep their `WPFNT_` prefix
   (`WPFNT_PLATFORM`, `WPFNT_HEADLESS_SCALE`, and the new `WPFNT_HEADLESS_SCREEN` and `WPFNT_THEME`).
3. **Access:** full access once MCP is enabled; `WPF_NT_MCP_READONLY=1` restricts it to reading.
4. **The runner's bare form** (`wpf-nt App.dll`) fails with exit code 2 and names `wpf-nt run`, as `winforms-nt`'s.
5. **Pictures** come from the frames WPF NT rendered (every backend, no display needed); the screen is read back only
   when asked (`source: screen`), where the backend can.
6. **Browser and mobile:** the opt-in loopback bridge, ported from WinForms-NT.
7. **Script options** are the application's own (`App --script s.txt`), so they work for every WPF NT application
   started in any way; `wpf-nt run --script` passes them on.

## Status

Done and verified on Linux (headless and X11 under Xvfb):

- The agent and the script engine in PresentationFramework, `Application.EnableMcp`, `WPF_NT_MCP`, read-only mode, the
  feature switches (as `runtimeconfig.json` options; the MSBuild properties write them).
- `wpf-nt mcp`: the stdio MCP server, the CLI, discovery and selection (several instances, `name#2`, any start order),
  launch (headless, scale, screen, theme), restart, terminate, exit records; the loopback bridge (a desktop
  application dialing back with `WPF_NT_MCP_BRIDGE`).
- Options and hooks (refuse, handle, changed arguments, redacted results, failing hooks, every call path), the attached
  server, exit records on SIGTERM/SIGINT/SIGQUIT; Northwind's audit trail and private-data refusals, from the CLI.
- The automation API, the controls' actions and data: every WPF control that holds data or takes a gesture (items
  controls, their item containers, menu items, toggle buttons, expanders, ranges, date picker, calendar, text boxes,
  rich text) and every interactive WpfNt.Modern control; the agent has no control-specific actions left; published actions and data in the order above,
  `PublishedActionsOnly`, `type:` path steps, `find` of every match; the Northwind sample's published cards, command and
  metrics, driven from the CLI.
- Every tool of the catalog, modal dialogs (blocking and asynchronous, a dialog of a dialog, a menu item's deferred
  Click, a nested frame without a window), message boxes described with caption, text, icon and buttons, what an action
  opened, closed, added and removed, shown elements winning lookups, the simulated input state, pictures from the
  rendered frames and read back from the X11 screen.
- The script options of every application (`--script`, `--do`, `--shot`, `--out`, `--stay`, `--timeout`; exit codes
  0, 2, 3, 5) and through `wpf-nt run`.

Tests: `McpTests`, `McpAutomationTests`, `McpControlsAutomationTests`, `McpHooksTests` and, for WpfNt.Modern,
`ModernCardsAutomationTests`, `ModernChartsAutomationTests` and `ModernInputsAutomationTests` in the modern-control tests (in process, headless: the engine, input and
the simulated state, the tools, modal detection, change reporting, scripts, the options, displays; every control's
actions and data, published actions and data, their order, `PublishedActionsOnly`, controls' errors not recorded,
paths; the hooks: refusing on the UI thread, handling, changed arguments, a redacted and a replaced result, failing
hooks, run steps and scripts, read-only and published-only options); `tests/mcp/run.sh` (end to end: the CLI, the stdio server
with two instances and a modal dialog, start order, read-only, the bridge, X11 when Xvfb is installed, the feature
switches, launch options and `PublishedActionsOnly`, the script options; `data` and `actions` of a list, a tree, tabs
and a grid, sort and cell editing by real input, published actions and data of McpProbe's window, exit records; the attached server: the registration wait, the trimmed
tool list, refusals, `WPF_NT_MCP_APP`, `kill -TERM` and its exit record, an ended pid).

Not yet verified or not done:

- Windows and macOS (the native backends, and the SDL backend): the agent uses the same input path and frames there,
  but nothing ran on them. Their native message boxes and pickers are replaced by WPF NT's own while an agent drives the
  application; that switch is not verified there either. Screen read-back exists for X11 only (`IPlatformScreenCapture`; Windows and macOS: not
  implemented, `source: surface` works).
- The browser, Android and iOS: the bridge client is built in, but it ran only from a desktop application.
- Applications with several UI threads: only the application's dispatcher is driven.
- Access keys by Alt+letter: the backends do not report the text of Alt combinations (WM_SYSCHAR), so `key Alt+G`
  does not reach `AccessKeyManager`; `click` and `menu` do not depend on it.
- Repeater-like controls (`ItemsControl` with a panel of templates) give the items' texts only; `DataGrid` row
  details, grouping and frozen columns are not described.
- The drags of the modern controls (moving a task, a card, an appointment, a node; resize handles) are their commit
  paths, not pointer drags.
- Trimmed applications: PresentationFramework is rooted whole by `WpfNt.Trimming.targets`, so the switches turn the
  agent and the engine off but their code stays in the application.
