[![WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install.](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/banner/banner-dark.svg)](https://wpf-nt.org)

[Live demo](https://wpf-nt.org) · [Gallery](https://wpf-nt.org/gallery) · [Docs](https://wpf-nt.org/docs/) · [Designer](https://wpf-nt.org/gallery#designer)

# IceTeaGroup.WPF-NT.Runner

**Run WPF applications built for Windows on Linux and macOS, from their original files.** wpf-nt starts a
framework-dependent .NET application (.NET 6 to 10) on [WPF-NT](https://www.nuget.org/packages/IceTeaGroup.WPF-NT), WPF rebuilt
for every platform, with a compatibility layer for the Windows API calls such applications make. Nothing is recompiled
or changed: the application's own .dll files run as they are.

![ILSpy's official Windows release on Linux with wpf-nt](../../../docs/images/compat/ilspy-release-dark.png)

ILSpy's official Windows release, unmodified, on Linux. LINQPad 9 runs the same way.

## Quick start

```sh
dotnet tool install -g IceTeaGroup.WPF-NT.Runner --version @VERSION@
wpf-nt run ~/apps/MyApp/MyApp.dll         # or MyApp.exe, or the folder
wpf-nt check ~/apps/MyApp             # what the application needs, without running it
wpf-nt --info                         # this machine and the installation
```

- **Platforms:** Linux (x64, arm64) and macOS (Apple silicon, Intel). On Windows, applications built for Windows
  already run on Microsoft's .NET Desktop Runtime.
- **Requirements:** a .NET SDK to install the tool (one package for every platform), the .NET runtime to run it.
- **What runs:** framework-dependent .NET 6 to 10 applications using WPF. It is not Wine: .NET Framework applications,
  self-contained or single-file applications and native Windows programs do not run, and wpf-nt check tells you
  before you try. Windows Forms applications need the Windows Forms add-on.

Website: [wpf-nt.org](https://wpf-nt.org) · Documentation:
[RUNNER.md](https://github.com/iceteagroup/WPF-NT/blob/main/docs/RUNNER.md)
· License: [MIT](https://github.com/iceteagroup/WPF-NT/blob/main/LICENSE.TXT)

Created by Gianluca Pivato (Ice Tea Group), developed together with Claude (Anthropic's AI model). Copyright (c) Ice Tea Group LLC, MIT license.
