#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Tests wpf-nt, the WPF NT runner (docs/RUNNER.md), as a user gets it: from the packed archive and from the .NET tool
# package (eng/WPF-NT/pack-runner.sh), not from the build tree.
#
#   test-runner.sh [--archive <wpf-nt-<version>-<rid>.tar.gz>] [--tool-feed <dir> --version <v>]
#                  [--keep]
#
# The archive (default: artifacts/runner/wpf-nt-*-<this machine's RID>.tar.gz) is installed with its own install.sh
# into an empty home folder under a temporary folder, and everything runs there with an empty environment: HOME, a PATH
# with the system's folders and the folder of dotnet, nothing else (no DOTNET_ROOT, no WPFNT_*, no repository). The
# applications are copies of the probes, outside the repository too. Checked:
#
#   - install.sh: the installation, the command link, no path of the build machine in the installed files; --uninstall
#   - wpf-nt --version, --help, --info, --print-root
#   - Win32CompatProbe and ProcessLaunchProbe through the installed wpf-nt (headless), by .dll, by .exe and by folder
#   - wpf-nt check on a probe
#   - the messages and exit codes for: a missing file (127), a .NET Framework program, a self-contained application,
#     a single-file application, a native Windows program, an application built for another processor (126), no .NET
#     runtime, no display (125), a wrong option (2)
#   - an application compiled ahead of time for Windows (ReadyToRun), and a named mutex (a single-instance check) in
#     an environment without TMPDIR and XDG_RUNTIME_DIR, and with ones that name no folder
#   - the Windows Forms add-on of the archive (winforms-nt from the WinForms-NT package): --info, WinFormsCompatProbe
#     through it, --no-winforms
#   - with --tool-feed: "dotnet tool install IceTeaGroup.WPF-NT.Runner" from that folder into a temporary tool path (one package,
#     not RID-specific, with the desktop runtime of every RID), then --version, --info, the private .NET root made
#     from the tool's runtime of this machine, a probe and check through the tool's wpf-nt
#
# The probes and the other fixtures are built here (the repository is needed for those, and the .NET SDK);
# RUNNER_TEST_PROBES=<dir> names a folder that already has them (Win32CompatProbe/, ProcessLaunchProbe/,
# WinFormsCompatProbe/, NetFrameworkApp.exe, OtherProcessor/, ReadyToRun/) instead. Exit code: the number of failed
# checks.
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../.." && pwd)"
dotnet="$(command -v "${DOTNET:-dotnet}" || true)"
[ -n "$dotnet" ] || { echo "test-runner: no dotnet on the PATH" >&2; exit 1; }
while [ -L "$dotnet" ]; do link="$(readlink "$dotnet")"; case "$link" in /*) dotnet="$link" ;; *) dotnet="$(dirname "$dotnet")/$link" ;; esac; done
dotnetDir="$(cd "$(dirname "$dotnet")" && pwd)"

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) rid=osx-arm64 ;; Darwin-x86_64) rid=osx-x64 ;; Linux-aarch64) rid=linux-arm64 ;; *) rid=linux-x64 ;;
esac
# The processor this machine is not: what an application "for another processor" is built for here.
case "$rid" in *-arm64) processor=arm64; other=x64 ;; *) processor=x64; other=arm64 ;; esac
archive=""; feed=""; version=""; keep=0
while [ $# -gt 0 ]; do
  case "$1" in
    --archive) archive="$2"; shift 2 ;;
    --tool-feed) feed="$(cd "$2" && pwd)"; shift 2 ;;
    --version) version="$2"; shift 2 ;;
    --keep) keep=1; shift ;;
    *) echo "test-runner: unknown argument $1" >&2; exit 2 ;;
  esac
done
if [ -z "$archive" ]; then archive="$(ls "$root"/artifacts/runner/wpf-nt-*-"$rid".tar.gz 2>/dev/null | head -n 1)"; fi
[ -f "$archive" ] || { echo "test-runner: no archive (eng/WPF-NT/pack-runner.sh, or --archive <file>)" >&2; exit 1; }
archive="$(cd "$(dirname "$archive")" && pwd)/$(basename "$archive")"
if [ -z "$version" ]; then version="$(basename "$archive" .tar.gz)"; version="${version#wpf-nt-}"; version="${version%-$rid}"; fi

work="$(mktemp -d "${TMPDIR:-/tmp}/wpf-nt-test.XXXXXX")"
# The physical path: macOS' temporary folder is under /var, a link to /private/var, and the runner prints the real one.
work="$(cd "$work" && pwd -P)"
cleanup() { if [ "$keep" = 1 ]; then echo "test-runner: kept $work"; else rm -rf "$work"; fi; }
trap cleanup EXIT
home="$work/home"; apps="$work/apps"; mkdir -p "$home" "$apps"

# The fixtures: the probes, as the Windows-built applications, and programs wpf-nt must refuse.
probes="${RUNNER_TEST_PROBES:-}"
if [ -z "$probes" ]; then
  for project in tests/WPF-NT/Apps/Win32CompatProbe tests/WPF-NT/Apps/ProcessLaunchProbe tests/WPF-NT/Runner/NetFrameworkApp; do
    "$dotnet" build "$root/$project" -c Release -v:q -nologo -clp:ErrorsOnly || { echo "test-runner: $project did not build" >&2; exit 1; }
  done
  cp -R "$root/artifacts/bin/Win32CompatProbe/Release/net10.0-windows" "$apps/Win32CompatProbe"
  cp -R "$root/artifacts/bin/ProcessLaunchProbe/Release/net10.0-windows" "$apps/ProcessLaunchProbe"
  cp "$root/artifacts/bin/NetFrameworkApp/Release/net472/NetFrameworkApp.exe" "$apps/NetFrameworkApp.exe"
  # An application for one processor, the other one (PlatformTarget; a RuntimeIdentifier win-<processor> does the same).
  "$dotnet" build "$root/tests/WPF-NT/Runner/ProcessorApp" -c Release -v:q -nologo -clp:ErrorsOnly -p:Variant=other -p:PlatformTarget="$other" -o "$apps/OtherProcessor" \
    || { echo "test-runner: ProcessorApp for $other did not build" >&2; exit 1; }
  # An application for any processor with code compiled ahead of time for Windows on the other processor (ReadyToRun).
  # The compiler is a package of its own (Microsoft.NETCore.App.Crossgen2): without it (no network) this is not tested.
  "$dotnet" publish "$root/tests/WPF-NT/Runner/ProcessorApp" -c Release -v:q -nologo -clp:ErrorsOnly -p:Variant=r2r -r "win-$other" --self-contained false \
      -p:PublishReadyToRun=true -p:PlatformTarget=AnyCPU -o "$apps/ReadyToRun" >"$work/r2r-build.log" 2>&1 \
    || { echo "test-runner: the ReadyToRun fixture did not build (not tested):" >&2; tail -n 5 "$work/r2r-build.log" >&2; rm -rf "$apps/ReadyToRun"; }
  "$dotnet" build "$root/tests/WPF-NT/Apps/WinFormsCompatProbe" -c Release -v:q -nologo -clp:ErrorsOnly || { echo "test-runner: WinFormsCompatProbe did not build" >&2; exit 1; }
  cp -R "$root/artifacts/bin/WinFormsCompatProbe/Release/net10.0-windows" "$apps/WinFormsCompatProbe"
else
  cp -R "$probes"/. "$apps/"
fi
probe="$apps/Win32CompatProbe"
# A self-contained application: what its runtimeconfig.json says (the Windows runtime itself is not needed to be refused).
cp -R "$probe" "$apps/SelfContained"
cat > "$apps/SelfContained/Win32CompatProbe.runtimeconfig.json" <<'EOF'
{
  "runtimeOptions": {
    "tfm": "net10.0",
    "includedFrameworks": [
      { "name": "Microsoft.NETCore.App", "version": "10.0.15" },
      { "name": "Microsoft.WindowsDesktop.App", "version": "10.0.15" }
    ]
  }
}
EOF
# A native Windows program: the Windows apphost of ProcessLaunchProbe's tool, alone. And a single-file application:
# the same apphost with a bundle offset in its marker (the eight bytes before the apphost's bundle signature).
apphost="$apps/ProcessLaunchProbe/tool/ProcessLaunchTool.exe"
single=0
if [ -f "$apphost" ]; then
  mkdir -p "$apps/Native" "$apps/SingleFile"
  cp "$apphost" "$apps/Native/NativeProgram.exe"
  if command -v python3 >/dev/null 2>&1 && python3 - "$apphost" "$apps/SingleFile/SingleFile.exe" <<'EOF'
import sys
data = bytearray(open(sys.argv[1], "rb").read())
at = data.find(bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae"))
if at < 8:
    sys.exit(1)
data[at - 8:at] = (len(data) - 64).to_bytes(8, "little")
open(sys.argv[2], "wb").write(data)
EOF
  then single=1; fi
fi

failed=0; count=0
# The environment of a user who has dotnet on the PATH and nothing else: no TMPDIR and no XDG_RUNTIME_DIR either, which
# wpf-nt must cope with (.NET keeps named mutexes under them; docs/RUNNER.md, "Troubleshooting").
# Every command has a time limit (RUNNER_TEST_TIMEOUT seconds, default 300): one that waits forever fails its check
# with "timed out" instead of holding the whole run.
limit=("$root/eng/WPF-NT/run-with-timeout.sh" "${RUNNER_TEST_TIMEOUT:-300}")
clean() { "${limit[@]}" env -i HOME="$home" PATH="$home/.local/bin:$dotnetDir:/usr/bin:/bin" LANG=C.UTF-8 "$@"; }
# expect <name> <exit code> <text the output must have ("" for none)> -- command...
expect() {
  local name="$1" code="$2" text="$3"; shift 4
  local output status
  output="$("$@" 2>&1)"; status=$?
  count=$((count + 1))
  if [ "$status" != "$code" ]; then
    failed=$((failed + 1)); echo "FAIL $name: exit code $status, expected $code"; echo "$output" | tail -n 15 | sed 's/^/     | /'
  elif [ -n "$text" ] && ! echo "$output" | grep -q -F -- "$text"; then
    failed=$((failed + 1)); echo "FAIL $name: the output has no \"$text\""; echo "$output" | tail -n 15 | sed 's/^/     | /'
  else
    echo "ok   $name"
  fi
}

echo "== the archive $(basename "$archive") ($(du -h "$archive" | cut -f1)), version $version, in $work"
mkdir "$work/unpack"
tar -xzf "$archive" -C "$work/unpack"
unpacked="$work/unpack/wpf-nt-$version-$rid"
expect "the archive has one folder, wpf-nt-$version-$rid" 0 "" -- test -x "$unpacked/wpf-nt"
expect "the archive has the Windows Forms add-on (the WinForms-NT package's assemblies)" 0 "" -- sh -c "test -f '$unpacked/addons/winforms/System.Windows.Forms.dll' && test -f '$unpacked/addons/winforms/System.Drawing.Managed.dll'"
expect "the archive has no symbolic links" 1 "" -- sh -c "find '$unpacked' -type l | grep -q ."
expect "the unpacked archive runs where it is" 0 "wpf-nt $version" -- clean "$unpacked/wpf-nt" --version
cd "$work"
expect "install.sh" 0 "installed in $home/.local/share/wpf-nt" -- clean "$unpacked/install.sh"
rm -rf "$work/unpack"
installed="$home/.local/share/wpf-nt"
wpfnt="$home/.local/bin/wpf-nt"
expect "the command is linked in ~/.local/bin" 0 "" -- test -x "$wpfnt"
expect "the installation names no path of the build machine" 1 "" -- grep -r -l -I -F -e "$root" -e "/artifacts/" "$installed"
expect "--version" 0 "wpf-nt $version (WPF NT desktop runtime $version, Microsoft.WindowsDesktop.App" -- clean wpf-nt --version
expect "--help" 0 "wpf-nt check" -- clean wpf-nt --help
expect "--info: the installed runtime" 0 "$installed ($rid)" -- clean wpf-nt --info
expect "--info: the .NET runtime" 0 "Microsoft.NETCore.App" -- clean wpf-nt --info
expect "--info: the Win32 layer" 0 "implemented" -- clean wpf-nt --info
expect "--print-root: the private .NET root is in the user's cache" 0 "$home/.cache/wpf-nt/dotnet-" -- clean wpf-nt --print-root
archiveRoot="$(clean wpf-nt --print-root 2>/dev/null | tail -n 1)"
expect "--print-root: the framework answers as 8.0.99 too" 0 "" -- sh -c "test -f '$archiveRoot'/shared/Microsoft.WindowsDesktop.App/8.0.99/PresentationFramework.dll"

echo "== applications"
expect "Win32CompatProbe by .dll (headless)" 0 "0 failed" -- clean wpf-nt run --backend Headless "$probe/Win32CompatProbe.dll"
expect "Win32CompatProbe by folder" 0 "0 failed" -- clean wpf-nt run --backend Headless "$probe"
expect "Win32CompatProbe by .exe" 0 "0 failed" -- clean wpf-nt run --backend Headless "$probe/Win32CompatProbe.exe"
expect "WPFNT_PLATFORM is honored" 0 "0 failed" -- clean env WPFNT_PLATFORM=Headless wpf-nt run "$probe/Win32CompatProbe.dll"
expect "ProcessLaunchProbe (a Windows .NET executable started as a child process)" 0 "0 failed" -- clean wpf-nt run --backend Headless "$apps/ProcessLaunchProbe/ProcessLaunchProbe.dll"
expect "--trace=launch,win32" 0 "[wpf-nt] exec " -- clean wpf-nt run --backend Headless --trace=launch,win32 "$probe/Win32CompatProbe.dll"
expect "--trace-file" 0 "" -- clean wpf-nt run --backend Headless --trace --trace-file "$work/trace.log" "$probe/Win32CompatProbe.dll"
expect "the trace file has the Win32 calls" 0 "" -- grep -q -i "user32" "$work/trace.log"
expect "check: a probe" 0 "framework-dependent .NET application" -- clean wpf-nt check "$probe/Win32CompatProbe.dll"
expect "check: the P/Invokes against the layer" 0 "user32!NoSuchExport" -- clean wpf-nt check "$probe"
expect "check --verbose lists the functions" 0 "user32!GetWindowRect" -- clean wpf-nt check --verbose "$probe"

if [ -d "$apps/ReadyToRun" ]; then
  expect "an application compiled ahead of time for Windows (ReadyToRun, win-$other) runs from its IL" 0 "ProcessorApp ran" -- clean wpf-nt run --backend Headless "$apps/ReadyToRun/ProcessorApp.dll"
  expect "check: ReadyToRun" 0 "compiled ahead of time for Windows (ReadyToRun)" -- clean wpf-nt check "$apps/ReadyToRun"
  expect "a named mutex without TMPDIR and XDG_RUNTIME_DIR" 0 "named mutex ok" -- clean wpf-nt run --backend Headless "$apps/ReadyToRun"
  expect "a named mutex with a TMPDIR and an XDG_RUNTIME_DIR that are no folders" 0 "named mutex ok" -- clean env TMPDIR="$work/no-tmp" XDG_RUNTIME_DIR="$work/no-run" wpf-nt run --backend Headless "$apps/ReadyToRun"
else
  echo "     (no ReadyToRun fixture: not tested)"
fi

echo "== what wpf-nt does not run"
expect "a missing file: 127" 127 "no such file or folder" -- clean wpf-nt run "$apps/NoSuchApp.dll"
expect "a .NET Framework program: 126" 126 "is a .NET Framework application" -- clean wpf-nt run "$apps/NetFrameworkApp.exe"
expect "check: a .NET Framework program: 1" 1 ".NET Framework application" -- clean wpf-nt check "$apps/NetFrameworkApp.exe"
expect "a self-contained application: 126" 126 "is published self-contained" -- clean wpf-nt run "$apps/SelfContained/Win32CompatProbe.dll"
expect "check: a self-contained application: 1" 1 "self-contained" -- clean wpf-nt check "$apps/SelfContained"
if [ -f "$apps/Native/NativeProgram.exe" ]; then
  expect "a native Windows program: 126" 126 "it is not Wine" -- clean wpf-nt run "$apps/Native/NativeProgram.exe"
fi
if [ "$single" = 1 ]; then
  expect "a single-file application: 126" 126 "published as a single file" -- clean wpf-nt run "$apps/SingleFile/SingleFile.exe"
fi
if [ -d "$apps/OtherProcessor" ]; then
  expect "an application built for another processor ($other on $processor): 126" 126 "is built for $other processors only" -- clean wpf-nt run --backend Headless "$apps/OtherProcessor/ProcessorApp.dll"
  expect "check: an application built for another processor: 1" 1 "application for another processor" -- clean wpf-nt check "$apps/OtherProcessor"
  expect "check: what would run instead" 1 "PlatformTarget=AnyCPU" -- clean wpf-nt check "$apps/OtherProcessor/ProcessorApp.dll"
fi
expect "a text file: 126" 126 "is not a .NET assembly" -- clean wpf-nt run "$installed/README.md"
expect "an empty folder: 126" 126 "runtimeconfig.json" -- clean wpf-nt run "$home/.local/bin"
expect "no .NET runtime: 125, and what to install" 125 "dotnet-runtime-10.0" -- clean wpf-nt run --dotnet-root "$work/no-dotnet" "$probe/Win32CompatProbe.dll"
expect "no .NET runtime, the script alone: 125" 125 "need the .NET 10 runtime" -- "${limit[@]}" env -i HOME="$work/empty-home" PATH="/usr/bin:/bin" DOTNET_ROOT="$work/no-dotnet" /bin/sh "$installed/wpf-nt" --dotnet-root "$work/no-dotnet" --version
if [ "$(uname -s)" = Linux ]; then
  expect "no display: 125" 125 "no display" -- clean wpf-nt run "$probe/Win32CompatProbe.dll"
  expect "a display that does not answer (or no libX11): 125" 125 "" -- clean env DISPLAY=:98765 wpf-nt run "$probe/Win32CompatProbe.dll"
fi
expect "an unknown option: 2" 2 "unknown option" -- clean wpf-nt run --no-such-option "$probe"
expect "the bare form names run: 2" 2 "wpf-nt run" -- clean wpf-nt "$probe/Win32CompatProbe.dll"
expect "no application: 2" 2 "usage" -- clean wpf-nt

echo "== Windows Forms"
expect "--info: the add-on" 0 "add-on installed: WinForms-NT" -- clean wpf-nt --info
expect "WinFormsCompatProbe through the add-on" 0 "0 failed" -- clean wpf-nt run --backend Headless "$apps/WinFormsCompatProbe/WinFormsCompatProbe.dll"
expect "--no-winforms leaves the add-on out" 0 "Windows Forms         not installed" -- clean wpf-nt --no-winforms --info

if [ -n "$feed" ]; then
  echo "== the .NET tool IceTeaGroup.WPF-NT.Runner $version from $feed"
  tools="$work/tools"
  # The dotnet command takes a named mutex at its first run in a home folder (NuGet's migrations). .NET keeps those in
  # files under TMPDIR on macOS and under XDG_RUNTIME_DIR on Linux, and .NET 10.0.15 on macOS fails without TMPDIR
  # ("lstat("", ...) == -1"; docs/RUNNER.md, "Troubleshooting"): the environment of a login session has the user's
  # temporary folder there (short: the diagnostics socket goes there too, and a socket's path has 104 bytes at most).
  if [ "$(uname -s)" = Darwin ]; then
    temporary="TMPDIR=$(getconf DARWIN_USER_TEMP_DIR 2>/dev/null || echo /tmp/)"
  else
    mkdir -p "$work/run"; chmod 700 "$work/run"
    temporary="XDG_RUNTIME_DIR=$work/run"
  fi
  tool() { "${limit[@]}" env -i HOME="$home" PATH="$dotnetDir:/usr/bin:/bin" DOTNET_ROOT="$dotnetDir" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 NUGET_PACKAGES="$work/nuget" LANG=C.UTF-8 "$temporary" "$@"; }
  echo "     the environment of the dotnet command: $(tool env | sort | tr '\n' ' ')"
  expect "dotnet tool install IceTeaGroup.WPF-NT.Runner" 0 "was successfully installed" -- tool "$dotnet" tool install IceTeaGroup.WPF-NT.Runner --tool-path "$tools" --source "$feed" --version "$version"
  expect "tool: --version" 0 "wpf-nt $version (WPF NT desktop runtime $version" -- tool "$tools/wpf-nt" --version
  installedTool="$tools/.store/iceteagroup.wpf-nt.runner/$version/iceteagroup.wpf-nt.runner/$version/tools/net10.0/any"
  expect "tool: one package, not RID-specific" 0 "" -- sh -c "test -f '$installedTool/wpf-nt.dll' && ! grep -q RuntimeIdentifierPackages '$installedTool/DotnetToolSettings.xml'"
  expect "tool: the desktop runtime of $rid in the package" 0 "" -- test -f "$installedTool/desktop-runtime/$processor/${rid%%-*}/wpf-nt.json"
  expect "tool: --info, the runtime inside the tool" 0 "desktop-runtime/$processor ($rid)" -- tool "$tools/wpf-nt" --info
  toolRoot="$(tool "$tools/wpf-nt" --print-root 2>/dev/null | tail -n 1)"
  case "$rid" in osx-*) native=dylib ;; *) native=so ;; esac
  expect "tool: the private .NET root has the framework of $rid" 0 "" -- sh -c "grep -q 'Microsoft.WindowsDesktop.App.Runtime.$rid/' '$toolRoot'/shared/Microsoft.WindowsDesktop.App/*/Microsoft.WindowsDesktop.App.deps.json && ls '$toolRoot'/shared/Microsoft.WindowsDesktop.App/*/libwpfnt_win32compat.$native >/dev/null"
  expect "tool: the framework answers as 8.0.99 too" 0 "" -- sh -c "test -f '$toolRoot'/shared/Microsoft.WindowsDesktop.App/8.0.99/PresentationFramework.dll"
  expect "tool: Win32CompatProbe" 0 "0 failed" -- tool "$tools/wpf-nt" run --backend Headless "$probe/Win32CompatProbe.dll"
  expect "tool: ProcessLaunchProbe" 0 "0 failed" -- tool "$tools/wpf-nt" run --backend Headless "$apps/ProcessLaunchProbe"
  expect "tool: check" 0 "framework-dependent .NET application" -- tool "$tools/wpf-nt" check "$apps/ProcessLaunchProbe"
  expect "tool: a .NET Framework program: 126" 126 "is a .NET Framework application" -- tool "$tools/wpf-nt" run "$apps/NetFrameworkApp.exe"
  expect "tool: WinFormsCompatProbe through the tool's add-on" 0 "0 failed" -- tool "$tools/wpf-nt" run --backend Headless "$apps/WinFormsCompatProbe/WinFormsCompatProbe.dll"
  expect "dotnet tool uninstall" 0 "" -- tool "$dotnet" tool uninstall IceTeaGroup.WPF-NT.Runner --tool-path "$tools"
fi

echo "== uninstall"
expect "install.sh --uninstall" 0 "wpf-nt is uninstalled" -- clean "$installed/install.sh" --uninstall
expect "the installation is gone" 1 "" -- test -e "$installed"
expect "the command is gone" 1 "" -- test -e "$wpfnt"
expect "the private .NET roots are gone" 1 "" -- test -e "$home/.cache/wpf-nt"

echo "test-runner: $count checks, $failed failed"
exit "$failed"
