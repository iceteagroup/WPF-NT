# Themes

WPF NT keeps WPF's themes and adds five: two that make applications look native on phones and tablets, and three
desktop looks. An application selects one with the `ThemeMode` property of `Application` (every window) or `Window`
(one window):

| Theme | Assembly | `ThemeMode` | Look |
| --- | --- | --- | --- |
| [Android](ANDROID.md) | `PresentationFramework.Android` (WPF NT) | `Android`, `Android.Light`, `Android.Dark` | Material 3 |
| [iOS](IOS.md) | `PresentationFramework.iOS` (WPF NT) | `iOS`, `iOS.Light`, `iOS.Dark` | iOS / iPadOS (Human Interface Guidelines) |
| [Bootstrap](BOOTSTRAP.md) | `PresentationFramework.Bootstrap` (WPF NT) | `Bootstrap`, `Bootstrap.Light`, `Bootstrap.Dark` | Bootstrap 5.3 (light and dark color modes) |
| [Breeze](BREEZE.md) | `PresentationFramework.Breeze` (WPF NT) | `Breeze`, `Breeze.Light`, `Breeze.Dark` | KDE Plasma's Breeze, in the user's KDE color scheme |
| [Neumorphic](NEUMORPHIC.md) | `PresentationFramework.Neumorphic` (WPF NT) | `Neumorphic`, `Neumorphic.Light`, `Neumorphic.Dark` | Soft UI: raised and inset parts of one matte surface |
| Fluent | `PresentationFramework.Fluent` (WPF) | `System`, `Light`, `Dark` | Windows 11 |
| Aero2 | `PresentationFramework.Aero2` (WPF) | `None` (the default) | Windows 10, WPF's default theme |

```xml
<Application ThemeMode="Native" />   <!-- Android on Android, iOS on iOS, iPadOS and Mac Catalyst, Breeze on KDE Plasma, Fluent elsewhere -->
```

```csharp
Application.Current.ThemeMode = ThemeMode.Native;            // also ThemeMode.Android, .iOS, .Bootstrap, .Breeze, .Neumorphic
window.ThemeMode = new ThemeMode("Bootstrap.Dark");           // names are case-insensitive in XAML
```

- `Android`, `iOS`, `Bootstrap`, `Breeze`, `Neumorphic`, `System` and `Native` follow the system's light/dark setting (on Win32 the
  registry, elsewhere the platform's `ISystemSettings.PrefersDarkTheme`: Android's night mode, iOS's appearance, the
  desktop's GTK or KDE theme); `.Light` and `.Dark` (and Fluent's `Light`, `Dark`) fix it. `Breeze` and `Native` on KDE
  Plasma go further and take the colors of the user's color scheme (BREEZE.md). `Native` is `Android` on Android, `iOS`
  on iOS, iPadOS and Mac Catalyst, `Breeze` in a KDE Plasma session (Linux and the BSDs: `XDG_CURRENT_DESKTOP` names
  KDE), and Fluent's `System` elsewhere.
- `ThemeManager` (`src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/ThemeManager.cs`) merges the
  theme's dictionary into the application's or window's resources (first, so the application's own resources win),
  replaces it when the mode changes and removes it for `None`. Without a theme mode, WPF's theme style for the
  platform (Aero2) applies; Aero2's colors come from the platform's system colors. The WPF NT themes are one table in
  `ThemeManager` (`WpfNtThemeFamilies`): a family name and its assembly, with the dictionaries
  `Themes/<Family>.Light.xaml` and `Themes/<Family>.Dark.xaml`.
- Each theme dictionary is self-contained and loaded by pack URI
  (`pack://application:,,,/<Assembly>;component/Themes/<Name>.xaml`), so it can also be merged by hand. The theme
  assemblies are referenced by every WPF NT application and kept whole in trimmed and AOT builds.
- The WPF NT dictionaries also set palette names of the modern controls (docs/MODERN.md, "Colors"), so `KpiPanel`,
  `ChartView`, `ChipLabel`, ... match the theme, and the `bool` resource `ModernTheme.IsDark`: the modern controls then
  use their dark defaults for the other names without `ModernTheme.SetIsDark`. `ThemeManager` adds
  `ModernTheme.IsDark` to the Fluent dictionaries it loads too.
- Applications add theme families of their own with `WpfNt.Theming.ThemeFamilies.Register`: a custom theme
  generated from a JSON definition that extends Bootstrap or Breeze, selected with `ThemeMode="<Name>"`
  ([CUSTOM.md](CUSTOM.md)), made with the theme builder or by hand ([THEME-BUILDER.md](THEME-BUILDER.md)).
- `ThemeMode` is an experimental WPF API (`WPF0001`); WPF NT's added modes and static properties
  (`ThemeMode.Android`, `ThemeMode.iOS`, `ThemeMode.Bootstrap`, `ThemeMode.Breeze`, `ThemeMode.Neumorphic`,
  `ThemeMode.Native`) are listed in
  docs/PATCHES.md.

## Common styles

Every theme styles the same controls; what differs is their look. Beyond each control's default style, every theme
mode's dictionary defines the same keyed styles, with the names of WPF's Fluent theme, so an application styles a
control once and gets each theme's version of it:

| Key | For | Fluent | Android | iOS | Bootstrap | Breeze | Neumorphic |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `AccentButtonStyle` | `Button` | accent button | filled button | filled button | `btn-primary` | default button | raised, accent text |
| `SubtleButtonStyle` | `ButtonBase` | subtle button | text button | plain button | frameless button | flat button | flat, raised on hover |
| `DangerButtonStyle` | `ButtonBase` | critical fill | filled, error color | destructive filled button | `btn-danger` | negative color | critical fill |
| `SwitchStyle` | `ToggleButton`, `CheckBox` | ToggleSwitch | Material switch | UISwitch | `form-switch` | switch | inset track, raised knob |
| `DisplayTextBlockStyle` | `TextBlock` | Display | Display medium | Large title | `display` | display | display |
| `TitleLargeTextBlockStyle` | `TextBlock` | Title large | Headline large | Title 1 | `h1` | heading 1 | heading 1 |
| `TitleTextBlockStyle` | `TextBlock` | Title | Headline small | Title 2 | `h2` | heading 2 | heading 2 |
| `SubtitleTextBlockStyle` | `TextBlock` | Subtitle | Title large | Title 3 | `h4` | heading 4 | heading 4 |
| `BodyTextBlockStyle` | `TextBlock` | Body | Body medium | Body | body | body | body |
| `BodyStrongTextBlockStyle` | `TextBlock` | Body strong | Label large | Headline | semibold body | semibold body | semibold body |
| `CaptionTextBlockStyle` | `TextBlock` | Caption | Body small | Caption 1 | `small` | small | small |
| `GlassBarStyle`, `GlassSheetStyle` | `Border` | solid | solid | glass | solid | solid | solid |
| `GlassButtonStyle` | `ButtonBase` | solid | solid | glass | solid | solid | solid |

```xml
<Button Content="Delete" Style="{DynamicResource DangerButtonStyle}" />
<CheckBox Content="Wi-Fi" Style="{DynamicResource SwitchStyle}" />
```

The themes' own names (`Material.FilledButton`, `FilledButton`, `Bootstrap.DefaultButton`, ...) stay, as the styles
the common keys are built on. Without a theme mode (Aero2, and the classic themes) no dictionary is merged and WPF does
not look string keys up in theme dictionaries: controls given these styles keep their default look there.
`DesktopThemeTests.EveryThemeHasTheCommonStyles` checks every theme mode.

## Glass

Toolbars, buttons and panels that float over the content can be glass: it blurs what is behind it, bends it at the edge,
and has a lit rim and a shadow. The iOS theme has it; in the other themes the same styles are solid surfaces, so a window
needs no second layout.

```xml
<Border Style="{DynamicResource GlassBarStyle}" HorizontalAlignment="Center" VerticalAlignment="Bottom">
  <StackPanel Orientation="Horizontal">
    <Button Content="Edit" Style="{DynamicResource SubtleButtonStyle}" Foreground="{DynamicResource Nt.GlassForeground}" />
  </StackPanel>
</Border>
<Button Content="Share" Style="{DynamicResource GlassButtonStyle}" />
<Border m:Glass.Material="Sheet" CornerRadius="20" Background="White">...</Border>   <!-- xmlns:m="urn:wpf-nt:modern" -->
```

![Glass over bright and dark content, iOS light](../images/themes/glass-ios-light.png)

- `GlassBarStyle` and `GlassButtonStyle` adapt: the glass turns dark over something dark and light over something bright,
  with a short fade (at once with reduced motion). `GlassSheetStyle` is thicker, for panels with text, and light or dark
  with the theme. `Glass.Appearance` fixes light or dark; `Glass.IsDark` and `Glass.IsActive` tell what shows.
- Text inherits its color: black or white with the glass. Controls with a foreground of their own take the brush
  `Nt.GlassForeground`, which each glass border has in its resources.
- The border is solid, with its `Background`, `BorderBrush` and `Glass.SolidForeground`, in a theme without glass, with the
  system's reduced transparency (Windows: transparency effects off; macOS, iOS: Reduce transparency; browsers:
  `prefers-reduced-transparency`) or high contrast, and by default over a remote connection, where a picture that moves
  behind glass costs about twice the data. `Glass.PreferSolid` changes the latter.
- A theme turns glass on with the resource `Nt.Glass` (1) and its corners `Nt.GlassCornerRadius`: the metrics `Glass` and
  `GlassCornerRadius` of a [custom theme](CUSTOM.md). An application can set both in its own resources.
- `Glass.Material` is for a `Border` (a control's style passes it to the border of its template). The corners are those of
  `CornerRadius` (the top left one).
- What is behind the glass is drawn a second time for it, in the area of the pane, whenever something there changes; a
  change on the glass does not. Inside a visual brush, a `BitmapCache` and under a rotation, glass is a plain translucent
  pane.

`GlassTests` checks it, with every partial frame compared with a whole one.

## Generated dictionaries

The theme dictionaries are generated; edit their sources and run the theme's generator (each has `--check`):

| Themes | Sources | Generator |
| --- | --- | --- |
| Android | `PresentationFramework.Android/Resources`, `Styles` | `eng/WPF-NT/generate-android-theme.py` |
| iOS | `PresentationFramework.iOS/Resources`, `Styles` | `PresentationFramework.iOS/generate-themes.py` |
| Bootstrap, Breeze, Neumorphic | `PresentationFramework.<Theme>/<Theme>.theme.json` (palette, tokens, metrics, glyphs), `Themes/DesktopShared/Styles` (shared), `Styles` (own) | `eng/WPF-NT/generate-desktop-themes.py` |

## Side by side

The same window (the standard controls, a context menu, a hovered button, the modern controls) in every theme WPF NT
supports, rendered headless by `DesktopThemeTests` (`Gallery`, `GalleryOfOtherThemes`) with a drawn window frame, the
same for all of them. Android and iOS get more room for their touch-size controls.

| Theme | Light | Dark |
| --- | --- | --- |
| Bootstrap | ![Bootstrap, light](../images/themes/bootstrap-light.png) | ![Bootstrap, dark](../images/themes/bootstrap-dark.png) |
| Breeze | ![Breeze, light](../images/themes/breeze-light.png) | ![Breeze, dark](../images/themes/breeze-dark.png) |
| Neumorphic | ![Neumorphic, light](../images/themes/neumorphic-light.png) | ![Neumorphic, dark](../images/themes/neumorphic-dark.png) |
| Fluent | ![Fluent, light](../images/themes/gallery-fluent-light.png) | ![Fluent, dark](../images/themes/gallery-fluent-dark.png) |
| Android | ![Android, light](../images/themes/gallery-android-light.png) | ![Android, dark](../images/themes/gallery-android-dark.png) |
| iOS | ![iOS, light](../images/themes/gallery-ios-light.png) | ![iOS, dark](../images/themes/gallery-ios-dark.png) |
| Aero2 (no theme mode) | ![Aero2](../images/themes/gallery-aero2.png) | |

The Fluent theme is WPF's: it has no placeholder text in text boxes, and its tabs and group boxes are deliberately
plain.

## Accent color

The Fluent theme takes its accent from `SystemColors.AccentColor` and its six shades (`AccentColorLight1..3`,
`AccentColorDark1..3`): on Windows the system's accent, elsewhere the platform's (docs/FEATURES.md, "Controls and
themes"). An application sets its own accent, live, with `WpfNt.Theming.Accent` (in `PresentationFramework`):

```csharp
WpfNt.Theming.Accent.Color = Colors.Red;   // the application's accent
WpfNt.Theming.Accent.Color = null;         // the system's accent again (the default)
```

- Setting it takes the path of a system accent change: `SystemColors`' accent colors, brushes and keys return the
  color and the shades derived from it (HSL lightness, with the steps of Windows 11's default palette), and every
  resource reference to them is refreshed, so the theme's own references (a list's selection, a checked check box, a
  slider's thumb) follow, `StaticResource` ones included. Overriding a few accent brushes in the
  application's resources does not reach those. `Accent.Changed` is raised after a change.
- Never set (null), nothing changes: the system's accent, as in WPF.
- Aero2 and the Classic family do not use the accent. The Android and iOS themes use their own palettes (Material 3's
  primary, iOS's tint) and are not affected; set their color resources (`Material.Primary...`, docs/themes/ANDROID.md,
  and docs/themes/IOS.md) to change them.
- Set it on the application's thread (from another thread it is applied there, synchronously).

## Placeholder text

`WpfNt.Windows.Controls.TextInput` (in `PresentationFramework`) gives text inputs a
placeholder, a hint shown while they are empty:

```xml
<Window xmlns:nt="clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework" ...>
  <TextBox nt:TextInput.Placeholder="Find items…" />
  <PasswordBox nt:TextInput.Placeholder="Password" nt:TextInput.PlaceholderForeground="Gray" />
  <ComboBox IsEditable="True" nt:TextInput.Placeholder="Pick or type" />
  <DatePicker nt:TextInput.Placeholder="Due date" />
</Window>
```

- `TextBox`, `PasswordBox`, editable `ComboBox` and `DatePicker`. Shown while the input has no text, focused or not
  (a date picker: no date); hidden as soon as it has text, an input method's composition included (the composition is
  text in the input). `TextInput.IsPlaceholderVisible` (read-only) tells templates and code whether it shows.
- Accessible: the placeholder is the input's UI Automation help text (`AutomationProperties.HelpText`) unless the
  application sets one.
- Drawn per theme:

  | Theme | Text box, password box | Editable combo box | Date picker |
  | --- | --- | --- | --- |
  | Fluent, Aero2, Classic family | drawn over the text host where the text starts (an adorner: the window needs an adorner layer, as every `Window` has), in the input's font | its text box's, the same | its watermark (the theme's, instead of the date format hint) |
  | Bootstrap, Breeze, Neumorphic | the same adorner; their text box shows a help text without a placeholder by itself, while empty and not focused | its text box's, the same | its watermark |
  | iOS | the text box's template (`iOS.PlaceholderText`; a `Tag` placeholder still works); the password box: drawn as above in the same color | drawn as above, `iOS.PlaceholderText` | its watermark |
  | Android | the field's floating label (the help text) | the label | the label; the watermark keeps the date format |

  Color: `TextInput.PlaceholderForeground`, else the theme's (iOS), else the input's foreground at 60 % opacity.
  In a right-to-left input it starts at the right.
- A custom template that draws its own placeholder sets `TextInput.TemplateDrawsPlaceholder="True"` in its style and
  binds a text element to `TextInput.Placeholder`, shown by a trigger on `TextInput.IsPlaceholderVisible`.
- Inputs without a placeholder are unchanged.
