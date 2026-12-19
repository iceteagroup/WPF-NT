#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Drives the Northwind Dashboard's input test page (samples/NorthwindDashboard.Android/InputTestWindow.cs, and the nested
# scrolling page NestedScrollTestWindow.cs) on a running
# Android emulator with real input (adb shell input tap/swipe/text/keyevent, raw multi-touch events for pinch and
# double tap), checks what the app reports (WPFNT-TEST lines in logcat, the soft keyboard's insets, uiautomator dumps),
# and saves a screenshot per step. Used by the android-emulator job of .github/workflows/wpfnt-ci.yml.
#
# usage: eng/WPF-NT/android-input-test.sh APK OUT_DIR
# Writes OUT_DIR/*.png, OUT_DIR/*.xml (accessibility dumps), OUT_DIR/logcat.txt and OUT_DIR/results.txt; exits 1
# when a scenario failed.
set -uo pipefail
apk="$1"
out="$2"
here="$(cd "$(dirname "$0")" && pwd)"
pkg=org.wpfnt.northwind
mkdir -p "$out"
results="$out/results.txt"
: > "$results"
failed=0

say() { echo "[$(date +%H:%M:%S)] $*"; }
pass() { echo "PASS $1${2:+ - $2}" | tee -a "$results"; }
fail() { echo "FAIL $1${2:+ - $2}" | tee -a "$results"; failed=1; }
skip() { echo "SKIP $1${2:+ - $2}" | tee -a "$results"; }
known() { echo "KNOWN $1${2:+ - $2}" | tee -a "$results"; } # a documented limitation, not a failure
shot() { adb exec-out screencap -p > "$out/$1.png" 2>/dev/null || true; }
dump() { adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1; adb exec-out cat /sdcard/ui.xml > "$out/$1.xml" 2>/dev/null || true; }
# Every window (popups, the floating toolbar) where uiautomator supports it, else the active one.
dump_all() { adb shell uiautomator dump --windows /sdcard/ui.xml > /dev/null 2>&1 || adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1; adb exec-out cat /sdcard/ui.xml > "$out/$1.xml" 2>/dev/null || true; }

# The app's lines (Log.Info "WpfNt"), message only.
applog() { adb logcat -d -v raw -s WpfNt:V 2>/dev/null | tr -d '\r'; }
tests() { applog | grep '^WPFNT-TEST ' | sed 's/^WPFNT-TEST //'; }
mark() { tests | wc -l; }

# wait_for MARK REGEX [SECONDS]: a WPFNT-TEST line after MARK lines that matches; prints it.
wait_for() {
  local from=$1 regex=$2 limit=${3:-20} end line
  end=$((SECONDS + limit))
  while [ $SECONDS -le $end ]; do
    line="$(tests | tail -n +$((from + 1)) | grep -E -- "$regex" | tail -1)"
    if [ -n "$line" ]; then echo "$line"; return 0; fi
    sleep 0.5
  done
  return 1
}

# The soft keyboard's height from the platform's last insets line (device pixels; 0 when closed).
keyboard() { applog | grep 'insets:' | tail -1 | sed -n 's/.*keyboard PixelInsets {[^}]*Bottom = \([0-9]*\).*/\1/p'; }
wait_keyboard() { # open|closed [SECONDS]
  local want=$1 limit=${2:-15} end k
  end=$((SECONDS + limit))
  while [ $SECONDS -le $end ]; do
    k="$(keyboard)"; k=${k:-0}
    if { [ "$want" = open ] && [ "$k" -gt 0 ]; } || { [ "$want" = closed ] && [ "$k" -eq 0 ]; }; then return 0; fi
    sleep 0.5
  done
  return 1
}

# Element bounds from the page's last "bounds" lines: center NAME -> "x y".
center() { tests | grep "^bounds $1 " | tail -1 | awk '{printf "%d %d", ($3+$5)/2, ($4+$6)/2}'; }
bounds() { tests | grep "^bounds $1 " | tail -1 | cut -d' ' -f3-; }
tap() { adb shell input tap $1; }
scroll_offset() { tests | grep '^scroll ' | tail -1 | awk '{print $2}'; }

# A node of the last accessibility dump by its text or description: "x y" of its center.
node_center() { # FILE LABEL
  python3 - "$1" "$2" <<'PY'
import re, sys, xml.etree.ElementTree as ET
try:
    root = ET.parse(sys.argv[1]).getroot()
except Exception:
    sys.exit(0)
for n in root.iter('node'):
    if sys.argv[2] in (n.get('text'), n.get('content-desc'), n.get('hint'), n.get('resource-id')):
        l, t, r, b = map(int, re.findall(r'\d+', n.get('bounds')))
        print((l + r) // 2, (t + b) // 2)
        break
PY
}

launch() { # extras...
  adb shell am force-stop $pkg
  # A system dialog (an "isn't responding" one after a slow first boot) would cover the app.
  adb shell am broadcast -a android.intent.action.CLOSE_SYSTEM_DIALOGS > /dev/null 2>&1 || true
  adb logcat -c
  adb shell am start -W -n "$activity" "$@" > /dev/null
}

# A key of Gboard's English layout on a 1080x2400 portrait screen (the emulator's pixel_6 profile): "x y".
gboard_key() {
  local rows=("qwertyuiop" "asdfghjkl" "zxcvbnm") ys=(1714 1866 2024) x0=(58 112 218) r i
  if [ "$1" = " " ]; then echo "592 2178"; return; fi
  for r in 0 1 2; do
    i=$(awk -v s="${rows[$r]}" -v c="$1" 'BEGIN { print index(s, c) - 1 }')
    if [ "$i" -ge 0 ]; then echo "$(( ${x0[$r]} + i * 1074 / 10 )) ${ys[$r]}"; return; fi
  done
}

say "device: $(adb shell getprop ro.product.model | tr -d '\r'), API $(adb shell getprop ro.build.version.sdk | tr -d '\r')"
adb logcat -G 16M > /dev/null 2>&1 || true
adb shell settings put secure show_ime_with_hard_keyboard 1
adb shell settings put system accelerometer_rotation 0
adb shell settings put system user_rotation 0
adb shell setprop log.tag.WpfNt DEBUG
adb install -r -g "$apk" > /dev/null || { fail install; exit 1; }
activity="$(adb shell cmd package resolve-activity --brief $pkg | tr -d '\r' | tail -1)"
read -r screen_w screen_h < <(adb shell wm size | tr -d '\r' | tail -1 | sed 's/.*: //; s/x/ /')
density=$(adb shell wm density | tr -d '\r' | tail -1 | sed 's/.*: //')
scale=$(awk "BEGIN { print $density / 160 }")
say "activity $activity, screen ${screen_w}x${screen_h}, density $density (scale $scale)"
adb shell pm list packages | tr -d '\r' | grep -E 'talkback|inputmethod|keyboard' | sed 's/^/package: /'
adb shell ime list -s | tr -d '\r' | sed 's/^/ime: /'

# --- The input page ---------------------------------------------------------------------------------------------
launch --es test input
if ! wait_for 0 '^ready' 150 > /dev/null; then
  say "the input page did not report ready: launching again"
  adb logcat -d > "$out/logcat-first-launch.txt" 2>/dev/null; shot 00-first-launch
  launch --es test input
  if ! wait_for 0 '^ready' 150 > /dev/null; then
    fail launch "the input page did not report ready"
    adb logcat -d > "$out/logcat.txt"; shot launch-failed; exit 1
  fi
fi
sleep 2
shot 01-ready
# The window's default font: SystemFonts.MessageFontSize (9 points at 96 dpi: 12 units), whatever the screen's scale.
line="$(tests | grep '^ready' | tail -1)"
mf=$(echo "$line" | sed -n 's/.*message-font \([0-9.]*\).*/\1/p')
if [ -n "$mf" ] && awk "BEGIN { exit !($mf >= 11 && $mf <= 13) }"; then pass system-font "$line"; else fail system-font "$line"; fi
pid="$(adb shell pidof $pkg | tr -d '\r')"
tests | grep '^bounds' | sed 's/^/  /'

# Tap: a click on the button.
m=$(mark); tap "$(center Tap-me)"
if wait_for "$m" '^click 1$' > /dev/null; then pass tap "button clicked"; else fail tap "no click"; fi

# A tap on a text box focuses it and opens the soft keyboard.
m=$(mark); tap "$(center Input-box)"
if wait_for "$m" '^focus Input-box' > /dev/null; then pass focus "tap focused the text box"; else fail focus "text box not focused"; fi
if wait_keyboard open; then pass keyboard-show "soft keyboard open ($(keyboard) px)"; else fail keyboard-show "soft keyboard did not open"; fi
sleep 2; shot 02-keyboard-open

# Composition: taps on the soft keyboard's keys make Gboard compose the word (TextInputStart/Update, underlined in
# place), and the space commits it (TextInput).
if adb shell ime list -s | grep -q 'com.google.android.inputmethod.latin' && [ "$screen_w" = 1080 ] && [ "$screen_h" = 2400 ]; then
  m=$(mark)
  for k in t e s t; do tap "$(gboard_key $k)"; sleep 0.4; done
  sleep 1; shot 02b-composing
  if line=$(wait_for "$m" "^composition Input-box update '.*tes.*'" 5); then
    tap "$(gboard_key ' ')"
    if line2=$(wait_for "$m" "^composition Input-box text input '.*test.*'" 8); then
      pass composition "$line, then $line2"
    else
      fail composition "$line, not committed: $(tests | tail -n +$((m + 1)) | grep '^composition' | tail -2 | tr '\n' '|')"
    fi
  elif line=$(wait_for "$m" "^text Input-box '.*test'" 3); then
    # Newer Gboard builds commit each letter at once in an editor that shows the input method no text around the
    # caret (WPF NT keeps the text in WPF): typing works, but nothing is composed in place.
    pass soft-keys "$line"
    known composition "Gboard committed the letters one by one (no composing text): $(tests | tail -n +$((m + 1)) | grep '^composition' | tail -1)"
  else
    fail composition "no TextInputUpdate: $(tests | tail -n +$((m + 1)) | grep -E '^(composition|text)' | tail -3 | tr '\n' '|')"
  fi
  sleep 1; shot 02c-committed
else
  skip composition "not Gboard on a 1080x2400 screen"
fi

# Typing (key events from adb) into the focused box.
m=$(mark); adb shell input text 'hello'
if line=$(wait_for "$m" "^text Input-box '.*hello.*'"); then pass type "$line"; else fail type "typed text missing: $(tests | grep '^text' | tail -1)"; fi

# A tap on the empty area takes the focus from the text box and closes the soft keyboard (WpfNt.Input.UnfocusEditorOnTapOutside).
sleep 1
m=$(mark); tap "$(center Empty-area)"
if wait_for "$m" '^focus none' > /dev/null; then pass tap-outside-focus "focus cleared"; else fail tap-outside-focus "focus still $(tests | grep '^focus' | tail -1)"; fi
if wait_keyboard closed; then pass tap-outside-keyboard "soft keyboard closed"; else fail tap-outside-keyboard "soft keyboard still open ($(keyboard) px)"; fi
sleep 1; shot 03-tap-outside

# From one text box to the other: the keyboard stays open.
m=$(mark); tap "$(center Input-box)"; wait_for "$m" '^focus Input-box' > /dev/null; wait_keyboard open
m=$(mark); tap "$(center Second-box)"
if wait_for "$m" '^focus Second-box' > /dev/null && sleep 2 && wait_keyboard open 2; then pass focus-switch "second box focused, keyboard open"; else fail focus-switch "$(tests | grep '^focus' | tail -1), keyboard $(keyboard)"; fi

# Typing in the second box: committed text, and whether the input method composes (TextInputStart/Update).
m=$(mark); adb shell input text 'world'
if line=$(wait_for "$m" "^text Second-box '.*world.*'"); then pass type-second "$line"; else fail type-second "$(tests | grep '^text Second' | tail -1)"; fi
tests | tail -n +$((m + 1)) | grep '^composition' | head -5 | sed 's/^/  /'
sleep 1; shot 04-second-box

# Back with the keyboard open closes the keyboard (the input method takes it).
adb shell input keyevent 4
if wait_keyboard closed; then pass back-keyboard "Back closed the soft keyboard"; else fail back-keyboard "keyboard still open"; fi
# A tap on the button with a text box focused: the button takes the focus, the keyboard stays closed.
m=$(mark); tap "$(center Tap-me)"
if wait_for "$m" '^click 2$' > /dev/null; then pass tap-button-from-editor "click"; else fail tap-button-from-editor "no click"; fi
sleep 1

# A combo box opens its popup on a tap; Back closes the popup (and keeps the app).
m=$(mark); tap "$(center Choice)"
if wait_for "$m" '^combo open' > /dev/null; then
  pass combo-open "popup opened"
  sleep 1; shot 05-combo-open; dump 05-combo-open
  m=$(mark); adb shell input keyevent 4
  if wait_for "$m" '^combo closed' > /dev/null; then pass back-popup "Back closed the popup"; else fail back-popup "popup still open after Back"; fi
  sleep 1
  if [ "$(adb shell pidof $pkg | tr -d '\r')" = "$pid" ] && adb shell dumpsys activity activities | tr -d '\r' | grep -E 'ResumedActivity' | grep -q $pkg; then
    pass back-popup-stays "app still in front"
  else
    fail back-popup-stays "the app left the foreground"
    launch --es test input; wait_for 0 '^ready' 150 > /dev/null; sleep 2; pid="$(adb shell pidof $pkg | tr -d '\r')"
  fi
  # Choose an item from the popup (its accessibility node).
  m=$(mark); tap "$(center Choice)"
  if wait_for "$m" '^combo open' > /dev/null; then
    sleep 1; dump 06-combo-items
    xy="$(node_center "$out/06-combo-items.xml" Three)"
    if [ -n "$xy" ]; then
      m=$(mark); tap "$xy"
      if wait_for "$m" '^combo selected Three' > /dev/null; then pass combo-select "Three chosen by a tap"; else fail combo-select "no selection"; fi
    else
      fail combo-select "item Three not in the accessibility dump"; adb shell input keyevent 4
    fi
  fi
else
  fail combo-open "no popup"
fi
sleep 1

# Drag to scroll (slow: no fling) and a fling (fast).
read -r ll lt lr lb <<< "$(bounds Scroll-list)"
x=$(( (ll + lr) / 2 )); y0=$(( lb - 60 )); y1=$(( lt + 60 )); dist=$(( y0 - y1 ))
expected=$(awk "BEGIN { print int($dist / $scale) }")
start=$(scroll_offset); start=${start:-0}
adb shell input swipe $x $y0 $x $y1 2500
sleep 3
end=$(scroll_offset); end=${end:-0}
moved=$(( end - start ))
if [ "$moved" -ge $(( expected * 6 / 10 )) ] && [ "$moved" -le $(( expected * 14 / 10 )) ]; then
  pass drag-scroll "scrolled $moved dp for a ${expected} dp drag"
else
  fail drag-scroll "scrolled $moved dp for a ${expected} dp drag"
fi
shot 07-dragged
start=$end
adb shell input swipe $x $y0 $x $y1 120
sleep 4
end=$(scroll_offset); end=${end:-0}
moved=$(( end - start ))
if [ "$moved" -ge $(( expected * 15 / 10 )) ]; then pass fling "scrolled $moved dp for a ${expected} dp swipe"; else fail fling "scrolled $moved dp for a ${expected} dp swipe"; fi
shot 08-fling

# Long press on a word: Android's selection (handles, floating toolbar); Copy, then Paste into the other box.
read -r il it ir ib <<< "$(bounds Input-box)"
wx=$(awk "BEGIN { print int($il + (16 + 6 + 62) * $scale) }"); wy=$(( (it + ib) / 2 ))
m=$(mark); adb shell input swipe $wx $wy $wx $wy 1500
if line=$(wait_for "$m" "^selection Input-box [0-9]+ [0-9]+ '[^ ']+'"); then
  word="$(echo "$line" | sed "s/.*'\(.*\)'/\1/")"
  pass long-press-select "$line"
  sleep 2; shot 09-selection; dump_all 09-selection
  xy="$(node_center "$out/09-selection.xml" Copy)"
  if [ -n "$xy" ]; then
    tap "$xy"; sleep 2
    # Paste: a long press on the second box's word, Paste in the toolbar.
    read -r sl st sr sb <<< "$(bounds Second-box)"
    m=$(mark); adb shell input swipe $(( sl + 40 )) $(( (st + sb) / 2 )) $(( sl + 40 )) $(( (st + sb) / 2 )) 1500
    sleep 2; shot 10-paste-menu; dump_all 10-paste-menu
    xy="$(node_center "$out/10-paste-menu.xml" Paste)"
    if [ -n "$xy" ]; then
      m=$(mark); tap "$xy"
      if line=$(wait_for "$m" "^text Second-box '.*$word.*'"); then pass clipboard "copied and pasted '$word': $line"; else fail clipboard "paste gave $(tests | grep '^text Second' | tail -1)"; fi
      sleep 1; shot 11-pasted
    else
      fail clipboard "no Paste item in the toolbar's dump"
    fi
  else
    # The floating toolbar is not in the dump: the clipboard through the keyboard's shortcuts instead (Ctrl+C, Ctrl+V).
    skip clipboard-toolbar "the floating toolbar's items are not in the uiautomator dump (screenshot 09-selection)"
    adb shell input keycombination 113 31 > /dev/null 2>&1; sleep 1
    m=$(mark); tap "$(center Second-box)"; wait_for "$m" '^focus Second-box' > /dev/null; sleep 1
    m=$(mark); adb shell input keycombination 113 50 > /dev/null 2>&1
    if line=$(wait_for "$m" "^text Second-box '.*$word.*'"); then pass clipboard-keys "Ctrl+C, Ctrl+V: $line"; else fail clipboard-keys "paste gave $(tests | grep '^text Second' | tail -1)"; fi
    sleep 1; shot 11-pasted
  fi
else
  fail long-press-select "no word selected: $(tests | tail -n +$((m + 1)) | head -5 | tr '\n' '|')"
fi
adb shell input keyevent 4 > /dev/null; sleep 1
m=$(mark); tap "$(center Empty-area)"; wait_for "$m" '^focus' 5 > /dev/null; wait_keyboard closed 5

# A long press in a rich text box: the same selection UI (a word selected, handles, the floating toolbar).
read -r rl rt rr rb <<< "$(bounds Rich-box)"
if [ -n "${rl:-}" ]; then
  rx=$(awk "BEGIN { print int($rl + 20 * $scale) }"); ry=$(( (rt + rb) / 2 ))
  m=$(mark); adb shell input swipe $rx $ry $rx $ry 1500
  if line=$(wait_for "$m" "^selection Rich-box [0-9]+ [0-9]+ '[^ ']+'"); then
    pass rich-select "$line"
    sleep 2; shot 11b-rich-selection; dump_all 11b-rich-selection
    if [ -n "$(node_center "$out/11b-rich-selection.xml" Copy)" ]; then pass rich-toolbar "Copy in the floating toolbar"; else skip rich-toolbar "the toolbar's items are not in the uiautomator dump (screenshot 11b-rich-selection)"; fi
  else
    fail rich-select "no word selected: $(tests | tail -n +$((m + 1)) | grep -v '^bounds' | head -5 | tr '\n' '|')"
  fi
  adb shell input keyevent 4 > /dev/null; sleep 1
  m=$(mark); tap "$(center Empty-area)"; wait_for "$m" '^focus' 5 > /dev/null; wait_keyboard closed 5
else
  fail rich-select "no Rich box bounds"
fi

# A long press in a password box: the toolbar with Select all (and Paste when the clipboard has text), no Copy or
# Cut (as Android's password fields); Select all then a typed letter replaces the password.
read -r pl pt pr pb <<< "$(bounds Password-box)"
if [ -n "${pl:-}" ]; then
  m=$(mark); adb shell input swipe $(( (pl + pr) / 2 )) $(( (pt + pb) / 2 )) $(( (pl + pr) / 2 )) $(( (pt + pb) / 2 )) 1500
  sleep 2; shot 11c-password-toolbar; dump_all 11c-password-toolbar
  xy="$(node_center "$out/11c-password-toolbar.xml" 'Select all')"
  if [ -n "$xy" ]; then
    if [ -n "$(node_center "$out/11c-password-toolbar.xml" Copy)" ]; then
      fail password-toolbar "Copy offered for a password"
    else
      pass password-toolbar "Select all$([ -n "$(node_center "$out/11c-password-toolbar.xml" Paste)" ] && echo ", Paste"), no Copy"
      tap "$xy"; sleep 1
      m=$(mark); adb shell input text 'x'
      if line=$(wait_for "$m" '^password length 1$' 8); then pass password-select-all "Select all, then a letter: $line"; else fail password-select-all "$(tests | grep '^password' | tail -1)"; fi
    fi
  else
    skip password-toolbar "the toolbar's items are not in the uiautomator dump (screenshot 11c-password-toolbar)"
  fi
  adb shell input keyevent 4 > /dev/null; sleep 1
  m=$(mark); tap "$(center Empty-area)"; wait_for "$m" '^focus' 5 > /dev/null; wait_keyboard closed 5
else
  fail password-toolbar "no Password box bounds"
fi

# The accessibility tree (what TalkBack reads): names and bounds of WPF's automation peers.
dump 12-accessibility
missing=""
labels=("Tap me" "Choice" "Pinch card" "Empty area" "Scroll list" "input" "second" "status")
# Text boxes carry their name as the hint (TalkBack reads it), which uiautomator dumps from Android 15 on.
grep -q ' hint=' "$out/12-accessibility.xml" && labels+=("Input box" "Second box")
for label in "${labels[@]}"; do
  [ -n "$(node_center "$out/12-accessibility.xml" "$label")" ] || missing="$missing '$label'"
done
grep -q 'text="Row [0-9]*"' "$out/12-accessibility.xml" || missing="$missing 'Row N'"
if [ -z "$missing" ]; then pass accessibility-tree "every element in the uiautomator dump"; else fail accessibility-tree "missing:$missing"; fi
read -r bx by <<< "$(center Tap-me)"; read -r nx ny <<< "$(node_center "$out/12-accessibility.xml" "Tap me")"
if [ -n "${nx:-}" ] && [ $(( (bx - nx) * (bx - nx) + (by - ny) * (by - ny) )) -lt 400 ]; then
  pass accessibility-bounds "Tap me at $nx,$ny (WPF: $bx,$by)"
else
  fail accessibility-bounds "Tap me at ${nx:-?},${ny:-?} (WPF: $bx,$by)"
fi

# Rotation: the window follows (configuration change handled by the activity, no restart).
rotate() { # 0 or 1
  adb shell wm user-rotation lock "$1" > /dev/null 2>&1 || adb shell settings put system user_rotation "$1"
}
# wait_size landscape|portrait: the window's last size has that shape.
wait_size() {
  local end=$((SECONDS + 25)) line
  while [ $SECONDS -le $end ]; do
    line=$(tests | grep '^size' | tail -1)
    if [ "$(echo "$line" | awk -v w="$1" '{print (w == "landscape") ? ($2 > $3) : ($2 < $3)}')" = 1 ]; then echo "$line"; return 0; fi
    sleep 1
  done
  echo "$line"; return 1
}
rotate 1
if line=$(wait_size landscape); then sleep 2; pass rotate-landscape "$(tests | grep '^size' | tail -1)"; else fail rotate-landscape "$line ($(adb shell dumpsys window displays | tr -d '\r' | grep -m1 -o 'mCurrentRotation=[A-Z_0-9]*'))"; fi
sleep 2; shot 13-landscape
m=$(mark); tap "$(center Tap-me)"
if wait_for "$m" '^click' > /dev/null; then pass tap-landscape "click after the rotation"; else fail tap-landscape "no click"; fi
rotate 0
line=$(wait_size portrait)
if [ "$(echo "$line" | awk '{print ($2 < $3)}')" = 1 ] && [ "$(adb shell pidof $pkg | tr -d '\r')" = "$pid" ]; then
  pass rotate-portrait "$line, same process"
else
  fail rotate-portrait "$line (pid $(adb shell pidof $pkg | tr -d '\r'), was $pid)"
fi
shot 14-portrait

# Back on the main window leaves the app (Android's default).
adb shell input keyevent 4; sleep 3
if adb shell dumpsys activity activities | tr -d '\r' | grep -E 'ResumedActivity' | grep -q $pkg; then fail back-exit "the app is still in front"; else pass back-exit "the app left the foreground"; fi
applog > "$out/logcat-input.txt"
adb logcat -d > "$out/logcat-input-all.txt" 2>/dev/null || true

# --- Pinch (manipulation) -----------------------------------------------------------------------
read -r dev maxx maxy < <(adb shell getevent -pl 2>/dev/null | tr -d '\r' | awk '
  /^add device/ { d = $4; n = d; sub(/.*event/, "", n) }
  /ABS_MT_POSITION_X/ { for (i = 1; i <= NF; i++) if ($i == "max") { sub(",", "", $(i+1)); mx = $(i+1) }; dx = d; nx = n }
  /ABS_MT_POSITION_Y/ && d == dx { for (i = 1; i <= NF; i++) if ($i == "max") { sub(",", "", $(i+1)); my = $(i+1) }
    if (best == "" || nx + 0 < bestn + 0) { best = dx; bestn = nx; bx = mx; by = my } }
  END { if (best != "") print best, bx, by }')
say "touch device: ${dev:-none} (max ${maxx:-?} x ${maxy:-?})"
adb shell getevent -pl 2>/dev/null | tr -d '\r' | grep -E '^add device|name:' | paste - - | sed 's/^/  /' | head -16
inject() { # DIR: pushes the frames and writes them to the touch device, 25 ms apart
  adb shell rm -rf /data/local/tmp/gesture > /dev/null
  adb push "$1" /data/local/tmp/gesture > /dev/null
  adb shell "for f in /data/local/tmp/gesture/*.bin; do dd if=\$f of=$dev bs=24 2>/dev/null; sleep 0.025; done"
}
if [ -n "${dev:-}" ]; then
  if ! adb shell "test -w $dev"; then adb root > /dev/null 2>&1; sleep 3; adb wait-for-device; fi
  launch --es test input
  wait_for 0 '^ready' 150 > /dev/null; sleep 2
  read -r cx cy <<< "$(center Pinch-card)"
  if [ -n "${cx:-}" ]; then
    rm -rf "$out/.pinch"
    python3 "$here/android-touch-events.py" "$out/.pinch" pinch "$cx" "$cy" 40 200 24 "$screen_w" "$screen_h" "$maxx" "$maxy"
    m=$(mark); inject "$out/.pinch"; rm -rf "$out/.pinch"
    if line=$(wait_for "$m" '^pinch [0-9.]+' 10); then
      s=$(echo "$line" | awk '{print $2}')
      if awk "BEGIN { exit !($s > 1.5) }"; then pass pinch "$line (two fingers, raw multi-touch events)"; else fail pinch "$line"; fi
    else
      fail pinch "no manipulation"
    fi
    sleep 1; shot 15-pinched
  else
    fail pinch "no Pinch card bounds"
  fi
  applog > "$out/logcat-touch.txt"
else
  skip pinch "no multi-touch device"
fi

# --- Media: the test clips through android.media.MediaPlayer (AndroidMedia) -------------------------------------
# "Play media" opens bars.mp4 (H.264 + AAC) in a MediaElement, pauses it after 0.8 s and checks the SMPTE bars in a
# rendering of the element (decoded into an ImageReader, converted to BGRA), plays it to the end, then plays tone.wav
# (audio only) in a MediaPlayer.
launch --es test input
if wait_for 0 '^ready' 150 > /dev/null; then
  sleep 2
  m=$(mark); tap "$(center Play-media)"
  if line=$(wait_for "$m" '^media (opened|failed)' 20); then
    case "$line" in
      "media opened"*) pass media-open "$line" ;;
      *) fail media-open "$line" ;;
    esac
    if line=$(wait_for "$m" '^media bars' 15); then
      shot 16-media
      case "$line" in "media bars ok"*) pass media-frame "$line" ;; *) fail media-frame "$line" ;; esac
    else
      shot 16-media
      fail media-frame "no frame checked: $(tests | tail -n +$((m + 1)) | grep '^media' | tail -2 | tr '\n' '|')"
    fi
    if line=$(wait_for "$m" '^media ended' 15); then pass media-ended "$line"; else fail media-ended "$(tests | tail -n +$((m + 1)) | grep '^media' | tail -1)"; fi
    if line=$(wait_for "$m" '^audio ended' 15); then
      pass media-audio "$(tests | tail -n +$((m + 1)) | grep '^audio opened' | tail -1), $line"
    else
      fail media-audio "$(tests | tail -n +$((m + 1)) | grep -E '^audio' | tail -2 | tr '\n' '|')"
    fi
  else
    fail media-open "no MediaOpened or MediaFailed after a tap on Play media"
  fi
  applog > "$out/logcat-media.txt"
else
  fail media-open "the input page did not report ready"
fi

# --- Nested scrolling: a list in a scrolling page (Android's hand-over at the list's end) --------------------------
# The page of samples/NorthwindDashboard.Android/NestedScrollTestWindow.cs: a slow drag up on the list, longer than
# what the list can scroll, takes the list to its end and goes on in the page in the same drag (AndroidX nested
# scrolling; the browsers and iOS would leave the page where it is); a fling on the list goes on in the page at the
# list's end.
last_value() { tests | tail -n +$(( $1 + 1 )) | grep "^$2 " | tail -1 | awk '{print $2}'; }
launch --es test nested
if ready=$(wait_for 0 '^ready' 150); then
  sleep 2
  nested_max=$(echo "$ready" | sed -n 's/.*nested-max \([0-9]*\).*/\1/p')
  read -r nl nt nr nb <<< "$(bounds Nested-list)"
  if [ -n "${nb:-}" ] && [ -n "${nested_max:-}" ]; then
    x=$(( (nl + nr) / 2 )); y0=$(( nb - 20 ))
    # 192 dp for the list (its maximum, plus the 8 dp slop) and about 150 dp more for the page.
    y1=$(awk "BEGIN { print int($y0 - ($nested_max + 160) * $scale) }")
    [ "$y1" -lt 10 ] && y1=10
    m=$(mark)
    adb shell input swipe $x $y0 $x $y1 3000
    sleep 3
    n=$(last_value "$m" nested); p=$(last_value "$m" page)
    shot 20-nested-drag
    if [ "${n:-0}" -ge $(( nested_max - 2 )) ] && [ "${p:-0}" -ge 60 ]; then
      pass nested-drag-handover "the list to its end ($n of $nested_max dp), the page $p dp in the same drag"
    else
      fail nested-drag-handover "list ${n:-0} of $nested_max dp, page ${p:-0} dp (expected the page to go on in the same drag)"
    fi

    # A fling: a fresh page, a quick 150 dp swipe on the list; the list flings to its end and the page goes on.
    launch --es test nested
    wait_for 0 '^ready' 150 > /dev/null; sleep 2
    read -r nl nt nr nb <<< "$(bounds Nested-list)"
    x=$(( (nl + nr) / 2 )); y0=$(( nb - 20 ))
    y1=$(awk "BEGIN { print int($y0 - 150 * $scale) }")
    m=$(mark)
    adb shell input swipe $x $y0 $x $y1 120
    sleep 4
    n=$(last_value "$m" nested); p=$(last_value "$m" page)
    shot 21-nested-fling
    if [ "${n:-0}" -ge $(( nested_max - 2 )) ] && [ "${p:-0}" -ge 60 ]; then
      pass nested-fling-handover "the list flung to its end ($n dp), the page went on ($p dp)"
    else
      fail nested-fling-handover "list ${n:-0} of $nested_max dp, page ${p:-0} dp (expected the fling to go on in the page)"
    fi
  else
    fail nested-drag-handover "no bounds of the nested list ($(tests | grep -E '^(ready|bounds)' | tail -2 | tr '\n' '|'))"
  fi
  applog > "$out/logcat-nested.txt"
else
  fail nested-drag-handover "the nested scrolling page did not report ready"
fi

# --- TalkBack (when the image has it) ----------------------------------------------------------------------------
talkback="$(adb shell pm list packages | tr -d '\r' | grep -o 'com.google.android.marvin.talkback' | head -1)"
if [ -n "$talkback" ] && [ -n "${dev:-}" ]; then
  service="$(adb shell dumpsys package $talkback | tr -d '\r' | grep -o "$talkback/[A-Za-z0-9_.]*TalkBackService" | head -1)"
  # TalkBack asks for notifications on its first start (Android 13+): granted, so no dialog covers the app.
  adb shell pm grant $talkback android.permission.POST_NOTIFICATIONS > /dev/null 2>&1 || true
  launch --es test input
  wait_for 0 '^ready' 150 > /dev/null; sleep 2
  adb shell settings put secure enabled_accessibility_services "$service"
  adb shell settings put secure accessibility_enabled 1
  sleep 8; shot 17-talkback-on
  adb shell dumpsys accessibility | tr -d '\r' | grep -m3 -iE 'touchExploration|Bound services' | sed 's/^/  /'
  # Explore by touch: a tap (raw touch events: TalkBack filters the real input path) puts TalkBack's focus on the
  # button without clicking it; a double tap anywhere then activates it (accessibility action click -> Invoke).
  m=$(mark)
  read -r bx by <<< "$(center Tap-me)"
  rm -rf "$out/.tap"; python3 "$here/android-touch-events.py" "$out/.tap" tap "$bx" "$by" "$screen_w" "$screen_h" "$maxx" "$maxy"
  inject "$out/.tap"; rm -rf "$out/.tap"
  sleep 3; shot 18-talkback-focus
  if wait_for "$m" '^click' 1 > /dev/null; then
    fail talkback-explore "the tap clicked the button: TalkBack did not take it"
  else
    pass talkback-explore "the tap did not click (TalkBack focused the button)"
  fi
  m=$(mark)
  read -r bx by <<< "$(center Empty-area)"
  rm -rf "$out/.dtap"; python3 "$here/android-touch-events.py" "$out/.dtap" doubletap "$bx" "$by" "$screen_w" "$screen_h" "$maxx" "$maxy"
  inject "$out/.dtap"; rm -rf "$out/.dtap"
  if wait_for "$m" '^click' 10 > /dev/null; then pass talkback-activate "a double tap activated the focused button"; else fail talkback-activate "no click (TalkBack $service)"; fi
  sleep 1; shot 19-talkback-activated
  adb shell settings delete secure enabled_accessibility_services
  adb shell settings put secure accessibility_enabled 0
  applog > "$out/logcat-talkback.txt"
else
  skip talkback "no TalkBack on this system image"
fi

adb logcat -d > "$out/logcat.txt" 2>/dev/null || true
echo
echo "Results ($(grep -c '^PASS' "$results") passed, $(grep -c '^FAIL' "$results") failed):"
cat "$results"
exit $failed
