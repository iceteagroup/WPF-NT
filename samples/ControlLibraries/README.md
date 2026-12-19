# Control libraries on WPF NT

Four popular WPF control libraries, each in a small application that uses a fair part of it, taken **unmodified from
nuget.org** (no recompilation) and built with the WPF-NT project SDK. They are ordinary WPF projects as made for
Microsoft's WPF (`net8.0-windows` or `net10.0-windows`, `UseWPF`); only the `Sdk` attribute says `IceTeaGroup.WPF-NT`
(docs/MIGRATION.md). Like `samples/HelloSdk`, the folder stands alone: `global.json` (the SDK version), `NuGet.config`
(the local feed `artifacts/packages` that `eng/WPF-NT/pack-sdk.sh` writes, and nuget.org) and empty
`Directory.Build.props`/`.targets` (the repository's build settings do not apply).

| Sample | Package (nuget.org) | Build used | What it shows |
|---|---|---|---|
| [ModernWpfSample](ModernWpfSample) | ModernWpfUI 0.9.6 | `lib/net5.0-windows7.0` | NavigationView with four pages; buttons (accent), ToggleSwitch, check boxes, radio buttons, Slider, ComboBox, progress bars and ProgressRing; TextBox with header and placeholder, PasswordBox, AutoSuggestBox, NumberBox; ListView and GridView; CommandBar with AppBarButtons; ContentDialog; light and dark theme |
| [MahAppsSample](MahAppsSample) | MahApps.Metro 2.4.11, MahApps.Metro.IconPacks.Material 6.2.1 | `lib/netcoreapp3.1` (ControlzEx 4.4.0) | MetroWindow with window commands; MetroAnimatedTabControl; square, accent and circle buttons, ToggleSwitch, NumericUpDown, Badged; TextBox with watermark and clear button, DateTimePicker, RangeSlider, ProgressRing; Tiles; DataGrid; a Flyout; a message dialog through DialogCoordinator; light and dark theme |
| [WpfUiSample](WpfUiSample) | WPF-UI 4.3.0 | `lib/net10.0-windows7.0` | FluentWindow with TitleBar and NavigationView (six pages); buttons in every appearance, ToggleSwitch, NumberBox, PasswordBox, AutoSuggestBox; InfoBars, ProgressRing; Card, CardExpander, CardAction; ListView and DataGrid; Snackbar; ContentDialog; light and dark theme |
| [MaterialDesignSample](MaterialDesignSample) | MaterialDesignThemes 5.4.0 (with MaterialDesignColors) | `lib/net10.0-windows7.0` | Material Design 3 theme (BundledTheme); ColorZone app bar with PopupBox; tabs; raised, flat, outlined and floating action buttons, PackIcons; switches, sliders, outlined ComboBox; filled and outlined text fields, password boxes, DatePicker, TimePicker; chips; cards; ListBox and DataGrid; Snackbar; DialogHost dialog; light and dark theme |

```sh
eng/WPF-NT/make-prebuilt.sh /tmp/wpfnt-prebuilt && eng/WPF-NT/pack-sdk.sh --x64 /tmp/wpfnt-prebuilt   # the IceTeaGroup.WPF-NT package
dotnet run --project samples/ControlLibraries/ModernWpfSample
```

Two of the four need the SDK's choice of a package's Windows build (docs/PACKAGING.md, "Third-party WPF packages"):
ModernWpfUI also has a `netcoreapp3.0` build that references the Windows Runtime contracts (NETSDK1149), and
MaterialDesignThemes has build files for any framework, so that NuGet resolved no assembly for it.

## Screenshots

Linux, Xvfb (no window manager: the windows have no system title bar and stay inactive), clicks with xdotool.

| | |
|---|---|
| ![ModernWpf: basic input](../../docs/images/control-libraries/modernwpf-basic.png) | ![ModernWpf: collections, dark](../../docs/images/control-libraries/modernwpf-collections-dark.png) |
| ![ModernWpf: text input](../../docs/images/control-libraries/modernwpf-text.png) | ![ModernWpf: ContentDialog](../../docs/images/control-libraries/modernwpf-dialog.png) |
| ![MahApps.Metro: buttons](../../docs/images/control-libraries/mahapps-buttons.png) | ![MahApps.Metro: inputs, dark](../../docs/images/control-libraries/mahapps-inputs-dark.png) |
| ![MahApps.Metro: Flyout](../../docs/images/control-libraries/mahapps-flyout.png) | ![MahApps.Metro: message dialog](../../docs/images/control-libraries/mahapps-dialog.png) |
| ![WPF UI: basic input](../../docs/images/control-libraries/wpfui-basic.png) | ![WPF UI: basic input, dark](../../docs/images/control-libraries/wpfui-basic-dark.png) |
| ![WPF UI: cards and Snackbar](../../docs/images/control-libraries/wpfui-cards.png) | ![WPF UI: ContentDialog](../../docs/images/control-libraries/wpfui-dialog.png) |
| ![Material Design: buttons and selection](../../docs/images/control-libraries/materialdesign-buttons.png) | ![Material Design: lists, dark](../../docs/images/control-libraries/materialdesign-lists-dark.png) |
| ![Material Design: text fields and chips](../../docs/images/control-libraries/materialdesign-inputs.png) | ![Material Design: DialogHost dialog](../../docs/images/control-libraries/materialdesign-dialog.png) |

More in `docs/images/control-libraries/`.

## Known differences

- ModernWpf's navigation and command icons are drawn with the Segoe MDL2 Assets font, which Linux does not have: the
  icons show other characters. MahApps' clear-text button uses Marlett for its "x" and shows an "r".
- Material Design: the strip behind the tab headers is drawn in the theme's foreground colour (black in the light
  theme, white in the dark one), so the headers are hard to read. Not investigated yet.
- WPF UI: an indeterminate ProgressBar does not show, and a `PasswordBox` with `Width="360"` is drawn about 140 px
  wide. Not investigated yet.
- MahApps.Metro: a thin light line along the right and bottom edges of the window. Not investigated yet.
