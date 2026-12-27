# Your first app on Windows

[![Watch the video](images/windows-video.jpg)](videos/windows.mp4)

[Watch the video](videos/windows.mp4) · [All targets](README.md)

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

![The app running](images/windows-order.png)

## Give it to others

```bash
dotnet publish -c Release -r win-x64 --self-contained -o publish
```

The app is in the `publish` folder. Zip it and send it. People start `FirstApp.exe`, and they do not
need to install .NET.
