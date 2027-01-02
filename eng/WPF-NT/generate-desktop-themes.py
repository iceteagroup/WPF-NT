#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""
Generates the desktop themes of WPF NT, Bootstrap, Breeze (KDE Plasma) and Neumorphic, and custom themes built on them, from theme
definitions in JSON (docs/themes/CUSTOM.md):

  src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.<Theme>/
    <Theme>.theme.json                           the definition: palette, tokens, metrics, glyphs (edit this)
    Resources/Light.xaml, Resources/Dark.xaml    the palette: tokens, theme colors, modern palette (generated)
    Resources/Common.xaml                        fonts, type scale, shapes and sizes (generated)
    Themes/<Theme>.Light.xaml, <Theme>.Dark.xaml the self-contained dictionaries ThemeManager loads (generated)
  src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/theme.schema.json
                                                 the JSON schema of a definition (generated)
  src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/theme-tables.json
                                                 this script's tables, for the theme builder's C# port (generated)

Every theme shares the control styles: Themes/DesktopShared/Styles/*.xaml, written with the key prefix "Theme."
(replaced by the theme's name). A Styles/<Name>.xaml next to a theme's definition replaces the shared file of that
name, and its other Styles/*.xaml are added.

A definition (THEME_FIELDS):
- "palette": named colors, each "#RRGGBB" / "#AARRGGBB" or {"light": ..., "dark": ...}. They are written as resources
  ("<paletteKeyPrefix><Name>" Color and "...Brush").
- "tokens": a color for each of TOKENS, the colors the shared styles use (as dynamic resources: "<Theme>.ViewBackground"
  Color, "<Theme>.ViewBackgroundBrush" brush). Each is a color reference: "#RRGGBB" / "#AARRGGBB", a palette name, either
  with "@<opacity>" ("Window.ForegroundNormal@0.2": 20 % of that color's opacity), or {"light": ..., "dark": ...}.
- "metrics": a value for each of METRICS (fonts, type scale, corner radii, focus ring, sizes and paddings).
- "glyphs" (optional): path data replacing glyphs of Themes/DesktopShared/Styles/Glyphs.xaml ("Check": "M3,8 L7,12 L13,4").
- "extends" (optional): a theme name ("Bootstrap") or the path of a definition: its palette, tokens, metrics and glyphs,
  which this definition's entries override. Only a definition that extends another may leave entries out.
- "kdeColorScheme" (Breeze): also writes "<Theme>.Roles", the tokens and modern palette names derived from palette
  names: on KDE Plasma ThemeManager replaces the Breeze palette with the user's color scheme (kdeglobals, see
  src/Microsoft.DotNet.Wpf/src/PresentationFramework/WpfNt/Windows/KdeColorScheme.cs).

Bootstrap's palette is Bootstrap 5.3's colors (its CSS variables, light and dark color modes). Breeze's palette is the
KDE color roles ("View.BackgroundNormal") of the Breeze Light and Breeze Dark color schemes of KDE Plasma 6.

Run it after editing a style or a definition:

  python3 eng/WPF-NT/generate-desktop-themes.py [--check]

--check fails (exit 1) when the generated files are out of date. A custom theme (an application's own):

  python3 eng/WPF-NT/generate-desktop-themes.py --theme MyBrand.theme.json [--out <folder>] [--check]

writes <folder>/MyBrand.Light.xaml and MyBrand.Dark.xaml (default folder: Themes next to the definition), which an
application registers with WpfNt.Theming.ThemeFamilies.Register and selects with ThemeMode "MyBrand".
"""

import importlib.util
import json
import os
import re
import sys
from xml.sax.saxutils import escape

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
THEMES_DIR = os.path.join(ROOT, "src", "Microsoft.DotNet.Wpf", "src", "Themes")
SHARED = os.path.join(THEMES_DIR, "DesktopShared")
SCHEMA = os.path.join(SHARED, "theme.schema.json")
TABLES = os.path.join(SHARED, "theme-tables.json")
SCRIPT = "eng/WPF-NT/generate-desktop-themes.py"

# The palette names of the modern controls and their Material roles: the Android theme's generator.
_spec = importlib.util.spec_from_file_location("android_theme", os.path.join(os.path.dirname(os.path.abspath(__file__)), "generate-android-theme.py"))
android = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(android)

# The tokens the shared styles use, in order.
TOKENS = [
    "WindowBackground", "WindowForeground", "ViewBackground", "ViewForeground", "ViewAlternate",
    "ControlBackground", "ControlForeground", "ControlBorder",
    "ControlHoverBackground", "ControlHoverForeground", "ControlHoverBorder",
    "ControlPressedBackground", "ControlPressedForeground", "ControlPressedBorder",
    "ControlCheckedBackground", "ControlCheckedForeground", "ControlCheckedBorder",
    "DefaultBackground", "DefaultForeground", "DefaultBorder", "DefaultHoverBackground", "DefaultPressedBackground",
    "InputBackground", "InputForeground", "InputBorder", "InputHoverBorder", "InputFocusBorder",
    "DisabledBackground", "DisabledForeground", "MutedForeground", "Border",
    "HeaderBackground", "HeaderForeground",
    "Accent", "OnAccent", "AccentSoft", "OnAccentSoft", "SelectionBackground", "SelectionForeground",
    "HoverBackground", "HoverForeground", "FocusRing", "Link",
    "Danger", "Success", "Warning", "Info", "DangerSoft", "SuccessSoft", "WarningSoft", "InfoSoft",
    "DangerFill", "OnDangerFill",
    "TooltipBackground", "TooltipForeground", "TooltipBorder", "PopupBackground", "PopupBorder",
    "TrackBackground", "CheckBackground", "CheckBorder", "CheckedBackground", "CheckedBorder", "CheckMark",
    "SwitchTrack", "SwitchTrackBorder", "SwitchKnob", "SwitchCheckedTrack", "SwitchCheckedKnob",
    "ScrollThumb", "ScrollThumbHover",
    "TabBackground", "TabForeground", "TabSelectedBackground", "TabSelectedForeground", "TabBorder",
]

# The tokens in groups, for documentation and theme builders.
TOKEN_GROUPS = [
    ("Window and views", ["WindowBackground", "WindowForeground", "ViewBackground", "ViewForeground", "ViewAlternate",
                          "HeaderBackground", "HeaderForeground"]),
    ("Buttons", ["ControlBackground", "ControlForeground", "ControlBorder",
                 "ControlHoverBackground", "ControlHoverForeground", "ControlHoverBorder",
                 "ControlPressedBackground", "ControlPressedForeground", "ControlPressedBorder",
                 "ControlCheckedBackground", "ControlCheckedForeground", "ControlCheckedBorder",
                 "DefaultBackground", "DefaultForeground", "DefaultBorder", "DefaultHoverBackground", "DefaultPressedBackground"]),
    ("Text fields", ["InputBackground", "InputForeground", "InputBorder", "InputHoverBorder", "InputFocusBorder"]),
    ("States", ["DisabledBackground", "DisabledForeground", "MutedForeground", "Border", "HoverBackground",
                "HoverForeground", "FocusRing", "Link"]),
    ("Accent and selection", ["Accent", "OnAccent", "AccentSoft", "OnAccentSoft", "SelectionBackground", "SelectionForeground"]),
    ("Status", ["Danger", "Success", "Warning", "Info", "DangerSoft", "SuccessSoft", "WarningSoft", "InfoSoft",
                "DangerFill", "OnDangerFill"]),
    ("Popups", ["TooltipBackground", "TooltipForeground", "TooltipBorder", "PopupBackground", "PopupBorder"]),
    ("Check boxes, switches, sliders", ["TrackBackground", "CheckBackground", "CheckBorder", "CheckedBackground",
                                        "CheckedBorder", "CheckMark", "SwitchTrack", "SwitchTrackBorder", "SwitchKnob",
                                        "SwitchCheckedTrack", "SwitchCheckedKnob"]),
    ("Scroll bars and tabs", ["ScrollThumb", "ScrollThumbHover", "TabBackground", "TabForeground", "TabSelectedBackground",
                              "TabSelectedForeground", "TabBorder"]),
]
assert sorted(t for _, ts in TOKEN_GROUPS for t in ts) == sorted(TOKENS), "TOKEN_GROUPS and TOKENS differ"

# The metrics (Resources/Common.xaml): sections of (name, XAML type).
METRICS = [
    ("Type: the body font and size, the heading scale (Theme.H1 ... Theme.H6), lead and small text.", [
        ("FontFamily", "FontFamily"), ("MonospaceFontFamily", "FontFamily"),
        ("FontSize", "sys:Double"), ("SmallFontSize", "sys:Double"), ("DisplayFontSize", "sys:Double"),
        ("H1FontSize", "sys:Double"), ("H2FontSize", "sys:Double"), ("H3FontSize", "sys:Double"),
        ("H4FontSize", "sys:Double"), ("H5FontSize", "sys:Double"), ("H6FontSize", "sys:Double"),
        ("LeadFontSize", "sys:Double"), ("HeadingFontWeight", "FontWeight"),
    ]),
    ("Shapes: corner radii of controls, small parts (check boxes, menu items) and containers (popups, cards).", [
        ("CornerRadius", "CornerRadius"), ("SmallCornerRadius", "CornerRadius"), ("LargeCornerRadius", "CornerRadius"),
        ("TopCornerRadius", "CornerRadius"),
    ]),
    ("The keyboard focus ring: its radius, thickness, and its offset from the control (negative: outside).", [
        ("FocusRingCornerRadius", "CornerRadius"), ("FocusRingThickness", "Thickness"), ("FocusRingMargin", "Thickness"),
    ]),
    ("Sizes: control height, paddings of buttons, text fields and items, check box and radio button size.", [
        ("ControlHeight", "sys:Double"), ("ButtonPadding", "Thickness"), ("InputPadding", "Thickness"),
        ("ItemPadding", "Thickness"), ("MenuItemPadding", "Thickness"), ("CheckSize", "sys:Double"),
        ("ScrollBarSize", "sys:Double"), ("TabPadding", "Thickness"),
    ]),
    ("What a bar and a panel that float over the content are made of (Floating.xaml; nothing: solid), and their corners.", [
        ("BarMaterial", "SurfaceMaterial"), ("PanelMaterial", "SurfaceMaterial"), ("MaterialCornerRadius", "CornerRadius"),
    ]),
]
METRIC_TYPES = {name: typ for _, entries in METRICS for name, typ in entries}
# A complete definition may leave these out: no material (no key), and the corners of LargeCornerRadius. Their keys are
# the same in every theme ("Nt.BarMaterial").
OPTIONAL_METRICS = ["BarMaterial", "PanelMaterial", "MaterialCornerRadius"]
MATERIALS = ["None", "Glass", "FrostedGlass", "Acrylic", "Metal", "Wood", "CarbonFiber",
             "Leather", "Paper", "Stone", "Plastic", "Soft", "Holographic"]
FONT_WEIGHTS = ["Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black"]

# The Material role of a modern palette name (generate-android-theme.py) as a token.
MATERIAL_TOKENS = {
    "Primary": "Accent", "OnPrimary": "OnAccent", "PrimaryContainer": "AccentSoft", "OnPrimaryContainer": "OnAccentSoft",
    "SecondaryContainer": "AccentSoft", "OnSecondaryContainer": "OnAccentSoft", "Tertiary": "Info",
    "Error": "Danger", "OnError": "OnDangerFill", "ErrorContainer": "DangerSoft", "OnErrorContainer": "Danger",
    "Success": "Success", "SuccessContainer": "SuccessSoft", "OnSuccessContainer": "Success",
    "Warning": "Warning", "WarningContainer": "WarningSoft", "OnWarningContainer": "Warning",
    "Surface": "ViewBackground", "OnSurface": "ViewForeground", "OnSurfaceVariant": "MutedForeground",
    "Outline": "ControlBorder", "OutlineVariant": "Border",
    "InverseSurface": "TooltipBackground", "InverseOnSurface": "TooltipForeground", "InversePrimary": "AccentSoft",
    "SurfaceContainerLow": "ViewAlternate", "SurfaceContainer": "WindowBackground",
    "SurfaceContainerHigh": "HoverBackground", "SurfaceContainerHighest": "TrackBackground",
}

# Palette names of the modern controls with a token that no Material role stands for.
MODERN_TOKENS = {"Markdown.Link": "Link"}

# The system colors the themes define, for the parts they do not style (KdeColorScheme.cs keeps the Breeze roles of
# these tokens in step).
SYSTEM_COLORS = [
    ("WindowBrushKey", "ViewBackground"), ("WindowTextBrushKey", "ViewForeground"),
    ("ControlBrushKey", "WindowBackground"), ("ControlTextBrushKey", "WindowForeground"),
    ("GrayTextBrushKey", "MutedForeground"), ("HighlightBrushKey", "SelectionBackground"),
    ("HighlightTextBrushKey", "SelectionForeground"), ("InactiveSelectionHighlightBrushKey", "AccentSoft"),
    ("InactiveSelectionHighlightTextBrushKey", "OnAccentSoft"), ("MenuBrushKey", "PopupBackground"),
    ("MenuTextBrushKey", "WindowForeground"), ("InfoBrushKey", "TooltipBackground"),
    ("InfoTextBrushKey", "TooltipForeground"), ("HotTrackBrushKey", "Link"),
]

# The built-in themes: PresentationFramework.<Theme>/<Theme>.theme.json.
THEMES = ["Bootstrap", "Breeze"]

# Built-in themes made of their own styles: Styles/ replaces most shared ones and uses types of the theme's assembly
# (OWN_NS). A definition cannot extend them.
OWN_STYLE_THEMES = ["Neumorphic"]

# Custom themes in the repository, generated (and checked) with the built-in ones: (definition, output folder).
CUSTOM_THEMES = [("tests/WPF-NT/Modern/Themes/Contoso.theme.json", "tests/WPF-NT/Modern/Themes")]

# The fields of a definition.
THEME_FIELDS = ["$schema", "name", "description", "extends", "paletteKeyPrefix", "kdeColorScheme", "palette", "tokens",
                "metrics", "glyphs"]

# Names a theme cannot have: theme modes and families of WPF and WPF NT, and the key prefix of the shared styles.
RESERVED_NAMES = {"none", "light", "dark", "system", "native", "fluent", "theme", "android", "ios", "neumorphic"}

NAME_RE = re.compile(r"^[A-Za-z][A-Za-z0-9_]*$")
COLOR_RE = re.compile(r"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")
PALETTE_NAME_RE = re.compile(r"^[A-Za-z][A-Za-z0-9_.]*$")
NUMBER = r"-?(\d+(\.\d*)?|\.\d+)"
LENGTHS_RE = re.compile(r"^\s*%s(\s*,\s*%s){0,3}\s*$" % (NUMBER, NUMBER))
PATH_RE = re.compile(r"^(F[01]\s*)?[MmLlHhVvCcSsQqTtAaZz0-9.,\s+\-eE]+$")


def fail(source, message):
    raise SystemExit("%s: %s" % (source, message))


# -------------------------------------------------------------------------------------------------------- definitions
def glyph_names():
    """The glyphs of the shared styles: "Check" for Theme.CheckGlyph."""
    with open(os.path.join(SHARED, "Styles", "Glyphs.xaml"), encoding="utf-8-sig") as fh:
        return re.findall(r'<Geometry x:Key="Theme\.(\w+)Glyph">', fh.read())


def read_definition(path, chain=()):
    """A definition with the entries of the one it extends: (definition, folder of its own Styles, or None)."""
    path = os.path.abspath(path)
    if path in chain:
        fail(path, "extends itself")
    try:
        with open(path, encoding="utf-8-sig") as fh:
            data = json.load(fh)
    except (OSError, ValueError) as e:
        fail(path, "cannot read the definition: %s" % e)
    if not isinstance(data, dict):
        fail(path, "a definition is a JSON object")
    unknown = [k for k in data if k not in THEME_FIELDS]
    if unknown:
        fail(path, "unknown fields: %s (a definition has %s)" % (", ".join(unknown), ", ".join(THEME_FIELDS[1:])))
    for field in ("palette", "tokens", "metrics", "glyphs"):
        if not isinstance(data.get(field, {}), dict):
            fail(path, '"%s" is an object' % field)

    base = None
    extends = data.get("extends")
    if extends is not None:
        if not isinstance(extends, str) or not extends:
            fail(path, '"extends" is a theme name or the path of a definition')
        if extends in THEMES:
            base_path = builtin_definition(extends)
        else:
            base_path = os.path.join(os.path.dirname(path), extends)
        base, _ = read_definition(base_path, chain + (path,))

    merged = {"name": data.get("name"), "description": data.get("description", ""),
              "paletteKeyPrefix": data.get("paletteKeyPrefix"), "kdeColorScheme": bool(data.get("kdeColorScheme", False)),
              "source": path, "extends": base["name"] if base else None}
    for field in ("palette", "tokens", "metrics", "glyphs"):
        merged[field] = dict(base[field]) if base else {}
        merged[field].update(data.get(field, {}))
    metrics = merged["metrics"]
    metrics.setdefault("BarMaterial", "None")
    metrics.setdefault("PanelMaterial", "None")
    if "LargeCornerRadius" in metrics:
        metrics.setdefault("MaterialCornerRadius", metrics["LargeCornerRadius"])
    styles = os.path.join(os.path.dirname(path), "Styles")
    return merged, (styles if os.path.isdir(styles) else None)


def builtin_definition(theme):
    return os.path.join(THEMES_DIR, "PresentationFramework." + theme, theme + ".theme.json")


def by_mode(value, mode):
    """A value or its {"light", "dark"} pair, for a mode ("Light", "Dark")."""
    if isinstance(value, dict):
        return value.get(mode.lower())
    return value


def check_pair(source, what, value, check):
    if isinstance(value, dict):
        if sorted(value) != ["dark", "light"]:
            fail(source, '%s: a {"light", "dark"} pair has those two entries' % what)
        for v in value.values():
            check(v)
    else:
        check(value)


def validate(theme, builtin):
    src = theme["source"]
    name = theme["name"]
    if not isinstance(name, str) or not NAME_RE.match(name):
        fail(src, '"name" is a letter followed by letters, digits or underscores: %r' % (name,))
    if (name.lower() in RESERVED_NAMES and not (builtin and name in OWN_STYLE_THEMES)) or (not builtin and name.lower() in {t.lower() for t in THEMES}):
        fail(src, '"%s" is the name of a theme or theme mode of WPF or WPF NT' % name)
    if theme["paletteKeyPrefix"] is None:
        theme["paletteKeyPrefix"] = name + ".Color."
    prefix = theme["paletteKeyPrefix"]
    if not isinstance(prefix, str) or not re.match(r"^[A-Za-z][A-Za-z0-9_.]*\.$", prefix):
        fail(src, '"paletteKeyPrefix" is a key prefix ending with a dot: %r' % (prefix,))

    palette = theme["palette"]
    for key, value in palette.items():
        if not PALETTE_NAME_RE.match(key):
            fail(src, "palette: %r is not a name (letters, digits, underscores and dots)" % key)

        def color(v, key=key):
            if not isinstance(v, str) or not COLOR_RE.match(v):
                fail(src, 'palette: %s: %r is not "#RRGGBB" or "#AARRGGBB"' % (key, v))
        check_pair(src, "palette: " + key, value, color)

    tokens = theme["tokens"]
    unknown = [t for t in tokens if t not in TOKENS]
    if unknown:
        fail(src, "tokens: unknown tokens %s" % ", ".join(unknown))
    missing = [t for t in TOKENS if t not in tokens]
    if missing:
        fail(src, "tokens without a color: %s" % ", ".join(missing))
    for token, value in tokens.items():
        check_pair(src, "tokens: " + token, value, lambda v, token=token: parse_reference(src, token, v, palette))

    metrics = theme["metrics"]
    unknown = [m for m in metrics if m not in METRIC_TYPES]
    if unknown:
        fail(src, "metrics: unknown metrics %s" % ", ".join(unknown))
    missing = [m for m in METRIC_TYPES if m not in metrics]
    if missing:
        fail(src, "metrics without a value: %s" % ", ".join(missing))
    for metric, value in metrics.items():
        metric_text(src, metric, value)

    glyphs = glyph_names()
    for glyph, data in theme["glyphs"].items():
        if glyph not in glyphs:
            fail(src, "glyphs: unknown glyph %s (the glyphs are %s)" % (glyph, ", ".join(glyphs)))
        if not isinstance(data, str) or not PATH_RE.match(data):
            fail(src, "glyphs: %s: %r is not path data" % (glyph, data))

    if theme["kdeColorScheme"] and name != "Breeze":
        fail(src, '"kdeColorScheme" is the Breeze theme\'s: only it takes the colors of a KDE color scheme')


def parse_reference(src, token, spec, palette):
    """A color reference: (palette name or None, color or None, opacity)."""
    if not isinstance(spec, str):
        fail(src, "tokens: %s: %r is not a color reference" % (token, spec))
    ref, _, alpha = spec.partition("@")
    opacity = 1.0
    if alpha:
        try:
            opacity = float(alpha)
        except ValueError:
            opacity = -1
        if not 0 <= opacity <= 1:
            fail(src, "tokens: %s: the opacity of %r is a number from 0 to 1" % (token, spec))
    if ref.startswith("#"):
        if not COLOR_RE.match(ref):
            fail(src, 'tokens: %s: %r is not "#RRGGBB" or "#AARRGGBB"' % (token, ref))
        return None, ref, opacity
    if ref not in palette:
        fail(src, "tokens: %s: %r is not a palette name or a color" % (token, ref))
    return ref, None, opacity


def resolve(theme, spec, mode):
    """The color ("#RRGGBB" or "#AARRGGBB") of a reference in a mode."""
    ref, literal, opacity = parse_reference(theme["source"], "?", by_mode(spec, mode), theme["palette"])
    color = literal if ref is None else by_mode(theme["palette"][ref], mode)
    hexes = color[1:].upper()
    a, rgb = (int(hexes[:2], 16), hexes[2:]) if len(hexes) == 8 else (255, hexes)
    a = round(a * opacity)
    return "#" + rgb if a == 255 else "#%02X%s" % (a, rgb)


def metric_text(src, metric, value):
    """A metric's value as XAML text."""
    typ = METRIC_TYPES[metric]
    if typ == "sys:Double":
        if isinstance(value, bool) or not isinstance(value, (int, float)) or value < 0:
            fail(src, "metrics: %s is a number of pixels (not negative): %r" % (metric, value))
        return repr(value) if isinstance(value, float) and value != int(value) else str(int(value))
    if typ in ("Thickness", "CornerRadius"):
        if isinstance(value, (int, float)) and not isinstance(value, bool):
            value = repr(value) if isinstance(value, float) and value != int(value) else str(int(value))
        if not isinstance(value, str) or not LENGTHS_RE.match(value) or value.count(",") == 2:
            fail(src, 'metrics: %s is a %s: one, two or four numbers ("8", "8,4", "8,4,8,4"): %r' % (metric, typ, value))
        return value.strip()
    if typ == "SurfaceMaterial":
        if value not in MATERIALS:
            fail(src, "metrics: %s is one of %s: %r" % (metric, ", ".join(MATERIALS), value))
        return value
    if typ == "FontWeight":
        if value not in FONT_WEIGHTS:
            fail(src, "metrics: %s is one of %s: %r" % (metric, ", ".join(FONT_WEIGHTS), value))
        return value
    if not isinstance(value, str) or not value.strip():
        fail(src, "metrics: %s is a font family list (\"Segoe UI, Arial\"): %r" % (metric, value))
    return escape(value.strip())


# ------------------------------------------------------------------------------------------------------------- output
HEADER = "<!-- Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->\n"
ROOT_OPEN = ('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"\n'
             '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"\n'
             '                    xmlns:sys="clr-namespace:System;assembly=System.Runtime">\n')
ALLOWED_NS = {"": "http://schemas.microsoft.com/winfx/2006/xaml/presentation",
              "x": "http://schemas.microsoft.com/winfx/2006/xaml",
              "sys": "clr-namespace:System;assembly=System.Runtime",
              "nt": "clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework"}

# The namespaces of a theme's own types, by theme.
OWN_NS = {"Neumorphic": {"soft": "clr-namespace:WpfNt.Themes.Neumorphic"}}


def root_open(name):
    own = "".join('\n                    xmlns:%s="%s"' % ns for ns in OWN_NS.get(name, {}).items())
    nt = '                    xmlns:nt="%s"\n' % ALLOWED_NS["nt"]
    first, last = ROOT_OPEN[:-2].rsplit("\n", 1)
    return first + "\n" + nt + last + own + ">\n"


def modern_tokens():
    out = []
    for name in android.modern_names():
        if name in MODERN_TOKENS:
            out.append((name, MODERN_TOKENS[name]))
            continue
        role = android.modern_role(name)
        if role is None:
            continue
        if role not in MATERIAL_TOKENS:
            raise SystemExit("no token for the Material role %s (%s)" % (role, name))
        out.append((name, MATERIAL_TOKENS[role]))
    return out


def definition_name(theme):
    return os.path.basename(theme["source"])


def wrap(text, indent="  ", width=118):
    lines, line = [], indent
    for word in text.split():
        if len(line) + len(word) + 1 > width and line.strip():
            lines.append(line.rstrip())
            line = indent
        line += word + " "
    if line.strip():
        lines.append(line.rstrip())
    return "\n".join(lines)


def colors_xaml(theme, mode):
    name, prefix = theme["name"], theme["paletteKeyPrefix"]
    dark = mode == "Dark"
    out = [HEADER, "<!-- GENERATED by %s from %s: the %s %s palette. -->\n" % (SCRIPT, definition_name(theme), name, mode.lower()), ROOT_OPEN]
    if theme["palette"]:
        out.append("  <!-- The palette (%s<Name> Color, %s<Name>Brush). -->\n" % (prefix, prefix))
    for key, value in theme["palette"].items():
        color = resolve(theme, key, mode)
        out.append('  <Color x:Key="%s%s">%s</Color>\n' % (prefix, key, color))
        out.append('  <SolidColorBrush x:Key="%s%sBrush" Color="%s" />\n' % (prefix, key, color))
    values = {t: resolve(theme, theme["tokens"][t], mode) for t in TOKENS}

    def role(token):
        ref = by_mode(theme["tokens"][token], mode)
        return None if ref.startswith("#") else ref

    roles = [(name + "." + t, role(t)) for t in TOKENS if role(t)] if theme["kdeColorScheme"] else []
    out.append("  <!-- Tokens of the shared styles (%s.<Token> Color, %s.<Token>Brush). -->\n" % (name, name))
    for t in TOKENS:
        out.append('  <Color x:Key="%s.%s">%s</Color>\n' % (name, t, values[t]))
        out.append('  <SolidColorBrush x:Key="%s.%sBrush" Color="%s" />\n' % (name, t, values[t]))
    out.append('  <sys:Boolean x:Key="%s.IsDark">%s</sys:Boolean>\n' % (name, "True" if dark else "False"))
    out.append("  <!-- The modern controls (WpfNt.Modern): dark palette defaults, and the palette names with a token. -->\n")
    out.append('  <sys:Boolean x:Key="ModernTheme.IsDark">%s</sys:Boolean>\n' % ("True" if dark else "False"))
    for modern, token in modern_tokens():
        out.append('  <Color x:Key="%s">%s</Color>\n' % (modern, values[token]))
        if theme["kdeColorScheme"] and role(token):
            roles.append((modern, role(token)))
    out.append("  <!-- System colors, for the parts the theme does not style. -->\n")
    for key, token in SYSTEM_COLORS:
        out.append('  <SolidColorBrush x:Key="{x:Static SystemColors.%s}" Color="%s" />\n' % (key, values[token]))
    if roles:
        out.append("  <!-- The colors derived from KDE roles, for the user's color scheme (KdeColorScheme.Apply). -->\n")
        out.append('  <sys:String x:Key="%s.Roles">%s</sys:String>\n' % (name, ";".join("%s=%s" % r for r in roles)))
    out.append("</ResourceDictionary>\n")
    return "".join(out)


def common_xaml(theme):
    intro = "GENERATED by %s from %s: the metrics of the %s theme." % (SCRIPT, definition_name(theme), theme["name"])
    out = [HEADER, "<!--\n" + wrap(intro + " " + theme["description"]) + "\n-->\n"]
    out.append(ROOT_OPEN)
    for title, entries in METRICS:
        out.append("\n  <!-- %s -->\n" % title)
        for metric, typ in entries:
            if typ == "SurfaceMaterial":
                material = metric_text(theme["source"], metric, theme["metrics"][metric])
                if material != "None":
                    out.append('  <%sMaterial x:Key="Nt.%s" />\n' % (material, metric))
                continue
            out.append('  <%s x:Key="%s">%s</%s>\n' % (typ, ("Nt." if metric in OPTIONAL_METRICS else "Theme.") + metric, metric_text(theme["source"], metric, theme["metrics"][metric]), typ))
    out.append("</ResourceDictionary>\n")
    return "".join(out)


def inner(text, source, name, label):
    m = re.search(r"<ResourceDictionary\b([^>]*)>(.*)</ResourceDictionary>", text, re.S)
    if not m:
        raise SystemExit("%s: no ResourceDictionary" % source)
    for prefix, ns in re.findall(r'xmlns:?(\w*)="([^"]*)"', m.group(1)):
        if ALLOWED_NS.get(prefix, OWN_NS.get(name, {}).get(prefix)) != ns:
            raise SystemExit("%s: namespace %s=%s is not one of the theme's" % (source, prefix, ns))
    body = re.sub(r"\bTheme\.", name + ".", m.group(2))
    return "\n  <!-- ===== %s ===== -->" % label + body.rstrip() + "\n"


def read(path):
    with open(path, encoding="utf-8-sig") as fh:
        return fh.read()


# Styles that others build on (BasedOn and StaticResource need them first); the rest follow alphabetically.
STYLE_ORDER = ["Glyphs", "FocusVisual", "Typography", "ScrollBar", "ScrollViewer", "Button", "CheckBox", "TextBox",
               "ComboBox", "ListBox", "Menu"]


def theme_xaml(theme, own_styles, mode, colors, common, builtin):
    name = theme["name"]
    styles = {}
    for f in sorted(os.listdir(os.path.join(SHARED, "Styles"))):
        if f.endswith(".xaml"):
            styles[f[:-5]] = (os.path.join(SHARED, "Styles", f), "DesktopShared/Styles/" + f)
    if own_styles:
        for f in sorted(os.listdir(own_styles)):
            if f.endswith(".xaml"):
                styles[f[:-5]] = (os.path.join(own_styles, f), "Styles/" + f)
    names = sorted(styles)
    ordered = [n for n in STYLE_ORDER if n in names] + [n for n in names if n not in STYLE_ORDER]
    if builtin:
        sources = "%s (Resources/%s.xaml, Resources/Common.xaml)," % (definition_name(theme), mode)
        labels = ("Resources/%s.xaml" % mode, "Resources/Common.xaml")
    else:
        sources = "%s," % definition_name(theme)
        labels = ("%s palette (%s)" % (mode, definition_name(theme)), "metrics (%s)" % definition_name(theme))
    extends = ", based on %s" % theme["extends"] if theme["extends"] else ""
    intro = ("The %s theme of WPF NT%s, %s. GENERATED by %s from %s Themes/DesktopShared/Styles/*.xaml and "
             "Styles/*.xaml: edit those and run the script." % (name, extends, mode.lower(), SCRIPT, sources))
    out = [HEADER, "<!--\n" + wrap(intro) + "\n-->\n", root_open(name)]
    out.append(inner(colors, labels[0], name, labels[0]))
    out.append(inner(common, labels[1], name, labels[1]))
    for n in ordered:
        path, label = styles[n]
        text = read(path)
        if n == "Glyphs":
            for glyph, data in theme["glyphs"].items():
                text = re.sub(r'(<Geometry x:Key="Theme\.%sGlyph">)[^<]*(</Geometry>)' % glyph,
                              lambda m, data=data: m.group(1) + escape(data.strip()) + m.group(2), text)
        out.append(inner(text, path, name, label))
    out.append("</ResourceDictionary>\n")
    text = "".join(out)
    keys = re.findall(r'x:Key="([^"]+)"', text)
    duplicates = sorted({k for k in keys if keys.count(k) > 1})
    if duplicates:
        raise SystemExit("%s.%s: keys defined twice: %s" % (name, mode, ", ".join(duplicates)))
    return text


def color_reference_schema():
    single = {"type": "string",
              "pattern": r"^(#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})|[A-Za-z][A-Za-z0-9_.]*)(@(0(\.[0-9]+)?|1(\.0+)?|\.[0-9]+))?$"}
    return single


def tables_json():
    """The generator's tables, for its port in the theme builder (samples/ThemeBuilder), which writes the same XAML."""
    tables = {
        "$comment": "GENERATED by %s: its tables, read by samples/ThemeBuilder (ThemeGenerator.cs)." % SCRIPT,
        "tokens": TOKENS,
        "tokenGroups": [{"name": n, "tokens": ts} for n, ts in TOKEN_GROUPS],
        "metrics": [{"title": t, "entries": [{"name": n, "type": ty} for n, ty in es]} for t, es in METRICS],
        "fontWeights": FONT_WEIGHTS,
        "modernTokens": [[n, t] for n, t in modern_tokens()],
        "systemColors": [[k, t] for k, t in SYSTEM_COLORS],
        "styleOrder": STYLE_ORDER,
        "reservedNames": sorted(RESERVED_NAMES),
        "builtinThemes": THEMES,
    }
    return json.dumps(tables, indent=1, ensure_ascii=False) + "\n"


def schema_json():
    """The JSON schema of a definition, for editors and theme builders."""
    color = {"type": "string", "pattern": r"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"}

    def pair(value):
        return {"oneOf": [value, {"type": "object", "properties": {"light": value, "dark": value},
                                  "required": ["light", "dark"], "additionalProperties": False}]}

    def metric(typ):
        if typ == "sys:Double":
            return {"type": "number", "minimum": 0}
        if typ in ("Thickness", "CornerRadius"):
            return {"oneOf": [{"type": "number"}, {"type": "string", "pattern": LENGTHS_RE.pattern}]}
        if typ == "FontWeight":
            return {"enum": FONT_WEIGHTS}
        if typ == "SurfaceMaterial":
            return {"enum": MATERIALS}
        return {"type": "string", "minLength": 1}

    schema = {
        "$schema": "https://json-schema.org/draft/2020-12/schema",
        "$comment": "GENERATED by %s: the definition of a WPF NT desktop theme (docs/themes/CUSTOM.md)." % SCRIPT,
        "title": "WPF NT desktop theme",
        "type": "object",
        "required": ["name"],
        "additionalProperties": False,
        "properties": {
            "$schema": {"type": "string"},
            "name": {"type": "string", "pattern": NAME_RE.pattern,
                     "description": "The theme family: ThemeMode \"<name>\", \"<name>.Light\", \"<name>.Dark\"; the key prefix of its resources."},
            "description": {"type": "string"},
            "extends": {"type": "string", "description": "A theme (%s) or the path of a definition whose entries this one overrides." % ", ".join(THEMES)},
            "paletteKeyPrefix": {"type": "string", "pattern": r"^[A-Za-z][A-Za-z0-9_.]*\.$",
                                 "description": "The key prefix of the palette's resources (default \"<name>.Color.\")."},
            "kdeColorScheme": {"type": "boolean", "description": "Breeze only: the palette is KDE color roles, replaced by the user's color scheme on KDE Plasma."},
            "palette": {"type": "object", "propertyNames": {"pattern": PALETTE_NAME_RE.pattern},
                        "additionalProperties": pair(color),
                        "description": "Named colors, \"#RRGGBB\" or \"#AARRGGBB\", or {\"light\", \"dark\"}."},
            "tokens": {"type": "object", "additionalProperties": False,
                       "properties": {t: pair(color_reference_schema()) for t in TOKENS},
                       "description": "The colors of the shared styles: a color, or a palette name, either with \"@<opacity>\"; or {\"light\", \"dark\"}."},
            "metrics": {"type": "object", "additionalProperties": False,
                        "properties": {m: metric(t) for m, t in METRIC_TYPES.items()},
                        "description": "Fonts, the type scale (pixels), corner radii, the focus ring, sizes and paddings."},
            "glyphs": {"type": "object", "additionalProperties": False,
                       "properties": {g: {"type": "string", "pattern": PATH_RE.pattern} for g in glyph_names()},
                       "description": "Path data on a 16 x 16 grid (stroked) replacing the shared glyphs."},
        },
        "allOf": [{"if": {"not": {"required": ["extends"]}},
                   "then": {"required": ["palette", "tokens", "metrics"],
                            "properties": {"tokens": {"required": TOKENS}, "metrics": {"required": [m for m in METRIC_TYPES if m not in OPTIONAL_METRICS]}}}}],
    }
    return json.dumps(schema, indent=2, ensure_ascii=False) + "\n"


def generate(definition, builtin):
    theme, own_styles = read_definition(definition)
    validate(theme, builtin)
    files = {}
    common = common_xaml(theme)
    folder = os.path.dirname(theme["source"])
    if builtin:
        files[os.path.join(folder, "Resources", "Common.xaml")] = common
    for mode in ("Light", "Dark"):
        colors = colors_xaml(theme, mode)
        if builtin:
            files[os.path.join(folder, "Resources", mode + ".xaml")] = colors
        files[(mode, theme["name"])] = theme_xaml(theme, own_styles, mode, colors, common, builtin)
    return theme, files


def write(files, check):
    stale = []
    for path, text in files.items():
        old = read(path) if os.path.exists(path) else None
        if old != text:
            stale.append(path)
            if not check:
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "w", encoding="utf-8", newline="\n") as fh:
                    fh.write(text)
    for path in stale:
        shown = os.path.relpath(path, ROOT) if os.path.abspath(path).startswith(ROOT + os.sep) else path
        print(("out of date: " if check else "wrote ") + shown)
    return 1 if check and stale else 0


def main(argv):
    check = "--check" in argv
    args = [a for a in argv if a != "--check"]
    files = {}
    if "--theme" in args:
        i = args.index("--theme")
        if i + 1 >= len(args):
            raise SystemExit("usage: %s --theme <name>.theme.json [--out <folder>] [--check]" % SCRIPT)
        definition = args[i + 1]
        out = None
        if "--out" in args:
            j = args.index("--out")
            if j + 1 >= len(args):
                raise SystemExit("--out needs a folder")
            out = args[j + 1]
        files.update(custom_files(definition, out))
    else:
        for name in THEMES + OWN_STYLE_THEMES:
            _, generated = generate(builtin_definition(name), builtin=True)
            folder = os.path.join(THEMES_DIR, "PresentationFramework." + name)
            for key, text in generated.items():
                if isinstance(key, tuple):
                    mode, _ = key
                    key = os.path.join(folder, "Themes", "%s.%s.xaml" % (name, mode))
                files[key] = text
        files[SCHEMA] = schema_json()
        files[TABLES] = tables_json()
        for definition, out in CUSTOM_THEMES:
            files.update(custom_files(os.path.join(ROOT, definition), os.path.join(ROOT, out)))
    return write(files, check)


def custom_files(definition, out):
    """The two dictionaries of a custom theme, by path (default folder: Themes next to the definition)."""
    theme, generated = generate(definition, builtin=False)
    out = os.path.abspath(out or os.path.join(os.path.dirname(theme["source"]), "Themes"))
    return {os.path.join(out, "%s.%s.xaml" % (name, mode)): text for (mode, name), text in generated.items()}


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
