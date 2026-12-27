# Your first app on macOS

[![Watch the video](images/macos-video.jpg)](videos/macos.mp4)

[Watch the video](videos/macos.mp4) · [All targets](README.md)

## What you need

- The [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later

## Build and run

```bash
dotnet new install IceTeaGroup.WPF-NT.Templates
dotnet new wpf-nt -n FirstApp
cd FirstApp
```

Now add [the two windows](README.md#the-code-of-the-two-windows). Then start the app:

```bash
dotnet run
```

![The app running](images/macos-order.png)

## Give it to others

```bash
dotnet publish -c Release -r osx-arm64 --self-contained -o publish
```

The app is in the `publish` folder. Zip it and send it. People start `FirstApp`, and they do not
need to install .NET. Use `osx-x64` for Macs with an Intel processor.

The app is not signed, so macOS warns the people who download it. To avoid that, sign and notarize it with an Apple
developer account.
