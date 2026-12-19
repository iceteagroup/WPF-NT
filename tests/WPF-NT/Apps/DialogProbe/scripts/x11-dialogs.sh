#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Drives DialogProbe's dialogs on the X11 backend with real input (xdotool, XTest) under Xvfb and openbox, in a D-Bus
# session with xdg-desktop-portal and its GTK backend (apt: xvfb openbox xdotool imagemagick dbus xdg-desktop-portal
# xdg-desktop-portal-gtk):
#   portal: the open, save and folder dialogs are GTK's file chooser through org.freedesktop.portal.FileChooser;
#   wpf:    WPFNT_DIALOGS=Nt, WPF NT's own message box and file dialog drawn by WPF;
#   the message box is WPF NT's own in both (the portal has none).
# Screenshots go to <out>/x11-*.png; PASS/FAIL lines are printed, the exit code is the number of failures.
#
# Usage: x11-dialogs.sh <DialogProbe output folder> <out folder>
set -u
probe_dir=$(cd "$1" && pwd)
out=$(mkdir -p "$2" && cd "$2" && pwd)
display=:${DISPLAY_NUMBER:-97}
failures=0
work=$(mktemp -d)
mkdir -p "$work/docs/Sub"
printf 'one' > "$work/docs/alpha.txt"
printf 'two' > "$work/docs/beta.txt"
printf 'png' > "$work/docs/gamma.png"

check() { # name condition-result detail
  if [ "$2" = 0 ]; then echo "PASS $1 $3"; else echo "FAIL $1 $3"; failures=$((failures + 1)); fi
}

if [ -z "${WPFNT_IN_SESSION:-}" ]; then
  Xvfb "$display" -screen 0 1280x800x24 -nolisten tcp >/dev/null 2>&1 &
  xvfb=$!
  sleep 1
  DISPLAY=$display openbox >/dev/null 2>&1 &
  sleep 1
  DISPLAY=$display XDG_CURRENT_DESKTOP=GNOME WPFNT_IN_SESSION=1 GTK_THEME=Adwaita NO_AT_BRIDGE=1 \
    dbus-run-session -- "$0" "$1" "$2"
  status=$?
  kill $xvfb 2>/dev/null
  rm -rf "$work"
  exit $status
fi

probe() { # mode [folder] [name] ; runs in the background, output in $work/out.txt
  rm -f "$work/out.txt"
  (cd "$work" && WPFNT_PLATFORM=X11 dotnet "$probe_dir/DialogProbe.dll" "$@" > "$work/out.txt" 2>&1) &
  probe_pid=$!
}

wait_window() { # name-regex timeout-seconds -> prints the window id
  for _ in $(seq 1 $(($2 * 4))); do
    id=$(xdotool search --onlyvisible --name "$1" 2>/dev/null | tail -1)
    if [ -n "$id" ]; then echo "$id"; return 0; fi
    sleep 0.25
  done
  return 1
}

finish() { # waits for the probe to exit
  for _ in $(seq 1 60); do kill -0 $probe_pid 2>/dev/null || break; sleep 0.25; done
  kill $probe_pid 2>/dev/null
  cat "$work/out.txt"
}

shot() { import -window root "$out/x11-$1.png" 2>/dev/null; }

# --- Message box (WPF NT's own on Linux): Escape is Cancel, a click on No answers No. --------------------------------
probe messagebox
id=$(wait_window '^DialogProbe$' 30)
check messagebox.shown $? "window $id"
sleep 1.5
shot messagebox
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool key n; sleep 0.5
# The access key N is No.
result=$(finish)
echo "$result" | grep -q 'RESULT=No'; check messagebox.answer $? "$(echo "$result" | grep -E 'RESULT|TICKS' | tr '\n' ' ')"
ticks=$(echo "$result" | sed -n 's/^TICKS=//p'); [ "${ticks:-0}" -gt 5 ]; check messagebox.dispatcher-runs $? "ticks=$ticks"

# --- Portal: open two files. -----------------------------------------------------------------------------------------
probe open "$work/docs"
id=$(wait_window '^Open notes$' 40)
check portal.open.shown $? "window $id"
sleep 2
shot portal-open
# GTK's chooser: type a location (Ctrl+L) to pick a file.
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool key --window "$id" ctrl+l; sleep 0.3
xdotool type --delay 30 "$work/docs/alpha.txt"; sleep 0.3
xdotool key Return; sleep 1
result=$(finish)
echo "$result" | grep -q "FILES=$work/docs/alpha.txt"; check portal.open.result $? "$(echo "$result" | grep -E 'PLATFORM|RESULT|FILES|FILTER|TICKS|ERROR' | tr '\n' ' ')"

# --- Portal: save (the name is proposed; Enter saves; GTK confirms overwrites). --------------------------------------
probe save "$work/docs" report
id=$(wait_window '^Save notes$' 40)
check portal.save.shown $? "window $id"
sleep 2
shot portal-save
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool key Return; sleep 1
result=$(finish)
echo "$result" | grep -q "FILES=$work/docs/report.txt"; check portal.save.result $? "$(echo "$result" | grep -E 'RESULT|FILES|ERROR' | tr '\n' ' ')"
[ "$(cat "$work/docs/report.txt" 2>/dev/null)" = "saved by DialogProbe" ]; check portal.save.written $? ""

# --- Portal: folder. -------------------------------------------------------------------------------------------------
probe folder "$work/docs"
id=$(wait_window '^Pick a folder$' 40)
check portal.folder.shown $? "window $id"
sleep 2
shot portal-folder
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool key ctrl+l; sleep 0.3
xdotool type --delay 30 "$work/docs/Sub/"; sleep 0.3
xdotool key Return; sleep 1
result=$(finish)
echo "$result" | grep -q "FILES=$work/docs/Sub"; check portal.folder.result $? "$(echo "$result" | grep -E 'RESULT|FILES|ERROR' | tr '\n' ' ')"

# --- Portal: cancel with Escape. -------------------------------------------------------------------------------------
probe open "$work/docs"
id=$(wait_window '^Open notes$' 40)
sleep 1.5
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool key Escape; sleep 1
result=$(finish)
echo "$result" | grep -q "RESULT=False"; check portal.cancel $? "$(echo "$result" | grep -E 'RESULT|ERROR' | tr '\n' ' ')"

# --- WPF NT's own file dialog (WPFNT_DIALOGS=Nt). ---------------------------------------------------------------------
export WPFNT_DIALOGS=Nt
probe open "$work/docs"
id=$(wait_window '^Open notes$' 30)
check wpf.open.shown $? "window $id"
sleep 1.5
shot wpf-open
xdotool windowactivate --sync "$id" 2>/dev/null
xdotool type --delay 30 '"alpha.txt" "beta.txt"'; sleep 0.3
xdotool key Return; sleep 1
result=$(finish)
echo "$result" | grep -q "FILES=$work/docs/alpha.txt|$work/docs/beta.txt"; check wpf.open.result $? "$(echo "$result" | grep -E 'RESULT|FILES|FILTER|TICKS|ERROR' | tr '\n' ' ')"

probe save "$work/docs" alpha
id=$(wait_window '^Save notes$' 30)
check wpf.save.shown $? "window $id"
sleep 1.5
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool key Return; sleep 1.5
# alpha.txt exists: WPF asks before replacing it (its own message box); Y answers Yes.
mid=$(wait_window '^Save notes$|^Confirm Save As$|^$' 5)
shot wpf-overwrite
xdotool key y; sleep 1
result=$(finish)
echo "$result" | grep -q "FILES=$work/docs/alpha.txt"; check wpf.save.overwrite $? "$(echo "$result" | grep -E 'RESULT|FILES|ERROR' | tr '\n' ' ')"

probe folder "$work/docs"
id=$(wait_window '^Pick a folder$' 30)
sleep 1.5
shot wpf-folder
xdotool windowactivate --sync "$id" 2>/dev/null; xdotool type --delay 30 'Sub'; xdotool key Return; sleep 1
result=$(finish)
echo "$result" | grep -q "FILES=$work/docs/Sub"; check wpf.folder.result $? "$(echo "$result" | grep -E 'RESULT|FILES|ERROR' | tr '\n' ' ')"

echo "failures: $failures"
exit $failures
