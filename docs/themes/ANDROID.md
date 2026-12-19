# Android theme

`PresentationFramework.Android` is a built-in WPF NT theme that gives standard WPF controls the look of a native
Android app: Material 3 ("Material You") with the baseline color scheme, tonal surfaces, pill buttons, filled and
outlined text fields with floating labels, Material check boxes, radio buttons and switches, state layers, overlay
scroll bars, the Material type scale and 48 dp touch targets. It is modelled on WPF's Fluent theme: one file per
control group in `src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.Android/Styles/*.xaml`, assembled into two self-contained
dictionaries:

| Dictionary | Pack URI |
| --- | --- |
| Light | `pack://application:,,,/PresentationFramework.Android;component/Themes/Android.Light.xaml` |
| Dark | `pack://application:,,,/PresentationFramework.Android;component/Themes/Android.Dark.xaml` |

| Light | Dark |
| --- | --- |
| ![Android theme, light](../images/themes/android-light.png) | ![Android theme, dark](../images/themes/android-dark.png) |

No Google assets are used: the glyphs (check marks, chevrons, drop-down arrows, the calendar and overflow icons) are
XAML paths drawn for this theme, and fonts are referenced by name only.

## Selecting the theme

With the theme mode (see [README.md](README.md)):

```xml
<Application ThemeMode="Android" />    <!-- follows the system light/dark setting -->
<Window ThemeMode="Android.Dark" />     <!-- or Android.Light / Android.Dark explicitly -->
<Application ThemeMode="Native" />     <!-- Android on Android, iOS on iOS, Fluent elsewhere -->
```

```csharp
Application.Current.ThemeMode = ThemeMode.Android;
window.ThemeMode = new ThemeMode("Android.Light");
```

`ThemeMode` is experimental WPF API (diagnostic `WPF0001`, which WPF NT projects suppress). Setting it back to
`None` removes the dictionary. Without the theme mode, merge a dictionary yourself:

```xml
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <ResourceDictionary Source="pack://application:,,,/PresentationFramework.Android;component/Themes/Android.Light.xaml" />
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```

Every WPF NT application references the assembly (`eng/WPF-NT/WpfNtApp.targets`, the prebuilt folder and the
package); trimmed and AOT builds keep it whole (`eng/WPF-NT/WpfNt.Trimming.targets`).

## What is styled

| Group | Controls and look |
| --- | --- |
| Window | `Window`, `Page`, `UserControl`: surface color, on-surface text, Roboto, 14 dp body text |
| Buttons | `Button` (tonal; `IsDefault` filled), `RepeatButton` (tonal), 40 dp fully rounded, 24 dp insets, label large; keyed `Material.FilledButton`, `Material.TonalButton`, `Material.OutlinedButton`, `Material.TextButton`, `Material.ElevatedButton`, `Material.IconButton`, `Material.FilledIconButton`, `Material.Fab` (56 dp, 16 dp corners); `AccentButtonStyle` (Fluent's key) is the filled button |
| Toggles | `ToggleButton` (outlined; checked on secondary container, as a segmented button); `Material.Switch` (alias `SwitchStyle`) for a `ToggleButton` or `CheckBox`: a 52 x 32 track and handle, label at the start |
| Selection | `CheckBox` (18 dp box, 2 dp corners, check and mixed marks), `RadioButton` (20 dp ring and dot), both in a 40 dp state layer |
| Text fields | `TextBox`, `PasswordBox`: filled fields (56 dp, surface container highest, 4 dp top corners, an active indicator that turns 2 dp primary on focus and error on validation errors); `Material.OutlinedTextBox`, `Material.OutlinedPasswordBox`; `RichTextBox`: outlined. The label is `AutomationProperties.HelpText`, which `TextInput.Placeholder` sets when the application does not (docs/themes/README.md, "Placeholder text"): it rests in the empty field and floats to the top when the field has focus or text (a password box's label always floats). With both a help text and a placeholder, the label is the help text |
| Pickers | `ComboBox` (exposed drop-down menu: a filled field with a drop-down arrow; editable too), `DatePicker` (a filled field with a calendar button), `Calendar` (title-small header with chevron buttons, 40 dp round days: today ringed, the selection filled in primary; month and year pills) |
| Lists | `ListBox`, `ListView`, `TreeView`: 48 dp items with 16 dp insets, a state layer, the selection on secondary container (a pill in trees, with a turning chevron); `ListView` with `GridView`: title-small column headers, 52 dp rows with dividers |
| Tables | `DataGrid`: 56 dp column headers over a divider, 52 dp rows with outline-variant lines, 16 dp cell insets, a sort arrow, the selection on secondary container, overlay scroll bars |
| Menus | `Menu` (surface container bar of 40 dp pill items), `MenuItem` drop-downs, submenus and `ContextMenu`: Material menus (surface container, 16 dp corners, shadow, 48 dp items with a check or icon column, body-large labels, shortcuts and a submenu arrow); separators |
| Navigation | `TabControl`: primary tabs (48 dp, title small, a 3 dp primary indicator under the selected label, a divider); tabs on the left or right look like navigation rail items; `ToolBar`: a rounded surface-container bar of icon/text buttons with an overflow menu |
| Feedback | `ProgressBar` (4 dp linear indicator on secondary container; indeterminate: a moving bar), `Slider` (4 dp track, active part in primary, 20 dp handle with a 40 dp state layer; vertical and ticks), `ToolTip` (plain tooltip: inverse surface, 4 dp corners, body small) |
| Containers | `Expander` (56 dp header, a chevron that turns, on a 12 dp surface-container-low card), `GroupBox` (outlined card, title-small primary header), `StatusBar`, `Separator`, `GridSplitter`, `ResizeGrip`, `Label`, `Hyperlink` |
| Cards | `Border` styles `Material.FilledCard`, `Material.OutlinedCard`, `Material.ElevatedCard` |
| Text | `TextBlock` styles for the type scale: `Material.DisplayLarge` ... `Material.LabelSmall` |

State layers follow Material 3: the content color at 8 % on hover, 10-12 % on focus and press; disabled content is
on-surface at 38 %, disabled containers on-surface at 12 %. Focus rings are 3 dp, in the secondary color, 2 dp outside
the control (pill-shaped for buttons).

## Color roles

The dictionaries define each Material 3 role of the baseline scheme (seed `#6750A4`) as a `Color`
(`Material.<Role>`) and a `SolidColorBrush` (`Material.<Role>Brush`); the styles use the brushes as dynamic resources,
so an application re-colors the theme by defining brushes with the same keys (for example from its own seed color):

| Roles | Light | Dark |
| --- | --- | --- |
| `Primary`, `OnPrimary`, `PrimaryContainer`, `OnPrimaryContainer` | `#6750A4` `#FFFFFF` `#EADDFF` `#21005D` | `#D0BCFF` `#381E72` `#4F378B` `#EADDFF` |
| `Secondary`, `OnSecondary`, `SecondaryContainer`, `OnSecondaryContainer` | `#625B71` `#FFFFFF` `#E8DEF8` `#1D192B` | `#CCC2DC` `#332D41` `#4A4458` `#E8DEF8` |
| `Tertiary`, `OnTertiary`, `TertiaryContainer`, `OnTertiaryContainer` | `#7D5260` `#FFFFFF` `#FFD8E4` `#31111D` | `#EFB8C8` `#492532` `#633B48` `#FFD8E4` |
| `Error`, `OnError`, `ErrorContainer`, `OnErrorContainer` | `#B3261E` `#FFFFFF` `#F9DEDC` `#410E0B` | `#F2B8B5` `#601410` `#8C1D18` `#F9DEDC` |
| `Surface`, `OnSurface`, `SurfaceVariant`, `OnSurfaceVariant` | `#FEF7FF` `#1D1B20` `#E7E0EC` `#49454F` | `#141218` `#E6E0E9` `#49454F` `#CAC4D0` |
| `SurfaceContainerLowest` ... `SurfaceContainerHighest` | `#FFFFFF` `#F7F2FA` `#F3EDF7` `#ECE6F0` `#E6E0E9` | `#0F0D13` `#1D1B20` `#211F26` `#2B2930` `#36343B` |
| `Outline`, `OutlineVariant` | `#79747E` `#CAC4D0` | `#938F99` `#49454F` |
| `InverseSurface`, `InverseOnSurface`, `InversePrimary` | `#322F35` `#F5EFF7` `#D0BCFF` | `#E6E0E9` `#322F35` `#6750A4` |
| `Success`/`Warning` (+ `On`, `Container`, `OnContainer`; for the modern controls) | `#386A20` / `#7D5700` | `#9CD67D` / `#F5BD48` |

Also: `SurfaceDim`, `SurfaceBright`, `Scrim`, `Shadow`; state brushes (`Material.OnSurfaceHoverBrush`,
`Material.OnSurfacePressedBrush`, `Material.PrimaryHoverBrush`, ..., `Material.DisabledContentBrush`,
`Material.DisabledContainerBrush`, `Material.SelectionBrush`, `Material.ScrimLayerBrush`); `Material.IsDark`
(`bool`); the font (`Material.FontFamily`: "Roboto, Noto Sans, Segoe UI"), type-scale sizes
(`Material.BodyMediumFontSize`, ...) and shapes (`Material.ShapeSmall` ... `Material.ShapeFull`). The system colors
(`SystemColors.WindowBrushKey`, `HighlightBrushKey`, ...) are mapped to the roles for parts the theme does not style.

The full shape (buttons, FABs, pill focus rings) is a stadium: straight long sides and half-circle ends of radius = half
the shorter side. A large `CornerRadius` does not give one in WPF, whose `Border` scales oversized radii per side (a
400 × 40 border with radius 1000 is an ellipse), so `Material.ShapeFull` (1000) is kept only for compatibility. The
theme's templates, and your own, use the attached property `MaterialShape.Full`, which keeps a `Border`'s
`CornerRadius` at half its shorter side as it is resized:

```xml
<ControlTemplate xmlns:material="clr-namespace:WpfNt.Themes.Android;assembly=PresentationFramework.Android" ...>
  <Border Background="{TemplateBinding Background}" material:MaterialShape.Full="True" />
</ControlTemplate>
```

### Modern controls

The dictionaries set the palette names of the modern controls (docs/MODERN.md, "Colors") that have a Material role:
the tones (`ChipLabel.Primary`, `KpiPanel.Success`, `MeterBar.Danger`, ...) use primary, success, warning, error and
outline, their soft variants the containers, texts on-surface and on-surface-variant, borders and grid lines
outline-variant, tracks and empty cells surface-container-highest, cards surface-container-low. They also define the
`bool` resource `ModernTheme.IsDark` (true in `Android.Dark.xaml`): the modern controls take it as the default of
`ModernTheme.IsDark`, so names without a Material role use their dark defaults in the dark theme.

## Regenerating

The two theme dictionaries are generated; edit `Resources/Common.xaml`, `Styles/*.xaml` or the palette in the script,
then run:

```sh
python3 eng/WPF-NT/generate-android-theme.py          # writes Resources/Light.xaml, Dark.xaml, Themes/Android.*.xaml
python3 eng/WPF-NT/generate-android-theme.py --check  # fails when they are out of date
```

The gallery snapshots above come from `tests/WPF-NT/Modern/Core/AndroidThemeTests.cs`
(`artifacts/snapshots/modern/Themes/Android.{light,dark}.png`; copied here as 256-color PNGs).

## Limitations

- No ripples: Material's touch ripple is replaced by the state layers (hover, focus, press).
- Floating labels and chevrons switch position without animation: their state comes from trigger setters, which hold
  at load (a storyboard in a trigger's `EnterActions` also runs when the template is applied, so a text box shown empty
  would animate its label into place). The renderer draws transform animations in templates (the iOS switch thumb
  slides with one); the indeterminate progress bar animates its layout.
- Popups are opaque platform windows: a rounded menu's corners and shadow are drawn over the background color of the
  window the popup opens over, which differs slightly over cards or colored areas.
- The outlined text field's floating label sits on a patch of the surface color: on another background, use the filled
  field.
- No dynamic color: the scheme is the Material baseline (re-color by overriding the `Material.*Brush` resources).
- Roboto is the Android system font; on Linux the family list falls back to Noto Sans when installed, else to the
  platform's fallback font.
- Not styled (WPF's default Aero2 look, with the theme's system colors): `DocumentViewer`, `FlowDocumentReader`,
  `NavigationWindow`'s chrome, `Frame`'s navigation bar, `InkCanvas`; check boxes inside `DataGridCheckBoxColumn` keep
  the column's own element style.
- Dense desktop layouts: the touch sizes (56 dp text fields, 48 dp list items) make forms taller than with Fluent.
