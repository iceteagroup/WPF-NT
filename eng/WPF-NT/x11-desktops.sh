#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Runs tests/WPF-NT/Apps/HelloWindow/scripts/x11-probe.py on the native X11 backend under real desktop sessions on Xvfb:
# Xfce (xfwm4 + xfce4-panel + xfsettingsd), KDE's KWin (kwin_x11, Breeze decorations, compositing), GNOME's Mutter
# (mutter --x11, compositing) and openbox; then HiDPI (Xft.dpi 144 through the resource database, Xft/DPI 192 through
# XSETTINGS), two RandR monitors (xrandr --setmonitor) and the IBus and Fcitx 5 input methods with a Pinyin engine;
# whole-window opacity (_NET_WM_WINDOW_OPACITY, Motion's window-open and window-close) under compositing window managers
# (xfwm4 with its compositor, KWin, Mutter, openbox with picom when installed) and openbox alone, also on SDL3.
# Screenshots and results go to artifacts/x11-desktops/<run>/.
#
# Usage: eng/WPF-NT/x11-desktops.sh [Release|Debug] [desktops|hidpi|monitors|ime|opacity|all] [X11|Sdl]
# HELLO_DIR and NORTHWIND_DIR name the applications' output folders when they are elsewhere (CI's Platform=x64 builds).
# Needs (Ubuntu 24.04): xvfb xserver-xephyr openbox xfwm4 xfce4-panel xfce4-settings kwin-x11 kwin-style-breeze mutter dbus-x11
#   x11-xserver-utils xsettingsd ibus ibus-pinyin fcitx5 fcitx5-chinese-addons xdotool x11-utils xclip wmctrl imagemagick
#   fonts-wqy-zenhei (or another CJK font), picom (optional); HelloWindow and NorthwindDashboard built in that configuration.
set -uo pipefail
config="${1:-Release}"
what="${2:-all}"
platform="${3:-X11}"
root="$(cd "$(dirname "$0")/../.." && pwd)"
hello="${HELLO_DIR:-$root/artifacts/bin/HelloWindow/$config/net10.0}"
northwind="${NORTHWIND_DIR:-$root/artifacts/bin/NorthwindDashboard/$config/net10.0}"
probe="$root/tests/WPF-NT/Apps/HelloWindow/scripts/x11-probe.py"
out="$root/artifacts/x11-desktops"
failed=0
pids=()

cleanup() { kill "${pids[@]}" 2>/dev/null; }
trap cleanup EXIT

# session <display> <wm> <WxH>: Xvfb, a D-Bus session bus and the window manager (exported for the probe).
session() {
  local d="$1" wm="$2" size="$3"
  while [ -e "/tmp/.X$d-lock" ]; do d=$((d + 1)); done
  n=$d
  Xvfb ":$d" -screen 0 "${size}x24" -nolisten tcp >/dev/null 2>&1 &
  pids+=($!)
  export DISPLAY=":$d"
  for _ in $(seq 50); do xdpyinfo >/dev/null 2>&1 && break; sleep 0.1; done
  eval "$(dbus-launch --sh-syntax)"
  pids+=("$DBUS_SESSION_BUS_PID")
  case "$wm" in
    openbox) openbox >/dev/null 2>&1 & pids+=($!) ;;
    xfce-compositor) xfwm4 --compositor=on >/dev/null 2>&1 & pids+=($!) ;;
    openbox-picom) openbox >/dev/null 2>&1 & pids+=($!); sleep 1; picom --backend xrender >/dev/null 2>&1 & pids+=($!) ;;
    xfce) xfsettingsd >/dev/null 2>&1 & pids+=($!); xfwm4 >/dev/null 2>&1 & pids+=($!); sleep 1; xfce4-panel >/dev/null 2>&1 & pids+=($!) ;;
    kwin) QT_QPA_PLATFORM=xcb kwin_x11 --replace >/dev/null 2>&1 & pids+=($!) ;;
    mutter) mutter --x11 --replace >/dev/null 2>&1 & pids+=($!) ;;
  esac
  sleep 4
}

run() {
  local name="$1"; shift
  echo "== $name"
  python3 "$probe" --platform "$platform" --hello "$hello" --out "$out/$name" "$@" || failed=$((failed + 1))
}

n=130
if [[ "$what" == desktops || "$what" == all ]]; then
  for wm in openbox xfce kwin mutter; do
    n=$((n + 1)); session "$n" "$wm" 1280x800
    run "$wm-all" --part all --northwind "$northwind"
    run "$wm-desktop" --part desktop
    cleanup; pids=()
  done
fi

if [[ "$what" == hidpi || "$what" == all ]]; then
  n=$((n + 1)); session "$n" openbox 1600x1000
  echo "Xft.dpi: 144" | xrdb -merge
  run "hidpi-144-xrdb" --part desktop --expect-scale 1.5
  run "hidpi-144-xrdb-all" --part all --northwind "$northwind" --expect-scale 1.5
  cleanup; pids=()
  n=$((n + 1)); session "$n" openbox 1920x1200
  mkdir -p "$out"; printf 'Xft/DPI 196608\n' > "$out/xsettingsd.conf"
  xsettingsd -c "$out/xsettingsd.conf" >/dev/null 2>&1 & pids+=($!)
  sleep 2
  run "hidpi-192-xsettings" --part desktop --expect-scale 2
  # Changed while the application runs: the scale reaches it (Window.DpiChanged).
  run "hidpi-192-to-144-xsettings" --part dpichange --expect-scale 2 --dpi-change-conf "$out/xsettingsd.conf"
  cleanup; pids=()
fi

if [[ "$what" == monitors || "$what" == all ]]; then
  # Two RandR monitors on Xvfb (openbox follows them when they exist before it maximizes).
  n=$((n + 1)); session "$n" openbox 2560x1024
  xrandr --setmonitor '*LEFT' 1280/338x1024/270+0+0 screen
  xrandr --setmonitor RIGHT 1280/338x1024/270+1280+0 none
  sleep 2
  run "monitors-randr-right" --part desktop --position 1500,120
  cleanup; pids=()
  # Xephyr with two Xinerama screens inside Xvfb: openbox maximizes to each of them.
  n=$((n + 1)); session "$n" none 2600x1100
  Xephyr ":$((n + 50))" -screen 1280x1000 -screen 1280x1000 +xinerama -nolisten tcp >/dev/null 2>&1 & pids+=($!)
  sleep 3
  export DISPLAY=":$((n + 50))"
  openbox >/dev/null 2>&1 & pids+=($!)
  sleep 3
  # On the right monitor from the start; then moved from the left one to the right one.
  run "monitors-xinerama-right" --part desktop --position 1500,120
  run "monitors-xinerama-move" --part desktop --move-to 1500,100
  cleanup; pids=()
fi

if [[ "$what" == ime || "$what" == all ]]; then
  n=$((n + 1)); session "$n" openbox 1280x800
  ibus-daemon --xim --daemonize --replace; sleep 4; ibus engine pinyin
  XMODIFIERS=@im=ibus run "ime-ibus-pinyin" --part ime
  ibus exit 2>/dev/null
  cleanup; pids=()
  n=$((n + 1)); session "$n" openbox 1280x800
  # Pinyin active by default (Fcitx 5's XIM frontend is over-the-spot unless xim.conf has UseOnTheSpot=True).
  conf="$out/fcitx5-home/.config/fcitx5"; mkdir -p "$conf"
  printf '[Groups/0]\nName=Default\nDefault Layout=us\nDefaultIM=pinyin\n\n[Groups/0/Items/0]\nName=keyboard-us\nLayout=\n\n[Groups/0/Items/1]\nName=pinyin\nLayout=\n\n[GroupOrder]\n0=Default\n' > "$conf/profile"
  printf '[Behavior]\nActiveByDefault=True\nShareInputState=All\n' > "$conf/config"
  XDG_CONFIG_HOME="$out/fcitx5-home/.config" fcitx5 -d --replace >/dev/null 2>&1; sleep 5
  XMODIFIERS=@im=fcitx run "ime-fcitx5-pinyin" --part ime --ime-preedit window
  mkdir -p "$conf/conf"; printf 'UseOnTheSpot=True\n' > "$conf/conf/xim.conf"
  pkill -x fcitx5; sleep 1; XDG_CONFIG_HOME="$out/fcitx5-home/.config" fcitx5 -d >/dev/null 2>&1; sleep 5
  XMODIFIERS=@im=fcitx run "ime-fcitx5-pinyin-onthespot" --part ime
  pkill -x fcitx5
  cleanup; pids=()
fi

if [[ "$what" == opacity || "$what" == all ]]; then
  # The blend needs a compositing manager (_NET_WM_CM_S0); under openbox alone only the property is checked.
  wms="xfce-compositor kwin mutter openbox"
  command -v picom >/dev/null && wms="$wms openbox-picom"
  for wm in $wms; do
    n=$((n + 1)); session "$n" "$wm" 1280x800
    run "opacity-$wm" --part opacity
    # SDL_SetWindowOpacity sets the same property (the SDL3 backend on X11). SDL3 is not part of the build
    # (eng/WPF-NT/build-sdl3.sh): without the library (next to HelloWindow, WPFNT_SDL3 or the system's) the session
    # is skipped, not failed.
    if [[ "$platform" == X11 && "$wm" == kwin ]]; then
      echo "== opacity-$wm-sdl"
      if [[ -n "${WPFNT_SDL3:-}" && -f "${WPFNT_SDL3:-}" ]] || ls "$hello"/libSDL3.so* >/dev/null 2>&1 \
        || ldconfig -p 2>/dev/null | grep -q 'libSDL3\.so'; then
        python3 "$probe" --platform Sdl --hello "$hello" --out "$out/opacity-$wm-sdl" --part opacity || failed=$((failed + 1))
      else
        echo "SKIP opacity-$wm-sdl: no SDL3 library (not next to $hello, no WPFNT_SDL3, not installed)"
      fi
    fi
    cleanup; pids=()
  done
fi

echo "$failed run(s) with failed checks"
exit $((failed > 0))
