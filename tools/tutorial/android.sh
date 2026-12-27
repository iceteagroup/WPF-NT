#!/usr/bin/env bash
# The Android job of .github/workflows/tutorial.yml, in the running emulator: installs the application, starts it and
# plays STEPS in it (record.py).
set -euo pipefail
adb install -r "$(find tutorial/FirstApp/*/bin/Release -name '*-Signed.apk' | head -1)"
adb shell settings put secure show_ime_with_hard_keyboard 0
adb shell monkey -p com.companyname.firstapp -c android.intent.category.LAUNCHER 1
sleep 15
python3 tools/tutorial/record.py android out "$STEPS"
adb logcat -d > out/logcat.txt
adb shell dumpsys window windows > out/windows.txt
