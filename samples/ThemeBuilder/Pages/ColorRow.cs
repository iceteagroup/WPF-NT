// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using ThemeBuilder.Controls;
using ThemeBuilder.Generator;

namespace ThemeBuilder.Pages;

/// <summary>
/// A palette color or a token in an editor: its name, its light and dark values (text and a swatch with a picker), the
/// base theme's value, and a button that removes the override.
/// </summary>
public sealed class ColorRow
{
    public static readonly double?[] Widths = { 160, 38, null, 38, null, 110, 66 };

    private readonly TextBlock _name;
    private readonly ColorButton _lightSwatch;
    private readonly CommitBox _light;
    private readonly ColorButton _darkSwatch;
    private readonly CommitBox _dark;
    private readonly TextBlock _base;
    private readonly Button _reset;

    /// <param name="name">The palette color or token.</param>
    /// <param name="commit">Sets a variant (false: light, true: dark) to a value.</param>
    /// <param name="reset">Removes the override.</param>
    /// <param name="focused">Raised when one of the row's boxes gets the focus.</param>
    public ColorRow(string name, Action<bool, string> commit, Action reset, Action focused)
    {
        Name = name;
        _name = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
        _lightSwatch = new ColorButton();
        _darkSwatch = new ColorButton();
        _light = new CommitBox { FontFamily = Ui.Mono };
        _dark = new CommitBox { FontFamily = Ui.Mono };
        _base = Ui.Dim();
        _reset = Ui.SmallButton("Reset", "Remove the override: the base theme's value");
        _lightSwatch.ColorPicked += (s, color) => commit(false, color);
        _darkSwatch.ColorPicked += (s, color) => commit(true, color);
        _light.Committed += (s, text) => commit(false, text.Trim());
        _dark.Committed += (s, text) => commit(true, text.Trim());
        _light.GotKeyboardFocus += (s, e) => focused?.Invoke();
        _dark.GotKeyboardFocus += (s, e) => focused?.Invoke();
        _reset.Click += (s, e) => reset();
        Element = Ui.Cells(Widths, _name, _lightSwatch, _light, _darkSwatch, _dark, _base, _reset);
        AutomationName(_light, name + " light");
        AutomationName(_dark, name + " dark");
    }

    public string Name { get; }

    public Grid Element { get; }

    public CommitBox LightBox => _light;

    public CommitBox DarkBox => _dark;

    /// <summary>Whether the row's value is this definition's own (shown bold).</summary>
    public bool IsOverridden { get; private set; }

    /// <summary>
    /// Shows the values: the definition's (or the base theme's), the colors they resolve to, the base value, and
    /// whether the definition sets it (without a base value: a color of its own, which "Remove" removes).
    /// </summary>
    public void Show(ColorValue value, string lightColor, string darkColor, ColorValue baseValue, bool overridden)
    {
        IsOverridden = overridden;
        _name.FontWeight = overridden ? FontWeights.Bold : FontWeights.Normal;
        _light.Show(value?.Light);
        _dark.Show(value?.Dark);
        _lightSwatch.Color = lightColor;
        _darkSwatch.Color = darkColor;
        _base.Text = baseValue?.ToString() ?? "(own)";
        _base.ToolTip = baseValue is null ? "Not in the base theme" : "Base: " + baseValue;
        _reset.Content = baseValue is null ? "Remove" : "Reset";
        _reset.IsEnabled = overridden;
    }

    /// <summary>Whether the row matches a filter (in its name or values).</summary>
    public bool Matches(string filter) => string.IsNullOrEmpty(filter)
        || Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || _light.Text.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || _dark.Text.Contains(filter, StringComparison.OrdinalIgnoreCase);

    internal static void AutomationName(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);

    public static Grid Header(string first) => Ui.Cells(
        Widths,
        new TextBlock { Text = first, FontWeight = FontWeights.SemiBold },
        null,
        new TextBlock { Text = "Light", FontWeight = FontWeights.SemiBold },
        null,
        new TextBlock { Text = "Dark", FontWeight = FontWeights.SemiBold },
        new TextBlock { Text = "Base", FontWeight = FontWeights.SemiBold },
        null);
}
