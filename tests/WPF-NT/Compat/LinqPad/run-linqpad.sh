#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Starts LINQPad 9 (the portable zip from linqpad.net, unmodified) on the WPF NT desktop runtime (docs/COMPATIBILITY.md):
#
#   tests/WPF-NT/Compat/LinqPad/run-linqpad.sh <LINQPad folder> [LINQPad arguments]
#
# This is a LINQPad-specific workaround until LINQPad has a Linux launch path, not part of WPF NT: LINQPad's zip has
# Windows launchers (LINQPad9-x64.exe) that host .NET themselves, so here wpf-nt starts LINQPad.GUI.dll with
#  - a runtimeconfig like the one the launcher implies (Microsoft.WindowsDesktop.App 8.0 rolling forward to the newest
#    .NET, binary formatter allowed), and
#  - LinqPadLaunchHelper, a startup hook that resolves the assemblies LINQPad ships compressed inside
#    LINQPad.Runtime.dll (what the launcher's resolver does).
# Everything else is WPF NT: the desktop runtime (WPFNT_DESKTOP_RUNTIME, default artifacts/desktop-runtime/<rid>, made
# by eng/WPF-NT/make-desktop-runtime.sh), its Win32 compatibility layer and its Windows Forms (winforms-nt, the
# facades and WindowsFormsIntegration, the add-on in addons/winforms, made with winforms-nt: docs/COMPATIBILITY.md, "Windows
# Forms"). LPNT_LOG names a log file for the hook, LPNT_FIRST_CHANCE=1 (2: with stacks) logs every exception.
# LINQPad's query processes (LINQPad.ScriptHost, a Windows .NET executable) run with dotnet through the compatibility
# layer (docs/COMPATIBILITY.md, "Windows .NET executables").
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
app="$(cd "${1:?usage: run-linqpad.sh <LINQPad folder> [arguments]}" && pwd)"; shift
[ -f "$app/LINQPad.GUI.dll" ] || { echo "run-linqpad: $app has no LINQPad.GUI.dll" >&2; exit 1; }
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) rid=osx-arm64 ;; Darwin-x86_64) rid=osx-x64 ;; Linux-aarch64) rid=linux-arm64 ;; *) rid=linux-x64 ;;
esac
runtime="${WPFNT_DESKTOP_RUNTIME:-$root/artifacts/desktop-runtime/$rid}"
[ -x "$runtime/wpf-nt" ] || { echo "run-linqpad: no desktop runtime at $runtime (eng/WPF-NT/make-desktop-runtime.sh)" >&2; exit 1; }

obj="$root/artifacts/obj/LinqPadLaunchHelper/run"
mkdir -p "$obj"
"$dotnet" build "$here/LinqPadLaunchHelper" -c Release -v:q -nologo -p:UseSharedCompilation=false > "$obj/build.log" 2>&1 || { cat "$obj/build.log" >&2; exit 1; }
hook="$(find "$root/artifacts/bin/LinqPadLaunchHelper" -name LinqPadLaunchHelper.dll -path '*Release*' | head -1)"
cat > "$obj/LINQPad.GUI.runtimeconfig.json" <<'JSON'
{
  "runtimeOptions": {
    "tfm": "net8.0",
    "rollForward": "LatestMajor",
    "frameworks": [
      { "name": "Microsoft.NETCore.App", "version": "8.0.0" },
      { "name": "Microsoft.WindowsDesktop.App", "version": "8.0.0" }
    ],
    "configProperties": {
      "System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization": true
    }
  }
}
JSON
addon="$runtime/addons/winforms"
# LINQPad's results grid and tool windows use Windows Forms: the Windows Forms add-on (make-desktop-runtime.sh, from the WinForms-NT package).
[ -f "$addon/System.Windows.Forms.Primitives.dll" ] || echo "run-linqpad: the runner has no Windows Forms add-on (make-desktop-runtime.sh makes it from the WinForms-NT package)" >&2
exec "$runtime/wpf-nt" run --runtimeconfig "$obj/LINQPad.GUI.runtimeconfig.json" --startup-hook "$hook" "$app/LINQPad.GUI.dll" "$@"
