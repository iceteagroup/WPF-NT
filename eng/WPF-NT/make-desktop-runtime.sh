#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Makes the WPF NT runner for one RID: the WPF NT desktop runtime (WPF NT as the Microsoft.WindowsDesktop.App shared
# framework, with the Win32 compatibility layer) and the launcher wpf-nt, with which unmodified Windows-built .NET
# applications run on Linux and macOS (docs/RUNNER.md, docs/COMPATIBILITY.md, docs/PACKAGING.md).
# eng/WPF-NT/pack-runner.sh calls this for every RID and makes the .NET tool package.
#
#   make-desktop-runtime.sh [--rid <rid>] [--prebuilt <dir>] [--package-version <v>] [--version <v>] [--out <dir>]
#                           [--extra <dll or dir>]... [--sdl3 <dir>] [--no-archive]
#
#   --rid               linux-x64 (default on Linux x64), linux-arm64, osx-arm64, osx-x64
#   --prebuilt          a prebuilt folder of the RID's architecture (eng/WPF-NT/make-prebuilt.sh); built when missing
#   --package-version   the version of the runner, the WPF-NT package version it is released with (default 0.1.0-dev):
#                       "wpf-nt --version" prints it, and the archive is named after it
#   --version           the framework version (default 10.0.15, the dotnet/wpf release WPF NT is imported from). wpf-nt
#                       makes the framework answer as 6.0.99, 7.0.99, 8.0.99 and 9.0.99 too, for applications built for
#                       .NET 6 to 9
#   --extra             more assemblies for the framework (a .dll, or every .dll of a folder)
#   --sdl3              a folder with SDL3 per RID (<dir>/linux-x64/libSDL3.so.0, <dir>/linux-arm64/..., <dir>/osx/
#                       libSDL3.dylib, <dir>/LICENSE.txt: eng/WPF-NT/build-sdl3.sh, as for pack-sdk.sh). Without it the
#                       runtime gets the prebuilt's SDL3 when it is made for this machine's RID, else none: the SDL
#                       backend then loads the system's SDL3, and the native X11, Wayland and macOS backends need none.
#   --out               output folder (default artifacts/desktop-runtime)
#
# Output:
#   <out>/<rid>/                               the runner as it is installed: wpf-nt, lib/wpf-nt/ (the launcher),
#                                              shared/Microsoft.WindowsDesktop.App/<version>/, wpf-nt.json, install.sh,
#                                              README.md, licenses, share/ (desktop integration), and addons/winforms/:
#                                              the Windows Forms add-on, with winforms-nt from the WinForms-NT package
#                                              (nuget.org; see below)
#   <out>/wpf-nt-<package version>-<rid>.tar.gz           the same (unless --no-archive)
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
read -r -a buildArgs <<< "${WPFNT_BUILD_ARGS:-}"

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) rid=osx-arm64 ;; Darwin-x86_64) rid=osx-x64 ;; Linux-aarch64) rid=linux-arm64 ;; *) rid=linux-x64 ;;
esac
sdl3=""; machineRid="$rid"
prebuilt=""; version="10.0.15"; packageVersion="0.1.0-dev"; out="$root/artifacts/desktop-runtime"; extras=(); archive=1
while [ $# -gt 0 ]; do
  case "$1" in
    --rid) rid="$2"; shift 2 ;;
    --prebuilt) prebuilt="$2"; shift 2 ;;
    --version) version="$2"; shift 2 ;;
    --package-version) packageVersion="$2"; shift 2 ;;
    --extra) extras+=("$2"); shift 2 ;;
    --out) out="$2"; shift 2 ;;
    --sdl3) sdl3="$(cd "$2" && pwd)"; shift 2 ;;
    --no-archive) archive=0; shift ;;
    *) echo "make-desktop-runtime: unknown argument $1" >&2; exit 2 ;;
  esac
done
case "$rid" in linux-x64|osx-x64) platform=x64 ;; linux-arm64|osx-arm64) platform=arm64 ;; *) echo "make-desktop-runtime: unsupported RID $rid" >&2; exit 2 ;; esac
os="${rid%%-*}"

if [ -z "$prebuilt" ]; then
  prebuilt="$root/artifacts/prebuilt-$platform"
  [ -f "$prebuilt/lib/PresentationFramework.dll" ] || WPFNT_PLATFORM=$platform "$root/eng/WPF-NT/make-prebuilt.sh" "$prebuilt"
fi
[ -f "$prebuilt/lib/PresentationFramework.dll" ] || { echo "make-desktop-runtime: $prebuilt is not a prebuilt folder" >&2; exit 1; }

# The Win32 compatibility layer (managed, against the same WPF NT build) and its native library for the RID.
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Win32Compat" -c Release -p:Platform=$platform -p:WpfNtSkipWin32CompatNative=true -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
compat="$root/artifacts/bin/WpfNt.Win32Compat/$platform/Release/net10.0/WpfNt.Win32Compat.dll"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
"$root/eng/WPF-NT/win32compat/build-native.sh" "$work/native" "$rid" >/dev/null

# The .NET runtime the framework depends on: the one WPF NT is built for (net10.0), not the newest runtime of this
# machine. (A build machine that also has .NET 11 made a runtime that needed .NET 11 everywhere, and ran every
# application on it.) The framework rolls forward to a newer major version where .NET 10 is not installed.
netcoreMajor="10.0.0"

dest="$out/$rid"
fx="$dest/shared/Microsoft.WindowsDesktop.App/$version"
rm -rf "$dest"; mkdir -p "$fx"
cp "$prebuilt"/lib/*.dll "$fx/"
# SDM, which the applications of the framework need: the SystemDrawing-NT package's, as the prebuilt resolved it.
cp "$prebuilt"/sdm/*.dll "$fx/"
# The platform backends of the operating system (the Windows backend is not needed: Windows has Microsoft's WPF).
if [ "$os" = linux ]; then
  cp "$prebuilt/optional/WpfNt.Platform.X11.dll" "$fx/"
  # The native Wayland backend (Wayland sessions), when the prebuilt has it (prebuilts made before it existed do not).
  [ ! -f "$prebuilt/optional/WpfNt.Platform.Wayland.dll" ] || cp "$prebuilt/optional/WpfNt.Platform.Wayland.dll" "$fx/"
else
  cp "$prebuilt/optional/WpfNt.Platform.MacOS.dll" "$fx/"
fi
# SDL3 for the SDL backend: of the RID (macOS: the universal build), from --sdl3; else the prebuilt's, which is this
# machine's.
if [ -n "$sdl3" ]; then
  sdlDir="$sdl3/$rid"; [ "$os" != osx ] || sdlDir="$sdl3/osx"
  if ls "$sdlDir"/libSDL3* >/dev/null 2>&1; then
    cp "$sdlDir"/libSDL3* "$fx/"
    [ ! -f "$sdl3/LICENSE.txt" ] || cp "$sdl3/LICENSE.txt" "$dest/LICENSE-SDL3.txt"
  else
    echo "make-desktop-runtime: warning: no SDL3 for $rid in $sdl3: the SDL backend needs the system's SDL3" >&2
  fi
elif [ "$rid" = "$machineRid" ]; then
  if [ "$os" = linux ]; then cp "$prebuilt"/native/libSDL3.so* "$fx/" 2>/dev/null || true; else cp "$prebuilt"/native/libSDL3*.dylib "$fx/" 2>/dev/null || true; fi
fi
rm -f "$fx/WpfNt.Platform.Windows.dll"
# The remote backend (docs/REMOTE.md): wpf-nt serve shows applications in web browsers with it, compiled Windows builds
# as they run here (it is on the framework's assembly list) and WPF NT applications that do not ship it (a startup hook).
[ ! -f "$prebuilt/optional/WpfNt.Platform.Remote.dll" ] || cp "$prebuilt/optional/WpfNt.Platform.Remote.dll" "$fx/"
# WPF NT's WebView2 stand-in (docs/WEBVIEW.md): on the framework's assembly list, so the binder takes it before the
# application's (or embedded) copy of Microsoft's WebView2 SDK assemblies; its version is above every SDK version.
cp "$prebuilt"/optional/webview2/*.dll "$fx/" 2>/dev/null || echo "make-desktop-runtime: warning: $prebuilt has no optional/webview2 (WebView2 stand-in)" >&2
cp "$compat" "$fx/"
# WPF NT's Microsoft.Win32.Registry (an emulated registry; dotnet/runtime's throws outside Windows): its file version is
# above Microsoft.NETCore.App's, so the host takes it from this framework.
if [ -f "$prebuilt/optional/registry/Microsoft.Win32.Registry.dll" ]; then
  cp "$prebuilt/optional/registry/Microsoft.Win32.Registry.dll" "$fx/"
else
  echo "make-desktop-runtime: warning: $prebuilt has no optional/registry (the emulated registry)" >&2
fi
cp "$work/native/$rid"/libwpfnt_win32compat.* "$fx/"
for extra in ${extras[@]+"${extras[@]}"}; do
  if [ -d "$extra" ]; then cp "$extra"/*.dll "$fx/"; else cp "$extra" "$fx/"; fi
done

"$dotnet" build "$root/eng/WPF-NT/tools/DesktopRuntime" -c Release -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"} >/dev/null
desktopRuntime="$root/artifacts/bin/DesktopRuntime/Release/net10.0/DesktopRuntime.dll"
"$dotnet" "$desktopRuntime" "$fx" "$rid" "$version" "$netcoreMajor"

# The Windows Forms add-on (docs/RUNNER.md, "Windows Forms add-on"; docs/COMPATIBILITY.md, "Windows Forms"): winforms-nt
# (System.Windows.Forms) and System.Drawing.Managed exactly as the official WinForms-NT package on nuget.org has them
# (the newest, WinFormsNtVersion in eng/WPF-NT/WpfNt.props, as the bridge's restore resolved it, and the SystemDrawing-NT
# version that package depends on), the bridge
# that shows winforms-nt's forms as WPF NT windows (WindowsFormsIntegration, compiled against that package), and the
# facades: Microsoft's System.Drawing.Common, System.Windows.Forms.Primitives, ... forwarding to winforms-nt and SDM. It
# is a folder of its own, addons/winforms, that wpf-nt adds to the framework when it starts an application: its
# System.Drawing.Common replaces Microsoft's of the framework (whose GDI+ types do not work outside Windows; Windows
# Forms applications must get SDM's types under that name to call winforms-nt). winforms-nt is never built here: the
# two assemblies come from the packages NuGet restored for the bridge.
addon="$dest/addons/winforms"
mkdir -p "$addon"
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WindowsFormsIntegration" -c Release -p:Platform=$platform -p:WpfNtPrebuilt="$prebuilt" \
  -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
cp "$root/artifacts/bin/WindowsFormsIntegration/$platform/Release/net10.0/WindowsFormsIntegration.dll" "$addon/"
# The version the restore resolved (WinFormsNtVersion floats: *-*), from the bridge's assets file.
winformsNtVersion="$(grep -o '"IceTeaGroup.WinForms-NT/[^"]*"' "$root/artifacts/obj/WindowsFormsIntegration/project.assets.json" | head -1 | sed 's:"IceTeaGroup.WinForms-NT/\(.*\)":\1:')"
[ -n "$winformsNtVersion" ] || { echo "make-desktop-runtime: the restore of WindowsFormsIntegration resolved no WinForms-NT package" >&2; exit 1; }
nugetPackages="${NUGET_PACKAGES:-}"
[ -n "$nugetPackages" ] || nugetPackages="$("$dotnet" nuget locals global-packages --list | sed -n 's/^global-packages: *//p')"
nugetPackages="${nugetPackages%/}"
wfpkg="$nugetPackages/iceteagroup.winforms-nt/$(echo "$winformsNtVersion" | tr '[:upper:]' '[:lower:]')"
[ -f "$wfpkg/lib/net10.0/System.Windows.Forms.dll" ] || { echo "make-desktop-runtime: the WinForms-NT package $winformsNtVersion is not in $nugetPackages (the restore of WindowsFormsIntegration should have put it there)" >&2; exit 1; }
# The SystemDrawing-NT version the same restore resolved (it floats, *-*: at least the one WinForms-NT depends on).
sdmVersion="$(grep -o '"IceTeaGroup.SystemDrawing-NT/[^"]*"' "$root/artifacts/obj/WindowsFormsIntegration/project.assets.json" | head -1 | sed 's:"IceTeaGroup.SystemDrawing-NT/\(.*\)":\1:')"
sdmpkg="$nugetPackages/iceteagroup.systemdrawing-nt/$(echo "$sdmVersion" | tr '[:upper:]' '[:lower:]')"
[ -f "$sdmpkg/lib/net10.0/System.Drawing.Managed.dll" ] || { echo "make-desktop-runtime: the SystemDrawing-NT package $sdmVersion is not in $nugetPackages" >&2; exit 1; }
cp "$wfpkg/lib/net10.0/System.Windows.Forms.dll" "$sdmpkg/lib/net10.0/System.Drawing.Managed.dll" "$addon/"
# WPF NT's Microsoft.Web.WebView2.WinForms (docs/WEBVIEW.md), compiled against the same package: carried with it.
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.WebView2/WinForms" -c Release -p:Platform=$platform -p:WpfNtPrebuilt="$prebuilt" \
  -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
cp "$root/artifacts/bin/Microsoft.Web.WebView2.WinForms/$platform/Release/net10.0/Microsoft.Web.WebView2.WinForms.dll" "$addon/"
"$dotnet" build "$root/eng/WPF-NT/tools/WinFormsFacades" -c Release -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"} >/dev/null
"$dotnet" "$root/artifacts/bin/WinFormsFacades/Release/net10.0/WinFormsFacades.dll" --target "$addon/System.Windows.Forms.dll" \
  --target "$addon/System.Drawing.Managed.dll" --out "$addon" --report "$addon/winforms-facades.md"
wfdesc="WinForms-NT $winformsNtVersion, SystemDrawing-NT $sdmVersion"
echo "$wfdesc (nuget.org)" > "$addon/winforms-nt.version"
"$dotnet" "$desktopRuntime" --addon "$addon" winforms "$packageVersion" "$platform" "$wfdesc" \
  "Windows Forms for the WPF NT desktop runtime: winforms-nt (the WinForms-NT package) as System.Windows.Forms, System.Drawing.Managed, WindowsFormsIntegration and facades of Microsoft's Windows Forms and System.Drawing assemblies"

# The launcher: the script wpf-nt finds a .NET runtime and starts lib/wpf-nt/wpf-nt.dll (WpfNt.Runner), which finds the
# runtime two folders above itself.
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Runner" -c Release -p:WpfNtRunnerVersion="$packageVersion" -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"} >/dev/null
runner="$root/artifacts/bin/WpfNt.Runner/Release/net10.0"
mkdir -p "$dest/lib/wpf-nt" "$dest/addons" "$dest/share"
cp "$runner/wpf-nt.dll" "$runner/wpf-nt.runtimeconfig.json" "$runner/wpf-nt.deps.json" "$dest/lib/wpf-nt/"
cp "$root/eng/WPF-NT/runner/wpf-nt-open" "$dest/lib/wpf-nt/"
cp "$root/eng/WPF-NT/runner/wpf-nt" "$root/eng/WPF-NT/runner/install.sh" "$dest/"
chmod +x "$dest/wpf-nt" "$dest/install.sh" "$dest/lib/wpf-nt/wpf-nt-open"
cp "$root/eng/WPF-NT/runner/wpf-nt.desktop" "$dest/share/"
cp "$root/eng/WPF-NT/runner/addons-README.txt" "$dest/addons/README.txt"
commit="$(git -C "$root" rev-parse --short HEAD 2>/dev/null || echo unknown)"
sed -e "s/@VERSION@/$packageVersion/g" -e "s/@RID@/$rid/g" -e "s/@COMMIT@/$commit/g" -e "s/@FRAMEWORK@/$version/g" \
  "$root/eng/WPF-NT/runner/README.md" > "$dest/README.md"
cat > "$dest/wpf-nt.json" <<EOF
{
  "name": "wpf-nt",
  "version": "$packageVersion",
  "rid": "$rid",
  "framework": "Microsoft.WindowsDesktop.App",
  "frameworkVersion": "$version",
  "commit": "$commit",
  "base": "dotnet/wpf v10.0.15"
}
EOF
cp "$root/LICENSE.TXT" "$root/THIRD-PARTY-NOTICES.TXT" "$dest/"

echo "WPF NT runner $packageVersion ($rid, Microsoft.WindowsDesktop.App $version on Microsoft.NETCore.App $netcoreMajor+, Windows Forms add-on: $wfdesc) -> $dest"
if [ "$archive" = 1 ]; then
  # One top-level folder, wpf-nt-<version>-<rid>/, with the Windows Forms add-on.
  name="wpf-nt-$packageVersion-$rid"
  mkdir -p "$work/archive/$name"
  (cd "$dest" && tar -cf - .) | tar -xf - -C "$work/archive/$name"
  tar -C "$work/archive" -czf "$out/$name.tar.gz" "$name"
  echo "archive -> $out/$name.tar.gz ($(du -h "$out/$name.tar.gz" | cut -f1))"
fi
