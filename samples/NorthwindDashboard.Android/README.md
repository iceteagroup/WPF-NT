# Northwind Dashboard on Android

The WPF NT Northwind Dashboard (`samples/NorthwindDashboard`) as an Android app: the same XAML and C# (all but the
desktop `Program.cs`), compiled with the WPF markup compiler, on the WPF NT Android platform
(`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android`). `MainActivity` derives from `WpfNtActivity`, creates the `App` and shows the
`MainWindow` on WPF's UI thread (a thread of its own: `ShowDialog` works, the order dialog is modal). The window fills
the screen inside the status bar, display cutout, navigation bar and soft keyboard; its width in dp chooses the
responsive profile (Phone up to 767, Tablet up to 1199, Default). Any orientation; a rotation resizes the window (no
activity restart).

Screenshots: `docs/images/android/`. Details: `docs/MODERN.md` (Northwind, Android) and `docs/PLAN.md` (9.6).

## Toolchain

```sh
dotnet workload install android
# Android SDK command-line tools (https://dl.google.com/android/repository/commandlinetools-linux-13114758_latest.zip)
# unzipped to /opt/android-sdk/cmdline-tools/latest, then:
export ANDROID_HOME=/opt/android-sdk
yes | $ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager --licenses
$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager "platform-tools" "emulator" "platforms;android-36" \
  "build-tools;36.0.0" "build-tools;35.0.0" "system-images;android-28;default;x86_64"
```

A JDK (17 or 21) is needed; pass it with `-p:JavaSdkDirectory=...` if it is not found.

## Build

WPF NT comes from a prebuilt folder (`eng/WPF-NT/make-prebuilt.sh <dir>`), built from this branch (the Android font
lookup is in PresentationCore):

```sh
eng/WPF-NT/make-prebuilt.sh /tmp/wpfnt-prebuilt
dotnet build samples/NorthwindDashboard.Android -c Release -p:WpfNtPrebuilt=/tmp/wpfnt-prebuilt \
  -p:AndroidSdkDirectory=/opt/android-sdk -p:JavaSdkDirectory=/usr/lib/jvm/java-21-openjdk-amd64
# -> artifacts/bin/NorthwindDashboard.Android/Release/net10.0-android/org.wpfnt.northwind-Signed.apk (android-x64)
```

The project is a plain SDK project (its `Directory.Build.props/targets` keep the repository's Arcade build out), runs
on Mono (the production runtime on Android and iOS). A release build with trimming and full AOT compilation (no JIT
at run time; `eng/WPF-NT/WpfNt.Trimming.targets` keeps what WPF reaches by reflection):

```sh
dotnet build samples/NorthwindDashboard.Android -c Release -p:WpfNtPrebuilt=/tmp/wpfnt-prebuilt \
  -p:PublishTrimmed=true -p:AndroidLinkMode=SdkOnly -p:RunAOTCompilation=true -p:AndroidEnableProfiledAot=false
```
`WpfNt.Modern` is built from source as a `net10.0` reference.

## Emulator (no hardware acceleration)

```sh
avdmanager create avd -n wpfnt_phone  -k "system-images;android-28;default;x86_64"
avdmanager create avd -n wpfnt_tablet -k "system-images;android-28;default;x86_64"
# ~/.android/avd/wpfnt_phone.avd/config.ini:  hw.lcd.width=720  hw.lcd.height=1600 hw.lcd.density=280 (411 x 914 dp: Phone)
#   hw.mainKeys=no (an on-screen navigation bar)
# ~/.android/avd/wpfnt_tablet.avd/config.ini: hw.lcd.width=1280 hw.lcd.height=800  hw.lcd.density=213 (960 x 600 dp: Tablet)
#   plus hw.ramSize=2048, hw.cpu.ncore=4 (tablet: hw.initialOrientation=landscape)
emulator -avd wpfnt_phone -no-window -no-audio -no-boot-anim -no-snapshot -gpu swiftshader_indirect -accel off -port 5554 &
until [ "$(adb -s emulator-5554 shell getprop sys.boot_completed 2>/dev/null)" = 1 ]; do sleep 5; done
```

API 28 boots in about a minute in software emulation (TCG); the app starts in about 40 s there.

## Run

```sh
adb install -r artifacts/bin/NorthwindDashboard.Android/Release/net10.0-android/org.wpfnt.northwind-Signed.apk
adb shell am start -n org.wpfnt.northwind/$(adb shell cmd package resolve-activity --brief org.wpfnt.northwind | tail -1 | cut -d/ -f2) \
  [--es view Sales]          # start on a view (Overview, Sales, Orders, Fulfillment, Products, Customers, Team)
  [--ez onlineMaps true]     # load map tiles (off by default: emulators often have no network)
  [--es test touch]          # the test page: pinch/rotate card (manipulations), clipboard text boxes (long press:
                             #   Android's selection handles and floating toolbar), the last WPF composition event
  [--es test ink]            # the pen page: an InkCanvas drawing with pressure, the eraser end erases strokes
  [--es test input]          # the input test page (InputTestWindow.cs) eng/WPF-NT/android-input-test.sh drives
  [--es test nested]         # a list in a scrolling page (NestedScrollTestWindow.cs): the hand-over at its end
adb exec-out screencap -p > screen.png
adb shell input tap X Y ; adb shell input swipe X1 Y1 X2 Y2 800 ; adb shell input text abc ; adb shell input keyevent 4
adb shell setprop log.tag.WpfNt DEBUG ; adb logcat -s WpfNt   # touch, clipboard and accessibility tracing, WPF exceptions,
                                                              # activation, insets, nested (modal) dispatcher frames
adb shell settings put secure show_ime_with_hard_keyboard 1    # the soft keyboard although the AVD has a hardware one
adb shell cmd overlay enable com.android.internal.display.cutout.emulation.tall   # simulate a display cutout
adb shell uiautomator dump /sdcard/ui.xml                      # the accessibility nodes (WPF's automation peers)
adb shell uiautomator events                                   # accessibility events (live regions: the period subtitle)
```

In software emulation every tap takes a few seconds to handle; `adb shell input text` with several characters can
outrun the app (Android drops input older than 10 s), so type a few characters at a time there. A double tap needs two
taps within 400 ms, faster than two `adb shell input tap` commands, and `sendevent` takes about 150 ms per event there:
write the raw `input_event` records (24 bytes each on x86_64: a zero timeval, type, code, value) of a whole gesture to a
file, push it, and `cat` it to the touch device (`/dev/input/event1`, multi-touch protocol B: `ABS_MT_SLOT`,
`ABS_MT_TRACKING_ID`, `ABS_MT_POSITION_X/Y` in 0..32767, `BTN_TOUCH`, `SYN_REPORT`). Two fingers moving apart and
around a center make a pinch with rotation; a press held for 600 ms on a text box opens its context menu.

A pen is the same touch device with `ABS_MT_TOOL_TYPE` 1 (`MT_TOOL_PEN`: `TOOL_TYPE_STYLUS`) and `ABS_MT_PRESSURE`
(0..1024) in its records; for the eraser end send `ABS_MT_TOOL_TYPE` 15 (unknown) and `BTN_TOOL_RUBBER` (0x141) down
while it touches (`TOOL_TYPE_ERASER`). Write the records to the device with `dd ... bs=24` (a plain `cat` can fail
with "Invalid argument"). Typing on the soft keyboard's keys (`adb shell input tap` on them, not `input text`) makes
the input method compose words: they show underlined in the text box (WPF's `TextInputStart`/`TextInputUpdate`)
until a suggestion, space or punctuation commits them.

## Input tests

`eng/WPF-NT/android-input-test.sh APK OUT_DIR` drives the input test page on a running emulator with real input (taps,
drags, flings, a pinch, typing, Gboard's keys, Back, a combo box, long-press selection and the clipboard, rotation,
TalkBack) and checks what the page logs (`WPFNT-TEST` lines). The CI workflow runs it on Android 14 and 16 emulators
when started by hand with "Android emulator input tests" (`wpfnt-ci.yml`, artifacts `android-input-<api>`).
