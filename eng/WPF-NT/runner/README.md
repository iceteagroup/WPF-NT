# wpf-nt @VERSION@ (@RID@)

wpf-nt runs .NET applications built for Windows (WPF, and Windows Forms with an add-on) on Linux and macOS, from
their original files: no recompilation, no changes. It is part of [WPF NT](https://github.com/iceteagroup/WPF-NT), WPF
rebuilt from dotnet/wpf's MIT sources for Linux, macOS, Windows, iOS, Android and the browser.

It is not Wine: it runs the managed code of a .NET application on WPF NT, with a compatibility layer for the Windows
API calls such applications make. It does not run .NET Framework applications, self-contained or single-file
applications, or native Windows programs and DLLs.

The full documentation is [docs/RUNNER.md](https://github.com/iceteagroup/WPF-NT/blob/main/docs/RUNNER.md).

## Requirements

- The .NET runtime (the plain ".NET Runtime"; applications built for .NET 6 and later run on it):
  sudo apt install dotnet-runtime-10.0, sudo dnf install dotnet-runtime-10.0, brew install dotnet, or
  curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime dotnet.
- Linux: an X11 or Wayland session, and fonts. macOS: 14 or later, what .NET supports (wpf-nt is checked
  on Apple silicon with small test programs, not yet with real applications or on Intel Macs).
- Only for applications that show web content (WebView2): WebKitGTK 4.1 on Linux (libwebkit2gtk-4.1-0).

## Install

```sh
./install.sh              # copies this folder to ~/.local/share/wpf-nt and links ~/.local/bin/wpf-nt
wpf-nt --info             # the installation and this machine: .NET runtime, display, add-ons
```

Or run it where it is: ./wpf-nt path/to/App.dll. The folder can be moved; it holds no absolute paths.
./install.sh --uninstall removes the installation; ./install.sh --desktop adds "Open with WPF NT" for .exe and
.dll files on Linux desktops.

## Use

```sh
wpf-nt run ~/apps/MyWpfApp/MyWpfApp.dll      # or MyWpfApp.exe, or the folder
wpf-nt check ~/apps/MyWpfApp             # what the application needs, without running it
wpf-nt --help
```

## Contents

| | |
|---|---|
| wpf-nt | the command (a script that finds .NET and starts lib/wpf-nt/wpf-nt.dll) |
| shared/Microsoft.WindowsDesktop.App/@FRAMEWORK@/ | the WPF NT desktop runtime: WPF NT, the platform backends of this operating system, the Win32 compatibility layer, the emulated registry, the WebView2 stand-in |
| addons/ | add-ons (empty: Windows Forms is a separate add-on, see the documentation) |
| install.sh, share/ | the installer and the desktop entry |
| wpf-nt.json | version @VERSION@, RID @RID@, WPF NT commit @COMMIT@ |
| LICENSE.TXT, THIRD-PARTY-NOTICES.TXT | MIT, and the notices of dotnet/wpf; LICENSE-SDL3.txt (zlib license) when the archive carries SDL3 |

Created by Gianluca Pivato (Ice Tea Group), developed together with Claude (Anthropic's AI model). Copyright (c) Ice Tea Group LLC, MIT license.
