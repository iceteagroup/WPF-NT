# Packaging: WPF NT as one NuGet package

WPF NT ships as a single NuGet package, `IceTeaGroup.WPF-NT` (WPF NT's packages are published under the IceTeaGroup.* prefix on nuget.org; formerly `WPF-NT`, `WPF-NT.Runner`, `WPF-NT.Import`, `WPF-NT.Templates`). An application references it as a package (the recommended form) or
uses it as its MSBuild project SDK, and needs nothing else: no `-windows` target framework, no `UseWPF`, no other package, no reference to this repository. The package holds
the SDK files, WPF's markup compiler, the WPF NT assemblies for x64 and arm64 (themes, modern controls, accessibility)
and every platform backend: SDL3 for desktops (with SDL3 itself for linux-x64, linux-arm64, osx, win-x64, win-arm64),
Android, iOS, the browser (WebAssembly), and the native Windows backend (PLAN section 9.3).

Projects made for Microsoft's WPF in Visual Studio switch to WPF NT by their Sdk line alone (`Sdk="IceTeaGroup.WPF-NT/<version>"`
in place of `Microsoft.NET.Sdk`, with their `net8.0-windows` target framework, `UseWPF`, `UseWindowsForms` and
packages): see [MIGRATION.md](MIGRATION.md).

## Creating an application

The recommended form: `Microsoft.NET.Sdk` and a package reference whose version floats to the newest one (pin it if you
prefer):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="IceTeaGroup.WPF-NT" Version="*-*" />
  </ItemGroup>
</Project>
```

An application (`OutputType` `Exe` or `WinExe`, or an Android application) gets from the package's build files
(`buildTransitive/IceTeaGroup.WPF-NT.props` and `.targets`) what the project SDK gives, with the SDK's own files
(`Sdk/WpfNt.Xaml.props`, `WpfNt.Common.targets`, `WpfNt.App.targets`): `App.xaml` and `*.xaml` compiled by the markup
compiler, the WPF NT assemblies and the backends from the package folder, Microsoft's WPF framework replaced, the
implicit usings. `WpfNtXaml=false` keeps an application on the plain package (compile references only). What only the
project SDK does:

- a `RuntimeIdentifier` of its own for desktop applications: restore has to know it, so a PackageReference application
  without one is a portable build that gets SDL3 and the native libraries of the machine that builds (set
  `RuntimeIdentifier` to build for another one, or publish with `-r`);
- projects made for Microsoft's WPF (their `net8.0-windows` target framework mapped to `net10.0`, MIGRATION.md);
- restore's fallback to third-party WPF packages' Windows assets (`AssetTargetFallback`: from a package's build files it
  only takes effect from the second restore on);
- browser applications (`RuntimeIdentifier` `browser-wasm`, WASM.md).

`tests/WPF-NT/Packaging/PackageReferenceApp` is `samples/HelloSdk` in this form (built, run headless and checked by the
packages workflow).

The project SDK:

```xml
<Project Sdk="IceTeaGroup.WPF-NT/1.0.0-preview.1">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
```

…with `App.xaml` (an `Application` with `StartupUri`) and `MainWindow.xaml`/`.cs` next to it, as in a WPF project
on Windows. The version can also go in `global.json` (then `<Project Sdk="IceTeaGroup.WPF-NT">`):

```json
{ "msbuild-sdks": { "IceTeaGroup.WPF-NT": "1.0.0-preview.1" } }
```

Releases come from nuget.org (no feed to add). CI builds (`0.1.0-ci.<date>.t<time>.g<commit>`) are the artifact
`wpfnt-packages` of a "WPF NT packages" run (no feed: download it and use the folder as a local source), and a local
build from the folder `eng/WPF-NT/pack-sdk.sh` wrote. `samples/HelloSdk` is a complete
application of this kind with its `NuGet.config` and `global.json`.

```sh
dotnet run                                    # Linux and macOS: an SDL window (Windows too, SDL3 by default)
dotnet publish -c Release -p:PublishAot=true  # NativeAOT for the SDK's RID (or -r osx-arm64, linux-arm64, ...)
```

Android and iOS: the same SDK with `net10.0-android` / `net10.0-ios` (and the workload installed); the SDK references
the Android or iOS backend instead of SDL. The application hosts WPF in its activity or app delegate
(`WpfNtActivity`, `WpfNtAppDelegate`; see `tests/WPF-NT/Packaging/AndroidApp`, `samples/NorthwindDashboard.Android` and
`.iOS`):

```xml
<Project Sdk="IceTeaGroup.WPF-NT">
  <PropertyGroup>
    <TargetFramework>net10.0-android</TargetFramework>
    <SupportedOSPlatformVersion>24</SupportedOSPlatformVersion>
    <OutputType>Exe</OutputType>
    <ApplicationId>org.example.hello</ApplicationId>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <!-- WPF's Application and Window, not Android's. -->
    <Using Remove="Android.App" />
    <Using Remove="Android.Widget" />
  </ItemGroup>
</Project>
```

The native Windows backend (`WpfNt.Platform.Windows`) is next to every desktop application, and WPF NT uses it on
Windows instead of SDL3 (SDL3 stays next to the application: `WPFNT_PLATFORM=Sdl` selects it).
`<WpfNtWindowsBackend>false</WpfNtWindowsBackend>` leaves it out.

The native X11 backend (`WpfNt.Platform.X11`, `backends/x11`) is next to every desktop application too, and WPF NT
uses it on Linux X11 sessions (docs/PLAN.md 7.2). `WPFNT_PLATFORM=Sdl` selects SDL3;
`<WpfNtX11Backend>false</WpfNtX11Backend>` leaves the X11 backend out.

The native Wayland backend (`WpfNt.Platform.Wayland`, `backends/wayland`) is next to every desktop application as well,
and WPF NT uses it on Wayland sessions (`WAYLAND_DISPLAY` set; a compositor it cannot use falls back to X11 through XWayland, then SDL3
through XWayland). It loads the system's libwayland-client, libwayland-cursor and libxkbcommon, which every Wayland
desktop has. `WPFNT_PLATFORM=Sdl` or `X11` selects another backend; `<WpfNtWaylandBackend>false</WpfNtWaylandBackend>`
leaves it out.

How the backend is chosen (`PlatformServices`): `PlatformServices.Use` in code; else `WPFNT_PLATFORM` (or the
`WpfNt.Platform` AppContext switch), a short name in any case (`Headless`, `Windows` or `Win32`, `MacOS` or `Mac`,
`X11`, `Wayland`, `Sdl`, `iOS`, `Android`, `Browser`) or an assembly-qualified type name; else the first backend next
to the application that can run here (Windows: Windows, Sdl; macOS: MacOS, Sdl; Linux: Wayland, X11, Sdl on Wayland
sessions and X11, Sdl on X11 sessions). A backend that cannot run here (no display, its native library missing)
throws `PlatformNotSupportedException` and the next is tried; anything else propagates. A requested backend that is not
deployed, or cannot start, fails with a message naming its DLL or the cause. The headless platform is used only when
it is requested or when there is no display (Linux without `DISPLAY` and `WAYLAND_DISPLAY`, a non-interactive Windows
session); with a display and no backend that starts, the application fails with what was tried rather than running
without windows. There is no Win32 fallback: upstream WPF's own `HwndSource` path could not present (it needs
Microsoft's native composition engine) and was removed.

## Class libraries

The same package serves libraries in two ways (`tests/WPF-NT/Packaging/Libraries` builds both and an application that
uses them):

- **The project SDK** with `OutputType` `Library`: `<Project Sdk="IceTeaGroup.WPF-NT">`. XAML (user controls, resource
  dictionaries, themes) is compiled as in an application; the WPF NT assemblies are referenced (x64 build, not copied
  to the output) and no backend is. Trimming: compiled XAML names its types and members only in BAML, which the
  trimmer cannot see, so a project with XAML embeds an `ILLink.Descriptors.xml` that keeps its assembly whole when a
  trimmed or NativeAOT application uses it (as the application itself is kept whole; `WpfNtPreserveXamlAssembly=false`
  leaves it out, and a project's own embedded `ILLink.Descriptors.xml` replaces it). The markup compiler's
  `GeneratedInternalTypeHelper` (for internal types used from XAML) carries trimming suppressions on that basis, so a
  library with `IsAotCompatible` builds without warnings from generated code. Libraries built for Microsoft's WPF
  (third-party packages) do not have the descriptor: a trimmed application roots them with `TrimmerRootAssembly`.
- **A PackageReference** on the plain .NET SDK: `<PackageReference Include="IceTeaGroup.WPF-NT" Version="..." />`. NuGet takes
  the WPF NT assemblies of `lib/net10.0` as compile references; `buildTransitive/IceTeaGroup.WPF-NT.targets` replaces the .NET
  reference pack's `WindowsBase` facade with WPF NT's. With `<WpfNtXaml>true</WpfNtXaml>` the library's XAML is
  compiled as with the project SDK (the package's build files cannot tell a library that references the package from
  one that gets it through another library, so XAML is asked for). Packed, such a library depends on `IceTeaGroup.WPF-NT`.

One package works for both because NuGet accepts more than one package type: `IceTeaGroup.WPF-NT` declares `MSBuildSdk` (what
the SDK resolver needs) and `Dependency` (an ordinary package). Tried with .NET SDK 10.0.404: a package with
`MSBuildSdk` alone, `MSBuildSdk;Dependency` and `Dependency;MSBuildSdk` restores both as `Sdk="..."` and as a
`PackageReference`; `IceTeaGroup.WPF-NT` declares both types so that tools filtering on package types list it as a dependency as
well. A separate `WPF-NT.Runtime` package is therefore not needed.

An application on the project SDK that gets `IceTeaGroup.WPF-NT` as a package through such a library (a project reference or a
package dependency) keeps the SDK's own references: the SDK drops the package's compile and runtime assets, so there
is one set of WPF NT assemblies, of the application's architecture.

## What the SDK does

`IceTeaGroup.WPF-NT` is `Microsoft.NET.Sdk` (its `Sdk.props` and `Sdk.targets` import it) plus what
`Microsoft.NET.Sdk.WindowsDesktop` does for `UseWPF` on Windows:

| | |
|---|---|
| XAML | `App.xaml` is the `ApplicationDefinition`, every other `*.xaml` a `Page` (`EnableDefaultApplicationDefinition`, `EnableDefaultPageItems` turn them off); the markup compiler (PresentationBuildTasks, built for net10.0, and `Microsoft.WinFX.targets` of this repository) runs in `dotnet build`. |
| References | From the package's own folder, no other package: the WPF NT assemblies of the architecture (below), and in applications the backend of the target framework: `backends/sdl` and SDL3 of the RID (net10.0; and `backends/windows` unless `WpfNtWindowsBackend=false`, `backends/x11` unless `WpfNtX11Backend=false`, `backends/macos` unless `WpfNtMacOSBackend=false`), `backends/android` (net10.0-android), `backends/ios` (net10.0-ios). `WpfNtImplicitReferences=false` (or `WpfNtImplicitPackageReferences=false`, its name before the single package) turns them off. The `WindowsBase` facade of the .NET reference pack is removed (WPF NT's `WindowsBase` replaces it). |
| Architecture | WPF NT assemblies are platform-specific images (dotnet/wpf builds them per platform): the arm64 build for a RuntimeIdentifier ending in `-arm64` (linux-arm64, osx-arm64, win-arm64, android-arm64, ios-arm64, iossimulator-arm64), the x64 build otherwise; `WpfNtArchitecture` overrides it. Android's per-RID builds pick their own. |
| RID | Desktop applications are RID-specific: the SDK's own RID unless `RuntimeIdentifier` says otherwise. The output then holds the x64 or arm64 WPF NT assemblies and SDL3 next to the application. Framework-dependent unless `SelfContained` or `PublishAot`. `WpfNtPortableApp=true` keeps a portable build, which gets the x64 build and no SDL3 (the backend then loads the system's SDL3 or `WPFNT_SDL3`). |
| Implicit usings | As `UseWPF`: `System.IO` and `System.Net.Http` are not imported (`Path`, `HttpMethod` clash with WPF names). |
| Trimming, NativeAOT | `WpfNt.Trimming.targets` (the same file as in the repository): the WPF NT assemblies, every theme assembly (`WpfNtRootAllThemes`), the backend, the application and the BCL type converter assemblies are trimmer roots (WPF reaches them by reflection); the package's `System.*` assemblies are ILC references; on iOS PresentationUI runs in Mono's interpreter, on Android it is not AOT-compiled. |
| Android | The markup compiler sees the application as an application (Android builds it as a library). |
| Third-party WPF packages | See below. |
| Projects made for Microsoft's WPF | `-windows`, `netcoreapp3.x` and .NET Framework target frameworks become aliases of .NETCoreApp 10.0 without a target platform, `UseWPF`/`UseWindowsForms` are accepted without Microsoft's WindowsDesktop targets, and Linux and macOS applications get the Win32 compatibility layer, the emulated registry and the WebView2 stand-in; Windows Forms from winforms-nt: [MIGRATION.md](MIGRATION.md). |

## Package layout

`eng/WPF-NT/pack-sdk.sh` makes the package from prebuilt folders (`eng/WPF-NT/make-prebuilt.sh`); the CI workflow
`.github/workflows/wpfnt-packages.yml` publishes it, when started by hand, as
`0.1.0-ci.<UTC date>.t<UTC time>.g<commit>`, next to `WpfNt.Prebuilt`.

| Folder | Content | Size (uncompressed) |
|---|---|---|
| `Sdk/` | `Sdk.props`, `Sdk.targets`, `WpfNt.Xaml.props`, `WpfNt.Common.targets`, `WpfNt.App.targets` (shared with PackageReference applications), `WpfNt.Build.targets` (the SDK's targets), `WpfNt.TargetFramework.targets` (the target framework of projects made for Microsoft's WPF), `WpfNt.Trimming.targets`, `WpfNt.Version.props` (the package version, `WpfNtVersion`) | 50 KB |
| `buildTransitive/` | `IceTeaGroup.WPF-NT.props`, `IceTeaGroup.WPF-NT.targets`: the package as a PackageReference (applications with the SDK's files, class libraries) | 4 KB |
| `targets/`, `tools/net10.0/`, `tools/net472/` | `Microsoft.WinFX.targets`; the markup compiler (PresentationBuildTasks) for `dotnet build` and, built for .NET Framework, for Visual Studio's MSBuild | 3 MB |
| `lib/net10.0/` | The WPF NT assemblies, x64 build: WindowsBase, System.Xaml, PresentationCore, PresentationFramework, ReachFramework, PresentationUI, UIAutomation*, System.Printing, System.Windows.Primitives, System.Windows.Input.Manipulations, DirectWriteForwarder, the themes (Aero2, Fluent, Android, iOS, and the classic Aero, AeroLite, Classic, Luna, Royale), System.Windows.Controls.Ribbon, UIAutomationClient, the PresentationFramework-System* extensions (SystemCore, SystemData, SystemDrawing, SystemXml, SystemXmlLinq), System.Windows.Presentation, WpfNt.Platform, WpfNt.Modern, WpfNt.Accessibility, and the assemblies they need that Microsoft's WindowsDesktop framework would provide (System.IO.Packaging, System.Configuration.ConfigurationManager, System.Security.Permissions, the Windows build of System.Windows.Extensions, System.Private.Windows.Core, Accessibility, ...). Also the compile references of libraries. | 19 MB |
| `lib/net10.0/<culture>/` | The translations of WPF NT's built-in texts in 13 languages, for every architecture. Applications get all of them, or the languages of `SatelliteResourceLanguages` | 7 MB |
| `arm64/` | The same assemblies, arm64 build | 19 MB |
| `backends/sdl/{x64,arm64}/` | The SDL3 desktop backend | 45 KB each |
| `backends/windows/{x64,arm64}/` | The native Windows backend (desktop applications, unless `WpfNtWindowsBackend=false`) | 85 KB each |
| `backends/x11/{x64,arm64}/` | The native X11 backend (desktop applications, unless `WpfNtX11Backend=false`) | 100 KB each |
| `backends/wayland/{x64,arm64}/` | The native Wayland backend (desktop applications, unless `WpfNtWaylandBackend=false`; picked first on Wayland sessions) | 100 KB each |
| `backends/macos/{x64,arm64}/` | The native macOS backend (desktop applications, unless `WpfNtMacOSBackend=false`; picked first on macOS) | 100 KB each |
| `backends/android/`, `backends/ios/` | The Android and iOS backends | 0.1 MB each |
| `native/{linux-x64,linux-arm64,osx,win-x64,win-arm64}/` | SDL3, built from the official sources (zlib license, `LICENSE-SDL3.txt`); `osx` is universal | 3.5–4.5 MB each |
| `compat/{x64,arm64}/`, `compat/native/{linux-x64,linux-arm64,osx-arm64,osx-x64}/` | The Win32 compatibility layer (`WpfNt.Win32Compat`) and its native library (docs/COMPATIBILITY.md): next to Linux and macOS desktop applications, installed by a startup hook | 0.3 MB |
| `registry/{x64,arm64}/` | WPF NT's `Microsoft.Win32.Registry`, an emulated registry (Linux and macOS desktop applications) | 50 KB each |
| `webview2/{x64,arm64}/` | WPF NT's WebView2 stand-in (`Microsoft.Web.WebView2.Core`, `.Wpf`, `.WinForms`, the last compiled against the IceTeaGroup.WinForms-NT package): replaces the `Microsoft.Web.WebView2` package's assemblies off Windows | 0.2 MB each |
| `winforms/{x64,arm64}/` | `WindowsFormsIntegration` (WPF's side of the interop: `WindowsFormsHost`, `ElementHost`), compiled against the IceTeaGroup.WinForms-NT package. winforms-nt itself is **never** in this package: a project with `UseWindowsForms` gets the IceTeaGroup.WinForms-NT package from nuget.org as an implicit `PackageReference` at the version this package was packed with (`WpfNtWinFormsNtVersion`, from `WinFormsNtVersion` in `eng/WPF-NT/WpfNt.props`) | 0.2 MB each |

The package is about 27 MB (about 67 MB unpacked); the published sizes are in each CI run's summary.

`lib/` holds WPF NT's `Microsoft.Win32.SystemEvents` (dotnet/runtime's throws outside Windows; WPF NT's raises its
events from the notifications WPF receives). `lib/` also holds the WindowsDesktop assemblies that applications do not reference by default but that applications
compiled for Windows load: `System.Windows.Controls.Ribbon` (compiled XAML loads every assembly mapped to the WPF XAML
namespace, so without it such applications failed with a `XamlParseException`), `UIAutomationClient`, the classic
themes (Aero, AeroLite, Classic, Luna, Royale; loaded by name), the PresentationFramework-System* extensions and
`System.Windows.Presentation`. `eng/WPF-NT/make-prebuilt.sh` builds them with `eng/WPF-NT/WpfNt.PrebuiltExtras.proj`.
`WindowsFormsIntegration` is in `winforms/` (docs/INTEROP.md). Not shipped: the WindowsDesktop
assemblies with no project in this tree (the C++/CLI `PresentationNative`, `wpfgfx`, `PenImc`, `ReachFramework`'s native
parts) are replaced by WPF NT's managed code or not available, and the `System.Windows.Forms` family is the WinForms-NT
package's (nuget.org), which projects with `UseWindowsForms` reference.

### iOS

The iOS backend is built on macOS with the iOS workload, while everything else is built on Linux. So that every
published version has every backend (an iOS application can use the newest version like any other), the packages job
on Linux compiles the iOS backend against the iOS reference assembly (`Microsoft.iOS.dll` from the `Microsoft.iOS.Ref`
package on nuget.org; `eng/WPF-NT/ios-compile-check.sh`, the same sources and references as the workload's build).
Manual runs with "Include iOS" build it on a macOS runner with the iOS workload instead, and the publish job packs
that build. The run summary says which one a version has ("compiled on Linux against the Microsoft.iOS reference
assembly" or "built with the iOS workload on macOS"); the package description does not. Why not
the alternatives: a version without iOS on most pushes would leave iOS applications pinned to old versions, and a
cached macOS build would go stale against the WPF NT assemblies it is compiled against; a macOS runner on every push
costs ten times the Linux minutes.

### CI

`wpfnt-packages.yml`: the `packages` job (Linux) builds WPF NT for x64 and arm64, the Android backend and the iOS
backend (reference assembly), and stages the package's files (`pack-sdk.sh --stage <dir> --stage-only`); the `ios`
job (macOS, runs with "Include iOS" and tag runs) builds the iOS backend with the workload; the `publish` job (Linux) packs
the staged files (`pack-sdk.sh --from-stage <dir> [--ios-dll <macOS build>]`), checks the package and publishes it.

### Local package

```sh
eng/WPF-NT/make-prebuilt.sh /tmp/prebuilt-x64
WPFNT_PLATFORM=arm64 eng/WPF-NT/make-prebuilt.sh /tmp/prebuilt-arm64        # optional (x64 only without it)
eng/WPF-NT/pack-sdk.sh --x64 /tmp/prebuilt-x64 [--arm64 /tmp/prebuilt-arm64] \
  [--sdl3 <dir with linux-x64/libSDL3.so.0, osx/libSDL3.dylib, win-x64/SDL3.dll ...>] [--android] [--ios-ref] \
  [--version 0.1.0-dev] [--out artifacts/packages]
```

The Win32 compatibility layer's native libraries are compiled for the four RIDs with clang and lld (ld.lld,
ld64.lld). Windows Forms: `WindowsFormsIntegration` and `Microsoft.Web.WebView2.WinForms` are built against the
IceTeaGroup.WinForms-NT package (restored from nuget.org); winforms-nt's own assemblies are not copied, and the packages workflow
fails when the package contains `System.Windows.Forms.dll` or `System.Drawing.Managed.dll`.
SDM (System.Drawing.Managed), which PresentationCore uses, is the SystemDrawing-NT package too: the SDK references it
implicitly (`WpfNtSdmVersion`, the `SystemDrawingNtVersion` of `eng/WPF-NT/WpfNt.props`, never pinned; run time only, so
its System.Drawing types do not reach the application's compiler), and the prebuilt keeps it out of `lib/` (in `sdm/`, for
the desktop runtime only).

`--android` needs the android workload (and `ANDROID_SDK_ROOT`), `--ios-ref` downloads the iOS reference assembly from
nuget.org. The default version, `0.1.0-dev`, is the one `samples/HelloSdk/global.json` names; the script removes that
version from the NuGet cache so that a repacked package is restored again.

### Former packages

Before the single package, WPF NT was published as `WpfNt.Sdk` (the SDK) with `WpfNt.Runtime`, `WpfNt.Platform.Sdl`,
`WpfNt.Platform.Android` and `WpfNt.Platform.iOS`, which the SDK referenced as implicit PackageReferences. They are no
longer published; a project moves by writing `IceTeaGroup.WPF-NT` instead of
`WpfNt.Sdk` in its `Sdk` attribute or `global.json`. `WpfNt.Prebuilt`, the interim package of the WPF NT designer, is
still packed as a run artifact but no longer published (the designer uses a committed prebuilt folder).

## Third-party WPF packages

Packages built for Microsoft's WPF (MahApps.Metro, Microsoft.Xaml.Behaviors.Wpf, Extended.Wpf.Toolkit, ...) have
assemblies for `net6.0-windows7.0`, `netcoreapp3.1` or `net462`, and declare
`<frameworkReference name="Microsoft.WindowsDesktop.App.WPF" />`. Off Windows the .NET SDK refuses that reference
(NETSDK1136), and on Windows it would make the application run on Microsoft's WPF. The WPF-NT project SDK maps them to WPF NT:

| | |
|---|---|
| Assets | `AssetTargetFallback` starts with `net10.0-windows7.0;net10.0-windows10.0.26100.0`, so a package with only Windows (or .NET Framework) assemblies restores its Windows build. Their references to WindowsBase, PresentationCore, PresentationFramework, System.Xaml (versions 4.0 to 10.0, Microsoft's public keys) bind to WPF NT's assemblies, which have the same names and keys. `WpfNtWindowsAssetFallback=false` turns this off. NU1701 is not reported. |
| Framework reference | `Microsoft.WindowsDesktop.App.WPF` from a package (or written in the project) is removed before the SDK resolves frameworks: no NETSDK1136, nothing in `runtimeconfig.json` but `Microsoft.NETCore.App`. `Microsoft.WindowsDesktop.App` (WPF and Windows Forms) is removed with warning WPFNT1001 (Windows Forms types are missing at run time); `Microsoft.WindowsDesktop.App.WindowsForms` is kept and fails. `WpfNtReplaceWindowsDesktopFramework=false` turns this off. |
| CA1416 | Assemblies built for `-windows` say `[SupportedOSPlatform("windows7.0")]`, so every call into them would be a CA1416 warning. The SDK suppresses CA1416 (`WpfNtPlatformCompatibilityWarnings=true` keeps it, for the Windows-only APIs of the BCL). |
| Windows builds next to others | `AssetTargetFallback` only applies to a package with nothing that fits `net10.0`. A package that also has a .NET build (ModernWpfUI: `lib/netcoreapp3.0` next to `lib/net5.0-windows7.0`) restores the .NET build, which may need what the Windows build does not (ModernWpfUI's references the Windows Runtime contracts: NETSDK1149); a package with build files for any framework (MaterialDesignThemes: `build/MaterialDesignThemes.targets`) gets no assemblies at all (MC3074 for its XAML namespace). The SDK uses the package's Windows build instead, as NuGet does for a `-windows` target framework: the newest `lib/netX.Y-windows` folder up to .NET 10 without a Windows SDK version (or `7.0`: no Windows Runtime projections), unless it is older than the .NET build NuGet chose; the dependencies only the replaced builds declare are dropped (not a package the project references itself). The build says which: `WPF NT: the Windows build of ModernWpfUI is used (as on Microsoft's WPF); without Microsoft.Windows.SDK.Contracts...`. `WpfNtPreferWindowsAssets=false` turns this off. |
| System.Windows.Extensions | A package that brings the `System.Windows.Extensions` package would replace WPF NT's Windows build of it with the throwing non-Windows build; its runtime assets are removed. |

Verified: `tests/WPF-NT/Packaging/ThirdPartyWpf` references `Microsoft.Xaml.Behaviors.Wpf` 1.1.142 (only
`net8.0-windows7.0`/`net462`), `MahApps.Metro` 2.4.11 (`netcoreapp3.1` with the WPF framework reference, plus
ControlzEx), `ModernWpfUI` 0.9.6 and `MaterialDesignThemes` 5.4.0 from nuget.org and uses `Interaction.Triggers`
(`EventTrigger` with `InvokeCommandAction`, `CallMethodAction`, `ChangePropertyAction`), `Interaction.Behaviors`, a
MahApps and a ModernWpf `ToggleSwitch` and a Material Design `Card` with a `PackIcon` in XAML: it builds on Linux with
warnings as errors, fails with NETSDK1136 when `WpfNtReplaceWindowsDesktopFramework=false` and with NETSDK1149 when
`WpfNtPreferWindowsAssets=false`. The
downloaded assemblies are not run. The same window was run headless with Microsoft.Xaml.Behaviors compiled from its
sources (github.com/microsoft/XamlBehaviorsWpf, as an `IceTeaGroup.WPF-NT` class library): the click runs the command, the
method and the property change, and the drag behavior attaches.

Control libraries from nuget.org, each in a sample of its own (`samples/ControlLibraries`, screenshots in
`docs/images/control-libraries/`), built and run on Linux under Xvfb with the packages unmodified: ModernWpfUI 0.9.6
(its `net5.0-windows7.0` build, by the rule above), MahApps.Metro 2.4.11 (`netcoreapp3.1`, ControlzEx 4.4.0),
WPF-UI 4.3.0 (`net10.0-windows7.0`) and MaterialDesignThemes 5.4.0 (`net10.0-windows7.0`, by the rule above).

## Verified

- Locally (Linux x64, a package from `pack-sdk.sh` with the x64 build, SDL3 for linux-x64 and win-x64, the Android
  backend and the iOS backend compiled against the reference assembly), from an empty NuGet cache: `samples/HelloSdk`
  builds and passes its `--snapshot` run (headless: two clicks, the PNG, exit code 0); its NativeAOT publish passes the
  same run; `tests/WPF-NT/Packaging/Libraries` (a XAML library on the project SDK, a code library with a
  `PackageReference`, an application using both) runs headless with one set of WPF NT assemblies, and the packed code
  library depends on `IceTeaGroup.WPF-NT`; `tests/WPF-NT/Packaging/ThirdPartyWpf` builds (and fails with NETSDK1136 when
  `WpfNtReplaceWindowsDesktopFramework=false`); `tests/WPF-NT/Packaging/AndroidApp` builds Debug and Release APKs
  (Release: both ABIs, AOT-compiled; not run, no emulator here); `-r linux-arm64` compiles against the arm64 build;
  `-r win-x64` puts `WpfNt.Platform.Windows.dll` and `SDL3.dll` next to the application.
- Locally (Linux x64, a package with the x64 build and winforms-nt): `tests/WPF-NT/Packaging/WindowsProject` (a
  `net472;net8.0-windows;net6.0-windows` project with `UseWPF`, `UseWindowsForms`, Windows RIDs) runs and passes its
  checks; open-source WPF applications switched by their Sdk line build and run under Xvfb (MIGRATION.md, "Applications
  tried"); `-r osx-arm64` publishes with an `.app` bundle; `-r win-x64` leaves the compatibility layer and the
  registry out.
- CI (`wpfnt-packages.yml`, publish job) repeats the HelloSdk run and its NativeAOT publish, the class library check
  (including the packed library's dependency), the third-party build and the Android build with every published
  version before it publishes it.

## The runner: unmodified Windows applications

Besides the `IceTeaGroup.WPF-NT` package (for applications built with WPF NT), WPF NT is packed as **the runner `wpf-nt`**: the
WPF NT desktop runtime (WPF NT installed as the `Microsoft.WindowsDesktop.App` shared framework, with the Win32
compatibility layer `WpfNt.Win32Compat`) and its launcher, with which .NET applications built for Windows run from
their original binaries on Linux and macOS. For users: [RUNNER.md](RUNNER.md). How it works, and the layer's function
table: [COMPATIBILITY.md](COMPATIBILITY.md).

```sh
eng/WPF-NT/pack-runner.sh --x64 /tmp/prebuilt-x64 --arm64 /tmp/prebuilt-arm64 [--version 0.1.0-dev] [--sdl3 <dir>] [--out artifacts/runner]
tests/WPF-NT/Runner/test-runner.sh --tool-feed artifacts/runner         # the packed archive and tool, installed and run
```

| Output (`artifacts/runner/`) | Content | Size (archives: linux-x64, without SDL3) |
|---|---|---|
| `wpf-nt-<version>-<rid>.tar.gz` | One folder `wpf-nt-<version>-<rid>/`: the command `wpf-nt` (a script), `lib/wpf-nt/` (the launcher, `WpfNt.Runner`), `shared/Microsoft.WindowsDesktop.App/10.0.15/` (the desktop runtime), `addons/winforms/` (the Windows Forms add-on), `install.sh`, `share/wpf-nt.desktop`, `README.md`, `wpf-nt.json` (version, RID, commit), `LICENSE.TXT`, `THIRD-PARTY-NOTICES.TXT`, `LICENSE-SDL3.txt` with SDL3. No absolute paths, no symbolic links: it runs from wherever it is unpacked, and needs only a .NET 10 runtime on the machine. | 8.7 MB (25 MB unpacked) |
| `IceTeaGroup.WPF-NT.Runner.<version>.nupkg` | The .NET tool, command `wpf-nt`: one framework-dependent tool package (net10.0, `DotnetToolSettings.xml` version 1, not RID-specific, so SDKs before 10 install it too) with the launcher and `desktop-runtime/`, the desktop runtime of every RID packed (below). No SDL3. | 19 MB (all four RIDs) |
| `install.sh` | The per-user installer (also in every archive): `~/.local/share/wpf-nt`, `~/.local/bin/wpf-nt`, `--addon`, `--desktop`, `--uninstall` | 7 KB |
| `SHA256SUMS` | Of the files above | |

**RIDs**: linux-x64, linux-arm64, osx-x64, osx-arm64 (`--rids` narrows them; by default the two of each prebuilt given).
The managed assemblies come from a prebuilt folder of the RID's architecture; the native library of the compatibility
layer is compiled for the RID on the build machine (`eng/WPF-NT/win32compat/build-native.sh`: cc, or clang with
ld.lld/ld64.lld for the others, no SDK), so a Linux machine makes all four. SDL3 for the SDL backend comes from
`--sdl3 <dir>` (the folder `pack-sdk.sh` takes: `linux-x64/`, `linux-arm64/`, `osx/`); without it only an archive for
the build machine's own RID gets the prebuilt's SDL3, and the others rely on the native X11, Wayland and macOS backends
or the system's SDL3. The .NET tool package never carries SDL3, to keep it small: only the archives do. Installed as a
tool, `wpf-nt` uses the native X11, Wayland and macOS backends as always, and the SDL backend (`--backend Sdl`, or a
Wayland session the Wayland backend cannot use) loads the system's `libSDL3` (or `WPFNT_SDL3`); without one, such a
session runs through XWayland.

**No Windows RID**, deliberately: on Windows a Windows-built application runs on Microsoft's .NET Desktop Runtime, which
is its reference implementation; the compatibility layer is switched off on Windows (the application's `user32` calls
must reach the real `user32`, with real window handles, which WPF NT's platform windows do not give them); and
replacing the machine's `Microsoft.WindowsDesktop.App` would be a way to test WPF NT, not to run applications.
Applications use WPF NT on Windows by being built with the `IceTeaGroup.WPF-NT` SDK ([MIGRATION.md](MIGRATION.md)). So there is no
`install.ps1`, and `wpf-nt` says so when it is started on Windows.

**The package id** `IceTeaGroup.WPF-NT.Runner`: `IceTeaGroup.WPF-NT` is the SDK and library package, so the tool needs an id of its own; its
command is `wpf-nt` (`ToolCommandName`). The id is set in `src/Microsoft.DotNet.Wpf/src/WpfNt.Runner/WpfNt.Runner.csproj`
(`PackageId`), and named in `pack-runner.sh`, `test-runner.sh` and `wpfnt-packages.yml`.

**The tool's `desktop-runtime/`**: the trees of the RIDs (below) differ little. WPF NT's managed assemblies are built
per processor (x64 and arm64 PE images) and are the same files on Linux and macOS; what differs per operating system is
the platform backends (`WpfNt.Platform.X11.dll` and `WpfNt.Platform.Wayland.dll`, `WpfNt.Platform.MacOS.dll`), the native library of the compatibility
layer (`libwpfnt_win32compat.so`, `.dylib`), the framework's deps.json (it names the RID and those files) and
`wpf-nt.json`. `pack-runner.sh` compares the trees of each processor's RIDs file by file and writes:

| In `tools/net10.0/any/desktop-runtime/` | Content |
|---|---|
| `x64/shared/Microsoft.WindowsDesktop.App/10.0.15/`, `arm64/...` | the framework files that are the same in every RID of the processor |
| `x64/linux/`, `x64/osx/`, `arm64/linux/`, `arm64/osx/` | `wpf-nt.json` of the RID, and `shared/Microsoft.WindowsDesktop.App/10.0.15/` with the files that differ: deps.json, the backend, the native library |
| `LICENSE.TXT`, `THIRD-PARTY-NOTICES.TXT`, `share/` | as in the archives |

`wpf-nt` (`RuntimeLayout.cs`, `DesktopRuntime`) takes `desktop-runtime/<processor>/` with its folder of the operating
system, and the application's private .NET root gets the framework as a folder of links to both (a file of the
operating system's folder wins); `wpf-nt --install` copies the same files. A machine whose RID the package does not
have gets a message naming the RIDs it has. The archives and the tree of `make-desktop-runtime.sh` keep one folder per
RID, as before.

**Versioning**: `--version` is the version of the `IceTeaGroup.WPF-NT` package the runner is released with (CI: the version of the
packages run, `0.1.0-ci.<date>.t<time>.g<commit>`; locally `0.1.0-dev`). It names the archives and packages, is in
`wpf-nt.json`, and is what `wpf-nt --version` prints with the WPF NT commit. The framework inside stays
`Microsoft.WindowsDesktop.App` 10.0.15 whatever the runner's version: the .NET host requires a version at or above
what applications ask for, and 10.0.15 is the dotnet/wpf release WPF NT is imported from.

**Windows Forms**: `make-desktop-runtime.sh` puts Windows Forms into a folder of its own (`addons/winforms`):
`System.Windows.Forms.dll` and `System.Drawing.Managed.dll` unchanged from the IceTeaGroup.WinForms-NT and IceTeaGroup.SystemDrawing-NT packages
(the NuGet cache, after the restore of the bridge), `WindowsFormsIntegration`, `Microsoft.Web.WebView2.WinForms`, the
generated facades and `winforms-nt.version`. The archives carry it, and the tool package has it in
`desktop-runtime/<arch>/addons/winforms`. `test-runner.sh` checks that the archive has it and runs WinFormsCompatProbe
through it.

**One tree, two scripts**: `eng/WPF-NT/make-desktop-runtime.sh` makes the tree of one RID
(`artifacts/desktop-runtime/<rid>/`, with `addons/winforms`) and its archive, for
development and for the scripts that run applications from the build tree (`tests/WPF-NT/Compat/ILSpy/run-ilspy.sh`,
`tests/WPF-NT/Compat/LinqPad/run-linqpad.sh`); `pack-runner.sh` calls it per RID.

| In the tree | Content |
|---|---|
| `shared/Microsoft.WindowsDesktop.App/10.0.15/` | the prebuilt's `lib/` (WPF NT and the assemblies it needs), the OS's backends (Linux: X11, Wayland, SDL3; macOS: macOS, SDL3), `WpfNt.Win32Compat.dll`, `libwpfnt_win32compat.so`/`.dylib`, WPF NT's `Microsoft.Win32.Registry`, `Microsoft.WindowsDesktop.App.deps.json` and `.runtimeconfig.json` (`eng/WPF-NT/tools/DesktopRuntime`) |
| `.../Microsoft.Web.WebView2.{Core,Wpf}.dll` | WPF NT's WebView2 stand-in (from the prebuilt's `optional/webview2/`; version 1.0.60000.0, above every WebView2 SDK version, so it is bound instead of the copy an application carries: [WEBVIEW.md](WEBVIEW.md), "Assembly identity") |
| `lib/wpf-nt/` | `wpf-nt.dll` with its runtimeconfig (net10.0, `rollForward: Major`) and deps.json; `wpf-nt-open` (the desktop entry's wrapper) |
| `addons/winforms/` | the Windows Forms add-on (from the IceTeaGroup.WinForms-NT package), with `winforms-facades.md` (the facade report) and `winforms-nt.version` |

The versions 6.0.99 to 9.0.99 of the framework (for applications built for .NET 6 to 9) are links `wpf-nt` makes in
the application's private .NET root, not part of the tree.

**CI**: nothing runs on push or on a schedule.

| Workflow, input | What it does |
|---|---|
| `wpfnt-ci.yml`, `desktop_runtime` | Packs the runner for linux-x64 (`0.1.0-ci`), runs `test-runner.sh` on the packed archive and tool, uploads them as the artifact `wpf-nt-runner-linux-x64`. With `macos` as well: the same on macOS arm64. |
| `wpfnt-macos.yml`, part `runner` | Packs the runner on a Mac (osx-arm64), runs `test-runner.sh`, then Win32CompatProbe with the native macOS backend and ProcessLaunchProbe, with diagnostics of the Mach-O library. Also in part `all`, where it cannot fail the run. |
| `wpfnt-packages.yml`, `runner` (or `release`) | Packs all four RIDs with the run's version and SDL3, tests linux-x64, uploads the artifact `wpf-nt-runner` (archives, the tool package, `install.sh`, `SHA256SUMS`), and with `release` the publish job adds `IceTeaGroup.WPF-NT.Runner.<version>.nupkg` to the artifact `nuget-org`, which `publish.yml` pushes to nuget.org. |

**nuget.org**: a release is a "WPF NT packages" run with a version and `release` ("Packages for nuget.org"), which
leaves `IceTeaGroup.WPF-NT`, `IceTeaGroup.WPF-NT.Runner` and `IceTeaGroup.WPF-NT.Import` (the migration tool `wpf-nt-import`, [MIGRATION.md](MIGRATION.md))
with that version, verified, as its artifact `nuget-org`; then the `Publish` workflow (`.github/workflows/publish.yml`)
is started by hand with that run's id, checks `SHA256SUMS` and pushes the three packages with trusted publishing
(`NuGet/login`, no API key). Pushing a tag `v<version>` does both: a release run of that version (with "Include iOS"
and the templates), then `Publish` with its id when it succeeds. nuget.org's trusted publishing policy names `iceteagroup/WPF-NT`, workflow `publish.yml`,
environment `nuget`; the repository variable `NUGET_USER` is the nuget.org account that owns it.

A release needs passing tests: run `eng/WPF-NT/test-release.sh` on Linux with everything committed and merge the record it writes
(`eng/WPF-NT/release-tests.txt`) with the pull request. A "WPF NT packages" run with `release` looks for the record of exactly this source and runs no
tests itself, so any later change needs a new run. A manual run can go without in an emergency ("Publish without
tests"); a tag can not. `--no-record` only runs the tests; `eng/WPF-NT/release-tests.sh` lists them. They also compile the
Android code, for which the script needs the `android` workload (`dotnet workload install android`) and a JDK.

**GitHub Releases** are not made: no tag, no archives attached. What it would take: a release (tag) with the four
archives, `install.sh` and `SHA256SUMS` attached, after which
`sh install.sh https://github.com/iceteagroup/WPF-NT/releases/download/<tag>/wpf-nt-<version>-<rid>.tar.gz` works.

Verified on Linux x64 from the packed archive and the packed tool: `test-runner.sh` (65 checks), and ILSpy's official
release ([RUNNER.md](RUNNER.md), "Verified applications"). Not run yet: the linux-arm64 and macOS archives and tools.

## WebView2

WPF NT's WebView2 stand-in ([WEBVIEW.md](WEBVIEW.md)): `Microsoft.Web.WebView2.Core`, `Microsoft.Web.WebView2.Wpf` and
`Microsoft.Web.WebView2.WinForms`, with the names and public key of Microsoft's WebView2 SDK assemblies, over the
platform's web engine (the engines themselves are in `WpfNt.Platform`, WebKitGTK, and in the macOS, iOS and Android
backends).

| Where | What |
|---|---|
| Prebuilt folder (`eng/WPF-NT/make-prebuilt.sh`) | `optional/webview2/Microsoft.Web.WebView2.Core.dll`, `.Wpf.dll` (not referenced by prebuilt-mode projects) |
| The runner's desktop runtime, Linux and macOS (`eng/WPF-NT/make-desktop-runtime.sh`) | Both, in `shared/Microsoft.WindowsDesktop.App/<version>/` and its deps.json: unmodified applications that use WebView2 (LINQPad) get them instead of Microsoft's |
| The runner, Windows | Not made (Windows has Microsoft's WebView2) |
| `IceTeaGroup.WPF-NT` package | `webview2/`: for Linux and macOS desktop applications, the runtime assets of the `Microsoft.Web.WebView2` package are replaced by the stand-in (same file names and deps.json entries; the application compiles against Microsoft's assemblies). On Windows Microsoft's are kept. `WpfNtWebView2=false` turns it off |
| `Microsoft.Web.WebView2.WinForms` | Built only with winforms-nt (`eng/WPF-NT/WinFormsNt.targets`); part of the runner's Windows Forms add-on |

WebKitGTK is not shipped: Linux machines need it installed (`libwebkit2gtk-4.1-0` on Debian and Ubuntu,
`webkit2gtk4.1` on Fedora); without it `CoreWebView2Environment.CreateAsync` throws `WebView2RuntimeNotFoundException`
with the package name.

## Browser (WebAssembly)

The package carries the browser backend (`backends/browser/`), and the project SDK builds a web page from a project
whose `RuntimeIdentifier` is `browser-wasm` ([WASM.md](WASM.md)):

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

```sh
dotnet publish -c Release       # bin/Release/net10.0/publish/wwwroot: static files for any web server
```

It is the project of a desktop application with one more line (or none: `dotnet publish -r browser-wasm` on the
desktop project builds the page too). The shape follows the mobile targets, which are also chosen by a property of
the same project (`net10.0-android`, `net10.0-ios`): there is no separate head project, because the SDK provides
what a head would hold.

| What | Where it comes from |
|---|---|
| The WebAssembly build | `Sdk/WpfNt.Browser.props` and `.targets` import `Microsoft.NET.Sdk.WebAssembly`'s props and targets around `Microsoft.NET.Sdk`'s when the `RuntimeIdentifier` is `browser-wasm`. No workload for the interpreter; `RunAOTCompilation=true` needs `wasm-tools` |
| The backend | `backends/browser/WpfNt.Platform.Browser.dll`, referenced instead of the desktop backends, SDL3 and the accessibility bridges; `backends/browser/build/WpfNt.Platform.Browser.targets` (the native wait of native builds, the AOT selection, the assemblies loaded after startup) |
| The page | `backends/browser/wwwroot/wpf-nt.js`, and `backends/browser/template/index.html` and `main.js` unless the project has its own `wwwroot/index.html` / `wwwroot/main.js` |
| Fonts | `backends/browser/fonts`: Liberation Sans and DejaVu Sans with their licenses, served from `wwwroot/fonts`; `WpfNtBrowserFont` items add the project's, `WpfNtBrowserDefaultFonts=false` leaves the two out |
| The entry point | Generated (`WpfNtBrowserProgram`: the fonts, then the `x:Class` of `App.xaml`, `InitializeComponent`, `Application.RunAsync`) unless the project sets `StartupObject`; `WpfNtBrowserGenerateMain=false` turns it off |
| Trimming | `PublishTrimmed` with `TrimMode=partial`: the framework only; the roots of `Sdk/WpfNt.Trimming.targets` |

`tests/WPF-NT/Packaging/BrowserApp` is such a project, built against the packed package and run in headless Chromium
with and without JavaScript Promise Integration (`eng/WPF-NT/wasm/packaged.js`; the WebAssembly workflow does both):

```sh
eng/WPF-NT/pack-sdk.sh --x64 artifacts/prebuilt --no-winforms          # artifacts/packages/IceTeaGroup.WPF-NT.0.1.0-dev.nupkg
dotnet publish tests/WPF-NT/Packaging/BrowserApp -c Release
node eng/WPF-NT/wasm/packaged.js tests/WPF-NT/Packaging/BrowserApp/bin/Release/net10.0/publish/wwwroot
```

`pack-sdk.sh` builds the backend against the x64 prebuilt folder (`--no-browser` leaves it out). The published
application is 9.5 MB with brotli (a window with a button; the interpreter).

Limits: a `dotnet new` template does not exist (the project above is all of it); Visual Basic projects get no
generated entry point (set a `StartupObject`); a project that targets several runtime identifiers at once
(`RuntimeIdentifiers`) is not handled: the page is built by the `RuntimeIdentifier` (singular) or `-r browser-wasm`.

## Limits

- **Visual Studio**: the package carries the markup compiler for Visual Studio's .NET Framework MSBuild
  (`tools/net472`); a Visual Studio build of an application made with the package has not been run yet. Visual
  Studio's XAML designer runs Microsoft's WPF (MIGRATION.md, "Visual Studio").
- **Architectures**: x64 and arm64 only (no x86, no 32-bit ARM). A portable desktop build (`WpfNtPortableApp=true`)
  gets the x64 build.
- **Windows Forms**: `UseWindowsForms` adds the newest IceTeaGroup.WinForms-NT package (nuget.org, never pinned); packages that
  need Microsoft's Windows Forms framework warn (WPFNT1001) unless the project sets `UseWindowsForms`. Libraries built
  for Windows that use Windows Forms types outside `System.Windows.Forms` (`System.Windows.Forms.Primitives`, ...) find
  no facades in an SDK application (the runner's add-on has them).
- **Packages with native Windows code** (P/Invoke into user32, DWM, ...): Linux and macOS desktop applications get the
  Win32 compatibility layer (`compat/`, docs/COMPATIBILITY.md), which answers the UI-related calls; others return its
  documented defaults or fail. NativeAOT applications do not get it (no startup hooks).
- **iOS**: the backend of most versions is compiled on Linux against the reference assembly (see "iOS" above); the
  iOS application needs its own `StartupObject` (its app delegate), as `samples/NorthwindDashboard.iOS`. iOS
  applications have not been built from the package yet (no macOS here).
- **Libraries packed with the project SDK** do not declare a dependency on `IceTeaGroup.WPF-NT` (the application's SDK provides WPF
  NT, as the WindowsDesktop framework does on Windows); libraries with a `PackageReference` do.
- **Templates** (`dotnet new wpfnt`, PLAN 9.3) do not exist yet.
- `WpfNt.Prebuilt` stays until the designer (iceteagroup/WPF-NT-Designer) uses `IceTeaGroup.WPF-NT`.
