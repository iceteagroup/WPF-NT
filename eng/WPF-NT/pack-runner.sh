#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Packs wpf-nt, the WPF NT runner of unmodified Windows-built .NET applications (docs/RUNNER.md), in every form it is
# distributed in (docs/PACKAGING.md, "The runner"):
#
#   pack-runner.sh [--x64 <prebuilt>] [--arm64 <prebuilt>] [--rids "<rid> ..."] [--version <v>] [--sdl3 <dir>]
#                  [--no-tool] [--out <dir>]
#
#   <out>/wpf-nt-<version>-<rid>.tar.gz          the runner per RID: one folder wpf-nt-<version>-<rid>/ with the command
#                                                wpf-nt, the desktop runtime with its Windows Forms add-on
#                                                (addons/winforms: winforms-nt from the WinForms-NT package on
#                                                nuget.org), install.sh, README.md and the licenses.
#                                                Relocatable; needs only a .NET 10 runtime on the machine.
#   <out>/IceTeaGroup.WPF-NT.Runner.<version>.nupkg          the .NET tool (dotnet tool install -g IceTeaGroup.WPF-NT.Runner; command wpf-nt):
#                                                one framework-dependent package with the desktop runtime of every
#                                                RID packed, in desktop-runtime/: a folder per processor (x64, arm64)
#                                                with the files its RIDs share (the managed assemblies are built per
#                                                processor, the same for Linux and macOS), and in it a folder per
#                                                operating system (linux, osx) with the files that differ: wpf-nt.json,
#                                                the framework's deps.json, the platform backends (X11 and Wayland, MacOS) and the
#                                                native library of the Win32 compatibility layer (.so, .dylib).
#                                                wpf-nt picks the machine's (RuntimeLayout.cs, DesktopRuntime). The
#                                                Windows Forms add-on is in <arch>/addons/winforms.
#   <out>/install.sh                             the installer (also inside every archive)
#   <out>/SHA256SUMS                             of the files above
#
#   --x64, --arm64   prebuilt folders (eng/WPF-NT/make-prebuilt.sh; arm64: WPFNT_PLATFORM=arm64). Default: --x64
#                    artifacts/prebuilt-x64 when it exists (built when neither is given).
#   --rids           the RIDs to pack. Default: linux-x64 and osx-x64 with an x64 prebuilt, linux-arm64 and osx-arm64
#                    with an arm64 one. The native library of the Win32 compatibility layer is compiled here for each
#                    (clang and lld for the RIDs that are not this machine's: eng/WPF-NT/win32compat/build-native.sh).
#                    There is no Windows RID: on Windows, Windows-built applications run on Microsoft's runtime.
#   --version        the version of the runner: the WPF-NT package version it is released with (default 0.1.0-dev)
#   --sdl3           SDL3 per RID, as for pack-sdk.sh (make-desktop-runtime.sh --sdl3)
#   --no-tool        archives only
#
# Nothing is published: the files are written to <out> (default artifacts/runner).
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
read -r -a buildArgs <<< "${WPFNT_BUILD_ARGS:-}"
x64=""; arm64=""; rids=""; version="0.1.0-dev"; out="$root/artifacts/runner"; sdl3=""; tool=1
while [ $# -gt 0 ]; do
  case "$1" in
    --x64) x64="$(cd "$2" && pwd)"; shift 2 ;;
    --arm64) arm64="$(cd "$2" && pwd)"; shift 2 ;;
    --rids) rids="$2"; shift 2 ;;
    --version) version="$2"; shift 2 ;;
    --sdl3) sdl3="$2"; shift 2 ;;
    --no-tool) tool=0; shift ;;
    --out) out="$2"; shift 2 ;;
    *) echo "pack-runner: unknown argument $1" >&2; exit 2 ;;
  esac
done
if [ -z "$x64" ] && [ -z "$arm64" ]; then
  x64="$root/artifacts/prebuilt-x64"
  [ -f "$x64/lib/PresentationFramework.dll" ] || "$root/eng/WPF-NT/make-prebuilt.sh" "$x64"
fi
if [ -z "$rids" ]; then
  [ -z "$x64" ] || rids="linux-x64 osx-x64"
  [ -z "$arm64" ] || rids="$rids linux-arm64 osx-arm64"
fi

mkdir -p "$out"
out="$(cd "$out" && pwd)"
trees="$root/artifacts/obj/runner-pack"
rm -rf "$trees"; mkdir -p "$trees"
rm -f "$out"/wpf-nt-*.tar.gz "$out"/IceTeaGroup.WPF-NT.Runner.*.nupkg "$out/SHA256SUMS" "$out/install.sh"

packed=""
for rid in $rids; do
  case "$rid" in
    linux-x64|osx-x64) prebuilt="$x64" ;;
    linux-arm64|osx-arm64) prebuilt="$arm64" ;;
    *) echo "pack-runner: unsupported RID $rid (linux-x64, linux-arm64, osx-x64, osx-arm64)" >&2; exit 2 ;;
  esac
  [ -n "$prebuilt" ] || { echo "pack-runner: $rid needs a prebuilt folder of its architecture (--x64 / --arm64)" >&2; exit 2; }
  args=(--rid "$rid" --prebuilt "$prebuilt" --package-version "$version" --out "$trees")
  [ -z "$sdl3" ] || args+=(--sdl3 "$sdl3")
  "$root/eng/WPF-NT/make-desktop-runtime.sh" "${args[@]}"
  # The .NET tool package carries no SDL3 (the archive keeps it): it only serves the SDL backend (--backend Sdl, and
  # Wayland sessions where the native Wayland backend cannot run), which then loads the system's libSDL3 (or
  # WPFNT_SDL3), and it would make the package bigger.
  find "$trees/$rid" -name 'libSDL3*' -delete
  rm -f "$trees/$rid/LICENSE-SDL3.txt"
  mv "$trees/wpf-nt-$version-$rid.tar.gz" "$out/"
  packed="$packed $rid"
done
cp "$root/eng/WPF-NT/runner/install.sh" "$out/install.sh"

if [ "$tool" = 1 ]; then
  # The tool's desktop-runtime/: <arch>/shared/Microsoft.WindowsDesktop.App/<version>/ has the framework files that are
  # the same in every packed RID of the processor, <arch>/<os>/shared/Microsoft.WindowsDesktop.App/<version>/ the
  # others of the RID, and <arch>/<os>/wpf-nt.json describes the RID. The licenses and share/ are the same everywhere.
  payload="$trees/tool/desktop-runtime"
  mkdir -p "$payload"
  first="${packed# }"; first="${first%% *}"
  cp "$trees/$first/LICENSE.TXT" "$trees/$first/THIRD-PARTY-NOTICES.TXT" "$payload/"
  cp -R "$trees/$first/share" "$payload/"
  for arch in x64 arm64; do
    archRids=""
    for rid in $packed; do [ "${rid#*-}" != "$arch" ] || archRids="$archRids $rid"; done
    [ -n "$archRids" ] || continue
    # The Windows Forms add-on of the processor (the same for its RIDs): <arch>/addons/winforms, the runtime's addons/.
    archFirst="${archRids# }"; archFirst="${archFirst%% *}"
    if [ -d "$trees/$archFirst/addons/winforms" ]; then
      mkdir -p "$payload/$arch/addons"; cp -R "$trees/$archFirst/addons/winforms" "$payload/$arch/addons/"
    fi
    for rid in $archRids; do
      os="${rid%%-*}"
      mkdir -p "$payload/$arch/$os"
      cp "$trees/$rid/wpf-nt.json" "$payload/$arch/$os/"
      for fx in "$trees/$rid"/shared/Microsoft.WindowsDesktop.App/*/; do
        fxVersion="$(basename "$fx")"
        mkdir -p "$payload/$arch/shared/Microsoft.WindowsDesktop.App/$fxVersion" "$payload/$arch/$os/shared/Microsoft.WindowsDesktop.App/$fxVersion"
        for f in "$fx"*; do
          name="$(basename "$f")"
          [ -f "$f" ] || { echo "pack-runner: $f is not a file" >&2; exit 1; }
          same=1
          for other in $archRids; do
            cmp -s "$f" "$trees/$other/shared/Microsoft.WindowsDesktop.App/$fxVersion/$name" || same=0
          done
          if [ "$same" = 1 ]; then
            cp "$f" "$payload/$arch/shared/Microsoft.WindowsDesktop.App/$fxVersion/"
          else
            cp "$f" "$payload/$arch/$os/shared/Microsoft.WindowsDesktop.App/$fxVersion/"
          fi
        done
      done
    done
  done
  # The README links images relative to its folder (they show on GitHub); nuget.org needs absolute URLs on a trusted
  # host, so they point to the repository's docs/images on raw.githubusercontent.com.
  sed -e "s/@VERSION@/$version/g" \
    -e "s#](\.\./\.\./\.\./docs/#](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/#g" \
    "$root/eng/WPF-NT/runner/README-tool.md" > "$trees/README.md"
  "$dotnet" pack "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Runner" -c Release -o "$out" -v:q -nologo \
    -p:WpfNtRunnerTool=true -p:WpfNtRunnerVersion="$version" \
    -p:WpfNtRunnerPayloadRoot="$payload" -p:WpfNtRunnerReadme="$trees/README.md" ${buildArgs[@]+"${buildArgs[@]}"}
  # The plain build (make-desktop-runtime.sh) and the tool build share obj/: restore it for the next plain build.
  "$dotnet" restore "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Runner" -v:q -nologo >/dev/null
  # A repacked version must not be served from NuGet's cache of the previous pack.
  cache="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
  rm -rf "${cache:?}/iceteagroup.wpf-nt.runner/$version"
fi

sum() { if command -v sha256sum >/dev/null 2>&1; then sha256sum "$@"; else shasum -a 256 "$@"; fi; }
(cd "$out" && for f in install.sh wpf-nt-*.tar.gz IceTeaGroup.WPF-NT.Runner.*.nupkg; do [ ! -f "$f" ] || sum "$f"; done > SHA256SUMS)
echo "wpf-nt $version ($packed) -> $out"
ls -la "$out"
