# Materials

Any element can be made of a material in place of its background: glass, acrylic or metal. WinForms-NT and MAUI-NT have
the same materials with the same names.

```xml
<Border Nt.Material="Glass" CornerRadius="23">...</Border>
<Button Nt.Material="Metal" Content="Start" />
<StackPanel Nt.CornerRadius="12">
  <Nt.Material>
    <FrostedGlassMaterial Blur="12" />
  </Nt.Material>
</StackPanel>
```

```csharp
toolbar.Material = new GlassMaterial();
details.Material = new FrostedGlassMaterial { Blur = 12 };
side.Material = new AcrylicMaterial { Tint = Color.FromArgb(120, 255, 255, 255) };
header.Material = new MetalMaterial { Color = Colors.Gold, Finish = MetalFinish.Polished };
footer.Material = null; // its own background
```

The types are in `System.Windows.Controls`, so XAML needs no prefix. `Material` is a property that the class `Nt` adds to
`FrameworkElement` (C# 14); in older C# and in Visual Basic, call `Nt.SetMaterial(element, material)`. The names in XAML are
`Glass`, `FrostedGlass`, `Acrylic`, `Metal` and `None`. Styles can set `Nt.Material` too.

| Material | Looks like | Light or dark |
| --- | --- | --- |
| `GlassMaterial` | clear glass that bends what is behind its edge, for everything that floats over the content | follows what is behind it |
| `FrostedGlassMaterial` | a `GlassMaterial` with more blur and tint, for panels with a lot of text | as the theme |
| `AcrylicMaterial` | a strong blur and a tint, flat, without the edge and the light of glass | as the theme |
| `MetalMaterial` | a brushed or polished plate; nothing shows through | as its color |

| Property | Of | Default | Meaning |
| --- | --- | --- | --- |
| `Tint` | glass, acrylic | its own | the color over what is behind; `Transparent` for none |
| `TintOpacity` | glass, acrylic | that of the tint | 0 (clear) to 1 (solid), with the light or dark tint of the material too |
| `Appearance` | glass, acrylic | `Automatic` | `Light` and `Dark` fix it |
| `Blur` | glass, acrylic | 3, 8 (frosted), 20 (acrylic) | in units |
| `Refraction` | glass | 0.8 | how far the edge bends the picture: 0 not at all, 1 a lot |
| `Thickness` | glass | 15 | the width of the bent edge, in units |
| `Highlight` | glass, metal | 0.85 | the light on the rim, 0 to 1 |
| `Saturation` | glass | 1.35 | of what is behind; 1 keeps it |
| `Color`, `Finish` | metal | steel, `Brushed` | `MetalFinish.Polished` mirrors a horizon |

A material is a `Freezable`: elements can share one, as a resource, and its properties can be bound and animated.

## Which elements

- A `Border` and a `Panel` have it in place of their background and border. A `Control` passes it to the first border of its
  template; with a template without a border it is behind the whole control.
- The corners are those of `CornerRadius`, or `Nt.CornerRadius` on a panel (the top left one; up to half of the height).
  A control keeps the corners of its template.

## What is on a material

- Text inherits black or white, unless it or the element has a foreground of its own: for a control, one set on it or in a
  `Style` given to it, not the theme's. Controls on a material with one from their style can take the brush `{DynamicResource Nt.MaterialForeground}`, which each element with a material has in its resources.
- `Nt.IsMaterialDark` tells whether the surface is dark now, for images and triggers. Glass changes with a short fade, at
  once with reduced motion.

## When it is solid

Materials show in every theme. Glass and acrylic are solid, with the element's own background and border (the window color
when it has none), and `Nt.SolidForeground` for what is on them:

- with high contrast (metal too);
- with the system's reduced transparency (Windows: transparency effects off; macOS, iOS: Reduce transparency; browsers:
  `prefers-reduced-transparency`);
- with `Nt.PreferSolid`, which is on by default over a remote connection: a picture that moves behind glass costs about
  twice the data there.

`Nt.IsMaterialActive` tells which it is.

## Limits

What is behind glass is drawn a second time for it, in the area of the element, whenever something there changes; a change
on the glass does not. Inside a visual brush, a `BitmapCache` and under a rotation, glass is a plain translucent pane.

The styles of the themes for toolbars, buttons and panels that float over the content, with the material the theme has for
them, are in [themes/README.md](themes/README.md#what-floats-over-the-content). `MaterialTests` checks the materials, with
every partial frame compared with a whole one.
