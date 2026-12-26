---
name: wpf-nt-import
description: Convert a WinUI 3, UWP, Uno Platform or Avalonia app to WPF NT (WPF on Windows, macOS, Linux, Android, iOS and the browser) and finish the conversion until it builds, runs and looks like the original. Use when the user asks to import, convert, port or migrate such an app or project to WPF NT, to run wpf-nt-import, or to finish a project that has an IMPORT-REPORT.md or "wpf-nt-import" markers in its code.
---

<!-- The wpf-nt-import skill, https://wpf-nt.org/docs/importing. "wpf-nt-import install-skill" replaces this file when it changes. To keep your own edits, copy the folder under another name. -->

# Importing an app to WPF NT

WPF NT is WPF on .NET 10 for Windows, macOS, Linux, Android, iOS and the browser. Its API is WPF's, plus modern
controls in the XAML namespace `xmlns:m="urn:wpf-nt:modern"`. The `wpf-nt-import` tool converts most of a WinUI 3, UWP,
Uno Platform or Avalonia project and reports the rest. You finish the rest, run the app and compare it with the original.

An app that already uses WPF does not need this: only its project's SDK changes
(https://wpf-nt.org/docs/getting-started.md).

The project to import is the path given with this skill, or the one named in the request. With neither, look for an app of
these frameworks in the working folder, and ask when there are several.

## Rules

- Never change the original project. Work only in the converted folder.
- Do the whole job: a project that builds is not finished. It is finished when you have seen the converted app run and
  compared it with the original.
- Never drop a feature, a setting or a piece of startup code silently. When the choice changes what the app does, ask
  the user. When you cannot ask, keep going, take the option closest to the original and say so at the end.
- Do not run the original or the converted app on the user's own data. Use a copy or a test profile (for example another
  `HOME`, or the app's own data folder option).
- Look an API up instead of guessing. https://wpf-nt.org/llms.txt lists the documentation, and each page is Markdown at
  its address plus `.md` (https://wpf-nt.org/docs/modern-controls.md). As an MCP server: https://wpf-nt.org/mcp.
- Edit the converted XAML files directly, unless they are open in the WPF NT designer.

## 1. Look at the original

Find the app's project: the one with `App.xaml` or `App.axaml`. In an older Uno solution, take the head that builds for
Windows. An Avalonia app often has its views in a library and its `Main` in a separate `.Desktop` project: the converted
app needs both in one. List its windows, pages and dialogs and what each one does, its libraries (charts, icons, MVVM,
theme), its other projects and its tests.

If it builds and runs on this machine, take a screenshot of each window and page: that is what you compare with at the
end. If not, work from its XAML and the pictures in its repository.

## 2. Import

Check for the .NET 10 SDK (`dotnet --version`) and ask the user to install it if it is missing
(https://dotnet.microsoft.com/download). Then:

```sh
dotnet tool update -g IceTeaGroup.WPF-NT.Import --prerelease   # installs it when it is missing
wpf-nt-import <path to the .csproj or the folder it is in>     # writes <Name>.WpfNt next to it
```

Run the first line even when the tool is installed: this skill describes the latest version.
If the command is not found, it is in `~/.dotnet/tools`. Leave the converted folder next to the original, so that
relative project references still resolve. Import each referenced project that uses the source UI framework too, and
point the reference at its converted folder. Plain .NET libraries stay as they are.

With git, commit the untouched result when the user wants commits: your own changes are easy to review after that.

## 3. Work through the report

`IMPORT-REPORT.md` in the converted folder lists every change (`import-report.json` is the same for scripts):

- **Left**: not converted. C# has a `#warning wpf-nt-import: RULE` there, XAML a comment above the element. Entries about
  packages, references and project features are only in the report. Resolve every one and delete its marker.
- **Approximated**: converted to something close. Read what differs and check it.
- **Converted**: nothing to do.

The report does not know everything: the build finds C# that it does not list. Check these with the original yourself:

- Startup (`Main`, `App`, a separate `.Desktop` project): services, command line, single instance, theme, first window.
- Light and dark: when the app has both, put the colors in one dictionary per theme, with the same keys, and use them
  with `DynamicResource`. A brush made of a `StaticResource` color does not change with the theme.
- Fonts that came from a package of the source framework, and library packages that were removed with it.
- An updater that points at the original's releases would replace the converted app: tell the user.
- The solution file, the version file and the list of licenses.

## 4. Build

`dotnet build`, and fix the errors. XAML errors come first and hide the C# ones, so expect a second round. When the
report left a control or a library has no version for WPF NT, look for a WPF or `m:` control before writing one: there are
charts, chips, tab and navigation bars, badges, info bars, dialogs, date pickers and more
(https://wpf-nt.org/docs/modern-controls.md).

## 5. Run

These need no display. `<App>.dll` is under the converted project's `bin/Debug/net10.0`, in a folder of the platform
(`linux-x64`):

```sh
dotnet <App>.dll --shot start.png              # starts the app, saves a picture of its window, exits

dotnet tool update -g IceTeaGroup.WPF-NT.Runner --prerelease   # the wpf-nt command
wpf-nt mcp launch <App>.dll --platform headless
wpf-nt mcp tree --depth 4                      # the elements, with their ids and names
wpf-nt mcp invoke SaveButton click             # by name, or an id of the tree as "#c12"; also: mouse, keyboard, set
wpf-nt mcp screenshot -o orders.png
wpf-nt mcp exceptions                          # and: logs
wpf-nt mcp terminate
```

`wpf-nt mcp help <command>` shows the arguments. Look at every picture you take.

These fail only when the code runs:

- "A TwoWay or OneWayToSource binding cannot work on the read-only property": WPF binds `IsChecked`, `TextBox.Text`,
  `Slider.Value`, `SelectedItem` and `Expander.IsExpanded` two-way by default. Add `Mode=OneWay`.
- A resource key that is not found: the source theme's own keys (colors, spacing, text styles) do not exist in WPF NT.
  Define the ones the app uses, for light and dark.
- A dictionary merged in code: add it after the existing ones. `ThemeMode` puts the theme's dictionary first, and
  replacing that one removes the theme.
- Elements that lost their `Grid.Row`, size or style, and now overlap.
- `Close()` inside a `Closing` handler: set `e.Cancel` there and close later with `Dispatcher.BeginInvoke`.

## 6. Compare

Go through your list from step 1. Open every window, page, menu and flyout and use every control: click, type, select,
drag, resize, search, go back, close and reopen. Put each picture next to the original's, at a wide and a narrow window
size, in light and dark when the app has both. Fix what differs and look again.

Pictures do not show wrong data. When both apps run, do the same steps in both and compare what they save: edit, copy and
paste, find and replace, export. Check the keyboard after a dialog closes: in a WPF `DataGrid`, `SelectedItem` does not
move `CurrentCell`, so a paste can land in another row than the one that looks selected.

Run the project's own tests if it has any.

## 7. Report back

Tell the user, shortly and in this order:

1. Whether it builds and runs, and on which operating system you checked.
2. What works differently from the original, or is missing.
3. What you did not check.
4. How to run it.

Do not say that something works unless you saw it work.

## Tips by framework

Read the part for the app's framework. The full conversion tables are at https://wpf-nt.org/docs/importing.md.

### All of them

- `<StaticResource x:Key="A" ResourceKey="B" />` inside a dictionary can stop the build with MC1000. Put the value of `B`
  under the key `A`.
- To set `ThemeMode` from C#, add `<NoWarn>$(NoWarn);WPF0001</NoWarn>` to the project.
- WPF NT's `m:` controls take their colors from palette names (`ToggleSwitch.On`, `InfoBar.SuccessSoft`): define a brush
  with that key instead of a style (https://wpf-nt.org/docs/modern-controls.md).
- WPF's `Border` does not clip its child to its corners: `m:Layout.ClipToCornerRadius="True"`.

### Avalonia

| Avalonia | WPF NT |
|---|---|
| `OnOpened` | `OnContentRendered` |
| `OnPointerPressed`, `OnPointerMoved`, `OnPointerReleased` | `OnMouseDown`, `OnMouseMove`, `OnMouseUp` |
| `WindowClosingEventArgs` | `CancelEventArgs` in `OnClosing` |
| `ShutdownRequested` | `Application.Exit`, or `Window.Closing` |
| `ThemeVariant`, `RequestedThemeVariant` in code | `Application.ThemeMode` |
| `e.KeyModifiers` | `Keyboard.Modifiers` |
| `AddHandler(..., RoutingStrategies.Tunnel)` | The `Preview` event (`PreviewKeyDown`) |
| `window.Show(owner)` | `window.Owner = owner; window.Show();` |
| `MenuItem Header="-"`, `InputGesture` | `Separator`, `InputGestureText` with an `InputBinding` |
| `SelectableTextBlock` with inlines | A read-only `TextBox` with `Text`, or a `RichTextBox` |
| `ColorPicker` that opens from a button | `m:ColorPickerButton` |
| `StyleInclude` of a source framework's package | Not needed: delete it |
| `Classes.name="{Binding}"` | A `DataTrigger` in the element's style |
| `Transitions`, `Style.Animations` | WPF storyboards, or `m:Motion` |
| `BoxShadow` | A `DropShadowEffect` |
| Storage provider pickers | `Microsoft.Win32` dialogs with `ShowDialogAsync` |

A tray icon has no counterpart on every operating system. Without it, an app that lives in the tray needs another way to
end: ask the user, or let it end with its last window.

### WinUI 3 and UWP

| WinUI | WPF NT |
|---|---|
| `{x:Bind Method}` on an event | A `Command`, or a handler that calls the method |
| `{x:Bind Function(...)}` | A property of the view model, or a converter |
| `Header` on a `TextBox`, `ComboBox` or `Slider` | A `Label` above it |
| `x:Uid` | A binding to the string of the `.resx` file |
| `TabView`, `RelativePanel`, `TeachingTip` | `TabControl`, `Grid`, `m:Flyout` |
| `FileOpenPicker` and the other pickers | `Microsoft.Win32` dialogs with `ShowDialogAsync` |
| `ApplicationData` | A file under `Environment.SpecialFolder.ApplicationData` |
| `ThemeDictionaries` | One dictionary per theme, merged when the theme changes |

### Uno Platform

The WinUI tips apply too.

| Uno | WPF NT |
|---|---|
| Reactive feeds and states (`IListFeed`, `IState`, `FeedView`) | Observable properties and collections in the view model, with loading, empty and error states in the view |
| `Uno.Extensions` navigation | `m:NavigationShell`, or a `Frame` |
| `Uno.Extensions` hosting, logging, configuration | The `Microsoft.Extensions` packages |
| Toolkit `TabBar`, `NavigationBar`, `ChipGroup`, `Chip` | `m:TabBar`, `m:NavigationBar`, `m:ChipGroup`, `m:ChipLabel` |
| Toolkit `{utu:Responsive Narrow=, Wide=}` | The importer keeps the wide value: `m:Adaptive.StateTriggers` for the narrow layout |
| Material, Simple or Cupertino theme keys | Your own light and dark dictionaries, with colors taken from the original |
| Hot Design previews (`*Preview.xaml`) | Not needed: delete them |
