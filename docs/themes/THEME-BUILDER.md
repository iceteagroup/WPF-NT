# Theme builder

`samples/ThemeBuilder` is a WPF NT application that creates and edits custom desktop themes
([CUSTOM.md](CUSTOM.md)) with a live preview of the standard and modern controls, and exports their XAML:

```sh
dotnet build samples/ThemeBuilder -c Release -p:Platform=x64
dotnet artifacts/bin/ThemeBuilder/x64/Release/net10.0/ThemeBuilder.dll                    # a new theme based on Bootstrap
dotnet artifacts/bin/ThemeBuilder/x64/Release/net10.0/ThemeBuilder.dll Violet.theme.json  # open a definition
```

(add `-p:WpfNtPrebuilt=<folder>` to build against a prebuilt WPF NT, as the samples do.)

A theme made with the builder is a **theme definition**: a base theme (Bootstrap or Breeze) and the values that
replace or add to it, so it holds only what differs:

```json
{
  "name": "Violet",
  "extends": "Bootstrap",
  "palette": { "Primary": "#7C3AED", "PrimaryHover": "#6931C9" },
  "metrics": { "CornerRadius": 12, "SmallCornerRadius": 8, "LargeCornerRadius": 16, "TopCornerRadius": "12,12,0,0" }
}
```

**File > Export XAML** writes the theme's two dictionaries, `Violet.Light.xaml` and `Violet.Dark.xaml`: the same files
`python3 eng/WPF-NT/generate-desktop-themes.py --theme Violet.theme.json` writes. An application compiles them (or
loads them as loose XAML), registers them and selects the theme:

```csharp
WpfNt.Theming.ThemeFamilies.Register("Violet", typeof(App).Assembly.GetName().Name);   // Themes/Violet.*.xaml
```

```xml
<Application ThemeMode="Violet" />
```

![A new theme](../images/theme-builder/new-theme.png)

## Editors

| Page | What it edits |
| --- | --- |
| Quick | The name (the theme mode, and the prefix of the resource keys), the description and the base theme; the accent color, typed, picked or from presets, with the colors the base derives from it (Bootstrap: primary and its hover, active, subtle, text and border shades, links, the focus ring and the focused field border, by Bootstrap's own formulas; Breeze: the focus and hover decorations and the selection), and dark text on a light accent; the contrast check; the main colors in light and dark; the corner radius (the small and large radii, tab headers and focus ring follow), the font, the font size (the type scale follows), the heading weight and the control height (the paddings follow). |
| Palette | Every named color of the theme, the base's and its own, in light and dark: a swatch with a color picker and the value (`#RRGGBB`, `#AARRGGBB`); the base value; "Reset" removes an override, "Remove" a color of its own. "New color" adds one. Below the list: the tokens that use the color being edited. |
| Tokens | The colors of the control styles, in their groups (window and views, buttons, text fields, states, accent and selection, status, popups, check boxes and switches, scroll bars and tabs): a color or a palette name, either with `@opacity` (`Primary@0.25`), per variant; the swatch shows the color it resolves to and picks a color for that variant. |
| Metrics | Fonts, the type scale, corner radii, the focus ring, sizes and paddings, with the base values. |
| Glyphs | The glyphs of the controls (check mark, chevrons, close, calendar...) as path data, drawn next to the base's. |
| JSON | The definition as it is saved; edited and applied as a whole. |

Values the definition sets are bold. Pages filter by name or value, and to the overridden values; the tokens also by
group. A value is taken on Enter or when the field is left (Escape restores it). Edit has undo and redo (Ctrl+Z,
Ctrl+Y) of every change: a slider dragged is one step. A definition can be dropped on the window, and File > Open
recent lists the last eight files (kept in the user's application data folder, `WPF-NT/ThemeBuilder/settings.json`).

A value the generator does not accept (a size that is not a number, a palette name that does not exist, an opacity
above 1, an unknown glyph...) is reported above the editors and in the status bar with what is wrong; the preview keeps
the last theme without errors, and Export XAML waits for the error to be fixed.

![A violet accent on Bootstrap, rounder corners and a larger font](../images/theme-builder/violet-quick.png)

### Contrast

The quick page rates the text colors on their backgrounds with the WCAG 2 contrast ratio, in light and dark: text,
window text, field text, muted text, disabled text, selected text, buttons, the default button, text on the accent,
headers, tooltips and links. AA needs 4.5 : 1 (3 : 1 for large text, and for disabled text, which is held to that),
AAA 7 : 1. Translucent colors are measured over what is under them.

## Preview

Every change reaches the preview a quarter of a second after it is made: the builder generates the theme's dictionary
as the exported file would be (`ThemeGenerator`, below), loads it with `XamlReader` and puts it on the preview, so the
preview is the theme as an application gets it. **Light** and **Dark** (F8, Shift+F8) switch the variant; **Compare
with base** (F7) shows the base theme, to see what the theme changes; F5 generates it again.

The preview pages: controls (buttons with the accent, subtle and danger styles, check boxes, radio buttons, switches,
text and password boxes, combo boxes, a date picker, a slider, progress bars, the calendar, a link); lists and data (a
list box, a tree, a data grid with a check box column, a list view); menus and containers (a menu, a context menu, a
tool bar, a status bar, tabs, an expander, a group box, a tooltip); type and the modern controls (the type ramp,
chips, a segmented button, a stepper, a KPI panel, a gauge, a meter).

![The tokens, the preview in dark](../images/theme-builder/violet-tokens-dark.png)

![A theme based on Breeze: its palette of KDE roles, and a context menu](../images/theme-builder/teal-breeze-palette.png)

![The metrics: a serif font and taller controls](../images/theme-builder/teal-metrics.png)

## The generator in C#

`samples/ThemeBuilder/Generator` is `eng/WPF-NT/generate-desktop-themes.py` in C#: it reads that script's tables
(`src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/theme-tables.json`, which the script writes), the shared styles and
the built-in definitions, embedded in the builder, and checks and writes definitions as the script does, character for
character (the self-test compares its output with the script's files). The builder needs no Python.

## Self-test

`--selftest` checks the builder end to end with the headless platform: the generator's output against the script's
files (Bootstrap's and Breeze's dictionaries and the custom theme of the tests), every dictionary loaded; the built-in
definitions read and written back unchanged; references, contrast and the accent formulas (Bootstrap's own primary
gives Bootstrap's shades); definitions with errors reported; and the real window driven: an accent typed and reaching
the preview, a light accent getting dark text, undo and redo, a palette color and a token typed, a size that is not a
number reported, a slider drag as one undo step, light, dark and compare, Ctrl+Z, Ctrl+Y and F7, the JSON page, a
definition saved and opened again, the theme exported, registered with `ThemeFamilies.Register` and selected by a
window. It prints one line per check and exits with the number of failures; CI runs it.

```sh
dotnet artifacts/bin/ThemeBuilder/x64/Release/net10.0/ThemeBuilder.dll --selftest
```

## Pictures

The pictures are rendered with the headless platform:

```sh
dotnet artifacts/bin/ThemeBuilder/x64/Release/net10.0/ThemeBuilder.dll --shots docs/images/theme-builder
```
