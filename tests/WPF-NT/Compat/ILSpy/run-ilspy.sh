#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Starts ILSpy 10.1.1 built for Windows, unmodified, on the WPF NT desktop runtime (docs/COMPATIBILITY.md, "ILSpy"):
#
#   tests/WPF-NT/Compat/ILSpy/run-ilspy.sh --release [ILSpy arguments]   the official framework-dependent release
#   tests/WPF-NT/Compat/ILSpy/run-ilspy.sh --source  [ILSpy arguments]   the same tag built here as on Windows
#   tests/WPF-NT/Compat/ILSpy/run-ilspy.sh <folder>  [ILSpy arguments]   a folder that has ILSpy.dll
#
# --release takes ILSpy_binaries_10.1.1.8388-x64.zip of the release v10.1.1 of github.com/icsharpcode/ILSpy (MIT):
# the local file ILSPY_ZIP when that is set, a download into the work folder otherwise. The file must have the
# SHA-256 recorded below (ILSPY_SHA256 overrides it), or nothing is unpacked.
# --source clones the tag v10.1.1 (commit 1377eb6e) and builds ILSpy and its two plug-ins with Microsoft.NET.Sdk
# against Microsoft's reference assemblies (EnableWindowsTargeting, as its projects say): the framework-dependent
# Windows build, without WPF NT. It needs PowerShell 7 (pwsh: ILSpy's build runs it) and lowers the SDK pin of ILSpy's
# global.json to .NET 10, which builds this tag.
# Either way the application is not changed and needs no launch helper: wpf-nt starts ILSpy.dll, whose
# runtimeconfig.json asks for Microsoft.WindowsDesktop.App 10.0, which the desktop runtime provides. The runtime
# (WPFNT_DESKTOP_RUNTIME, default artifacts/desktop-runtime/<rid>, made by eng/WPF-NT/make-desktop-runtime.sh) must
# have the Windows Forms add-on (addons/winforms: winforms-nt as System.Windows.Forms 10.0.0.0): ILSpy uses it.
# The work folder is ILSPY_WORK (default ${TMPDIR:-/tmp}/wpfnt-ilspy). Not run by CI.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
work="${ILSPY_WORK:-${TMPDIR:-/tmp}/wpfnt-ilspy}"
tag=v10.1.1
commit=1377eb6e7351b21112858c8c1df39848f40181ec
zip=ILSpy_binaries_10.1.1.8388-x64.zip
url="https://github.com/icsharpcode/ILSpy/releases/download/$tag/$zip"
sha256="${ILSPY_SHA256:-24b02fbc306948c1163ec6ed0cd1c1f720a54d100eb22d356547c9245c1b73d5}"   # 4,113,557 bytes
mode="${1:?usage: [ILSPY_ZIP=<file>] run-ilspy.sh --release | --source | <folder with ILSpy.dll> [ILSpy arguments]}"; shift

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) rid=osx-arm64 ;; Darwin-x86_64) rid=osx-x64 ;; Linux-aarch64) rid=linux-arm64 ;; *) rid=linux-x64 ;;
esac
runtime="${WPFNT_DESKTOP_RUNTIME:-$root/artifacts/desktop-runtime/$rid}"
[ -x "$runtime/wpf-nt" ] || { echo "run-ilspy: no desktop runtime at $runtime (eng/WPF-NT/make-desktop-runtime.sh)" >&2; exit 1; }
addon="$runtime/addons/winforms"
[ -f "$addon/System.Windows.Forms.dll" ] || echo "run-ilspy: the runner has no Windows Forms add-on (make-desktop-runtime.sh makes it from the WinForms-NT package): ILSpy will not start" >&2

case "$mode" in
  --release)
    app="$work/release"
    if [ ! -f "$app/ILSpy.dll" ] || [ "$(cat "$app.sha256" 2>/dev/null)" != "$sha256" ]; then
      file="${ILSPY_ZIP:-}"
      if [ -z "$file" ]; then
        file="$work/download/$zip"
        mkdir -p "$work/download"
        [ -f "$file" ] || curl -fsSL -o "$file" "$url"
      fi
      [ -f "$file" ] || { echo "run-ilspy: no file $file" >&2; exit 1; }
      if command -v sha256sum >/dev/null 2>&1; then sum="$(sha256sum "$file" | cut -d' ' -f1)"; else sum="$(shasum -a 256 "$file" | cut -d' ' -f1)"; fi
      echo "run-ilspy: $file SHA-256 $sum"
      if [ "$sum" != "$sha256" ]; then
        echo "run-ilspy: expected SHA-256 $sha256: not unpacked" >&2; exit 1
      fi
      rm -rf "$app"; mkdir -p "$app"
      unzip -q -o "$file" -d "$app"
      echo "$sum" > "$app.sha256"
    fi
    ;;
  --source)
    src="$work/source"
    app="$src/ILSpy/bin/Release/net10.0-windows"
    if [ ! -f "$app/ILSpy.dll" ]; then
      command -v pwsh >/dev/null 2>&1 || { echo "run-ilspy: ILSpy's build needs PowerShell 7 (pwsh) on the PATH" >&2; exit 1; }
      if [ ! -d "$src/.git" ]; then
        git init -q "$src"
        git -C "$src" remote add origin https://github.com/icsharpcode/ILSpy
      fi
      git -C "$src" fetch -q --depth 1 origin "$commit"
      git -C "$src" checkout -q --force FETCH_HEAD
      # The one thing changed in the clone: global.json pins the .NET 11 SDK.
      "$(command -v python3 || command -v python)" - "$src/global.json" <<'EOF'
import json, sys
data = json.load(open(sys.argv[1], encoding="utf-8-sig"))
data["sdk"]["version"] = "10.0.100"
data["sdk"]["rollForward"] = "latestMajor"
json.dump(data, open(sys.argv[1], "w", encoding="utf-8"), indent=2)
EOF
      for project in ILSpy/ILSpy.csproj ILSpy.ReadyToRun/ILSpy.ReadyToRun.csproj ILSpy.BamlDecompiler/ILSpy.BamlDecompiler.csproj; do
        (cd "$src" && "$dotnet" build "$project" -c Release -nologo -v:q -clp:ErrorsOnly)
      done
    fi
    ;;
  *)
    app="$(cd "$mode" && pwd)"
    ;;
esac
[ -f "$app/ILSpy.dll" ] || { echo "run-ilspy: $app has no ILSpy.dll" >&2; exit 1; }
exec "$runtime/wpf-nt" run "$app/ILSpy.dll" "$@"
