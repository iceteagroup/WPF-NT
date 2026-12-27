[![WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install.](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/banner/banner-dark.svg)](https://wpf-nt.org)

[Live demo](https://wpf-nt.org) · [Gallery](https://wpf-nt.org/gallery) · [Docs](https://wpf-nt.org/docs/) · [Designer](https://wpf-nt.org/gallery#designer)

# IceTeaGroup.WPF-NT.Templates

`dotnet new` project and item templates for WPF NT. One pack holds every template for the stack; Visual Studio, VS Code (C# Dev Kit) and Rider read the same templates from the .NET template engine.

## Install

```sh
dotnet new install IceTeaGroup.WPF-NT.Templates            # latest
dotnet new install IceTeaGroup.WPF-NT.Templates::1.0.0-preview.13
dotnet new uninstall IceTeaGroup.WPF-NT.Templates
```

## Project templates

| Short name | Template | Description |
|---|---|---|
| `wpf-nt` | WPF NT App | A WPF application for WPF NT: one project for Windows, macOS and Linux, with optional Android, iOS and browser (WebAssembly) heads, a theme, MCP for AI agents and fluent markup. |
| `wpf-nt-customcontrollib` | WPF NT Custom Control Library | A library of WPF NT custom (lookless) controls, their default styles in Themes/Generic.xaml. |
| `wpf-nt-lib` | WPF NT Class Library | A class library that references WPF-NT: code shared by WPF NT apps. |
| `wpf-nt-test` | WPF NT UI Tests | An xUnit project that runs WPF NT windows on the headless platform (HeadlessApp): clicks, typing, assertions and screenshots, on any machine. |
| `wpf-nt-usercontrollib` | WPF NT User Control Library | A library of WPF NT user controls (XAML and code-behind), compiled by the markup compiler. |

## Item templates

Run item templates inside a project folder; they pick up the project's root namespace.

| Short name | Template | Description |
|---|---|---|
| `wpf-nt-customcontrol` | WPF NT Custom Control | A lookless custom control (CustomControl1.cs) and its default style (Themes/CustomControl1.xaml, merge it into Themes/Generic.xaml). |
| `wpf-nt-markupwindow` | WPF NT Markup Window | A window written in fluent markup (System.Windows.Controls.Markup): layout, bindings and handlers in one C# expression, no XAML. |
| `wpf-nt-page` | WPF NT Page | A page (Page1.xaml, Page1.xaml.cs) for a Frame or NavigationWindow. |
| `wpf-nt-pdfwindow` | WPF NT PDF Viewer Window | A window with the WPF NT PDF viewer (view, annotate, fill and sign): adds the IceTeaGroup.WPF-NT.PdfViewer package. |
| `wpf-nt-resourcedictionary` | WPF NT Resource Dictionary | A resource dictionary (Dictionary1.xaml) for styles, brushes and templates. |
| `wpf-nt-usercontrol` | WPF NT User Control | A user control (UserControl1.xaml, UserControl1.xaml.cs) that opens in the WPF NT designer. |
| `wpf-nt-window` | WPF NT Window | A window (Window1.xaml, Window1.xaml.cs) that opens in the WPF NT designer. |

## App options

```sh
dotnet new wpf-nt -n MyApp
dotnet new wpf-nt -n MyApp --ui markup --browser
dotnet new wpf-nt -n MyApp --android --ios --reference sdk
```

| Option | Values | Default |
|---|---|---|
| `--theme` | `None` (classic WPF look), or a `ThemeMode` value such as `System`, `Light`, `Dark`, `Native`, `Bootstrap`, `Breeze`, `Neumorphic` | `None` |
| `--ui` | `designer` (MainWindow.xaml + code-behind) or `markup` (fluent C# markup, no XAML window) | `designer` |
| `--mcp` | `debug` calls `Application.EnableMcp()` in Debug builds only, `always` in every build, `off` never | `debug` |
| `--android`, `--ios`, `--browser` | add the platform head (Android and iOS are target frameworks of the app; browser is a separate WebAssembly project) | off |
| `--reference` | `package` (a PackageReference to the WPF NT package) or `sdk` (an MSBuild project SDK `IceTeaGroup.WPF-NT/<version>`) | `package` |
| `--nt-version` | the NT package version, or `float` for the newest prerelease (`*-*`) | the version this pack was built with |
| `--no-restore` | skip the restore after creating | off |

Library and test templates take `--reference`, `--nt-version` and `--no-restore`. The test template also takes `--app <path to .csproj>` to reference the app under test.

Every app includes `Properties/launchSettings.json` with profiles for the normal run, headless with MCP on, remote (browser) and MCP on, using `WPFNT_PLATFORM`, `WPF_NT_MCP`, `WPFNT_REMOTE`. It also includes `.mcp.json` so AI agents can drive the running app (`wpf-nt`) and look up the documentation (`wpf-nt-docs`, https://wpf-nt.org/mcp), and `global.json` pinning the .NET SDK.

Every Visual Basic project also includes `.vscode/settings.json` with `"debug.allowBreakpointsEverywhere": true`: VS Code allows breakpoints only in the languages a debugger extension names, and the C# extension names C# only, so this lets breakpoints be set in the project's `.vb` files.

## Visual Basic

Every template also comes in Visual Basic: pass `-lang VB`. The VB versions share the C# templates' short names and group identities, with the language tag VB, so the IDEs offer them for Visual Basic.

```sh
dotnet new wpf-nt -lang VB -n MyApp
dotnet new wpf-nt-window -lang VB -n CustomerWindow
```

- The VB app is a desktop app (Windows, macOS, Linux): it has no `--android`, `--ios` or `--browser`, because the WPF NT project SDK generates the browser and phone entry points in C# only. It takes the other options.
- XAML is compiled by the markup compiler as in C#. As in Visual Studio's VB templates, the application is `Application.xaml` (class `Application`) and `x:Class` names the class without the root namespace (`x:Class="Window1"`), which the compiler adds.
- Fluent markup: Visual Basic picks a property over an extension method of the same name (`.Title("x")`, `.Children(...)` read the properties), so the VB markup windows set properties in `With { }`, add children with `PanelMarkup.Children(panel, ...)` and chain the other markup methods (`Cell`, `Columns`, `Rows`, `OnClick`...).

## Versioning

The pack is released with WPF NT, under the same version number. Each pack is stamped at build time with the WPF NT version it was tested against, which becomes the default of `--nt-version`, so a new project restores a known-good version. Pass `--nt-version float` to follow the newest prerelease instead.

## Build and test

```sh
dotnet pack templates/WPF-NT.Templates.csproj -c Release -p:Version=<pack version> -p:NtVersion=<WPF NT version>
templates/test.sh [--quick] [--source <local package feed>] [--nt-version <version>]
```

`test.sh` packs the templates, installs them into a private template hive, creates every project and item template with the main option combinations, builds them with warnings as errors, runs the apps headless and runs the generated UI tests. `--quick` skips the theme matrix and the browser publish. The publish workflow runs it before packing the release.

## Editing the templates

Templates live under `content/<name>/.template.config/template.json`, the Visual Basic versions under `content/<name>-vb/`. `@NT_VERSION@` and `@PDFVIEWER_VERSION@` in any template file are replaced at pack time. IDE display names and option labels come from `ide.host.json` (Visual Studio) and `dotnetcli.host.json` (CLI long names).
