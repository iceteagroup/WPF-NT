# Neumorphic theme

`PresentationFramework.Neumorphic` is a built-in WPF NT theme that gives standard WPF controls the neumorphic ("soft
UI") look: the window, the controls and the containers are one matte surface, lit from the top left, and two soft
shadows, a light one and a dark one, raise parts from it or sink them into it. Depth has a meaning:

- **raised** parts can be pressed or picked up: buttons, thumbs, the selected tab, row and day; cards and popups;
- **inset** parts hold content or state: text fields, lists, check boxes, switch, slider and scroll bar tracks, and a
  button while it is pressed or checked;
- disabled buttons and fields are level with the surface.

The accent is orange (#FF6B2B) on switches, sliders, progress bars, the caret and the focus ring. Text does not rely on
the shadows: ink, muted text and accent text (a rust shade in light, a light orange in dark) have a contrast of at
least 4.5:1 (WCAG AA) on their surfaces, which `DesktopThemeTests.NeumorphicTextContrast` checks. Disabled text has less,
as WCAG allows.

| Dictionary | Pack URI |
| --- | --- |
| Light | `pack://application:,,,/PresentationFramework.Neumorphic;component/Themes/Neumorphic.Light.xaml` |
| Dark | `pack://application:,,,/PresentationFramework.Neumorphic;component/Themes/Neumorphic.Dark.xaml` |

| Light | Dark |
| --- | --- |
| ![Neumorphic theme, light](../images/themes/neumorphic-light.png) | ![Neumorphic theme, dark](../images/themes/neumorphic-dark.png) |

## Selecting the theme

```xml
<Application ThemeMode="Neumorphic" />       <!-- follows the system light/dark setting -->
<Window ThemeMode="Neumorphic.Dark" />        <!-- or Neumorphic.Light / Neumorphic.Dark explicitly -->
```

```csharp
Application.Current.ThemeMode = ThemeMode.Neumorphic;
```

## SoftBorder

The shadows are drawn by `WpfNt.Themes.Neumorphic.SoftBorder`, a `Border` with a `Shape` (`Flat`, `Raised`, `Inset`)
and a `Depth`, how far the shadows reach, in pixels. Applications can use it for cards and wells of their own:

```xml
<soft:SoftBorder xmlns:soft="clr-namespace:WpfNt.Themes.Neumorphic;assembly=PresentationFramework.Neumorphic"
                 Shape="Raised" Depth="18" CornerRadius="22" Padding="16"
                 Background="{DynamicResource Neumorphic.ControlBackgroundBrush}">
  <TextBlock Text="A card" />
</soft:SoftBorder>
```

The shadows are vector drawing (layers of rounded rectangles), not a `DropShadowEffect`, so they follow the DPI and need
no bitmap. A raised border draws them outside its bounds: leave `Depth` pixels around it where a parent clips. Without
a `Background` there are no shadows. Their colors are the palette entries `Neumorphic.Color.ShadowLight`,
`ShadowDark`, `InsetLight` and `InsetDark`; outside the theme they are transparent and the border is a plain one.

## Sources

The definition is `Neumorphic.theme.json` (palette, tokens, metrics) as for the other desktop themes, but most control
styles are the theme's own, `PresentationFramework.Neumorphic/Styles`, which replace the shared ones of the same name
(`Themes/DesktopShared/Styles`) and keep their resource keys. `eng/WPF-NT/generate-desktop-themes.py` generates the
dictionaries. A custom theme ([CUSTOM.md](CUSTOM.md)) cannot extend this one.
