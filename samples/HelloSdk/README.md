# HelloSdk

A WPF NT desktop application as a plain project: `<Project Sdk="IceTeaGroup.WPF-NT">` with the SDK version in `global.json`;
the `IceTeaGroup.WPF-NT` NuGet package is all it uses (see [docs/PACKAGING.md](../../docs/PACKAGING.md)). Nothing in it refers to the repository:
`Directory.Build.props`/`.targets` stop the repository's build settings, and `NuGet.config` names the local feed
(`artifacts/packages`) and nuget.org.

```sh
# The package (version 0.1.0-dev) from a prebuilt folder and SDL3 (one folder per RID, e.g. sdl3/linux-x64/libSDL3.so.0)
eng/WPF-NT/make-prebuilt.sh /tmp/wpfnt-prebuilt
eng/WPF-NT/pack-sdk.sh --x64 /tmp/wpfnt-prebuilt --sdl3 /tmp/sdl3

dotnet run --project samples/HelloSdk                            # a window (Wayland or X11 on Linux, AppKit on macOS)
dotnet run --project samples/HelloSdk -- --snapshot hello.png    # headless: clicks, checks, saves a PNG; exit code 0 = OK
dotnet publish samples/HelloSdk -c Release -p:PublishAot=true -o out/aot   # NativeAOT for the SDK's RID
out/aot/HelloSdk --snapshot hello.png
```

With a released package instead of the local feed: set the version in `global.json` to a release (`1.0.0-preview.13`);
it comes from nuget.org, which `NuGet.config` names already. For a CI build (`0.1.0-ci.<date>.t<time>.g<commit>`) download
the run's artifact `wpfnt-packages` and add its folder as a source in `NuGet.config`.
