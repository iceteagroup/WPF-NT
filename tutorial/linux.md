# Your first app on Linux

[![Watch the video](images/linux-video.jpg)](videos/linux.mp4)

[Watch the video](videos/linux.mp4) · [All targets](README.md)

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

![The app running](images/linux-order.png)

## Give it to others

```bash
dotnet publish -c Release -r linux-x64 --self-contained -o publish
```

The app is in the `publish` folder. Zip it and send it. People start `FirstApp`, and they do not
need to install .NET.
