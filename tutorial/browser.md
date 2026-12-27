# Your first app in the browser

[![Watch the video](images/browser-video.jpg)](videos/browser.mp4)

[Watch the video](videos/browser.mp4) · [All targets](README.md)

## What you need

- The [.NET SDK](https://dotnet.microsoft.com/download), version 10 or later
- The browser tools of .NET, and a small web server to try the page:

```bash
dotnet workload install wasm-tools
dotnet tool install -g dotnet-serve
```

With the .NET 11 SDK the first line is `dotnet workload install wasm-tools-net10`.

## Build and run

```bash
dotnet new install IceTeaGroup.WPF-NT.Templates
dotnet new wpf-nt -n FirstApp --browser
cd FirstApp
```

Now add [the two windows](README.md#the-code-of-the-two-windows) to the inner `FirstApp` folder.
Then build the page and open it:

```bash
dotnet publish FirstApp.Browser -c Release -o publish
dotnet serve -o -p 8081 -d publish/wwwroot
```

The whole app runs inside the page, as WebAssembly. There is no server behind it.

It works in every current browser, on phones too. In your own windows, open dialogs with `ShowDialogAsync` and
`MessageBox.ShowAsync`: `ShowDialog` and `MessageBox.Show` only work in Chrome and Edge.

![The app running](images/browser-order.png)

## Give it to others

Upload the `publish/wwwroot` folder to any web host with HTTPS. It is only static files.
