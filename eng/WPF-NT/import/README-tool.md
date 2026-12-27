[![WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install.](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/banner/banner-dark.svg)](https://wpf-nt.org)

[Live demo](https://wpf-nt.org) · [Gallery](https://wpf-nt.org/gallery) · [Docs](https://wpf-nt.org/docs/) · [Designer](https://wpf-nt.org/gallery#designer)

# IceTeaGroup.WPF-NT.Import

**Convert a WinUI 3, UWP, Avalonia or Uno Platform project to a WPF NT project.**
wpf-nt-import rewrites the project, its XAML and its C# for [WPF-NT](https://www.nuget.org/packages/IceTeaGroup.WPF-NT), WPF
rebuilt for every platform, and writes a report of what it converted, what it approximated and what it left for you.
The converted project is an ordinary WPF NT project: it builds and runs wherever WPF NT does.

![A WinUI 3 window's XAML next to the WPF NT XAML wpf-nt-import wrote for it: x:Bind became Binding, ThemeResource DynamicResource, NumberBox m:NumericUpDown; a TextBox header and a TeachingTip were left with wpf-nt-import markers](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/import/before-after.svg)

![The converted WinUI 3 sample running on WPF NT: an InfoBar, a ToggleSwitch, a NumericUpDown, a slider, a search box with placeholder and the orders list](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/import/converted-app.png)

The WinUI 3 sample of WPF NT's tests, converted, its two left items fixed by hand, and run on Windows.

## Quick start

```sh
dotnet tool install -g IceTeaGroup.WPF-NT.Import --version @VERSION@
wpf-nt-import MyApp/MyApp.csproj        # or the project's folder: writes MyApp.WpfNt/ next to it
cd MyApp.WpfNt
dotnet build                            # what was left in C# shows as build warnings "wpf-nt-import: RULE ..."
```

Your source project is never changed. Open IMPORT-REPORT.md in the converted folder: each rule there explains one
change and where it was made (file and line).

## What it converts

- **WinUI 3** (Microsoft.UI.Xaml, Windows App SDK) and **UWP** (Windows.UI.Xaml).
- **Uno Platform**, with the rules of WinUI, whose API it implements: Uno.Sdk single projects and the older layout with a
  shared project.
- **Avalonia** (.axaml, &lt;Style Selector="Button.primary:pointerover"&gt;, Classes="..."), and other XAML dialects with
  CSS-like selector styles.

The tool recognizes the source framework by itself: there is no option to choose it.

For each project it converts:

- **The project** becomes &lt;Project Sdk="IceTeaGroup.WPF-NT"&gt; targeting net10.0, with a global.json that pins the WPF-NT
  version. The source framework's packages are removed and the others are kept.
- **XAML**: namespaces, {x:Bind}, {ThemeResource}, visual states and adaptive triggers, spacing and padding,
  placeholders, flyouts, NavigationView, InfoBar, ContentDialog, NumberBox and many other controls. Selector
  styles become WPF styles with triggers.
- **C#**: namespaces, the dispatcher, the application's startup, navigation, value converters, event arguments and
  ms-appx:/// paths.
- **Resources**: images, fonts and .resw files.

## What you get

| File | What |
|---|---|
| &lt;Name&gt;.csproj, global.json | the WPF NT project |
| \*.xaml, \*.cs | the converted XAML and C# |
| IMPORT-REPORT.md, import-report.json | everything converted, approximated or left, by rule, file and line |
| .wpf-nt-import/ | analyzers that warn, at build time, about differences between WPF and the source framework |

**Left** items are marked where they occur: a &lt;!-- wpf-nt-import: RULE --&gt; comment in XAML, a
#warning wpf-nt-import: RULE in C#. Only the C# ones show as build warnings; items of the project itself (packages,
references) are only in the report. Each marker links to its rule in the report. The conversion works on names: the
source framework does not need to be installed.

## Let an AI agent do it

```sh
wpf-nt-import install-skill
```

It installs the wpf-nt-import skill for the agents it finds (Claude Code, GitHub Copilot, Cursor, Codex, Gemini CLI,
Junie). Start a new session and ask: "import MyApp to WPF NT", or in Claude Code: /wpf-nt-import MyApp. The agent runs this tool, works through the report, fixes
the build, runs the app and compares it with the original. For another agent, name its skills folder:
wpf-nt-import install-skill &lt;folder&gt;. To remove the skill: wpf-nt-import uninstall-skill.

## Options

| Option | What |
|---|---|
| -o, --output &lt;folder&gt; | where to write the converted project (default: &lt;Name&gt;.WpfNt next to the source) |
| --force | write into a folder that is not empty |
| --sdk-version &lt;version&gt; | the WPF-NT version to write in global.json (default: this tool's version) |
| --no-analyzers | do not add the analyzers |
| --version | print the tool's version |

## Requirements

.NET 10 SDK on Windows, Linux or macOS.

Website: [wpf-nt.org](https://wpf-nt.org) · Documentation:
[MIGRATION.md](https://github.com/iceteagroup/WPF-NT/blob/main/docs/MIGRATION.md#converting-other-xaml-projects-wpf-nt-import)
· License: [MIT](https://github.com/iceteagroup/WPF-NT/blob/main/LICENSE.TXT)

Created by Gianluca Pivato (Ice Tea Group), developed together with Claude (Anthropic's AI model). Copyright (c) Ice Tea Group LLC, MIT license.
