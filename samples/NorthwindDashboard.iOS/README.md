# Northwind Dashboard on iOS

The WPF NT Northwind Dashboard (`samples/NorthwindDashboard`) as an iOS and iPadOS app: the same XAML and C# (all but
the desktop `Program.cs`), compiled with the WPF markup compiler, on the WPF NT iOS platform
(`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.iOS`). `AppDelegate` derives from `WpfNtAppDelegate`, creates the `App` and shows the
`MainWindow` on WPF's UI thread (a thread of its own: `ShowDialog` works, the order dialog is modal). The window fills
the screen inside the safe area (status bar, sensor housing, home indicator) and above the soft keyboard; its width in
points chooses the responsive profile (Phone up to 767, Tablet up to 1199, Default). Any orientation.

Screenshots (once CI has produced them): `docs/images/ios/`. Details: `docs/PLAN.md` (9.6, iOS).

## Toolchain

A Mac with Xcode (the CI uses Xcode 26.3 and its iOS 26.2 simulators) and the .NET SDK of `global.json`:

```sh
dotnet workload install ios --source https://api.nuget.org/v3/index.json
```

The iOS projects restore from nuget.org (`NuGet.config` next to them): the repository's feeds do not carry the iOS
packs.

## Build

WPF NT comes from a prebuilt folder built from this branch (on Apple silicon for arm64):

```sh
WPFNT_PLATFORM=arm64 eng/WPF-NT/make-prebuilt.sh /tmp/wpfnt-prebuilt
dotnet build samples/NorthwindDashboard.iOS -c Release -r iossimulator-arm64 -p:WpfNtPrebuilt=/tmp/wpfnt-prebuilt
# -> artifacts/bin/NorthwindDashboard.iOS/Release/net10.0-ios/iossimulator-arm64/NorthwindDashboard.app
```

The app runs on Mono, AOT-compiled (the SDK compiles ahead of time for the arm64 simulator and for devices) and
trimmed (`eng/WPF-NT/WpfNt.Trimming.targets` keeps what WPF reaches by reflection; PresentationUI, the WinForms-based
XPS dialogs, is left out on iOS). The device build has no JIT at all (full AOT):

```sh
dotnet build samples/NorthwindDashboard.iOS -c Release -r ios-arm64 -p:WpfNtPrebuilt=/tmp/wpfnt-prebuilt \
  -p:EnableCodeSigning=false        # or a signing identity and provisioning profile to install it on a device
```

`WpfNt.Modern` comes from the prebuilt folder. On Linux, where the iOS workload does not exist,
`eng/WPF-NT/ios-compile-check.sh <prebuilt>` type-checks the platform backend against the iOS reference assembly
(downloaded from nuget.org); with the sample's sources and the desktop build of the dashboard it checks them too:

```sh
eng/WPF-NT/ios-compile-check.sh /tmp/wpfnt-prebuilt samples/NorthwindDashboard.iOS/*.cs \
  artifacts/bin/NorthwindDashboard/x64/Release/net10.0/NorthwindDashboard.dll /tmp/wpfnt-prebuilt/lib/WpfNt.Modern.dll
```

## Run in the iOS Simulator

```sh
udid=$(xcrun simctl list devices available | grep 'iPhone 17 Pro (' | head -1 | grep -oE '[0-9A-F-]{36}')
xcrun simctl boot $udid; xcrun simctl bootstatus $udid -b; open -a Simulator
xcrun simctl install $udid artifacts/bin/NorthwindDashboard.iOS/Release/net10.0-ios/iossimulator-arm64/NorthwindDashboard.app
xcrun simctl launch --console-pty $udid org.wpfnt.northwind --args \
  [--view Sales]            # start on a view (Overview, Sales, Orders, Fulfillment, Products, Customers, Team)
  [--landscape|--portrait]  # fix the orientation (the simulator has no rotate command)
  [--onlineMaps]            # load map tiles
  [--tour]                  # the scripted tour: Overview, scrolled, Orders, the modal order dialog, Sales;
                            #   prints "WPFNT-SHOT <name>" before each screenshot and "WPFNT-TOUR done"
xcrun simctl io $udid screenshot screen.png
SIMCTL_CHILD_WPFNT_TRACE=1 xcrun simctl launch --console-pty $udid org.wpfnt.northwind   # touch, key, text input,
                            # clipboard and accessibility tracing on the console
```

The console shows WPF NT's log (`WpfNt: ...`): the screen size and scale, the safe area and keyboard insets,
activation and background/foreground changes, nested dispatcher frames (modal dialogs), WPF exceptions, and with
`--tour` the accessibility elements VoiceOver sees.

`.github/workflows/wpfnt-ios.yml` does all of this on a macOS runner (iPhone portrait, iPad landscape) and uploads the
screenshots and logs as the `ios-simulator` artifact. Status (what has run so far): `docs/PLAN.md`, 9.6, iOS.

## Input UI tests

`--test input` shows the input test page (`../NorthwindDashboard.Android/InputTestWindow.cs`). The XCUITest UI tests
in `tests/WPF-NT/iOSUITests` (an XcodeGen project: `xcodegen generate` there) drive it in the simulator with real
touches and the soft keyboard; the iOS workflow runs them on the iPhone (a manual run with scope `input` runs only
them).
