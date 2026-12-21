# Device: the native features of the device

`WpfNt.Devices.Device` gives a WPF application the features of the device it runs on: system pickers and sheets,
permissions, location, notifications, secure storage, deep links, contacts, biometrics, a barcode scanner, the mail,
message, phone and map apps, vibration and haptics, the motion sensors (accelerometer, gyroscope, magnetometer,
compass, barometer, orientation), the flashlight, geocoding and app shortcuts. It is the same API as WinForms-NT's
`System.Windows.Forms.Devices.Device` (module and member names of Wisej.NET Hybrid's `Wisej.Hybrid.Device`), so code
moves between them unchanged, with WPF's types where WPF has its own (see [Differences from WinForms-NT](#differences-from-winforms-nt)).

```csharp
using WpfNt.Devices;

if (Device.Geolocation.IsSupported)
{
    Location? here = await Device.Geolocation.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(10)));
}

Device.Preferences.Set("theme", "dark");
await Device.Sharing.ShareUriAsync("Order 42", "https://example.com/orders/42");
```

## Where it is

| Part | Assembly, namespace |
|---|---|
| `Device` and its modules (`DevicePermissions`, `DeviceLauncher`, ... `DeviceHapticFeedback`) | PresentationFramework, `WpfNt.Devices` (`PresentationFramework/WpfNt/Devices`): they use WPF's dispatcher, nested frames, `Color` and imaging |
| The types the backends share with the modules (`PermissionType`, `PermissionStatus`, `Location`, `GeolocationRequest`, `FileResult`, `Contact`, `EmailMessage`, `SmsMessage`, `Placemark`, `MapLaunchOptions`, `BarcodeResult`, `BarcodeLuminanceImage`, `IBarcodeDecoder`, `IPushNotificationProvider`, `PushNotificationMessage`, the sensor readings (`AccelerometerReading`...`OrientationReading`, `SensorSpeed`), `AppShortcut`, the event arguments and enums) | WpfNt.Platform, `WpfNt.Devices` (`WpfNt.Platform/Devices`) |
| What a backend implements: `IPlatform.Device` (`IPlatformDevice` and one interface per module), `PlatformDeviceEvents`, `PlatformServices.Device` | WpfNt.Platform, `WpfNt.Platform` |
| The page's modules (`WebDeviceModules`), for the browser and remote backends | WpfNt.Platform, `WpfNt.Web` (internal) |
| Scriptable fakes for tests: `HeadlessDevice` (`HeadlessPlatform.Device`) | WpfNt.Platform, `WpfNt.Platform.Headless` |

The namespace is WPF NT's own (`WpfNt.Devices`, as `WpfNt.Web.Browser`), not `System.Windows.Devices`: types such as
`Location`, `Contact` or `PermissionStatus` would clash with application types in the namespaces every WPF file
imports, which is why WinForms-NT also keeps them out of `System.Windows.Forms`. WpfNt.Platform is not CLS-compliant,
so neither are the modules (`[CLSCompliant(false)]`).

## What works where

**Page**: the browser backend (WebAssembly) and the remote backend, the same code over the page (`WebDeviceModules`);
in the remote backend it is the user's browser, never the server. **Desktop**: Windows, macOS, X11, Wayland, SDL (and
the headless platform), which have no device features (`IPlatform.Device` is null): the fallbacks of the modules.
**Android**, **iOS**: the backends' `AndroidDevice` and `IosDevice` (`WpfNt.Platform.Android/Device`,
`WpfNt.Platform.iOS/Device`).

| Module | Page | Desktop | Android | iOS |
|---|---|---|---|---|
| `Valid` | true | false | true | true |
| `Permissions` | none (`Unknown`; the browser asks itself) | none (`Unknown`) | runtime permissions, rationale, app settings | the per-feature authorizations, app settings |
| `Launcher` | http/https in a new tab; mailto, tel, sms, geo in the user's apps; a file of the application downloaded; nothing else | the shell (`xdg-open`, `open`, `ShellExecute`) | intents (`ACTION_VIEW`, a chooser for files through the package's file provider) | `UIApplication.OpenUrl`, a document interaction for files |
| `Sharing` / `Share` | `navigator.share` (title, text, link; no files) | not supported | the share sheet (`ACTION_SEND`), files through the file provider | `UIActivityViewController` |
| `Media` | not supported | not supported (use `OpenFileDialog`) | the Photo Picker (Android 13+, else the document picker), the camera app | `PHPickerViewController`, the camera (`UIImagePickerController`) |
| `StatusBar` | keeps its values | keeps its values | the bar's color, light or dark icons, hidden | a strip of the color over the safe area, the text style, hidden |
| `SecureStorage` | not supported | not supported | AES-GCM with an Android Keystore key, in SharedPreferences | the keychain |
| `Preferences` | the application's `localStorage` (`preferences/`, `preferences/<name>/`): kept by the user's browser | a JSON file per store in `FileSystem.AppDataDirectory` | SharedPreferences | `NSUserDefaults` |
| `FileSystem` | the server's folders (remote) or the in-memory file system (WebAssembly) | `LocalApplicationData/<company>/<product>`, the temporary folder, the files next to the application | the app's files, cache and assets | Library, Caches, the app bundle |
| `Geolocation` | `navigator.geolocation.getCurrentPosition` (the browser asks the user); no listening | Windows: the Windows location service (`Windows.Devices.Geolocation.Geolocator` through WinRT, no Windows SDK reference), listening by polling every second; macOS: Core Location (`CLLocationManager`, polled on the main queue); others not supported | `LocationManager` (GPS and network, no Google Play Services), listening | Core Location, listening |
| `LocalNotification` | not supported | not supported | the notification manager, channels, `AlarmManager` for scheduled ones | the user notification center |
| `PushNotifications` | an application provider only | an application provider only | an application provider (Firebase Cloud Messaging, below) | APNs |
| `AppLinks` | no link | no link | `ACTION_VIEW` intents (intent filters) | URL schemes (`CFBundleURLTypes`) |
| `Contacts` | not supported | not supported | the contact picker | `CNContactPickerViewController` |
| `Authentication` | `NotAvailable` | `NotAvailable` | `BiometricPrompt` | Local Authentication (Face ID, Touch ID) |
| `BarcodeScanner` | `DecodeImageAsync` with an application decoder | `DecodeImageAsync` with an application decoder | a Camera2 preview, frames decoded by the application's `IBarcodeDecoder` | AVFoundation metadata output; Vision for pictures |
| `Email` | a `mailto:` link (no attachments) | a `mailto:` link with the shell (no attachments) | `ACTION_SENDTO`/`ACTION_SEND` with attachments | `MFMailComposeViewController`, else `mailto:` |
| `Sms` | an `sms:` link (`IsComposeSupported` on phones and tablets) | not supported | `ACTION_SENDTO smsto:` | `MFMessageComposeViewController`, else `sms:` |
| `PhoneDialer` | a `tel:` link | a `tel:` link with the shell | `ACTION_DIAL` | `tel:` |
| `Map` | the Google Maps web page | the Google Maps web page with the shell | Google Maps navigation, a `geo:` app, else the web page | Apple Maps |
| `Vibration` | `navigator.vibrate` (Android browsers; not Safari) | not supported | the vibrator | the system vibration (iPhone; about 400 ms) |
| `HapticFeedback` | a short `navigator.vibrate` | not supported | the view's haptic feedback | the feedback generators |
| `Accelerometer` (and `ShakeDetected`), `Gyroscope`, `Compass`, `OrientationSensor` | phones and tablets: `devicemotion` and `deviceorientation`, polled every 200/100/50 ms by speed (Safari asks for motion access, which it grants only from a tap) | not supported | `SensorManager` (the compass from the rotation matrix, the orientation from the rotation vector) | Core Motion; the compass from Core Location's heading |
| `Magnetometer`, `Barometer` | not supported | not supported | `SensorManager` | Core Motion; the barometer from `CMAltimeter` (needs `NSMotionUsageDescription`) |
| `Flashlight` | not supported | not supported | `CameraManager.SetTorchMode` (no permission) | the back camera's torch (`AVCaptureDevice`) |
| `Geocoding` | an application `Provider` only | an application `Provider` only | `Geocoder` (the device's geocoding service; none without Google Play) | `CLGeocoder` |
| `AppShortcuts` | not supported | not supported | dynamic shortcuts (`ShortcutManager`, Android 7.1+; the icon a drawable by name) | home screen quick actions (`UIApplicationShortcutItem`; the icon an SF Symbol or an image by name) |
| `AI` (add-on package `IceTeaGroup.WPF-NT.AI`, a C# 14 extension member; `DeviceAI.Current` in Visual Basic; [README](../src/Microsoft.DotNet.Wpf/src/WpfNt.AI/README.md)) | not supported | not supported | Gemini Nano through ML Kit's GenAI Prompt API 1.0.0: `Android/NTAIBridge.java`, a Java bridge compiled and bound with the project (`AndroidJavaSource`), calls its Java API; API 26+ (the application's minimum too) and an AICore device; the model is downloaded only by `DownloadModelAsync` | Apple Intelligence (Foundation Models, iOS 26+) through `iOS/Native/NTAI`, a Swift framework built by the `XcodeProject` item that exposes the Swift-only API to Objective-C |

A module that a platform does not have reports `IsSupported` false and its actions throw
`PlatformNotSupportedException`, except the fallbacks above. The Android and iOS backends are not compiled in this
repository's CI on Linux (the workloads are not installed): the iOS backend is type-checked by
`eng/WPF-NT/ios-compile-check.sh`, the Android one only builds with the Android workload (samples/NorthwindDashboard.Android).

## Threads, waiting, events

- The asynchronous methods never block the UI thread. The platform's tasks complete on any thread; the module's task
  completes in the caller's synchronization context, as an `await` continues: on a UI thread, through its
  dispatcher's queue (so the code after the call runs first, as with a real picker); without a context (the
  asynchronous Main of a web page before `Application.RunAsync` starts the dispatcher), at once. A user who cancels
  completes it with null or false, not with an exception; a platform error is rethrown.
- The synchronous variants that wait for the user (`Permissions.Request`, `Geolocation.GetLocation`, `Media.PickPhoto`,
  `Contacts.Pick`, `Authentication.Authenticate`, `BarcodeScanner.Scan`, `Map.TryOpen`, `Launcher.Open`...) run a
  nested dispatcher frame like `Window.ShowDialog`. Where blocking calls are not supported (a web page without
  JavaScript Promise Integration, docs/WASM.md; `HeadlessPlatform.NoNestedLoops`) they throw
  `PlatformNotSupportedException`: use the `Async` ones, which work everywhere.
- Events (`Geolocation.LocationChanged`, `LocalNotification.Responded`, `PushNotifications.MessageReceived`,
  `AppLinks.LinkReceived`, `AppShortcuts.Activated`, the sensors' `ReadingChanged`...) are raised on the application's UI thread. A backend reports what happens on the device
  with `PlatformDeviceEvents` from any thread, also before the application uses `Device`: the events wait until it
  does. A tap that launched the application (a notification, a push) is delivered to the first handler attached.
- On Android and iOS, WPF runs on a thread of its own: Android's device code starts intents and dialogs on the main
  thread; iOS's modules are called on UIKit's main thread (`IosMainThread` wraps each one).

## Sensors, flashlight, geocoding, app shortcuts

```csharp
Device.Accelerometer.ReadingChanged += (s, e) => Debug.WriteLine(e.Reading.Acceleration);   // in g
Device.Accelerometer.ShakeDetected += (s, e) => Undo();
Device.Accelerometer.Start(SensorSpeed.UI);
Device.Compass.Start(SensorSpeed.UI, applyLowPassFilter: true);
Device.Flashlight.TurnOn();
IEnumerable<Location> places = await Device.Geocoding.GetLocationsAsync("Piazza del Colosseo, Roma");
Device.AppShortcuts.Set(new AppShortcut("new", "New order", icon: "plus"));
Device.AppShortcuts.Activated += (s, e) => Open(e.ShortcutId);
```

- The sensors are the Essentials ones with Essentials' units: acceleration in g (gravity included), rotation in rad/s,
  the magnetic field in µT, the heading in degrees from magnetic north, pressure in hPa, the orientation a
  quaternion. `Start` throws `PlatformNotSupportedException` where `IsSupported` is false; `Stop` and a second
  `Start` are harmless. Readings reach the UI thread at most one at a time: one that arrives while the last one is
  still queued replaces it, so a fast sensor cannot flood the dispatcher, and nothing is raised after `Stop`.
  `LastReading` keeps the last one. `ShakeDetected` uses Essentials' rule (more than three quarters of the samples
  of the last half second above 13 m/s²); the compass's low-pass filter is a circular mean of the last ten headings.
- `Geocoding.Provider` is the platform's service by default; an application sets its own `IPlatformGeocoding` (a web
  API) where there is none, or to replace it.
- `AppShortcuts.Set` replaces the application's shortcuts (Android shows at most the launcher's limit, usually four;
  iOS four). A shortcut that launched the application is delivered to the first `Activated` handler, and
  `LaunchId` keeps its id.
- Location on Windows needs the location service on (Settings, Privacy, Location, "Let desktop apps access your
  location"); without it, or without a fix, the location is null. On macOS the application asks for when-in-use
  authorization; a process outside an app bundle with `NSLocationWhenInUseUsageDescription` is denied by macOS.

## Setting up an app

### Android

- **Results and links**: `WpfNtActivity` passes activity results, permission answers and its intents to the device
  (`OnActivityResult`, `OnRequestPermissionsResult`, `OnNewIntent`). For deep links, an intent filter on the activity
  and `LaunchMode = LaunchMode.SingleTop`, so that a link reaches the running activity:

  ```csharp
  [Activity(MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ...)]
  [IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "myapp", DataHost = "open")]
  public sealed class MainActivity : WpfNtActivity { ... }
  ```

  Verified App Links (https) also need `AutoVerify = true` and `assetlinks.json` on the web site.
- **Permissions** the app uses go in its `AndroidManifest.xml`: `CAMERA`, `ACCESS_FINE_LOCATION`/`ACCESS_COARSE_LOCATION`,
  `POST_NOTIFICATIONS`, `READ_CONTACTS` (contact details), `USE_BIOMETRIC` (and `USE_FINGERPRINT` for Android 9),
  `VIBRATE`, `READ_EXTERNAL_STORAGE` with `maxSdkVersion="32"`...; the backend declares none. A feature whose
  permission is not declared is denied, with a line in the log.
- **Package visibility** (Android 11+): `Launcher.CanOpenAsync`, `Email.IsComposeSupported`, `Sms.IsComposeSupported`,
  `PhoneDialer.IsSupported` and the choice of map app see only the apps declared in `<queries>` (`SENDTO mailto`/`smsto`,
  `DIAL tel`, `VIEW google.navigation`/`https`).
- The backend adds `org.wpfnt.WpfNtFileProvider` (authority `${applicationId}.wpfnt.files`, not exported, grants URI
  permissions: files shared, opened, attached and captured) and `org.wpfnt.WpfNtNotificationReceiver` (scheduled
  notifications) to the merged manifest. The small icon of notifications is a drawable named `wpfnt_notification`
  when the app has one, else the app's icon.
- **Barcodes**: Android has no system barcode reader without Google Play Services; the backend shows the camera and
  hands its frames to the application's decoder (`Device.BarcodeScanner.Decoder`, an `IBarcodeDecoder`, for example an
  adapter over ZXing.Net). `IsSupported` is false until one is set. The same decoder reads pictures on every platform
  (`DecodeImageAsync`; `Device.BarcodeScanner.GetLuminanceImage(BitmapSource)` converts a WPF bitmap).
- **Push notifications**: no built-in provider (Firebase Cloud Messaging needs the Google services libraries and the
  app's `google-services.json`). The application sets `Device.PushNotifications.Provider` to an
  `IPushNotificationProvider` over FCM's token API, and its `FirebaseMessagingService` forwards to
  `AndroidPushNotifications.OnNewToken` and `AndroidPushNotifications.OnMessageReceived`; a tap on a notification FCM
  showed opens the launcher activity, which raises `NotificationTapped` with the message's data.

### iOS

- **Info.plist**: `CFBundleURLTypes` for deep links (`WpfNtAppDelegate.OpenUrl`), `LSApplicationQueriesSchemes`
  (`mailto`, `sms`, `tel` and the schemes of `CanOpenAsync`), and the usage descriptions of the features used:
  `NSCameraUsageDescription`, `NSPhotoLibraryUsageDescription`, `NSLocationWhenInUseUsageDescription`,
  `NSContactsUsageDescription`, `NSFaceIDUsageDescription`, `NSMotionUsageDescription` (the barometer). A feature whose usage description is missing reports
  `Denied` instead of letting iOS end the application.
- **Push notifications** (APNs): the `aps-environment` entitlement (and then `application-identifier` and
  `keychain-access-groups` in the same entitlements file, or the keychain refuses `Device.SecureStorage`),
  `remote-notification` in `UIBackgroundModes` for data-only pushes. `WpfNtAppDelegate` passes the token, failures and
  remote notifications on; an application delegate that overrides those methods calls the base ones.
- **Quick actions**: `WpfNtAppDelegate.PerformActionForShortcutItem` passes the shortcut on (a shortcut that
  launched the application too); an application delegate that overrides it calls the base one.

## For backends and tests

A backend returns its features from `IPlatform.Device` (`IPlatformDevice`: each module null when it has none) and
reports events with `PlatformDeviceEvents`. `PlatformServices.Device` is what `Device` uses: the platform's, else, for
a platform with a page (`IPlatform.Browser`), the page's modules. Tests set `HeadlessPlatform.Device` to a
`HeadlessDevice`, whose pickers and prompts call handlers the test sets (by default the user cancels) and record their
requests, and inject links, taps, locations and push messages (tests/WPF-NT/Modern/Core/DeviceTests.cs,
DeviceCommunicationTests.cs). The page's modules are checked in a browser by tests/remote/browser.js (remote) and
eng/WPF-NT/wasm/browser-api.js (WebAssembly).

## Differences from WinForms-NT

The module classes and members are WinForms-NT's, with these adaptations:

- `StatusBar.BackColor` is a WPF `Color?` (null: the default) instead of `System.Drawing.Color` (`Color.Empty`: the
  default); the platform interface keeps `System.Drawing.Color` (`IPlatformStatusBar`).
- `BarcodeLuminanceImage.FromBitmap(System.Drawing.Bitmap)` is `BarcodeLuminanceImage.FromBgra32(pixels, width, height,
  stride)` and `Device.BarcodeScanner.GetLuminanceImage(BitmapSource)`.
- The synchronous variants wait in a nested dispatcher frame (`Dispatcher.PushFrame`) instead of WinForms' modal loop,
  and the asynchronous ones complete in the caller's synchronization context instead of on the one UI thread (WPF can
  have several UI threads, and a page's asynchronous Main runs before its dispatcher).
- `IPlatformDevice` has no `FilePicker` and `DateTimePicker`: WPF NT's file dialogs are `IPlatformDialogs`. The media
  pickers' interface is `IPlatformMediaPicker` (`WpfNt.Platform.Media.IPlatformMedia` is media playback).
- `FileSystem.AppDataDirectory` on the desktop is named after the entry assembly's company and product attributes
  (WinForms' `Application.CompanyName` and `ProductName`).
