# iOS theme

`PresentationFramework.iOS` is a built-in WPF NT theme that gives standard WPF controls the look of native iOS and
iPadOS apps (Apple Human Interface Guidelines: system colors, grouped lists, switches, segmented controls, the SF Pro
type scale, 44-point touch targets). It is modelled on WPF's Fluent theme: one style per control in
`src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.iOS/Styles/*.xaml`, assembled into two self-contained dictionaries:

| Dictionary | Pack URI |
| --- | --- |
| Light | `pack://application:,,,/PresentationFramework.iOS;component/Themes/iOS.Light.xaml` |
| Dark | `pack://application:,,,/PresentationFramework.iOS;component/Themes/iOS.Dark.xaml` |

| Light (iPad) | Dark (iPad) |
| --- | --- |
| ![iOS theme, light](../images/themes/ios-light.png) | ![iOS theme, dark](../images/themes/ios-dark.png) |

| Light (iPhone) | Dark (iPhone) |
| --- | --- |
| ![iOS theme on a phone, light](../images/themes/ios-phone-light.png) | ![iOS theme on a phone, dark](../images/themes/ios-phone-dark.png) |

No Apple assets are used: glyphs (checkmarks, chevrons, disclosure arrows, the search magnifier) are XAML paths drawn
for this theme, and the font is referenced by name only.

## Selecting the theme

With the theme mode (see [README.md](README.md)):

```xml
<Application ThemeMode="iOS" />   <!-- follows the system light/dark setting -->
<Window ThemeMode="iOS.Dark" />    <!-- or iOS.Light / iOS.Dark explicitly -->
```

```csharp
Application.Current.ThemeMode = new ThemeMode("iOS.Light");
```

`ThemeMode="Native"` picks the iOS theme on iOS / iPadOS. Without the theme mode, merge a dictionary yourself:

```xml
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <ResourceDictionary Source="pack://application:,,,/PresentationFramework.iOS;component/Themes/iOS.Light.xaml" />
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```

Implicit styles in application resources do not apply to classes derived from `Window` (a WPF rule): give such
windows `Style="{StaticResource {x:Type Window}}"` or set `Background="{DynamicResource iOS.SystemGroupedBackground}"`.

## What is styled

| Controls | iOS look |
| --- | --- |
| Button, RepeatButton | Gray button (secondarySystemFill, tinted label), 10-pt radius, min 44 x 44; `IsDefault` buttons are filled; disabled: tertiary label on quaternary fill; hover overlay, pressed dims |
| ToggleButton | Gray button, filled with the tint while checked |
| CheckBox | Selection circle: gray ring, tint disc with white checkmark when checked, white dash when indeterminate |
| RadioButton | Choice row: label at the leading edge, tinted checkmark at the trailing edge when chosen; `BorderThickness="0,0,0,1"` adds an inset separator |
| TextBox, PasswordBox, RichTextBox | Rounded-rect fields filled with tertiarySystemFill, no border, tinted caret and selection, tint ring while focused; placeholder: `TextInput.Placeholder` (docs/themes/README.md, "Placeholder text"), or `Tag` on a TextBox, in `iOS.PlaceholderText` |
| ComboBox / ComboBoxItem | Pop-up button (gray field, tinted up/down chevrons) opening an iOS menu with a leading checkmark on the chosen row |
| ListBox / ListBoxItem | Inset-grouped table: 10-pt rounded group, 44-pt rows, inset hairline separators, tinted checkmark on selected rows |
| ListView, GridView, GridViewColumnHeader | Without a view: the inset-grouped table. With a GridView: rounded table, footnote semibold headers, gray selection |
| TreeView / TreeViewItem | iPadOS sidebar outline: rounded rows, trailing tinted chevrons that turn down, tint-filled selection (gray when inactive) |
| TabControl / TabItem | Segmented control headers (centered); `TabStripPlacement="Bottom"` makes an iOS tab bar |
| Menu, MenuItem, ContextMenu | iOS menus: 13-pt radius, translucent-looking material, soft shadow, 44-pt rows with hairlines, leading checkmarks, trailing icons, shortcuts in the secondary label color, submenu chevrons, Separators as thick section gaps; the Menu bar is a bar of tinted titles |
| ToolTip | Small rounded card, footnote text, soft shadow |
| ScrollBar, ScrollViewer | Thin overlay indicators (no track, no arrows) floating over the content, dimmed at rest |
| Slider | 4-pt track tinted up to the value, 28-pt white round thumb with shadow; vertical sliders fill from the bottom |
| ProgressBar | 4-pt rounded track, tinted progress; indeterminate: a sweeping tinted segment |
| Expander | Disclosure row in an inset group: semibold header, trailing tinted chevron that turns down when expanded |
| GroupBox | Section header (footnote, secondary label) above an inset group |
| Calendar, DatePicker | Inline date picker calendar ("Month Year >", tinted arrows, today in the tint, selection as a tinted circle, adjacent months hidden); the DatePicker is a compact gray field with a calendar button and a popover |
| DataGrid (+ row, cell, column/row headers) | Table in an inset group: footnote semibold headers with tinted sort chevrons, 44-pt rows, hairlines, gray selection, no vertical grid lines |
| StatusBar, ToolBar, ToolBarTray | Bars in bar material with a hairline; plain tinted bar buttons, tinted fill for checked toggles, overflow in an iOS menu behind "..." |
| Separator, Hyperlink, Label | Hairline in the separator color; link color without underline; body text |
| Window, Page, UserControl, Frame, GridSplitter, ResizeGrip | systemGroupedBackground, label color, SF Pro 17 pt; hairline splitter |

## Style keys

| Key | Target | Look |
| --- | --- | --- |
| `Switch` | ToggleButton, CheckBox | UISwitch (51 x 31, green when on, sliding white thumb); the content is the row label |
| `Segmented` / `SegmentedItem` | ListBox / ListBoxItem | UISegmentedControl |
| `PlainButton`, `GrayButton`, `TintedButton`, `FilledButton` | ButtonBase | UIButton.Configuration plain / gray / tinted / filled |
| `CapsuleButton` | ButtonBase | Large filled, fully rounded button (50 high) |
| `DestructiveButton`, `DestructiveFilledButton` | ButtonBase | Red label on gray; filled red |
| `InsetGroupedList` (the default), `NavigationList`, `PlainList`, `SidebarList` | ListBox | Inset grouped; rows with disclosure chevrons and gray selection; full-width plain table; iPadOS sidebar |
| `InsetGroupedListItem`, `NavigationListItem`, `SidebarListItem` | ListBoxItem | Their rows |
| `SearchBox` | TextBox | Search field (magnifier, 36 high, `TextInput.Placeholder` or `Tag` placeholder) |
| `InsetGroup` | Border | A rounded group of the secondary grouped background, for forms built from rows |
| `LargeTitle`, `Title1`, `Title2`, `Title3`, `Headline`, `Body`, `Callout`, `Subheadline`, `Footnote`, `Caption1`, `Caption2` | TextBlock | The iOS text styles (34, 28, 22, 20, 17 semibold, 17, 16, 15, 13, 12, 11 pt) |
| `SecondaryText`, `TertiaryText`, `SectionHeader`, `SectionFooter` | TextBlock | Body in the secondary / tertiary label color; grouped section header and footer |

```xml
<TextBlock Style="{StaticResource LargeTitle}" Text="Settings" />
<Border Style="{StaticResource InsetGroup}">
  <StackPanel>
    <CheckBox Style="{StaticResource Switch}" Content="Wi-Fi" IsChecked="True" Margin="16,0" />
  </StackPanel>
</Border>
<ListBox Style="{StaticResource Segmented}" SelectedIndex="0">
  <ListBoxItem Content="Day" /><ListBoxItem Content="Week" /><ListBoxItem Content="Month" />
</ListBox>
<Button Style="{StaticResource CapsuleButton}" Content="Continue" />
```

## Color roles

Every UIKit dynamic system color is a `Color` resource `iOS.<Name>Color` and a brush `iOS.<Name>`, with the light
values in `iOS.Light.xaml` and the dark (base level) values in `iOS.Dark.xaml`:

| Role | Brushes |
| --- | --- |
| Tint | `iOS.Tint` (systemBlue), `iOS.TintedFill` (tint at 15 %), `iOS.OnTint` (white) |
| System colors | `iOS.SystemBlue`, `SystemGreen`, `SystemRed`, `SystemOrange`, `SystemYellow`, `SystemTeal`, `SystemIndigo`, `SystemPurple`, `SystemPink`, `SystemGray` ... `SystemGray6` |
| Labels | `iOS.Label`, `iOS.SecondaryLabel`, `iOS.TertiaryLabel`, `iOS.QuaternaryLabel`, `iOS.PlaceholderText`, `iOS.Link` |
| Backgrounds | `iOS.SystemBackground`, `SecondarySystemBackground`, `TertiarySystemBackground`, `SystemGroupedBackground`, `SecondarySystemGroupedBackground`, `TertiarySystemGroupedBackground` |
| Separators, fills | `iOS.Separator`, `iOS.OpaqueSeparator`, `iOS.SystemFill`, `SecondarySystemFill`, `TertiarySystemFill`, `QuaternarySystemFill` |
| Control parts | `iOS.SwitchOn`, `iOS.SwitchOff`, `iOS.Thumb`, `iOS.SegmentTrack`, `iOS.SegmentSelected`, `iOS.MenuBackground`, `iOS.MenuHighlight`, `iOS.BarBackground`, `iOS.CellHighlight`, `iOS.HoverOverlay`, `iOS.ScrollThumb`, `iOS.Track`, `iOS.FocusRing` |

The styles use the brushes as dynamic resources: an application re-tints the theme by defining, for example, a
`SolidColorBrush` `iOS.Tint` (and `iOS.TintedFill`) in its own resources. `iOS.IsDark` (Boolean) tells which
dictionary is in effect. Fonts and metrics: `iOS.FontFamily` ("SF Pro Text, SF Pro, Helvetica Neue, Helvetica,
Arial, Noto Sans"; WPF NT maps the families to Helvetica Neue on macOS/iOS and to the closest installed sans serif
elsewhere), `iOS.<Style>FontSize`, `iOS.MinTouchSize` (44), `iOS.ButtonCornerRadius`, `iOS.FieldCornerRadius`,
`iOS.GroupCornerRadius` (10), `iOS.MenuCornerRadius` (13).

### Modern controls

Both dictionaries define the WpfNt.Modern palette names ([MODERN.md](../MODERN.md), "Colors"), so `ChipLabel`,
`KpiPanel`, `ChartView`, `SegmentedButton` and the other modern controls use iOS colors: `*.Primary` is the tint,
`*.Success` / `*.Warning` / `*.Danger` are systemGreen / systemOrange / systemRed, text and muted text are the label
colors, backgrounds and borders are the grouped backgrounds and separators, and the soft variants are tinted fills.
The mapping is generated from the palette names in the modern control sources (`Resources/Modern.*.xaml`).

## Building the theme

The sources are `Resources/Colors.Light.xaml`, `Resources/Colors.Dark.xaml`, `Resources/Common.xaml` and
`Styles/*.xaml`. After changing them, run `python3 src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.iOS/generate-themes.py`,
which regenerates the modern palette files and the two `Themes/iOS.*.xaml` dictionaries (the only files the project
compiles, with the markup compiler) and rejects duplicate keys.

Tests and snapshots: `tests/WPF-NT/Modern/Core/IosThemeTests.cs` (dictionaries load with the same keys, implicit styles
for every control, palette names, 44-point targets, switch toggling, list checkmarks, segmented tabs) and galleries in
`artifacts/snapshots/modern/iOS` (`dotnet WpfNt.Modern.Tests.dll IosTheme`).

## Limitations

- It is a look, not UIKit: no translucency blur (menus and bars are slightly translucent solid colors), no spring
  animations (the switch thumb slides with an ease-out), no swipe actions, no large-title collapse on scroll.
- WPF has no "last item" trigger: separators are drawn under every row and the last one is clipped by the list; rows
  stacked by hand (RadioButtons, switches in an `InsetGroup`) need their own separators.
- Calendar always shows six week rows, as WPF's Calendar lays them out (a row of the previous month stays empty).
- Fonts: SF Pro is used where installed (Apple platforms); elsewhere the fallback list applies, so metrics differ
  slightly from iOS. Text styles do not follow Dynamic Type settings.
- DocumentViewer and NavigationWindow chrome keep WPF's default templates (with the theme's colors and fonts).
