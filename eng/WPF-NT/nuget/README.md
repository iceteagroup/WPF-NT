[![WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install.](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/banner/banner-dark.svg)](https://wpf-nt.org)

[Live demo](https://wpf-nt.org) · [Gallery](https://wpf-nt.org/gallery) · [Docs](https://wpf-nt.org/docs/) · [Designer](https://wpf-nt.org/gallery#designer)

# WPF-NT

**WPF for .NET, everywhere.** The WPF you know, rebuilt from the MIT sources of dotnet/wpf, on **Windows, macOS,
Linux, Android, iOS and in the browser (WebAssembly)**. The same XAML, controls, styles and data binding; the native
Windows parts (milcore/DirectX, DirectWrite, WIC, LineServices, Win32) are replaced by managed code on
[SystemDrawing-NT](https://www.nuget.org/packages/IceTeaGroup.SystemDrawing-NT): no DirectX, the same look and behaviour on every
platform.

![The Northwind dashboard on Windows](../../../docs/images/windows-native/northwind-maximized.png)

| macOS | Linux | Browser |
|---|---|---|
| ![macOS](../../../docs/images/macos/northwind-full-screen.png) | ![Linux](../../../docs/images/x11-desktops/xfce-northwind-maximized.png) | ![Browser](../../../docs/images/wasm/northwind-overview.png) |

| iPad | iPhone | Android |
|---|---|---|
| ![iPad](../../../docs/images/ios/northwind-ipad-overview.png) | ![iPhone](../../../docs/images/ios/northwind-iphone-overview.png) | ![Android](../../../docs/images/android/phone-overview.png) |

The same application, one code base, on every platform: the Northwind dashboard sample.

- **Your WPF code, unchanged.** Microsoft's managed WPF is kept as it is: XAML, styles and templates, data binding,
  commands, dialogs, MVVM libraries such as CommunityToolkit.Mvvm, MahApps.Metro and
  Microsoft.Xaml.Behaviors.
- **Native windows on each platform.** Win32 on Windows, AppKit on macOS, Wayland and X11 on Linux, Android and iOS/iPadOS apps,
  and a page in the browser; HiDPI, IME, accessibility, touch with fling scrolling and the soft keyboard on phones and
  tablets.
- **Modern look.** WPF's own themes (Aero2, Fluent, Classic and the others) plus Material 3, iOS, Bootstrap, Breeze and Neumorphic
  themes; ThemeMode="Native" picks the platform's own.
- **Beyond the classic controls.** Charts, gauges, KPI panels, Kanban, Gantt, scheduler, org chart, maps, a modern data
  grid, a command palette, a media player, CSS-style animations (Motion.Enter="fade-in-up 400ms").
- **In a web page.** Blocking calls (ShowDialog, MessageBox.Show) work in browsers with JavaScript Promise
  Integration; ShowDialogAsync, MessageBox.ShowAsync and Application.RunAsync work everywhere.

## Designer

WPF NT comes with a brand new visual designer for **Visual Studio**, **Visual Studio Code** (Windows, Linux and macOS)
and **JetBrains Rider** (Windows, Linux and macOS). The extensions and plugins are available on
[wpf-nt.org](https://wpf-nt.org); the source is at [iceteagroup/WPF-NT-Designer](https://github.com/iceteagroup/WPF-NT-Designer)
(MIT license).

## Quick start

```xml
<Project Sdk="IceTeaGroup.WPF-NT/@VERSION@">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

Or put the version in a global.json next to the solution and write &lt;Project Sdk="IceTeaGroup.WPF-NT"&gt;:

```json
{ "msbuild-sdks": { "IceTeaGroup.WPF-NT": "@VERSION@" } }
```

```sh
dotnet run                                    # Windows, Linux, macOS
dotnet publish -c Release -r osx-arm64        # a macOS .app bundle
dotnet publish -c Release -r browser-wasm     # the same application as a web page
```

An existing WPF project switches by its Sdk line alone: Sdk="Microsoft.NET.Sdk" becomes Sdk="IceTeaGroup.WPF-NT" (with the
global.json above); net8.0-windows, UseWPF, App.xaml and resources keep working. Class libraries can also
reference the package as a PackageReference.

## Unmodified Windows applications

Applications already built for Windows run from their original files with the
[wpf-nt tool](https://www.nuget.org/packages/IceTeaGroup.WPF-NT.Runner): wpf-nt run MyApp.dll.

Website: [wpf-nt.org](https://wpf-nt.org) · Source: [GitHub](https://github.com/iceteagroup/WPF-NT)
· License: [MIT](https://github.com/iceteagroup/WPF-NT/blob/main/LICENSE.TXT) (LICENSE.TXT in the package)

Created by Gianluca Pivato (Ice Tea Group), developed together with Claude (Anthropic's AI model). Copyright (c) Ice Tea Group LLC, MIT license.
