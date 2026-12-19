# Bootstrap theme

`PresentationFramework.Bootstrap` is a built-in WPF NT theme that gives standard WPF controls the look of
[Bootstrap](https://getbootstrap.com) 5.3: its light and dark color modes, the native font stack at 16 px, 6 px
corners, 38 px form controls with the translucent 4 px focus ring, outline and filled buttons, form checks and
switches, nav tabs, list groups, dropdowns and tables. It styles the same controls as every other WPF NT theme:
Bootstrap components WPF has no control for (alerts, badges, cards) are not part of it.

| Dictionary | Pack URI |
| --- | --- |
| Light | `pack://application:,,,/PresentationFramework.Bootstrap;component/Themes/Bootstrap.Light.xaml` |
| Dark | `pack://application:,,,/PresentationFramework.Bootstrap;component/Themes/Bootstrap.Dark.xaml` |

| Light | Dark |
| --- | --- |
| ![Bootstrap theme, light](../images/themes/bootstrap-light.png) | ![Bootstrap theme, dark](../images/themes/bootstrap-dark.png) |

The colors and metrics are Bootstrap's (MIT); no Bootstrap files are used. Glyphs are XAML paths drawn for WPF NT's
desktop themes, and fonts are referenced by name only (Segoe UI, Roboto, Helvetica Neue, Arial, Noto Sans,
Liberation Sans: the first one installed).

## Selecting the theme

```xml
<Application ThemeMode="Bootstrap" />       <!-- follows the system light/dark setting -->
<Window ThemeMode="Bootstrap.Dark" />        <!-- or Bootstrap.Light / Bootstrap.Dark explicitly -->
```

```csharp
Application.Current.ThemeMode = ThemeMode.Bootstrap;
window.ThemeMode = new ThemeMode("Bootstrap.Light");
```

Or merge a dictionary yourself:

```xml
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <ResourceDictionary Source="pack://application:,,,/PresentationFramework.Bootstrap;component/Themes/Bootstrap.Light.xaml" />
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```

## What is styled

The control styles are shared with the Breeze theme ([BREEZE.md](BREEZE.md), "Shared styles"); in Bootstrap's
colors:

| Controls | Bootstrap look |
| --- | --- |
| Button, RepeatButton | `btn-outline-secondary`; `IsDefault`: `btn-primary`; disabled at 65 % |
| ToggleButton | outline secondary, checked: filled secondary |
| CheckBox, RadioButton, switch | `form-check-input` (1em box, 0.25em radius, primary when checked), `form-switch` (`SwitchStyle`) |
| TextBox, PasswordBox, RichTextBox, ComboBox, DatePicker | `form-control` / `form-select`: body background, `#dee2e6` border, `#86b7fe` border and focus ring while focused, gray when disabled; `AutomationProperties.HelpText` is a TextBox's placeholder |
| ListBox, ListView, TreeView | `list-group`: primary selection, tertiary background on hover |
| Menu, ContextMenu, ComboBox drop-down | `dropdown-menu`: rounded, translucent border, hover on tertiary background |
| TabControl | `nav-tabs` |
| DataGrid | `table` with `table-striped` and `table-hover` |
| Expander, GroupBox | accordion item, card with header |
| Slider, ProgressBar | `form-range`, `progress` |
| ToolTip | `tooltip` (body emphasis background) |

## Common styles

The keyed styles every WPF NT theme defines ([README.md](README.md), "Common styles"), in Bootstrap's look:
`AccentButtonStyle` (`btn-primary`), `SubtleButtonStyle` (a frameless button), `DangerButtonStyle` (`btn-danger`),
`SwitchStyle` (`form-switch`) and the type ramp `DisplayTextBlockStyle` ... `CaptionTextBlockStyle` (`display-*`,
`h1`...`h4`, body text, `small`). The theme's own names (`Bootstrap.DefaultButton`, `Bootstrap.FlatButton`,
`Bootstrap.Switch`, `Bootstrap.H1` ... `Bootstrap.H6`, `Bootstrap.Muted`, ...) are what they are built on.

## Colors

Bootstrap's colors are resources in both dictionaries, with light and dark values: `Bootstrap.Color.<Name>` (`Color`)
and `Bootstrap.Color.<Name>Brush`, for the theme colors (`Primary`, `Secondary`, `Success`, `Danger`, `Warning`, `Info`,
`Light`, `Dark`, each with `Hover`, `Active`, `Subtle`, `BorderSubtle` and `Text` shades) and the color mode
(`BodyBg`, `BodyColor`, `EmphasisColor`, `SecondaryBg`, `TertiaryBg`, `SecondaryColor`, `BorderColor`, `Link`, ...).
The colors are there for applications; the shared styles read the theme's tokens (`Bootstrap.AccentBrush`, `Bootstrap.InputBorderBrush`, ...; the list is
`TOKENS` in `eng/WPF-NT/generate-desktop-themes.py`). Both, and the metrics, are defined in
`PresentationFramework.Bootstrap/Bootstrap.theme.json` (the generator writes the dictionaries from it); a theme of
your own can extend it ([CUSTOM.md](CUSTOM.md)). Override a token or a color in the application's resources to
restyle every control that uses it:

```xml
<SolidColorBrush x:Key="Bootstrap.AccentBrush" Color="#6F42C1" />   <!-- purple accent -->
```
