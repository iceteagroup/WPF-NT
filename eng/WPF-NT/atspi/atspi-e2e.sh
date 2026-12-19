#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# End-to-end check of WPF NT's AT-SPI2 bridge (docs/ACCESSIBILITY.md) with the real accessibility stack: a private
# session bus, at-spi-bus-launcher (the accessibility bus and the registry), Xvfb, tests/WPF-NT/Apps/HelloWindow on
# the SDL backend, and eng/WPF-NT/atspi/atspi-check.py (pyatspi, as Orca and accerciser) reading and driving it.
#
# Needs: dbus-daemon, at-spi2-core (at-spi-bus-launcher, at-spi2-registryd), python3-pyatspi, Xvfb, SDL3
# (eng/WPF-NT/build-sdl3.sh). On Ubuntu: apt-get install dbus at-spi2-core python3-pyatspi xvfb.
# Usage: eng/WPF-NT/atspi/atspi-e2e.sh [HelloWindow output directory]
set -euo pipefail
root="$(cd "$(dirname "$0")/../../.." && pwd)"
app="${1:-$root/artifacts/bin/HelloWindow/x64/Debug/net10.0}"
python="${PYTHON:-}"
if [ -z "$python" ]; then
  for p in /usr/bin/python3 /usr/bin/python3.12 python3; do
    if "$p" -c "import pyatspi" 2>/dev/null; then python="$p"; break; fi
  done
fi
[ -n "$python" ] || { echo "atspi-e2e: no python with pyatspi (apt-get install python3-pyatspi)"; exit 2; }
launcher=/usr/libexec/at-spi-bus-launcher
[ -x "$launcher" ] || launcher=/usr/lib/at-spi2-core/at-spi-bus-launcher
[ -x "$launcher" ] || { echo "atspi-e2e: at-spi-bus-launcher not found (apt-get install at-spi2-core)"; exit 2; }
[ -f "$app/HelloWindow.dll" ] || { echo "atspi-e2e: build tests/WPF-NT/Apps/HelloWindow first ($app)"; exit 2; }

work="$(mktemp -d)"
pids=()
cleanup() { for p in "${pids[@]}"; do kill "$p" 2>/dev/null || true; done; rm -rf "$work"; }
trap cleanup EXIT

display=":$((90 + RANDOM % 9))"
Xvfb "$display" -screen 0 1280x800x24 -nolisten tcp >/dev/null 2>&1 &
pids+=($!)
export DISPLAY="$display"
for _ in $(seq 100); do [ -e "/tmp/.X11-unix/X${display#:}" ] && break; sleep 0.1; done

eval "$(dbus-daemon --session --fork --print-address=1 --print-pid=1 | { read -r address; read -r pid; echo "export DBUS_SESSION_BUS_ADDRESS='$address'; DBUS_PID=$pid"; })"
pids+=("$DBUS_PID")
unset AT_SPI_BUS_ADDRESS
"$launcher" --launch-immediately >/dev/null 2>&1 &
pids+=($!)
for _ in $(seq 50); do
  dbus-send --session --print-reply --dest=org.a11y.Bus /org/a11y/bus org.a11y.Bus.GetAddress >/dev/null 2>&1 && break
  sleep 0.1
done

WPFNT_ACCESSIBILITY_TRACE=1 dotnet "$app/HelloWindow.dll" --exit-after 60000 >"$work/app.log" 2>&1 &
app_pid=$!
pids+=("$app_pid")

status=0
"$python" "$root/eng/WPF-NT/atspi/atspi-check.py" HelloWindow || status=$?
echo "--- application log"
grep -v "^$" "$work/app.log" | head -40 || true
exit $status
