// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Media;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with a color picker and read from it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. A color is typed into the hex box and committed with Enter, as the user does
// (ColorChanged); the spectrum and the hue slider take real clicks.
public partial class ColorPicker : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_colorArgument = PlatformAutomation.Parameter("color", typeof(string), "The color: #RRGGBB, #AARRGGBB (#RGB, #ARGB) or a named color (Red, CornflowerBlue).");

    private static readonly AutomationActionTable s_colorPickerActions = new(
        AutomationActionTable.Action<ColorPicker>("set_color", "Types the color into the hex box and presses Enter, as the user does (ColorChanged).", [s_colorArgument],
            (p, a) => p.TypeColor(ParseColor(PlatformAutomation.RequiredText(a, "color")))),
        AutomationActionTable.Action<ColorPicker>("select", "Selects a color (as set_color).", [s_colorArgument],
            (p, a) => p.TypeColor(ParseColor(PlatformAutomation.RequiredText(a, "color")))),
        AutomationActionTable.Action<ColorPicker>("pick", "A real click on the spectrum at a saturation and brightness (0 to 1) of the current hue.",
            [PlatformAutomation.Parameter("saturation", typeof(double), "From 0 (white) to 1."), PlatformAutomation.Parameter("brightness", typeof(double), "From 0 (black) to 1.")], (p, a) =>
        {
            p.CheckShown(p._spectrum, "the spectrum");
            double s = Math.Clamp(ModernInputsAutomation.Number(a, "saturation", double.NaN), 0, 1);
            double v = Math.Clamp(ModernInputsAutomation.Number(a, "brightness", double.NaN), 0, 1);
            double w = p._spectrum.ActualWidth, h = p._spectrum.ActualHeight;
            // Inside the rounded corners (the drawn area is what is hit).
            var at = new Point(Math.Clamp(s * w, 3, w - 3), Math.Clamp((1 - v) * h, 3, h - 3));
            PlatformAutomation.ClickAt(p._spectrum, new Rect(at.X - 0.25, at.Y - 0.25, 0.5, 0.5), what: "the spectrum");
            return p.State();
        }),
        AutomationActionTable.Action<ColorPicker>("set_hue", "A real click on the hue slider at a hue (0 to 360 degrees).",
            [PlatformAutomation.Parameter("hue", typeof(double), "The hue, in degrees.")], (p, a) =>
        {
            p.CheckShown(p._hue, "the hue slider");
            double fraction = Math.Clamp(ModernInputsAutomation.Number(a, "hue", double.NaN) / 360, 0, 1);
            double x = 9 + (fraction * Math.Max(0, p._hue.ActualWidth - 18));
            PlatformAutomation.ClickAt(p._hue, new Rect(x - 0.25, (p._hue.ActualHeight / 2) - 0.25, 0.5, 0.5), what: "the hue slider");
            return p.State();
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_colorPickerActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_colorPickerActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ColorPage(Color, IsAlphaEnabled, options, new Dictionary<string, object?>
        {
            ["kind"] = "color",
            ["hue"] = Math.Round(Hue, 2),
            ["saturation"] = Math.Round(Saturation, 4),
            ["brightness"] = Math.Round(Value, 4),
            ["alpha_enabled"] = IsAlphaEnabled,
            ["representation"] = ColorRepresentation.ToString(),
        });

    /// <summary>A page of one color: Hex, R, G, B, A.</summary>
    internal static AutomationDataPage ColorPage(Color color, bool alpha, AutomationDataOptions options, IReadOnlyDictionary<string, object?> details)
        => ModernInputsAutomation.One(options, ["Hex", "R", "G", "B", "A"], [ToHex(color, alpha), (int)color.R, (int)color.G, (int)color.B, (int)color.A], details: details);

    /// <summary>A color of an argument: hex (with or without #) or a named color.</summary>
    internal static Color ParseColor(string text)
    {
        if (ParseHex(text) is { } hex)
        {
            return hex;
        }

        try
        {
            if (ColorConverter.ConvertFromString(text.Trim()) is Color named)
            {
                return named;
            }
        }
        catch (FormatException)
        {
            // Not a color: below.
        }

        throw new AutomationException($"'{text}' is not a color (#RRGGBB, #AARRGGBB or a named color)");
    }

    /// <summary>Types a color into the hex box (Enter commits it), or sets it when the box is hidden.</summary>
    internal Dictionary<string, object?> TypeColor(Color color)
    {
        if (!IsEnabled)
        {
            throw new AutomationException("the color picker is not enabled");
        }

        if (!IsAlphaEnabled && color.A != 255)
        {
            throw new AutomationException($"the color picker takes opaque colors only (IsAlphaEnabled is false): {ToHex(color, true)}");
        }

        if (_hex.IsVisible)
        {
            ModernInputsAutomation.TypeReplacing(_hex, ToHex(color, IsAlphaEnabled), enter: true);
        }
        else
        {
            // No hex box (IsHexInputVisible false): the color as the channel boxes would set it.
            SetCurrentValue(ColorProperty, color);
        }

        if (Color != color)
        {
            throw new AutomationException($"the color picker did not take {ToHex(color, IsAlphaEnabled)} (it shows {ToHex(Color, IsAlphaEnabled)})");
        }

        return State();
    }

    private void CheckShown(FrameworkElement part, string what)
    {
        if (!IsEnabled || !part.IsVisible)
        {
            throw new AutomationException($"{what} is not shown or not enabled");
        }
    }

    private Dictionary<string, object?> State()
        => ModernInputsAutomation.Result(("color", ToHex(Color, IsAlphaEnabled)), ("hue", Math.Round(Hue, 2).ToString(CultureInfo.InvariantCulture)));
}

// WPF NT: a color picker button: its flyout opens and closes with real clicks; set_color sets the color through the
// picker in the flyout (typed into its hex box).
public partial class ColorPickerButton : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_colorButtonActions = new(
        AutomationActionTable.Action<ColorPickerButton>("open", "A real click on the button: opens the flyout with the picker.", [], (b, _) =>
        {
            if (!b._flyout.IsOpen)
            {
                ModernInputsAutomation.ClickButton(b, "the color button");
            }

            return ModernInputsAutomation.Result(("open", b._flyout.IsOpen));
        }),
        AutomationActionTable.Action<ColorPickerButton>("close", "Closes the flyout (as Escape in it does).", [], (b, _) =>
        {
            b.CloseFlyout();
            return ModernInputsAutomation.Result(("open", b._flyout.IsOpen));
        }),
        AutomationActionTable.Action<ColorPickerButton>("set_color", "Opens the flyout, types the color into the picker's hex box with Enter, and closes the flyout (unless keep_open).",
            [PlatformAutomation.Parameter("color", typeof(string), "The color: #RRGGBB, #AARRGGBB or a named color."), PlatformAutomation.Parameter("keep_open", typeof(bool), "Leave the flyout open.", required: false)], (b, a) =>
        {
            Color color = ColorPicker.ParseColor(PlatformAutomation.RequiredText(a, "color"));
            bool wasOpen = b._flyout.IsOpen;
            if (!wasOpen)
            {
                ModernInputsAutomation.ClickButton(b, "the color button");
                b.Picker.UpdateLayout();
            }

            b.Picker.TypeColor(color);
            if (!wasOpen && !PlatformAutomation.Bool(a, "keep_open", false))
            {
                b.CloseFlyout();
            }

            return ModernInputsAutomation.Result(("color", ColorPicker.ToHex(b.Color, b.Color.A != 255)), ("open", b._flyout.IsOpen));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_colorButtonActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_colorButtonActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ColorPicker.ColorPage(Color, Color.A != 255, options, new Dictionary<string, object?> { ["kind"] = "color", ["open"] = _flyout.IsOpen });

    private void CloseFlyout()
    {
        if (_flyout.IsOpen)
        {
            _flyout.Hide();
        }
    }
}
