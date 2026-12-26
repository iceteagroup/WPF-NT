#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""
Generates the Android (Material 3) theme of WPF NT: src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.Android/.

  Resources/Light.xaml, Resources/Dark.xaml   the color roles (from PALETTES below), state layers and modern palette
  Themes/Android.Light.xaml, Android.Dark.xaml the self-contained theme dictionaries ThemeManager loads: colors,
                                               Resources/Common.xaml and every Styles/*.xaml, in STYLE_ORDER

What ThemeGenerator.Fluent.ps1 does for the Fluent theme. Run it after editing a style or the palette:

  python3 eng/WPF-NT/generate-android-theme.py [--check]

--check fails (exit 1) when the generated files are out of date.
"""

import os
import re
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
THEME = os.path.join(ROOT, "src", "Microsoft.DotNet.Wpf", "src", "Themes", "PresentationFramework.Android")

# The Material 3 baseline color scheme (seed #6750A4), plus success and warning roles for the modern controls.
PALETTES = {
    "Light": {
        "Primary": "#6750A4", "OnPrimary": "#FFFFFF", "PrimaryContainer": "#EADDFF", "OnPrimaryContainer": "#21005D",
        "Secondary": "#625B71", "OnSecondary": "#FFFFFF", "SecondaryContainer": "#E8DEF8", "OnSecondaryContainer": "#1D192B",
        "Tertiary": "#7D5260", "OnTertiary": "#FFFFFF", "TertiaryContainer": "#FFD8E4", "OnTertiaryContainer": "#31111D",
        "Error": "#B3261E", "OnError": "#FFFFFF", "ErrorContainer": "#F9DEDC", "OnErrorContainer": "#410E0B",
        "Success": "#386A20", "OnSuccess": "#FFFFFF", "SuccessContainer": "#B8F397", "OnSuccessContainer": "#042100",
        "Warning": "#7D5700", "OnWarning": "#FFFFFF", "WarningContainer": "#FFDEA6", "OnWarningContainer": "#271900",
        "Surface": "#FEF7FF", "OnSurface": "#1D1B20", "SurfaceVariant": "#E7E0EC", "OnSurfaceVariant": "#49454F",
        "SurfaceDim": "#DED8E1", "SurfaceBright": "#FEF7FF",
        "SurfaceContainerLowest": "#FFFFFF", "SurfaceContainerLow": "#F7F2FA", "SurfaceContainer": "#F3EDF7",
        "SurfaceContainerHigh": "#ECE6F0", "SurfaceContainerHighest": "#E6E0E9",
        "Outline": "#79747E", "OutlineVariant": "#CAC4D0",
        "InverseSurface": "#322F35", "InverseOnSurface": "#F5EFF7", "InversePrimary": "#D0BCFF",
        "Scrim": "#000000", "Shadow": "#000000",
    },
    "Dark": {
        "Primary": "#D0BCFF", "OnPrimary": "#381E72", "PrimaryContainer": "#4F378B", "OnPrimaryContainer": "#EADDFF",
        "Secondary": "#CCC2DC", "OnSecondary": "#332D41", "SecondaryContainer": "#4A4458", "OnSecondaryContainer": "#E8DEF8",
        "Tertiary": "#EFB8C8", "OnTertiary": "#492532", "TertiaryContainer": "#633B48", "OnTertiaryContainer": "#FFD8E4",
        "Error": "#F2B8B5", "OnError": "#601410", "ErrorContainer": "#8C1D18", "OnErrorContainer": "#F9DEDC",
        "Success": "#9CD67D", "OnSuccess": "#0C3900", "SuccessContainer": "#205107", "OnSuccessContainer": "#B8F397",
        "Warning": "#F5BD48", "OnWarning": "#422C00", "WarningContainer": "#5E4200", "OnWarningContainer": "#FFDEA6",
        "Surface": "#141218", "OnSurface": "#E6E0E9", "SurfaceVariant": "#49454F", "OnSurfaceVariant": "#CAC4D0",
        "SurfaceDim": "#141218", "SurfaceBright": "#3B383E",
        "SurfaceContainerLowest": "#0F0D13", "SurfaceContainerLow": "#1D1B20", "SurfaceContainer": "#211F26",
        "SurfaceContainerHigh": "#2B2930", "SurfaceContainerHighest": "#36343B",
        "Outline": "#938F99", "OutlineVariant": "#49454F",
        "InverseSurface": "#E6E0E9", "InverseOnSurface": "#322F35", "InversePrimary": "#6750A4",
        "Scrim": "#000000", "Shadow": "#000000",
    },
}

# State layers: (name, role, opacity). Hover 8 %, pressed and focus 12 %, drag 16 %; disabled content 38 % and
# disabled containers 12 % of on-surface.
STATES = [
    ("OnSurfaceHover", "OnSurface", 0.08), ("OnSurfacePressed", "OnSurface", 0.12),
    ("OnSurfaceVariantHover", "OnSurfaceVariant", 0.08), ("OnSurfaceVariantPressed", "OnSurfaceVariant", 0.12),
    ("PrimaryHover", "Primary", 0.08), ("PrimaryPressed", "Primary", 0.12), ("PrimaryDrag", "Primary", 0.16),
    ("OnPrimaryHover", "OnPrimary", 0.08), ("OnPrimaryPressed", "OnPrimary", 0.12),
    ("OnPrimaryContainerHover", "OnPrimaryContainer", 0.08), ("OnPrimaryContainerPressed", "OnPrimaryContainer", 0.12),
    ("OnSecondaryContainerHover", "OnSecondaryContainer", 0.08), ("OnSecondaryContainerPressed", "OnSecondaryContainer", 0.12),
    ("ErrorHover", "Error", 0.08), ("ErrorPressed", "Error", 0.12),
    ("DisabledContainer", "OnSurface", 0.12), ("DisabledContent", "OnSurface", 0.38), ("DisabledOutline", "OnSurface", 0.12),
    ("Selection", "Primary", 0.40), ("ScrimLayer", "Scrim", 0.32),
]

def modern_role(name):
    """
    The Material role of a palette name of the modern controls (docs/MODERN.md, "Colors"), or None: those names keep
    their light/dark defaults, chosen by the "ModernTheme.IsDark" resource.
    """
    last = name.split(".")[-1]
    group = name.split(".")[0]
    explicit = {
        "Modern.Window": "Surface", "Modern.WindowText": "OnSurface", "Modern.FocusRing": "Primary",
        "ChartView.TooltipBack": "InverseSurface", "ChartView.TooltipText": "InverseOnSurface",
        "ChartView.TooltipTitle": "InverseOnSurface", "ChartView.Teal": "Tertiary",
        "Avatar.Label": "OnSurface", "Avatar.Ring": "Surface", "Avatar.Background": "SecondaryContainer",
        "Avatar.Foreground": "OnSecondaryContainer", "Avatar.Focus": "Primary",
        "ChipLabel.FilledText": "OnPrimary", "ChipLabel.CloseHoverText": "OnSurface",
        "ChipLabel.NeutralFilled": "OnSurfaceVariant",
        "CommandPalette.Background": "SurfaceContainerHigh", "CommandPalette.Selected": "SecondaryContainer",
        "CommandPalette.Icon": "OnSurfaceVariant",
        "SegmentedButton.Selected": "SecondaryContainer", "SegmentedButton.Text": "OnSurface",
        "SegmentedButton.Border": "Outline", "SegmentedButton.Track": "Surface",
        "SegmentedButton.PrimaryText": "OnPrimary", "Stepper.MarkerText": "OnPrimary",
        "Workflow.ButtonBackground": "SurfaceContainerLow", "Workflow.ButtonBorder": "Outline",
        "Workflow.ButtonHover": "SurfaceContainerHigh", "Workflow.ButtonPressed": "SurfaceContainerHighest",
        "Workflow.ButtonText": "Primary", "Workflow.ScrollThumb": "Outline", "Planning.ScrollBar": "Outline",
        "EmptyState.ButtonBack": "SurfaceContainerLow", "EmptyState.ButtonBorder": "Outline",
        "EmptyState.ButtonText": "Primary", "EmptyState.Border": "OutlineVariant", "EmptyState.Art": "SurfaceContainerHighest",
        "QueryBuilder.InputBackground": "SurfaceContainerHighest", "QueryBuilder.InputBorder": "OnSurfaceVariant",
        "DiffViewer.FocusHalo": "PrimaryContainer", "DiffViewer.Count": "Warning", "DiffViewer.CountBackground": "WarningContainer",
        "DiffViewer.New": "Success", "DiffViewer.NewBackground": "SuccessContainer",
        "DiffViewer.Old": "Error", "DiffViewer.OldBackground": "ErrorContainer",
        "KanbanBoard.Avatar": "PrimaryContainer", "KanbanBoard.Drop": "SecondaryContainer", "KanbanBoard.Hover": "SurfaceContainerHigh",
        "OrgChart.Drop": "SecondaryContainer", "DropZone.Hover": "SecondaryContainer", "DropZone.Soft": "SurfaceContainerLow",
        "DropZone.Border": "Outline", "DropZone.Row": "SurfaceContainerLow", "DiffViewer.Hover": "SurfaceContainerHigh",
        "ActionCard.Action": "SecondaryContainer", "ApprovalTrail.CommentBackground": "SurfaceContainerHigh",
        "MapView.Background": "SurfaceContainer", "MapView.GridText": "OnSurfaceVariant",
        "GanttView.Weekend": "SurfaceContainerLow", "GanttView.Marker": "Error",
        "SchedulerView.Soft": "SurfaceContainerLow", "QueryBuilder.Soft": "SurfaceContainerLow",
        "KpiPanel.IconBack": "SecondaryContainer", "Stepper.Track": "SurfaceContainerHighest",
        "Avatar.Online": "Success", "Avatar.Away": "Warning", "Avatar.Busy": "Error", "Avatar.Offline": "Outline",
        "Sparkline.Muted": "OutlineVariant", "Sparkline.Threshold": "Warning", "HeatmapCalendar.Empty": "SurfaceContainerHighest",
        "HeatmapCalendar.Selection": "OnSurface",
        "OrgChart.Avatar.Danger.Text": "OnErrorContainer", "OrgChart.Avatar.Success.Text": "OnSuccessContainer",
        "OrgChart.Avatar.Warning.Text": "OnWarningContainer", "OrgChart.Avatar.Neutral.Text": "OnSurfaceVariant",
        "OrgChart.Avatar.Primary": "PrimaryContainer", "OrgChart.Avatar.Danger": "ErrorContainer",
        "OrgChart.Avatar.Success": "SuccessContainer", "OrgChart.Avatar.Warning": "WarningContainer",
        "OrgChart.Avatar.Neutral": "SurfaceContainerHighest",
        "MediaPlayerView.Buffered": "OutlineVariant", "MediaPlayerView.PrimaryText": "OnPrimary",
        "MediaPlayerView.Focus": "Primary",
        # Navigation (NavigationShell, SplitView, TabBar, NavigationBar): Material 3's navigation drawer, rail and bar.
        "NavigationItem.Text": "OnSurfaceVariant", "NavigationItem.Muted": "OnSurfaceVariant",
        "NavigationItem.SelectedText": "OnSecondaryContainer", "NavigationItem.Selected": "SecondaryContainer",
        "NavigationItem.Hover": "SurfaceContainerHighest", "NavigationItem.Indicator": "Primary",
        "NavigationItem.Disabled": "Outline", "NavigationItem.Badge": "Error", "NavigationItem.BadgeText": "OnError",
        "NavigationShell.Pane": "SurfaceContainerLow", "NavigationShell.Bar": "SurfaceContainer",
        "NavigationShell.Icon": "OnSurfaceVariant", "SplitView.Pane": "SurfaceContainerLow", "SplitView.Scrim": None,
        "TabBar.Background": "Surface", "NavigationBar.Background": "Surface",
        # Feedback (ContentDialog, Flyout, InfoBar, ProgressRing, Snackbar): Material 3's dialog, menu, progress
        # indicator and snackbar.
        "ContentDialog.Background": "SurfaceContainerHigh", "ContentDialog.Text": "OnSurfaceVariant",
        "ContentDialog.Footer": None, "ContentDialog.Scrim": None, "Flyout.Background": "SurfaceContainer",
        "InfoBar.Informational": "Primary", "InfoBar.InformationalSoft": "PrimaryContainer",
        "ProgressRing.Indicator": "Primary", "ProgressRing.Track": "SecondaryContainer", "ProgressRing.Spokes": None,
        "Snackbar.Background": "InverseSurface", "Snackbar.Text": "InverseOnSurface", "Snackbar.Action": "InversePrimary",
        # Inputs (ToggleSwitch, NumericUpDown, RatingControl, PersonPicture, ColorPicker): Material 3's switch, text
        # field icons, avatar and badge.
        "ToggleSwitch.On": "Primary", "ToggleSwitch.Track": "SurfaceContainerHighest", "ToggleSwitch.Border": "Outline",
        "ToggleSwitch.OffKnob": "Outline", "ToggleSwitch.OnKnob": "OnPrimary", "ToggleSwitch.Text": "OnSurface",
        "NumericUpDown.ButtonHover": "SurfaceContainerHigh", "NumericUpDown.ButtonPressed": "SurfaceContainerHighest",
        "NumericUpDown.Glyph": "OnSurfaceVariant", "NumericUpDown.GlyphDisabled": "OutlineVariant",
        "NumericUpDown.Header": "OnSurfaceVariant", "NumericUpDown.Separator": "OutlineVariant",
        "NumericUpDown.Stepper": "SurfaceContainerHighest",
        "PersonPicture.Background": "PrimaryContainer", "PersonPicture.Foreground": "OnPrimaryContainer",
        "PersonPicture.Badge": "Error", "PersonPicture.BadgeRing": "Surface", "PersonPicture.BadgeText": "OnError",
        "RatingControl.Rated": "Primary", "RatingControl.Unrated": "Outline", "RatingControl.Placeholder": "OnSurfaceVariant",
        "RatingControl.Caption": "OnSurfaceVariant", "RatingControl.Focus": "OnSurface",
        "ColorPicker.Border": "OutlineVariant", "ColorPicker.Focus": "OnSurface", "ColorPicker.Text": "OnSurface",
        # Chat (ChatBox, and MarkdownView and HtmlView, which share the Markdown names).
        "ChatBox.Background": "Surface", "ChatBox.Line": "OutlineVariant", "ChatBox.MutedText": "OnSurfaceVariant",
        "ChatBox.Accent": "Primary", "ChatBox.Accent.Text": "OnPrimary", "ChatBox.Hover": "SurfaceContainerHigh",
        "ChatBox.Input": "Surface", "ChatBox.Input.Border": "Outline", "ChatBox.Avatar": "SecondaryContainer",
        "ChatBox.OwnBubble": "PrimaryContainer", "ChatBox.OwnBubble.Text": "OnPrimaryContainer",
        "Markdown.MutedText": "OnSurfaceVariant", "Markdown.Accent": "Primary", "Markdown.Link": "Primary",
        "Markdown.Table.Header": "SurfaceContainerLow", "Markdown.Selection": "PrimaryContainer",
    }
    if name in explicit:
        return explicit[name]
    if "Pill" in last or last == "Shadow":
        return None
    soft = last.endswith("Soft") or last.startswith("Soft") or ".Tag." in name
    filled = last.endswith("Filled")
    tone = last.replace("Soft", "").replace("Filled", "")
    if ".Tag." in name:
        tone = last
    if ".Bar." in name:
        tone = last
    tones = {"Primary": "Primary", "Success": "Success", "Warning": "Warning", "Danger": "Error", "Error": "Error",
             "Invalid": "Error", "Neutral": "Outline"}
    if tone in tones:
        role = tones[tone]
        if soft:
            return {"Primary": "PrimaryContainer", "Success": "SuccessContainer", "Warning": "WarningContainer",
                    "Error": "ErrorContainer", "Outline": "SurfaceContainerHighest"}[role]
        if filled:
            return role
        return role
    if last in ("Text", "Title", "Value"):
        return "OnSurface"
    if last in ("Muted", "Detail", "SubLabel", "Time", "Mark", "Label", "Foreground"):
        return "OnSurfaceVariant"
    if last in ("Border", "Separator", "Connector", "Grid"):
        return "OutlineVariant"
    if last in ("Track", "ProgressTrack", "Empty"):
        return "SurfaceContainerHighest"
    if last in ("Background", "Card", "Surface", "ActionBack"):
        if group in ("GanttView", "SchedulerView", "DiffViewer", "QueryBuilder", "MapView", "OrgChart"):
            return "Surface"
        return "SurfaceContainerLow"
    return None


def modern_names():
    names = {}
    src = os.path.join(ROOT, "src", "Microsoft.DotNet.Wpf", "src", "WpfNt.Modern")
    pattern = re.compile(r'"([A-Z][A-Za-z]+\.[A-Za-z.]+)",\s*"#[0-9A-Fa-f]+",\s*"#[0-9A-Fa-f]+"')
    for folder, _, files in os.walk(src):
        for f in files:
            if f.endswith(".cs"):
                with open(os.path.join(folder, f), encoding="utf-8") as fh:
                    for m in pattern.finditer(fh.read()):
                        names[m.group(1)] = True
    return sorted(names)


HEADER = "<!-- Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->\n"
ROOT_OPEN = ('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"\n'
             '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"\n'
             '                    xmlns:sys="clr-namespace:System;assembly=System.Runtime">\n')
# The theme dictionaries also map the theme assembly's own helpers (Controls/*.cs, e.g. MaterialShape.Full).
MATERIAL_NS = "clr-namespace:WpfNt.Themes.Android"
# ... and WPF NT's text input helpers (WpfNt.Windows.Controls.TextInput: placeholders).
NT_NS = "clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework"
THEME_ROOT_OPEN = (ROOT_OPEN[:-2] + '\n                    xmlns:material="%s"' % MATERIAL_NS
                   + '\n                    xmlns:nt="%s">\n' % NT_NS)


def argb(hex_rgb, opacity=1.0):
    a = round(255 * opacity)
    return "#%02X%s" % (a, hex_rgb[1:])


def colors_xaml(variant):
    p = PALETTES[variant]
    out = [HEADER, "<!-- GENERATED by eng/WPF-NT/generate-android-theme.py: the %s color roles. -->\n" % variant.lower(), ROOT_OPEN]
    out.append("  <!-- Color roles (Material 3): Material.<Role> Color, Material.<Role>Brush. -->\n")
    for role, value in p.items():
        out.append('  <Color x:Key="Material.%s">%s</Color>\n' % (role, value))
    for role in p:
        out.append('  <SolidColorBrush x:Key="Material.%sBrush" Color="{StaticResource Material.%s}" />\n' % (role, role))
    out.append("  <!-- State layers and disabled colors. -->\n")
    for name, role, opacity in STATES:
        out.append('  <Color x:Key="Material.%s">%s</Color>\n' % (name, argb(p[role], opacity)))
        out.append('  <SolidColorBrush x:Key="Material.%sBrush" Color="{StaticResource Material.%s}" />\n' % (name, name))
    out.append('  <sys:Boolean x:Key="Material.IsDark">%s</sys:Boolean>\n' % ("True" if variant == "Dark" else "False"))
    out.append("  <!-- The modern controls (WpfNt.Modern): dark palette defaults, and the palette names with a Material role. -->\n")
    out.append('  <sys:Boolean x:Key="ModernTheme.IsDark">%s</sys:Boolean>\n' % ("True" if variant == "Dark" else "False"))
    for name in modern_names():
        role = modern_role(name)
        if role is not None:
            out.append('  <Color x:Key="%s">%s</Color>\n' % (name, p[role]))
    out.append("  <!-- System colors, for the parts the theme does not style. -->\n")
    system = [("WindowBrushKey", "Surface"), ("WindowTextBrushKey", "OnSurface"), ("ControlBrushKey", "SurfaceContainer"),
              ("ControlTextBrushKey", "OnSurface"), ("GrayTextBrushKey", "Outline"), ("HighlightBrushKey", "Primary"),
              ("HighlightTextBrushKey", "OnPrimary"), ("InactiveSelectionHighlightBrushKey", "SecondaryContainer"),
              ("InactiveSelectionHighlightTextBrushKey", "OnSecondaryContainer"), ("MenuBrushKey", "SurfaceContainer"),
              ("MenuTextBrushKey", "OnSurface"), ("InfoBrushKey", "InverseSurface"), ("InfoTextBrushKey", "InverseOnSurface"),
              ("HotTrackBrushKey", "Primary"), ("ControlLightBrushKey", "SurfaceContainerHigh"),
              ("ControlDarkBrushKey", "OutlineVariant"), ("ActiveBorderBrushKey", "OutlineVariant")]
    for key, role in system:
        out.append('  <SolidColorBrush x:Key="{x:Static SystemColors.%s}" Color="{StaticResource Material.%s}" />\n' % (key, role))
    out.append("</ResourceDictionary>\n")
    return "".join(out)


# Styles that others build on (BasedOn and StaticResource need them first); the rest follow alphabetically.
STYLE_ORDER = ["FocusVisual", "ScrollBar", "ScrollViewer", "Button", "CheckBox", "TextBox", "ComboBox", "ListBox", "Menu"]


def inner(path):
    with open(path, encoding="utf-8-sig") as fh:
        text = fh.read()
    m = re.search(r"<ResourceDictionary\b([^>]*)>(.*)</ResourceDictionary>", text, re.S)
    if not m:
        raise SystemExit("%s: no ResourceDictionary" % path)
    for prefix, ns in re.findall(r'xmlns:?(\w*)="([^"]*)"', m.group(1)):
        allowed = {"": "http://schemas.microsoft.com/winfx/2006/xaml/presentation",
                   "x": "http://schemas.microsoft.com/winfx/2006/xaml",
                   "sys": "clr-namespace:System;assembly=System.Runtime",
                   "material": MATERIAL_NS,
                   "nt": NT_NS}
        if allowed.get(prefix) != ns:
            raise SystemExit("%s: namespace %s=%s is not one of the theme's" % (path, prefix, ns))
    body = m.group(2)
    return "\n  <!-- ===== %s ===== -->" % os.path.relpath(path, THEME).replace(os.sep, "/") + body.rstrip() + "\n"


def theme_xaml(variant, colors):
    styles_dir = os.path.join(THEME, "Styles")
    names = sorted(f[:-5] for f in os.listdir(styles_dir) if f.endswith(".xaml"))
    ordered = [n for n in STYLE_ORDER if n in names] + [n for n in names if n not in STYLE_ORDER]
    out = [HEADER,
           "<!--\n  The Android (Material 3) theme of WPF NT, %s. GENERATED by eng/WPF-NT/generate-android-theme.py from\n"
           "  Resources/%s.xaml, Resources/Common.xaml and Styles/*.xaml: edit those and run the script.\n-->\n" % (variant.lower(), variant),
           THEME_ROOT_OPEN]
    m = re.search(r"<ResourceDictionary\b[^>]*>(.*)</ResourceDictionary>", colors, re.S)
    out.append("\n  <!-- ===== Resources/%s.xaml ===== -->" % variant + m.group(1).rstrip() + "\n")
    out.append(inner(os.path.join(THEME, "Resources", "Common.xaml")))
    for n in ordered:
        out.append(inner(os.path.join(styles_dir, n + ".xaml")))
    out.append("</ResourceDictionary>\n")
    return "".join(out)


def main():
    check = "--check" in sys.argv
    stale = []
    files = {}
    for variant in ("Light", "Dark"):
        colors = colors_xaml(variant)
        files[os.path.join(THEME, "Resources", variant + ".xaml")] = colors
        files[os.path.join(THEME, "Themes", "Android.%s.xaml" % variant)] = theme_xaml(variant, colors)
    for path, text in files.items():
        old = None
        if os.path.exists(path):
            with open(path, encoding="utf-8") as fh:
                old = fh.read()
        if old != text:
            stale.append(path)
            if not check:
                with open(path, "w", encoding="utf-8", newline="\n") as fh:
                    fh.write(text)
    for path in stale:
        print(("out of date: " if check else "wrote ") + os.path.relpath(path, ROOT))
    return 1 if check and stale else 0


if __name__ == "__main__":
    sys.exit(main())
