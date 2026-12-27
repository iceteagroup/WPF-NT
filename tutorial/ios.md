# Your first app on iPhone

[![Watch the video](images/ios-video.jpg)](videos/ios.mp4)

[Watch the video](videos/ios.mp4) · [All targets](README.md)

## What you need

- A Mac with [Xcode](https://developer.apple.com/xcode/)
- The [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later
- The iOS tools of .NET: `dotnet workload install ios`

## Build and run

```bash
dotnet new install IceTeaGroup.WPF-NT.Templates
dotnet new wpf-nt -n FirstApp --ios
cd FirstApp
```

Now add [the two windows](README.md#the-code-of-the-two-windows) to the inner `FirstApp` folder.

Run the app in the iPhone simulator:

```bash
dotnet build FirstApp.iOS -t:Run
```

> **The build stops with "timestamps differ by 182 seconds - check your system clock"?** Your clock is fine. The message is
> about a file of the .NET iOS tools (`libmono-component-hot_reload.dylib`). Run the same command again: the second build works.

![The app running](images/ios-order.png)

## Give it to others

A real iPhone, TestFlight and the App Store need an [Apple developer account](https://developer.apple.com/programs/).
Microsoft explains the signing and the publishing step by step:
[Publish an iOS app](https://learn.microsoft.com/dotnet/maui/ios/deployment/).

No account? The [browser version](browser.md) also works on an iPhone.
