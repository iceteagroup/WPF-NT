#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# The end-to-end tests of the remote backend and wpf-nt serve (docs/REMOTE.md), in headless Chromium (Playwright).
# The applications are served by the runner (src/Microsoft.DotNet.Wpf/src/WpfNt.Runner) as they are, and checked from
# the server side through their MCP (wpf-nt mcp; WPF_NT_MCP names each session's application):
#
#   1. samples/NorthwindDashboard: the main window is the page, with the application's pixels; a click in the page
#      clicks a navigation button, the keyboard reaches a text box; a reload returns to the same instance, with its
#      state; the end of the application is the page's end (e2e.js);
#   2. closing the tab ends the application, a reload does not (leave.js);
#   3. the key of the session: signed messages, another browser and a replay refused, the HTTPS message of an insecure
#      page (keys.js);
#   4. serve's hello rule: a WebSocket that names no session starts a process only for a valid hello (a silent one is
#      closed after 10 s with 1008, an unsigned one with the application's 4401); a page and its reload are one
#      session; serve survives garbage and a killed session (hello.js);
#   5. samples/RelayCrm under a mount of several applications (--app): the root lists them, a click in the page answers
#      its sign-in dialog and opens its contacts, typing in the page types in their search box; at an iPhone 13's size
#      the sign-in dialog fits the page and shows its pixels, also after a quick narrower-and-back (features.js);
#   6. local scrolling (tests/remote/apps/RemoteProbe, a page with a list inside it) behind a link of 100 ms each way,
#      in iPhone and Pixel emulation: a slow drag follows the finger and never goes backwards, a fling goes on after
#      the lift as far as the finger's speed gives and ends on the server's position, a fling on the list moves the
#      list, a wheel notch moves the page before the server answers (scroll.js);
#      Then lists and grids (tests/remote/apps/ScrollProbe) behind the same link: a page, lists by items and by pixels, a
#      list with columns, a grid, items of different heights, text boxes, lists with groups, a tree and the WpfNt.Modern
#      controls that scroll themselves (a timeline, a schedule, a chart, a board) move in the page before the server
#      answers, and end where it does (lists.js: WinForms-NT's tests/remote/scroll.js);
#   7. the browser API in a remote session (RemoteProbe's "Probe the browser"): Browser.Info, EvalAsync, Storage, Download,
#      and every module of Device the page implements (preferences, links, a file downloaded, the share sheet, vibration,
#      the location, the composers, dialer and map as links), compared with the page's own answers (browser.js);
#   8. an unmodified Windows build (tests/remote/apps/WindowsBuild, net10.0-windows, compiled with Microsoft's reference
#      assemblies, EnableWindowsTargeting, without this repository's Directory.Build.*): served on the WPF NT desktop runtime
#      through wpf-nt run, it renders, takes a click and typing, and a reload returns to it (compat.js);
#   9. ILSpy, the official Windows release (net10.0-windows) as deploy/Dockerfile serves it: on the desktop runtime with
#      the Windows Forms add-on, it shows its assembly list, a click expands the tree, its search finds StringBuilder and
#      shows its decompiled C#, File > Open loads an assembly (ilspy.js). Skipped without the download (ILSPY_DIR,
#      default artifacts/ilspy: the unzipped ILSpy_binaries_<version>-x64.zip of deploy/Dockerfile) or without the
#      add-on in the runtime (make-desktop-runtime.sh makes it from the WinForms-NT package).
#  10. the soft keyboard behind a link of 150 ms each way, in iPhone emulation (samples/NorthwindDashboard): a first tap on
#      the search button gives the page's input its focus in touchend, and the palette's box opens the keyboard by the
#      input's inputmode only; the palette resized while one types never shows blank, and closing it blurs the input; a
#      quick tap on a text box focuses the page's input for the keyboard in the lift's handler, before the server's
#      answer, and a close the server decided before it saw a tap does not close it (keyboard.js).
#  11. touch (tests/remote/apps/TouchProbe, docs/TOUCH.md), in iPhone emulation with CDP touch events: a tap clicks with
#      the touch stylus device on its mouse events, two fingers send Ctrl+wheel notches only to the element that zooms
#      (also after the first finger began a pan), WPF's ManipulationDelta.Scale on an element with
#      IsManipulationEnabled, nothing scrolls under a pinch, Safari's own pinch is cancelled (touch.js).
#
#   tests/remote/run.sh [step...]      (steps: northwind leave keys hello features scroll lists browser compat ilspy
#                                       keyboard touch; default: all)
#
# Needs Node.js with Playwright and Chromium (NODE_PATH: where Playwright is, default the global modules) and the .NET
# SDK (DOTNET, default the repository's .dotnet/dotnet, else dotnet). The compat step needs the desktop runtime:
# WPFNT_RUNTIME, else artifacts/desktop-runtime/<rid>, made when missing (eng/WPF-NT/make-desktop-runtime.sh, 10 to 20
# minutes the first time). Screenshots and logs: artifacts/remote.
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
dotnet="${DOTNET:-$root/.dotnet/dotnet}"
[ -x "$dotnet" ] || dotnet="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"
[ -x "$dotnet" ] || { echo "run.sh: no .NET SDK (DOTNET=<path of dotnet>)" >&2; exit 1; }
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export NODE_PATH="${NODE_PATH:-$(npm root -g)}"
platform="${WPFNT_BUILD_PLATFORM:-x64}"
results="$root/artifacts/remote"
steps=("$@")
[ ${#steps[@]} -eq 0 ] && steps=(northwind leave keys hello features scroll lists browser compat ilspy keyboard touch)
wants() { [[ " ${steps[*]} " == *" $1 "* ]]; }
rm -rf "$results"
mkdir -p "$results"

build() {
  if ! "$dotnet" build "$@" -nologo -v q -clp:NoSummary > "$results/build.log" 2>&1; then
    grep -E ": error " "$results/build.log" | sort -u | head -20
    echo "FAILED: dotnet build $*"
    exit 1
  fi
}

echo "== build"
build "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Runner" -c Release -p:Platform="$platform"
build "$root/samples/NorthwindDashboard" -c Release -p:Platform="$platform"
build "$root/samples/RelayCrm" -c Release -p:Platform="$platform"
runner=("$dotnet" "$root/artifacts/bin/WpfNt.Runner/$platform/Release/net10.0/wpf-nt.dll")
northwind="$root/artifacts/bin/NorthwindDashboard/$platform/Release/net10.0/NorthwindDashboard.dll"
crm="$root/artifacts/bin/RelayCrm/$platform/Release/net10.0/RelayCrm.dll"
if wants scroll || wants browser; then
  build "$here/apps/RemoteProbe" -c Release -p:Platform="$platform"
fi
probe="$root/artifacts/bin/RemoteProbe/$platform/Release/net10.0/RemoteProbe.dll"
if wants lists; then
  build "$here/apps/ScrollProbe" -c Release -p:Platform="$platform"
fi
if wants touch; then
  build "$here/apps/TouchProbe" -c Release -p:Platform="$platform"
fi
touchProbe="$root/artifacts/bin/TouchProbe/$platform/Release/net10.0/TouchProbe.dll"

if wants compat || wants ilspy; then
  # The desktop runtime of this machine, with the remote backend in its framework.
  case "$(uname -m)" in aarch64|arm64) rid=linux-arm64 ;; *) rid=linux-x64 ;; esac
  [ "$(uname -s)" = Darwin ] && rid="osx-${rid#linux-}"
  runtime="${WPFNT_RUNTIME:-$root/artifacts/desktop-runtime/$rid}"
  if ! ls "$runtime"/shared/Microsoft.WindowsDesktop.App/*/WpfNt.Platform.Remote.dll > /dev/null 2>&1; then
    echo "   the desktop runtime ($runtime; eng/WPF-NT/make-desktop-runtime.sh)"
    if ! DOTNET="$dotnet" PATH="$(dirname "$dotnet"):$PATH" "$root/eng/WPF-NT/make-desktop-runtime.sh" --rid "$rid" --no-winforms --no-archive > "$results/desktop-runtime.log" 2>&1; then
      tail -20 "$results/desktop-runtime.log"
      echo "FAILED: the desktop runtime"
      exit 1
    fi
  fi
fi

if wants compat; then
  # A Windows build (tests/remote/apps/WindowsBuild: not built against WPF NT, the repository's Directory.Build.* are not
  # imported), with Microsoft's WPF reference assemblies and the Windows apphost.
  if ! "$dotnet" build "$here/apps/WindowsBuild" -c Release -nologo -v q -clp:NoSummary > "$results/build-windows.log" 2>&1; then
    grep -E ": error " "$results/build-windows.log" | sort -u | head -20
    echo "FAILED: the Windows build does not build"
    exit 1
  fi
  windowsBuild="$root/artifacts/bin/WindowsBuild/Release/net10.0-windows/win-x64/WindowsBuild.exe"
fi

# A private MCP registry: the applications started by serve inherit it (WPF_NT_MCP turns MCP on and names them).
export WPF_NT_MCP_DIR="$results/mcp-registry"
unset WPF_NT_MCP_READONLY WPF_NT_MCP_BRIDGE
status=0
serve=""
trap '[ -n "$serve" ] && kill $serve 2>/dev/null; wait 2>/dev/null' EXIT

# start <log> [options and application...]: wpf-nt serve on a free port, in the background; sets $port and $serve.
start() {
  local log="$1"
  shift
  [ -n "$serve" ] && { kill $serve 2>/dev/null; wait $serve 2>/dev/null; }
  port=$((20000 + RANDOM % 20000))
  "${runner[@]}" serve --port "$port" "$@" > "$log" 2>&1 &
  serve=$!
  for _ in $(seq 1 100); do
    grep -q " at http" "$log" && return 0
    kill -0 $serve 2>/dev/null || break
    sleep 0.1
  done
  cat "$log"
  echo "FAILED: wpf-nt serve did not start"
  status=1
  return 1
}

if wants northwind; then
  echo "== Northwind"
  if WPF_NT_MCP=Northwind start "$results/serve.log" "$northwind"; then
    node "$here/e2e.js" "http://127.0.0.1:$port/" "$results" Northwind "${runner[@]}" || status=1
    cat "$results/serve.log"
    grep -q "ended (exit code 0" "$results/serve.log" || { echo "FAILED: the session did not end with exit code 0"; status=1; }
  fi
fi

if wants leave; then
  echo "== closing the tab, reloading it"
  if start "$results/serve-leave.log" --leave 3 "$northwind"; then
    node "$here/leave.js" "http://127.0.0.1:$port/" "$results/serve-leave.log" 3 900 400 || status=1
    cat "$results/serve-leave.log"
  fi
fi

if wants keys; then
  echo "== the key of the session"
  if start "$results/serve-keys.log" --host 0.0.0.0 --insecure "$northwind"; then
    node "$here/keys.js" "http://127.0.0.1:$port/" "$results/serve-keys.log" || status=1
    cat "$results/serve-keys.log"
  fi
fi

if wants hello; then
  echo "== no process until a page's hello"
  if start "$results/serve-hello.log" --max-sessions 2 "$northwind"; then
    node "$here/hello.js" "http://127.0.0.1:$port/" "$results/serve-hello.log" "$serve" || status=1
    cat "$results/serve-hello.log"
  fi
fi

if wants features; then
  echo "== Relay CRM under a path of several applications"
  if WPF_NT_MCP=RelayCrm start "$results/serve-features.log" --app /northwind="$northwind" --app /relaycrm="$crm"; then
    node "$here/features.js" "http://127.0.0.1:$port/" "$results" RelayCrm "${runner[@]}" || status=1
    cat "$results/serve-features.log"
  fi
fi

if wants scroll; then
  echo "== local scrolling behind a slow link"
  if WPF_NT_MCP=Probe start "$results/serve-scroll.log" --leave 1 "$probe"; then
    node "$here/scroll.js" "http://127.0.0.1:$port/" "$results" Probe "${runner[@]}" || status=1
    tail -20 "$results/serve-scroll.log"
  fi
fi

if wants lists; then
  echo "== local scrolling of lists and grids behind a slow link"
  if start "$results/serve-lists.log" --leave 1 "$root/artifacts/bin/ScrollProbe/$platform/Release/net10.0/ScrollProbe.dll"; then
    node "$here/lists.js" "http://127.0.0.1:$port/" "$results" __wpfntScroll page items pixels columns grid variable || status=1
    tail -20 "$results/serve-lists.log"
  fi
  if SCROLL_PROBE_SET=text start "$results/serve-lists-text.log" --leave 1 "$root/artifacts/bin/ScrollProbe/$platform/Release/net10.0/ScrollProbe.dll"; then
    node "$here/lists.js" "http://127.0.0.1:$port/" "$results" __wpfntScroll text rich field:field groups tree pixelgroups || status=1
    tail -20 "$results/serve-lists-text.log"
  fi
  if SCROLL_PROBE_SET=modern start "$results/serve-lists-modern.log" --leave 1 "$root/artifacts/bin/ScrollProbe/$platform/Release/net10.0/ScrollProbe.dll"; then
    node "$here/lists.js" "http://127.0.0.1:$port/" "$results" __wpfntScroll timeline scheduler gantt chart heatmap:turns board:finger lane || status=1
    tail -20 "$results/serve-lists-modern.log"
  fi
fi

if wants browser; then
  echo "== the browser API"
  if WPF_NT_MCP=Probe start "$results/serve-browser.log" --leave 1 --app /probe="$probe"; then
    node "$here/browser.js" "http://127.0.0.1:$port/probe/" "$results" Probe "${runner[@]}" || status=1
    tail -20 "$results/serve-browser.log"
  fi
fi

if wants keyboard; then
  echo "== the soft keyboard on a tap behind a slow link"
  if WPF_NT_MCP=Northwind start "$results/serve-keyboard.log" --leave 1 "$northwind"; then
    node "$here/keyboard.js" "http://127.0.0.1:$port/" "$results" Northwind "${runner[@]}" || status=1
    tail -20 "$results/serve-keyboard.log"
  fi
fi

if wants compat; then
  echo "== an unmodified Windows build (WindowsBuild.exe, net10.0-windows)"
  profile="$results/profile-WindowsBuild"
  mkdir -p "$profile"
  if XDG_DATA_HOME="$profile" XDG_CONFIG_HOME="$profile" WPF_NT_MCP=WindowsBuild start "$results/serve-compat.log" --runtime "$runtime" "$windowsBuild"; then
    node "$here/compat.js" "http://127.0.0.1:$port/" "$results" WindowsBuild "${runner[@]}" || status=1
    cat "$results/serve-compat.log"
    grep -q "ended (exit code 0" "$results/serve-compat.log" || { echo "FAILED: the session did not end with exit code 0"; status=1; }
  fi
fi

if wants ilspy; then
  echo "== ILSpy, the official Windows release"
  ilspy="${ILSPY_DIR:-$root/artifacts/ilspy}"
  if [ ! -f "$ilspy/ILSpy.dll" ]; then
    echo "   skipped: no ILSpy in $ilspy (ILSPY_DIR; the release of deploy/Dockerfile, unzipped)"
  elif ! ls -d "$runtime"/addons/winforms > /dev/null 2>&1; then
    echo "   skipped: the desktop runtime has no Windows Forms add-on ($runtime/addons/winforms), which ILSpy needs"
  else
    # A profile of its own; its settings allow several instances, as in deploy/Dockerfile.
    profile="$results/profile-ILSpy"
    mkdir -p "$profile/ICSharpCode"
    printf '<?xml version="1.0" encoding="utf-8"?>\n<ILSpy>\n  <MiscSettings AllowMultipleInstances="true" />\n</ILSpy>\n' > "$profile/ICSharpCode/ILSpy.xml"
    if XDG_DATA_HOME="$profile" XDG_CONFIG_HOME="$profile" WPF_NT_MCP=ILSpy start "$results/serve-ilspy.log" --runtime "$runtime" --app /ilspy="$ilspy/ILSpy.dll"; then
      node "$here/ilspy.js" "http://127.0.0.1:$port/ilspy/" "$results" ILSpy "$ilspy" "${runner[@]}" || status=1
      cat "$results/serve-ilspy.log"
    fi
  fi
fi

if wants touch; then
  echo "== touch: taps, pinches, manipulations"
  if WPF_NT_MCP=TouchProbe start "$results/serve-touch.log" --leave 1 "$touchProbe"; then
    node "$here/touch.js" "http://127.0.0.1:$port/" "$results" TouchProbe "${runner[@]}" || status=1
    tail -20 "$results/serve-touch.log"
  fi
fi

[ $status -eq 0 ] && echo "== passed" || echo "== FAILED"
exit $status
