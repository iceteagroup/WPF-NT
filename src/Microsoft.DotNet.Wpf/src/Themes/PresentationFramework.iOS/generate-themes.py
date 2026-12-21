#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""
Generates the self-contained iOS theme dictionaries Themes/iOS.Light.xaml and Themes/iOS.Dark.xaml (the files the
project compiles) from the sources next to this script, like ThemeGenerator.Fluent.ps1 does for the Fluent theme:

  Resources/Colors.<Appearance>.xaml   iOS system colors ("iOS.<Name>Color")
  (generated)                          a SolidColorBrush "iOS.<Name>" for every "iOS.<Name>Color"
  Resources/Modern.<Appearance>.xaml   the WpfNt.Modern palette names in iOS colors (generated here from the palette
                                       names the modern controls read, see MODERN_ROLES)
  Resources/Common.xaml                fonts, type scale, metrics, glyphs
  Styles/*.xaml                        control styles, in STYLE_ORDER (later files may StaticResource earlier ones)

Run it after changing any of these: python3 generate-themes.py
"""

import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
MODERN_SOURCES = os.path.join(REPO, "src", "Microsoft.DotNet.Wpf", "src", "WpfNt.Modern")

# Styles that others reference with StaticResource come first; the rest follow alphabetically.
STYLE_ORDER = [
    "Typography", "FocusVisual", "Button", "ToggleButton", "RepeatButton", "CheckBox", "Switch", "RadioButton",
    "ScrollBar", "ScrollViewer", "TextBox", "PasswordBox", "RichTextBox", "Hyperlink", "Label", "Separator",
    "ToolTip", "ListBox", "Segmented", "ListView", "GridView", "ComboBox", "TabControl", "Menu", "MenuItem",
    "ContextMenu", "Slider", "ProgressBar", "Expander", "GroupBox", "TreeView", "Calendar", "DatePicker",
    "DataGrid", "StatusBar", "ToolBar", "Window",
]

HEADER = """<!-- Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->
<!--
  WPF NT iOS theme, {appearance} appearance. THIS IS A GENERATED FILE: do not edit it, edit Resources/*.xaml and
  Styles/*.xaml and run generate-themes.py. See docs/themes/IOS.md.
-->
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:sys="clr-namespace:System;assembly=System.Runtime"
                    xmlns:nt="clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework">
"""

# ---------------------------------------------------------------------------------------------- modern palette
LIGHT = {
    "tint": "#007AFF", "green": "#34C759", "red": "#FF3B30", "orange": "#FF9500", "teal": "#30B0C7",
    "gray": "#8E8E93", "gray3": "#C7C7CC", "label": "#000000", "secondary": "#8A8A8E", "tertiary": "#C4C4C6",
    "surface": "#FFFFFF", "page": "#F2F2F7", "surface2": "#F2F2F7", "border": "#E5E5EA", "track": "#E5E5EA",
    "selected": "#E5E5EA", "hover": "#F2F2F7", "shadow": "#D1D1D6", "white": "#FFFFFF", "focus": "#80007AFF",
    "segtrack": "#EEEEF0", "segselected": "#FFFFFF", "clear": "#00000000", "avatar": "#A1A1A6",
}
DARK = {
    "tint": "#0A84FF", "green": "#30D158", "red": "#FF453A", "orange": "#FF9F0A", "teal": "#40C8E0",
    "gray": "#8E8E93", "gray3": "#48484A", "label": "#FFFFFF", "secondary": "#98989F", "tertiary": "#5A5A5E",
    "surface": "#1C1C1E", "page": "#000000", "surface2": "#2C2C2E", "border": "#38383A", "track": "#3A3A3C",
    "selected": "#3A3A3C", "hover": "#2C2C2E", "shadow": "#000000", "white": "#FFFFFF", "focus": "#800A84FF",
    "segtrack": "#313135", "segselected": "#636366", "clear": "#00000000", "avatar": "#636366",
}

# Palette part (the text after the dot) -> role. "soft:<role>" is the role's color as a tinted fill.
MODERN_ROLES = {
    "Primary": "tint", "PrimaryFilled": "tint", "Selection": "tint", "Focus": "tint",
    "Success": "green", "SuccessFilled": "green", "New": "green", "Online": "green",
    "Warning": "orange", "WarningFilled": "orange", "Threshold": "orange", "Away": "orange", "Count": "orange",
    "Danger": "red", "DangerFilled": "red", "Error": "red", "Invalid": "red", "Old": "red", "Marker": "red",
    "Busy": "red", "Teal": "teal",
    "Neutral": "gray", "NeutralFilled": "gray", "Offline": "gray", "ScrollBar": "gray", "ScrollThumb": "gray",
    "Text": "label", "Title": "label", "Value": "label", "WindowText": "label", "ButtonText": "label",
    "CloseHoverText": "label",
    "Muted": "secondary", "Detail": "secondary", "Time": "secondary", "SubLabel": "secondary", "Mark": "secondary",
    "GridText": "secondary", "Label": "secondary", "Icon": "secondary",
    "Background": "surface", "Card": "surface", "Surface": "surface", "Row": "surface", "ActionBack": "surface",
    "InputBackground": "surface", "ButtonBackground": "surface", "Ring": "surface", "Window": "page",
    "CommentBackground": "surface2", "Weekend": "surface2", "Soft": "surface2", "Art": "surface2",
    "Empty": "surface2", "Action": "surface2", "ButtonBack": "surface2", "NeutralSoft": "surface2",
    "SoftNeutral": "surface2", "ButtonHover": "hover",
    "Border": "border", "InputBorder": "border", "ButtonBorder": "border", "Grid": "border",
    "Separator": "border", "Connector": "border",
    "Track": "track", "ProgressTrack": "track", "ButtonPressed": "selected",
    "PrimarySoft": "soft:tint", "SoftPrimary": "soft:tint", "IconBack": "soft:tint", "Drop": "soft:tint",
    "Selected": "soft:tint", "Hover": "soft:tint", "FocusHalo": "soft:tint", "Avatar": "soft:tint",
    "SuccessSoft": "soft:green", "SoftSuccess": "soft:green", "NewBackground": "soft:green",
    "WarningSoft": "soft:orange", "SoftWarning": "soft:orange", "CountBackground": "soft:orange",
    "DangerSoft": "soft:red", "SoftDanger": "soft:red", "OldBackground": "soft:red",
    "FilledText": "white", "PrimaryText": "white", "Shadow": "shadow", "FocusRing": "focus",
}

# Whole names whose role differs from their part's.
MODERN_OVERRIDES = {
    "Avatar.Label": "label", "Avatar.Background": "avatar", "Avatar.Foreground": "white",
    "Sparkline.Muted": "gray3",
    "SegmentedButton.Track": "segtrack", "SegmentedButton.Selected": "segselected",
    "SegmentedButton.Border": "clear", "SegmentedButton.Text": "label",
    "SegmentedButton.PillSelectedText": None, "SegmentedButton.PillText": None, "SegmentedButton.Pill": None,
    "SegmentedButton.PillSelected": None,
    "ChartView.TooltipBack": None, "ChartView.TooltipText": None, "ChartView.TooltipTitle": None,
    "MediaPlayerView.Buffered": "gray3",
    # Navigation (NavigationShell, SplitView, TabBar, NavigationBar): the iOS sidebar, tab bar and navigation bar.
    "NavigationItem.Text": "label", "NavigationItem.Muted": "gray", "NavigationItem.SelectedText": "tint",
    "NavigationItem.Selected": "soft:tint", "NavigationItem.Hover": "hover", "NavigationItem.Indicator": "tint",
    "NavigationItem.Disabled": "tertiary", "NavigationItem.Badge": "red", "NavigationItem.BadgeText": "white",
    "NavigationShell.Pane": "page", "NavigationShell.Bar": "surface", "NavigationShell.Icon": "tint",
    "NavigationShell.Title": "label", "SplitView.Pane": "page", "SplitView.Scrim": None,
    "TabBar.Background": "surface", "NavigationBar.Background": "surface", "NavigationBar.Title": "label",
    # Feedback: alerts, menus, the activity indicator; the snackbar keeps its own (dark) colors.
    "ContentDialog.Background": "surface", "ContentDialog.Text": "label", "ContentDialog.Title": "label",
    "ContentDialog.Footer": None, "ContentDialog.Scrim": None, "Flyout.Background": "surface", "Flyout.Text": "label",
    "InfoBar.Informational": "tint", "InfoBar.InformationalSoft": "soft:tint", "InfoBar.ErrorSoft": "soft:red",
    "ProgressRing.Indicator": "tint", "ProgressRing.Spokes": "gray",
    "Snackbar.Background": None, "Snackbar.Text": None, "Snackbar.Action": None,
    # Inputs: the iOS switch, stepper, contact picture and badge; stars in orange.
    "ToggleSwitch.On": "green", "ToggleSwitch.Track": "track", "ToggleSwitch.Border": None,
    "ToggleSwitch.OffKnob": "white", "ToggleSwitch.OnKnob": "white", "ToggleSwitch.Text": "label",
    "NumericUpDown.Glyph": "label", "NumericUpDown.GlyphDisabled": "tertiary", "NumericUpDown.Header": "label",
    "NumericUpDown.Separator": "gray3", "NumericUpDown.Stepper": "selected",
    "PersonPicture.Background": "avatar", "PersonPicture.Foreground": "white", "PersonPicture.Badge": "red",
    "PersonPicture.BadgeRing": "surface", "PersonPicture.BadgeText": "white",
    "RatingControl.Rated": "orange", "RatingControl.Unrated": "gray3", "RatingControl.Placeholder": "gray",
    "RatingControl.Caption": "secondary", "RatingControl.Focus": "tint",
    "ColorPicker.Border": "border", "ColorPicker.Focus": "tint", "ColorPicker.Text": "label",
    # Chat (ChatBox, and MarkdownView and HtmlView, which share the Markdown names).
    "ChatBox.Accent": "tint", "ChatBox.Hover": "hover", "ChatBox.Input": "surface", "ChatBox.Line": "border",
    "ChatBox.MutedText": "secondary", "ChatBox.OwnBubble": "soft:tint",
    "Markdown.Accent": "tint", "Markdown.Link": "tint", "Markdown.MutedText": "secondary", "Markdown.Selection": "soft:tint",
}


def mix(a, b, t):
    """Blends "#RRGGBB" a toward b by t."""
    ca = [int(a[i:i + 2], 16) for i in (1, 3, 5)]
    cb = [int(b[i:i + 2], 16) for i in (1, 3, 5)]
    return "#" + "".join("%02X" % round(x + (y - x) * t) for x, y in zip(ca, cb))


def resolve(role, colors, dark):
    if role.startswith("soft:"):
        base = colors[role[5:]]
        return mix(colors["surface"], base, 0.28 if dark else 0.14)
    return colors[role]


def modern_names():
    pattern = re.compile(r'"([A-Za-z]+)\.([A-Za-z]+)",\s*"#[0-9A-Fa-f]+",\s*"#[0-9A-Fa-f]+"')
    names = set()
    for root, _, files in os.walk(MODERN_SOURCES):
        if os.sep + "obj" in root or os.sep + "bin" in root:
            continue
        for f in files:
            if f.endswith(".cs"):
                with open(os.path.join(root, f), encoding="utf-8") as fh:
                    for m in pattern.finditer(fh.read()):
                        names.add(m.group(1) + "." + m.group(2))
    return sorted(names)


def write_modern(appearance, colors, dark):
    names = modern_names()
    if not names:
        # Outside the repository (no modern control sources): keep the committed palette.
        return
    lines = []
    skipped = []
    for name in names:
        part = name.split(".", 1)[1]
        role = MODERN_OVERRIDES[name] if name in MODERN_OVERRIDES else MODERN_ROLES.get(part)
        if role is None:
            skipped.append(name)
            continue
        lines.append('  <Color x:Key="%s">%s</Color>' % (name, resolve(role, colors, dark)))
    path = os.path.join(HERE, "Resources", "Modern.%s.xaml" % appearance)
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("<!-- Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->\n")
        fh.write("<!--\n  WpfNt.Modern palette names (docs/MODERN.md, \"Colors\") in iOS %s colors, so the modern controls\n"
                 "  match the theme. GENERATED by generate-themes.py from the palette names in src/Microsoft.DotNet.Wpf/src/WpfNt.Modern.\n"
                 "  Names left to the controls' own defaults: %s.\n-->\n" % (appearance.lower(), ", ".join(skipped) or "none"))
        fh.write('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"\n'
                 '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">\n')
        fh.write("\n".join(lines) + "\n</ResourceDictionary>\n")


# ---------------------------------------------------------------------------------------------- assembly
BODY = re.compile(r"<ResourceDictionary\b[^>]*>(.*)</ResourceDictionary>", re.S)


def body(path):
    with open(path, encoding="utf-8") as fh:
        text = fh.read()
    m = BODY.search(text)
    if not m:
        sys.exit("no ResourceDictionary in " + path)
    return m.group(1).strip("\n")


def brushes(colors_path):
    with open(colors_path, encoding="utf-8") as fh:
        keys = re.findall(r'<Color x:Key="(iOS\.[A-Za-z0-9]+)Color">', fh.read())
    return "\n".join('  <SolidColorBrush x:Key="%s" Color="{StaticResource %sColor}" />' % (k, k) for k in keys)


def styles():
    names = [f[:-5] for f in os.listdir(os.path.join(HERE, "Styles")) if f.endswith(".xaml")]
    ordered = [n for n in STYLE_ORDER if n in names] + sorted(n for n in names if n not in STYLE_ORDER)
    return [os.path.join(HERE, "Styles", n + ".xaml") for n in ordered]


def generate(appearance):
    colors = os.path.join(HERE, "Resources", "Colors.%s.xaml" % appearance)
    parts = [
        ("Colors." + appearance, body(colors)),
        ("Brushes", brushes(colors)),
        ("Modern." + appearance, body(os.path.join(HERE, "Resources", "Modern.%s.xaml" % appearance))),
        ("Common", body(os.path.join(HERE, "Resources", "Common.xaml"))),
    ]
    for path in styles():
        parts.append(("Styles/" + os.path.basename(path), body(path)))
    out = HEADER.format(appearance=appearance.lower())
    for name, text in parts:
        out += "\n  <!-- " + "=" * 40 + " " + name + " -->\n" + text + "\n"
    out += "</ResourceDictionary>\n"
    # Keys of the dictionary itself (two-space indented elements) must be unique.
    keys = re.findall(r'^  <[^ >]+[^>]*?x:Key="([^"]+)"', out, re.M)
    duplicates = sorted({k for k in keys if keys.count(k) > 1})
    if duplicates:
        sys.exit("duplicate keys: " + ", ".join(duplicates))
    path = os.path.join(HERE, "Themes", "iOS.%s.xaml" % appearance)
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(out)
    print("generated", os.path.relpath(path, REPO))


if __name__ == "__main__":
    write_modern("Light", LIGHT, False)
    write_modern("Dark", DARK, True)
    generate("Light")
    generate("Dark")
