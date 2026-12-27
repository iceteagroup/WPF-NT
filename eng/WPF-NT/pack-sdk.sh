#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Packs IceTeaGroup.WPF-NT, the single NuGet package of WPF NT (docs/PACKAGING.md), from prebuilt folders
# (eng/WPF-NT/make-prebuilt.sh). Applications and libraries use it as their MSBuild project SDK
# (<Project Sdk="IceTeaGroup.WPF-NT/<version>">); class libraries may also reference it as a package (<PackageReference>).
#
#   pack-sdk.sh --x64 <prebuilt> [--arm64 <prebuilt>] [--sdl3 <dir>] [--android | --android-dll <dll>]
#               [--ios-dll <dll> | --ios-ref] [--no-browser] [--version <v>] [--out <dir>]
#               [--stage <dir> [--stage-only]]
#   pack-sdk.sh --from-stage <dir> [--ios-dll <dll>] [--version <v>] [--out <dir>]
#
# Package layout:
#   Sdk/                          Sdk.props, Sdk.targets, WpfNt.*.targets, WpfNt.Version.props (the version)
#   buildTransitive/              IceTeaGroup.WPF-NT.props/.targets: the package as a PackageReference (applications, libraries)
#   targets/Microsoft.WinFX.targets, tools/net10.0/, tools/net472/   the markup compiler (PresentationBuildTasks; net472
#                                 for Visual Studio's MSBuild)
#   lib/net10.0/                  the WPF NT assemblies, x64 build (themes, WpfNt.Modern, WpfNt.Accessibility, and the
#                                 assemblies Microsoft's WindowsDesktop framework would provide); compile references
#   lib/net10.0/<culture>/        the translations of their built-in texts (13 languages), for every architecture
#   arm64/                        the same assemblies, arm64 build (WPF NT assemblies are platform-specific images)
#   backends/sdl/{x64,arm64}/     the SDL3 desktop backend
#   backends/windows/{x64,arm64}/ the native Windows backend (desktop applications; WpfNtWindowsBackend=false leaves it out), when the prebuilt has it
#   backends/wayland/{x64,arm64}/ the native Wayland backend (desktop applications; WpfNtWaylandBackend=false leaves it out), when the prebuilt has it
#   backends/android/, backends/ios/   the mobile backends
#   backends/browser/             the browser backend for RuntimeIdentifier browser-wasm (docs/WASM.md):
#                                 WpfNt.Platform.Browser.dll, wwwroot/wpf-nt.js, native/, build/, template/, fonts/
#   native/<rid>/                 SDL3 for linux-x64, linux-arm64, osx (universal), win-x64, win-arm64 (--sdl3)
#   compat/{x64,arm64}/, compat/native/<rid>/   the Win32 compatibility layer (WpfNt.Win32Compat) and its native
#                                 library for linux-x64, linux-arm64, osx-arm64, osx-x64 (docs/COMPATIBILITY.md)
#   webview2/{x64,arm64}/         WPF NT's WebView2 stand-in (docs/WEBVIEW.md)
#   registry/{x64,arm64}/         WPF NT's Microsoft.Win32.Registry (an emulated registry) for Linux and macOS
#   winforms/{x64,arm64}/         WindowsFormsIntegration (WindowsFormsHost, ElementHost) for UseWindowsForms, compiled
#                                 against the WinForms-NT package. winforms-nt itself is never in this package: projects
#                                 with UseWindowsForms get the WinForms-NT package from nuget.org (an implicit
#                                 PackageReference at WpfNtWinFormsNtVersion, the WinFormsNtVersion of eng/WPF-NT/WpfNt.props)
#
# --sdl3 names a folder with one subfolder per RID holding SDL3 (linux-x64/libSDL3.so.0, osx/libSDL3.dylib,
# win-x64/SDL3.dll, ...) and LICENSE.txt (SDL's license). --android builds the Android backend (android workload);
# --android-dll takes a built one. The iOS backend: --ios-dll takes one built with the iOS workload on macOS; --ios-ref
# compiles it on any OS against the Microsoft.iOS reference assembly (eng/WPF-NT/ios-compile-check.sh); without
# either the package has no iOS backend (pack-sdk.sh prints which one it has).
#
# --stage <dir> writes the package's files there; --stage-only stops before packing (CI packs the staged files in a
# later job, adding the iOS backend of the macOS job: --from-stage <dir> --ios-dll <dll>). Default version: 0.1.0-dev
# (the version of the global.json of samples/HelloSdk); default output: artifacts/packages.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
id="IceTeaGroup.WPF-NT"
x64="" arm64="" sdl3="" android=false androidDll="" iosDll="" iosRef=false browser=true version="0.1.0-dev"
out="$root/artifacts/packages" stage="" stageOnly=false fromStage=""
read -r -a buildArgs <<< "${WPFNT_BUILD_ARGS:-}"
abspath() { (cd "$(dirname "$1")" && echo "$(pwd)/$(basename "$1")"); }
while [ $# -gt 0 ]; do
  case "$1" in
    --x64) x64="$(cd "$2" && pwd)"; shift 2 ;;
    --arm64) arm64="$(cd "$2" && pwd)"; shift 2 ;;
    --sdl3) sdl3="$(cd "$2" && pwd)"; shift 2 ;;
    --android) android=true; shift ;;
    --android-dll) androidDll="$(abspath "$2")"; shift 2 ;;
    --ios-dll) iosDll="$(abspath "$2")"; shift 2 ;;
    --ios-ref) iosRef=true; shift ;;
    --no-browser) browser=false; shift ;;
    --version) version="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    --stage) stage="$2"; shift 2 ;;
    --stage-only) stageOnly=true; shift ;;
    --from-stage) fromStage="$(cd "$2" && pwd)"; shift 2 ;;
    *) echo "pack-sdk: unknown argument $1" >&2; exit 2 ;;
  esac
done
if [ -z "$x64" ] && [ -z "$fromStage" ]; then
  echo "usage: pack-sdk.sh --x64 <prebuilt> [--arm64 <prebuilt>] [--sdl3 <dir>] [--android | --android-dll <dll>] [--ios-dll <dll> | --ios-ref] [--version <v>] [--out <dir>] [--stage <dir> [--stage-only]]" >&2
  echo "       pack-sdk.sh --from-stage <dir> [--ios-dll <dll>] [--version <v>] [--out <dir>]" >&2
  exit 2
fi
out="$(mkdir -p "$out" && cd "$out" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

if [ -n "$fromStage" ]; then
  stage="$fromStage"
else
  [ -n "$stage" ] || stage="$work/stage"
  rm -rf "$stage"; mkdir -p "$stage"; stage="$(cd "$stage" && pwd)"

  for dir in "$x64" ${arm64:+"$arm64"}; do
    for f in lib/PresentationFramework.dll lib/WpfNt.Platform.dll lib/WpfNt.Platform.Sdl.dll lib/WpfNt.Modern.dll lib/WpfNt.Accessibility.dll pbt/PresentationBuildTasks.dll; do
      test -f "$dir/$f" || { echo "pack-sdk: $dir has no $f" >&2; exit 1; }
    done
  done
  if [ -n "$arm64" ]; then
    diff <(cd "$x64/lib" && ls *.dll) <(cd "$arm64/lib" && ls *.dll) >/dev/null \
      || { echo "pack-sdk: the x64 and arm64 prebuilt folders hold different assemblies" >&2; exit 1; }
  else
    echo "pack-sdk: warning: no --arm64 prebuilt: arm64 applications get no WPF NT assemblies" >&2
  fi

  mkdir -p "$stage/Sdk" "$stage/buildTransitive" "$stage/targets" "$stage/tools/net10.0" "$stage/lib/net10.0" "$stage/.pack"
  cp "$here"/sdk/WPF-NT/Sdk/*.props "$here"/sdk/WPF-NT/Sdk/*.targets "$here"/sdk/WPF-NT/Sdk/*.plist "$here/WpfNt.Trimming.targets" "$stage/Sdk/"
  cp "$here/sdk/WPF-NT/buildTransitive/IceTeaGroup.WPF-NT.props" "$here/sdk/WPF-NT/buildTransitive/IceTeaGroup.WPF-NT.targets" "$stage/buildTransitive/"
  cp "$root/src/Microsoft.DotNet.Wpf/src/PresentationBuildTasks/Microsoft.WinFX.targets" "$stage/targets/"
  cp -r "$x64/pbt/." "$stage/tools/net10.0/"
  # The markup compiler for MSBuild on .NET Framework (Visual Studio builds), from the prebuilt (make-prebuilt.sh).
  if [ -f "$x64/pbt-net472/PresentationBuildTasks.dll" ]; then
    mkdir -p "$stage/tools/net472"; cp -r "$x64/pbt-net472/." "$stage/tools/net472/"
  else
    echo "pack-sdk: warning: $x64 has no pbt-net472/ (the markup compiler for Visual Studio): Visual Studio builds stop with WPFNT1003" >&2
  fi

  # WPF's side of the Windows Forms interop (UseWindowsForms; docs/INTEROP.md): WindowsFormsIntegration, and WPF NT's
  # Microsoft.Web.WebView2.WinForms for the WebView2 stand-in, compiled against the WinForms-NT package from nuget.org
  # (WinFormsNtVersion, eng/WPF-NT/WpfNt.props). winforms-nt's own assemblies are never copied into this package.
  winforms_arch() {
    local name="$1" dir="$2" wf="$stage/winforms/$1"
    mkdir -p "$wf" "$stage/webview2/$name"
    "$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WindowsFormsIntegration" -c Release -p:Platform="$name" -p:WpfNtPrebuilt="$dir" \
      -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
    cp "$root/artifacts/bin/WindowsFormsIntegration/$name/Release/net10.0/WindowsFormsIntegration.dll" "$wf/"
    "$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.WebView2/WinForms" -c Release -p:Platform="$name" -p:WpfNtPrebuilt="$dir" \
      -v:q -nologo ${buildArgs[@]+"${buildArgs[@]}"}
    cp "$root/artifacts/bin/Microsoft.Web.WebView2.WinForms/$name/Release/net10.0/Microsoft.Web.WebView2.WinForms.dll" "$stage/webview2/$name/"
  }

  # The assemblies (all of lib/ but the SDL backend) and the desktop backends, per architecture.
  arch() {
    local name="$1" dir="$2" libDir="$3"
    mkdir -p "$libDir" "$stage/backends/sdl/$name"
    for f in "$dir"/lib/*.dll; do
      case "$(basename "$f")" in WpfNt.Platform.Sdl.dll) ;; *) cp "$f" "$libDir/" ;; esac
    done
    cp "$dir/lib/WpfNt.Platform.Sdl.dll" "$stage/backends/sdl/$name/"
    if [ -f "$dir/optional/WpfNt.Platform.Windows.dll" ]; then
      mkdir -p "$stage/backends/windows/$name"
      cp "$dir/optional/WpfNt.Platform.Windows.dll" "$stage/backends/windows/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/WpfNt.Platform.Windows.dll (the native Windows backend)" >&2
    fi
    if [ -f "$dir/optional/WpfNt.Platform.X11.dll" ]; then
      mkdir -p "$stage/backends/x11/$name"
      cp "$dir/optional/WpfNt.Platform.X11.dll" "$stage/backends/x11/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/WpfNt.Platform.X11.dll (the native X11 backend)" >&2
    fi
    if [ -f "$dir/optional/WpfNt.Platform.Wayland.dll" ]; then
      mkdir -p "$stage/backends/wayland/$name"
      cp "$dir/optional/WpfNt.Platform.Wayland.dll" "$stage/backends/wayland/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/WpfNt.Platform.Wayland.dll (the native Wayland backend)" >&2
    fi
    if [ -f "$dir/optional/WpfNt.Platform.MacOS.dll" ]; then
      mkdir -p "$stage/backends/macos/$name"
      cp "$dir/optional/WpfNt.Platform.MacOS.dll" "$stage/backends/macos/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/WpfNt.Platform.MacOS.dll (the native macOS backend)" >&2
    fi
    # The Win32 compatibility layer (its native libraries follow, per RID) and the WebView2 stand-in.
    if [ -f "$dir/optional/compat/WpfNt.Win32Compat.dll" ]; then
      mkdir -p "$stage/compat/$name"; cp "$dir/optional/compat/WpfNt.Win32Compat.dll" "$stage/compat/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/compat/WpfNt.Win32Compat.dll (the Win32 compatibility layer)" >&2
    fi
    if [ -f "$dir/optional/registry/Microsoft.Win32.Registry.dll" ]; then
      mkdir -p "$stage/registry/$name"; cp "$dir/optional/registry/Microsoft.Win32.Registry.dll" "$stage/registry/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/registry (the emulated registry for Linux and macOS)" >&2
    fi
    if [ -f "$dir/optional/webview2/Microsoft.Web.WebView2.Core.dll" ]; then
      mkdir -p "$stage/webview2/$name"; cp "$dir"/optional/webview2/*.dll "$stage/webview2/$name/"
    else
      echo "pack-sdk: warning: $dir has no optional/webview2 (the WebView2 stand-in)" >&2
    fi
    winforms_arch "$name" "$dir"
  }
  arch x64 "$x64" "$stage/lib/net10.0"
  [ -z "$arm64" ] || arch arm64 "$arm64" "$stage/arm64"
  # The translations of the built-in texts: the same files for every architecture (WpfNt.App.targets copies them).
  for f in "$x64"/lib/*/*.resources.dll; do
    [ -f "$f" ] || { echo "pack-sdk: $x64/lib has no translations (<culture>/*.resources.dll)" >&2; exit 1; }
    culture="$(basename "$(dirname "$f")")"
    mkdir -p "$stage/lib/net10.0/$culture"; cp "$f" "$stage/lib/net10.0/$culture/"
  done

  # The native library of the Win32 compatibility layer for every desktop RID but Windows (clang and lld build all of
  # them on Linux: eng/WPF-NT/win32compat/build-native.sh).
  if [ -d "$stage/compat" ]; then
    "$here/win32compat/build-native.sh" "$stage/compat/native" linux-x64 linux-arm64 osx-arm64 osx-x64 >/dev/null \
      || echo "pack-sdk: warning: the Win32 compatibility library was not built for every RID (clang, ld.lld and ld64.lld are needed)" >&2
  fi

  # SDL3 per RID.
  if [ -n "$sdl3" ]; then
    for ridDir in "$sdl3"/*/; do
      [ -d "$ridDir" ] || continue
      rid="$(basename "$ridDir")"
      mkdir -p "$stage/native/$rid"
      find "$ridDir" -maxdepth 1 -type f ! -name '*.txt' -exec cp {} "$stage/native/$rid/" \;
    done
    [ ! -f "$sdl3/LICENSE.txt" ] || cp "$sdl3/LICENSE.txt" "$stage/LICENSE-SDL3.txt"
  else
    echo "pack-sdk: warning: no SDL3 libraries (--sdl3): desktop applications then need the system's SDL3" >&2
  fi

  # The Android backend: built against the x64 prebuilt (it is not a platform-specific image).
  if $android; then
    extra=()
    if [ -n "${ANDROID_SDK_ROOT:-${ANDROID_HOME:-}}" ]; then extra+=("-p:AndroidSdkDirectory=${ANDROID_SDK_ROOT:-$ANDROID_HOME}"); fi
    if [ -n "${JAVA_HOME:-}" ]; then extra+=("-p:JavaSdkDirectory=$JAVA_HOME"); fi
    "$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android" -c Release -nologo -v:q -p:WpfNtPrebuilt="$x64" \
      -p:OutDir="$work/android/" ${WPFNT_BUILD_ARGS:-} ${extra[@]+"${extra[@]}"}
    androidDll="$work/android/WpfNt.Platform.Android.dll"
  fi
  if [ -n "$androidDll" ]; then
    mkdir -p "$stage/backends/android"; cp "$androidDll" "$stage/backends/android/"
  fi

  # The iOS backend compiled against the iOS reference assembly (replaced by the macOS build when there is one).
  if $iosRef && [ -z "$iosDll" ]; then
    IOS_COMPILE_OUT="$work/ios" "$here/ios-compile-check.sh" "$x64"
    mkdir -p "$stage/backends/ios"; cp "$work/ios/WpfNt.Platform.iOS.dll" "$stage/backends/ios/"
    echo "compiled on Linux against the Microsoft.iOS reference assembly" > "$stage/.pack/ios"
  fi
  # The browser backend (docs/WASM.md): a plain net10.0 library built against the x64 prebuilt (IL, as the WPF NT
  # assemblies a page runs), with the page side (wpf-nt.js, the native wait of native builds), its targets, the page
  # template and the two fonts every page needs. --no-browser leaves it out.
  if $browser; then
    "$dotnet" build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Browser" -c Release -p:Platform=x64 -nologo -v:q -p:WpfNtPrebuilt="$x64" \
      -p:OutDir="$work/browser/" ${buildArgs[@]+"${buildArgs[@]}"}
    b="$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Browser"
    mkdir -p "$stage/backends/browser/fonts"
    cp "$work/browser/WpfNt.Platform.Browser.dll" "$stage/backends/browser/"
    cp -r "$b/wwwroot" "$b/native" "$b/build" "$b/template" "$stage/backends/browser/"
    cp "$root"/tests/WPF-NT/Modern/Assets/Fonts/* "$stage/backends/browser/fonts/"
  fi
  cp "$x64/sdm/version" "$stage/.pack/sdm"
  git -C "$here" rev-parse HEAD > "$stage/.pack/commit" 2>/dev/null || echo unknown > "$stage/.pack/commit"
fi

if [ -n "$iosDll" ]; then
  mkdir -p "$stage/backends/ios"; cp "$iosDll" "$stage/backends/ios/"
  echo "built with the iOS workload on macOS" > "$stage/.pack/ios"
fi
if $stageOnly; then
  echo "WPF-NT package files -> $stage"
  exit 0
fi

commit="$(cat "$stage/.pack/commit" 2>/dev/null || echo unknown)"
# The WinForms-NT version projects with UseWindowsForms reference (eng/WPF-NT/WpfNt.props): never pinned, the newest (*-*).
winformsNtVersion="$(sed -n 's:.*<WinFormsNtVersion>\(.*\)</WinFormsNtVersion>.*:\1:p' "$here/WpfNt.props")"
[ -n "$winformsNtVersion" ] || { echo "pack-sdk: no WinFormsNtVersion in $here/WpfNt.props" >&2; exit 1; }
sdmVersion="$(sed -n 's:.*<SystemDrawingNtVersion>\(.*\)</SystemDrawingNtVersion>.*:\1:p' "$here/WpfNt.props")"
[ -n "$sdmVersion" ] || { echo "pack-sdk: no SystemDrawingNtVersion in $here/WpfNt.props" >&2; exit 1; }
# The SDM version WPF NT was built against (make-prebuilt.sh): the package depends on it as its lowest SystemDrawing-NT,
# so that a class library or application referencing WPF-NT as a package gets SDM, which PresentationCore needs at run time.
# (The project SDK references SystemDrawing-NT itself, at WpfNtSdmVersion.)
sdmBuilt="$(cat "$stage/.pack/sdm" 2>/dev/null)"
[ -n "$sdmBuilt" ] || { echo "pack-sdk: no .pack/sdm in the stage (the SDM version of the prebuilt)" >&2; exit 1; }
wfdesc="Windows Forms: the newest WinForms-NT package ($winformsNtVersion)"
if [ -f "$stage/backends/ios/WpfNt.Platform.iOS.dll" ]; then
  ios="iOS backend $(cat "$stage/.pack/ios" 2>/dev/null || echo included)"
else
  ios="no iOS backend in this build"
fi
cat > "$stage/Sdk/WpfNt.Version.props" <<EOF
<!-- Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->
<Project>
  <PropertyGroup>
    <!-- The version of the WPF-NT package (written by eng/WPF-NT/pack-sdk.sh). -->
    <WpfNtVersion Condition="'\$(WpfNtVersion)' == ''">$version</WpfNtVersion>
    <!-- The WinForms-NT package (nuget.org) that UseWindowsForms references (Sdk.targets). -->
    <WpfNtWinFormsNtVersion Condition="'\$(WpfNtWinFormsNtVersion)' == ''">$winformsNtVersion</WpfNtWinFormsNtVersion>
    <!-- The SystemDrawing-NT package (nuget.org) every WPF NT project references (Sdk.targets). -->
    <WpfNtSdmVersion Condition="'\$(WpfNtSdmVersion)' == ''">$sdmVersion</WpfNtSdmVersion>
  </PropertyGroup>
</Project>
EOF

# The package's README and icon (nuget.org shows them; the icon is WPF NT's), WPF NT's
# license and third-party notices, at the package root.
# The README links images relative to its folder (they show on GitHub); nuget.org needs absolute URLs on a trusted host.
sed -e "s/@VERSION@/$version/g" -e "s#](\.\./\.\./\.\./docs/#](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/#g" \
  "$here/nuget/README.md" > "$stage/README.md"
cp "$here/nuget/wpf-nt-icon.png" "$stage/wpf-nt-icon.png"
cp "$root/LICENSE.TXT" "$root/THIRD-PARTY-NOTICES.TXT" "$stage/"

# Every folder of the staged files keeps its path in the package; files at the top level go to the package root.
# (NuGet appends the part of the path the ** matched.)
items=""
for d in "$stage"/*/; do
  d="$(basename "$d")"
  items="$items    <None Include=\"$stage/$d/**\" Pack=\"true\" PackagePath=\"$d/\" />
"
done
for f in "$stage"/*; do
  [ ! -f "$f" ] || items="$items    <None Include=\"$f\" Pack=\"true\" PackagePath=\"/\" />
"
done

# The packing project lives outside the repository so that WPF NT's Directory.Build.props/targets do not apply.
mkdir -p "$work/pack"
cat > "$work/pack/$id.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IncludeBuildOutput>false</IncludeBuildOutput>
    <IncludeSymbols>false</IncludeSymbols>
    <NoWarn>\$(NoWarn);NU5100;NU5128;NU5127;NU5129;NU5118</NoWarn>
    <PackageId>$id</PackageId>
    <Version>$version</Version>
    <Authors>Gianluca Pivato, Ice Tea Group</Authors>
    <Title>WPF-NT</Title>
    <Description>WPF rebuilt from the MIT sources of dotnet/wpf, running everywhere .NET runs: Windows, Linux, macOS, Android, iOS and the browser (WebAssembly). The same XAML, controls and data binding, with the native Windows parts replaced by managed code on SystemDrawing-NT. Use it as the project SDK (Sdk="IceTeaGroup.WPF-NT/$version"), also in place of Microsoft.NET.Sdk in an existing WPF project; class libraries can reference it as a package.</Description>
    <Copyright>Copyright (c) Ice Tea Group LLC</Copyright>
    <PackageReadmeFile>README.md</PackageReadmeFile>
    <PackageIcon>wpf-nt-icon.png</PackageIcon>
    <PackageReleaseNotes>See https://wpf-nt.org for the release notes.</PackageReleaseNotes>
    <PackageLicenseExpression>MIT</PackageLicenseExpression>
    <PackageProjectUrl>https://wpf-nt.org/</PackageProjectUrl>
    <RepositoryUrl>https://github.com/iceteagroup/WPF-NT</RepositoryUrl>
    <RepositoryType>git</RepositoryType>
    <RepositoryCommit>$commit</RepositoryCommit>
    <PackageTags>WPF;XAML;WPF-NT;MSBuildSdk;Linux;macOS;Android;iOS;WebAssembly;WASM;Browser;Cross-platform;Managed</PackageTags>
    <!-- The project SDK, and a package class libraries can reference. -->
    <PackageType>MSBuildSdk;Dependency</PackageType>
    <DevelopmentDependency>false</DevelopmentDependency>
    <EnableDefaultItems>false</EnableDefaultItems>
  </PropertyGroup>
  <ItemGroup>
    <!-- The package's one dependency: SDM, at run time (PresentationCore compiles against it, applications do not). -->
    <PackageReference Include="IceTeaGroup.SystemDrawing-NT" Version="$sdmBuilt" ExcludeAssets="compile" />
$items  </ItemGroup>
</Project>
EOF
"$dotnet" pack "$work/pack/$id.csproj" -c Release -o "$out" -nologo -v:q

# A repacked version (0.1.0-dev) must not be served from NuGet's cache of the previous pack.
cache="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
rm -rf "${cache:?}/iceteagroup.wpf-nt/$version"

echo "$id $version ($ios; $wfdesc) -> $out"
ls -la "$out/$id.$version.nupkg"
