# Your first app on a server, shown in a browser

[![Watch the video](images/remote-video.jpg)](videos/remote.mp4)

[Watch the video](videos/remote.mp4) · [All targets](README.md)

## What you need

- The [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later
- The WPF-NT runner:

```bash
dotnet tool install -g IceTeaGroup.WPF-NT.Runner --prerelease
```

## Build and run

Remote runs the desktop app on a server and shows it in a web browser. The app needs no change.

```bash
dotnet new install IceTeaGroup.WPF-NT.Templates
dotnet new wpf-nt -n FirstApp
cd FirstApp
```

Now add [the two windows](README.md#the-code-of-the-two-windows). Then publish the app and serve it:

```bash
dotnet publish -c Release -o publish
wpf-nt serve publish/FirstApp.dll
```

Open http://127.0.0.1:8080/. Every browser that opens it gets its own copy of the app.

![The app running](images/remote-order.png)

## Give it to others

Copy the `publish` folder to your server and serve it there, with a certificate:

```bash
wpf-nt serve --host 0.0.0.0 --token auto --cert site.pfx publish/FirstApp.dll
```

The command prints the address, with its token. Send that address to people. More about it in
[Remote backend](../docs/REMOTE.md).
