<p align="center">
<a href="https://wpf-nt.org"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/banner-dark.svg"><img src="docs/images/banner/banner-light.svg" alt="WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install." width="100%"></picture></a>
<br>
<a href="https://wpf-nt.org"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/demo-dark.svg"><img src="docs/images/banner/demo-light.svg" alt="Live demo" width="25%"></picture></a><a href="https://wpf-nt.org/gallery"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/gallery-dark.svg"><img src="docs/images/banner/gallery-light.svg" alt="Gallery" width="25%"></picture></a><a href="https://wpf-nt.org/docs/"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/docs-dark.svg"><img src="docs/images/banner/docs-light.svg" alt="Docs" width="25%"></picture></a><a href="https://wpf-nt.org/gallery#designer"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/banner/designer-dark.svg"><img src="docs/images/banner/designer-light.svg" alt="Designer" width="25%"></picture></a>
</p>

# WPF-NT

**Website, samples and docs: [wpf-nt.org](https://wpf-nt.org)**

**Release date: January 12, 2027**

WPF "New Technology": the Windows Presentation Foundation running on Linux, macOS, Windows, iOS, Android and in the
browser, built from the MIT sources of [dotnet/wpf](https://github.com/dotnet/wpf) with its native Windows dependencies (milcore/D3D9,
DirectWrite, WIC, LineServices/PTS, Win32) replaced by managed code and a thin platform layer.

<p align="center">
<a href="https://wpf-nt.org"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/infographic/infographic-dark.svg"><img src="docs/images/infographic/infographic-light.svg" alt="WPF-NT, New Technology for WPF. Built from Microsoft's sources without 540,000 lines of C and C++, with 3D and shaders in managed code, and compiled Windows apps running unmodified on Linux. New ways to build: fluent C#, Reactor components, an MCP server for AI agents and a visual designer for Visual Studio, VS Code and Rider. Modern controls: charts, Kanban, planning, dashboards, chat and maps. Seven themes. Its drawing engine draws a 4K window 5.2x as fast as WPF's software renderer. In any browser: as WebAssembly, or running on a server. Every platform: Windows, Linux, macOS, Android, iOS and the browser. Free and open source, MIT license." width="100%"></picture></a>
</p>

![The Northwind dashboard on Windows](docs/images/windows-native/northwind-maximized.png)

| macOS | Linux | Browser |
|---|---|---|
| ![macOS](docs/images/macos/northwind-full-screen.png) | ![Linux](docs/images/x11-desktops/xfce-northwind-maximized.png) | ![Browser](docs/images/wasm/northwind-overview.png) |

| iPad | iPhone | Android |
|---|---|---|
| ![iPad](docs/images/ios/northwind-ipad-overview.png) | ![iPhone](docs/images/ios/northwind-iphone-overview.png) | ![Android](docs/images/android/phone-overview.png) |

The same application, one code base, on every platform: the Northwind dashboard sample (samples/NorthwindDashboard).

About 540,000 lines of dotnet/wpf's C and C++ are no longer built or shipped: the DirectX renderer and compositor
(WpfGfx/milcore, 418,000 lines), the C++/CLI printing code (76,000), the C++/CLI DirectWrite wrapper (23,000), native
pen and touch input (PenImc, 11,000) and their shared headers (11,000); line counts include comments and blank lines.
None of them is in the tree: the last 453,000 lines (15 MB: the renderer, the DirectWrite wrapper and the shared
headers) were deleted, and the porting reference is dotnet/wpf at tag v10.0.15
([docs/PATCHES.md](docs/PATCHES.md), "Removed upstream files"). WPF NT's only native code of its own is the Win32
compatibility layer: generated jump stubs (4,300 lines of C) and a signal handler (500 lines).

What WPF NT supports on each platform: [docs/FEATURES.md](docs/FEATURES.md); the design: [docs/PLAN.md](docs/PLAN.md).

Applications choose a look with WPF's ThemeMode: besides Aero2 and Fluent, WPF NT has Android (Material 3), iOS,
Bootstrap, KDE Breeze and Neumorphic (soft UI) themes, and ThemeMode="Native" picks the platform's own. See [docs/themes](docs/themes/README.md).

Any element can be made of glass, metal, wood, leather or another material: Nt.Material="Glass" in XAML, border.Material = new GlassMaterial()
in C#, on every platform and in every theme. See [docs/MATERIALS.md](docs/MATERIALS.md).

WPF NT also runs in web browsers, as WebAssembly (samples/HelloWasm and the Northwind Dashboard in Chromium). Every blocking call has an asynchronous form that works on all platforms (await app.RunAsync(window),
await dialog.ShowDialogAsync(), await MessageBox.ShowAsync(...)), so one code base also runs in browsers without
JavaScript Promise Integration. See [docs/WASM.md](docs/WASM.md).

AI agents can see and drive WPF NT applications through the Model Context Protocol: wpf-nt mcp is an MCP server
that finds, starts and drives them on any backend, headless included (windows, element trees, properties, screenshots,
mouse and keyboard input, modal dialogs, exceptions), and every WPF NT application runs scripts of its own
(App --script steps.txt). See [docs/MCP.md](docs/MCP.md).

Windows can also be written as C# expressions instead of XAML, in the style of C# Markup: chained methods for
every property, collection and event of WPF's elements and of the modern controls, grid rows, columns and cells,
alignment, bindings, styles and themes, in the namespace System.Windows.Controls.Markup. WinForms-NT and MAUI NT
have the same methods. See [docs/MARKUP.md](docs/MARKUP.md) and samples/FluentMarkup.

A window, page or user control defined in XAML can derive from another one defined in XAML: it shows the inherited
elements, changes them by name and adds its own. See [docs/VISUAL-INHERITANCE.md](docs/VISUAL-INHERITANCE.md).

SVG files are images like PNGs (&lt;Image Source="/Assets/save.svg"/&gt;, BitmapImage, ImageBrush, Window.Icon),
drawn as vectors at any size and DPI and tintable to follow a control's foreground. See [docs/SVG.md](docs/SVG.md).

## Using WPF NT in an application

The quickest start is the project templates: `dotnet new install IceTeaGroup.WPF-NT.Templates`, then `dotnet new wpf-nt -n MyApp`
(add `--browser`, `--android`, `--ios`, `--ui markup` or `--theme Dark` as needed). The pack also has library, control
library, UI test, window, page, user control and PDF viewer templates; see [templates/README.md](templates/README.md).

An application is a plain .NET project with a package reference to IceTeaGroup.WPF-NT, the one NuGet package of WPF NT (markup
compiler, assemblies and every backend), from nuget.org. The version floats to the newest one unless you pin it:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>   <!-- or net10.0-android, net10.0-ios -->
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="IceTeaGroup.WPF-NT" Version="*-*" />
  </ItemGroup>
</Project>
```

The package is also an MSBuild project SDK: &lt;Project Sdk="IceTeaGroup.WPF-NT/&lt;version&gt;"&gt; (or Sdk="IceTeaGroup.WPF-NT" with the version in
global.json "msbuild-sdks") does the same and more: a RuntimeIdentifier of its own (a PackageReference application is a
portable build with the machine's native libraries), browser applications, and projects made for Microsoft's WPF.

```sh
dotnet run                                    # Windows, Linux, macOS: the window
dotnet publish -c Release -r osx-arm64        # a macOS .app bundle
dotnet publish -c Release -r browser-wasm     # the same application as a web page (docs/WASM.md)
dotnet publish -c Release -p:PublishAot=true  # NativeAOT
```

App.xaml and the other \*.xaml files compile as in a WPF project on Windows. Class libraries reference the package too
(with &lt;WpfNtXaml&gt;true&lt;/WpfNtXaml&gt; when they have XAML), or use the SDK. Third-party WPF packages from nuget.org (their
Microsoft.WindowsDesktop.App.WPF framework reference) resolve to WPF NT. See [docs/PACKAGING.md](docs/PACKAGING.md)
[samples/HelloSdk](samples/HelloSdk) (the SDK) and
[tests/WPF-NT/Packaging/PackageReferenceApp](tests/WPF-NT/Packaging/PackageReferenceApp) (the same application as a
PackageReference).

A WPF project made in Visual Studio for Microsoft's WPF moves by its Sdk line alone: Sdk="IceTeaGroup.WPF-NT/&lt;version&gt;" (or
Sdk="IceTeaGroup.WPF-NT" with global.json) in place of Microsoft.NET.Sdk, keeping its net8.0-windows target framework,
UseWPF, UseWindowsForms and packages; its Win32, registry and WebView2 calls are answered on Linux and macOS. See
[docs/MIGRATION.md](docs/MIGRATION.md).

A WinUI 3, UWP, Avalonia or Uno Platform project is converted by the wpf-nt-import tool
(dotnet tool install -g IceTeaGroup.WPF-NT.Import --prerelease), which rewrites its XAML, C# and project file and reports what
is left to do by hand:
[docs/MIGRATION.md](docs/MIGRATION.md#converting-other-xaml-projects-wpf-nt-import).

## Running unmodified Windows WPF applications

wpf-nt, the WPF NT runner, starts .NET applications built for Windows (WPF, and Windows Forms with an add-on) from
their original files on Linux and macOS (Apple silicon, verified with test probes; real applications so far on
Linux): WPF NT stands in for the Microsoft.WindowsDesktop.App framework, with a compatibility layer for the
user32/kernel32/dwmapi/... calls applications make themselves.

```sh
./install.sh                              # from the unpacked archive wpf-nt-<version>-linux-x64.tar.gz
wpf-nt run ~/apps/MyWpfApp/MyWpfApp.exe       # a framework-dependent .NET (6 or later) application, unmodified
wpf-nt check ~/apps/MyWpfApp              # what it needs, without running it
```

It is not Wine: it runs the application's managed code on WPF NT, so .NET Framework applications, self-contained
builds and native Windows programs do not run. ILSpy's official release runs with it; LINQPad 9 runs queries with a
launch helper. Installing (archive, install script, dotnet tool install -g IceTeaGroup.WPF-NT.Runner --prerelease, from source with
eng/WPF-NT/make-desktop-runtime.sh), every option, troubleshooting: [docs/RUNNER.md](docs/RUNNER.md). How it works:
[docs/COMPATIBILITY.md](docs/COMPATIBILITY.md).

LINQPad 9, unmodified, on Linux in its dark theme:

![LINQPad 9 on WPF NT: the demo database, the Samples tree and a sample run with F5, its HTML results](docs/images/compat/linqpad9-dark-samples.png)

| | |
|---|---|
| ![LINQPad 9: a query over the demo database in the editor](docs/images/compat/linqpad9-dark-editor.png) | ![LINQPad 9: results in data grids](docs/images/compat/linqpad9-dark-grid.png) |

## Designer

WPF NT comes with a brand new visual designer for **Visual Studio**, **Visual Studio Code** (Windows, Linux and macOS)
and **JetBrains Rider** (Windows, Linux and macOS). The extensions and plugins are available on
[wpf-nt.org](https://wpf-nt.org); the source is at [iceteagroup/WPF-NT-Designer](https://github.com/iceteagroup/WPF-NT-Designer)
(MIT license).

## Building

Requires the .NET SDK (and Perl on Linux and macOS, where it is preinstalled).

```sh
dotnet build WPF-NT.slnx -c Release -p:Platform=x64
```

Outputs go to artifacts/bin (on Apple silicon use -p:Platform=arm64). CI: .github/workflows/wpfnt-ci.yml
(started by hand from the Actions tab: Linux and Android; macOS when started by hand with "Include macOS"; Windows with
.github/workflows/wpfnt-windows.yml, started by hand).

### Windows and Visual Studio

In Visual Studio 2026 (.NET 10 needs it) or later, with the .NET desktop development workload:

1. Open WPF-NT.slnx and wait until Visual Studio has restored the NuGet packages (the status bar, or the
   "Package Manager" output pane, says so; the first restore downloads a few hundred megabytes).
2. Select the Debug configuration and the x64 platform in the toolbar.
3. Right-click NorthwindDashboard (in the samples solution folder) and choose "Set as Startup Project".
4. Press F5. The first build compiles every WPF NT assembly and takes several minutes.

If the Error List shows NETSDK1004 (assets file not found) or "details for project ... could not be loaded", the build
started before the restore finished: right-click the solution, choose "Restore NuGet Packages" (or run
dotnet restore WPF-NT.slnx -p:Platform=x64), and build again. devenv WPF-NT.slnx /build from a command line never
restores by itself, so restore first there. The same build from a Developer PowerShell:

```powershell
dotnet build WPF-NT.slnx -c Debug -p:Platform=x64
```

To try an application, build and run it in **Release** (-c Release, or the Release configuration in Visual
Studio): a Debug build runs WPF's assertions without optimization and draws several times slower. See
[docs/PERFORMANCE.md](docs/PERFORMANCE.md).

No Perl is needed on Windows: the build uses Strawberry Perl or Git for Windows' perl.exe when present, and otherwise
eng/WPF-NT/perl-fallback/perl.cmd (committed outputs of the two code generators). After pulling changes that move
projects, delete artifacts\\obj once if a build reports missing files from old paths.

Running a WPF NT application on Windows (for example samples/NorthwindDashboard) uses the native Windows backend,
WpfNt.Platform.Windows (Win32 windows and message loop, per-monitor DPI, IMM32, the Win32 clipboard, OLE drops, UI
Automation, WindowChrome custom title bars with Windows 11 snap layouts), which desktop applications reference by default; -p:WpfNtWindowsBackend=false leaves it out. The SDL3
backend is still next to the application, and WPFNT\_PLATFORM=Sdl selects it; it needs SDL3.dll. For x64 it is in
the repository (eng/WPF-NT/native/win-x64, built from the official SDL sources on CI; see its README), and the
applications copy it next to their executable. To build your own instead, run eng\\WPF-NT\\build-sdl3.ps1 (needs CMake and the C++ workload,
or MinGW-w64 gcc); it lands in artifacts\\native\\sdl3\\, which takes precedence. NorthwindDashboard --snapshot &lt;folder&gt;
renders headless without SDL3. The assemblies keep the dotnet/wpf names, versions and public keys.

On Linux X11 sessions, applications run on the native X11 backend, WpfNt.Platform.X11 (Xlib windows, MIT-SHM,
XInput 2, XIM input methods such as IBus and Fcitx, RandR monitors, XSETTINGS scale and settings, the clipboard and
primary selections, drag and drop in and out with XDND), checked under Xfce, KWin, Mutter and openbox, at 144 and 192
DPI and on two monitors (eng/WPF-NT/x11-desktops.sh). On Wayland sessions they run on the native Wayland backend,
WpfNt.Platform.Wayland (xdg-shell windows and popups, the compositor's decorations or WPF NT's own title bar on GNOME,
wl\_shm frames, xkbcommon keys, text-input-v3, the clipboard; verified under Weston and Sway), with SDL3, then X11
through XWayland, as fallbacks. SDL3 is next to every application: WPFNT\_PLATFORM=Sdl selects it,
-p:WpfNtX11Backend=false and -p:WpfNtWaylandBackend=false leave the native backends out.

On macOS, applications run on the native macOS backend, WpfNt.Platform.MacOS (AppKit through the Objective-C
runtime: NSWindow and NSPanel windows, CALayer frames at the backing scale, NSEvent input with precise scrolling,
NSTextInputClient compositions, NSPasteboard, drags in and out, VoiceOver through NSAccessibility, video through
AVFoundation). SDL3 is still next to the application: WPFNT\_PLATFORM=Sdl selects it, -p:WpfNtMacOSBackend=false
leaves the native backend out. It is checked by the macOS workflow (.github/workflows/wpfnt-macos.yml, started by
hand).

## Repository layout

- src/Microsoft.DotNet.Wpf/, eng/: dotnet/wpf sources and build infrastructure, as in dotnet/wpf (imported from
  v10.0.15; changes, and the upstream files WPF NT does not keep, are listed in [docs/PATCHES.md](docs/PATCHES.md);
  a modified upstream file keeps its .NET Foundation header and adds "Modifications Copyright (c) Ice Tea Group LLC.",
  see "Copyright headers" there).
- WPF NT's own code is in the same tree, next to the upstream code it extends (files added after the import, with
  WPF NT's copyright header):
  - src/Microsoft.DotNet.Wpf/src/WpfNt.\*: new assemblies (WpfNt.Platform and the backends
    WpfNt.Platform.{Windows,MacOS,X11,Wayland,Sdl,Android,iOS,Browser}, the modern controls
    WpfNt.Modern, with the fluent markup layer in Markup/ ([docs/MARKUP.md](docs/MARKUP.md)), WpfNt.Accessibility);
  - src/Microsoft.DotNet.Wpf/src/&lt;Project&gt;/WpfNt/: code compiled into that dotnet/wpf assembly by
    eng/WPF-NT/WpfNt.targets (PresentationCore/WpfNt, PresentationFramework/WpfNt,
    UIAutomation/UIAutomationTypes/WpfNt, Shared/WpfNt for files linked into several,
    Themes/PresentationFramework.Fluent/WpfNt for the Fluent icon font);
  - C# replacements of dotnet/wpf's C++/CLI assemblies, beside the upstream folders they replace:
    DirectWriteForwarder.Managed (the C++/CLI DirectWriteForwarder it was ported from is in dotnet/wpf) and
    System.Printing.Managed (upstream's System.Printing keeps its ref and Resources);
  - WindowsFormsIntegration (WPF NT's own, upstream's was removed) and the themes
    Themes/PresentationFramework.{Android,iOS,Bootstrap,Breeze,Neumorphic} (the last three share Themes/DesktopShared).
- tests/WPF-NT/: WPF NT's tests and test applications.
- Solution folders in WPF-NT.slnx: WPF-NT (WPF NT's own projects, including the modern controls WpfNt.Modern),
  upstream (dotnet/wpf's projects), samples, tests.
- System.Drawing.Managed (SDM) is the SystemDrawing-NT package from nuget.org (never pinned, `*-*`): PresentationCore
  uses its engine, which SDM opens to it with InternalsVisibleTo. WPF NT has no copy of SDM's code.
- eng/WPF-NT/: WPF NT build settings, and the NuGet package: sdk/WPF-NT (the MSBuild SDK files), pack-sdk.sh;
  markup-gen.sh regenerates the generated fluent markup methods.
- docs/: plan and design notes.

## The NT family

| Project | What it is | Website | Source |
|---|---|---|---|
| SystemDrawing-NT | System.Drawing, fully managed: the drawing engine under the other three | [systemdrawing-nt.org](https://systemdrawing-nt.org) | [iceteagroup/System.Drawing.Managed](https://github.com/iceteagroup/System.Drawing.Managed) |
| WinForms-NT | Windows Forms on every platform | [winforms-nt.org](https://winforms-nt.org) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) |
| **WPF-NT** (this repository) | WPF on every platform | [wpf-nt.org](https://wpf-nt.org) | [iceteagroup/WPF-NT](https://github.com/iceteagroup/WPF-NT) |
| MAUI-NT | .NET MAUI on every platform, every control drawn | [maui-nt.org](https://maui-nt.org) | [iceteagroup/MAUI-NT](https://github.com/iceteagroup/MAUI-NT) |

Tools for each framework:

| | WinForms-NT | WPF-NT | MAUI-NT |
|---|---|---|---|
| Visual designer | [WinForms-NT-Designer](https://github.com/iceteagroup/WinForms-NT-Designer) | [WPF-NT-Designer](https://github.com/iceteagroup/WPF-NT-Designer) | [MAUI-NT-Designer](https://github.com/iceteagroup/MAUI-NT-Designer) |
| PDF viewer | [WinForms-NT.PdfViewer](https://github.com/iceteagroup/WinForms-NT.PdfViewer) | [WPF-NT.PdfViewer](https://github.com/iceteagroup/WPF-NT.PdfViewer) | [MAUI-NT.PdfViewer](https://github.com/iceteagroup/MAUI-NT.PdfViewer) |

Benchmarks of the drawing engine: [SDM-Benchmarks](https://github.com/iceteagroup/SDM-Benchmarks).

## Authors

Created by **Gianluca Pivato** ([Ice Tea Group](https://iceteagroup.com)), developed together with **Claude**
(Anthropic's AI model). See [AUTHORS.md](AUTHORS.md).

## License

MIT, Copyright (c) Ice Tea Group LLC: see [LICENSE.TXT](LICENSE.TXT). WPF-NT contains dotnet/wpf's MIT sources; their
license and notices are in [THIRD-PARTY-NOTICES.TXT](THIRD-PARTY-NOTICES.TXT).
