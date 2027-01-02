# Custom themes

An application can have a theme of its own, built on the desktop themes ([Bootstrap](BOOTSTRAP.md) or
[Breeze](BREEZE.md)): its own colors, fonts, type scale, corner radii, focus ring, sizes and glyphs, with the control
styles the two themes share. A custom theme is a **theme definition**, a JSON file, from which
`eng/WPF-NT/generate-desktop-themes.py` writes the two theme dictionaries (light and dark). The application registers
them as a theme family and selects it like WPF NT's themes:

```xml
<Application ThemeMode="Contoso" />              <!-- or "Contoso.Light", "Contoso.Dark" -->
```

The [theme builder](THEME-BUILDER.md) (`samples/ThemeBuilder`) edits definitions with a live preview and exports
their XAML. Bootstrap and Breeze are defined the same way (`PresentationFramework.Bootstrap/Bootstrap.theme.json`,
`PresentationFramework.Breeze/Breeze.theme.json`), and a definition is what a theme builder edits: its format is
described by a JSON schema, `src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/theme.schema.json` (generated with the
themes, so it lists every token, metric and glyph).

## A definition

```json
{
  "$schema": "../../src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/theme.schema.json",
  "name": "Contoso",
  "extends": "Bootstrap",
  "palette": {
    "Brand": { "light": "#6B2FBA", "dark": "#B48BFF" },
    "BrandHover": { "light": "#5A27A0", "dark": "#C4A3FF" }
  },
  "tokens": {
    "Accent": "Brand",
    "DefaultBackground": "Brand",
    "DefaultHoverBackground": "BrandHover",
    "FocusRing": "Brand@0.25"
  },
  "metrics": { "CornerRadius": 12, "FontFamily": "Inter, Segoe UI, Arial" },
  "glyphs": { "Check": "M3,8.5 L6.5,12 L13,4" }
}
```

`tests/WPF-NT/Modern/Themes/Contoso.theme.json` is a complete example (the tests load it).

| Field | |
| --- | --- |
| `name` | The theme family: the theme modes `<name>`, `<name>.Light` and `<name>.Dark`, and the prefix of its resource keys (`Contoso.AccentBrush`). A letter followed by letters, digits or underscores; not a theme mode or family of WPF or WPF NT (`None`, `Light`, `Dark`, `System`, `Native`, `Fluent`, `Android`, `iOS`, `Bootstrap`, `Breeze`, `Neumorphic`). |
| `extends` | `"Bootstrap"`, `"Breeze"` or the path of another definition (relative to this one): its palette, tokens, metrics and glyphs, which this definition's entries override. A definition without `extends` gives every token and metric. |
| `palette` | Named colors for the tokens to use, `"#RRGGBB"` or `"#AARRGGBB"`, or `{"light": ..., "dark": ...}`. Each is also a resource: `<paletteKeyPrefix><Name>` (`Color`) and `...Brush`. |
| `paletteKeyPrefix` | The key prefix of the palette's resources; default `<name>.Color.`. |
| `tokens` | The colors the control styles use (below). |
| `metrics` | Fonts, the type scale, shapes and sizes (below). |
| `glyphs` | Path data replacing the shared glyphs (below). |
| `description` | Text for the generated files' header. |
| `kdeColorScheme` | Breeze's own: its palette is KDE color roles, which ThemeManager replaces with the user's color scheme on KDE Plasma. |

### Colors

A token's value is a color reference:

- `"#RRGGBB"` or `"#AARRGGBB"`;
- a palette name, `"Brand"` (with `extends`, the palette names of the base theme too: Bootstrap's `Primary`, `BodyBg`,
  `BorderColor`, ...; Breeze's KDE roles `View.BackgroundNormal`, `Window.ForegroundNormal`, ...);
- either with an opacity, `"Brand@0.25"` (25 % of the color's opacity);
- or `{"light": ..., "dark": ...}`, a reference per variant.

The tokens (`TOKENS` in the generator; each is a `Color` resource `<name>.<Token>` and a brush `<name>.<Token>Brush`):

| Group | Tokens |
| --- | --- |
| Window and views | `WindowBackground`, `WindowForeground`, `ViewBackground`, `ViewForeground`, `ViewAlternate` (alternate rows), `HeaderBackground`, `HeaderForeground` |
| Buttons | `ControlBackground`, `ControlForeground`, `ControlBorder`, and their `Hover`, `Pressed` and `Checked` states (`ControlHoverBackground`, ...); the default button `DefaultBackground`, `DefaultForeground`, `DefaultBorder`, `DefaultHoverBackground`, `DefaultPressedBackground` |
| Text fields | `InputBackground`, `InputForeground`, `InputBorder`, `InputHoverBorder`, `InputFocusBorder` |
| States | `DisabledBackground`, `DisabledForeground`, `MutedForeground`, `Border`, `HoverBackground`, `HoverForeground`, `FocusRing`, `Link` |
| Accent and selection | `Accent`, `OnAccent`, `AccentSoft`, `OnAccentSoft`, `SelectionBackground`, `SelectionForeground` |
| Status | `Danger`, `Success`, `Warning`, `Info`, their `Soft` backgrounds (`DangerSoft`, ...), `DangerFill`, `OnDangerFill` |
| Popups | `TooltipBackground`, `TooltipForeground`, `TooltipBorder`, `PopupBackground`, `PopupBorder` |
| Check boxes, switches, sliders | `TrackBackground`, `CheckBackground`, `CheckBorder`, `CheckedBackground`, `CheckedBorder`, `CheckMark`, `SwitchTrack`, `SwitchTrackBorder`, `SwitchKnob`, `SwitchCheckedTrack`, `SwitchCheckedKnob` |
| Scroll bars and tabs | `ScrollThumb`, `ScrollThumbHover`, `TabBackground`, `TabForeground`, `TabSelectedBackground`, `TabSelectedForeground`, `TabBorder` |

The tokens also give the theme's system colors (`SystemColors.HighlightBrushKey`, ...) and the palette of the modern
controls (`ChipLabel`, `KpiPanel`, `ChartView`, ...: docs/MODERN.md, "Colors"), so they follow the theme.

### Metrics

| Metric | Type | Bootstrap | Breeze |
| --- | --- | --- | --- |
| `FontFamily`, `MonospaceFontFamily` | font family list | `Segoe UI, Roboto, ...` | `Noto Sans, ...` |
| `FontSize`, `SmallFontSize` | pixels | 16, 14 | 13.333, 11.333 |
| `DisplayFontSize`, `H1FontSize` ... `H6FontSize`, `LeadFontSize` | pixels | 58, 40 ... 16, 20 | 34, 24 ... 13.333, 16 |
| `HeadingFontWeight` | `Thin` ... `Normal`, `Medium`, `SemiBold`, `Bold` ... `Black` | `Medium` | `Normal` |
| `CornerRadius`, `SmallCornerRadius`, `LargeCornerRadius` | corner radius | 6, 4, 8 | 3, 2, 5 |
| `TopCornerRadius` (tab headers) | corner radius | `6,6,0,0` | `3,3,0,0` |
| `FocusRingCornerRadius` | corner radius | 10 | 3 |
| `FocusRingThickness`, `FocusRingMargin` (negative: outside the control) | thickness | 4, -4 | 1, 0 |
| `ControlHeight`, `CheckSize`, `ScrollBarSize` | pixels | 38, 16, 12 | 30, 18, 9 |
| `ButtonPadding`, `InputPadding`, `ItemPadding`, `MenuItemPadding`, `TabPadding` | thickness | `12,6`, `12,6`, `16,8`, `16,4`, `16,8` | `8,4`, `6,4`, `8,5`, `8,4`, `12,6` |
| `BarMaterial`, `PanelMaterial` (`None`, `Glass`, `FrostedGlass`, `Acrylic`, `Metal`: [what floats over the content](README.md#what-floats-over-the-content)) | [material](../MATERIALS.md) | `None` | `None` |
| `MaterialCornerRadius` (default: `LargeCornerRadius`) | corner radius | 8 | 5 |

A corner radius or thickness is a number, or one, two or four numbers as text (`"8,4"`, `"12,12,0,0"`).

### Glyphs

The glyphs of the controls (`Check`, `Dash`, `ChevronDown`, `ChevronUp`, `ChevronRight`, `ChevronLeft`, `Close`,
`Calendar`, `Gripper`) are stroked paths on a 16 x 16 grid (`Themes/DesktopShared/Styles/Glyphs.xaml`); a definition
replaces them with path data of its own.

### Control templates

The definition changes values, not the structure of the controls. For that, put XAML next to the definition: a
`Styles/<Name>.xaml` replaces the shared file of that name (`Styles/TabControl.xaml` for tabs of a different shape), and
other `Styles/*.xaml` are added. They are written like the shared styles (`Themes/DesktopShared/Styles`), with the key
prefix `Theme.`, and may use only the namespaces of those files.

## Generating

```sh
python3 eng/WPF-NT/generate-desktop-themes.py --theme Themes/Contoso.theme.json --out Themes
```

writes `Themes/Contoso.Light.xaml` and `Themes/Contoso.Dark.xaml` (without `--out`: a `Themes` folder next to the
definition). Each is self-contained: the palette, the tokens, the metrics and every control style. The generator checks
the definition first (unknown or missing tokens and metrics, colors, references to palette names, path data) and
reports what is wrong; `--check` reports whether the files are up to date without writing them.

## Using

Compile the two dictionaries into the application (in a WPF NT application every `.xaml` file is a `Page` already), register the
family before a theme mode names it, and select it:

```csharp
public partial class App : Application
{
    public App()
    {
        // Themes/Contoso.Light.xaml and Themes/Contoso.Dark.xaml in this assembly.
        WpfNt.Theming.ThemeFamilies.Register("Contoso", typeof(App).Assembly.GetName().Name);
    }
}
```

```xml
<Application x:Class="MyApp.App" ThemeMode="Contoso" ... />
```

- The application's constructor runs before `InitializeComponent` sets `ThemeMode` from XAML (if the constructor calls
  `InitializeComponent` itself, register before that call).
- `ThemeFamilies.Register(name, lightUri, darkUri)` takes the two dictionaries' URIs instead: pack URIs (relative ones,
  `/MyApp;component/Branding/Light.xaml`, are of the application) or file URIs of loose XAML, which needs no
  compilation (a theme chosen at run time, or one being edited).
- The modes work like those of WPF NT's themes: `Contoso` follows the system's light/dark setting, `Contoso.Light` and
  `Contoso.Dark` fix it, `Window.ThemeMode` selects it for one window, and names are case-insensitive in XAML.
- Registration is for the process. Registering the same name with the same dictionaries again does nothing; with
  others it throws `InvalidOperationException`. `ThemeFamilies.IsRegistered` and `ThemeFamilies.Names` list the
  families.
- The application can still override a token in its own resources (`<SolidColorBrush x:Key="Contoso.AccentBrush" ... />`).

The example (`tests/WPF-NT/Modern/Themes/Contoso.theme.json`), rendered by `DesktopThemeTests.CustomThemeFamily`:

| Light | Dark |
| --- | --- |
| ![Contoso, light](../images/themes/contoso-light.png) | ![Contoso, dark](../images/themes/contoso-dark.png) |

## Limits

- Custom themes build on the desktop themes. The Android and iOS themes have their own generators and styles, and
  Fluent and the classic WPF themes have no definition: only Fluent's accent color can be changed
  (`WpfNt.Theming.Accent`, README.md).
- `kdeColorScheme` is Breeze's: a theme that extends Breeze has its colors, not the user's KDE color scheme.
- Values written in the shared styles themselves (border thicknesses, a glyph's stroke width, the shadows of menus) are
  not metrics yet; a `Styles/` file changes them.
