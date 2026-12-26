#!/usr/bin/env bash
# Builds WPF NT and copies the assemblies an application needs into a "prebuilt" folder (default
# artifacts/prebuilt). Projects importing WpfNtApp.targets use it with -p:WpfNtPrebuilt=<folder> or WPFNT_PREBUILT.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:-$root/artifacts/prebuilt}"
dotnet="${DOTNET:-dotnet}"
# The build platform: x64 (default) or arm64 (for example on Apple silicon).
platform="${WPFNT_PLATFORM:-x64}"
# Extra arguments for every build (for example "-m:2 -p:UseSharedCompilation=false" on a busy machine).
read -r -a buildArgs <<< "${WPFNT_BUILD_ARGS:-}"
# This builds the prebuilt from source: a WPFNT_PREBUILT in the environment would make the projects use one instead.
unset WPFNT_PREBUILT
# The markup compiler is built on demand by EnsurePbtPath (Pbt.targets), which does not restore it: on a fresh clone
# its assets file must exist first.
"$dotnet" restore "$root/src/Microsoft.DotNet.Wpf/src/PresentationBuildTasks" -v:q -nologo
"$dotnet" build "$root/tests/WPF-NT/Apps/HelloWindow" -c Release -p:Platform=$platform -p:WpfNtWindowsBackend=false -p:WpfNtX11Backend=false -p:WpfNtWaylandBackend=false -p:WpfNtMacOSBackend=false -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
app="$root/artifacts/bin/HelloWindow/$platform/Release/net10.0"
rm -rf "$out"; mkdir -p "$out/lib" "$out/native" "$out/pbt" "$out/optional" "$out/sdm"
for f in "$app"/*.dll; do
  # The emulated registry (WpfNtRegistry) is next to HelloWindow off Windows: it goes to optional/registry (below),
  # not lib/, which Windows applications (and the desktop runtime on Windows) get too.
  # SDM (System.Drawing.Managed) is the SystemDrawing-NT package's, which applications and the WPF-NT package reference
  # from nuget.org: it goes to sdm/ (the desktop runtime, which carries its dependencies, takes it from there), not lib/.
  case "$(basename "$f")" in
    HelloWindow.dll|Microsoft.Win32.Registry.dll) ;;
    System.Drawing.Managed.dll) cp "$f" "$out/sdm/" ;;
    *) cp "$f" "$out/lib/" ;;
  esac
done
# The SystemDrawing-NT version the build resolved (*-*: the newest on nuget.org): the WPF-NT package depends on it, as its
# lowest version (pack-sdk.sh), like the WinForms-NT package.
sed -n 's:.*"IceTeaGroup\.SystemDrawing-NT/\([^"]*\)".*:\1:p' "$root/artifacts/obj/HelloWindow/project.assets.json" | head -1 > "$out/sdm/version"
[ -s "$out/sdm/version" ] || { echo "make-prebuilt: no IceTeaGroup.SystemDrawing-NT in HelloWindow's assets" >&2; exit 1; }
# A package whose Windows build is a runtime asset (System.Windows.Extensions: the top-level copy throws
# PlatformNotSupportedException for every type) gives lib/ its Windows build, whatever OS makes the prebuilt: lib/ is
# referenced whole on every OS, and the Windows build checks the OS where it must. Built on Windows, the top-level copy
# was the throwing one and documents did not open in the designer (WPF-NT-Designer audit WPF-002).
if [ -d "$app/runtimes/win/lib/net10.0" ]; then
  for f in "$app"/runtimes/win/lib/net10.0/*.dll; do
    [ -f "$out/lib/$(basename "$f")" ] && cp "$f" "$out/lib/"
  done
fi
cp "$app"/libSDL3* "$out/native/" 2>/dev/null || true
# The translations of the built-in texts (<culture>/<assembly>.resources.dll) of the assemblies in lib/. Builds that
# reference lib/ copy them along. SDM's come with the SystemDrawing-NT package.
translations() {
  local f name
  for f in "$1"/*/*.resources.dll; do
    [ -f "$f" ] || continue
    name="$(basename "$f" .resources.dll)"
    [ -f "$out/lib/$name.dll" ] || continue
    mkdir -p "$out/lib/$(basename "$(dirname "$f")")"
    cp "$f" "$out/lib/$(basename "$(dirname "$f")")/"
  done
}
translations "$app"
[ -f "$out/lib/de/PresentationFramework.resources.dll" ] || { echo "make-prebuilt: the translations of PresentationFramework are missing from $app" >&2; exit 1; }
# The theme assemblies ThemeMode loads by pack URI (eng/WPF-NT/WpfNtApp.targets references them): Fluent, Android,
# Bootstrap, Breeze, Neumorphic, and iOS when its project is in the tree.
themes="PresentationFramework.Fluent PresentationFramework.Android PresentationFramework.Bootstrap PresentationFramework.Breeze PresentationFramework.Neumorphic"
[ -f "$root/src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.iOS/PresentationFramework.iOS.csproj" ] && themes="$themes PresentationFramework.iOS"
for theme in $themes; do
  [ -f "$out/lib/$theme.dll" ] || { echo "make-prebuilt: $theme.dll is missing from $out/lib" >&2; exit 1; }
done
# Assemblies of Microsoft's WindowsDesktop framework that applications do not reference by default but that
# applications compiled for Windows load (compiled XAML loads every assembly of the WPF XAML namespace, Ribbon
# included), themes by name, UI Automation's client: built in one build (eng/WPF-NT/WpfNt.PrebuiltExtras.proj) and
# shipped in lib/ (and so in the WPF-NT package).
"$dotnet" build "$root/eng/WPF-NT/WpfNt.PrebuiltExtras.proj" -c Release -p:Platform=$platform -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
for name in System.Windows.Controls.Ribbon UIAutomationClient PresentationFramework.Aero PresentationFramework.AeroLite \
            PresentationFramework.Classic PresentationFramework.Luna PresentationFramework.Royale \
            PresentationFramework-SystemCore PresentationFramework-SystemData PresentationFramework-SystemDrawing \
            PresentationFramework-SystemXml PresentationFramework-SystemXmlLinq System.Windows.Presentation; do
  cp "$root/artifacts/bin/$name/$platform/Release/net10.0/$name.dll" "$out/lib/"
  translations "$root/artifacts/bin/$name/$platform/Release/net10.0"
done
# Assemblies outside lib/ (which prebuilt-mode projects reference whole): the native Windows, X11, Wayland and macOS
# backends and the remote backend, which desktop applications reference unless WpfNtWindowsBackend=false /
# WpfNtX11Backend=false / WpfNtWaylandBackend=false / WpfNtMacOSBackend=false / WpfNtRemoteBackend=false (the WPF-NT
# package carries the native ones, eng/WPF-NT/pack-sdk.sh).
for backend in Windows X11 Wayland MacOS Remote; do
  "$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.$backend" -c Release -p:Platform=$platform -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
  cp "$root/artifacts/bin/WpfNt.Platform.$backend/$platform/Release/net10.0/WpfNt.Platform.$backend.dll" "$out/optional/"
done
# WPF NT's WebView2 stand-in (docs/WEBVIEW.md): Microsoft.Web.WebView2.Core and .Wpf, which no project references by
# default; the Microsoft.WindowsDesktop.App framework of the compatibility layer includes them (Linux, macOS).
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.WebView2/Wpf" -c Release -p:Platform=$platform -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
mkdir -p "$out/optional/webview2"
cp "$root/artifacts/bin/Microsoft.Web.WebView2.Core/$platform/Release/net10.0/Microsoft.Web.WebView2.Core.dll" \
   "$root/artifacts/bin/Microsoft.Web.WebView2.Wpf/$platform/Release/net10.0/Microsoft.Web.WebView2.Wpf.dll" "$out/optional/webview2/"
# WPF NT's Microsoft.Win32.SystemEvents (src/Microsoft.DotNet.Wpf/src/WpfNt.SystemEvents) replaces dotnet/runtime's, whose
# members throw outside Windows: applications written for Windows subscribe to its events from WPF code.
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.SystemEvents" -c Release -p:Platform=$platform -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
cp "$root/artifacts/bin/WpfNt.SystemEvents/$platform/Release/net10.0/Microsoft.Win32.SystemEvents.dll" "$out/lib/"
# WPF NT's Microsoft.Win32.Registry for Linux and macOS (src/Microsoft.DotNet.Wpf/src/WpfNt.Registry): an emulated
# registry instead of dotnet/runtime's assembly, which throws outside Windows. Not in lib/: on Windows the real registry
# is used; the WPF-NT package and the desktop runtime carry it for Linux and macOS, and applications built against
# this folder reference it (WpfNtRegistry in eng/WPF-NT/WpfNtApp.targets).
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Registry" -c Release -p:Platform=$platform -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
mkdir -p "$out/optional/registry"
cp "$root/artifacts/bin/WpfNt.Registry/$platform/Release/net10.0/Microsoft.Win32.Registry.dll" "$out/optional/registry/"
# The Win32 compatibility layer (docs/COMPATIBILITY.md), which the desktop runtime and the WPF-NT package carry (its
# native library is built per RID by eng/WPF-NT/win32compat/build-native.sh when they are made).
"$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Win32Compat" -c Release -p:Platform=$platform -p:WpfNtSkipWin32CompatNative=true -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
mkdir -p "$out/optional/compat"
cp "$root/artifacts/bin/WpfNt.Win32Compat/$platform/Release/net10.0/WpfNt.Win32Compat.dll" "$out/optional/compat/"
# The markup compiler for MSBuild on .NET Framework (Visual Studio), which the WPF-NT package carries as tools/net472
# (Microsoft.WinFX.targets picks it there when MSBuildRuntimeType is not Core). Built without -restore: a restore with
# TargetFramework=net472 writes an assets file (obj/project.assets.json, shared by both target frameworks) for net472
# only, and the net10.0 build that follows (EnsurePbtPath, which does not restore) then stops with NETSDK1005. The
# restore at the top of this script covers both target frameworks.
"$dotnet" msbuild "$root/src/Microsoft.DotNet.Wpf/src/PresentationBuildTasks/PresentationBuildTasks.csproj" "-t:Build;Publish" \
  -p:Configuration=Release -p:TargetFramework=net472 -p:Platform=AnyCPU -p:CopyTransitiveReferences=true -p:PublishDir="$out/pbt-net472/" \
  -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
rm -f "$out/pbt-net472/PresentationBuildTasks.pdb"
# The markup compiler is published to artifacts/tmp only when it is missing there (Pbt.targets): refresh it.
rm -rf "$root/artifacts/tmp/Release/PresentationBuildTasks"
"$dotnet" build "$root/tests/WPF-NT/Spikes/MarkupCompile" -c Release -p:Platform=$platform -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
cp -r "$root/artifacts/tmp/Release/PresentationBuildTasks/net10.0/." "$out/pbt/"
echo "WPF NT prebuilt -> $out"
