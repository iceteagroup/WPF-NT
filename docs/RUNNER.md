# wpf-nt: running unmodified Windows applications

`wpf-nt` is the WPF NT runner. It starts .NET applications that were built for Windows (WPF applications, and Windows
Forms applications with an add-on) on Linux and macOS, from the files a Windows build or download consists of. Nothing
is recompiled and nothing in the application's folder is changed.

```sh
./install.sh                              # from the unpacked archive wpf-nt-<version>-linux-x64.tar.gz
wpf-nt run ~/apps/ILSpy/ILSpy.exe         # or ILSpy.dll, or the folder
wpf-nt check ~/apps/ILSpy                 # what the application needs, without running it
```

![ILSpy's official 10.1.1 release started by an installed wpf-nt on Linux: the assembly tree and a type of WPF NT's WindowsBase decompiled](images/runner/ilspy-installed.png)

Contents: [What it is](#what-it-is-and-what-it-is-not) · [Requirements](#requirements) · [Installing](#installing) ·
[Using it](#using-it) · [Command line](#command-line) · [check](#wpf-nt-check) ·
[Environment variables](#environment-variables-and-switches) · [How it works](#how-it-works) ·
[What works](#what-works-and-what-does-not) · [Windows Forms add-on](#windows-forms-add-on) ·
[Web content](#web-content-webview2) · [Troubleshooting](#troubleshooting) · [Verified applications](#verified-applications) ·
[Security](#security-notes) · [FAQ](#faq)

## What it is, and what it is not

A .NET application built for Windows is managed code plus a small Windows launcher (`App.exe`). The managed code
(`App.dll` and its libraries) is the same on every operating system; what ties it to Windows is the framework it asks
for, `Microsoft.WindowsDesktop.App` (WPF and Windows Forms), and the Windows API calls it makes itself.

`wpf-nt` supplies both: WPF NT installed as the `Microsoft.WindowsDesktop.App` framework (the *desktop runtime*), and
a compatibility layer that answers the application's own `user32`, `kernel32`, `gdi32`, `dwmapi`... calls on WPF NT's
platform layer. The application then runs on the machine's ordinary .NET runtime.

It is **not Wine**, and it is not an emulator:

| | |
|---|---|
| Runs | Framework-dependent .NET applications built for .NET 6, 7, 8, 9 or 10 that use WPF; with the add-on, Windows Forms. |
| Does not run: .NET Framework | Applications built for .NET Framework 4.x and earlier (most `.exe` files that are themselves .NET assemblies). They would have to be rebuilt for .NET: [MIGRATION.md](MIGRATION.md). |
| Does not run: self-contained and single-file applications | They carry their own .NET runtime and Microsoft's WPF, built for Windows. Take the framework-dependent download (the one that asks for the ".NET Desktop Runtime"). |
| Does not run: applications built for another processor | An assembly built for x64 only does not load on an arm64 machine (Apple silicon, Linux arm64), and the other way round. Projects with a platform (`PlatformTarget`) or a runtime identifier (`win-x64`) give such assemblies; most applications are built for any processor (AnyCPU) and are not affected. See [Processors](#processors-anycpu-x64-arm64-readytorun). |
| Does not run: native code | Windows programs that are not .NET applications, and native Windows DLLs an application ships and calls (C++/CLI assemblies, native SQLite builds for Windows only, ...). No Windows code is loaded. |
| Does not provide | Windows itself: services, COM servers, the shell, drivers, DirectX. Calls into Windows libraries the layer does not have fail when they are made (see [What works](#what-works-and-what-does-not)). |

On Windows `wpf-nt` does nothing useful and is not packaged: Windows-built applications run there on Microsoft's .NET
Desktop Runtime, and the compatibility layer is switched off on Windows. To use WPF NT on Windows, build the
application with the IceTeaGroup.WPF-NT SDK ([MIGRATION.md](MIGRATION.md)).

## Requirements

| | Linux | macOS |
|---|---|---|
| Processor | x64, arm64 | Apple silicon (arm64), Intel (x64) |
| .NET | The .NET 10 runtime (or later). The plain ".NET Runtime" is enough: no SDK, no ASP.NET Core, and no "Desktop Runtime" (that one exists for Windows only; `wpf-nt` is its stand-in). Applications built for .NET 6 to 9 run on it too. | The same |
| Display | An X11 session, or a Wayland session (the Wayland backend; SDL3 or X11 through XWayland as fallbacks) | The window server (a logged-in session) |
| Libraries | `libX11`, `libXext`, `libXrandr`, `libXinerama`, `libXi`, `libXcursor`, `libXfixes` for the X11 backend (X11 desktops have them); `libwayland-client`, `libwayland-cursor`, `libxkbcommon` for the Wayland backend (Wayland desktops have them); fonts (the system's; `fonts-dejavu-core` or better) | None |
| Only for web content | WebKitGTK 4.1 (`libwebkit2gtk-4.1-0`) | None (WKWebView) |
| Status | Verified on Linux x64 (X11 with openbox under Xvfb). Linux arm64: packed, not run. | Verified on Apple silicon (osx-arm64) in CI with the probes: installed from the archive and as the .NET tool, a window on the macOS backend, a Windows `.exe` started as a child process. Not run: osx-x64, and real applications (ILSpy, LINQPad). |

Installing .NET:

```sh
sudo apt install dotnet-runtime-10.0          # Debian, Ubuntu
sudo dnf install dotnet-runtime-10.0          # Fedora, RHEL
brew install dotnet                           # macOS (or the installer from https://dotnet.microsoft.com/download/dotnet/10.0)
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime dotnet    # any system, into ~/.dotnet
```

`wpf-nt` looks for .NET in `--dotnet-root`, `DOTNET_ROOT`, the `dotnet` on the `PATH`, `~/.dotnet`,
`/usr/share/dotnet`, `/usr/lib/dotnet`, `/usr/lib64/dotnet`, `/usr/local/share/dotnet`, Homebrew's folders and
`/opt/dotnet`, and takes the first that has .NET 10 or later.

## Installing

There are no public releases yet: the archives and packages are artifacts of the project's CI runs, or made
from source. The file names below are those of a version `<version>`.

### From an archive

One archive per platform: `wpf-nt-<version>-linux-x64.tar.gz`, `-linux-arm64`, `-osx-arm64`, `-osx-x64` (about 9 MB;
25 MB unpacked). It unpacks to one folder, `wpf-nt-<version>-<rid>/`, which holds no absolute paths and can be used
where it is or moved:

```sh
tar -xzf wpf-nt-<version>-linux-x64.tar.gz
wpf-nt-<version>-linux-x64/wpf-nt --info
wpf-nt-<version>-linux-x64/wpf-nt ~/apps/MyWpfApp/MyWpfApp.dll
```

Check the download against `SHA256SUMS` (`sha256sum -c SHA256SUMS --ignore-missing`).

### With the install script

`install.sh` is inside every archive and next to them. It installs for the current user, without root:

```sh
wpf-nt-<version>-linux-x64/install.sh             # from the unpacked archive, or:
sh install.sh wpf-nt-<version>-linux-x64.tar.gz   # the script and an archive (a URL works too)
```

| | |
|---|---|
| Installation | `~/.local/share/wpf-nt` (`$XDG_DATA_HOME/wpf-nt`; `--prefix <folder>`) |
| Command | `~/.local/bin/wpf-nt`, a link to the installation's `wpf-nt` (`--bin <folder>`). The script says so when that folder is not on your `PATH`. |
| Installing again | Replaces the installation, keeps its add-ons |
| `--addon <archive>` | Adds an add-on (see [Windows Forms add-on](#windows-forms-add-on)) |
| `--desktop` | Linux desktops: installs `~/.local/share/applications/wpf-nt.desktop`, which offers "WPF NT" under *Open with* for `.exe` and `.dll` files. Opt-in, and never made the default application. Started this way there is no terminal: messages of `wpf-nt` are shown in a dialog (zenity, kdialog, a notification or xmessage, whichever exists), and the output of the last run is in `~/.cache/wpf-nt/last-run.log`. |
| `--uninstall` | Removes the installation, the command, the desktop entry and `~/.cache/wpf-nt`. The emulated registry (`~/.config/wpfnt`) and the applications' own settings stay. |

On macOS the script also removes the quarantine attribute of a browser download (`xattr -dr com.apple.quarantine`), which
would otherwise make Gatekeeper refuse the native libraries.

### As a .NET tool

For machines with the .NET SDK (the tool needs the .NET 10 runtime to run):

```sh
dotnet tool install -g IceTeaGroup.WPF-NT.Runner --version <version> --add-source <folder with the tool package>   # a CI build (artifact wpf-nt-runner); releases need no --add-source
wpf-nt --info
```

The package `IceTeaGroup.WPF-NT.Runner` (command `wpf-nt`) is one framework-dependent tool package for linux-x64, linux-arm64,
osx-x64 and osx-arm64: it carries the desktop runtime of each, with the managed assemblies once per processor (x64,
arm64; they are the same on Linux and macOS) and the few files that differ per operating system beside them, and
`wpf-nt` picks the machine's. (The package id `IceTeaGroup.WPF-NT` itself is the SDK and library package, so the tool has an id
of its own.) `dotnet tool update -g IceTeaGroup.WPF-NT.Runner` and
`dotnet tool uninstall -g IceTeaGroup.WPF-NT.Runner` work as for any tool. .NET tools find the runtime through `DOTNET_ROOT` or the
system-wide installation: with .NET in `~/.dotnet`, set `DOTNET_ROOT=$HOME/.dotnet`.

### From source

```sh
eng/WPF-NT/make-desktop-runtime.sh                       # artifacts/desktop-runtime/<rid>/ and its archive
artifacts/desktop-runtime/linux-x64/wpf-nt --info
eng/WPF-NT/pack-runner.sh --x64 artifacts/prebuilt-x64    # everything that is distributed, in artifacts/runner
tests/WPF-NT/Runner/test-runner.sh --tool-feed artifacts/runner    # installs the packed archive and tool, and tests them
```

See [PACKAGING.md](PACKAGING.md), "The runner".

## Using it

```sh
wpf-nt run ~/apps/MyWpfApp/MyWpfApp.dll             # the application's assembly
wpf-nt run ~/apps/MyWpfApp/MyWpfApp.exe             # the Windows launcher: MyWpfApp.dll next to it runs
wpf-nt run ~/apps/MyWpfApp                          # the folder: the assembly whose runtimeconfig.json asks for the desktop framework
wpf-nt run ~/apps/MyWpfApp/MyWpfApp.dll --open file.txt     # everything after the application is the application's
wpf-nt run --backend Sdl ~/apps/MyWpfApp            # another platform backend
wpf-nt run --theme Breeze.Dark ~/apps/MyWpfApp      # another theme
wpf-nt run --trace ~/apps/MyWpfApp 2> trace.log     # the application's Win32 calls
```

Copy the application's whole folder from Windows, or unpack its framework-dependent download: `MyWpfApp.dll`,
`MyWpfApp.runtimeconfig.json`, `MyWpfApp.deps.json` and the libraries. `MyWpfApp.exe` is not used.

The application becomes the `wpf-nt` process (same process id, terminal, signals, exit code), as with `exec` in a shell.
Its settings go where .NET puts them outside Windows: `Environment.SpecialFolder.ApplicationData` is `~/.config`,
`LocalApplicationData` is `~/.local/share`, `MyDocuments` is `~/Documents`.

## Command line

```
wpf-nt run [options] <App.dll | App.exe | folder> [application arguments]
wpf-nt mcp [<tool> [arguments]]
wpf-nt serve [options] <App.dll | App.exe | folder>
wpf-nt check [--verbose] <App.dll | App.exe | folder>
wpf-nt --info | --version | --help
```

The first word is a command: `run` starts an application, `mcp` is the MCP server for AI agents and its tools from the
command line ([MCP.md](MCP.md)), `serve` shows applications in web browsers, a process per browser, with the remote
backend ([REMOTE.md](REMOTE.md); `wpf-nt serve --help`). The bare form `wpf-nt App.dll` fails with exit code 2 and names `wpf-nt run`.

`run` also starts WPF NT applications (built with the IceTeaGroup.WPF-NT SDK: `WpfNt.Platform.dll` is next to them), on every
operating system: as they are, with their own WPF NT; `wpf-nt` only passes `--backend`, `--theme`, `--mcp`, `--trace` and the script
options on.

Options come before the application; what follows the application is passed to it unchanged.

| Option | |
|---|---|
| `--backend <name>` | The platform backend: `X11`, `Wayland`, `Sdl`, `MacOS`, `Headless` (no windows; for tests). Sets `WPFNT_PLATFORM`. Default: by the session (macOS: `MacOS`; X11 sessions: `X11`; Wayland sessions: `Wayland` when libwayland-client is there, else `X11` through XWayland, else `Sdl`). `wpf-nt --info` shows which. |
| `--theme <mode>` | The application's `ThemeMode`, set when it starts (after its `App.xaml`, before its first window), overriding its own: `System`, `Light`, `Dark` (Fluent), `Android`, `iOS`, `Bootstrap`, `Breeze`, `Neumorphic` (each also `.Light` and `.Dark`; the name alone follows the system), `Native`, or a theme the application registered. Also `--theme=<mode>`. Sets `WPFNT_THEME`; an unknown name is reported on standard error and the application keeps its theme. |
| `--trace[=<list>]` | Traces on standard error. A comma-separated list of `win32` (each Win32 import the application resolves and each call; the default), `launch` (what `wpf-nt` decided and the command it starts), `host` (the .NET host: `COREHOST_TRACE`), `startup`, `render`, `input`, `ime`, `popup`, `webview`, `x11`, `wayland`, `macos`, `accessibility`, or `all` (all but `host`). |
| `--trace-file <file>` | WPF NT's traces also go to this file (`WPFNT_TRACE_FILE`, and `WPFNT_WIN32COMPAT_TRACE_FILE` with `win32`; the host's trace to `<file>.host`). |
| `--dotnet-root <folder>` | The .NET installation to run on. Default: the one that runs `wpf-nt` (see [Requirements](#requirements)). |
| `--runtimeconfig <file>` | A `runtimeconfig.json` for an application that has none next to it, or needs another (LINQPad: see below). |
| `--startup-hook <dll>` | Another .NET startup hook (repeatable), added to `DOTNET_STARTUP_HOOKS`; WPF NT's own comes from the framework. |
| `--no-compat` | Without the Win32 compatibility layer (`WPFNT_WIN32COMPAT=0`). |
| `--addon <folder>` | An add-on folder besides those found automatically (repeatable; `WPFNT_ADDONS`). |
| `--no-winforms` | Ignore an installed Windows Forms add-on. |
| `--runtime <folder>` | Another WPF NT desktop runtime than the one next to `wpf-nt` (`WPFNT_RUNTIME`). |
| `--no-checks` | Start without looking at the application's folder and the machine first (the display, the frameworks, Windows Forms and WebView2 use). |
| `-q`, `--quiet` | No warnings from `wpf-nt` itself. |
| `--mcp[=<name>]` | Lets AI agents and `wpf-nt mcp` see and drive the application, registered under the name (default: its assembly's): `WPF_NT_MCP` ([MCP.md](MCP.md)). |
| `--script <file>`, `--do "<command>"`, `--shot <png>`, `--out <dir>`, `--stay`, `--timeout <s>` | A script run by the application once its first window is shown ([MCP.md, Scripts](MCP.md#scripts)); passed to it as its own options, which every WPF NT application takes. Exit code 3 when a step failed, 5 after the timeout. |
| `--info` (`wpf-nt doctor`: exit code 1 when there are problems) | This installation and this machine: see below. |
| `--version` | `wpf-nt <version> (WPF NT desktop runtime <version>, Microsoft.WindowsDesktop.App 10.0.15, <rid>, commit <commit>)`. The version is that of the IceTeaGroup.WPF-NT package the runner was released with. |
| `--print-root` | Makes the private .NET root applications run in and prints its path (to run `dotnet` there yourself). |
| `--install <dotnet root>` | Copies the framework (with the add-ons) into a .NET installation as its `Microsoft.WindowsDesktop.App`: afterwards `dotnet App.dll` of that installation runs on WPF NT without `wpf-nt` (set `DOTNET_ROLL_FORWARD=Major` for applications built for .NET 6 to 9). For containers and images; it changes the installation. |
| `--clear-cache` | Removes the private .NET roots (`~/.cache/wpf-nt`); they are made again when needed. |

Exit codes: the application's own, and from `wpf-nt` itself:

| Code | |
|---|---|
| 2 | Wrong command line (also the bare form `wpf-nt App.dll`: `wpf-nt run App.dll`) |
| 3, 5 | A script step failed; the script did not end within `--timeout` |
| 125 | Something is missing on this machine: a .NET 10 runtime, a display, the desktop runtime, a framework the application asks for |
| 126 | The application is of a kind `wpf-nt` does not run (.NET Framework, self-contained, single file, native, not a program, built for a later .NET, built for another processor) |
| 127 | The application was not found |

`wpf-nt --info`, from an installation with the Windows Forms add-on:

```
wpf-nt 0.1.0-dev
  Program               ~/.local/share/wpf-nt/lib/wpf-nt/wpf-nt.dll
  Desktop runtime       ~/.local/share/wpf-nt (linux-x64)
  WPF NT                0.1.0-dev, commit e3620ab, from dotnet/wpf v10.0.15
  Framework             Microsoft.WindowsDesktop.App 10.0.15; also answers as 6.0.99, 7.0.99, 8.0.99, 9.0.99 (applications for .NET 6 to 9)
  Win32 layer           397 functions (236 implemented, 161 defaults) in 15 Windows libraries
  .NET                  ~/.dotnet (the .NET that runs wpf-nt)
                        Microsoft.AspNetCore.App 10.0.15
                        Microsoft.NETCore.App 10.0.15
  Platform backend      X11 (DISPLAY=:205); available: X11, Headless
  Windows Forms         add-on installed: winforms-nt 5f38984 (~/.local/share/wpf-nt/addons/winforms)
  WebView2 engine       WebKitGTK 4.1 found
  Emulated registry     ~/.config/wpfnt/registry.json (not written yet)
  Private .NET roots    ~/.cache/wpf-nt (none yet)

No problems found.
```

(Paths shortened to `~`. This archive was packed without SDL3, so `Sdl` is not among the backends; CI's archives carry it.)

## wpf-nt check

`wpf-nt check <application>` reads the metadata of the application's files and reports what it would need. Nothing of
the application is loaded or run, so it is safe to point at anything. Exit code 0: nothing stops it from starting;
1: `wpf-nt` cannot run it.

```
$ wpf-nt check ~/apps/ILSpy/ILSpy.dll
wpf-nt check (0.1.0-dev): ~/apps/ILSpy/ILSpy.dll

Application
  File                  ~/apps/ILSpy/ILSpy.dll
  Assembly              ILSpy 10.1.1.8388
  Target framework      .NETCoreApp,Version=v10.0
  Kind                  framework-dependent .NET application
  runtimeconfig.json    ILSpy.runtimeconfig.json
  Frameworks asked for  Microsoft.NETCore.App 10.0.0, Microsoft.WindowsDesktop.App 10.0.0
  Roll forward          major
  Folder                ~/apps/ILSpy: 31 .NET assemblies, 0 native Windows files

User interface
  WPF                   used by AvalonDock.dll, AvalonDock.Themes.VS2013.dll, DataGridExtensions.dll and 8 more
  Windows Forms         used by ICSharpCode.AvalonEdit.dll, ILSpy.dll; add-on installed (winforms-nt 5f38984)
  System.Drawing        used by ILSpy.dll (System.Drawing.Managed, from the Windows Forms add-on)
  WebView2              not referenced

Windows API imports (P/Invoke declarations; a declaration matters only when it is called)
  Declarations          166, in 7 of the assemblies
  Answered              101 functions of the Win32 compatibility layer (58 implemented, 43 return a documented default)
  Not in the layer      20 function(s) of libraries the layer answers for (EntryPointNotFoundException when called):
      dwmapi!DwmGetCompositionTimingInfo           AvalonDock.dll
      dwmapi!DwmInvalidateIconicBitmaps            AvalonDock.dll
      dwmapi!DwmSetIconicLivePreviewBitmap         AvalonDock.dll
      dwmapi!DwmSetIconicThumbnail                 AvalonDock.dll
      kernel32!FindClose                           AvalonDock.dll
      kernel32!FindFirstFileW                      AvalonDock.dll
      kernel32!FindNextFileW                       AvalonDock.dll
      kernel32!LocalFree                           AvalonDock.dll
      kernel32!SetProcessWorkingSetSize            AvalonDock.dll
      ole32!CoCreateInstance                       Mono.Cecil.Pdb.dll
      ole32!PropVariantClear                       AvalonDock.dll
      shell32!CommandLineToArgvW                   AvalonDock.dll
      shell32!GetCurrentProcessExplicitAppUserModelID AvalonDock.dll
      shell32!SHAddToRecentDocs                    AvalonDock.dll
      shell32!SHCreateItemFromParsingName          AvalonDock.dll
      shell32!SHFileOperation                      AvalonDock.dll
      shell32!SHGetItemFromDataObject              AvalonDock.dll
      shell32!SetCurrentProcessExplicitAppUserModelID AvalonDock.dll
      shell32!Shell_NotifyIcon                     AvalonDock.dll
      user32!GetWindowInfo                         TomsToolbox.Wpf.dll
  Other libraries       not available here (DllNotFoundException when called):
      gdiplus                         7 functions  a Windows library; AvalonDock.dll
      (--verbose lists every function)

This machine
  WPF NT runtime        0.1.0-dev (Microsoft.WindowsDesktop.App 10.0.15, linux-x64)
  .NET                  ~/.dotnet: Microsoft.NETCore.App 10.0.15

Result
  The application can be started; 2 thing(s) may not work:
  - 20 imported Win32 function(s) are not in the compatibility layer (listed above): a call throws EntryPointNotFoundException.
  - 1 native library is imported that does not exist here (gdiplus): a call throws DllNotFoundException.
  A check reads metadata only: it cannot tell whether the code paths that use these are reached,
  or whether the application relies on Windows behavior. Run it to know: wpf-nt run ~/apps/ILSpy/ILSpy.dll
```

How to read it:

- **Kind** decides whether the application can run at all (the table at the top of this page).
- **Windows Forms**, **System.Drawing**, **WebView2**: which assemblies reference them, and whether the add-on or the
  web engine is there.
- **Windows API imports**: every `[DllImport]` declaration of the application's assemblies, compared with the function
  table of the compatibility layer (the same `Exports.tsv` the layer is generated from, built into `wpf-nt`).
  "Answered" functions are in the layer: *implemented* on WPF NT's platform layer, or returning a *documented default*
  ([COMPATIBILITY.md](COMPATIBILITY.md), "Function table"). "Not in the layer" functions belong to libraries the layer
  answers for but are missing: a call throws `EntryPointNotFoundException`, as on a Windows version without the
  function. "Other libraries" are Windows libraries nothing answers for (`DllNotFoundException`), or native DLLs the
  application ships for Windows only.
- A declaration is not a call. ILSpy declares the 20 functions above (most in AvalonDock's copy of the Windows shell
  integration library) and, in the sessions described under [Verified applications](#verified-applications), called
  none of them. Libraries declare far more than they use. The list is what to look at first when the application
  fails, and what to send with a report.

`--verbose` lists every function, answered or not, per assembly. For Windows Forms and System.Drawing the check stops
at "used": the repository's `eng/WPF-NT/tools/WinFormsFacades --audit` compares an application's Windows Forms
references with winforms-nt member by member ([COMPATIBILITY.md](COMPATIBILITY.md), "Gaps in winforms-nt").

## Environment variables and switches

`wpf-nt` sets, for the application: `DOTNET_ROOT` and `PATH` (the private .NET root first), `DOTNET_ROLL_FORWARD=Major`
unless it is set already, `WPFNT_RUNNER=<version>`, `DOTNET_ReadyToRunExcludeList` when the application has assemblies
compiled ahead of time for Windows ([Processors](#processors-anycpu-x64-arm64-readytorun)), on macOS `TMPDIR` when it
is not set or names no folder ([Troubleshooting](#troubleshooting), "Temporary folders"), and what its options say.
Everything else is inherited, so these can be set in the environment instead of on the command line:

| Variable | |
|---|---|
| `WPFNT_PLATFORM` | The platform backend (`--backend`): `X11`, `Sdl`, `MacOS`, `Headless` |
| `WPFNT_THEME` | The application's `ThemeMode` (`--theme`) |
| `WPFNT_RUNTIME` | The desktop runtime to use (`--runtime`) |
| `WPFNT_ADDONS` | More add-on folders, separated by `:` (`--addon`) |
| `DOTNET_ROOT` | Where the `wpf-nt` script looks for .NET first |
| `DOTNET_ROLL_FORWARD` | How the application rolls forward to newer .NET versions; `wpf-nt` sets `Major` when it is unset (`LatestMajor`: the newest .NET of the machine) |
| `DOTNET_ReadyToRunExcludeList` | .NET's list of assemblies whose ahead-of-time compiled code is not used; `wpf-nt` adds the application's assemblies that carry such code for Windows. `DOTNET_ReadyToRun=0` (no compiled code at all, the frameworks' included) is left alone |
| `TMPDIR` (macOS), `XDG_RUNTIME_DIR` (Linux) | Where .NET keeps named mutexes. `wpf-nt` gives the application the user's temporary folder on macOS when `TMPDIR` is unset or no folder, and takes an `XDG_RUNTIME_DIR` that is no folder away on Linux |
| `XDG_CACHE_HOME`, `XDG_DATA_HOME`, `XDG_CONFIG_HOME` | Where the private .NET roots (`wpf-nt`), the installation and the user's add-ons (`wpf-nt`), and the emulated registry (`wpfnt`) live |
| **Win32 compatibility layer** | |
| `WPFNT_WIN32COMPAT=0` | Off (`--no-compat`): the application's Win32 imports fail with `DllNotFoundException` |
| `WPFNT_WIN32COMPAT_TRACE=1` | Log each resolved import and each call (`--trace`); `WPFNT_WIN32COMPAT_TRACE_FILE=<file>` writes them to a file |
| `WPFNT_WIN32COMPAT_ADMIN=0`/`1` | What `IsUserAnAdmin` answers (containers often run as root, and applications then behave as elevated) |
| `WPFNT_WIN32COMPAT_APPHOST=0` | Do not start Windows .NET executables (`Helper.exe`) as `dotnet Helper.dll` |
| `WPFNT_WIN32COMPAT_PIN_DAC=0` | Do not keep the .NET diagnostics library loaded for applications that use ClrMD |
| `WPFNT_WIN32COMPAT_DAC_FAULTS=0` | Do not turn faults inside that library into failed calls ([COMPATIBILITY.md](COMPATIBILITY.md), "In-process ClrMD") |
| `WPFNT_WIN32COMPAT_WPF=1` | Diagnostic: also answer WPF NT's own assemblies (each such call is a WPF NT bug; the trace marks them) |
| `WPFNT_WIN32COMPAT_NATIVE=<file>` | Another build of the layer's native library |
| **Registry** | |
| `WPFNT_REGISTRY=memory` | The emulated registry is kept in memory only: nothing is read from or written to the file |
| `WPFNT_REGISTRY_FILE=<file>` | Another registry file than `~/.config/wpfnt/registry.json` |
| **Web content** | |
| `WPFNT_WEBVIEW=<engine>` | The web engine by name, instead of the platform's ([WEBVIEW.md](WEBVIEW.md), [NATIVE-UI.md](NATIVE-UI.md)) |
| `WPFNT_WEBVIEW_TRACE=1` | Log the WebView2 stand-in's calls (`--trace=webview`) |
| **WPF NT** | |
| `WPFNT_TRACE_STARTUP`, `WPFNT_TRACE_RENDER`, `WPFNT_TRACE_INPUT`, `WPFNT_TRACE_IME`, `WPFNT_TRACE_POPUP`, `WPFNT_X11_TRACE`, `WPFNT_WAYLAND_TRACE`, `WPFNT_MACOS_TRACE`, `WPFNT_ACCESSIBILITY_TRACE` | Traces (`--trace=startup,render,...`); `WPFNT_TRACE_FILE=<file>` also writes them to a file |
| `WPFNT_X11_SCALE=<number>` | The scale of the X11 backend, instead of the desktop's setting (1.5, 2, ...) |
| `WPFNT_WAYLAND_SCALE=<number>` | The scale of the Wayland backend's windows, instead of the compositor's |
| `WPFNT_SDL3=<file>` | The SDL3 library for the SDL backend |
| `WPFNT_DIALOGS=Nt` | WPF NT's own message boxes and file dialogs instead of the system's ([NATIVE-UI.md](NATIVE-UI.md)) |
| `WPFNT_ACCESSIBILITY=0` | No accessibility bridge (AT-SPI, VoiceOver) |
| `WPFNT_FONT_CACHE=0` | No font index cache |

WPF NT has more switches for rendering and performance measurements ([PERFORMANCE.md](PERFORMANCE.md)); they apply to
applications started by `wpf-nt` like to any other WPF NT application.

The desktop runtime also sets one AppContext switch for every application, `WpfNt.Window.DefaultSizeFromWorkArea`: a
`Window` without `Width` and `Height` gets the size Windows gives such a window (three quarters of the work area)
instead of WPF NT's 800 x 600.

## How it works

1. **The framework is substituted.** A Windows WPF application's `App.runtimeconfig.json` asks for two shared
   frameworks: `Microsoft.NETCore.App` (the .NET runtime, which exists on every system) and
   `Microsoft.WindowsDesktop.App` (WPF and Windows Forms, which Microsoft ships for Windows only). The desktop runtime
   is WPF NT laid out as that second framework: `shared/Microsoft.WindowsDesktop.App/10.0.15/` with WPF NT's
   `PresentationFramework`, `PresentationCore`, `WindowsBase`, `System.Xaml`, the themes, the platform backends of the
   operating system, and a `Microsoft.WindowsDesktop.App.deps.json` listing every assembly with its version. The
   assemblies have Microsoft's names and public keys, so the application's references bind to them.
2. **A private .NET root.** The .NET host looks for frameworks next to its own executable. `wpf-nt` therefore makes a
   small folder, `~/.cache/wpf-nt/dotnet-<hash>/`, with a copy of the `dotnet` host, links to the frameworks of the
   machine's .NET installation, and `Microsoft.WindowsDesktop.App` linked to the desktop runtime; then it starts
   `<that folder>/dotnet App.dll`. The .NET installation is not changed, and neither is the application. The folder is
   made once per .NET installation, runtime and set of add-ons, and reused; `wpf-nt --clear-cache` removes them.
3. **Versions and roll-forward.** The framework's version is 10.0.15, the dotnet/wpf release WPF NT is imported from.
   An application built for .NET 8 asks for `Microsoft.WindowsDesktop.App` 8.0.x and by default accepts only that major
   version. So the private root offers the same framework as 6.0.99, 7.0.99, 8.0.99 and 9.0.99 as well (links), and
   `wpf-nt` sets `DOTNET_ROLL_FORWARD=Major`, which lets the application's `Microsoft.NETCore.App` reference move to
   .NET 10. The framework itself needs `Microsoft.NETCore.App` 10.0 and rolls forward to later major versions where
   .NET 10 is not installed. Applications for a .NET later than 10 are refused.
4. **A startup hook installs the compatibility layer.** The framework's own `runtimeconfig.json` names
   `WpfNt.Win32Compat` as a .NET startup hook, so it runs in every application on this framework before `Main`. It
   answers the P/Invokes of *application* assemblies into the Windows libraries it knows, through a small native
   library (`libwpfnt_win32compat.so`/`.dylib`) whose functions are implemented on WPF NT's windows, screens and input,
   or return documented defaults. Assemblies of .NET and of WPF NT are never redirected.
5. **The registry.** The framework carries WPF NT's `Microsoft.Win32.Registry`: an emulated registry kept in one JSON
   file per user, with the values applications commonly read computed from the system (the light or dark theme, the
   accent color, a Windows version). `Microsoft.Win32.SystemEvents` raises its events from what WPF NT is told by the
   platform.
6. **WebView2.** The framework carries assemblies named like Microsoft's WebView2 SDK (`Microsoft.Web.WebView2.Core`,
   `.Wpf`), with a higher version, so they are bound instead of the copies the application ships. They show web
   content with the platform's web engine.
7. **Child processes.** When the application starts `Helper.exe` and that is a framework-dependent .NET application
   (LINQPad's query processes are), the layer starts `dotnet Helper.dll` in the same private root instead: the helper
   runs on WPF NT too. Other programs start as usual.
8. **Add-ons.** A folder of more framework assemblies (Windows Forms). With add-ons the private root's framework
   folder is made of links to the runtime's files and the add-ons', with a merged deps.json.

The internals (how imports are chosen, the handle table, `HwndSource`, window messages, the function table) are in
[COMPATIBILITY.md](COMPATIBILITY.md).

## What works, and what does not

WPF itself is WPF NT: what it supports, platform by platform, is in [FEATURES.md](FEATURES.md). For applications run
with `wpf-nt` the questions are the application's own dependencies on Windows:

| | |
|---|---|
| Win32 calls | 397 functions of `user32`, `kernel32`, `gdi32`, `msimg32`, `shcore`, `dwmapi`, `imm32`, `msctf`, `uxtheme`, `shell32`, `comctl32`, `comdlg32`, `ole32`, `advapi32` and `ntdll`: 236 implemented (monitors, DPI, metrics, window position and state on WPF NT windows, messages to `HwndSource` hooks, activation, input methods, GDI memory bitmaps and cursors), 161 with documented defaults. The full table: [COMPATIBILITY.md](COMPATIBILITY.md), "Function table". Others fail when called. |
| `HwndSource`, `WindowInteropHelper`, hooks | Work on platform windows; custom window chrome through `WM_NCCALCSIZE`/`WM_NCHITTEST` works (AvalonDock, Fluent.Ribbon, ControlzEx patterns). |
| `HwndHost` with a native child window | Shows nothing: there are no child HWNDs. A host that builds an `HwndSource` for WPF content works. |
| Registry | Emulated per user; the system's keys applications usually read are computed. No access control, no remote registry. |
| COM, the Windows shell, WMI, Windows services, ETW, named pipes with Windows security, DirectX | Not there. `ole32!CoCreateInstance` is not in the layer. |
| Printing | Not supported by WPF NT yet (the API is there, nothing prints): [FEATURES.md](FEATURES.md). |
| Windows Forms | With the add-on; partial ([COMPATIBILITY.md](COMPATIBILITY.md), "Gaps in winforms-nt"). |
| WebView2 | With WebKitGTK on Linux, WKWebView on macOS; partial ([WEBVIEW.md](WEBVIEW.md)). |
| Native DLLs of the application | Not loaded. Libraries that ship Linux or macOS builds in `runtimes/<rid>/native` (SQLite, SkiaSharp) work through .NET's own probing. |
| File paths | Applications that build paths with `\`, assume drive letters or a case-insensitive file system can fail on such paths. |
| Fonts | Segoe UI, Consolas and other Windows fonts are not installed; WPF NT falls back to the system's fonts, and metrics differ. Installing the fonts an application expects (where their license allows) brings its layout closer. |

## Processors: AnyCPU, x64, arm64, ReadyToRun

Managed code is the same for every processor, and most .NET applications are built that way ("AnyCPU"): the same
`App.dll` runs on x64 and on arm64. Two things an application's build can add tie its files to a processor:

**An assembly for one processor.** A project that sets a platform (`<PlatformTarget>x64</PlatformTarget>`) or a
runtime identifier (`<RuntimeIdentifier>win-x64</RuntimeIdentifier>`, `dotnet publish -r win-x64`: the identifier sets
the platform) produces an assembly marked for that processor, although its code is still processor-independent IL.
.NET loads it on that processor only: on another, the application ends with `FileLoadException: ... The assembly
architecture is not compatible with the current process architecture`. An x64-only application runs on Linux x64 and
on Intel Macs; it does not run on Apple silicon or Linux arm64, and an arm64-only one runs only there.

`wpf-nt` looks at the main assembly before it starts anything: `wpf-nt check` reports the processor ("Processor: x64
only; this machine: arm64"), and running such an application is refused with exit code 126 and what would work:

- the application built for any processor: its AnyCPU or "portable" download if the vendor has one, or from the
  sources `dotnet publish -c Release --self-contained false -p:PlatformTarget=AnyCPU` (the property also overrides
  what a runtime identifier sets);
- on Apple silicon, for an application that only exists for x64: an x64 .NET runs under Rosetta 2, and `wpf-nt` has
  an archive for it (`osx-x64`). Installed next to an x64 .NET 10 runtime (Microsoft's x64 installer puts it in
  `/usr/local/share/dotnet/x64`) and started with `--dotnet-root /usr/local/share/dotnet/x64`, the whole application
  then runs as an x64 process. This combination follows from how the pieces work and has **not been tested**.

There is no such route for an x86-only (32-bit) application: Microsoft has no 32-bit .NET for Linux x64 or macOS.
Libraries next to the main assembly can be built for one processor too; `wpf-nt check` lists them ("Other
processors") as a warning, since the application fails only where it loads one.

**Code compiled ahead of time (ReadyToRun).** `dotnet publish -p:PublishReadyToRun=true` adds machine code for Windows
on one processor to each assembly, next to its IL, for a faster start on Windows. That code is of no use on Linux or
macOS, and .NET does not skip it there: it refuses the assembly (`BadImageFormatException: An attempt was made to
load a program with an incorrect format`). .NET has a setting to run named assemblies from their IL instead,
`DOTNET_ReadyToRunExcludeList`; `wpf-nt` finds the application's assemblies that carry such code (in its folder and
the folders below) and puts them on that list, so the application runs, a little slower at start than an IL-only
build (its methods are compiled as they are first called; .NET's own assemblies keep their compiled code).
`wpf-nt check` reports them ("ReadyToRun"). An assembly compiled this way from an AnyCPU project is still for any
processor; one from a project with a platform or runtime identifier is for that processor only, as above.

This is done by `wpf-nt` when it starts the application. With `wpf-nt --install` and a plain `dotnet App.dll`, set
`DOTNET_ReadyToRunExcludeList` (assembly names without `.dll`, separated by `;`) or `DOTNET_ReadyToRun=0` yourself;
assemblies an application downloads or generates later (plug-ins) are not on the list either.

## Windows Forms add-on

The archive and the tool package contain the Windows Forms add-on (`addons/winforms`). Windows Forms for `wpf-nt` is
[winforms-nt](https://github.com/iceteagroup/WinForms-NT) (a managed Windows Forms) with System.Drawing.Managed, taken
unchanged from the official IceTeaGroup.WinForms-NT and IceTeaGroup.SystemDrawing-NT packages on nuget.org (the version `eng/WPF-NT/WpfNt.props`
pins), the WPF/Windows Forms bridge, and facades with the identities of Microsoft's Windows Forms and System.Drawing
assemblies. WPF NT never builds winforms-nt itself.

Applications that need it: Windows Forms applications, WPF applications that use `WindowsFormsHost`, a Windows Forms
dialog or `System.Drawing`, and applications whose libraries reference Windows Forms in types that are loaded at start
(ILSpy). `wpf-nt check` says "Windows Forms: used by ..."; `--no-winforms` leaves the add-on out.

```sh
eng/WPF-NT/make-desktop-runtime.sh                                # addons/winforms from the IceTeaGroup.WinForms-NT package
wpf-nt --info                                                     # Windows Forms: add-on installed: WinForms-NT <version>, ...
```

Other add-ons (and a Windows Forms add-on of your own) go, as a folder with `wpf-nt-addon.json`, in

- `<installation>/addons/` (the unpacked archive, or `~/.local/share/wpf-nt/addons/`), or
- `~/.local/share/wpf-nt/addons/` for the .NET tool as well (the tool's own folder is replaced on every update), or
- any folder named with `--addon <folder>` or `WPFNT_ADDONS`.

What the add-on does: its assemblies join the framework in the application's private .NET root (`System.Windows.Forms`
1.0.0.0 of the package, to which references to Microsoft's 4.0.0.0 to 10.0.0.0 bind, `System.Windows.Forms.Primitives`, `System.Drawing.Common` as a facade to System.Drawing.Managed, which
replaces Microsoft's Windows-only one, `WindowsFormsIntegration`, `Microsoft.Web.WebView2.WinForms`), and forms are
shown as WPF NT windows. Details and limits: [COMPATIBILITY.md](COMPATIBILITY.md), "Windows Forms".

An add-on is a folder with a `wpf-nt-addon.json` (name, version, architecture, and its assemblies with their
versions); `wpf-nt` uses every add-on it finds whose architecture is the runtime's. The format is what
`eng/WPF-NT/tools/DesktopRuntime --addon` writes.

## Web content (WebView2)

Applications that use Microsoft's WebView2 control get WPF NT's stand-in over the platform's web engine. On Linux that
is WebKitGTK 4.1, which must be installed (`sudo apt install libwebkit2gtk-4.1-0`, `sudo dnf install webkit2gtk4.1`);
on macOS WKWebView, part of the system. Without WebKitGTK the application gets the exception WebView2 throws on a
Windows machine without the Edge runtime (`WebView2RuntimeNotFoundException`, naming the package), and most
applications show their own "WebView2 is not installed" message. `wpf-nt --info` shows whether the engine is found,
and `wpf-nt` warns before it starts an application that references WebView2 without it. What the stand-in covers:
[WEBVIEW.md](WEBVIEW.md).

## Troubleshooting

Start with `wpf-nt --info` (the machine) and `wpf-nt check <application>` (the application).

| Message or symptom | Meaning, and what to do |
|---|---|
| `no .NET 10 (or later) runtime found` / `no .NET runtime found` | Install the .NET 10 runtime ([Requirements](#requirements)), or name one with `--dotnet-root`. The message lists the installations that were found and their versions. |
| `... is a .NET Framework application` | Built for .NET Framework. Cannot run on .NET; it has to be rebuilt ([MIGRATION.md](MIGRATION.md)). |
| `... is published self-contained` | The folder has its own Windows runtime. Get the framework-dependent build. |
| `... published as a single file` | The application is inside a Windows launcher. Get a build as separate files. |
| `... is a native Windows program, not a .NET application` | Not .NET at all (or its `App.dll` is missing next to `App.exe`). `wpf-nt` cannot run it. |
| `... has no App.runtimeconfig.json next to it` | A library, or an incomplete copy. Copy the whole folder; or write a runtimeconfig and pass `--runtimeconfig`. |
| `... is built for .NET 11` | Newer than this runtime provides. A newer `wpf-nt` is needed. |
| `... is built for x64 processors only, and this macOS machine's .NET is arm64` | The main assembly is marked for one processor ([Processors](#processors-anycpu-x64-arm64-readytorun)). It needs the application's AnyCPU build; on Apple silicon an x64 .NET under Rosetta 2 with the `osx-x64` archive is the untested alternative. |
| `FileLoadException: ... The assembly architecture is not compatible with the current process architecture` | The same for a library of the application (or the main assembly with `--no-checks`): `wpf-nt check` lists them under "Other processors". |
| `BadImageFormatException: An attempt was made to load a program with an incorrect format` | An assembly with code compiled ahead of time for Windows (ReadyToRun) that `wpf-nt` did not put on `DOTNET_ReadyToRunExcludeList`: the application was started with `dotnet App.dll` or `--no-checks`, or loads the assembly from a folder outside its own. Set `DOTNET_ReadyToRun=0`. |
| `IOException: The system cannot open the device or file specified. : '<name>'. One or more system calls failed: lstat("...", ...)` | A named mutex (an application's single-instance check; the `dotnet` command's first run) could not get its folder. See "Temporary folders" below. |
| `no display: neither DISPLAY nor WAYLAND_DISPLAY is set` | Started outside a desktop session (ssh, a container). Use a session, `ssh -X`, or `xvfb-run -a wpf-nt run ...`. |
| `cannot open the X display ":0"` | `DISPLAY` is set but no X server answers, or it refuses this user (another user's session, a missing `XAUTHORITY`). |
| `warning: the application uses Windows Forms ... add-on is not installed` | See [Windows Forms add-on](#windows-forms-add-on). |
| The application ends at once, exit code 1 or 134, no window, no message | Often Windows Forms without the add-on (ILSpy does this), or an unhandled exception at start that a Windows GUI application has nowhere to show. Run it from a terminal with `--trace` and look at the end of the output. |
| `You must install or update .NET to run this application` / `Framework: 'Microsoft.WindowsDesktop.App', version ... not found` from the .NET host | The application did not get the private root: it was started with `dotnet App.dll` instead of `wpf-nt`, or it asks for a framework version above 10. `wpf-nt run --trace=launch,host App.dll` shows what the host resolved. |
| `EntryPointNotFoundException: Unable to find an entry point named 'X' in shared library 'user32'` | The application called a Win32 function the layer does not have. `wpf-nt check` lists them beforehand. Report it (below). |
| `DllNotFoundException: ... 'comctl32'` (or another Windows library) | A Windows library nothing answers for, or a native DLL of the application. Report it; an application's own native DLL cannot be supplied. |
| `TypeLoadException`, `MissingMethodException` naming `System.Windows.Forms` or `System.Drawing` types | A gap in winforms-nt or System.Drawing.Managed ([COMPATIBILITY.md](COMPATIBILITY.md), "Gaps in winforms-nt"). |
| `PlatformNotSupportedException: System.Drawing.Common is not supported on this platform` | The application uses GDI+ (`System.Drawing`) and the Windows Forms add-on, which replaces it, is not installed. |
| Text is wider or narrower, tool bars wrap | Windows fonts are missing; see "Fonts" above. |
| The window is tiny, or everything is too small on a HiDPI screen | The X11 backend takes the scale from the desktop's settings (XSETTINGS, `Xft.dpi`); `WPFNT_X11_SCALE=2` forces one. |
| Web content says WebView2 is missing | Install WebKitGTK ([Web content](#web-content-webview2)). |
| macOS: "cannot be opened because the developer cannot be verified", or a library fails to load | The archive was downloaded with a browser and is quarantined: `xattr -dr com.apple.quarantine <folder>` (`install.sh` does it). |
| A changed runtime or add-on seems not to be picked up | `wpf-nt --clear-cache`, then start again. |

**Temporary folders.** .NET keeps named mutexes (`new Mutex(false, "MyApp")`, the usual single-instance check) in
files: under `TMPDIR` on macOS, under `XDG_RUNTIME_DIR` on Linux, and in `~/.dotnet/corefx/Runtime/SharedMemory` when
the variable is not set. The folder must exist and belong to the user. The rules that follow from it:

- macOS: every process of a login session has `TMPDIR` (`/var/folders/.../T/`). In an environment without it (cron,
  `env -i`, some launchers), .NET 10.0.15 on Apple silicon decides between `TMPDIR` and the home folder by reading a
  buffer it has not written to, and creating a named mutex then fails, depending on what the memory held, with
  `lstat("", ...) == -1; errno == ENOENT`. `wpf-nt` therefore gives the application `TMPDIR` when it is unset or
  names no folder: the user's temporary folder (`getconf DARWIN_USER_TEMP_DIR`). This covers applications started by
  `wpf-nt`; the `dotnet` command itself (`dotnet tool install` in a script with an emptied environment) needs
  `TMPDIR` from its caller.
- Keep `TMPDIR` short: .NET also puts its diagnostics socket there, and a socket's path is limited to 104 bytes on
  macOS (the system's own folder has about 50). A long `TMPDIR` does not stop the application; diagnostic tools
  (`dotnet-trace`, `dotnet-counters`) then cannot attach.
- Linux: an `XDG_RUNTIME_DIR` that names no folder (left over from another session, or after `su`) makes named
  mutexes fail the same way; `wpf-nt` starts the application without the variable in that case. One that exists but
  belongs to another user (`sudo -u`) is refused by .NET: unset it.

**Getting a trace.** `wpf-nt run --trace=launch,win32 --trace-file ~/trace.log App.dll` writes what `wpf-nt` started (the
runtime, the .NET installation, the private root, the add-ons, the backend, the environment it set) and every Win32
import and call of the application. Add `host` for the .NET host's own trace (framework resolution), `startup` and
`render` for WPF NT's.

**Reporting an application that fails.** Open an issue in the WPF NT repository with:

1. the output of `wpf-nt --info`;
2. the output of `wpf-nt check --verbose <application>`;
3. the last lines of the application's output with `--trace=launch,win32` (the exception and its stack, if any);
4. the application's name, version and where its framework-dependent build can be downloaded, if it is public.

Do not attach the application's files.

## Verified applications

All on Linux x64, X11 with openbox under Xvfb, .NET 10.0.15.

### The probes

Three small applications in the repository, built as on Windows (`net10.0-windows`, `UseWPF`/`UseWindowsForms`,
against Microsoft's reference assemblies), which check their own results; the exit code is the number of failed checks.
`tests/WPF-NT/Runner/test-runner.sh` runs them through an installed `wpf-nt` (66 checks of its own with the add-on, among them the
refusals above with their exit codes), from the packed archive and from the .NET tool package, in an empty home folder
with an empty environment.

| Probe | What it checks |
|---|---|
| `tests/WPF-NT/Apps/Win32CompatProbe` | 82 checks: P/Invokes into user32, gdi32, msimg32, imm32, shcore, dwmapi, uxtheme, comctl32, kernel32, shell32 and ntdll against WPF's view of its window, the `HwndSource` cast and hooks, a layered glow window as ControlzEx makes one |
| `tests/WPF-NT/Apps/ProcessLaunchProbe` | 13 checks: a Windows .NET executable started as a child process, with redirected streams, arguments, working directory and exit code |
| `tests/WPF-NT/Apps/WinFormsCompatProbe` | 23 checks: a Windows Forms application through the add-on |
| `tests/WPF-NT/Apps/ClrMdProbe` | A Windows application that reads the stacks of a running .NET process with ClrMD (run by CI through the build tree, not part of `test-runner.sh`) |

### ILSpy 10.1.1

The official release, unmodified: `ILSpy_binaries_10.1.1.8388-x64.zip` from
`https://github.com/icsharpcode/ILSpy/releases/download/v10.1.1/` (4,113,557 bytes, SHA-256
`24b02fbc306948c1163ec6ed0cd1c1f720a54d100eb22d356547c9245c1b73d5`; MIT). ILSpy uses Windows Forms, so it needs the
add-on.

```sh
sha256sum ILSpy_binaries_10.1.1.8388-x64.zip      # compare with the hash above
mkdir ~/apps/ILSpy && unzip ILSpy_binaries_10.1.1.8388-x64.zip -d ~/apps/ILSpy
wpf-nt check ~/apps/ILSpy                         # the report shown above
wpf-nt run ~/apps/ILSpy/ILSpy.exe
```

Run this way from a `wpf-nt` installed from the packed archive into an empty home folder, with the add-on built from
winforms-nt `5f38984`: the main window with its default assembly list, the assembly tree expanded with the keyboard to
a namespace and a type, the type decompiled to C# (the screenshot at the top), and Alt+F4 ending the process with exit
code 0. The longer session with the same release (themes, search, floating panes, options, the session restored at the
next start), what was fixed in WPF NT for it and what is left: [COMPATIBILITY.md](COMPATIBILITY.md), "ILSpy".
`tests/WPF-NT/Compat/ILSpy/run-ilspy.sh --release` downloads, verifies, unpacks and starts it.

### LINQPad 9

LINQPad 9.12.5 (the portable zip from linqpad.net, unmodified, closed source) runs queries with `wpf-nt`, but not by
`wpf-nt run LINQPad9.exe`: its zip has Windows launchers that host .NET themselves and resolve assemblies LINQPad ships
compressed inside another assembly. `tests/WPF-NT/Compat/LinqPad/run-linqpad.sh <LINQPad folder>` does what the
launcher would: it starts `LINQPad.GUI.dll` with `wpf-nt --runtimeconfig <a generated one> --startup-hook
<LinqPadLaunchHelper.dll>`, a small startup hook from the repository that resolves those assemblies. LINQPad's files
are not changed. It needs the Windows Forms add-on, and WebKitGTK for HTML results.

Known issues: there is no launch path without the helper yet, and the gaps in winforms-nt and in the WebView2 stand-in
apply. (Queries that use a database connection used to end the GUI, a fault inside .NET's diagnostics library, which
LINQPad uses in-process; the compatibility layer now turns that fault into a failed call.) What works (the editor, the
dark theme, samples, F5 with HTML results and data grids, the demo database), with screenshots:
[COMPATIBILITY.md](COMPATIBILITY.md), "LINQPad". This was verified with the runtime made from source, not again from
an installed archive.

## Security notes

- **The application runs as you.** `wpf-nt` is not a sandbox: an application started with it has your user's rights
  (your files, your network, your session), like any program you start. The compatibility layer does not confine
  anything; Windows security concepts it answers for (`IsUserAnAdmin`, tokens) are answers, not enforcement. Run
  applications you would run on Windows; for others use the containment you would use for any Linux program (a
  separate user, a container, Flatpak-style sandboxes).
- **Managed code only.** No Windows code is loaded, so Windows malware in native form does not run, but .NET code in
  the application does, with full rights.
- **`wpf-nt check` does not run anything** of the application: it only reads the metadata of its files.
- **The emulated registry** is a plain JSON file, `~/.config/wpfnt/registry.json` (`$XDG_CONFIG_HOME/wpfnt/`; or
  `WPFNT_REGISTRY_FILE`), shared by all applications of the user, readable and writable by the user only as far as
  the file's permissions say. Applications store settings there, and sometimes license keys or recently used paths, in
  clear text, as they do in the Windows registry. `HKEY_LOCAL_MACHINE` is per user too: nothing is system-wide, and
  there is no access control. `WPFNT_REGISTRY=memory` keeps everything in memory for one run. Deleting the file resets
  the registry.
- **The private .NET roots** (`~/.cache/wpf-nt`) hold a copy of the `dotnet` host and links; they contain no secrets
  and can be deleted at any time. Child processes of the application find `dotnet` there first on their `PATH`.
- **Startup hooks.** The compatibility layer is a .NET startup hook of the framework, so it is also in the child .NET
  processes the application starts from the private root. `--startup-hook` and `DOTNET_STARTUP_HOOKS` load more code
  into the application: only name hooks you trust.
- **`install.sh`** writes only under your home folder and needs no root. `--install <dotnet root>` is the one command
  that changes a .NET installation.
- **Downloads.** Verify archives against `SHA256SUMS`. The archives are not signed.

## FAQ

**Is this Wine?** No. Wine runs Windows programs by implementing Windows. `wpf-nt` runs the managed code of .NET
applications on a WPF that is itself built for Linux and macOS, and answers the few hundred Windows calls such
applications typically make themselves. It cannot run native Windows programs.

**Do I need Windows, a Windows license, or Microsoft's Desktop Runtime?** No. Only the .NET runtime of your system.

**Can I run a .NET Framework 4.8 application?** No. The runtime is different; the application must be rebuilt for
.NET, which the IceTeaGroup.WPF-NT SDK makes a small change for many projects ([MIGRATION.md](MIGRATION.md)).

**How do I know which kind of application I have?** `wpf-nt check App.exe` says: framework-dependent, self-contained,
single file, .NET Framework, or native.

**The vendor only ships a self-contained or single-file build.** Then `wpf-nt` cannot run it. If you have the sources,
`dotnet publish --self-contained false` makes the build it needs.

**Does the application need to be changed or recompiled?** No, and `wpf-nt` writes nothing into its folder.

**Where do the application's settings go?** Where .NET maps Windows' folders: `~/.config`, `~/.local/share`,
`~/Documents`; registry values into `~/.config/wpfnt/registry.json`.

**Can it run headless, in CI?** `--backend Headless` runs without any window (the probes run so); `xvfb-run -a wpf-nt
...` gives the application a virtual X display.

**Does it work on Wayland?** Yes, on the native Wayland backend (verified under Weston and Sway); where it cannot run, through SDL3 (when the archive carries it or the system has `libSDL3`; the .NET tool
install has no SDL3 of its own), otherwise through XWayland with the X11 backend ([FEATURES.md](FEATURES.md)).

**Does it work on macOS?** It is built for macOS, and the project's macOS workflow packs it on a Mac (Apple silicon)
and runs `test-runner.sh` and the probes there. The first runs found three macOS-only problems (the symbols of
functions imported by ordinal, `TMPDIR` for named mutexes, x64-only assemblies on arm64), which are fixed or
reported now; until a run of that workflow passes completely, treat macOS as unverified. No application beyond the
probes has been tried on a Mac.

**The application is built for x64 and my Mac has Apple silicon.** If its main assembly is for any processor it
runs; `wpf-nt check` says which it is. See [Processors](#processors-anycpu-x64-arm64-readytorun).

**Where does Windows Forms come from?** From the official IceTeaGroup.WinForms-NT package on nuget.org: the runner's Windows Forms
add-on carries its assemblies unchanged, and IceTeaGroup.WPF-NT SDK projects with `UseWindowsForms` reference the package.

**Can I use the framework without `wpf-nt`?** `wpf-nt --install <dotnet root>` copies it into a .NET installation (a
container image, for example); `dotnet App.dll` then runs on WPF NT.

**How is it versioned?** With the IceTeaGroup.WPF-NT package: `wpf-nt --version` prints that version, the WPF NT commit and the copyright. The
framework inside keeps the version 10.0.15 of the dotnet/wpf release it comes from.

**Is the performance comparable?** WPF NT renders on the CPU with its own engine ([PERFORMANCE.md](PERFORMANCE.md));
`wpf-nt` adds the start of one small .NET program (the launcher) before the application.
