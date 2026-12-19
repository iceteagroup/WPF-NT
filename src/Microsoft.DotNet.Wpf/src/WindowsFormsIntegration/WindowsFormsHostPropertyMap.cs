// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using SD = System.Drawing;
using WpfFontStyles = System.Windows.FontStyles;

namespace System.Windows.Forms.Integration;

/// <summary>
/// The default property translations of <see cref="WindowsFormsHost"/>: Background, Foreground, FontFamily,
/// FontSize, FontStyle, FontWeight, IsEnabled, Visibility, FlowDirection and Padding go to the adapter form, whose
/// ambient properties (BackColor, ForeColor, Font, RightToLeft) the hosted control inherits unless it sets its own.
/// </summary>
internal sealed class WindowsFormsHostPropertyMap : PropertyMap
{
    internal WindowsFormsHostPropertyMap(WindowsFormsHost host)
        : base(host)
    {
        AddDefault("Background", (h, _, v) => ApplyBackground((WindowsFormsHost)h, v as Brush));
        AddDefault("Foreground", (h, _, v) => ApplyForeground((WindowsFormsHost)h, v as Brush));
        AddDefault("FontFamily", (h, _, _) => ApplyFont((WindowsFormsHost)h));
        AddDefault("FontSize", (h, _, _) => ApplyFont((WindowsFormsHost)h));
        AddDefault("FontStyle", (h, _, _) => ApplyFont((WindowsFormsHost)h));
        AddDefault("FontWeight", (h, _, _) => ApplyFont((WindowsFormsHost)h));
        AddDefault("IsEnabled", (h, _, v) => ((WindowsFormsHost)h).Adapter.Enabled = v is bool enabled && enabled);
        AddDefault("Visibility", (h, _, v) => ApplyVisibility((WindowsFormsHost)h, v is Visibility visibility ? visibility : Windows.Visibility.Visible));
        AddDefault("FlowDirection", (h, _, v) => ((WindowsFormsHost)h).Adapter.RightToLeft = v is FlowDirection.RightToLeft ? RightToLeft.Yes : RightToLeft.No);
        AddDefault("Padding", (h, _, _) => ((WindowsFormsHost)h).InvalidateArrange());
    }

    /// <summary>The color of a WPF brush: a solid color, the first stop of a gradient, or <see langword="null"/>.</summary>
    internal static SD.Color? ToColor(Brush? brush)
    {
        Color? color = brush switch
        {
            SolidColorBrush solid => solid.Color,
            GradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[0].Color,
            _ => null,
        };
        if (color is not { } c)
        {
            return null;
        }

        double opacity = brush!.Opacity;
        return SD.Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B);
    }

    private static void ApplyBackground(WindowsFormsHost host, Brush? brush)
    {
        // A form cannot be transparent: no brush, or a transparent one, keeps the default (Control) color.
        if (ToColor(brush) is { A: > 0 } color)
        {
            host.Adapter.BackColor = SD.Color.FromArgb(255, color.R, color.G, color.B);
        }
        else
        {
            host.Adapter.ResetBackColor();
        }
    }

    private static void ApplyForeground(WindowsFormsHost host, Brush? brush)
    {
        if (ToColor(brush) is { } color)
        {
            host.Adapter.ForeColor = SD.Color.FromArgb(255, color.R, color.G, color.B);
        }
        else
        {
            host.Adapter.ResetForeColor();
        }
    }

    /// <summary>The WPF font of the host as a winforms-nt font (WPF sizes are 1/96 inch, winforms-nt sizes points).</summary>
    private static void ApplyFont(WindowsFormsHost host)
    {
        string family = host.FontFamily?.Source ?? "Segoe UI";
        int comma = family.IndexOf(',');
        if (comma >= 0)
        {
            family = family[..comma];
        }

        family = family.Trim();
        float size = (float)(host.FontSize * 72.0 / 96.0);
        SD.FontStyle style = SD.FontStyle.Regular;
        if (host.FontStyle == WpfFontStyles.Italic || host.FontStyle == WpfFontStyles.Oblique)
        {
            style |= SD.FontStyle.Italic;
        }

        if (host.FontWeight.ToOpenTypeWeight() >= 600)
        {
            style |= SD.FontStyle.Bold;
        }

        if (size <= 0 || float.IsNaN(size))
        {
            return;
        }

        SD.Font current = host.Adapter.Font;
        if (current.Name == family && Math.Abs(current.SizeInPoints - size) < 0.01f && current.Style == style)
        {
            return;
        }

        host.Adapter.Font = new SD.Font(family, size, style, SD.GraphicsUnit.Point);
    }

    private static void ApplyVisibility(WindowsFormsHost host, Visibility visibility)
    {
        if (!host.IsLoaded)
        {
            return;
        }

        if (visibility == Windows.Visibility.Visible)
        {
            host.ShowAdapter();
        }
        else
        {
            host.HideAdapter();
        }
    }
}
