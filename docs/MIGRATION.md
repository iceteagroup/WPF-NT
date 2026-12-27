# Moving a Visual Studio WPF project to WPF NT

A WPF project made in Visual Studio (or with `dotnet new wpf`) builds and runs on WPF NT when one line changes: its
`Sdk` attribute names the `IceTeaGroup.WPF-NT` package instead of `Microsoft.NET.Sdk`.

```xml
<Project Sdk="Microsoft.NET.Sdk">                <!-- before (or Microsoft.NET.Sdk.WindowsDesktop) -->
<Project Sdk="IceTeaGroup.WPF-NT/1.0.0-preview.1">   <!-- after: WPF NT, version of the package -->
```

(An application that cannot be rebuilt, because there are only its Windows binaries, may still run: `wpf-nt`, the
runner, starts framework-dependent .NET 6 to 10 applications built for Windows as they are. See [RUNNER.md](RUNNER.md).)

Everything else stays: `net8.0-windows` (or any `-windows` target framework), `UseWPF`, `UseWindowsForms`,
`App.xaml`, `Resource` and `Content` items, `app.manifest`, `ApplicationIcon`, NuGet packages built for Microsoft's
WPF (MahApps.Metro, CommunityToolkit.Mvvm, Microsoft.Xaml.Behaviors.Wpf, Microsoft.Extensions.Hosting, ...). Then:

```sh
dotnet run                                   # Linux (X11), macOS, Windows: the application on WPF NT
dotnet build                                 # for the machine's RID (bin/Debug/net8.0-windows/linux-x64/...)
dotnet publish -c Release -r linux-arm64     # or linux-x64, osx-arm64, osx-x64 (with an .app bundle), win-x64
```

The version can also go in `global.json` once for a whole solution (then `<Project Sdk="IceTeaGroup.WPF-NT">`):

```json
{ "msbuild-sdks": { "IceTeaGroup.WPF-NT": "1.0.0-preview.1" } }
```

In a solution, switch every project that uses WPF (the application and its WPF class libraries); projects without WPF
(`netstandard2.0`, plain `net8.0` libraries) stay on `Microsoft.NET.Sdk`.

## Where the package comes from

`IceTeaGroup.WPF-NT` releases are on nuget.org (`1.0.0-preview.1` and later). CI builds are artifacts of the "WPF NT packages" runs (no
feed), and the package can be made locally by `eng/WPF-NT/pack-sdk.sh` (docs/PACKAGING.md). MSBuild's SDK resolver finds it in
the NuGet feeds of the project's `NuGet.config` or in the NuGet cache (`~/.nuget/packages/iceteagroup.wpf-nt/<version>`). A
repository whose `NuGet.config` clears the sources (`<clear />`) does not see a feed configured for the user: restore
any project that uses the package once (it is then in the cache), or add the feed there.

The package needs the .NET 10 SDK (WPF NT is built for .NET 10, and so is its markup compiler). A `global.json` that
pins an older SDK (`"version": "8.0.300", "rollForward": "feature"`) stops the build before the SDK is resolved: let it
roll forward to .NET 10 (`"rollForward": "latestMajor"`), or install .NET 10 next to it and change the pin.

## What the SDK does with a project made for Microsoft's WPF

| | |
|---|---|
| Target framework | `net5.0-windows` to `net10.0-windows` (with or without a Windows version such as `net8.0-windows10.0.19041.0`), `netcoreapp3.x` and .NET Framework (`net462`, `net48`, ...) keep their name, which becomes an alias of `.NETCoreApp` 10.0 without a target platform: output folders (`bin/Debug/net8.0-windows/<rid>/`), `Condition="'$(TargetFramework)' == 'net8.0-windows'"` and project references keep working, and the application runs on .NET 10 on every operating system. `WpfNtMapTargetFramework=false` turns this off. |
| Several target frameworks | `<TargetFrameworks>net472;net8.0-windows</TargetFrameworks>` builds one: the newest `-windows` one, else `netcoreapp3.x`, else the newest .NET Framework one (one WPF NT serves them all). |
| Language version | The C# version the project had (the default of its .NET version: 12 for `net8.0-windows`, 7.3 for .NET Framework) unless it sets `LangVersion`, so that its code compiles as before. `WINDOWS` is defined for `-windows` target frameworks. |
| `UseWPF`, `UseWindowsForms`, `EnableWindowsTargeting`, `ImportWindowsDesktopTargets` | Accepted; Microsoft's WindowsDesktop targets and frameworks are not used. `UseWindowsForms` brings winforms-nt (below). |
| RuntimeIdentifier | The machine's RID (also when the project lists `win-x64;win-arm64` in `RuntimeIdentifiers`), or the one given with `-r`. |
| Packages for Microsoft's WPF | Their Windows or .NET Framework assets are restored and bound to WPF NT; their `Microsoft.WindowsDesktop.App.WPF` framework reference is dropped (docs/PACKAGING.md, "Third-party WPF packages"). A package that needs Windows Forms (a `Microsoft.WindowsDesktop.App` framework reference, also one NuGet does not report for assets found through the Windows fallback: the package's nuspec is read) brings winforms-nt in, as on Windows it gives the project Windows Forms without `UseWindowsForms` (AvalonEdit does; ILSpy relies on it). NuGet's NU1510 (a package reference the .NET 10 framework already has) is not reported. |
| Modern controls | `WpfNt.Modern` (WPF NT's additional controls, in the namespace `System.Windows.Controls`) is not referenced by a project made for Microsoft's WPF (a `-windows`, `netcoreapp3.x` or .NET Framework target framework): a type of the application or of one of its libraries with the name of one of them would be ambiguous wherever `System.Windows.Controls` is imported (ILSpy: the decompiler's `Stepper`). `WpfNtModernControls=true` references it. |
| Win32 calls | Next to Linux and macOS applications: WPF NT's Win32 compatibility layer (`WpfNt.Win32Compat`, its native library for the RID and a startup hook in `runtimeconfig.json`), which answers the user32, kernel32, gdi32, dwmapi, shell32, ntdll, ... calls applications and their packages make (ControlzEx, WPF UI) on WPF NT's platform (docs/COMPATIBILITY.md). `WpfNtWin32Compat=false` leaves it out. Not on Windows, and not with NativeAOT (no startup hooks). |
| Registry | Next to Linux and macOS applications: WPF NT's `Microsoft.Win32.Registry`, an emulated registry kept in `~/.config/wpfnt/registry.json` (`WPFNT_REGISTRY_FILE`; `WPFNT_REGISTRY=memory` keeps it in memory). It answers the theme (`Themes\Personalize` AppsUseLightTheme), the accent color (`DWM`, `Explorer\Accent`) and the Windows version (10.0.19045, as the compatibility layer) from WPF NT; what the application writes is kept. dotnet/runtime's assembly throws outside Windows. `WpfNtRegistry=false` leaves it out. |
| `Microsoft.Win32.SystemEvents` | WPF NT's (in every package build): handlers can be added on every platform (dotnet/runtime's throws outside Windows); `UserPreferenceChanged`, `DisplaySettingsChanged`, `PowerModeChanged` and `TimeChanged` are raised from the notifications WPF receives; timers and `InvokeOnEventsThread` work. |
| `HwndSource` created by the application | Outside Windows, `new HwndSource(...)` (a tray icon's callback window, hot keys, notifications) is a window of the compatibility layer: it has a handle, `FindWindow`, `SendMessage` and `PostMessage` reach its hooks, `HwndSource.FromHwnd` finds it. It is never shown. |
| WebView2 | Off Windows, the `Microsoft.Web.WebView2` package's assemblies are replaced by WPF NT's stand-in over the platform's web engine (WebKitGTK on Linux: `libwebkit2gtk-4.1-0`; docs/WEBVIEW.md). On Windows Microsoft's WebView2 is kept. `WpfNtWebView2=false` keeps Microsoft's everywhere. |
| Windows Forms | `UseWindowsForms`: the SDK adds the official IceTeaGroup.WinForms-NT package from nuget.org (winforms-nt as `System.Windows.Forms`, with System.Drawing.Managed through its SystemDrawing-NT dependency) at the version this IceTeaGroup.WPF-NT package pins, and WPF NT's WindowsFormsIntegration (`WindowsFormsHost`, `ElementHost`; docs/INTEROP.md). A project that references WinForms-NT itself keeps its version; `WpfNtWindowsForms=false` ignores `UseWindowsForms`. A package that needs Microsoft's Windows Forms framework gives warning WPFNT1001 unless the project sets `UseWindowsForms`. The IceTeaGroup.WPF-NT package itself never contains winforms-nt. |
| macOS | `dotnet publish -r osx-arm64` (or `osx-x64`) also writes `<AssemblyName>.app` next to the published files (`Contents/MacOS` with the application, an `Info.plist`; `WpfNtMacBundleIdentifier`, `WpfNtMacIcon` for an `.icns`; `WpfNtMacAppBundle=false` leaves it out). |
| `app.manifest`, `ApplicationIcon` | Embedded as on Windows (the Windows executable of a `win-x64` build has them; elsewhere they are unused). |

## Visual Studio

On Windows, a project switched to `IceTeaGroup.WPF-NT` is an ordinary SDK-style .NET 10 project for Visual Studio (Visual Studio
2026; 2022 17.14 builds .NET 10 with a warning): Build, F5 and Ctrl+F5 build it with Visual Studio's MSBuild, which
runs on .NET Framework, so the package carries the markup compiler built for it (`tools/net472`; `dotnet build` uses
`tools/net10.0`), and start the application's executable (`bin/Debug/net8.0-windows/win-x64/App.exe`), which runs on
WPF NT's native Windows backend.

The XAML designer is not WPF NT: Visual Studio's designer runs Microsoft's WPF and needs a project that references
it. To design a window, build with Microsoft's WPF while designing: set `WpfNtMicrosoftWpf=true` (an environment
variable before starting Visual Studio, or a property in a `Directory.Build.props` you do not commit); the project
then builds exactly as with `Microsoft.NET.Sdk` (on Windows only). Unset it to run on WPF NT again. A package
without `tools/net472` (versions before this change) stops a Visual Studio build with WPFNT1003; `dotnet build` works.

Verified: the package's `tools/net472` markup compiler is built from the same sources as `tools/net10.0` (it is the
build Visual Studio uses for WPF NT's own solution). A Visual Studio build of a switched project has not been run yet
(no Windows machine here); the Windows job of the SDK switch check (`wpfnt-packages.yml`, input `sdk_switch_apps`)
builds the projects with `dotnet build` on Windows.

## Known limits

- **One target framework**: a project with several target frameworks builds one of them (above); a .NET Framework
  build needs Microsoft's WPF.
- **.NET 10**: the code is compiled for .NET 10. Projects that do not build for .NET 10 with Microsoft's WPF either
  do not build here: MahApps.Metro's own sources (CsWin32 0.3.162: `using System.Runtime.CompilerServices;` inside
  `namespace Windows.Win32` finds the generated `Windows.Win32.System` namespace) fail the same way on Windows with
  `net10.0-windows`.
- **Windows Runtime APIs** (`net8.0-windows10.0.19041.0` projects that call `Windows.*` APIs through the Windows SDK
  projections) do not compile: the projections are not referenced.
- **Win32 interop**: calls the compatibility layer does not implement return documented defaults
  (docs/COMPATIBILITY.md, "Function table"); `HwndHost`, `CreateWindowEx` and visible `HwndSource` windows are not
  available off Windows. Tray icons are not shown (`Shell_NotifyIcon` is accepted without effect).
- **winforms-nt and System.Drawing.Managed gaps** (separate repository): `Bitmap.GetHicon` throws
  `PlatformNotSupportedException` (WPF UI's `NotifyIcon` stops there); see docs/COMPATIBILITY.md, "Gaps in
  winforms-nt".
- **NativeAOT**: no Win32 compatibility layer (startup hooks are not supported).
- **Case-sensitive file systems** (Linux): a repository whose files differ in case from the names MSBuild looks for
  (`Directory.Build.Props`, `Directory.packages.props`) builds differently on Linux than on Windows and macOS. That is
  the repository, not WPF NT (MSBuild properties `_DirectoryBuildPropsFile`, `DirectoryPackagesPropsPath` can point to
  such files without editing them).
- **A PackageReference instead of the Sdk line** is not enough for an application: the SDK has to act before NuGet's
  restore (the target framework becomes .NET 10, the RuntimeIdentifier is set), and a package's build files are only
  imported after restore. The package as a `PackageReference` serves code-only class libraries (docs/PACKAGING.md,
  "Class libraries").

## ILSpy

ILSpy 10.1.1 (github.com/icsharpcode/ILSpy, MIT; tag `v10.1.1`, commit `1377eb6e`, the newest release whose application
is WPF) builds from source and runs on Linux with the Sdk line of three projects changed (`ILSpy`, and its two
plug-ins `ILSpy.ReadyToRun` and `ILSpy.BamlDecompiler`); the decompiler libraries are not WPF and stay as they are.

![ILSpy on WPF NT, its Dark theme: the assembly tree and a method of System.Linq decompiled to C#](images/sdk-switch/ilspy-dark.png)
![ILSpy on WPF NT, its Light theme](images/sdk-switch/ilspy-light.png)
![ILSpy on WPF NT: the search pane docked above the decompiled code](images/sdk-switch/ilspy-search.png)

```sh
git clone --depth 1 --branch v10.1.1 https://github.com/icsharpcode/ILSpy && cd ILSpy
sed -i 's#<Project Sdk="Microsoft.NET.Sdk">#<Project Sdk="IceTeaGroup.WPF-NT/<version>">#' \
  ILSpy/ILSpy.csproj ILSpy.ReadyToRun/ILSpy.ReadyToRun.csproj ILSpy.BamlDecompiler/ILSpy.BamlDecompiler.csproj
# global.json pins the .NET 11 SDK: "version": "10.0.100", "rollForward": "latestMajor" (this tag builds with .NET 10)
export AppendRuntimeIdentifierToOutputPath=false     # the plug-ins build into the application's output folder
for p in ILSpy ILSpy.ReadyToRun ILSpy.BamlDecompiler; do dotnet build $p -c Release; done
ILSpy/bin/Release/net10.0-windows/ILSpy
```

What it needs besides the Sdk lines is its environment, not WPF NT: PowerShell 7 (`pwsh`: ILSpy's build runs
`BuildTools/update-assemblyinfo.ps1` on every operating system), the SDK pin, and an IceTeaGroup.WPF-NT package packed with
winforms-nt (ILSpy uses `System.Windows.Forms.Screen`, a Windows Forms dialog and `ImageList` resources). Verified on
Linux x64 (X11, Xvfb and openbox, real pointer and keyboard input through xdotool): the main window with its AvalonDock
layout; the assembly tree with its icons, tooltips, context menus and keyboard-less navigation; opening an assembly
(WPF NT's file dialog); decompiling types and members to C# in AvalonEdit with syntax colouring and folding; rich
tooltips on hover and hyperlink navigation between types and assemblies; back and forward; the search pane; the
language (C#, IL, IL with C#, ReadyToRun from the plug-in) and language version combo boxes; menus, the toolbar and its
tooltips; tabs ("Decompile to new tab"); the analyzer pane; the metadata tables with DataGridExtensions' column
filters; the Options dialog and its tabs; the About page; the six themes, switched live; the splitters; panes that
float (from the pane menu, or dragged out by their header), move by their own title bar, dock again from the pane
menu, auto-hide and fly out; "Reset layout"; the window's bounds, state, theme and layout saved on exit and restored.

What WPF NT had to learn for it (tests: `DockingHostTests`, `Win32WindowClassTests`):

- **Build**: Windows Forms through AvalonEdit's framework reference, and `WpfNt.Modern` left out of projects made for
  Microsoft's WPF (the table above).
- **`Window.SourceInitialized`** was never raised outside Windows; ILSpy restores its window there.
- **`Window.Owner` after the window is created** was ignored (AvalonDock owns its floating windows once they are loaded).
- **`HwndHost` with an `HwndSource` of its own** (AvalonDock's floating windows and auto-hide panes) showed nothing.
- **Chrome drawn through Win32** by the shell integration library that AvalonDock carries: the floating windows had
  the window manager's frame around AvalonDock's own title bar and could not be moved by it.
- **`Window.RestoreBounds`** was empty outside Windows: ILSpy saved no bounds and started at its default size (the
  rest of the session, the theme, the layout and the selected node, was restored).
- **Win32 compatibility layer**: `SetWindowsHookEx` (AvalonDock's focus hook; the application stopped there at
  start), `RegisterClassEx`/`CreateWindowEx` message windows, `GetCurrentThemeName`, carets, and other defaults
  (docs/COMPATIBILITY.md); the application data folder in an account that has no `~/.config` yet.

Not working: docking a floating window by dragging it onto AvalonDock's drop targets (it follows `WM_MOVING` and
`WM_EXITSIZEMOVE`, which are not synthesized; the pane menu's "Dock" works); "Add shell integration" and "Open
containing folder" (the Windows shell); the Options dialog's font list has no entry for Consolas where it is not
installed (the editor uses the substitute). Not tried: the update check, saving a project, PDB generation, BAML and
ReadyToRun output beyond loading the plug-ins.

## Applications tried

`tests/WPF-NT/Compat/SdkSwitch/apps.json` lists open-source WPF applications (MIT) converted by changing their Sdk
line only, with the commit tried, what was needed besides the Sdk line in this environment, and the result;
`tests/WPF-NT/Compat/SdkSwitch/sdk-switch.sh` clones them at those commits, switches them and builds them (the
`sdk_switch_apps` input of `wpfnt-packages.yml` runs it on Linux, macOS and Windows). Screenshots of the runs on Linux:
`docs/images/sdk-switch/`.

## Web pages

The Sdk switch applies to browser targets too: a project on `Sdk="IceTeaGroup.WPF-NT/<version>"` builds a web page with
`dotnet publish -c Release -r browser-wasm` (or `<RuntimeIdentifier>browser-wasm</RuntimeIdentifier>`). This was run
with a `net10.0` project made for the package; a project with a `-windows` target framework has not been built for the
browser. What to expect ([WASM.md](WASM.md)):

- The SDK generates the page's entry point from `App.xaml` (unless the project has a `StartupObject`), and the
  application's main window is the page.
- Blocking calls (`ShowDialog`, `MessageBox.Show`, `Dispatcher.PushFrame`) work in Chrome and Edge 137 and later;
  in other browsers they throw `PlatformNotSupportedException` naming their asynchronous forms
  (`ShowDialogAsync`, `MessageBox.ShowAsync`, ...), which work everywhere, the desktop included.
- Not in a page: the Win32 compatibility layer (P/Invokes into user32 and friends fail), Windows Forms, WebView2,
  media, printing, the registry, threads, and packages that need any of them. A migrated application that runs on
  Linux through those does not run in a page without changes. Only the path of `tests/WPF-NT/Packaging/BrowserApp`
  (a project made for the package) has been built for the browser; no application migrated from Microsoft's WPF has.

# Converting other XAML projects: wpf-nt-import

A WPF project needs only its SDK changed (above). Projects written for other XAML frameworks need their XAML and C#
converted: `wpf-nt-import` does that, for

1. **WinUI 3** (`Microsoft.UI.Xaml`, the Windows App SDK), including single-project multi-platform ones, and **UWP**
   (`Windows.UI.Xaml`; the same rules, with the UWP namespaces);
2. **Uno Platform**, with the rules of WinUI, whose API it implements: single projects of the `Uno.Sdk` and the older
   layout with a shared project (what is specific to it: "From Uno Platform" below);
3. **Avalonia** (`.axaml`, `<Style Selector="Button.primary:pointerover">`, `Classes="..."`, styled and direct
   properties), and other XAML dialects with their own property system and CSS-like selector styles. The tool finds the
   framework's root namespace from the project (the package its C# `using`s name), so it does not depend on one
   framework's names.

The tool recognizes the source framework by itself: there is no option to choose it.

It is a .NET tool (any OS with .NET 10); the converted project is a `<Project Sdk="IceTeaGroup.WPF-NT">` project that builds
anywhere WPF NT does.

```sh
dotnet tool install -g IceTeaGroup.WPF-NT.Import --prerelease   # or: dotnet tool update -g IceTeaGroup.WPF-NT.Import --prerelease
wpf-nt-import MyApp/MyApp.csproj                 # or the project's folder; writes MyApp.WpfNt/ next to it
wpf-nt-import MyApp -o ../MyApp.WpfNt --force    # another folder; --force writes to a non-empty one
cd MyApp.WpfNt && dotnet build                   # left items in C# are build warnings: "wpf-nt-import: RULE ..."
```

Only the left items in C# are build warnings. Those in XAML are comments in the file, and those of the project itself
(packages, references, features) are only in `IMPORT-REPORT.md`: read the report for the whole list.

Options: `-o/--output <folder>`, `--force`, `--sdk-version <v>` (the WPF-NT version written to `global.json`; default
the tool's), `--no-analyzers`, `--version`. The source project is never changed.

**With an AI agent**: `wpf-nt-import install-skill` installs the `wpf-nt-import` skill for the agents it finds (Claude
Code; GitHub Copilot; Cursor, Codex, Gemini CLI and Junie, which share `~/.agents/skills`), or in the skills folder named
after it; `uninstall-skill` removes it. Then "import MyApp to WPF NT" is enough (in Claude Code also `/wpf-nt-import MyApp`): the agent runs the tool, works through
the report, fixes the build, runs the application and compares it with the original. The skill is
[skills/wpf-nt-import/SKILL.md](../skills/wpf-nt-import/SKILL.md): the command installs the latest one from this
repository's `main`, and the copy in the tool when GitHub cannot be reached (an installed skill then stays). Run it again
to update the skill. `skills/wpf-nt-import.zip` is the download, for agents that take skill files: after a change to the
skill, run `eng/WPF-NT/import/pack-skill.sh`.

## What it writes

| File | What |
|---|---|
| `<Name>.csproj` | `<Project Sdk="IceTeaGroup.WPF-NT">`, `net10.0`, the source's `Nullable`, `ImplicitUsings`, `RootNamespace`, `AssemblyName`...; `StartupObject` when the source had its own `Main`; package references kept (the source UI framework's removed, each kept one reported to check); images and fonts as `Resource` items; the analyzers (`.wpf-nt-import/`) and the XAML files as `AdditionalFiles` |
| `global.json` | `{ "msbuild-sdks": { "IceTeaGroup.WPF-NT": "<version>" } }` |
| `*.xaml`, `*.xaml.cs` | the converted XAML (any `*xaml` extension becomes `.xaml`) and code-behind; other C# files converted alike |
| `*.resx` | `.resw` files (the same format) |
| `IMPORT-REPORT.md`, `import-report.json` | what was converted, approximated and left, per rule, file and line |

WinUI theme keys the application uses that WPF NT's Fluent theme names differently become an `m:ResourceAliases`
(docs/MODERN.md) in `App.xaml`'s merged dictionaries, inline: a dictionary loaded through `ResourceDictionary.Source` is
copied into a plain `ResourceDictionary`, which would hand out the alias entries instead of the resources.

Package manifests, certificates and launch settings are not copied, nor the platform heads of a single-project
multi-platform app (`Platforms/Android`, `iOS`, `MacCatalyst`, `WebAssembly`, `Desktop`, `Windows`...: a WPF NT
application has one entry point, `App.xaml`, for every platform). Everything else is copied as it is. The files of the
shared projects a project imports (`<Import Project="..\Shared\Shared.projitems" />`, the older multi-head layout) are
converted with the project's: import the head that builds for Windows. The projects next to it that only start the
application on a platform (`App.Desktop`, `App.Browser`) are reported, with what else their `Main` does (`PROJECT-HEAD`). A
solution in the project's folder keeps the converted project only. A folder without a project lists the projects below it.

**Packages**: the source framework's are removed: for a selector-style dialect, every package with a part named after
its root namespace (or starting with it: `Root`, `Root.Desktop`, `RootUI.Diagnostics`); a library's adapter to the
framework (`Library.Root`) becomes the library itself, at the latest version (`Version="*"`, to pin; ReactiveUI at 20,
the version its adapter used). Versions kept
centrally (`Directory.Packages.props`, `$(Property)` versions) are written to the project, with
`ManagePackageVersionsCentrally` off. `Nullable`, `ImplicitUsings` and `LangVersion` of a `Directory.Build.props` are
written to it too; with `ImplicitUsings`, `ImportedGlobalUsings.cs` has the two usings WPF projects do not get
(`System.IO`, `System.Net.Http`). A WinUI project built with a
project SDK of its own (`<Project Sdk="Name.Sdk">`) got usings of the XAML namespaces and packages implicitly: the
converted project has `ImplicitUsings`, `Nullable`, global usings of `System.IO` and WPF's namespaces (`System.Windows`,
`.Controls`, `.Data`, `.Input`, `.Media`, `.Navigation`, in `ImportedGlobalUsings.cs`) and the `Microsoft.Extensions` packages (logging, dependency injection,
hosting, configuration, HTTP) its code uses; the SDK's other features (`NameFeatures`) are reported, and its own
namespaces (`Name.*` in C#, `using:Name.*` in XAML) removed (unused XAML namespaces, attached properties and statements
on them) or reported (elements).

**Converted** means the WPF NT equivalent; **approximated** a close one whose behavior to check (the report says what
differs); **left** is not converted: the XAML gets `<!-- wpf-nt-import: RULE (IMPORT-REPORT.md#rule) ... -->` above the
element (an unknown element then fails the build at that line), the C# a `#warning wpf-nt-import: RULE ...` line above
the statement or member (the build lists it; the error the code causes, if any, is on the next line). The report's
headings are the rules, so each marker links to its explanation.

## From WinUI 3, UWP and Uno Platform

**XAML**

| WinUI | WPF NT |
|---|---|
| `xmlns:x="using:App.Views"` | `xmlns:x="clr-namespace:App.Views"` |
| `{ThemeResource Key}` | `{DynamicResource Key}` (legacy `SystemControl*` keys through aliases in `App.xaml`) |
| `{x:Bind Path}` (default OneTime) | `{Binding Path, Mode=OneTime, ElementName=<root>}`: x:Bind paths start at the page's code-behind, so the root gets an `x:Name` (in a `DataTemplate`: relative to the item, as `x:DataType`); the code-behind calls `XBind.Initialize(this)` after `InitializeComponent()`, which reads those bindings again when the page loads, as x:Bind does (properties set later in the constructor, without change notifications, show) |
| `{x:Bind Element.Property}` (a path from a named element, e.g. `ContentFrame.CanGoBack`) | `{Binding Property, ElementName=Element}` (x:Bind reads the page's field; a WPF binding cannot read fields) |
| `Visibility="{x:Bind IsOpen}"` (a boolean: `Is`/`Can`/`Has`/`Show`/`Should`/`Allow` names) | `m:Visible.IsVisible="{Binding IsOpen}"` (x:Bind converts a boolean to `Visibility` itself) |
| `Frame` (XAML and `new Frame()`) | `NavigationUIVisibility="Hidden"`, `JournalOwnership="OwnsJournal"`: no navigation bar and its own back stack, as WinUI's; WPF's navigation completes asynchronously, so code that reads `Content` right after `GoBack()` sees the previous page |
| `{x:Bind}` to a method (events, functions), `BindBack` | left: a Command, a handler, a converter |
| `x:Load="False"` / bound | `Visibility="Collapsed"` / `m:Visible.IsVisible` (approximated: the element is created) |
| `x:Uid` | removed and reported (WPF does not apply resource strings by id: bind them) |
| `x:String`, `x:Double`, `x:Int32`, `x:Boolean`... | `sys:String`... (`clr-namespace:System;assembly=mscorlib`) |
| `XamlControlsResources` | removed; `ThemeMode="System"` on the `Application` (WPF NT's Fluent theme) |
| `ResourceDictionary.ThemeDictionaries` | `m:ThemeDictionaries` with `Light` and `Dark`, merged: it exchanges them with the application's `ThemeMode` (docs/MODERN.md); `Default` is the theme without a dictionary of its own; `HighContrast` reported |
| `<StaticResource x:Key="A" ResourceKey="B" />` in a dictionary | `m:ResourceAlias x:Key="A" Target="B"` |
| `<SolidColorBrush x:Key="A" Color="{ThemeResource B}" />` | `m:ResourceAlias x:Key="A" Target="B" AsBrush="True"`: the brush follows the theme (a dynamic reference on a brush's `Color` fails in compiled XAML) |
| resources beside an explicit `ResourceDictionary` | moved into it |
| `VisualState.StateTriggers`, `AdaptiveTrigger`, `StateTrigger` | `m:Adaptive.StateTriggers`, `m:AdaptiveTrigger`, `m:StateTrigger` |
| `VisualState.Setters` / `Setter Target=` | `m:Adaptive.Setters` / `m:StateSetter Target=` |
| `StackPanel.Spacing`, `Grid.RowSpacing`/`ColumnSpacing`, panel `Padding` | `m:Layout.Spacing`, `m:Layout.RowSpacing`/`ColumnSpacing`, `m:Layout.Padding` |
| panel `CornerRadius`, `BorderBrush`, `BorderThickness` | left: wrap the panel in a `Border` |
| `TextAlignment="Start"`/`"End"`, `HorizontalTextAlignment` | `TextAlignment="Left"`/`"Right"` |
| `PlaceholderText` (TextBox, PasswordBox, ComboBox) | `m:TextInput.Placeholder` |
| `Header` on TextBox, ComboBox, Slider, DatePicker | left: a TextBlock or Label above |
| `Button.Flyout`, `ContextFlyout`, `MenuFlyout*` | `m:Flyouts.Flyout`, `m:Flyouts.ContextFlyout`, `m:MenuFlyout*` |
| `InfoBar`, `ProgressRing`, `ContentDialog`, `ToggleSwitch`, `ColorPicker`, `RatingControl`, `PersonPicture`, `SplitView`, icons | the `m:` controls of the same names (docs/MODERN.md) |
| `NumberBox` (`SmallChange`, `LargeChange`, `SpinButtonPlacementMode`) | `m:NumericUpDown` (`Increment`, `LargeIncrement`, `SpinButtonPlacement`) |
| `AutoSuggestBox` (`Text`, `PlaceholderText`, `Header`, `ItemsSource`, `ItemTemplate`, `TextMemberPath`, `QueryIcon`, `IsSuggestionListOpen`; `TextChanged`, `SuggestionChosen`, `QuerySubmitted`) | `m:AutoSuggestBox` (the same members and events, with WinUI's typed senders; docs/MODERN.md) |
| `AppBarButton`, `CommandBar`, `HyperlinkButton`, `CalendarDatePicker`... | approximated: `Button` (icon as content, label as tooltip), `ToolBar`, `Button`, `DatePicker`... |
| `ItemsRepeater` | `ItemsControl` (approximated), its `Layout` as the `ItemsPanel`, as an `ItemsView`'s below |
| a `Text` binding on a `Run`, a `Value` binding on a `ProgressBar` | the same with `Mode=OneWay` (WPF's two-way default fails on a read-only property) |
| `Flyout` `Placement="BottomEdgeAlignedRight"`... | the side, `"Bottom"`; `Full` is `"Auto"` (approximated) |
| `{prefix:Responsive Narrow=8, Wide=24}` of the platform's toolkit | `24`, the wide layout's value (approximated: `m:Adaptive.StateTriggers` for the narrow one) |
| the platform toolkit's `TabBar`, `NavigationBar`, `ChipGroup`, `Chip` | left: `m:TabBar`, `m:NavigationBar`, `m:ChipGroup`, `m:ChipLabel` |
| `NavigationView` (`MenuItems`, `FooterMenuItems`, `PaneTitle`, `Header`, its content), `NavigationViewItem` (`Icon`, also `Icon="Home"`) | `m:NavigationShell` (`MenuItems`, `FooterItems`, `PaneHeader`, `Header`, `Content`), `m:NavigationShellItem`; `PaneDisplayMode` → `DisplayMode` (`Top` approximated as `Left`); separators, headers, nested items, `AutoSuggestBox` and the pane's other parts left |
| `SelectorBar`, `SelectorBarItem` (`Text`, `IsSelected`) | `m:SegmentedButton` with `m:Segment`s (`Text`; the selected one as `SelectedIndex`) |
| `ScrollView` | `ScrollViewer` (approximated: scroll modes, zoom and anchoring are not converted) |
| `ItemsView` (`ItemsSource`, `ItemTemplate`, `SelectionMode`, `Layout`), an `ItemContainer` template root | `ListBox` (approximated, `XAML-ITEMSVIEW`): `SelectionMode` kept (`None`: an `ItemsControl` in a `ScrollViewer`); the layout as its `ItemsPanel`: `StackLayout` → `StackPanel` (`Orientation`, `m:Layout.Spacing`; without `Spacing` a `VirtualizingStackPanel`), `UniformGridLayout` → `WrapPanel` (`MinColumnSpacing`/`MinRowSpacing` as `m:Layout.Spacing`/`LineSpacing`, `MinItemWidth`/`MinItemHeight` as the items' minimum size) or, with `MaximumRowsOrColumns`, a `UniformGrid` of that many columns, `LinedFlowLayout` → `WrapPanel` (`ItemHeight` = `LineHeight`, `MinItemSpacing`/`LineSpacing`; the lines are not justified or stretched, an item is as wide as its content); the `ItemContainer` unwrapped to its content (size, margin and automation properties kept); an `ItemContainerStyle` without padding that shows the selection as an accent border; `ItemInvoked`, `ItemsInfoRequested`, the layout's `x:Name` and `ScrollView` left (handle `MouseDoubleClick` or bind a `Command`; the panel has no field) |
| `TeachingTip`, `TabView`, `RelativePanel`, `TimePicker`, `SwipeControl`, `FlipView`... | left, with what to use (`m:Flyout`, `TabControl`, `Grid`...) |
| `Tapped`, `DoubleTapped`, `RightTapped`, `Pointer*` events | `MouseLeftButtonUp`, `MouseDoubleClick`, `MouseRightButtonUp`, `Mouse*` (approximated) |
| `ms-appx:///Assets/x.png` | `pack://application:,,,/Assets/x.png` |
| `Window.SystemBackdrop`, theme transitions | removed and reported (the Fluent theme's backdrop; WPF NT's Motion) |
| `NavigationCacheMode`, `ContentTransitions`, `AutomationProperties.AccessibilityView`, focus visuals, `XYFocus*`... | removed (approximated: no WPF counterpart) |
| `CornerRadius` on controls (`Button`, `TextBox`...) | removed (approximated: the WPF NT theme rounds its controls) |
| `TextWrapping="WrapWholeWords"` | `"Wrap"` |
| `ListView.Header`/`Footer`, `Shadow` | left: put it above or below the list; an `Effect` |
| conditional XAML prefixes of the presentation namespace (`win:Glyph`) | the plain attribute |

**C#**

| WinUI | WPF NT |
|---|---|
| `Microsoft.UI.Xaml[.*]` | `System.Windows[.*]` (with `System.Windows.Controls.Modern` where controls are used) |
| `Microsoft.UI.Colors`, `Windows.UI.Color`, `ColorHelper.FromArgb` | `System.Windows.Media.Colors`, `Color`, `Color.FromArgb` |
| `DispatcherQueue.TryEnqueue(() => ...)` | `Dispatcher.BeginInvoke(new Action(() => ...))` (priorities mapped) |
| `Window.Current` | `Application.Current.MainWindow` |
| `OnLaunched(LaunchActivatedEventArgs)`, `window.Activate()`, `args.Arguments` | `OnStartup(StartupEventArgs)`, `window.Show()`, `args.Args` (approximated) |
| the templates' `App.MainWindow` property, `SetWindowIcon()`, `EnableHotReload()` | removed (WPF's `Application.MainWindow`; set the window's `Icon`); a removed statement stays as a `// wpf-nt-import: removed:` comment |
| `Convert(..., string language)` of value converters, `SelectTemplateCore` | WPF's `Convert(..., CultureInfo culture)` (the language from the culture), `SelectTemplate(item, container)` |
| `e.SourcePageType` of navigation event arguments | `e.Uri` (approximated) |
| `NavigationView`/`SelectorBar` handlers `(NavigationView sender, ...Args args)`; `args.SelectedItemContainer`, `InvokedItemContainer`, `IsSettingsInvoked` | `(object senderObject, ...)` with `var sender = (NavigationShell)senderObject;` (WPF NT's controls raise `EventHandler` events); `SelectedContainer`, `InvokedContainer`, `InvokedContainer?.IsSettingsItem == true` |
| `Symbol`, `InfoBar`, `ContentDialog`, `SplitView` and WinUI's other names that WPF NT's controls have | `using System.Windows.Controls.Modern;` (WPF NT's `Symbol` has all of WinUI's names: an outline of its own, a related one's, or a square) |
| `AutoSuggestBox`, `AutoSuggestBoxTextChangedEventArgs`, `AutoSuggestionBoxTextChangeReason`, `...QuerySubmittedEventArgs`, `...SuggestionChosenEventArgs` | `using System.Windows.Controls.Modern;`; handlers keep their typed sender (`void OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)`) |
| `Frame.Navigate(typeof(Page), data)` | `Navigate(new Page(), data)` (approximated: `OnNavigatedTo` is left) |
| `Frame.Navigate(pageType)` with a `Type` variable, `Frame.CurrentSourcePageType` | `Navigate(Activator.CreateInstance(pageType)!)`, `Content?.GetType()` (approximated) |
| `RangeBaseValueChangedEventArgs` (`Slider.ValueChanged`) | `RoutedPropertyChangedEventArgs<double>` (`OldValue`, `NewValue`) |
| `"ms-appx:///Assets/a.png"`, `$"ms-appx:///Assets/{name}"` in C# strings | `pack://application:,,,/Assets/...` |
| `nav.FooterMenuItems`, `nav.PaneTitle`; LINQ on `Items`/`MenuItems` (`nav.MenuItems.Concat(nav.FooterMenuItems)`) | `FooterItems`, `PaneHeader`; `.Cast<object>()` first (WPF's `ItemCollection` is not generic) |
| the template's static `App.MainWindow` | `Application.Current.MainWindow` |
| custom title bars: `window.ExtendsContentIntoTitleBar`, `window.SetTitleBar(element)`, `window.AppWindow` (`Resize`, `Move`, `Title`, `TitleBar`), `InputNonClientPointerSource.SetRegionRects`, `XamlRoot.RasterizationScale`, `Windows.Graphics.SizeInt32`/`PointInt32`/`RectInt32` | kept: WpfNt.Modern's `WindowTitleBar` has them over WPF's `WindowChrome` (the caption from the window's top to the title bar's bottom, the title bar's controls and the passthrough rectangles' elements interactive, minimize, maximize and close drawn over the top right corner); `XamlRoot` read in a page → `this.XamlRoot`; `Windows.Foundation.Rect`/`Point`/`Size` → `System.Windows`'s; `TransformToVisual(null)` → `TransformToVisual(Window.GetWindow(element))` |
| names in a namespace with no counterpart (`Microsoft.UI.Input.InputNonClientPointerSource`) | left as they are (marked), never mapped to a parent namespace's counterpart |
| `ItemsView`, `ItemsViewSelectionChangedEventArgs`, handlers `(ItemsView sender, ...Args args)` | `ListBox`, `SelectionChangedEventArgs`, `(object senderObject, ...)` with `var sender = (ListBox)senderObject;`; `ItemsViewItemInvokedEventArgs`, `LinedFlowLayout`, `UniformGridLayout`, `StartBringItemIntoView` left (`MouseDoubleClick`, the panel in XAML, `ScrollIntoView`) |
| `TappedRoutedEventArgs`, `PointerRoutedEventArgs`, `KeyRoutedEventArgs` | `MouseButtonEventArgs`, `MouseEventArgs`, `KeyEventArgs` |
| `dialog.XamlRoot = ...`, `Bindings.Update()` | removed |
| file and folder pickers, `StorageFile`, `ApplicationData`, `ResourceLoader`, window handles | left, with what to use: `Microsoft.Win32` dialogs with `ShowDialogAsync`, `System.IO`, `WpfNt.Services.JsonWritableOptions<T>`, the `.resx` class, `WindowInteropHelper`, the `Window` |

**Project**: `Microsoft.WindowsAppSDK`, `Microsoft.Windows.SDK.BuildTools`, CsWinRT and `*.WinUI*` packages are removed;
`net8.0-windows10.0.x` becomes `net10.0`; `UseWinUI` and the package manifest go.

### From Uno Platform

The tables above apply. In addition:

| Uno Platform | WPF NT |
|---|---|
| `<Project Sdk="Uno.Sdk">`, its target frameworks (`net10.0-android`, `-ios`, `-browserwasm`, `-desktop`) | `<Project Sdk="IceTeaGroup.WPF-NT">`, `net10.0`; the usings and packages the SDK added implicitly are written out ("Packages" above) |
| `Platforms/*` (the startup code of each platform) | not copied: one entry point, `App.xaml` |
| `UnoFeatures` | reported (`PROJECT-FEATURES`): the .NET packages the code uses are referenced, Uno's own are not available |
| Uno's own namespaces (`Uno.*`) | removed or reported |
| the Simple theme (`<SimpleTheme>`, `<SimpleToolkitTheme>`) | `PlatformTheme.xaml` (approximated: compare it with the original): the resources of the theme the application uses, with the colors its seeds and overrides give in light and dark, the spacing and corner scales, the text styles and the card styles. Keys no file has are listed |
| `CardContentControl` | a `ContentControl` with the card style (approximated: no shadow, hover or press) |
| `utu:SafeArea`, Hot Design previews (`*Preview.xaml`) | removed |
| reactive feeds and states (`IListFeed`, `IState`), the navigation extensions (routes, `INavigator`), `FeedView` | left (`CS-FEED`, `CS-PLATFORM-NAVIGATION`): properties and an `ObservableCollection` in a view model; a `Frame` or `m:NavigationShell` |
| LiveCharts | left (`CS-CHART`, `XAML-CHART`): `m:ChartView` |
| the older layout with a head per platform and a shared project | import the head that builds for Windows: the shared project's files are converted with it |

## From Avalonia (and other XAML frameworks with selector styles)

**XAML**

| Source | WPF NT |
|---|---|
| the framework's default XAML namespace | WPF's presentation namespace |
| `<Style Selector="Button">` (in `Window.Styles`, `Application.Styles`, a `Styles` file) | an implicit `Style TargetType="Button"` in the owner's resources (a `Styles` file becomes a `ResourceDictionary`) |
| `<Style Selector="Button.primary">` with `Classes="primary"` | `Style x:Key="Button.primary"` with `m:Classes.Names="primary"` (WPF NT's style classes) |
| `:pointerover`, `:pressed` (buttons), `:checked`, `:unchecked`, `:indeterminate`, `:selected`, `:focus`, `:focus-within`, `:disabled`, `:expanded`, `:dropdownopen`, `[Prop=value]` | a `Trigger` (several: a `MultiTrigger`) on `IsMouseOver`, `IsPressed`, `IsChecked`, `IsSelected`, `IsKeyboardFocused`, `IsKeyboardFocusWithin`, `IsEnabled`, `IsExpanded`, `IsDropDownOpen`, `Prop`; selectors of one state share their trigger |
| `/template/ Part#Name` setters | set on the control itself (approximated: a WPF style cannot reach into a template; the template shows them where it binds them) |
| nested `^` styles | triggers of the parent selector's style |
| `Button.tool > TextBlock`, `Button.tool:pointerover TextBlock` (the elements of a type in a control) | an implicit style in the `Style.Resources` of the control's style, a state of the control as a trigger in it |
| other combinators, functions (`:not()`, `:nth-child()`), several classes | left (the selector is kept in a comment) |
| `ControlTheme` | a `Style` with `BasedOn="{StaticResource {x:Type T}}"` (the WPF NT theme's style) |
| a theme element in `Application.Styles` | `ThemeMode="System"` |
| `StyleInclude`, `ResourceInclude` | a merged `ResourceDictionary` (approximated: convert that file too); `.axaml`-style extensions in the source URI become `.xaml`; those of the source framework's own packages are removed |
| `Design.DataContext`, `Design.PreviewWith`, `Design.Width`... | removed (design-time data) |
| `Panel` (children over each other) | `Grid` (WPF's `Panel` is abstract) |
| `ExperimentalAcrylicBorder` with a material | `Border` with the material's tint as its background (approximated: no blur) |
| `Application.DataTemplates`, `Window.DataTemplates`, `ItemsControl.DataTemplates` | the owner's resources (`DataType="vm:T"` becomes `{x:Type vm:T}`, so WPF finds the template by type); a view locator (a code template) becomes data templates of the project's view models that have a view of the same name (`FooViewModel` → `FooView`, approximated) |
| `{DynamicResource SomeColor}` on a brush property (`Background`, `Foreground`, `BorderBrush`, `Fill`...) | `{DynamicResource SomeColor.Brush}`, an `m:ResourceAlias` with `AsBrush` in `App.xaml`: the color as a brush, which follows theme changes (the source frameworks convert a color to a brush; WPF does not) |
| implicit styles (`<Style Selector="TextBox">`) | `BasedOn="{StaticResource {x:Type TextBox}}"`: the source's styles add to the theme's, a WPF implicit style replaces it |
| `{Binding #root.((vm:T)DataContext).Command}` (casts in compiled paths) | `{Binding DataContext.Command, ElementName=root}` |
| `TextBox.KeyBindings` | `TextBox.InputBindings` |
| `TextBox PasswordChar` | `PasswordBox` (its bound `Text` left: `Password` cannot be bound) |
| `Classes.name="{Binding}"` (a class set by a binding) | left: a `DataTrigger` in the style |
| a `Setter`'s or `GeometryDrawing`'s content | `Setter.Value`, `GeometryDrawing.Geometry` |
| `TextBox.InnerLeftContent`, `InnerRightContent` | left: a Grid with the content beside the TextBox |
| `{Binding #name.Prop}` | `{Binding Prop, ElementName=name}` |
| `{Binding $parent[T].Prop}`, `$parent[T;1]`, `$self` | `RelativeSource AncestorType={x:Type T}` (`AncestorLevel`), `RelativeSource Self` |
| `{Binding !Prop}` | `Converter={x:Static m:Converters.Not}` |
| `StringConverters`, `ObjectConverters`, `BoolConverters` | `m:Converters` (`IsNotNullOrEmpty`: an `m:StringIsNullOrEmptyConverter` with `Invert` in the root's resources) |
| `ThemeVariantScope RequestedThemeVariant="Dark"` | a `Decorator` with `m:ModernTheme.IsDark="True"` (approximated: WPF NT's own controls follow it, WPF's the window's `ThemeMode`) |
| `Flyout` `Placement="BottomEdgeAlignedRight"`, `Pointer`... | the side, `"Bottom"`; `"Auto"` (approximated) |
| `Text` binding on a `Run`, `Value` binding on a `ProgressBar` | the same with `Mode=OneWay` |
| `Bounds.Width`/`Height` | `ActualWidth`/`ActualHeight` |
| `{CompiledBinding}`, `x:DataType`, `x:CompileBindings` | `{Binding}`; removed |
| `IsVisible="False"` / bound | `Visibility="Collapsed"` / `m:Visible.IsVisible` (`Mode=OneWay`) |
| `Grid RowDefinitions="Auto,*"` | `m:Layout.Rows="Auto,*"` (`m:Layout.Columns`) |
| `Spacing` on panels | `m:Layout.Spacing` |
| `Watermark` | `m:TextInput.Placeholder` |
| `ToolTip.Tip`, `ZIndex` | `ToolTip`, `Panel.ZIndex` |
| `ToggleSwitch IsChecked`, `Content` | `m:ToggleSwitch IsOn`, `Header` |
| `NumericUpDown` (`ShowButtonSpinner="False"`) | `m:NumericUpDown` (`SpinButtonPlacement="Hidden"`) |
| `RenderTransformOrigin="50%,50%"` | `"0.5,0.5"` |
| `CanResize`, `SystemDecorations`, `WindowDecorations`, client-area hints | `ResizeMode`, `WindowStyle`; removed |
| `BoxShadow`, `Transitions`, `Style.Animations` | left (an `Effect`; WPF NT's Motion) |
| `SelectableTextBlock` | a read-only `TextBox` without a border; with formatted text a `TextBlock` (approximated: not selectable) |
| `ColorPicker` (a button that opens the picker) | `m:ColorPickerButton` |
| `MenuItem Header="-"`, `InputGesture` | `Separator`, `InputGestureText` |
| `<name>res://Assembly/path` resource URIs | `pack://application:,,,/Assembly;component/path` |

The project's own namespaces are never mapped, even when they start with the dialect's root name (`Root.MyApp.Views`).

**C#** (the dialect's namespaces map to WPF's: `Controls`, `Media`, `Input`, `Data`, `Threading`, `Markup.Xaml`...)

| Source | WPF NT |
|---|---|
| `StyledProperty<T> P = XProperty.Register<TOwner, T>(nameof(P), default, coerce:, defaultBindingMode:, inherits:)` | `DependencyProperty P = DependencyProperty.Register(nameof(P), typeof(T), typeof(TOwner), new PropertyMetadata(...))`, `FrameworkPropertyMetadata` with options and a coerce callback where needed |
| `AttachedProperty<T> ... RegisterAttached<TOwner, THost, T>` | `DependencyProperty.RegisterAttached` |
| `DirectProperty<TOwner, T> ... RegisterDirect`, `SetAndRaise(P, ref field, value)` | a dependency property with `GetValue`/`SetValue` accessors (approximated) |
| `AffectsRender<T>(A, B)` (Measure, Arrange) | `FrameworkPropertyMetadataOptions.AffectsRender` in A's and B's metadata |
| `get => GetValue(P)` (typed) | `get => (T)GetValue(P)` |
| `P.AddOwner<TOwner>()` | `P.AddOwner(typeof(TOwner))` |
| `OnPropertyChanged(XPropertyChangedEventArgs e)`, `e.GetNewValue<T>()` | `OnPropertyChanged(DependencyPropertyChangedEventArgs e)`, `(T)e.NewValue` |
| `P.Changed.AddClassHandler<T>(...)` | left: a `PropertyChangedCallback` in the metadata |
| `RoutedEvent.Register<TOwner, TArgs>(name, RoutingStrategies.Bubble)` | `EventManager.RegisterRoutedEvent(name, RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(TOwner))` (approximated) |
| `TemplatedControl`, `StyledElement`, `Layoutable`, `InputElement`, `IBrush`, `IImage`, `Bitmap` | `Control`, `FrameworkElement`, `FrameworkElement`, `UIElement`, `Brush`, `ImageSource`, `BitmapImage` |
| `Bounds.Width`, `Bounds.Size` | `ActualWidth`, `RenderSize` |
| `IsVisible = x` | `Visibility = x ? Visibility.Visible : Visibility.Collapsed` |
| `OnAttachedToVisualTree`, `OnDetachedFromVisualTree` | left: `Loaded`, `Unloaded` |
| `TopLevel.GetTopLevel(this)` | `Window.GetWindow(this)` |
| `Dispatcher.UIThread.Post(...)`, `InvokeAsync`, `CheckAccess` | `Application.Current.Dispatcher.BeginInvoke(new Action(...))`, `InvokeAsync`, `CheckAccess` |
| `this.FindControl<T>("n")`, `e.NameScope.Find<T>("PART")`, `OnApplyTemplate(TemplateAppliedEventArgs)` | `(T)FindName("n")`, `GetTemplateChild("PART") as T`, `public override void OnApplyTemplate()` |
| `*XamlLoader.Load(this)`, `Application.Initialize` | `InitializeComponent()`; removed |
| `OnFrameworkInitializationCompleted` with the desktop lifetime's `MainWindow` | `OnStartup` with the same statements, on the application (`desktop.ShutdownMode` → `ShutdownMode`, `desktop` → `this`), and `MainWindow.Show();` at the end (other lifetimes dropped) |
| `IClassicDesktopStyleApplicationLifetime`, `Application.Current.ApplicationLifetime` elsewhere | `Application`, `Application.Current` |
| `Main` with the app builder (`AppBuilder.Configure<App>()...StartWith...`) | `var app = new App(); app.InitializeComponent(); app.Run();` (`[STAThread]`, the project's `StartupObject`); the statements around it are kept, and an application made in `Configure(() => new App { ... })` |
| `Render(DrawingContext)`, `[TemplatePart("P", typeof(T))]`, `BindingOperations.DoNothing` | `OnRender(DrawingContext)`, `[TemplatePart(Name = "P", Type = typeof(T))]`, `Binding.DoNothing` |
| `IMultiValueConverter.Convert(IList<object?> values, ...)` | WPF's interface (`object[]`, `ConvertBack`) implemented over it |
| the class of a XAML file without `partial` | `partial` |
| `await dialog.ShowDialog<T>(owner)`, `Close(result)` | the same, WPF NT's `WindowDialogs` extensions (modal; the task completes with the result) |
| `Bitmap.DecodeToWidth/Height(stream, size)`, `bitmap.Save(stream)` | WPF NT's `Bitmaps` (a frozen `BitmapImage` decoded at that size; PNG) |
| `Design.IsDesignMode` | `DesignerProperties.GetIsInDesignMode(...)` |
| `WindowNotificationManager` (`Show(content, NotificationType, expiration)`, `CloseAll`) | `m:WindowNotificationManager` (WPF NT, over `NotificationHost`) |
| `Color.Parse`, `Brush.Parse`, `AssetLoader.Open` | `ColorConverter.ConvertFromString`, `new BrushConverter().ConvertFromString`, `Application.GetResourceStream(uri).Stream` |
| `OnOpened`, `Opened`; `OnPointerPressed`, `OnPointerMoved`, `OnPointerReleased`..., `PointerPressed += ...` | `OnContentRendered`, `ContentRendered`; `OnMouseDown`, `OnMouseMove`, `OnMouseUp`..., `MouseDown += ...` |
| `AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel)` | `AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnKey))` |
| `e.KeyModifiers`, `KeyModifiers.Meta`, `FocusManager.GetFocusedElement()`, `ClearFocus()` | `Keyboard.Modifiers`, `ModifierKeys.Windows`, `Keyboard.FocusedElement`, `Keyboard.ClearFocus()` |
| `e.GetCurrentPoint(this).Properties.IsLeftButtonPressed`, `BeginMoveDrag(e)` | `e.LeftButton == MouseButtonState.Pressed`, `DragMove()` |
| `RequestedThemeVariant = ThemeVariant.Dark`, `ActualThemeVariant` | `ThemeMode = ThemeMode.Dark`, `ModernTheme.UsesDark(...)`; the project gets `NoWarn` `WPF0001` (setting `ThemeMode` in code is marked experimental) |
| `await clipboard.SetTextAsync(text)`, `GetTextAsync()`, `ClearAsync()` | `Clipboard.SetText(text)`, `GetText()`, `Clear()` |
| `Position = new PixelPoint(x, y)`, `Position.X`, `PositionChanged` | `Left`, `Top` (approximated: WPF's units, not pixels), `LocationChanged` |
| `FontWeight.Bold`, `element.Bounds`, `box.SelectionEnd` | `FontWeights.Bold`, a `Rect` of the offset in its parent and `RenderSize`, `SelectionStart + SelectionLength` |
| `new Bitmap(stream)`, `new WindowIcon(bitmap)` | `Bitmaps.Load(stream)` (WPF NT), an `ImageSource` |
| `new StackPanel { Spacing = 10 }`, `Grid.RowSpacing`/`ColumnSpacing` | the same, WPF NT's `PanelSpacing` |
| `window.Show(owner)`, `await window.ShowDialog(owner)`, `new Notification(...)` | the same, WPF NT's `WindowDialogs` and `Notification` |
| `WindowClosingEventArgs`, `ShutdownRequested`, `CellEditEnded` | `CancelEventArgs`, `Exit`, `CellEditEnding` (the last two approximated) |
| `Classes.Add/Remove/Set`, storage provider pickers, single-view lifetimes | left: `Classes.SetNames`, `Microsoft.Win32` dialogs with `ShowDialogAsync`, `Application` |
| tray icons, native menus, `CloseReason`, `Launcher`, `GetObservable`, `BeginResizeDrag`, text layouts, custom draw operations | left, with what to use |

**Defaults made explicit** (WPF NT changes nothing; the tool writes the source framework's default where WPF's differs):
`UpdateSourceTrigger=PropertyChanged` on `TextBox.Text` bindings, `Maximum="100"` on sliders, `ContentStringFormat`
instead of `StringFormat` on `Content` (and `Header`) bindings, `ScrollViewer.HorizontalScrollBarVisibility="Disabled"`
on lists with a `WrapPanel`, that and `HorizontalContentAlignment="Stretch"` on an Avalonia `ListBox`, a `BindingProxy` for `ElementName` bindings in menus, tooltips and popups,
`Stretch="None"` on icon paths.

## Differences to know

The analyzers report most of these in code the tool did not convert (below); the rest is behavior to check.

- **Nested frames and journals**: a WPF `Frame` keeps its own journal; WinUI's `Frame.Navigate(typeof(Page))` creates the
  page, WPF navigates to an instance (`Navigate(new Page(), data)`), and `OnNavigatedTo` does not exist. Section
  histories: WPF NT's `NavigationShell` and `Navigator` (docs/MODERN.md, "Navigation").
- **`PasswordBox.Password`** is not a dependency property and cannot be bound (WPFNT1006): handle `PasswordChanged`.
- **Border clipping**: a WPF `Border` does not clip its child to its corners; set `m:Layout.ClipToCornerRadius="True"`.
- **Enum names**: `TextAlignment.Start`/`End` are `Left`/`Right`; `TextTrimming.Clip` is `None`.
- **Typed keyframes**: WPF animations are typed (`DoubleAnimationUsingKeyFrames` with `EasingDoubleKeyFrame`...);
  keyframes with untyped setters are not converted: use typed animations or WPF NT's Motion keyframes.
- **Icon path sizing**: a `Path` draws its data at its own coordinates unless `Stretch` is set (WPFNT1007).
- **`TextBox` update trigger**: WPF updates a `TextBox.Text` binding when the focus leaves (WPFNT1001, WPFNT2001).
- **`Slider` range**: WPF's default is 0 to 10 (WPFNT1002, WPFNT2002).
- **`StringFormat` on `Content`**: ignored because `Content` is an object: `ContentStringFormat` (WPFNT1003, WPFNT2003).
- **Bindings in menus and popups**: `ContextMenu`, `ToolTip` and `Popup` content is not in the window's name scope:
  `ElementName` does not resolve (WPFNT1004); bind through `m:BindingProxy`.
- **Dispatcher priority when awaiting in test drivers**: an `await` resumes at the priority of the operation that
  awaited; see docs/MODERN.md, "Async test drivers".
- **JSON numbers as strings**: System.Text.Json does not read `"12"` into a number unless asked:
  `JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowReadingFromString }` (or the attribute on the
  property). Settings files written by other serializers often have them.

## Analyzers

The converted project references `.wpf-nt-import/WpfNt.Import.Analyzers.dll` and passes its XAML files as additional
files, so a build reports the silent differences in code and XAML the tool did not convert (or that is written later):

| Id | Where | What |
|---|---|---|
| WPFNT1001 | XAML | `TextBox.Text` binding without `UpdateSourceTrigger` (updates on focus loss) |
| WPFNT1002 | XAML | `Slider` without `Maximum` (0 to 10) |
| WPFNT1003 | XAML | `StringFormat` on a `Content` or `Header` binding (ignored) |
| WPFNT1004 | XAML | `ElementName` binding inside a `ContextMenu`, `ToolTip`, `Popup` or flyout (does not resolve; not for an element of the same template) |
| WPFNT1005 | XAML | `ListBox`/`ListView` with a `WrapPanel` that scrolls horizontally (items do not wrap) |
| WPFNT1006 | XAML | `PasswordBox.Password` bound (error: not bindable) |
| WPFNT1007 | XAML | `Path` with a size and data but no `Stretch` (data not scaled) |
| WPFNT2001 | C# | `SetBinding(TextBox.TextProperty, ...)` without `UpdateSourceTrigger` |
| WPFNT2002 | C# | `new Slider` without `Maximum` |
| WPFNT2003 | C# | `StringFormat` on a binding of `ContentProperty` |

Suppress one as any analyzer (`#pragma warning disable WPFNT1001`, `.editorconfig`), or remove the `Analyzer` item.

## The source frameworks' API

What remains after the rules above and that WPF NT does not have is found from the source frameworks' public API:
`Xaml/SourceApi.g.cs` lists, for each source type that WPF NT has by name, the properties and events (its own and
inherited) that WPF NT's type lacks, the attached properties WPF NT lacks, and the source controls WPF NT has no type of
that name for. Such an attribute or style setter is removed and reported (XAML-SOURCE-MEMBER, approximated), such a
property element is removed and marked, and such a control is marked (XAML-UNSUPPORTED) instead of being an unknown
element. The tables hold names only: they are generated from the frameworks' published sources (their declarations of
properties and events, read by a script; no code of theirs is used) and from WPF NT's assemblies (by metadata):

```sh
python3 eng/WPF-NT/import/extract-xaml-api.py --style selector <the selector-style framework's src folders> > selector.json
python3 eng/WPF-NT/import/extract-xaml-api.py --style winui <the WinUI implementation's src folders> > winui.json
dotnet run --project eng/WPF-NT/import/DumpWpfApi -- artifacts/prebuilt/lib > wpf.json      # make-prebuilt.sh's folder
python3 eng/WPF-NT/import/generate-source-api.py selector.json winui.json wpf.json > src/Microsoft.DotNet.Wpf/src/WpfNt.Import/Xaml/SourceApi.g.cs
```

## Limits

The conversion is syntactic: the source framework's assemblies are not needed (nor read), so types are recognized by
name. Custom controls' templates are kept as they are; complex selectors, keyframe animations, file and storage APIs and platform features (windowing, notifications, background tasks) are reported for a
person. The tool, its converters and analyzers are tested by `tests/WPF-NT/Modern/Core/ImportTests.cs` on a WinUI
project and a selector-style project (`tests/WPF-NT/Modern/Assets/Import`): their converted XAML loads and shows in WPF NT,
and their converted C# compiles except at the marked left items. The shapes of published open-source sample
applications of both kinds (design-time data, data template collections, view locators, central package versions,
platform SDKs and their heads, shared projects, x:Bind timing) are tested on synthetic projects (`Samples_*`).
