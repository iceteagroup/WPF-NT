// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  The brushes of a <see cref="TreeDataGrid"/>: made from the text color, the background and the accent of the theme in use, with a
///  resource key each ("TreeDataGrid.Header"...) so that a theme or an application can set them.
/// </summary>
internal sealed class TreeDataGridPalette
{
    internal static readonly string[] Keys = ["Back", "Text", "DimText", "Line", "Border", "Header", "HeaderText", "HeaderHot", "Alternating", "Selected", "SelectedInactive", "SelectedText", "Accent"];

    internal static readonly TreeDataGridPalette Default = new(static _ => null, Colors.White, Colors.Black, Color.FromRgb(0x00, 0x78, 0xD4), highContrast: false);

    internal readonly Brush Back, Text, Dim, Line, Border, Header, HeaderText, HeaderHot, Alternating, Selected, SelectedInactive, SelectedText, Accent, Error;
    internal readonly Color BackColor, TextColor;

    internal TreeDataGridPalette(Func<string, Brush?> own, Color back, Color text, Color accent, bool highContrast)
    {
        bool dark = IsLight(text);
        back = Solid(own("Back")) ?? back;
        text = Solid(own("Text")) ?? text;
        accent = Solid(own("Accent")) ?? accent;
        (BackColor, TextColor) = (back, text);
        Back = Get("Back", back);
        Text = Get("Text", text);
        Accent = Get("Accent", accent);
        Dim = Get("DimText", highContrast ? text : Mix(text, back, 0.7));
        Line = Get("Line", Mix(text, back, highContrast ? 0.5 : dark ? 0.14 : 0.1));
        Border = Get("Border", highContrast ? text : Mix(text, back, dark ? 0.25 : 0.2));
        Header = Get("Header", highContrast ? back : Mix(text, back, dark ? 0.07 : 0.04));
        HeaderText = Get("HeaderText", highContrast ? text : Mix(text, back, 0.85));
        HeaderHot = Get("HeaderHot", Mix(text, back, dark ? 0.14 : 0.1));
        Alternating = Get("Alternating", Mix(text, back, dark ? 0.045 : 0.03));
        Selected = Get("Selected", highContrast ? accent : Mix(accent, back, dark ? 0.4 : 0.2));
        SelectedInactive = Get("SelectedInactive", Mix(text, back, dark ? 0.18 : 0.12));
        SelectedText = Get("SelectedText", highContrast ? SystemColors.HighlightTextColor : text);
        Error = Freeze(highContrast ? text : Mix(dark ? Color.FromRgb(0xFF, 0x70, 0x70) : Color.FromRgb(0xC4, 0x1E, 0x1E), text, 0.9));

        Brush Get(string name, Color fallback) => own(name) ?? Freeze(fallback);
    }

    internal static Brush Freeze(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    internal static Pen Pen(Brush brush, double width, bool round = false)
    {
        Pen pen = round ? new(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round } : new(brush, width);
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        return pen;
    }

    internal static Color? Solid(object? value) => value switch
    {
        Color color => color,
        SolidColorBrush brush => Color.FromArgb((byte)Math.Round(brush.Color.A * brush.Opacity), brush.Color.R, brush.Color.G, brush.Color.B),
        _ => null,
    };

    internal static bool IsLight(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.5;

    internal static Color Mix(Color a, Color b, double part)
        => Color.FromRgb((byte)Math.Round(a.R * part + b.R * (1 - part)), (byte)Math.Round(a.G * part + b.G * (1 - part)), (byte)Math.Round(a.B * part + b.B * (1 - part)));

    /// <summary>A brush with some of another one in it; the first one when they aren't plain colors.</summary>
    internal static Brush Mix(Brush a, Brush b, double part) => Solid(a) is { } first && Solid(b) is { } second ? Freeze(Mix(first, second, part)) : a;

    /// <summary>A color with transparency as it looks on another one.</summary>
    internal static Color Over(Color color, Color back) => color.A == 255 ? color : Mix(Color.FromRgb(color.R, color.G, color.B), back, color.A / 255.0);
}
