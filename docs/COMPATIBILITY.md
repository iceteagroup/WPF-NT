# Running unmodified Windows WPF applications: how it works

WPF NT can run WPF applications that were built for Windows, from their original binaries, on Linux and macOS: no
recompilation, no changes. **Users start with [RUNNER.md](RUNNER.md)**: what the runner `wpf-nt` is and is not,
requirements, installing, the command line, `wpf-nt check`, environment variables, troubleshooting and the verified
applications. This document is the internals: how the pieces work, what the Win32 compatibility layer answers function
by function, and what was found with the applications it was measured with.

The pieces:

1. **The WPF NT desktop runtime**: WPF NT installed as the `Microsoft.WindowsDesktop.App` shared framework, the
   framework a Windows WPF application's `runtimeconfig.json` asks for, plus the launcher `wpf-nt`.
2. **The Win32 compatibility layer** (`WpfNt.Win32Compat`): Windows applications P/Invoke `user32`, `kernel32`, `gdi32`,
   `dwmapi` and friends for things WPF does not offer (monitor bounds, DPI, window positions, dark title bars, ...).
   The layer answers those calls on WPF NT's platform layer, or with a documented safe default.
3. **Windows Forms** (phase 3): an add-on of the runtime carries winforms-nt under Microsoft's assembly names, with
   facades for the other Windows Forms and System.Drawing assemblies, so Windows Forms applications and WPF
   applications that use Windows Forms run too; their forms are WPF NT windows (see "Windows Forms").

Status: phases 1, 2 and 3 (this document): the desktop runtime, the Win32 compatibility layer, `HwndSource`
compatibility for platform windows, the window frame, activation, input methods (IMM32), GDI memory bitmaps, and
Windows Forms (winforms-nt behind Microsoft's assembly names).
ILSpy 10.1.1 built for Windows runs on it unchanged (see "ILSpy" below).
LINQPad 9 runs queries (F5) on Linux X11 with it, results in data grids; HTML results need WebView2 (see "LINQPad"
below). Later phases are listed at the end.

![A Windows-built WPF application calling user32 and friends on Linux X11](images/compat/win32compatprobe-x11.png)

## Quick start

```sh
eng/WPF-NT/make-desktop-runtime.sh                     # artifacts/desktop-runtime/linux-x64 and wpf-nt-0.1.0-dev-linux-x64.tar.gz
artifacts/desktop-runtime/linux-x64/wpf-nt path/to/MyWpfApp.dll     # or MyWpfApp.exe, or the application's folder
```

Installing an archive, the .NET tool, and everything about using `wpf-nt`: [RUNNER.md](RUNNER.md).

## The desktop runtime

`eng/WPF-NT/make-desktop-runtime.sh [--rid linux-x64|linux-arm64|osx-arm64|osx-x64] [--prebuilt <dir>] [--package-version <v>] [--extra <dll>] [--sdl3 <dir>]`
makes, from a prebuilt folder (`eng/WPF-NT/make-prebuilt.sh`, built when missing), the runner as it is installed:

```
artifacts/desktop-runtime/<rid>/
  wpf-nt                                              the command: a script that finds .NET and starts lib/wpf-nt/wpf-nt.dll
  lib/wpf-nt/                                         the launcher (src/Microsoft.DotNet.Wpf/src/WpfNt.Runner), wpf-nt-open
  shared/Microsoft.WindowsDesktop.App/10.0.15/        WPF NT, the platform backends, WpfNt.Win32Compat + libwpfnt_win32compat
  addons/winforms/                                    the Windows Forms add-on, when winforms-nt is there
  wpf-nt.json, install.sh, README.md, share/, LICENSE.TXT, THIRD-PARTY-NOTICES.TXT
artifacts/desktop-runtime/wpf-nt-<package version>-<rid>.tar.gz      the same without addons/winforms
```

- **Contents**: every assembly of the prebuilt's `lib/` (WPF NT's WindowsBase, PresentationCore, PresentationFramework,
  System.Xaml, themes, UI Automation, WpfNt.*, and the assemblies Microsoft's Windows Desktop runtime provides that WPF
  needs), the operating system's backends (Linux: X11 and SDL3; macOS: the native macOS backend and SDL3; never the
  Windows backend), the compatibility layer and its native library for the RID. `--extra` adds assemblies.
- **`Microsoft.WindowsDesktop.App.deps.json`** (written by `eng/WPF-NT/tools/DesktopRuntime`): hostfxr only lists a
  framework version that has one. Every assembly is listed with its assembly and file version, because the host keeps
  the higher version when two frameworks carry the same assembly: `Microsoft.NETCore.App` has a `WindowsBase.dll`
  facade (4.0.0.0), and WPF NT's WindowsBase (10.0.0.0) must win.
- **`Microsoft.WindowsDesktop.App.runtimeconfig.json`**: the framework depends on `Microsoft.NETCore.App` 10.0.0 with
  `rollForward: Major` (it runs on the newest .NET the machine has), and declares the compatibility layer's startup
  hook (`"STARTUP_HOOKS": "WpfNt.Win32Compat"`, by assembly name: the hook assembly is on the framework's assembly
  list, so the value does not depend on where the runtime is installed) and the AppContext switch
  `WpfNt.Window.DefaultSizeFromWorkArea`: a `Window` that sets no `Width` or `Height` gets the size Win32 gives a
  window created with `CW_USEDEFAULT` (which is what WPF asks for on Windows), three quarters of the primary screen's
  work area, per dimension, instead of WPF NT's 800 x 600. Applications lay their tool bars out for that size
  (LINQPad's main window sets none; see "LINQPad", "Layout, text and theme").
- **Versions**: the framework is version 10.0.15 (the dotnet/wpf release WPF NT is imported from); the runner's own
  version (`wpf-nt.json`, `wpf-nt --version`, the archive's name) is the IceTeaGroup.WPF-NT package version it is released with.
  Applications built for .NET 6, 7, 8 or 9 ask for `Microsoft.WindowsDesktop.App` 6.0.0 to 9.0.x and, by default
  (`rollForward: Minor`), accept only that major version. Two things make them run anyway, so that a Windows
  application folder needs no edits: in the private .NET root (below) the framework is also there as 6.0.99, 7.0.99,
  8.0.99 and 9.0.99 (symbolic links to 10.0.15, whose own runtimeconfig then pulls `Microsoft.NETCore.App` up to 10:
  the host takes the highest version of a framework that several references ask for), and `wpf-nt` sets
  `DOTNET_ROLL_FORWARD=Major` unless it is set already. Applications with `rollForward: LatestMajor` (LINQPad) need
  neither. The runtime's own tree has no symbolic links (it is also packed into NuGet packages, which have none).

### wpf-nt

The launcher is a .NET program, `src/Microsoft.DotNet.Wpf/src/WpfNt.Runner` (assembly `wpf-nt`; it references nothing
of WPF NT), started in the archive by the script `eng/WPF-NT/runner/wpf-nt`, which only finds a .NET 10 runtime
(`--dotnet-root`, `DOTNET_ROOT`, the `dotnet` on the `PATH`, `~/.dotnet`, the system's folders) and says what to
install when there is none; the .NET tool starts it through its own apphost. Its command line, options and exit
codes: [RUNNER.md](RUNNER.md), "Command line". What it does before the application runs:

- **Finds the runtime** next to itself: `desktop-runtime/` beside the program (the tool package) or two folders up
  (`lib/wpf-nt/wpf-nt.dll` in the archive); `--runtime`/`WPFNT_RUNTIME` name another.
- **Looks at the application** (`AppInspector`, metadata only, `System.Reflection.Metadata`): a folder's
  `*.runtimeconfig.json` that asks for `Microsoft.WindowsDesktop.App`; `App.exe` with `App.dll` next to it is the
  apphost; the `TargetFrameworkAttribute` (`.NETFramework`: refused); `includedFrameworks` in the runtimeconfig
  (self-contained: refused); a PE file without metadata is native, and a single-file bundle when the apphost's bundle
  marker (eight bytes before the signature dotnet/runtime's `bundle_marker.cpp` defines) holds an offset; a
  `Microsoft.WindowsDesktop.App` reference above 10 is refused, and so is a main assembly built for one processor
  that is not the machine's (the PE machine, PE32 or PE32+ and the CLI header's flags, as .NET's binder reads them;
  an assembly compiled ahead of time from an AnyCPU one counts as AnyCPU: the ReadyToRun header's
  `PLATFORM_NEUTRAL_SOURCE` flag). Then the machine: the frameworks the application asks
  for, a display (on Linux WPF NT would otherwise fall back to its headless platform without a word: `DISPLAY` or
  `WAYLAND_DISPLAY`, and `XOpenDisplay` for the X11 backend), and, as warnings, Windows Forms references without the
  add-on and WebView2 references without WebKitGTK.
- **Makes the private .NET root**, `${XDG_CACHE_HOME:-~/.cache}/wpf-nt/dotnet-<hash>`: a copy of the `dotnet` host
  (the host finds `shared/` next to its own executable, so it must be a copy, not a link) and of `host/`, links to
  every shared framework of the installation, and `shared/Microsoft.WindowsDesktop.App/10.0.15` linked to this
  runtime's framework folder, with the 6.0.99 to 9.0.99 links. With add-ons the framework folder is instead a folder
  of links, one per file of the runtime and of each add-on (an add-on's file replaces the runtime's of the same name),
  with a merged `Microsoft.WindowsDesktop.App.deps.json`; either way an assembly's path has the shape
  `<root>/shared/<framework>/<version>/`, which is how the compatibility layer tells framework assemblies from the
  application's. The hash covers the installation and its framework versions, the runtime, the launcher's version and
  the add-ons with their manifests' times; a root is made once and reused, the installation itself is not changed,
  and `.wpf-nt-root` in it names the installation it was made from (so `wpf-nt` started by an application that runs
  in a private root finds the real one).
- **Replaces itself with the application** (`execve`): `<root>/dotnet [exec --runtimeconfig <file>] App.dll <arguments>`
  with `DOTNET_ROOT` and `PATH` pointing to the root, so child processes the application starts with `dotnet`
  (LINQPad's query processes) get WPF NT too. Two more variables are set for what .NET itself does outside Windows:
  `DOTNET_ReadyToRunExcludeList` names the application's assemblies that carry code compiled ahead of time for
  Windows (CoreCLR does not ignore a ReadyToRun image of another system: `ReadyToRunInfo::Initialize` throws
  `COR_E_BADIMAGEFORMAT` "to be strict about machine mismatches", unless the assembly is on that list), and on macOS
  `TMPDIR` is set when it is missing or no folder (.NET's named mutexes live there; RUNNER.md, "Temporary folders").

`wpf-nt check` uses the same inspection and adds a scan of every assembly in the application's folder: its assembly
references (WPF, Windows Forms, System.Drawing, WebView2) and its P/Invoke declarations (`MethodDef` rows with
`PinvokeImpl` and their `ImplMap`), compared with `Exports.tsv`, which is embedded in the launcher: a function of one
of the layer's libraries that the table lacks is reported, since the runtime binds only the exact entry point name
outside Windows (see "The native library").

`wpf-nt --install <dotnet root>` copies the framework (with the add-ons, and the 6.0.99 to 9.0.99 links) into a .NET
installation instead (Linux and macOS have no `Microsoft.WindowsDesktop.App` of their own): afterwards
`dotnet MyWpfApp.dll` runs on WPF NT directly, with the compatibility layer (the startup hook comes from the
framework's runtimeconfig).

### Add-ons

An add-on is a folder with a `wpf-nt-addon.json` (written by `eng/WPF-NT/tools/DesktopRuntime --addon`): its name,
version, architecture, source, and its assemblies with the assembly and file versions the merged deps.json needs.
`wpf-nt` uses the add-ons under the runtime's `addons/`, under `$XDG_DATA_HOME/wpf-nt/addons/`, and those named with
`--addon` or `WPFNT_ADDONS`, when their architecture is the runtime's. Windows Forms is the one add-on there is
("Windows Forms" below): a folder of its own, whose winforms-nt assemblies are those of the IceTeaGroup.WinForms-NT package on
nuget.org; the runner's archives and tool package carry it (`--no-winforms` leaves it out at run time).

### Packaging

`eng/WPF-NT/pack-runner.sh` makes everything that is distributed: the archives per RID, the .NET tool `IceTeaGroup.WPF-NT.Runner`
(one package with the desktop runtime of every RID), `install.sh` and `SHA256SUMS` (see [PACKAGING.md](PACKAGING.md), "The runner"). The
native compatibility library of every RID is compiled on Linux (clang and lld; see below), so one Linux machine makes
all four archives from x64 and arm64 prebuilt folders. `tests/WPF-NT/Runner/test-runner.sh` tests the packed archive
and tool, installed into an empty home folder.

## The Win32 compatibility layer

### Which imports it takes

`WpfNt.Win32Compat.Win32Compat.Install()` (run by the startup hook) attaches a
`AssemblyLoadContext.ResolvingUnmanagedDll` handler to the default load context and to every load context that loads
an assembly later. The runtime asks it only after its own probing failed, so a library that exists is never replaced.
It answers with the layer's native library when:

- the requested library is one of `user32`, `kernel32`, `gdi32`, `msimg32`, `shcore`, `dwmapi`, `imm32`, `msctf`,
  `uxtheme`, `shell32`, `comctl32`, `comdlg32`, `ole32`, `advapi32`, `ntdll` (any case, with or without `.dll` or a
  path), and
- the importing assembly is an **application** assembly: not one of the .NET runtime's (its directory, or any
  `<root>/shared/<framework>/<version>` directory, which also covers the desktop runtime itself), and not a WPF NT
  assembly (`WpfNt.*`, or WPF's own assembly names when WPF NT sits next to an application). Assemblies loaded from
  memory (LINQPad loads its embedded assemblies so) and dynamic assemblies count as the application's;
- and the process is not on Windows (there the layer does nothing).

One framework assembly is answered too: `System.Windows.Extensions`, for `user32` only. WPF NT ships its Windows
build (the other one throws), whose only `user32` function is `MessageBeep`, called by `System.Media.SystemSounds`;
in the desktop runtime it sits in the shared framework's folder. So `SystemSounds.Asterisk.Play()` and the others play
the platform's system sound (`MessageBeep` below; docs/FEATURES.md, "System sounds"). Its `winmm` imports
(`System.Media.SoundPlayer`) and `crypt32`/`cryptui` imports (`X509Certificate2UI`) are not answered.

`NativeLibrary.SetDllImportResolver` is not used for application assemblies: an assembly can have only one resolver,
and the layer would take the place of the application's own. (It is used for one framework assembly,
`System.Diagnostics.Process`, to start Windows .NET executables: see below.)

The layer is installed by the framework's startup hook (above). `WPFNT_WIN32COMPAT=0` (or `wpf-nt run --no-compat`)
turns it off; `WPFNT_WIN32COMPAT_TRACE=1` (`wpf-nt run --trace`) logs each resolved import and each call (to stderr, or
to the file `WPFNT_WIN32COMPAT_TRACE_FILE`). A function the layer does not have fails as it would on a Windows
version without it: `EntryPointNotFoundException`. Two more switches: `WPFNT_WIN32COMPAT_ADMIN=0`/`1` overrides
`IsUserAnAdmin` (containers often run as root), and `WPFNT_WIN32COMPAT_WPF=1` is a diagnostic stopgap that also
answers WPF NT's own assemblies, for Win32 calls WPF NT has not replaced yet (each one is a WPF NT bug; the trace marks
them). It is off by default and never applies to the .NET runtime's assemblies.

### The native library

`libwpfnt_win32compat.so` / `.dylib` exports every function of the table below under its Win32 name. It is generated
(`eng/WPF-NT/win32compat/generate.py`, from `src/Microsoft.DotNet.Wpf/src/WpfNt.Win32Compat/Exports.tsv`) as one C
file without any C library dependency (a second, hand-written file, `native/dacfault.c`, is freestanding too:
"In-process ClrMD" below), and compiled with the system's C compiler
(`eng/WPF-NT/win32compat/build-native.sh`): `cc` for the machine's own RID; clang with `--target` and ld.lld for
the other Linux architecture; clang and ld64.lld for macOS (arm64 and x64, ad-hoc signed as arm64 macOS requires), so
macOS libraries are built on Linux without an SDK. No binary is downloaded. Building `WpfNt.Win32Compat` builds the
library for the machine into its output. The macOS libraries are built and checked as Mach-O files here, and loaded
on a Mac by the macOS workflow's `runner` part.

**Export names.** An import is bound by name with `dlsym`: `GetWindowRect`, and for an import by ordinal
(`[DllImport("uxtheme.dll", EntryPoint = "#135")]`) the name `#135`, which is how the table lists ordinals. In a
Mach-O library the symbol carries the C underscore (`_GetWindowRect`, `_#135`), which `dlsym` adds itself. A name
that is no C identifier is given to the compiler as an assembler label, and the two compilers treat it differently:
gcc copies the label into assembly text, where `#135` must be quoted; clang takes it as the symbol's name, so quotes
become part of the name (`"#135"` with the quotes, which `dlsym("#135")` does not find). The generated source
therefore quotes for gcc only. Until this was found on a Mac (`EntryPointNotFoundException: Unable to find an entry
point named '#135' in shared library 'uxtheme.dll'`), every library built with clang, the macOS ones and the
cross-built Linux arm64 one, exported its ordinals under the quoted name; only the gcc-built library of a Linux
machine's own architecture was right. `eng/WPF-NT/win32compat/check-exports.py` reads a built library (ELF: the
dynamic symbol table; Mach-O: the export trie, which is what `dlsym` searches) and fails when a name of
`Exports.tsv` or `SystemNative.txt` is not exported under the name the runtime asks for; `build-native.sh` runs it
on every library it builds, and the modern test `Native_EveryRealFunctionIsBound` asks the loaded library for every
name with `NativeLibrary.TryGetExport`.

Each export takes eight integer arguments and either returns its default or calls the managed implementation bound to
it at startup (`[UnmanagedCallersOnly(EntryPoint = "...")]` methods in `WpfNt.Win32Compat`, bound by name through
`wpfnt_win32compat_bind`). Real functions take at most eight arguments; structures passed by value (`POINT`) arrive as
one register. On Linux and macOS the runtime binds an import that is not `ExactSpelling` to the undecorated name only
(it does not try `NameW`/`NameA` as on Windows), whatever its `CharSet`, and marshals `CharSet.Auto`/`Ansi` strings as
UTF-8 and `CharSet.Unicode` strings as UTF-16. So the undecorated export of a function with strings decides per call:
structures by their `cbSize` (`MONITORINFOEXA`/`W`, `NONCLIENTMETRICSA`/`W`), input strings by their bytes (an ASCII
first character followed by a zero byte is UTF-16), output strings (`GetWindowText`, `GetModuleFileName`) are UTF-8,
as pinvoke.net's `CharSet.Auto` declarations expect. `NameA` and `NameW` are exact.
`SetLastError` works: implementations set `errno`, which the runtime reads for `SetLastError = true` imports.

### Handles shared with WPF NT

`WpfNt.Platform.Interop.Win32Handles` is the handle table of WPF NT and the layer:

| Handle | Value |
|---|---|
| HWND | The platform window's `IPlatformWindow.Handle` (the X window id on X11, SDL's window id, the headless window's number). `WindowInteropHelper.Handle` returns the same value outside Win32 (it returned 0 before), so `GetWindowRect(new WindowInteropHelper(this).Handle, ...)` works. Each window and popup is registered while its platform window exists; a `Window`'s entry goes through the `Window` (`ShowWindow` shows, hides, minimizes, maximizes it; `SetWindowText` sets `Title`; `SetWindowPos` moves and sizes, and `Left`/`Top`/`Width`/`Height` follow as after `WM_MOVE`/`WM_SIZE`). `GetWindowRect` is the window rectangle: the client area and the system frame where the platform knows it (`IPlatformWindow.FrameExtents`: X11 `_NET_FRAME_EXTENTS`, the AppKit window frame, SDL's border sizes, Win32's own; headless and unknown: none); `SetWindowPos`/`MoveWindow` take the window rectangle, `GetClientRect`, `ClientToScreen`, `ScreenToClient` and `MapWindowPoints` the client area inside it. |
| HMONITOR | The screen's index in `IScreens.All` plus one (as WPF NT's own `MonitorFromRect`). |
| HDC | Pseudo device contexts from `GetDC`/`CreateCompatibleDC` that remember their window, for `GetDeviceCaps`; memory device contexts hold a selected bitmap (see "GDI bitmaps"). Window device contexts draw nothing. |
| HIMC | One input context per window (`ImmGetContext`, `Win32InputContext`) holding the window's composition (see "Input methods"); `ImmCreateContext` makes more, `ImmAssociateContext` swaps them. |
| HBITMAP, HICON/HCURSOR | Bitmaps (`0x0B......`) and icons (`0x0C......`) of the layer's managed GDI objects (`GdiObjects`); `LoadCursor(NULL, IDC_*)` gives `0x0C1.....` system cursor handles. |
| HKL | The current culture's keyboard layout id in both words (0x04090409 for en-US). |
| Desktop window | `0x10010` (`GetDesktopWindow`, `GetAncestor(GA_PARENT)`). |

### HwndSource

The presentation source of every WPF NT platform window (top-level windows and popups) is an `HwndSource`: WPF NT's
`PlatformPresentationSource` derives from it, through an internal constructor that creates no Win32 window. So third-party
code that does `(HwndSource)PresentationSource.FromVisual(v)` (LINQPad's Actipro editor did, and failed with an
`InvalidCastException`), `HwndSource.FromHwnd(handle)` or `source.AddHook(...)` works unchanged, on every platform:

| Member | Platform window |
|---|---|
| `Handle`, `CreateHandleRef`, `IWin32Window.Handle` | The platform window's handle (the pseudo HWND above; the real HWND on the native Windows backend), the same as `WindowInteropHelper.Handle`; zero once destroyed. |
| `HwndSource.FromHwnd` | Finds the source of a platform window's handle (null after it is destroyed). |
| `CompositionTarget` | An `HwndTarget` (`PlatformWindowTarget` derives from it): `TransformToDevice`/`TransformFromDevice` (the window's scale), `BackgroundColor` (the clear color), `RenderMode` (kept; WPF NT renders with its own engine), `RootVisual`, `UsesPerPixelOpacity` (false). |
| `RootVisual`, `SizeToContent`, `IsDisposed`, `Dispose` | The platform source's: its root, how it sizes to its content, its disposal (which destroys the platform window). |
| `Disposed`, `AutoResized`, `DpiChanged` | Raised when the window is destroyed, sized to its content, moved to a screen of another scale. `SizeToContentChanged` is not raised (the `Window` handles user resizes). |
| `AddHook`, `RemoveHook` | The hooks get window messages synthesized from what the platform reports (below), and the messages applications send to the window (`SendMessage`/`PostMessage` of the compatibility layer, registered and `WM_USER`/`WM_APP` messages included). On the native Windows backend they get the window's real messages instead (`IPlatformWindowMessages`): Win32 mode on Windows is unchanged, and the Windows backend's window is an `HwndSource` with real messages too. |

The synthesized messages, in Win32's order and with Win32's parameters (device pixels, the window rectangle in
`WINDOWPOS` and the `WM_DPICHANGED` suggestion):

| Platform event | Messages | A hook that sets `handled` |
|---|---|---|
| Resized | `WM_WINDOWPOSCHANGING`, `WM_WINDOWPOSCHANGED` (`SWP_NOMOVE`), `WM_SIZE` (`SIZE_RESTORED`/`MINIMIZED`/`MAXIMIZED`, client size) | notification: the platform already resized |
| Moved | `WM_WINDOWPOSCHANGING`, `WM_WINDOWPOSCHANGED` (`SWP_NOSIZE`), `WM_MOVE` (client origin) | notification |
| Scale changed | `WM_DPICHANGED` (DPI in both words, suggested window rectangle), then the resize messages; `HwndSource.DpiChanged` | notification |
| Minimized, maximized, restored | `WM_SYSCOMMAND` (`SC_MINIMIZE`, `SC_MAXIMIZE`, `SC_RESTORE`), `WM_GETMINMAXINFO` (maximizing), `WM_SIZE` | notification; `MINMAXINFO` changes are not applied |
| Shown, hidden | `WM_GETMINMAXINFO` (before it is first shown), `WM_SHOWWINDOW` | notification |
| Activated | `WM_ACTIVATEAPP(TRUE)` to the application's windows when it was inactive, `WM_NCACTIVATE`, `WM_ACTIVATE(WA_ACTIVE, previous window)`, `WM_SETFOCUS` | notification (WPF's own activation still runs) |
| Deactivated | `WM_NCACTIVATE(FALSE)`, `WM_ACTIVATE(WA_INACTIVE)`, `WM_KILLFOCUS`; `WM_ACTIVATEAPP(FALSE)` when no window of the application is active any more | notification |
| Close button | `WM_SYSCOMMAND(SC_CLOSE)`, then `WM_CLOSE` | **keeps the window open** |
| Destroyed | `WM_DESTROY`, `WM_NCDESTROY` (after `Disposed`) | notification |
| Pointer over custom chrome | `WM_NCHITTEST` (screen point) | **the answer decides** (`HTCAPTION`, borders, `HTMAXBUTTON`, `HTCLIENT`) |
| System settings changed | `WM_SETTINGCHANGE`, `WM_THEMECHANGED` | notification |
| Input method | `WM_IME_STARTCOMPOSITION`, `WM_IME_COMPOSITION` (`GCS_COMPSTR`... or `GCS_RESULTSTR`), `WM_IME_ENDCOMPOSITION` | **a handled composition or result is not given to WPF** (see "Input methods") |

Not synthesized: `WM_INPUTLANGCHANGE` (the platforms report no keyboard layout change to WPF NT yet), paint, mouse and
keyboard messages (WPF NT's input goes to WPF directly), and `WM_CLOSE` for `Window.Close()` called by the application.

An `HwndSource` the application creates itself (`new HwndSource(parameters)` or one of its other constructors) has
no Win32 window to create outside Windows: it becomes a message window of the layer
(`MS.Internal.WpfNt.Hosting.ApplicationMessageWindow`). Applications create such sources for windows that only receive
messages: a tray icon's callback window, hot keys, clipboard and session notifications. It has a handle in the same
pseudo-handle table (`IsWindow`, `FindWindow` by its `WindowName`, `GetWindowText`), `SendMessage` and `PostMessage`
reach its hooks on its dispatcher thread, `HwndSource.FromHwnd` finds it, `DestroyWindow` and `Dispose` remove it. It is
never shown as a window: a `RootVisual` set on it is kept, and its `CompositionTarget` is null.

One kind of `HwndHost` needs no child window, and works: a host whose `BuildWindowCore` creates such an `HwndSource`
for WPF content and returns its handle (on Windows, to put the content above other HWNDs). AvalonDock's floating
windows and auto-hide panes are built so, as are other docking libraries'. Outside Windows the host shows the source's
`RootVisual` as its own visual child, measured and arranged over the host: input, focus, popups and the logical tree
the library sets up work as for any other element (`HwndHost`, docs/PATCHES.md). A host that returns a native child
window's handle shows nothing: there are no child HWNDs.

`Window.SourceInitialized` is raised the first time a window is shown, when it has its source and handle and before it
is visible, as on Windows: applications restore the window's bounds and state there (ILSpy), take the handle and add
their hooks. `Window.Owner` may be set after that (`IPlatformWindow.SetOwner`: `WM_TRANSIENT_FOR` on X11).

### Chrome drawn by the application

WPF's own `WindowChrome` is implemented on the platform windows (`IPlatformWindow.SetChrome`). Libraries that carry a
copy of the WPF shell integration library instead (AvalonDock's `Microsoft.Windows.Shell.WindowChrome`, Fluent.Ribbon,
ControlzEx) do the same through Win32: they hook the window, call `SetWindowPos` with `SWP_FRAMECHANGED`, answer
`WM_NCCALCSIZE` (the client area is the whole window) and `WM_NCHITTEST` (caption, borders, client). The layer follows
that protocol: `SetWindowPos(SWP_FRAMECHANGED)` sends the hooks `WM_NCCALCSIZE` with the window rectangle; when a hook
handles it, the platform window gets custom chrome (no system frame), and the platform's "what is under the pointer"
question becomes `WM_NCHITTEST`, as in the table above: a press on what the hook calls `HTCAPTION` moves the window,
the border codes resize it. When no hook handles `WM_NCCALCSIZE` any more, the system's frame comes back. An unhandled
`WM_NCLBUTTONDOWN` with `HTCAPTION` that an application sends itself (AvalonDock, to drag a floating window it just
created while the button is down) starts the platform's window move (`IPlatformWindow.BeginMove`). `WM_MOVING`,
`WM_ENTERSIZEMOVE` and `WM_EXITSIZEMOVE` are not synthesized (the window manager moves the window), so AvalonDock shows
no drop targets while a floating window is dragged: it is docked again from its pane menu.

ControlzEx's `WindowChromeBehavior` (MahApps.Metro's `MetroWindow`, Fluent.Ribbon's `RibbonWindow`) is attached in
`OnSourceInitialized` and takes the same path: the window manager's frame goes away, the window's own title bar and
buttons are the only ones, and its edges resize it. MahApps moves the window from its title bar's thumb instead of
answering `HTCAPTION`: once the thumb is dragged it calls `ReleaseCapture` and sends `WM_NCLBUTTONDOWN` with
`HTCAPTION`. Here `ReleaseCapture` makes WPF give up its mouse capture (as `WM_CAPTURECHANGED` does), and the message,
when the button went down in that window, does what `Window.DragMove` does: the platform's move takes the button over
and WPF gets its release (where the platform has no move of its own, the window follows the pointer). MahApps.Metro
3.0.0-rc0516 reads the window handle for that message from `Window`'s internal `CriticalHandle` by reflection, the
name dotnet/wpf had in .NET 8 (Microsoft's .NET 10 WPF calls it `Handle`, and later MahApps builds use
`WindowInteropHelper.EnsureHandle`); WPF NT's `Window` has it again (docs/PATCHES.md), since without it the handle
is zero and the title bar does not move the window.

### Window classes

`RegisterClassEx` and `CreateWindowEx` make message windows: the shell integration library's `MessageWindow` (which its
`SystemParameters2` creates when `WindowChrome` is first used), notification and hot key windows. The class's window
procedure gets `WM_NCCREATE` and `WM_CREATE` (with the `CREATESTRUCT`, whose `lpCreateParams` is the last argument),
then every message sent or posted to the window, on the thread that created it; `DefWindowProc` answers `WM_NCCREATE`
with TRUE and destroys the window on `WM_CLOSE`; `SetWindowLongPtr(GWLP_WNDPROC)` and `CallWindowProc` subclass it;
`DestroyWindow` sends `WM_DESTROY` and `WM_NCDESTROY`. Such a window is never shown, and system classes (`STATIC`,
`EDIT`, ...) cannot be created (`ERROR_CANNOT_FIND_WND_CLASS`). The native trampolines pass twelve arguments
(`CreateWindowEx` has that many).

At start the layer creates the user's application data folders when they are missing (`~/.config`, `~/.local/share`,
or `XDG_CONFIG_HOME`/`XDG_DATA_HOME`): `Environment.GetFolderPath` returns an empty string for a folder that does not
exist, and a Windows application that combines it with its own path would write its settings relative to the current
directory.

WPF's own Win32 code paths stay as they were: where WPF tested `source as HwndSource` (or `IWin32Window`) to call
user32, imm32 or the stylus stack, it now takes only Win32 sources (`HwndSource.Win32Only`, docs/PATCHES.md).

### Layered windows

Some windows made with `CreateWindowEx` are meant to be seen. ControlzEx's glow windows are the common case: four thin
`WS_EX_LAYERED | WS_EX_TOOLWINDOW` popups owned by a MahApps.Metro or Fluent.Ribbon window, one along each edge,
that draw the colored glow around it and extend its resize border outwards. `GlowWindowBehavior` positions them with
`BeginDeferWindowPos`/`DeferWindowPos`/`EndDeferWindowPos` every time the glow color, the active state or the
window's position changes (also when it has created no glow window at all), draws each one off screen (`GetDC`,
`CreateCompatibleDC`, `CreateDIBSection`, `SelectObject`, msimg32's `AlphaBlend`) and gives the bitmap to
`UpdateLayeredWindow`; the windows answer `WM_NCHITTEST` with the border codes and pass the non-client button
messages to their owner.

Outside Windows these are windows of the layer like the message windows above, and **they are never shown**: no
platform window is created for them, so there is nothing on screen, in the task bar or in the window manager's list.
Everything the application does with them works and keeps its state:

- `CreateWindowEx` keeps the styles (`GetWindowLong(GWL_STYLE/GWL_EXSTYLE)`, without `WS_VISIBLE`), the owner, the
  title and the rectangle; `SetWindowLongPtr(GWLP_WNDPROC)` subclasses the window and `SendMessage` reaches the new
  procedure (`WM_NCHITTEST` included, for code that asks the window itself).
- `BeginDeferWindowPos` gives a list, `DeferWindowPos` adds a window's position to it (an unknown window fails and
  ends the list, as on Windows), `EndDeferWindowPos` applies it as one `SetWindowPos` per entry, in order, for WPF NT
  windows and the layer's windows alike. `SWP_SHOWWINDOW` on a window of the layer is accepted; `IsWindowVisible`
  stays FALSE.
- `AlphaBlend` draws for real between memory device contexts: the source rectangle stretched to the destination
  (nearest pixel), the constant alpha, and the source's premultiplied alpha with `AC_SRC_ALPHA`; a source rectangle
  outside the source bitmap fails as in GDI. `GetPixel` reads a memory device context's bitmap (`CLR_INVALID` for a
  window or the screen, which cannot be read).
- `UpdateLayeredWindow` on such a window takes the position and size and succeeds; on a WPF NT window it fails, as it
  does on Windows for a window without `WS_EX_LAYERED` (WPF NT draws its windows). `SetLayeredWindowAttributes` with
  `LWA_ALPHA` on a WPF NT window sets the platform window's opacity.

Why not real windows: a glow window would have to be a borderless, always-above-its-owner platform window with
per-pixel alpha that takes no part in focus. The platforms' popups are above every window, not only their owner (on
X11 they are override-redirect), so the glow of a covered window would show through the window covering it; per-pixel
alpha needs a compositor on X11 (without one the glow is an opaque band); the window manager moves and resizes the
owner without telling the application until it is done, so the glow would trail behind; and a press on a glow window
would have to start the window manager's resize of another window. The result would be worse than no glow. An
application loses the glow and nothing else: the window is still resized by its own edges through `WM_NCHITTEST`
(above).

With the layer's defaults ControlzEx 7 does not get that far: it asks DWM for a border color first
(`DwmSetWindowAttribute(DWMWA_BORDER_COLOR)`), the layer accepts every attribute, and ControlzEx then creates no glow
windows, as on Windows 11 (the trace of MahApps' IconPacks Browser shows the `DeferWindowPos` calls and no
`CreateWindowEx`). The whole path is what `PreferDWMBorderColor="False"` and older versions take.

### Libraries swept

A function the layer does not have fails as on a Windows version without it, with `EntryPointNotFoundException` at
the first call, and an application that does not expect that ends there. The P/Invoke imports of the common WPF
control libraries were therefore read from their NuGet packages (assembly metadata only; MIT-licensed packages) and
compared with the function table: ControlzEx 4.4.0, 7.0.1-rc0014 and 7.0.4, MahApps.Metro 2.4.11 and 3.0.0-rc0529,
Fluent.Ribbon 11.0.2, HandyControl 3.5.1 and 3.6.0-rc3, MaterialDesignThemes 5.4.0 and 5.4.1-ci1521 (with
MaterialDesignColors), ShowMeTheXAML 2.1.1, ModernWpfUI 0.9.6 and 1.0.0-rc.1, WPF-UI 4.3.0 (with WPF-UI.Tray and
WPF-UI.Abstractions).

```sh
dotnet build eng/WPF-NT/tools/PInvokeInventory -c Release
dotnet artifacts/bin/PInvokeInventory/Release/net10.0/PInvokeInventory.dll \
  --exports src/Microsoft.DotNet.Wpf/src/WpfNt.Win32Compat/Exports.tsv [--missing] <package.nupkg | folder | assembly>...
```

It prints one line per distinct import (library, entry point, `have`/`MISSING`/`not-covered`, the importing
assemblies); `wpf-nt check <application>` reports the same for one application's folder (docs/RUNNER.md). These
packages import 246 distinct functions. Before the sweep the table had 144 of them, 57 were missing from libraries the layer answered for, and 45 were of libraries it did not answer for; now it has 204, none
is missing, and 42 are of libraries it does not answer for (below). The table grew from 284 to 397 functions: the 60
found (the 57, and msimg32's `AlphaBlend`, comctl32's `ImageList_Destroy` and comdlg32's `ChooseColor`), their `A`
and `W` spellings, and neighbors of the same kind (the other rectangle functions, `GetProp`/`RemoveProp`, the dark
mode ordinals of uxtheme next to #135 and #136).

| What | Functions | Behavior |
|---|---|---|
| Deferred positions, layered windows | `BeginDeferWindowPos`, `DeferWindowPos`, `EndDeferWindowPos`, `UpdateLayeredWindow`, `SetLayeredWindowAttributes`, `AlphaBlend`, `GetPixel` | real: "Layered windows" above |
| Window state | `GetWindowInfo`, `SetWindowPlacement`, `EnableWindow`, `FindWindowEx`, `ChildWindowFromPointEx`, `SetProp`/`GetProp`/`RemoveProp` | real, on the window registry (`Win32Window`) |
| Input | `ReleaseCapture` (WPF's capture is released), `GetCapture`, `GetPhysicalCursorPos` | real; `TrackMouseEvent`, `ToUnicode`, `GetKeyNameText` are defaults (no `WM_MOUSELEAVE`, no translation, no key names) |
| Rectangles, colors | `IntersectRect`, `UnionRect`, `OffsetRect`, `InflateRect`, `PtInRect`, `IsRectEmpty`, `EqualRect`, `SetRect`, `SetRectEmpty`, `CopyRect`, `GetSysColor` | real |
| Menus, classes, clipboard | `InsertMenu`, `AppendMenu`, `DestroyMenu`, `GetClassLong(Ptr)`, `AddClipboardFormatListener`, `RemoveClipboardFormatListener`, `FillRect`, `AdjustWindowRect`, `AllowSetForegroundWindow`, `GetShellWindow`, `GetWindowCompositionAttribute` | defaults: no system menu, no class data, no clipboard notifications |
| DWM, themes | `DwmGetCompositionTimingInfo`, `DwmInvalidateIconicBitmaps`, `DwmSetIconicThumbnail`, `DwmSetIconicLivePreviewBitmap`, uxtheme #104, #132, #133, #135 to #138 | defaults: no thumbnails; the dark mode ordinals are accepted (applications read the theme from the registry) |
| Shell | `Shell_NotifyIcon` (fails as without a taskbar: no notification area icons), `Shell_NotifyIconGetRect`, `ExtractIconEx`, `SHFileOperation`, `SHCreateItemFromParsingName`, `SHGetItemFromDataObject`, `CommandLineToArgvW`, `Get`/`SetCurrentProcessExplicitAppUserModelID` | defaults |
| comctl32, comdlg32 | `ImageList_Destroy`, `InitCommonControls(Ex)`, `SetWindowSubclass`, `RemoveWindowSubclass`, `DefSubclassProc`, `ChooseColor`, `CommDlgExtendedError` | defaults: no common controls; the color dialog is cancelled |
| kernel32, ole32 | `CloseHandle`, `LocalFree`, `GlobalFree`, `FindFirstFileW`/`FindNextFileW`/`FindClose`, `GetCurrentPackageFullName` (`APPMODEL_ERROR_NO_PACKAGE`), `OpenProcess`, `ReadProcessMemory`, `VirtualAllocEx`, `VirtualFreeEx`, `SetProcessWorkingSetSize`, `PropVariantClear` | defaults |

Not answered, by library (a call fails with `DllNotFoundException`):

- **gdiplus** (21 functions: ControlzEx's icon helper, HandyControl's GIF and image code). The flat GDI+ API needs
  real images behind it; applications that draw with `System.Drawing` get System.Drawing.Managed through the Windows
  Forms add-on instead.
- **WinRT** (`api-ms-win-core-winrt-*` and `api-ms-win-core-com-*`, 14 functions, and `oleaut32`'s `SetErrorInfo`
  from the same projection code: ModernWpf and WPF UI activate runtime classes such as
  `Windows.UI.ViewManagement.UISettings`). ModernWpf creates `UISettings` unconditionally on Windows 10 and later
  (`ColorsHelper`), which is the version the layer reports: a ModernWpf application will stop there until the layer
  has an activation factory for it. Not tried with an application yet.
- **mono-2.0-bdwgc** (6 functions: the WinRT projection in ModernWpf probes for Mono; not called on .NET).

### Registry and SystemEvents

dotnet/runtime's `Microsoft.Win32.Registry` and `Microsoft.Win32.SystemEvents` throw `PlatformNotSupportedException`
outside Windows, and applications written for Windows use both from WPF code: the theme and accent color from
`HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize` (WPF UI, ModernWpf), the Windows version
from `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion`, settings kept under `HKCU\Software`, and
`SystemEvents.UserPreferenceChanged` to follow the theme (microsoft/WPF-Samples' WPF Gallery). WPF NT has its own
assemblies with the same names, versions, public keys and public types:

- `Microsoft.Win32.Registry` (`src/Microsoft.DotNet.Wpf/src/WpfNt.Registry`, Linux and macOS): an emulated registry.
  Keys and values are kept in one file per user (`~/.config/wpfnt/registry.json`; `WPFNT_REGISTRY_FILE`,
  `WPFNT_REGISTRY=memory`), written after each change. Below them, values computed when read: the theme
  (`AppsUseLightTheme`, `SystemUsesLightTheme`, `CurrentTheme`) and the accent color (`DWM` `ColorizationColor` and
  `AccentColor`, `Explorer\Accent` `AccentPalette`) from WPF NT's platform settings, the Windows version reported by
  `RtlGetVersion` (Windows 10 22H2, 19045), and .NET Framework 4.8.1 as installed. A stored value wins. No access
  control (rules are kept, not enforced), no remote registry, no handles (`FromHandle` throws). Its file version
  (10.0.65000.0) is above dotnet/runtime's, so the host takes it from the application folder (IceTeaGroup.WPF-NT package) or from
  the `Microsoft.WindowsDesktop.App` framework (desktop runtime) instead of `Microsoft.NETCore.App`'s.
- `Microsoft.Win32.SystemEvents` (`src/Microsoft.DotNet.Wpf/src/WpfNt.SystemEvents`, in the prebuilt's `lib/`, so in
  the package and the desktop runtime on every platform): handlers can be added and removed and run on the
  synchronization context of the thread that added them; `UserPreferenceChanging`/`Changed` (General, VisualStyle,
  Color), `DisplaySettingsChanging`/`Changed`, `PowerModeChanged`, `TimeChanged` and `InstalledFontsChanged` are raised
  from the `WM_SETTINGCHANGE`, `WM_THEMECHANGED`, `WM_SYSCOLORCHANGE`, `WM_DISPLAYCHANGE`, `WM_POWERBROADCAST`,
  `WM_TIMECHANGE` and `WM_FONTCHANGE` notifications WPF's system resources receive (PresentationFramework's
  `WpfNt/Interop/SystemEventsBridge.cs`); `CreateTimer`, `TimerElapsed` and `InvokeOnEventsThread` run on an events
  thread. Session events are accepted and not raised.

### Activation

`GetForegroundWindow`, `GetActiveWindow`, `GetFocus` return the active WPF NT window; `SetForegroundWindow`,
`SetActiveWindow`, `BringWindowToTop` activate a window through the platform (`Window.Activate` does the same now; it
returned false for platform windows before); `AttachThreadInput` succeeds. `FlashWindowEx`/`FlashWindow` ask for the
user's attention while the window is not active (`IPlatformWindow.RequestAttention`: X11
`_NET_WM_STATE_DEMANDS_ATTENTION`, macOS `requestUserAttention`, Win32 `FlashWindowEx`, `SDL_FlashWindow`);
`FLASHW_STOP` ends it. `SetWinEventHook` reports `EVENT_SYSTEM_FOREGROUND` when a window of the process becomes the
foreground window (on the hooking thread's synchronization context, as Win32 calls out-of-context hooks from that
thread's message loop); other WinEvents are not reported.

### Input methods

The platform's input method composes (X11 XIM, macOS `NSTextInputClient`, Win32 IMM32/TSF on Windows; docs/FEATURES.md)
and WPF NT raises WPF's composition events from it. For applications that use IMM32 themselves (LINQPad's Actipro
`SyntaxEditor` positions the composition window), each window has an input context (`Win32InputContext`) that WPF NT
updates before it sends the window's hooks `WM_IME_STARTCOMPOSITION`, `WM_IME_COMPOSITION` and
`WM_IME_ENDCOMPOSITION`:

- `ImmGetCompositionString(W/A)`: the composition (`GCS_COMPSTR`, `GCS_COMPATTR`, `GCS_COMPCLAUSE`, `GCS_CURSORPOS`) and
  the last result (`GCS_RESULTSTR`, `GCS_RESULTCLAUSE`).
- `ImmSetCompositionWindow` (`CFS_POINT`, `CFS_FORCE_POSITION`, `CFS_RECT`) and `ImmSetCandidateWindow`
  (`CFS_CANDIDATEPOS`, `CFS_EXCLUDE`): the platform's text input area (`IPlatformWindow.SetTextInputArea`), where the
  input method shows its preedit and candidates; the line height comes from `ImmSetCompositionFont`.
- `ImmNotifyIME(NI_COMPOSITIONSTR)`: `CPS_COMPLETE` commits the composition, `CPS_CANCEL`/`CPS_REVERT` removes it (the
  platform's input method forgets it).
- `ImmGetContext`/`ImmReleaseContext`, `ImmAssociateContext(Ex)` (zero disables the input method for the window),
  `ImmCreateContext`/`ImmDestroyContext`, `ImmGet/SetOpenStatus`, `ImmGet/SetConversionStatus` keep their state.
- A hook that handles `WM_IME_COMPOSITION` takes the composition from WPF: as Win32 does not turn a handled message
  into characters, a handled result is not entered as text input.
- msctf's `TF_CreateThreadMgr`/`TF_GetThreadMgr` return `E_NOTIMPL` with a null manager (no Text Services Framework
  outside Windows), so applications take their IMM32 path.

WPF's own `InputMethod` (`ImeState`, `SetIsInputMethodEnabled`, conversion modes) and `TextServicesLoader` do not call
imm32 or msctf for platform windows (they did not before; with platform sources being `HwndSource`s they are kept on
their Win32-only paths).

### GDI bitmaps

Editors build cursors and drag images with GDI off screen. The layer keeps GDI bitmaps in managed native memory
(`GdiObjects`, 1, 24 or 32 bits per pixel): `CreateDIBSection` (the application writes the bits), `CreateCompatibleBitmap`,
`CreateBitmap`, `SelectObject` into a `CreateCompatibleDC` memory device context (other objects are accepted),
`BitBlt` between memory device contexts (`SRCCOPY`, `SRCPAINT`, `SRCAND`, `SRCINVERT`, `NOTSRCCOPY`, `DSTINVERT`,
`BLACKNESS`, `WHITENESS`), `GetDIBits`/`SetDIBits`, `GetObject`, `DeleteObject`/`DeleteDC`. `CreateIconIndirect` makes
an icon or cursor (color bitmap with alpha or mask, or a monochrome mask), `GetIconInfo` returns copies of its bitmaps,
`DestroyIcon`/`DestroyCursor`/`CopyIcon` manage it; the cursor's image is registered with WPF NT
(`Win32Handles.SetCursorImage`) so that a WPF `Cursor` made from the handle (`CursorInteropHelper.Create`) shows it.
`LoadCursor(NULL, IDC_*)` gives system cursor handles; `SetCursor`/`GetCursor` remember the cursor (WPF sets the
pointer's cursor itself). Drawing on window device contexts (`GetDC(hwnd)`) does nothing: WPF NT draws windows.

### Reported Windows version

`RtlGetVersion` reports Windows 10 22H2 (10.0.19045). WPF NT itself behaves as the newest Windows for its own version
checks, but applications use the version to choose Windows 11 visuals (Mica, rounded corners, snap layouts) that they
then ask DWM for, which the layer accepts without effect; as Windows 10 they keep their standard look. `ntdll`
exports no `wine_get_version`: applications that probe for Wine must not take WPF NT for Wine.

### Windows .NET executables

Windows applications start helper programs that are .NET applications themselves: `Process.Start("Helper.exe")`
(LINQPad starts its query processes so). A framework-dependent .NET application built for Windows comes as
`Helper.exe`, the apphost (a small Windows program that starts the runtime), next to `Helper.dll` and
`Helper.runtimeconfig.json`. On Linux and macOS the apphost cannot run ("Exec format error"), but `Helper.dll` can. So
the layer starts such a program as `dotnet exec Helper.dll <the same arguments>`, with the same working directory,
environment and redirected streams (the `Process` object, its exit code and its streams are those of the `dotnet`
process, which is the application itself), from the .NET installation the application runs on: with `wpf-nt` its
private root, so the child gets the desktop runtime and the compatibility layer too.

**What counts as one**: a PE file (`MZ`, and `PE\0\0` where `e_lfanew` points) whose `Name.dll` (for `Name.exe`, or
`Name` without extension) and `Name.runtimeconfig.json` exist, and whose runtimeconfig names a framework
(`framework`/`frameworks`; a self-contained application's `includedFrameworks` brings a Windows runtime of its own and
is left alone). Everything else (the operating system's programs, scripts, other Windows programs) starts unchanged
and fails as before.

**How, without changing the application**: `System.Diagnostics.Process` starts every process through one native
function, `SystemNative_ForkAndExecProcess` of the runtime's `libSystem.Native`. The startup hook sets the Process
assembly's `NativeLibrary.SetDllImportResolver` (a framework assembly: no application sets one), which resolves
`libSystem.Native` to `libwpfnt_win32compat`. The library exports every function of `libSystem.Native`
(`SystemNative.txt`, the 279 names of .NET 10 and .NET 11) as a jump through a table: an `x64`/`arm64` jump
instruction that leaves registers and stack untouched, so the call reaches the real function whatever its signature.
The layer fills the table with the real library's functions, except `SystemNative_ForkAndExecProcess`, which goes to
`ProcessLaunch.ForkAndExecProcess`: it rewrites the file name and the argument vector of a Windows .NET executable
and calls the real function (and keeps its `errno`).

**.NET versions**: an application runs on the newest .NET the machine has when the one it was built for is missing,
and each .NET changes the Process assembly: .NET 11 imports functions .NET 10 did not have, and its
`SystemNative_ForkAndExecProcess` has 18 parameters where .NET 8 to 10 have 16. So the replacement depends on as
little as possible: it reads the first two arguments (the file name and the argument vector, the same in every
version) and passes on everything else as the registers and stack slots it arrived in (24 arguments, more than the
function has: the surplus is the caller's stack frame, which the function does not read), without knowing what they
mean. The decision is made at the Process assembly's first native call, not at startup, by reflection on its P/Invoke
declarations: when it imports a function the library does not forward (a .NET later than those of
`SystemNative.txt`), or its `SystemNative_ForkAndExecProcess` does not start with a file name and an argument vector,
returns no `int`, or has a parameter that is no integer or pointer, the layer leaves its imports alone, Windows .NET
executables fail as before ("Exec format error"), and one line on stderr says why
(`[win32compat] Windows .NET executables are not started with dotnet: ...`; also the `AppContext` data
`WpfNt.Win32Compat.WindowsExecutables`). `WPFNT_WIN32COMPAT_APPHOST=0` turns this off; `WPFNT_WIN32COMPAT_TRACE=1`
logs each rewritten command.

The desktop runtime itself depends on .NET 10 (`Microsoft.NETCore.App` 10.0.0, rolling forward to a later major
version where .NET 10 is not installed), whatever the machine that made it has: an application built for .NET 10 or
earlier runs on .NET 10 when it is there.

The alternatives, and why not: Linux `binfmt_misc` (registering PE files with an interpreter) is system-wide, needs root
and does not exist on macOS; a wrapper next to the application's `.exe` would change the application's files (LINQPad
extracts its query host itself); `LD_PRELOAD`/`DYLD_INSERT_LIBRARIES` interposition of `execve` would need the
launcher to set it for every process and is stripped on macOS for protected binaries; a managed detour of
`Process.Start` would patch framework code at run time. The resolver works the same on Linux and macOS, needs no root,
and affects only the application's own processes.

Verified on Linux x64 by `tests/WPF-NT/Apps/ProcessLaunchProbe` (a Windows WPF application that starts a win-x64
apphost console tool with redirected stdin/stdout/stderr, arguments, working directory and environment, checks its
output and exit code, and that `/bin/sh` and a non-program file behave as before; on .NET 10.0.15 and, with
`DOTNET_ROLL_FORWARD=LatestMajor`, on .NET 11.0.0; it prints the .NET version and what the layer decided) and the
modern tests (`ProcessLaunchTests`: the detection, the command, the Process assembly's imports against
`SystemNative.txt`, the shapes of `SystemNative_ForkAndExecProcess` the layer replaces and refuses, and `fork`/`exec`
through the jump stubs with 16 arguments). The macOS (Mach-O) stubs are generated and compiled, but not
run yet.

### In-process ClrMD

Applications that inspect .NET processes with ClrMD (`Microsoft.Diagnostics.Runtime`) load the runtime's data access
library, the DAC (`libmscordaccore.so`/`.dylib`), into their own process. Two things a Windows application may do
with it end the process on Linux; the layer handles both once ClrMD is loaded.

**Unloading the DAC.** ClrMD unloads the DAC when the application disposes of the data target. On Windows that is
harmless; on Linux the DAC's platform layer leaves thread-local destructors registered, and the next thread that
exits jumps into the unmapped library (LINQPad's GUI crashed so a few seconds after its first query). The layer loads
the running runtime's DAC once more with `RTLD_NODELETE` (`DacPinning`), so a later `dlclose` keeps it mapped.
`WPFNT_WIN32COMPAT_PIN_DAC=0` turns it off.

**Reading a process that runs.** `DataTarget.AttachToProcess(pid, suspend: false)` reads the other process's memory
while it runs, which ClrMD's documentation calls undefined behaviour and Windows applications do anyway (LINQPad
tracks where a running query is: it walks the stacks of its query process again and again from thread pool threads).
The DAC then sees memory that changed between two reads. What was found (LINQPad 9.12.5 and
`tests/WPF-NT/Apps/ClrMdProbe`, .NET 10.0.15, Linux x64, ClrMD 4.0.726401 and 3.1.512801):

- The reader is ClrMD's own for Linux (`LinuxLiveDataReader`): `process_vm_readv` for memory, no `PTRACE_ATTACH`
  (strace of LINQPad's GUI: 6,429 `process_vm_readv` calls in five queries and 13 `ptrace(PTRACE_GETREGS)` calls, all
  `ESRCH`, because the threads are not stopped). No Win32 call of the layer is involved, the query process runs the
  same .NET as the GUI (the DAC matches), and the query process itself is not disturbed.
- The fault, with the symbols of Microsoft's symbol server for that DAC (build id `6d4d20b2…`): a read of address 0
  at `libmscordaccore.so+0xfacc6`, `Frame::GetFrameIdentifier()` (frames.h:234) inlined in `Frame::GetFunction()`
  (frames.cpp:110) with a null `this`, called from `StackFrameIterator::NextRaw()` (stackwalk.cpp:2837:
  `m_crawl.pFunc = m_crawl.pFrame->GetFunction()`), `StackFrameIterator::Next()` (stackwalk.cpp:1573),
  `ClrDataStackWalk::Next()` (daccess/stack.cpp:204), called by ClrMD's stack walk (`ClrThread.EnumerateStackTrace`
  in the probe) on a thread pool thread; the same four frames in LINQPad and in the probe. The frame the walk had reached
  was at target address 0, which the DAC makes a null host pointer (the end of a thread's chain of transition frames
  is -1, not 0): the chain was read while the thread pushed and popped frames. (An earlier version of this text had the offset
  as `+0xf9cc6`: that was the file offset; `.text` is mapped 0x1000 higher.)
- Why Windows applications never see it: every DAC entry point runs between `EX_TRY` and `EX_CATCH`, and
  `DacExceptionFilter` says "If we're not debugging, handle SEH exceptions also so that dac absorbs all exceptions by
  default". On Windows the access violation is such an exception, and the call returns a failure. On Linux the same
  macros catch C++ exceptions only; the null dereference is a SIGSEGV in native code, which the runtime of the
  inspecting process does not handle (it handles faults in managed code and its own marked helpers).
- How often: `ClrMdProbe` (four threads of the inspected process calling, allocating, throwing and making native
  calls; two thread pool threads walking all stacks) crashed within a second every time; with the inspected process
  idle, or attached with `suspend: true` (ptrace), it did not. LINQPad crashed at the first query of a session when the
  query ran long enough for a second look at its stack (five of five with the demo database, whose first query
  takes 0.4 s; rarely for queries that end in milliseconds).

The layer makes the fault a failed call, as on Windows (`DacFaults`, `native/dacfault.c`). It puts a SIGSEGV handler
in front of the runtime's. A fault whose code address is in a `libmscordaccore` (or in the C library with the DAC as
its caller: `memcpy` from a null pointer) is rewritten in the signal's saved context: execution resumes as if a DAC
function on the stack had just called a function of the layer, which throws `std::bad_alloc`. The DAC's entry points
catch it as they catch a failed allocation, release the DAC's lock and return a failure (`E_OUTOFMEMORY` by the
DAC's source); ClrMD ends that stack
walk, and the application looks again later. Every other fault goes to the runtime's handler unchanged (a null
reference in managed code is a SIGSEGV too).

Which frame throws matters: the C++ unwinder ends the process (`std::terminate`) when it passes a function that has
an exception table without an entry for the place it was at. Tables have entries for calls that may throw, not for
the instruction that faulted and not for calls of functions declared not to throw. So the handler walks the DAC's
frames with libgcc's unwinder (through the signal frame), reads each frame's exception table (the Itanium C++ ABI's
LSDA), and resumes in the innermost frame from which every frame up to one with a handler has an entry; the frames
below it are dropped without cleanups, which is what their tables say they have there. When no such frame exists the
fault is left alone (the process ends as before). The native code stays freestanding: the managed side resolves
`sigaction`, `dladdr`, libgcc's `_Unwind_*` functions and libstdc++'s `__cxa_throw` and `std::bad_alloc` and passes
them in.

Measured with `ClrMdProbe` on Linux x64: 16,299 faults became failed calls in 90 s of stack walks (240,000 walks,
four walkers), the probe and the inspected process kept running, and the stack of a thread that only waits was read
28,380 times. `WPFNT_WIN32COMPAT_DAC_FAULTS=0` turns it off (the probe then ends with SIGSEGV within a second);
`AppContext.GetData("WpfNt.Win32Compat.DacFaults")` says whether it is on, and the trace reports the number of faults
at exit. Linux x64 and arm64; run on x64 with glibc only (arm64 is compiled, and musl has the same structures).
macOS is not covered: the runtime gets faults as Mach exceptions there, not signals.

What it does not do: the stacks an application reads this way stay what Windows gives it, a best effort over memory
that changes (on Linux less than that: without ptrace ClrMD gets no register contexts, so a thread's stack is found
only from its transition frames, that is while it is in a native call or waits). And a DAC that survives a fault is
not known to be consistent in every case; the entry points that were seen to fault (stack walks) are re-entered
thousands of times a minute in the probe without further trouble.

The fix belongs upstream, in dotnet/runtime: on Unix the DAC should turn faults in its own code into the exception
its entry points already catch (its platform layer has the machinery, `PAL_TRY` with hardware exceptions, but the DAC
initializes it without signal handlers), or at least `StackFrameIterator` should stop at a null frame. ClrMD could
also refuse `suspend: false` where it cannot read thread contexts.

### Function table

Generated from `Exports.tsv` (`eng/WPF-NT/win32compat/generate.py --markdown`). "real": implemented on WPF NT's
platform layer; "default": returns the value shown, documented in the last column.

| DLL | Function | Status | Behavior |
|---|---|---|---|
| user32 | `GetSystemMetrics` | real | the platform's screens and settings (Win32SystemMetrics), SM_CMONITORS, SM_REMOTESESSION 0 |
| user32 | `GetSystemMetricsForDpi` | real | GetSystemMetrics scaled from 96 DPI for the size metrics |
| user32 | `SystemParametersInfo` | real | as SystemParametersInfoA or W by the structure's size |
| user32 | `SystemParametersInfoA` | real | SPI_GETWORKAREA, NONCLIENTMETRICS, ICONTITLELOGFONT, HIGHCONTRAST, integer and boolean SPI_GET* (Win32SystemMetrics); other actions fail; LOGFONTA |
| user32 | `SystemParametersInfoW` | real | as SystemParametersInfoA, LOGFONTW |
| user32 | `SystemParametersInfoForDpi` | real | SystemParametersInfoW with font heights at the DPI |
| user32 | `MonitorFromPoint` | real | HMONITOR = screen index + 1 (Win32Handles) |
| user32 | `MonitorFromRect` | real | the screen the rectangle overlaps most, MONITOR_DEFAULTTO* |
| user32 | `MonitorFromWindow` | real | the screen of the window's bounds |
| user32 | `GetMonitorInfo` | real | as GetMonitorInfoA or W by cbSize (72: MONITORINFOEXA, 104: MONITORINFOEXW) |
| user32 | `GetMonitorInfoA` | real | bounds, work area, MONITORINFOF_PRIMARY; MONITORINFOEXA device name \\.\DISPLAYn |
| user32 | `GetMonitorInfoW` | real | as GetMonitorInfoA (MONITORINFOEXW) |
| user32 | `EnumDisplayMonitors` | real | every screen (clipped to the rectangle), HDC ignored |
| user32 | `GetDpiForWindow` | real | 96 x the window's scale (0 for a handle that is no window) |
| user32 | `GetDpiForSystem` | real | 96 x the primary screen's scale |
| user32 | `IsProcessDPIAware` | real | TRUE: WPF NT scales per monitor |
| user32 | `SetProcessDPIAware` | default (`1`) | succeeds; WPF NT is DPI aware |
| user32 | `SetProcessDpiAwarenessContext` | default (`1`) | succeeds; WPF NT is per-monitor DPI aware |
| user32 | `SetThreadDpiAwarenessContext` | default (`-4`) | returns DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 as the previous context |
| user32 | `GetThreadDpiAwarenessContext` | default (`-4`) | DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 |
| user32 | `GetWindowDpiAwarenessContext` | default (`-4`) | DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 |
| user32 | `GetAwarenessFromDpiAwarenessContext` | default (`2`) | DPI_AWARENESS_PER_MONITOR_AWARE |
| user32 | `AreDpiAwarenessContextsEqual` | default (`1`) | every context is per-monitor v2 |
| user32 | `SetThreadCursorCreationScaling` | default (`96`) | returns the previous scaling DPI |
| user32 | `GetCursorPos` | real | the pointer's last screen position over a WPF NT window (InputState) |
| user32 | `SetCursorPos` | default (`0`) | fails: applications cannot move the pointer |
| user32 | `GetKeyState` | real | WPF NT's key state (InputState) |
| user32 | `GetAsyncKeyState` | real | WPF NT's key state, high bit while down |
| user32 | `GetKeyboardState` | real | the 256 key states |
| user32 | `GetKeyboardLayout` | real | HKL of the current culture's keyboard layout id |
| user32 | `MapVirtualKey` | default (`0`) | no mapping |
| user32 | `MapVirtualKeyW` | default (`0`) | no mapping |
| user32 | `GetDoubleClickTime` | real | ISystemSettings.DoubleClickTime |
| user32 | `GetCaretBlinkTime` | real | ISystemSettings.CaretBlinkTime |
| user32 | `GetMessagePos` | real | the pointer position, packed |
| user32 | `GetMessageTime` | real | milliseconds since start (Environment.TickCount) |
| user32 | `IsWindow` | real | a registered WPF NT window (Win32Handles), or the desktop window |
| user32 | `IsWindowVisible` | real | the window is shown |
| user32 | `IsWindowEnabled` | real | false while a modal dialog disables it |
| user32 | `IsIconic` | real | Window.WindowState is Minimized |
| user32 | `IsZoomed` | real | Window.WindowState is Maximized |
| user32 | `IsChild` | default (`0`) | WPF NT windows have no child windows |
| user32 | `GetWindowRect` | real | the window rectangle: the client area and the system frame where the platform knows it (X11 _NET_FRAME_EXTENTS, the macOS window frame, SDL border sizes), else the client area |
| user32 | `GetClientRect` | real | 0, 0, client width, client height |
| user32 | `ClientToScreen` | real | adds the client origin |
| user32 | `ScreenToClient` | real | subtracts the client origin |
| user32 | `MapWindowPoints` | real | between the windows' client origins (zero: the screen) |
| user32 | `WindowFromPoint` | real | the topmost shown WPF NT window whose window rectangle has the point |
| user32 | `GetParent` | real | the owner of an owned top-level window (as Win32), else zero |
| user32 | `GetAncestor` | real | GA_PARENT: the desktop; GA_ROOT: the window; GA_ROOTOWNER: the last owner |
| user32 | `GetWindow` | real | GW_OWNER, GW_HWNDFIRST/LAST/NEXT/PREV in WPF NT's z-order |
| user32 | `GetTopWindow` | real | the topmost window of the process |
| user32 | `GetDesktopWindow` | real | a pseudo handle (Win32Handles.DesktopWindow) |
| user32 | `GetWindowText` | real | the title (UTF-8) |
| user32 | `GetWindowTextA` | real | the title (UTF-8) |
| user32 | `GetWindowTextW` | real | the title |
| user32 | `GetWindowTextLength` | real | the title's length (UTF-8 bytes) |
| user32 | `GetWindowTextLengthA` | real | the title's length (UTF-8 bytes) |
| user32 | `GetWindowTextLengthW` | real | the title's length |
| user32 | `SetWindowText` | real | Window.Title (UTF-8 or UTF-16 by the bytes) |
| user32 | `SetWindowTextA` | real | Window.Title |
| user32 | `SetWindowTextW` | real | Window.Title |
| user32 | `FindWindow` | real | as FindWindowA (UTF-8 or UTF-16 by the bytes) |
| user32 | `FindWindowA` | real | a window of the process by title; with a class name zero (WPF NT windows have no Win32 classes) |
| user32 | `FindWindowW` | real | as FindWindowA |
| user32 | `SetWindowPos` | real | moves and sizes the window rectangle (SWP_NOMOVE, SWP_NOSIZE, SWP_SHOWWINDOW, SWP_HIDEWINDOW); z-order flags ignored |
| user32 | `MoveWindow` | real | moves and sizes the window rectangle |
| user32 | `ShowWindow` | real | Window.Show/Hide/WindowState; returns whether it was visible |
| user32 | `BringWindowToTop` | real | activates the window |
| user32 | `SetForegroundWindow` | real | activates the window |
| user32 | `SetActiveWindow` | real | activates the window; returns the previous active window |
| user32 | `GetForegroundWindow` | real | the active WPF NT window, or zero when another application is active |
| user32 | `GetActiveWindow` | real | the active WPF NT window |
| user32 | `GetFocus` | real | the active WPF NT window (keyboard focus is inside WPF) |
| user32 | `EnumWindows` | real | the process's top-level windows, top first |
| user32 | `EnumThreadWindows` | real | the thread's windows |
| user32 | `EnumDesktopWindows` | real | as EnumWindows |
| user32 | `GetWindowThreadProcessId` | real | the creating thread (operating system id) and the process id |
| user32 | `GetWindowLong` | real | GWL_STYLE, GWL_EXSTYLE from the window's state; other indices: the value set |
| user32 | `GetWindowLongW` | real | as GetWindowLong |
| user32 | `GetWindowLongA` | real | as GetWindowLong |
| user32 | `GetWindowLongPtr` | real | as GetWindowLong |
| user32 | `GetWindowLongPtrW` | real | as GetWindowLong |
| user32 | `GetWindowLongPtrA` | real | as GetWindowLong |
| user32 | `SetWindowLong` | real | stores the value, returns the previous; style changes have no effect |
| user32 | `SetWindowLongW` | real | as SetWindowLong |
| user32 | `SetWindowLongA` | real | as SetWindowLong |
| user32 | `SetWindowLongPtr` | real | as SetWindowLong |
| user32 | `SetWindowLongPtrW` | real | as SetWindowLong |
| user32 | `SetWindowLongPtrA` | real | as SetWindowLong |
| user32 | `GetWindowPlacement` | real | show state and normal position (the window rectangle) |
| user32 | `SendMessage` | real | the window's HwndSource hooks first (AddHook; registered, WM_USER and WM_APP messages included); unhandled WM_CLOSE, WM_SYSCOMMAND (SC_CLOSE, SC_MINIMIZE, SC_MAXIMIZE, SC_RESTORE) as DefWindowProc; others return 0 |
| user32 | `SendMessageW` | real | as SendMessage |
| user32 | `SendMessageA` | real | as SendMessage |
| user32 | `SendMessageTimeout` | default (`0`) | fails (no message loop of HWNDs) |
| user32 | `SendMessageTimeoutW` | default (`0`) | fails |
| user32 | `PostMessage` | real | as SendMessage, on the window's dispatcher thread later |
| user32 | `PostMessageW` | real | as PostMessage |
| user32 | `PostMessageA` | real | as PostMessage |
| user32 | `RegisterWindowMessage` | real | the process's message id of the name (0xC000 to 0xFFFF; UTF-8 or UTF-16 by the bytes) |
| user32 | `RegisterWindowMessageW` | real | as RegisterWindowMessage |
| user32 | `RegisterWindowMessageA` | real | as RegisterWindowMessage |
| user32 | `LoadString` | real | as LoadStringA (output UTF-8) |
| user32 | `LoadStringW` | real | user32's caption button texts (900 to 905: Minimize, Maximize, Restore Up, Restore Down, Help, Close; cchBufferMax 0: a pointer to the text); other modules and ids: 0 (ERROR_RESOURCE_NAME_NOT_FOUND) |
| user32 | `LoadStringA` | real | as LoadStringW, UTF-8 |
| user32 | `DestroyWindow` | real | closes a WPF NT window |
| user32 | `GetDC` | real | a pseudo HDC of the window (Win32Handles), for GetDeviceCaps |
| user32 | `GetWindowDC` | real | as GetDC |
| user32 | `ReleaseDC` | real | releases a pseudo HDC |
| user32 | `BeginPaint` | default (`0`) | no painting through GDI |
| user32 | `EndPaint` | default (`1`) | succeeds |
| user32 | `FlashWindowEx` | real | the platform's attention request (X11 _NET_WM_STATE_DEMANDS_ATTENTION, macOS requestUserAttention, SDL_FlashWindow) while the window is not active; FLASHW_STOP ends it; returns whether it was active |
| user32 | `FlashWindow` | real | as FlashWindowEx (bInvert: request, else stop) |
| user32 | `SetWindowDisplayAffinity` | default (`1`) | succeeds without effect (capture is not prevented) |
| user32 | `GetWindowDisplayAffinity` | real | WDA_NONE |
| user32 | `SetWindowCompositionAttribute` | default (`0`) | fails: the application keeps its non-composited look |
| user32 | `SetWinEventHook` | real | EVENT_SYSTEM_FOREGROUND when a window of the process becomes the foreground window, on the hooking thread's synchronization context; other events are not reported |
| user32 | `UnhookWinEvent` | real | removes the hook |
| user32 | `SetWindowRgn` | default (`1`) | succeeds; the window keeps its shape |
| user32 | `GetWindowRgn` | default (`0`) | ERROR: no region |
| user32 | `GetProcessWindowStation` | real | a pseudo handle of the interactive window station |
| user32 | `GetUserObjectInformation` | real | as GetUserObjectInformationA |
| user32 | `GetUserObjectInformationA` | real | UOI_FLAGS: WSF_VISIBLE (an interactive session); UOI_NAME WinSta0 |
| user32 | `GetUserObjectInformationW` | real | as GetUserObjectInformationA |
| user32 | `AttachThreadInput` | default (`1`) | succeeds: WPF NT's windows share one input state |
| user32 | `CreateWindowExW` | real | a window of a class registered with RegisterClassEx: a handle, WM_NCCREATE and WM_CREATE (CREATESTRUCT with lpCreateParams) to its window procedure, which then gets the messages sent or posted to it; never shown (the shell integration library's MessageWindow, notification windows). System classes (STATIC, EDIT, ...): fails with ERROR_CANNOT_FIND_WND_CLASS |
| user32 | `CreateWindowEx` | real | as CreateWindowExW (UTF-16 or UTF-8 names) |
| user32 | `DefWindowProc` | real | WM_NCCREATE: TRUE; WM_CLOSE: destroys a window made with CreateWindowEx; other messages: 0 |
| user32 | `DefWindowProcW` | real | as DefWindowProc |
| user32 | `DefWindowProcA` | real | as DefWindowProc |
| user32 | `CreateWindowExA` | real | as CreateWindowExW, UTF-8 |
| user32 | `RegisterClassExW` | real | registers the class (name, window procedure) and returns its atom; ERROR_CLASS_ALREADY_EXISTS for a name in use |
| user32 | `RegisterClassExA` | real | as RegisterClassExW, UTF-8 |
| user32 | `RegisterClassEx` | real | as RegisterClassExW (UTF-16 or UTF-8 name) |
| user32 | `RegisterClassW` | real | as RegisterClassExW (WNDCLASS has the procedure and the name at the same offsets) |
| user32 | `RegisterClassA` | real | as RegisterClassExW, UTF-8 |
| user32 | `RegisterClass` | real | as RegisterClassExW (UTF-16 or UTF-8 name) |
| user32 | `UnregisterClassW` | real | removes the class (by name or atom) |
| user32 | `UnregisterClassA` | real | as UnregisterClassW, UTF-8 |
| user32 | `UnregisterClass` | real | as UnregisterClassW (UTF-16 or UTF-8 name) |
| user32 | `CallWindowProc` | real | calls the window procedure (one kept from SetWindowLongPtr(GWLP_WNDPROC)); a null procedure: DefWindowProc |
| user32 | `CallWindowProcW` | real | as CallWindowProc |
| user32 | `CallWindowProcA` | real | as CallWindowProc |
| user32 | `CreateIconIndirect` | real | an icon or cursor from GdiObjects bitmaps (color with alpha or mask, or a monochrome mask); a WPF Cursor of its handle (CursorInteropHelper.Create) shows it |
| user32 | `GetIconInfo` | real | new 32-bit color and monochrome mask bitmaps of the icon, hot spot |
| user32 | `DestroyCursor` | real | releases a cursor of CreateIconIndirect; succeeds for others |
| user32 | `DestroyIcon` | real | as DestroyCursor |
| user32 | `CopyIcon` | real | a copy of an icon of CreateIconIndirect |
| user32 | `LoadCursor` | real | LoadCursor(NULL, IDC_*): a system cursor handle; module resources do not exist |
| user32 | `LoadCursorW` | real | as LoadCursor |
| user32 | `LoadCursorA` | real | as LoadCursor |
| user32 | `SetCursor` | real | remembers the cursor, returns the previous one (WPF sets the pointer's cursor itself) |
| user32 | `GetCursor` | real | the cursor SetCursor set |
| user32 | `LoadImage` | default (`0`) | fails |
| user32 | `LoadImageW` | default (`0`) | fails |
| user32 | `EnableMenuItem` | default (`-1`) | the menu item does not exist |
| user32 | `GetSystemMenu` | default (`0`) | no system menu |
| user32 | `TrackPopupMenu` | default (`0`) | no menu |
| user32 | `GetScrollPos` | default (`0`) | 0 |
| user32 | `SetScrollPos` | default (`0`) | 0 |
| user32 | `MessageBeep` | real | the platform's system sound for the type (PlatformSounds: MB_ICONHAND, MB_ICONQUESTION, MB_ICONEXCLAMATION, MB_ICONASTERISK, else the default sound); succeeds without a sound where the platform has none |
| user32 | `SetWindowsHookEx` | default (`0x486F0001`) | a hook handle; the hook procedure is not called (AvalonDock installs a WH_CBT hook to follow Win32 focus, which WPF NT windows do not have) |
| user32 | `SetWindowsHookExW` | default (`0x486F0001`) | as SetWindowsHookEx |
| user32 | `SetWindowsHookExA` | default (`0x486F0001`) | as SetWindowsHookEx |
| user32 | `UnhookWindowsHookEx` | default (`1`) | succeeds |
| user32 | `CallNextHookEx` | default (`0`) | no next hook |
| user32 | `CreateCaret` | default (`1`) | succeeds: no system caret (AvalonEdit makes one for accessibility tools and input methods; the text input area comes from ImmSetCompositionWindow) |
| user32 | `SetCaretPos` | default (`1`) | succeeds without a system caret |
| user32 | `DestroyCaret` | default (`1`) | succeeds without a system caret |
| user32 | `ShowCaret` | default (`1`) | succeeds without a system caret |
| user32 | `HideCaret` | default (`1`) | succeeds without a system caret |
| user32 | `SetFocus` | default (`0`) | no previous Win32 focus window; WPF NT windows take the keyboard focus when they are activated |
| user32 | `SetParent` | default (`0`) | fails: no child windows |
| user32 | `RedrawWindow` | default (`1`) | succeeds; WPF NT renders its windows itself |
| user32 | `InvalidateRect` | default (`1`) | succeeds; WPF NT renders its windows itself |
| user32 | `UpdateWindow` | default (`1`) | succeeds; WPF NT renders its windows itself |
| user32 | `AdjustWindowRectEx` | default (`1`) | succeeds and leaves the rectangle as it is (the frame belongs to the window manager) |
| user32 | `RemoveMenu` | default (`1`) | succeeds without a system menu |
| user32 | `DrawMenuBar` | default (`1`) | succeeds without a menu bar |
| user32 | `TrackPopupMenuEx` | default (`0`) | no system menu |
| user32 | `ChangeWindowMessageFilter` | default (`1`) | succeeds |
| user32 | `ChangeWindowMessageFilterEx` | default (`1`) | succeeds |
| user32 | `SetClassLong` | default (`0`) | no window classes |
| user32 | `SetClassLongPtr` | default (`0`) | no window classes |
| user32 | `SetClassLongPtrW` | default (`0`) | no window classes |
| user32 | `UpdateLayeredWindow` | real | a window made with CreateWindowEx takes the position and size and is not shown; other windows fail (WPF NT draws its windows) |
| user32 | `SendInput` | default (`0`) | no input is injected |
| user32 | `BeginDeferWindowPos` | real | a list of window positions (HDWP) |
| user32 | `DeferWindowPos` | real | adds a window's position to the list; an unknown window fails and ends the list |
| user32 | `EndDeferWindowPos` | real | applies the list, one SetWindowPos per entry in order |
| user32 | `SetLayeredWindowAttributes` | real | LWA_ALPHA: the platform window's opacity (IPlatformWindow.SetOpacity); a color key has no effect |
| user32 | `GetLayeredWindowAttributes` | default (`0`) | fails: no attributes to read back |
| user32 | `GetWindowInfo` | real | WINDOWINFO from the window and client rectangles, GetWindowLong's styles, the active state |
| user32 | `SetWindowPlacement` | real | the normal position (a window not minimized or maximized, or one the show command restores), then the show command |
| user32 | `EnableWindow` | real | the platform window's input (IPlatformWindow.SetEnabled); returns whether it was disabled |
| user32 | `GetCapture` | real | the WPF NT window with pointer capture (InputState) |
| user32 | `ReleaseCapture` | real | WPF releases the mouse capture of the window that has it (as after WM_CAPTURECHANGED); succeeds also without a capture |
| user32 | `GetPhysicalCursorPos` | real | as GetCursorPos (device pixels) |
| user32 | `ChildWindowFromPointEx` | real | the window itself for a point in its client area (no child windows) |
| user32 | `FindWindowEx` | real | FindWindow among top-level windows after the given one; no child windows |
| user32 | `FindWindowExW` | real | as FindWindowEx |
| user32 | `FindWindowExA` | real | as FindWindowEx |
| user32 | `SetProp` | real | a window property (by name or atom), kept per window |
| user32 | `SetPropW` | real | as SetProp |
| user32 | `SetPropA` | real | as SetProp |
| user32 | `GetProp` | real | the property's value, 0 when not set |
| user32 | `GetPropW` | real | as GetProp |
| user32 | `GetPropA` | real | as GetProp |
| user32 | `RemoveProp` | real | removes the property and returns its value |
| user32 | `RemovePropW` | real | as RemoveProp |
| user32 | `RemovePropA` | real | as RemoveProp |
| user32 | `GetSysColor` | real | the platform's system color as a COLORREF (ISystemSettings.GetSystemColor) |
| user32 | `IntersectRect` | real | the intersection; FALSE and an empty rectangle when there is none |
| user32 | `UnionRect` | real | the bounding rectangle (empty rectangles are ignored) |
| user32 | `OffsetRect` | real | moves the rectangle |
| user32 | `InflateRect` | real | grows (or shrinks) the rectangle |
| user32 | `PtInRect` | real | the point is inside (right and bottom edges are outside) |
| user32 | `IsRectEmpty` | real | no width or no height |
| user32 | `EqualRect` | real | the same four coordinates |
| user32 | `SetRect` | real | sets the four coordinates |
| user32 | `SetRectEmpty` | real | all zero |
| user32 | `CopyRect` | real | copies the rectangle |
| user32 | `AdjustWindowRect` | default (`1`) | as AdjustWindowRectEx: succeeds and leaves the rectangle as it is |
| user32 | `AllowSetForegroundWindow` | default (`1`) | succeeds: no foreground lock |
| user32 | `AddClipboardFormatListener` | default (`1`) | accepted; WM_CLIPBOARDUPDATE is not sent |
| user32 | `RemoveClipboardFormatListener` | default (`1`) | accepted |
| user32 | `TrackMouseEvent` | default (`1`) | accepted; WM_MOUSELEAVE and WM_MOUSEHOVER are not sent (WPF NT's input goes to WPF directly) |
| user32 | `FillRect` | default (`1`) | succeeds; draws nothing (brushes are not kept, windows are drawn by WPF NT) |
| user32 | `DestroyMenu` | default (`1`) | succeeds: no menus |
| user32 | `InsertMenu` | default (`0`) | fails: no system menu to insert into |
| user32 | `InsertMenuW` | default (`0`) | as InsertMenu |
| user32 | `InsertMenuItem` | default (`0`) | as InsertMenu |
| user32 | `InsertMenuItemW` | default (`0`) | as InsertMenu |
| user32 | `AppendMenu` | default (`0`) | as InsertMenu |
| user32 | `AppendMenuW` | default (`0`) | as InsertMenu |
| user32 | `GetClassLong` | default (`0`) | no class data (window classes keep their procedure only) |
| user32 | `GetClassLongW` | default (`0`) | as GetClassLong |
| user32 | `GetClassLongA` | default (`0`) | as GetClassLong |
| user32 | `GetClassLongPtr` | default (`0`) | as GetClassLong |
| user32 | `GetClassLongPtrW` | default (`0`) | as GetClassLong |
| user32 | `GetClassLongPtrA` | default (`0`) | as GetClassLong |
| user32 | `GetKeyNameText` | default (`0`) | no key name (MapVirtualKey gives no scan codes); callers show the key's own name |
| user32 | `GetKeyNameTextW` | default (`0`) | as GetKeyNameText |
| user32 | `GetKeyNameTextA` | default (`0`) | as GetKeyNameText |
| user32 | `ToUnicode` | default (`0`) | no translation: text input comes from the platform (WPF's TextInput) |
| user32 | `ToUnicodeEx` | default (`0`) | as ToUnicode |
| user32 | `GetShellWindow` | default (`0`) | no shell desktop window |
| user32 | `GetWindowCompositionAttribute` | default (`0`) | fails: no composition attributes |
| shcore | `GetDpiForMonitor` | real | 96 x the screen's scale (effective, angular and raw) |
| shcore | `GetScaleFactorForMonitor` | real | the screen's scale in percent |
| shcore | `SetProcessDpiAwareness` | default (`0`) | S_OK |
| shcore | `GetProcessDpiAwareness` | real | PROCESS_PER_MONITOR_DPI_AWARE |
| gdi32 | `GetDeviceCaps` | real | LOGPIXELSX/Y, HORZRES, VERTRES, DESKTOPHORZRES/VERTRES, HORZSIZE/VERTSIZE, BITSPIXEL, PLANES, VREFRESH |
| gdi32 | `CreateCompatibleDC` | real | a memory device context (pseudo HDC) with a stock 1 x 1 monochrome bitmap |
| gdi32 | `CreateDC` | default (`0`) | fails |
| gdi32 | `DeleteDC` | real | releases a pseudo HDC and its selection |
| gdi32 | `CreateCompatibleBitmap` | real | 32 bits per pixel (monochrome for a memory device context without a bitmap, as GDI) |
| gdi32 | `CreateBitmap` | real | a device-dependent bitmap of 1 or 32 bits per pixel with its initial bits |
| gdi32 | `SelectObject` | real | a bitmap into a memory device context (returns the previous); other objects accepted (a stock object returned) |
| gdi32 | `GetCurrentObject` | real | OBJ_BITMAP: the selected bitmap; others a stock object |
| gdi32 | `BitBlt` | real | between memory device contexts' bitmaps: SRCCOPY, SRCPAINT, SRCAND, SRCINVERT, NOTSRCCOPY, DSTINVERT, BLACKNESS, WHITENESS; window device contexts: no effect |
| gdi32 | `DeleteObject` | real | frees a GdiObjects bitmap (not while selected into a device context); succeeds for other objects |
| gdi32 | `GetObject` | real | a bitmap's BITMAP (or DIBSECTION for a DIB section); other objects 0 |
| gdi32 | `GetObjectW` | real | as GetObject |
| gdi32 | `GetObjectA` | real | as GetObject |
| gdi32 | `GetStockObject` | real | pseudo stock objects (SelectObject accepts them) |
| gdi32 | `CreateRectRgn` | default (`0x0E000001`) | a pseudo region (SetWindowRgn ignores it) |
| gdi32 | `CreateRectRgnIndirect` | default (`0x0E000001`) | a pseudo region |
| gdi32 | `CreateRoundRectRgn` | default (`0x0E000001`) | a pseudo region |
| gdi32 | `CombineRgn` | default (`2`) | SIMPLEREGION: regions are pseudo handles (SetWindowRgn has no effect) |
| gdi32 | `CreateSolidBrush` | default (`0x0E000002`) | a pseudo brush |
| gdi32 | `CreateDIBSection` | real | 1, 24 or 32 bits per pixel (others as 32) in managed native memory, top-down or bottom-up; no file mapping section |
| gdi32 | `GetDIBits` | real | the header (no bits), or the scan lines in 1, 24 or 32 bits |
| gdi32 | `SetDIBits` | real | scan lines into a bitmap |
| dwmapi | `DwmIsCompositionEnabled` | real | TRUE |
| dwmapi | `DwmGetWindowAttribute` | real | DWMWA_EXTENDED_FRAME_BOUNDS (the window rectangle), DWMWA_CLOAKED (0); others E_INVALIDARG |
| dwmapi | `DwmSetWindowAttribute` | default (`0`) | S_OK without effect (dark title bar, corners, backdrop, caption color) |
| dwmapi | `DwmExtendFrameIntoClientArea` | default (`0`) | S_OK without effect |
| dwmapi | `DwmEnableBlurBehindWindow` | default (`0`) | S_OK without effect |
| dwmapi | `DwmFlush` | default (`0`) | S_OK |
| dwmapi | `DwmGetColorizationColor` | default (`0x80004001`) | E_NOTIMPL |
| dwmapi | `DwmDefWindowProc` | default (`0`) | FALSE: the message is not handled by a desktop window manager |
| uxtheme | `SetWindowThemeAttribute` | default (`0`) | S_OK without effect |
| uxtheme | `SetWindowTheme` | default (`0`) | S_OK without effect |
| uxtheme | `IsThemeActive` | default (`1`) | TRUE |
| uxtheme | `IsAppThemed` | default (`1`) | TRUE |
| uxtheme | `GetCurrentThemeName` | real | the Aero visual style (C:\Windows\resources\Themes\Aero\Aero.msstyles, NormalColor, NormalSize), as IsThemeActive says |
| imm32 | `ImmGetContext` | real | the window's input context (Win32Handles), or the one ImmAssociateContext gave it (zero: the input method is disabled for it) |
| imm32 | `ImmReleaseContext` | real | succeeds |
| imm32 | `ImmAssociateContext` | real | associates a context with the window; returns the previous one |
| imm32 | `ImmAssociateContextEx` | real | IACE_DEFAULT restores the window's own context; else associates |
| imm32 | `ImmCreateContext` | real | a new input context |
| imm32 | `ImmDestroyContext` | real | destroys a context of ImmCreateContext |
| imm32 | `ImmGetCompositionStringW` | real | the platform input method's composition (GCS_COMPSTR, GCS_COMPATTR, GCS_COMPCLAUSE, GCS_CURSORPOS) and result (GCS_RESULTSTR, GCS_RESULTCLAUSE), UTF-16 |
| imm32 | `ImmGetCompositionString` | real | as ImmGetCompositionStringA (CharSet.Auto: UTF-8) |
| imm32 | `ImmGetCompositionStringA` | real | as ImmGetCompositionStringW, UTF-8 |
| imm32 | `ImmSetCompositionWindow` | real | CFS_POINT, CFS_FORCE_POSITION, CFS_RECT: the platform's text input area (the input method's preedit and candidates go there) |
| imm32 | `ImmSetCandidateWindow` | real | CFS_CANDIDATEPOS, CFS_EXCLUDE: the platform's text input area |
| imm32 | `ImmNotifyIME` | real | NI_COMPOSITIONSTR: CPS_COMPLETE commits the composition, CPS_CANCEL/CPS_REVERT removes it; other actions succeed |
| imm32 | `ImmGetOpenStatus` | real | the open status set, or open while composing |
| imm32 | `ImmSetOpenStatus` | real | stores the open status |
| imm32 | `ImmGetConversionStatus` | real | the conversion and sentence modes set (0 by default) |
| imm32 | `ImmSetConversionStatus` | real | stores the conversion and sentence modes |
| imm32 | `ImmSetCompositionFont` | real | the line height of the composition window (LOGFONT lfHeight) |
| imm32 | `ImmSetCompositionFontW` | real | as ImmSetCompositionFont |
| imm32 | `ImmSetCompositionFontA` | real | as ImmSetCompositionFont |
| imm32 | `ImmGetDefaultIMEWnd` | default (`0`) | no IME window (the platform's input method has its own) |
| imm32 | `ImmGetCompositionFont` | default (`0`) | fails: no composition font |
| imm32 | `ImmGetCompositionFontW` | default (`0`) | fails: no composition font |
| msctf | `TF_CreateThreadMgr` | real | E_NOTIMPL with a null manager: no Text Services Framework (applications take their IMM32 path) |
| msctf | `TF_GetThreadMgr` | real | as TF_CreateThreadMgr |
| shell32 | `IsUserAnAdmin` | real | the effective user is root (geteuid() == 0) |
| shell32 | `#680` | real | IsUserAnAdmin by ordinal |
| shell32 | `SHAppBarMessage` | default (`0`) | no taskbar information |
| shell32 | `SHParseDisplayName` | default (`0x80004001`) | E_NOTIMPL: no shell namespace (ILSpy's "Open containing folder") |
| shell32 | `SHOpenFolderAndSelectItems` | default (`0x80004001`) | E_NOTIMPL: no shell namespace |
| shell32 | `ILFindLastID` | default (`0`) | no item identifier lists |
| ole32 | `CoTaskMemFree` | default (`0`) | nothing to free: the layer hands out no COM task memory |
| kernel32 | `GetCurrentProcessId` | real | Environment.ProcessId |
| kernel32 | `GetCurrentThreadId` | real | the operating system thread id (gettid, pthread_threadid_np) |
| kernel32 | `QueryPerformanceCounter` | real | Stopwatch.GetTimestamp |
| kernel32 | `QueryPerformanceFrequency` | real | Stopwatch.Frequency |
| kernel32 | `GetTickCount` | real | Environment.TickCount |
| kernel32 | `GetTickCount64` | real | Environment.TickCount64 |
| kernel32 | `GetModuleHandle` | real | as GetModuleHandleA (UTF-8 or UTF-16 by the bytes) |
| kernel32 | `GetModuleHandleA` | real | null: the main module; a layer DLL name: its pseudo module; else zero (ERROR_MOD_NOT_FOUND) |
| kernel32 | `GetModuleHandleW` | real | as GetModuleHandleA |
| kernel32 | `GetModuleHandleExW` | real | as GetModuleHandleA (GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS: the main module) |
| kernel32 | `GetProcAddress` | real | the layer's export of that DLL, else zero (ERROR_PROC_NOT_FOUND): optional-feature probes take their fallback |
| kernel32 | `LoadLibrary` | real | as LoadLibraryA (UTF-8 or UTF-16 by the bytes) |
| kernel32 | `LoadLibraryA` | real | a layer DLL: its pseudo module; else zero (ERROR_MOD_NOT_FOUND) |
| kernel32 | `LoadLibraryW` | real | as LoadLibraryA |
| kernel32 | `LoadLibraryEx` | real | as LoadLibraryA (UTF-8 or UTF-16 by the bytes) |
| kernel32 | `LoadLibraryExA` | real | as LoadLibraryA |
| kernel32 | `LoadLibraryExW` | real | as LoadLibraryA |
| kernel32 | `GetModuleFileName` | real | as GetModuleFileNameA (UTF-8) |
| kernel32 | `GetModuleFileNameA` | real | the main module: the process's executable (Environment.ProcessPath) |
| kernel32 | `GetModuleFileNameW` | real | as GetModuleFileNameA |
| kernel32 | `FreeLibrary` | default (`1`) | succeeds |
| kernel32 | `GetSystemPowerStatus` | real | Linux: /sys/class/power_supply (AC, battery percent); elsewhere AC online |
| kernel32 | `GetConsoleWindow` | default (`0`) | no console window |
| kernel32 | `SetThreadErrorMode` | default (`1`) | succeeds |
| kernel32 | `SetErrorMode` | default (`0`) | the previous mode |
| ntdll | `RtlGetVersion` | real | Windows 10.0.19045 (see docs/COMPATIBILITY.md) |
| advapi32 | `OpenProcessToken` | default (`0`) | fails (no Windows security tokens) |
| gdi32 | `GetPixel` | real | a memory device context's pixel as a COLORREF; CLR_INVALID for a window or the screen |
| msimg32 | `AlphaBlend` | real | between memory device contexts: stretched (nearest pixel), constant alpha and AC_SRC_ALPHA; draws nothing on a window |
| dwmapi | `DwmGetCompositionTimingInfo` | default (`0x80004001`) | E_NOTIMPL: no DWM timing |
| dwmapi | `DwmInvalidateIconicBitmaps` | default (`0`) | S_OK: no taskbar thumbnails |
| dwmapi | `DwmSetIconicThumbnail` | default (`0`) | S_OK: no taskbar thumbnails |
| dwmapi | `DwmSetIconicLivePreviewBitmap` | default (`0`) | S_OK: no taskbar previews |
| uxtheme | `#104` | default (`0`) | RefreshImmersiveColorPolicyState: nothing to refresh |
| uxtheme | `#132` | default (`0`) | ShouldAppsUseDarkMode: FALSE (applications read the theme from the registry: AppsUseLightTheme) |
| uxtheme | `#133` | default (`0`) | AllowDarkModeForWindow: accepted (WPF NT draws the window) |
| uxtheme | `#135` | default (`0`) | AllowDarkModeForApp / SetPreferredAppMode: accepted; the previous mode is Default |
| uxtheme | `#136` | default (`0`) | FlushMenuThemes: nothing to flush |
| uxtheme | `#137` | default (`0`) | IsDarkModeAllowedForWindow: FALSE |
| uxtheme | `#138` | default (`0`) | ShouldSystemUseDarkMode: FALSE |
| shell32 | `Shell_NotifyIcon` | default (`0`) | fails as without a taskbar: no notification area icons |
| shell32 | `Shell_NotifyIconW` | default (`0`) | as Shell_NotifyIcon |
| shell32 | `Shell_NotifyIconA` | default (`0`) | as Shell_NotifyIcon |
| shell32 | `Shell_NotifyIconGetRect` | default (`0x80004005`) | E_FAIL: no notification area |
| shell32 | `CommandLineToArgvW` | default (`0`) | fails (NULL): use Environment.GetCommandLineArgs |
| shell32 | `ExtractIconEx` | default (`0`) | no icons extracted |
| shell32 | `ExtractIconExW` | default (`0`) | as ExtractIconEx |
| shell32 | `ExtractIconExA` | default (`0`) | as ExtractIconEx |
| shell32 | `SHFileOperation` | default (`120`) | ERROR_CALL_NOT_IMPLEMENTED: no shell file operations |
| shell32 | `SHFileOperationW` | default (`120`) | as SHFileOperation |
| shell32 | `SHCreateItemFromParsingName` | default (`0x80004001`) | E_NOTIMPL: no shell namespace |
| shell32 | `SHGetItemFromDataObject` | default (`0x80004001`) | E_NOTIMPL: no shell namespace |
| shell32 | `GetCurrentProcessExplicitAppUserModelID` | default (`0x80004005`) | E_FAIL: none set |
| shell32 | `SetCurrentProcessExplicitAppUserModelID` | default (`0`) | S_OK: accepted (no taskbar grouping) |
| comctl32 | `ImageList_Destroy` | default (`1`) | succeeds: no image lists |
| comctl32 | `InitCommonControlsEx` | default (`1`) | succeeds: no common controls to register |
| comctl32 | `InitCommonControls` | default (`0`) | no common controls to register |
| comctl32 | `SetWindowSubclass` | default (`0`) | fails: subclass a CreateWindowEx window with SetWindowLongPtr(GWLP_WNDPROC), hook a WPF window with HwndSource.AddHook |
| comctl32 | `RemoveWindowSubclass` | default (`0`) | fails: nothing installed |
| comctl32 | `DefSubclassProc` | default (`0`) | no subclass chain |
| comdlg32 | `ChooseColor` | default (`0`) | cancelled: no Win32 common dialogs (WPF's and Windows Forms' dialogs use the platform's) |
| comdlg32 | `ChooseColorW` | default (`0`) | as ChooseColor |
| comdlg32 | `ChooseColorA` | default (`0`) | as ChooseColor |
| comdlg32 | `CommDlgExtendedError` | default (`0`) | no error: the dialog was cancelled |
| ole32 | `PropVariantClear` | default (`0`) | S_OK; frees nothing (nothing here allocates a PROPVARIANT's contents) |
| kernel32 | `CloseHandle` | default (`1`) | succeeds: the layer gives out no kernel handles |
| kernel32 | `LocalFree` | default (`0`) | succeeds (NULL); frees nothing: the layer allocates no local memory |
| kernel32 | `GlobalFree` | default (`0`) | as LocalFree |
| kernel32 | `FindFirstFileW` | default (`-1`) | INVALID_HANDLE_VALUE: no file found (use System.IO) |
| kernel32 | `FindNextFileW` | default (`0`) | no more files |
| kernel32 | `FindClose` | default (`1`) | succeeds |
| kernel32 | `GetCurrentPackageFullName` | default (`15700`) | APPMODEL_ERROR_NO_PACKAGE: the process is not packaged |
| kernel32 | `GetCurrentPackageId` | default (`15700`) | APPMODEL_ERROR_NO_PACKAGE |
| kernel32 | `GetCurrentPackageFamilyName` | default (`15700`) | APPMODEL_ERROR_NO_PACKAGE |
| kernel32 | `OpenProcess` | default (`0`) | fails: no process handles |
| kernel32 | `ReadProcessMemory` | default (`0`) | fails |
| kernel32 | `VirtualAllocEx` | default (`0`) | fails |
| kernel32 | `VirtualFreeEx` | default (`0`) | fails |
| kernel32 | `SetProcessWorkingSetSize` | default (`1`) | accepted without effect |

397 exports: 236 real, 161 defaults.

## Windows Forms

Applications built for Windows reference Microsoft's Windows Forms assemblies: `System.Windows.Forms` (version 4.0.0.0
in references compiled against .NET Framework-era libraries, 6.0.2.0 to 10.0.0.0 for .NET), `System.Windows.Forms.Primitives`,
`System.Drawing.Common`, `System.Drawing`, the design-time assemblies, and WPF applications `WindowsFormsIntegration`.
The runner has the Windows Forms add-on (`addons/winforms`: `make-desktop-runtime.sh` makes it, with winforms-nt and
System.Drawing.Managed taken unchanged from the IceTeaGroup.WinForms-NT and IceTeaGroup.SystemDrawing-NT packages on nuget.org at the version
`eng/WPF-NT/WpfNt.props` pins; [RUNNER.md](RUNNER.md), "Windows Forms add-on"). `wpf-nt` adds its assemblies to the
`Microsoft.WindowsDesktop.App` framework of the application's private .NET root, and those references resolve to
[winforms-nt](https://github.com/iceteagroup/WinForms-NT) (the managed Windows Forms) and System.Drawing.Managed (SDM).
WPF NT never builds winforms-nt itself.

![A Windows-built Windows Forms application on Linux X11: a MessageBox over a form with a MenuStrip, ToolStrip, TabControl, SplitContainer, DataGridView and RichTextBox](images/compat/winformscompatprobe-x11.png)

```sh
eng/WPF-NT/make-desktop-runtime.sh                       # addons/winforms from the IceTeaGroup.WinForms-NT package (nuget.org)
artifacts/desktop-runtime/linux-x64/wpf-nt MyWinFormsApp.dll
```

### What the add-on carries

| Assembly in the add-on (and, at run time, in the framework) | What it is |
|---|---|
| `System.Windows.Forms` 1.0.0.0 | winforms-nt itself, the `lib/net10.0/System.Windows.Forms.dll` of the IceTeaGroup.WinForms-NT package, unchanged. Applications reference 4.0.0.0 to 10.0.0.0, which the default binder does not bind to 1.0.0.0: the runtime's startup hook (`WpfNt.Win32Compat`, `WindowsFormsActivation.OnResolving`) answers those references with it. |
| `System.Drawing.Managed` | SDM, the System.Drawing winforms-nt draws with: `lib/net10.0` of the IceTeaGroup.SystemDrawing-NT package the IceTeaGroup.WinForms-NT package depends on. |
| `WindowsFormsIntegration` 10.0.0.0 | WPF NT's WPF/WinForms bridge (docs/INTEROP.md), built against the runtime's prebuilt and the IceTeaGroup.WinForms-NT package. |
| `Microsoft.Web.WebView2.WinForms` | WPF NT's WebView2 control for Windows Forms (docs/WEBVIEW.md), compiled against the IceTeaGroup.WinForms-NT package (the WPF and Core stand-ins are in the runtime in any case). |
| Facades (below) | Microsoft's identities, type forwarders to winforms-nt and SDM. |

Microsoft's `System.Drawing.Common` (which the runtime has, from WPF NT's application targets) is **replaced** by the
add-on's facade forwarding to SDM (in the merged framework folder an add-on's file takes the place of the runtime's
of the same name): a Windows Forms application passes `[System.Drawing.Common]System.Drawing.Font`, `Image`,
`Bitmap`, `Graphics` to winforms-nt members whose signatures use SDM's types, and the names only match when the
reference resolves to SDM (Microsoft's GDI+ types do not work outside Windows anyway). WPF NT's own references to
System.Drawing.Common (PresentationCore's clipboard helpers, SDM's conversion paths) then see SDM's types too.
`Accessibility` and `Microsoft.Win32.SystemEvents` stay Microsoft's (they are in the prebuilt already).

### The facades

`eng/WPF-NT/tools/WinFormsFacades` (run by `make-desktop-runtime.sh`) reads Microsoft's reference assemblies
(`Microsoft.WindowsDesktop.App.Ref` 10.0.15 from the NuGet cache, metadata only) and writes, for each assembly below, an
assembly with the same name, version and public key whose only content is type forwarders (ExportedType rows): every
public type of Microsoft's assembly that winforms-nt or SDM defines publicly is forwarded there; a type Microsoft's
assembly forwards elsewhere (`System.Drawing.Color` to `System.Drawing.Primitives`) keeps that forwarder; a type neither
has is left out (an application that uses it gets a `TypeLoadException` when that code runs). The facades are not
strong-name signed (.NET does not check signatures) and have the file version 10.0.65000.0, above Microsoft's, so the
host keeps them over an application-local copy of Microsoft's assembly with the same assembly version. The tool writes
a report of the forwarded and missing types (`<runtime>/doc/winforms-facades.md`). With winforms-nt `67669a6`:

| Facade | Version | Public key token | Forwarded to winforms-nt/SDM | Kept forwarders | Missing types |
|---|---|---|---|---|---|
| System.Windows.Forms.Primitives | 10.0.0.0 | b77a5c561934e089 | 15 (`Padding`, `Message`, `HighDpiMode`, `IWin32Window`, ...) | 0 | 0 |
| System.Drawing.Common | 10.0.0.0 | cc7b13ffcd2ddd51 | 140 | 10 | 33 |
| System.Drawing | 10.0.0.0 | b03f5f7f11d50a3a | 145 | 16 | 16 |
| System.Windows.Forms.Design | 10.0.0.0 | b77a5c561934e089 | 7 | 0 | 123 |
| System.Windows.Forms.Design.Editors | 10.0.0.0 | b03f5f7f11d50a3a | 6 | 0 | 12 |
| System.Design | 10.0.0.0 | b03f5f7f11d50a3a | 7 | 0 | 178 |
| System.Drawing.Design | 10.0.0.0 | b03f5f7f11d50a3a | 2 | 0 | 7 |

How the references bind: the framework's assemblies are on the default load context's trusted list, and the runtime
binds such an assembly by simple name when its version is at least the referenced one; the public key token of the
reference is not compared (winforms-nt's unsigned `System.Windows.Forms` satisfies references with Microsoft's token
`b77a5c561934e089`, verified by WinFormsCompatProbe). One version therefore serves references from 4.0.0.0 to 10.0.0.0.
`System.Drawing` 10.0.0.0 also wins over the 4.0.0.0 facade of `Microsoft.NETCore.App` (the host keeps the higher
version of an assembly that two frameworks carry). Not covered: `Microsoft.VisualBasic.Forms`; satellite resources of
winforms-nt (its texts are English in the runtime); `System.Windows.Forms.DataVisualization`, which is not part of
Microsoft's framework either (applications ship it, LINQPad its own copy, and its references to Windows Forms resolve
through the runtime).

`WinFormsFacades --target <winforms-nt dll> --target <SDM dll> --audit <app.dll>...` lists, for any application
assembly, the Windows Forms and System.Drawing types and members it references (TypeRef and MemberRef rows, by name
and signature) that winforms-nt and SDM lack: what would fail at run time with `TypeLoadException` or
`MissingMethodException`.

### Forms as WPF NT windows

A Windows Forms application never loads WPF, so WPF NT's own hook for winforms-nt (docs/INTEROP.md, "Applications")
does not run. The runtime's startup hook (`WpfNt.Win32Compat`, `WindowsFormsActivation`) watches for winforms-nt's
assembly and, when it is loaded, asks the bridge to install itself on the loading thread
(`WinFormsBridge.TryEnableForWindowsFormsApplication`, which makes that thread a WPF dispatcher thread; it declines when
a WPF `Application` exists, whose hook then decides, or when winforms-nt already chose a platform). `Application.Run(form)`,
`ShowDialog` and `MessageBox.Show` then run winforms-nt's loop, which waits in WPF's loop
(`BridgePlatform.ProcessEvents`): forms are WPF NT windows, drawn, moved and closed through WPF NT on X11, macOS and
headless. Off on Windows and with the AppContext switch `WpfNt.WindowsForms.DisableAutomaticBridge`;
`WPFNT_WIN32COMPAT_TRACE=1` logs the activation.

The bridge's wait used to end at every dispatcher idle: as the outermost loop of an application (or a long modal
loop) that was a busy loop in which the X11 input was never read (100 % CPU, no clicks or keys). A wait now ends only
when winforms-nt has work, a dispatcher operation ran, input was forwarded, or `Wakeup` was called; a winforms-nt
loop that still has work lets WPF process the input and work already queued without waiting
(`ModalLoop_WhenIdle_WaitsInsteadOfSpinning` in the interop tests).

### WinFormsCompatProbe

`tests/WPF-NT/Apps/WinFormsCompatProbe` is a Windows Forms application built as on Windows (`net10.0-windows`,
`UseWindowsForms`, Microsoft's reference assemblies, `ApplicationConfiguration`-style startup): a form written as the
designer writes one, with a `MenuStrip`, a `ToolStrip` (an image drawn with `Graphics` at run time), a `TabControl`, a
`SplitContainer`, a `DataGridView` bound to a `BindingList`, a `RichTextBox` and a `StatusStrip`. It checks 23 things
(winforms-nt behind the name `System.Windows.Forms`, the bridge as its platform, SDM behind `System.Drawing.Bitmap`,
the Primitives facade, grid rows, columns, values, formatting and the list's changes, tabs, the splitter, rich text
with RTF, menu and toolbar items, the clipboard, a modal `MessageBox` answered by a timer, `Form.DrawToBitmap` and
`Bitmap.Save`) and exits with the number of failures:

```sh
dotnet build tests/WPF-NT/Apps/WinFormsCompatProbe -c Release
WPFNT_PLATFORM=Headless artifacts/desktop-runtime/linux-x64/wpf-nt \
  artifacts/bin/WinFormsCompatProbe/Release/net10.0-windows/WinFormsCompatProbe.dll shot form.png
```

Results on Linux x64: 23/23 headless and 23/23 on X11 (Xvfb, openbox). On X11 the menu opens with a click, typing
edits a grid cell (Enter commits), and the close button ends `Application.Run`; the idle application uses no CPU.
Arguments: `keep` leaves the form open, `interactive` skips the checks, `shot <file>` saves the form's picture,
`dialog-delay <ms>` keeps the message box open longer.

| | |
|---|---|
| ![The File menu of the probe open on X11](images/compat/winformscompatprobe-x11-menu.png) | ![The probe's form drawn by Form.DrawToBitmap headless](images/compat/winformscompatprobe-headless.png) |
| X11 (`interactive`): a click opens the `MenuStrip`'s drop-down, a WPF NT popup | Headless: `Form.DrawToBitmap` into a `System.Drawing.Bitmap` (SDM through the facade), saved as PNG |

### Gaps in winforms-nt for Windows-built applications

winforms-nt is not changed here (it is a separate, read-only repository); these are the gaps found, for its owner.

1. **Assembly version.** winforms-nt's `System.Windows.Forms` is version 1.0.0.0; references from applications are
   4.0.0.0 to 10.0.0.0. Worked around by a `Resolving` handler of the runtime's startup hook (WinForms-NT's own
   runner uses an `AssemblyLoadContext` for the same reason); winforms-nt could declare 10.0.0.0 (or the .NET version
   it follows) itself.
2. **Static audit of LINQPad 9.12.5** (`WinFormsFacades --audit`, metadata only) against winforms-nt `67669a6` and its SDM:
   - `LINQPad.Runtime.UI.dll` (the results grid and its tool strips): 173 Windows Forms/System.Drawing types and 617
     members referenced, all present except **`System.Drawing.Graphics.FromHwnd(IntPtr)`** (SDM has no
     `FromHwnd`; the code path that uses it throws `MissingMethodException`). DataGridView, ToolStrip renderers
     (`ToolStripProfessionalRenderer`, `ToolStripRenderEventArgs`...) and `TextRenderer` members it uses all exist.
   - `LINQPad.Windows.Forms.DataVisualization.dll` (LINQPad's charts): 141 types and 511 members; missing are
     design-time only: the types `ControlDesigner`, `ComponentDesigner`, `CodeDomSerializer`, `CodeDomSerializerBase`,
     `ArrayEditor`, and `CollectionEditor.CreateCollectionForm()`, `SetItems(object, object[])`, `ShowHelp()`,
     `Context`, `HelpTopic` (winforms-nt's `CollectionEditor` has another shape).
   - `LINQPad.GUI.dll` (48 types, 151 members) and `LINQPad.ScriptHost.dll`: nothing missing.
   At run time LINQPad's main window uses Windows Forms for its results panels only: `LINQPad.UI.ResultsWebBrowser`
   and `OutputWebBrowser`, subclasses of `System.Windows.Forms.WebBrowser`, each in a `WindowsFormsHost` (the "data
   grid" of "Results to Data Grids" is a WPF `DataGrid`, see "LINQPad"). The `DataGridView` code of
   `LINQPad.Runtime.UI` was not reached in these sessions.
3. **System.Drawing.Common types SDM lacks** (33): `Imaging.Effects.*` (all 23 GDI+ effects), `Imaging.CachedBitmap`,
   `ColorMode`, `DitherType`, `PaletteFlags`, `PaletteType`, `Interop.LOGFONT`, `StringUnit`,
   `BitmapSuffixInSameAssemblyAttribute`, `BitmapSuffixInSatelliteAssemblyAttribute`, `Design.CategoryNameCollection`.
4. **Design-time assemblies**: of `System.Windows.Forms.Design` (130 types), `System.Design` (185) and
   `System.Windows.Forms.Design.Editors` (18), winforms-nt has 7, 7 and 6 (its designer support lives in the separate
   WinForms-NT designer). Applications only touch these at design time or through `[Editor]`/`[Designer]` attributes
   (by name, resolved when a designer or a `PropertyGrid` asks).
5. **Satellite resources**: winforms-nt's translations are satellite assemblies next to it; the runtime's deps.json
   does not list them, so Windows Forms texts are English in the runtime.
6. **Window edges**: forms shown as WPF NT windows on X11 have a light band of a few pixels along the right and bottom
   edges outside winforms-nt's frame (seen in the screenshots; not investigated).
7. **`WebBrowser` without an engine** (`Controls/WebBrowser/WebBrowser.NT.cs`, `OnPaint`): the control fills itself
   with `SystemColors.Window` and draws `NTNoEngineText` ("Web content is not available on this platform") when
   `IPlatform.CreateWebView` returns null. That text read like a message of the application (it was taken for
   LINQPad's), and in an application with a dark theme of its own (LINQPad does not call
   `Application.SetColorMode`; `Application.ColorMode` stays `Classic`) the panel is a white rectangle. The bridge now
   returns a web view (below), so this shows only where the platform has no web engine; the placeholder could name
   winforms-nt and use the control's `BackColor`.
8. **Synchronous script calls** (`IPlatformWebView` remarks, `window.__wfntSendSync`): the bridge's web view defines
   `__wfntPostMessage` and delivers `PostWebMessage`, but has no synchronous channel from the page to the host
   (WebKitGTK's script messages are asynchronous), so `ObjectForScripting` members called by a page that needs their
   return value get none. LINQPad's results pages work without it (collapsing and expanding a table with a click and
   scrolling with the wheel were tried).
9. **Small text** (`NT/NTTextRendering.cs`, `Apply`): outside Win32 winforms-nt draws text up to 16 px per em with
   `TextRenderingHint.AntiAliasGridFit` (every glyph starts on a whole pixel, `FractionalGridFitAdvances`), with the
   font it finds for "Segoe UI" (its bundled Selawik here). Next to WPF NT's text (DirectWrite's natural mode with ideal
   advances) the two renderings differ in weight and spacing; `WINFORMS_NT_TEXT_HINT=AntiAlias` or the AppContext
   switch `System.Windows.Forms.NT.TextRenderingHint` changes winforms-nt's side. Nothing in LINQPad's main window is
   drawn by winforms-nt any more once the web view shows (the results grid is WPF), so this was not pursued.

### Web views for winforms-nt's controls

winforms-nt asks its platform for a web engine view (`IPlatform.CreateWebView`, `IPlatformOffscreenWebView`) for its
`WebBrowser` control. The bridge (`BridgePlatform.CreateWebView`) answers with WPF NT's web engine (docs/WEBVIEW.md):
`Microsoft.Web.WebView2.WinForms.WinFormsNtWebViews.Create`, found by name in WPF NT's
`Microsoft.Web.WebView2.WinForms` (part of the Windows Forms add-on), wraps a
`CoreWebView2Controller` as winforms-nt's offscreen view: winforms-nt paints the engine's frames in the control
(`PaintFrame`) and forwards the control's mouse, wheel and keyboard input; navigation, `DocumentText`, the document
events, scripts and winforms-nt's script bridge (`__wfntPostMessage`, `PostWebMessage`) map to the engine. Only
frame-presenting engines (WebKitGTK, the headless engine) are used; elsewhere, without the assembly, or with the
AppContext switch `WpfNt.WindowsForms.DisableWebViews` the control paints winforms-nt's placeholder as before.
Test: `WebBrowserTests` in the interop tests.

## LINQPad

LINQPad 9 (the portable zip from linqpad.net, unmodified) is the first application this is measured with.

**Status (Linux x64, X11 with openbox under Xvfb): LINQPad 9.12.5 runs queries (F5).** It reaches its main window
and editor (syntax colouring, bracket matching), starts its query processes (`LINQPad.ScriptHost`, a Windows .NET
executable it extracts, runs with `dotnet` through the layer: "Windows .NET executables" above), compiles and runs the
query in them and receives the result: "Script successful", the query process's PID in the status bar. Its rich
**HTML results** (the default Results panel: nested tables, `Util.Dif`'s red and green differences, the column
menus) render, in LINQPad's light and dark themes, and so do results in data grids (**Results to Data Grids**, the
grid button left of "Language": LINQPad's WPF data grid). Its built-in samples open from the Samples tree as tabs of
their own, and the demo database's connection populates (LINQPad downloads its EF Core driver from NuGet) and shows
its tables, columns and associations. **Queries over a database connection run**: `Albums.Take(10)` with the
built-in "Demo database (SQLite)" ten times in a row in one session ("Script successful", 0.46 s the first time, 2 to
15 ms after that), six of six fresh sessions through their first query, the same query with Results to Data Grids,
and `Enumerable.Range(0, 400).Select(i => Tracks.Count(t => t.TrackId > i)).Sum()` (400 SQL queries; 1321400). For such a
query the other result tabs show: **λ** the expression tree as method calls (`DbSet<Album>()` `.Take(10)`), **SQL**
the statement EF Core sent (`-- Region Parameters`, `-- @p='10'`, `SELECT "a"."AlbumId", "a"."ArtistId", "a"."Title"
FROM "Album" AS "a" LIMIT @p`, `GO`, with the "Analyze SQL" menu), **IL+Native** three columns: the query as C# 1.0
(`Extensions.Dump (Queryable.Take<Album> ((IQueryable<Album>)Albums, 10));`), its IL (`IL_0000 nop` to `IL_0014 ret`)
and the x64 code the JIT made of it (`L0000 push rbp` ...), with the "Show C# 1" and "Show Native Disassembly"
switches.

![LINQPad 9, dark: a query over the demo database with its HTML results](images/compat/linqpad9-dark-database.png)

![LINQPad 9 in its dark theme on WPF NT: the demo database's tables, the Samples tree, the built-in sample "Dumping the difference between two objects (Util.Dif)" run with F5, its HTML results](images/compat/linqpad9-dark-samples.png)

| | |
|---|---|
| ![LINQPad 9, dark: a query over the demo database in the editor](images/compat/linqpad9-dark-editor.png) | ![LINQPad 9, dark: results in data grids](images/compat/linqpad9-dark-grid.png) |
| Dark: a second script tab with the demo database as its connection | Dark: Results to Data Grids (LINQPad's WPF data grid) |
| ![LINQPad 9, light: HTML results](images/compat/linqpad9-f5-query.png) | ![LINQPad 9, light: results in data grids](images/compat/linqpad9-f5-grid.png) |
| Light: the HTML Results panel | Light: Results to Data Grids |

How the HTML results get there: LINQPad shows them in a Windows Forms `WebBrowser` (`LINQPad.UI.ResultsWebBrowser`,
a subclass of `System.Windows.Forms.WebBrowser`, in a `WindowsFormsHost`), not in its WebView2 control. Observed, not
read from its code: `WebView2Util.InitBrowserEngine` runs in the main window's constructor (the stack at the moment
`Microsoft.Web.WebView2.Core` is loaded), LINQPad lists `~/.local/share/LINQPad/WebView2` and probes
`<Program Files (x86)>/Microsoft/EdgeWebView/Application` (`Environment.GetFolderPath` is empty off Windows, so the
probe lands in LINQPad's own folder), makes no call on WPF NT's WebView2 stand-in (`WPFNT_WEBVIEW_TRACE=1` logs
nothing), reads no registry key and loads no native loader; a folder with that name and a `msedgewebview2.exe` in it
changes nothing. It then creates the `WebBrowser` control, the path it has for machines without the WebView2 runtime.
The earlier text here said the panel's "Web content is not available on this platform" was LINQPad's own decision;
it was winforms-nt's placeholder for a `WebBrowser` on a platform without a web engine. The bridge now gives
winforms-nt's `WebBrowser` WPF NT's web engine ("Web views for winforms-nt's controls" above), so the page LINQPad
writes for that control is drawn by WebKitGTK; LINQPad's stylesheet follows its theme.

Known issues:

- Fixed: **queries with a database connection crashed the GUI** (five of five with the demo database): a
  segmentation fault on a thread pool thread inside the .NET runtime's data access library. LINQPad reads the stacks
  of its running query process with ClrMD without stopping it (`LINQPad.UI.ProcessTracker`, from
  `QueryControl.CheckCurrentExecution`: the first-chance log's stack of ClrMD's start), and the library faults on
  memory that changes under it; on Windows it catches that itself. The layer now turns the fault into a failed call
  ("In-process ClrMD" above, with the stack and the cause).
- With WebKitGTK in the process, JavaScriptCore's signal handlers came before .NET's: the first query ended the GUI
  ("stack smashing detected", or a crash inside `libjavascriptcoregtk`). WPF NT's WebKitGTK engine now starts
  JavaScriptCore without them (WEBVIEW.md, "Signals").

### Layout, text and theme

Found looking at LINQPad's window on X11 (the visual tree read through WPF's public API from a startup hook):

- **The window was 800 x 600.** LINQPad's main window sets no size; on Windows it gets Win32's default
  (`CW_USEDEFAULT`: three quarters of the work area), on WPF NT it got 800 x 600. In that width the results tool bar
  (a `DockPanel`: buttons docked right in a horizontal `StackPanel`, 343 units with the "Activate Autocompletion"
  link, and the result tabs in a `WrapPanel` in what is left) has 48 units for the tabs, so WPF's `WrapPanel` puts one
  tab per row and cuts each to 48 units ("IEnume", "IL+Nati"); "Connection" and "8 rows" are cut the same way (their
  `TextBlock`s are measured with the full width, 67 and 35 units, and arranged in less). That is WPF's layout for the
  width, not a measuring error: the same tree in a wide window is one row. The desktop runtime now gives such
  windows Win32's default size (`WpfNt.Window.DefaultSizeFromWorkArea`, "The desktop runtime"): 1440 x 810 on a
  1920 x 1080 screen. On a small screen (1280 x 900: 960 x 675) the tabs still take more than one row, as LINQPad
  lays them out for that width.
- **The results grid is WPF, and its font is Verdana.** "Results to Data Grids" shows
  `LINQPad.UI.RemoteGrid.GridControl`, a WPF `DataGrid` (Actipro's), not a winforms-nt `DataGridView`: its cells are
  `TextBlock`s with `FontFamily` Verdana, 12 px. Verdana is not installed on Linux, and the substitutes for it were the
  Arial-metric fonts (Liberation Sans): a sixth narrower than Verdana, with the tight spacing Arial has at 12 px
  ("Item 1" 33 units wide instead of 40). WPF NT now draws Verdana with DejaVu Sans (or Bitstream Vera Sans), which
  has Verdana's proportions (39 units). The rest of LINQPad's window asks for Segoe UI and gets Liberation Sans, as
  before; text is rasterized as WPF does (FIDELITY.md), so with the same font it would look the same on Windows.
- **Underlined access keys are LINQPad's.** "Language", ".NET", "Connection" and the result tabs are `TextBlock`s
  whose inlines LINQPad builds itself: a `Run` with a local `TextDecorations.Underline` for the key, not WPF's
  `AccessText`; pressing Alt changes nothing in them. WPF NT's own access keys follow the keyboard:
  `SystemParameters.KeyboardCues` is false and `AccessText` underlines its key only once the keyboard asks (Alt, or a
  window opened from the keyboard), as on Windows.
- **Dark theme** (LINQPad's "Dark" switch in the status bar; it is LINQPad's own theme, it asks the system nothing:
  no registry read, no `DwmSetWindowAttribute` in the layer's trace): the window, tool bars, the editor, trees, the
  data grid, combo box and context menu popups, tooltips, scroll bars and the HTML results follow it. Not themed:
  the window frame (on X11 the window manager draws it; openbox's light title bar in the screenshots), and before
  the web view the white `WebBrowser` placeholder. winforms-nt gets no dark signal and needs none here
  (`Application.ColorMode` is `Classic`; LINQPad colours what it shows).
- Also seen: with the "IL+Native" tab working, a click on "Dark" changed the switch at once and the colours seconds
  later; λ and SQL are empty for LINQ to Objects (for a database query they are not: see the status above); the
  Syntax tab's tree and property grid work.
- A message box that opened under another one ("Claude Code is installed on this machine", behind the question
  about reference assemblies at the first start) did not react to clicks on its buttons after the first one was
  answered; the window manager's close button closed it. Not looked into yet.

Tests: `WindowsApplicationLayoutTests` in the modern tests (the default size with and without the switch, Verdana's
substitute, the tool bar's `DockPanel` and `WrapPanel` at both widths, `AccessText` with and without Alt).

In the editor (Actipro `SyntaxEditor`), typing, syntax colouring, bracket matching, selection with the keyboard and the pointer, and
focus changes between the panes work; its `(HwndSource)PresentationSource.FromVisual(...)` cast, which threw an
`InvalidCastException` in an error dialog before phase 2, now succeeds. Input method composition works with IBus
(pinyin through XIM): the composition is shown in place at the caret (Actipro positions it with
`ImmSetCompositionWindow`, which becomes the platform's text input area) and committed once. The calls the editor
makes on the way (`WPFNT_WIN32COMPAT_TRACE=1`): `ImmGetContext`/`ImmReleaseContext`, `ImmAssociateContext`,
`ImmSetCompositionWindow`, `ImmGetCompositionStringW`, `ImmNotifyIME`, msctf `TF_CreateThreadMgr` (E_NOTIMPL: it takes
its IMM32 path).

Autocompletion lists were not seen: Ctrl+Space opens LINQPad's "Activate Paid Features" dialog (autocompletion is a
paid feature of LINQPad 9).

![LINQPad 9 main window on WPF NT](images/compat/linqpad9-main-window.png)
![LINQPad 9 editor on WPF NT](images/compat/linqpad9-editor.png)
![LINQPad 9 editor: selection and bracket matching](images/compat/linqpad9-editor-selection.png)
![LINQPad 9 editor: an IBus pinyin composition in place](images/compat/linqpad9-ime-composition.png)

```sh
eng/WPF-NT/make-desktop-runtime.sh                       # once
tests/WPF-NT/Compat/LinqPad/run-linqpad.sh ~/LINQPad9    # the folder of the unzipped LINQPad9.zip
```

`run-linqpad.sh` is a LINQPad-specific workaround until LINQPad has a Linux launch path, not part of WPF NT. LINQPad's
zip contains Windows launchers (`LINQPad9-x64.exe`) that host .NET themselves and resolve the assemblies LINQPad ships
compressed inside `LINQPad.Runtime.dll`; there is no `runtimeconfig.json`. The script therefore runs
`wpf-nt run --runtimeconfig <generated> --startup-hook LinqPadLaunchHelper.dll LINQPad.GUI.dll`, where the runtimeconfig
asks for `Microsoft.WindowsDesktop.App` 8.0 rolling forward (`LatestMajor`) and `LinqPadLaunchHelper` stands in for the
launcher (`LPNT_LOG` logs it, `LPNT_FIRST_CHANCE=1` logs every exception and, for a "member not found", the assemblies
loaded twice; `LPNT_LOG_LOADS=1` logs every assembly load with its load context). It does what a host of LINQPad
does through LINQPad's public loader API
(`LINQPad.Loader.RuntimeAssemblyServices`: `ConfigureForGuiDefaultALC()` once, then `ResolveAssembly(name, version)`
for each assembly the default load context does not find), called by reflection; LINQPad itself is not changed. An
earlier version of the helper inflated the embedded assemblies itself: the GUI then had one copy of `NuGet.Versioning`
and LINQPad's compilation load context another, and F5 failed with `MissingFieldException:
LINQPad.FrameworkResolver.ParsedNetCoreVersion` (a field typed with `NuGetVersion` of the other copy).
Windows Forms comes from the runtime (see "Windows Forms"; make the runtime with winforms-nt): LINQPad loads
`System.Windows.Forms` (winforms-nt), the `System.Windows.Forms.Primitives` facade, System.Drawing.Managed and
`WindowsFormsIntegration` from it. The phase-3 stopgaps of `run-linqpad.sh` (winforms-nt from `WINFORMS_NT` through the
helper, the generated `WinFormsFacade`, `WinFormsPrimitivesFacade`, a `WindowsFormsIntegration` build) are gone.

The earlier stopgaps are gone: the empty Ribbon assembly (WPF NT ships `System.Windows.Controls.Ribbon`) and
`WPFNT_WIN32COMPAT_WPF=1` (WPF NT no longer makes Win32 calls of its own outside Windows; the switch stays in the layer
as a diagnostic, and the trace marks such calls "WPF NT: a Win32 call WPF NT has not replaced").

The Win32 calls LINQPad makes on the way to the main window (`WPFNT_WIN32COMPAT_TRACE=1`): `MonitorFromPoint` and
`GetDpiForMonitor` (window placement), `IsUserAnAdmin` by ordinal (`shell32` #680), `GetModuleHandle` +
`GetProcAddress` (a probe that gets null and takes its fallback), `LoadImage` (default), and the `ntdll`
`wine_get_version` probe (not exported, so LINQPad does not take WPF NT for Wine). Running as root (as in this
container) `IsUserAnAdmin` is TRUE; `WPFNT_WIN32COMPAT_ADMIN=0` reports a normal user. On its first start LINQPad
unpacks about 1.6 GB (its query hosts and reference assemblies) into `~/.local/share/LINQPad`.

Next for LINQPad: a launch path that needs no helper.
Windows Forms in LINQPad's main window (its results panels, `WebBrowser` controls in `WindowsFormsHost`s) is
winforms-nt from the runtime, without any Windows Forms stopgap in `run-linqpad.sh` (the GUI process maps
`System.Windows.Forms` (winforms-nt), the `System.Windows.Forms.Primitives` facade, System.Drawing.Managed,
`WindowsFormsIntegration` and `Microsoft.Web.WebView2.WinForms` from the runtime's framework folder). The API
`LINQPad.Runtime.UI` references is present in winforms-nt except `Graphics.FromHwnd` (see "Gaps in winforms-nt").

## ILSpy

ILSpy 10.1.1 (github.com/icsharpcode/ILSpy, MIT; tag `v10.1.1`, commit `1377eb6e`: AvalonDock, AvalonEdit, TomsToolbox,
DataGridExtensions) runs unmodified on the desktop runtime, with `wpf-nt` alone: no launch helper, no generated
runtimeconfig. Its own `ILSpy.runtimeconfig.json` asks for `Microsoft.WindowsDesktop.App` 10.0.0, which the runtime
provides.

**What was run** (Linux x64, X11 with openbox under Xvfb, pointer and keyboard input through xdotool):

- **The official release**: `ILSpy_binaries_10.1.1.8388-x64.zip` of the release `v10.1.1`
  (`https://github.com/icsharpcode/ILSpy/releases/download/v10.1.1/ILSpy_binaries_10.1.1.8388-x64.zip`, 4,113,557 bytes,
  SHA-256 `24b02fbc306948c1163ec6ed0cd1c1f720a54d100eb22d356547c9245c1b73d5`), unpacked and started with
  `wpf-nt run ILSpy.dll`; and once more from a `wpf-nt` installed from the packed archive into an empty home folder,
  with the add-on installed by `install.sh --addon` (winforms-nt 5f38984; [RUNNER.md](RUNNER.md), "Verified
  applications"). The zip is the framework-dependent application itself, 36 files: `ILSpy.dll`, the Windows
  apphost `ILSpy.exe` (not used), `ILSpy.runtimeconfig.json`, the decompiler libraries, AvalonDock, AvalonEdit,
  TomsToolbox, and the ReadyToRun and BAML plug-ins. Its About page reports `10.1.1.8388+1377eb6e...` and the .NET
  runtime it found. `run-ilspy.sh --release` verifies that hash before it unpacks anything (a local copy of the zip:
  `ILSPY_ZIP=<file>`). The runtime carried winforms-nt 0be74a7, then built from source (the add-on now takes the IceTeaGroup.WinForms-NT package).
- **The same tag built here as on Windows**, with `Microsoft.NET.Sdk` against Microsoft's reference assemblies and
  without WPF NT (`run-ilspy.sh --source`), run earlier with an older winforms-nt build.

![The official ILSpy 10.1.1 release on the WPF NT desktop runtime: its Dark theme, the assembly tree and a decompiled type](images/compat/ilspy-release-dark.png)

![ILSpy 10.1.1 built for Windows on the WPF NT desktop runtime: its Dark theme, the assembly tree and a decompiled method](images/compat/ilspy-windows-build-dark.png)

```sh
eng/WPF-NT/make-desktop-runtime.sh                        # once (with the Windows Forms add-on ILSpy needs)
tests/WPF-NT/Compat/ILSpy/run-ilspy.sh --release          # the official release zip (downloaded, or ILSPY_ZIP=<file>), or
tests/WPF-NT/Compat/ILSpy/run-ilspy.sh --source           # the tag built as on Windows (needs pwsh), or
artifacts/desktop-runtime/linux-x64/wpf-nt ~/ILSpy/ILSpy.dll     # an unpacked release
```

Verified with the official release: the main window with its AvalonDock layout and the default assembly list (the
.NET and Windows Desktop assemblies of the runtime ILSpy runs on); the Dark theme switched from View, Theme; the
assembly tree with its icons, expanded to a namespace, a type and its members; a type and a method decompiled to C#
with syntax colouring and folding; the rich tooltip over a type name; hyperlink navigation into another assembly
(`IEnumerator<T>` in System.Private.CoreLib) and back with Alt+Left; the toolbar's tooltips; the search pane (typed
text, results, a double click on a result); the search pane floated from its menu (without the window manager's
frame, owned by the main window), moved by its own title bar and docked again from its menu; the Options dialog
(Decompiler, Display, Misc and the ReadyToRun plug-in's page); Help, About as a document tab; File, Exit (exit code 0)
and the window's close button end the process. The session is saved on exit and restored at the next start: the
theme, the selected tree node and its decompiled view, the dock layout, the window's bounds and its maximized state
(maximized with the window manager's button, it starts maximized and goes back to the saved bounds).

Nothing differed from what was verified with the Windows build made from source, and the layer's trace
(`WPFNT_WIN32COMPAT_TRACE=1`) shows only calls it answers (AvalonDock's `SetWindowsHookEx`, the message windows of
`RegisterClassEx`/`CreateWindowEx`, carets, `dwmapi` and `uxtheme` defaults). One thing was fixed in WPF NT for it, which the source build had too:

- **`Window.RestoreBounds`** was always empty outside Windows. ILSpy saves it when it closes
  (`<WindowBounds>Empty</WindowBounds>` in `~/.config/ICSharpCode/ILSpy.xml`) and came back at its default
  750 x 550 every time. The platform window's host now reports the window's bounds while it is Normal and the bounds
  it goes back to while it is maximized or minimized, also when the window manager maximized it (which resizes the
  window before it reports the state). Test: `WpfNtCoreTests.RestoreBounds_AreTheNormalBounds_AlsoWhileMaximized`.

Observed and left as it is: with no node selected (a first start, which shows the About page), the first click on a
tree node activates the Assemblies pane without selecting the node; the next click selects. The stack at that moment
is the application's: `ListBoxItem.Focus()` raises `GotKeyboardFocus`, AvalonDock activates the pane, and ILSpy's
`AssemblyListPane.OnPropertyChanged` answers the activation by focusing the tree itself, so the item's `Focus()`
returns false and WPF's `ListBoxItem` does not select. Whether ILSpy does the same on Windows was not checked.

What it needs: the Windows Forms add-on, with winforms-nt as `System.Windows.Forms` 10.0.0.0 (ILSpy's composition
reads every type of its assembly, some of which use `System.Windows.Forms`; without the add-on, or
with a winforms-nt build that kept its own version 1.0.0.0, ILSpy ends at start with exit code 1 and without a
window or a message). The limits are those of the source build: no drop targets while a floating window is dragged,
no Windows shell integration, and the Options dialog's font list has no entry for Consolas where it is not installed.
Not tried with the release: the update check, saving a project, PDB generation, BAML and ReadyToRun output beyond
loading the plug-ins.

## WebView2

Applications that use Microsoft's WebView2 (LINQPad's query results) get WPF NT's stand-in: `Microsoft.Web.WebView2.Core`,
`.Wpf` (and `.WinForms` with winforms-nt) with the SDK's assembly names and public key, over the platform's web engine
(WebKitGTK on Linux, WKWebView on macOS). How it works, the API it covers and what it does not: [WEBVIEW.md](WEBVIEW.md).

The desktop runtime carries the two assemblies (`make-desktop-runtime.sh` copies them from the prebuilt's
`optional/webview2/`) and lists them in `Microsoft.WindowsDesktop.App.deps.json`, with assembly version 1.0.60000.0.
That is the whole redirect: a name on the framework's assembly list is bound from there before any
`AssemblyLoadContext.Resolving` or `AppDomain.AssemblyResolve` handler runs (so LINQPad's resolver of its embedded
copies is never asked for them), and where the application's deps.json or folder has Microsoft's assemblies too, the
host keeps the higher version, the stand-in's (measured: see WEBVIEW.md, "Making the stand-in win"). Windows runtimes
must not carry them. LINQPad 9 binds its WebView2 browser control to the stand-in but does not create it: it shows
its results in a Windows Forms `WebBrowser`, which gets WPF NT's web engine through the bridge (see "LINQPad" and
WEBVIEW.md, "LINQPad 9"). On Linux the machine needs WebKitGTK (`libwebkit2gtk-4.1-0`); without it
`CoreWebView2Environment.CreateAsync` throws `WebView2RuntimeNotFoundException` naming the package, as WebView2 does
without the Edge runtime.

## Tests

- `tests/WPF-NT/Runner/test-runner.sh`: the runner as users get it: the packed archive installed with its `install.sh`
  into an empty home folder with an empty environment, and the .NET tool installed from the packed feed; `--version`,
  `--info`, `--print-root`, the probes below through the installed `wpf-nt` (by `.dll`, `.exe` and folder), `check`,
  what `wpf-nt` refuses with its messages and exit codes (a .NET Framework program built by
  `tests/WPF-NT/Runner/NetFrameworkApp`, a self-contained application, a single-file application, a native program,
  an application built for another processor (`tests/WPF-NT/Runner/ProcessorApp`), a missing file, no .NET runtime,
  no display), an application compiled ahead of time for Windows (ReadyToRun) and a named mutex without and with
  unusable temporary folders, the Windows Forms add-on when one is given, and `--uninstall`. Every command has a time
  limit (`eng/WPF-NT/run-with-timeout.sh`). CI: the `desktop_runtime` input of `wpfnt-ci.yml`, the
  `runner` part of `wpfnt-macos.yml`, the `runner` input of `wpfnt-packages.yml`.
- `tests/WPF-NT/Modern/Core/Win32CompatTests.cs` (in the modern tests): the resolver's decision (application,
  runtime, WPF NT, shared framework, dynamic assemblies), monitor selection against two screens, the pseudo handles,
  `WindowInteropHelper.Handle` and the window registration (title, show/hide, move/resize, owner, popups, unregistration),
  and the native exports called through function pointers as an application calls them (metrics, monitors, DPI,
  device capabilities, `SystemParametersInfo`, window functions, defaults, modules and `GetProcAddress` probes, power
  status from a fake sysfs), against the headless platform's screens.
- `tests/WPF-NT/Modern/Core/Win32WindowClassTests.cs`: window classes and their message windows (`RegisterClassEx`,
  `CreateWindowEx` with its twelfth argument in `WM_CREATE`, `SendMessage`, subclassing, `DestroyWindow`), the hook,
  caret and theme-name functions AvalonDock and AvalonEdit call, the application data folders.
- `tests/WPF-NT/Modern/Core/DockingHostTests.cs`: an `HwndHost` that builds an `HwndSource` shows and lays out its root
  (and its window closes), `Window.Owner` after the window is shown, chrome by `WM_NCCALCSIZE`/`WM_NCHITTEST` hooks
  after `SetWindowPos(SWP_FRAMECHANGED)`, `SourceInitialized`, a window that disposes its source in `OnClosed`.
- `tests/WPF-NT/Modern/Core/Win32LayeredWindowTests.cs`: what ControlzEx's glow windows call ("Layered windows":
  layered tool windows with their styles and owner, subclassing, the `DeferWindowPos` functions with their failure
  cases, `AlphaBlend` with stretching, source and constant alpha, `GetPixel`, `UpdateLayeredWindow`), the swept
  imports (rectangles, window properties, `GetWindowInfo`, the defaults of the other libraries' imports), and a title
  bar moved as MahApps does it (`Window.CriticalHandle` by reflection, `ReleaseCapture`, `WM_NCLBUTTONDOWN`: the
  window follows the pointer on the headless platform and the button is released).
- `tests/WPF-NT/Modern/Core/ProcessLaunchTests.cs`: Windows .NET executables (detection, command, the Process
  assembly's imports against `SystemNative.txt`, fork/exec through the jump stubs), the DAC pinning, and the DAC
  fault handler in front of the runtime's (it installs, and 2,000 null references on four threads are still
  `NullReferenceException`s).
- `tests/WPF-NT/Apps/ClrMdProbe`: a Windows WPF application that inspects a .NET process it started with ClrMD as
  LINQPad does (no suspension, the stacks of all threads again and again from thread pool threads, 8 s; 7 checks;
  "In-process ClrMD"). Without the fault handler it ends with SIGSEGV within a second. It prints how many faults
  became failed calls (about 60 to 180 a second here):

  ```sh
  dotnet build tests/WPF-NT/Apps/ClrMdProbe -c Release
  artifacts/desktop-runtime/linux-x64/wpf-nt artifacts/bin/ClrMdProbe/Release/net10.0-windows/ClrMdProbe.dll
  ```
- `tests/WPF-NT/Apps/ProcessLaunchProbe`: a Windows WPF application that starts a win-x64 apphost console tool (13
  checks; "Windows .NET executables"):

  ```sh
  dotnet build tests/WPF-NT/Apps/ProcessLaunchProbe -c Release
  artifacts/desktop-runtime/linux-x64/wpf-nt artifacts/bin/ProcessLaunchProbe/Release/net10.0-windows/ProcessLaunchProbe.dll
  ```
- `tests/WPF-NT/Modern/Core/HwndSourceCompatTests.cs` (phase 2): the platform source as `HwndSource` (cast,
  `FromHwnd`, `HwndTarget`, popups, `Disposed`, `WM_DESTROY`), hook messages for resizes, moves, scale changes, state
  changes and activation (Win32's order, `WM_ACTIVATEAPP`), `WM_CLOSE` handled keeping the window open, `RemoveHook`,
  `SendMessage`/`PostMessage` of registered and `WM_APP` messages through the native exports, the window rectangle
  with a frame (`GetWindowRect`, `ClientToScreen`, `DwmGetWindowAttribute`, `SetWindowPos`), activation,
  `EVENT_SYSTEM_FOREGROUND` WinEvents and `FlashWindowEx`, the IMM32 functions against headless compositions (messages,
  composition strings, the text input area, a handled result, `ImmNotifyIME`, contexts, msctf), WPF's own
  `InputMethod` paths, and GDI memory device contexts, DIB sections, `BitBlt`, `GetDIBits`, icons and cursors.
- `tests/WPF-NT/Apps/Win32CompatProbe`: a Windows WPF application built as on Windows (`net10.0-windows`, `UseWPF`,
  Microsoft's reference assemblies) that P/Invokes user32, gdi32, msimg32, imm32, shcore, dwmapi, uxtheme, comctl32,
  kernel32, shell32 and ntdll, and checks the answers against WPF's view of its window (82 checks, including the
  `HwndSource` cast, hooks that get `SendMessage`/`PostMessage` and `WM_SIZE`, the frame in `GetWindowRect` under
  openbox, IMM32, a GDI `BitBlt`, a glow window as ControlzEx makes one (declared as CsWin32 generates the imports:
  `CreateWindowEx` with `WS_EX_LAYERED`, a subclass that answers `WM_NCHITTEST`, the `DeferWindowPos` functions,
  `AlphaBlend`, `UpdateLayeredWindow`) and other imports of the control libraries swept); it runs through `wpf-nt`
  (exit code = failed checks):

  ```sh
  dotnet build tests/WPF-NT/Apps/Win32CompatProbe -c Release
  WPFNT_PLATFORM=Headless artifacts/desktop-runtime/linux-x64/wpf-nt \
    artifacts/bin/Win32CompatProbe/Release/net10.0-windows/Win32CompatProbe.dll
  ```
- `tests/WPF-NT/Apps/WinFormsCompatProbe`: a Windows Forms application built as on Windows, 23 checks through the
  runtime's Windows Forms (see "WinFormsCompatProbe"); the interop tests' `ModalLoop_WhenIdle_WaitsInsteadOfSpinning`
  covers the bridge's waiting loop, `WebBrowserTests` the web view of winforms-nt's `WebBrowser`.
- `tests/WPF-NT/Modern/Core/WindowsApplicationLayoutTests.cs`: what LINQPad's layout depended on (see "LINQPad",
  "Layout, text and theme").
- `tests/WPF-NT/Modern/Core/WpfNtCoreTests.cs`, `RestoreBounds_AreTheNormalBounds_AlsoWhileMaximized`: the bounds
  applications save when they close (see "ILSpy").

## Next

- **Phase 2 follow-ups**: `WM_INPUTLANGCHANGE` (needs keyboard layout change events from the platforms),
  `WM_CLOSE` for `Window.Close()` called by the application, applying what hooks change in `WM_GETMINMAXINFO` and
  `WM_WINDOWPOSCHANGING`, `SizeToContentChanged`, the macOS frame and attention request verified on a Mac (built, not
  run here).
- **Windows Forms** (phase 3 done): the gaps listed under "Gaps in winforms-nt"; satellite resources in the runtime.
- **Phase 4**: WebView2 on the platforms' web views: done for Linux (WebKitGTK); macOS compiled, iOS and Android written but not compiled here
  (see "WebView2" above and WEBVIEW.md). Next: http(s) requests in `WebResourceRequested` (a WebKit web process
  extension), the stand-in in the IceTeaGroup.WPF-NT package for applications built with WPF NT.
- **LINQPad**: the DAC crash of queries with a database connection ("LINQPad", known issues), and a launch path that needs no helper.
- **The runner**: a first run on a Mac (the `runner` part of `wpfnt-macos.yml`) and on Linux arm64; public releases
  (the archives are CI artifacts today); the Win32 functions `wpf-nt check` reports as missing for ILSpy's libraries
  (none was called in the sessions here).
