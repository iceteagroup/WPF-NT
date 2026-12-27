# Your first app on Android

[![Watch the video](images/android-video.jpg)](videos/android.mp4)

[Watch the video](videos/android.mp4) · [All targets](README.md)

## What you need

- The [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later
- The Android tools of .NET: `dotnet workload install android`
- The Android SDK and a JDK. [Android Studio](https://developer.android.com/studio) installs both.
- A phone with [USB debugging](https://developer.android.com/studio/debug/dev-options) turned on, or an emulator from Android Studio

## Build and run

```bash
dotnet new install IceTeaGroup.WPF-NT.Templates
dotnet new wpf-nt -n FirstApp --android
cd FirstApp
```

Now add [the two windows](README.md#the-code-of-the-two-windows) to the inner `FirstApp` folder.

Connect the phone or start the emulator, then run the app on it:

```bash
dotnet build FirstApp.Android -t:Run
```

![The app running](images/android-order.png)

## Give it to others

```bash
dotnet publish FirstApp.Android -c Release
```

The app is `FirstApp.Android/bin/Release/net10.0-android/publish/com.companyname.firstapp-Signed.apk`. Send that file: people open it on
their phone and allow the installation.

It is signed with a test key. For Google Play,
[sign it with your own key](https://learn.microsoft.com/dotnet/maui/android/deployment/publish-cli).
