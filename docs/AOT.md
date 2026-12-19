# Native AOT

Status: **compiles, doesn't run yet**, from a spike on `samples/FluentMarkup` (Linux x64, .NET 10.0.405 SDK,
ILCompiler 10.0.16).

```sh
dotnet publish samples/FluentMarkup -c Release -p:Platform=x64 -r linux-x64 -p:PublishAot=true -p:_DesignerHostSupport=true
```

## What happened

1. **The build drops NuGet package assemblies from ILC's inputs.** ILC fails with "Failed to load assembly
   'System.IO.Packaging'". The package is in `project.assets.json` but not in the `-r:` list of the `.ilc.rsp` file:
   something in `eng/WPF-NT/WpfNtApp.targets` (the in-repo WPF references) keeps the packages' runtime assemblies out
   of `ManagedBinary`/`IlcReference`. With `System.IO.Packaging` and `CommunityToolkit.Mvvm` added by hand as
   `IlcReference` items, ILC compiles a **79 MB** native binary with **1340** trim/AOT warnings.
2. **At run time** it stops at the next missing package assembly, `System.Windows.Extensions`, while loading the
   Fluent theme's BAML (`ThemeManager.GetThemeDictionary`). The same fix as step 1 is needed for every package.

## What is left

- Fix the reference flow in `WpfNtApp.targets` so `ResolvedFileToPublish` carries the package assemblies. That's the
  blocker; it's a build issue, not a runtime one.
- **BAML and XAML**: `XamlReader.LoadBaml` and the XAML schema context create types and set properties by reflection.
  Themes load as BAML at startup, so they need the types they name to be kept (`rd.xml`/`ILLink` descriptors generated
  from the BAML at build time is the likely path). Markup applications avoid application BAML, but the themes still
  load it.
- The warnings (1340) are dominated by the XAML stack and `TypeDescriptor`.

The markup layer itself is ready: typed bindings (`.Bind((Customer c) => c.Name)`) don't use expression trees, and
WinForms NT's sample runs as a native binary with the same markup patterns (see WinForms-NT docs/AOT.md).
