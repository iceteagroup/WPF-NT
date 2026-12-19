# SDM: in the iOS Simulator, the installed fonts are the Mac's

**Status:** fixed upstream in SDM `7570591d` (`FontDirectories.GetOSDirectories` lists the simulated system's
`/System/Library/Fonts` below `IPHONE_SIMULATOR_ROOT`, else `SIMULATOR_ROOT`; hosts can also set the folders with
`FontDirectories.SetSystemDirectories`), in WPF NT's pin since `96a4d518`. System.Drawing inside WPF NT now gets the
simulator's fonts too. WPF NT keeps its own list (`IosPlatform.ComputeFontDirectories`, used for WPF's text): it gives
the same folder, but `WpfNt.Platform.iOS` cannot call SDM's internal `FontDirectories` (only `PresentationCore` and
`DirectWriteForwarder` see SDM's internals), and it differs in one corner (an `IPHONE_SIMULATOR_ROOT` set but empty:
SDM then reads `SIMULATOR_ROOT`, WPF NT takes the device folder), so it was not replaced without a run on the simulator.
The patch below is kept for reference.

The text below describes the state at `13703dc`.

## Symptom

An application running in the iOS (or tvOS) Simulator gets the host Mac's fonts from `SystemFonts.Index` /
`InstalledFontCollection`, not the fonts of the simulated iOS: the simulator runs the app as a macOS process, so
`/System/Library/Fonts` is the Mac's folder. Families, metrics and fallback differ from a device; screenshots and
tests taken in the simulator do not show what the device shows. The simulated system's fonts are below the folder
named by the `IPHONE_SIMULATOR_ROOT` (or `SIMULATOR_ROOT`) environment variable; with them WPF NT finds 300 families on
the iOS 26.2 simulator (`docs/PLAN.md`, iOS status).

## Where in SDM (13703dc)

`NET/System/Drawing/Engine/Text/OpenType/FontDirectories.cs`, lines 39-43:

```csharp
else if ((OperatingSystem.IsIOS() || OperatingSystem.IsTvOS()) && !OperatingSystem.IsMacCatalyst())
{
	// The system fonts, in subfolders (Core, Cache, ...): the enumeration recurses into them.
	Add(result, "/System/Library/Fonts");
}
```

## What WPF NT does instead

- `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.iOS/IosPlatform.cs` (`ComputeFontDirectories`, lines 105-120) uses
  `$IPHONE_SIMULATOR_ROOT/System/Library/Fonts` (or `$SIMULATOR_ROOT/…`) when it exists.
- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Text/TextInterface/Fonts.cs` (`SystemFaces`, lines 62-75) builds
  WPF's system font collection on Android and iOS from the platform's folders instead of `SystemFonts.Index`.

SDM's own users in the same process (System.Drawing in the Windows Forms add-on) still see the Mac's fonts unless WPF NT
shares its index with them (see [font-index.md](font-index.md)).

## Proposed fix (`ios-simulator-fonts.patch`)

On iOS and tvOS, take `/System/Library/Fonts` below the simulator root when one of the two variables is set and the
folder exists there; on a device neither variable is set and nothing changes:

```csharp
Add(result, SimulatorPath("/System/Library/Fonts"));
…
private static string SimulatorPath(string path)
{
	string? root = Environment.GetEnvironmentVariable("IPHONE_SIMULATOR_ROOT");
	if (root is not { Length: > 0 })
	{
		root = Environment.GetEnvironmentVariable("SIMULATOR_ROOT");
	}

	if (root is not { Length: > 0 })
	{
		return path;
	}

	string simulated = Path.Combine(root, path.TrimStart('/'));
	return Directory.Exists(simulated) ? simulated : path;
}
```

Apply with `git -C <sdm checkout> apply <wpf-nt>/docs/sdm-issues/ios-simulator-fonts.patch`. To validate: build SDM,
run an app in the iOS Simulator and compare `new InstalledFontCollection().Families` with a device (or with the
listing of `$IPHONE_SIMULATOR_ROOT/System/Library/Fonts`).
