# Breeze theme

`PresentationFramework.Breeze` is a built-in WPF NT theme that gives standard WPF controls the look of KDE Plasma's
Breeze: Noto Sans at 10 pt, 3 px frames, compact controls with a one-pixel focus frame, the Breeze Light and Breeze
Dark color schemes, and, on KDE Plasma, the colors of the user's own color scheme. `ThemeMode="Native"` picks it in a
KDE Plasma session.

| Dictionary | Pack URI |
| --- | --- |
| Light | `pack://application:,,,/PresentationFramework.Breeze;component/Themes/Breeze.Light.xaml` |
| Dark | `pack://application:,,,/PresentationFramework.Breeze;component/Themes/Breeze.Dark.xaml` |

| Light | Dark |
| --- | --- |
| ![Breeze theme, light](../images/themes/breeze-light.png) | ![Breeze theme, dark](../images/themes/breeze-dark.png) |

No KDE code or assets are used: the styles are XAML written for WPF NT from Breeze's colors and metrics, glyphs are
XAML paths, and fonts are referenced by name only (Noto Sans, else Segoe UI, Ubuntu, Cantarell, DejaVu Sans).

## Selecting the theme

```xml
<Application ThemeMode="Breeze" />        <!-- follows the system: on KDE Plasma, the user's color scheme -->
<Window ThemeMode="Breeze.Dark" />         <!-- or Breeze.Light / Breeze.Dark: the Breeze color schemes -->
<Application ThemeMode="Native" />        <!-- Breeze on KDE Plasma, Fluent on other desktops -->
```

```csharp
Application.Current.ThemeMode = ThemeMode.Breeze;
```

## The user's color scheme

With `Breeze` (or `Native`) in a KDE Plasma session (`XDG_CURRENT_DESKTOP` names KDE, or `KDE_FULL_SESSION` is set),
`ThemeManager` reads the color scheme from `kdeglobals` (`$XDG_CONFIG_HOME/kdeglobals`, else `~/.config/kdeglobals`):
the `[Colors:View]`, `[Colors:Window]`, `[Colors:Button]`, `[Colors:Selection]`, `[Colors:Tooltip]`, `[Colors:Header]`
and `[Colors:Complementary]` roles (`BackgroundNormal`, `ForegroundNormal`, `DecorationFocus`, ...) Plasma writes for
the chosen scheme and accent color. It loads the light or dark dictionary by the window background's lightness and
replaces its palette with the scheme's colors before merging it, so every control, the system colors and the modern
controls' palette follow the user's scheme. Roles the file does not set keep the Breeze values. `Breeze.Light` and
`Breeze.Dark` always use the Breeze colors.

The scheme is read when the theme is applied (and when the system's light/dark setting changes); a scheme changed in
System Settings while the application runs shows once the theme is applied again, for example by setting
`ThemeMode` anew.

The reader is `src/Microsoft.DotNet.Wpf/src/PresentationFramework/WpfNt/Windows/KdeColorScheme.cs`. The theme names
its palette after KDE's roles: `Breeze.<Set>.<Role>` (`Color`) and `Breeze.<Set>.<Role>Brush`
(`Breeze.View.BackgroundNormalBrush`). The tokens of the shared styles derive from them (`Breeze.Border` is
`Window.ForegroundNormal` at 20 %), as listed in the `Breeze.Roles` string resource the generator writes.

## Shared styles

Breeze and Bootstrap share their control styles (`src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/Styles`,
written with the key prefix `Theme.`); each theme sets the colors (tokens), the fonts and the metrics (corner radii,
focus ring, control height, paddings) in its definition, `PresentationFramework.<Theme>/<Theme>.theme.json`
([CUSTOM.md](CUSTOM.md): the format, and themes of your own built on these). Keyed styles of both themes, with the
theme's prefix (`Breeze.` or `Bootstrap.`):

| Key | Use |
| --- | --- |
| `<Theme>.DefaultButton` (common key `AccentButtonStyle`) | the default button look for any button |
| `<Theme>.FlatButton` (common key `SubtleButtonStyle`) | a frameless button that shows its frame when hovered (tool bar buttons use it) |
| `<Theme>.DangerButton` (common key `DangerButtonStyle`) | a destructive action, in the danger color |
| `<Theme>.Switch` (common key `SwitchStyle`) | a switch for a `CheckBox` or `ToggleButton` |
| `<Theme>.H1` ... `<Theme>.H6`, `<Theme>.Lead`, `<Theme>.Body`, `<Theme>.Small`, `<Theme>.Muted`, `<Theme>.Monospace` | `TextBlock` text styles (the common type ramp `DisplayTextBlockStyle` ... `CaptionTextBlockStyle` is built on them) |
| `<Theme>.PopupFrame` | the frame of popups (a `Border`) |
| `<Theme>.Glyph` | a 16 x 16 stroked `Path` in the control's foreground; glyphs `<Theme>.CheckGlyph`, `ChevronDownGlyph`, ... |

Styled controls: Window, Page, UserControl, Label, Hyperlink; Button, RepeatButton, ToggleButton; CheckBox,
RadioButton; TextBox, PasswordBox, RichTextBox; ComboBox, ComboBoxItem; ListBox, ListView (with GridView headers),
TreeView; Menu, MenuItem, ContextMenu, Separator; ScrollBar, ScrollViewer; Slider, ProgressBar; TabControl; Expander,
GroupBox; ToolBarTray, ToolBar, StatusBar, ToolTip; DataGrid; Calendar, DatePicker.

Edit the definitions or the shared styles and run `python3 eng/WPF-NT/generate-desktop-themes.py`, which writes both
themes' dictionaries (`Resources/*.xaml` and `Themes/*.xaml` are generated).
