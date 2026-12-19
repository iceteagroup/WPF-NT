// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Documents;
using System.Windows.Media;
using SD = System.Drawing;
using WpfFontStyles = System.Windows.FontStyles;

namespace System.Windows.Forms.Integration;

/// <summary>
/// The default property translations of <see cref="ElementHost"/>: BackColor (unless
/// <see cref="ElementHost.BackColorTransparent"/>), ForeColor, Font, Enabled and RightToLeft go to
/// <see cref="ElementHost.HostContainer"/>, whose inherited WPF properties the content uses unless it sets its own.
/// </summary>
internal sealed class ElementHostPropertyMap : PropertyMap
{
    internal ElementHostPropertyMap(ElementHost host)
        : base(host)
    {
        AddDefault("BackColor", (h, _, v) => ApplyBackColor((ElementHost)h, v is SD.Color c ? c : SD.Color.Empty));
        AddDefault("ForeColor", (h, _, v) =>
        {
            if (v is SD.Color c)
            {
                TextElement.SetForeground(((ElementHost)h).HostContainer, new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)));
            }
        });
        AddDefault("Font", (h, _, v) => ApplyFont((ElementHost)h, v as SD.Font));
        AddDefault("Enabled", (h, _, v) => ((ElementHost)h).HostContainer.IsEnabled = v is bool enabled && enabled);
        AddDefault("RightToLeft", (h, _, v) => ((ElementHost)h).HostContainer.FlowDirection = v is RightToLeft.Yes ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight);
    }

    private static void ApplyBackColor(ElementHost host, SD.Color color)
    {
        host.HostContainer.Background = host.BackColorTransparent || color.IsEmpty || color.A == 0
            ? null
            : new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    }

    private static bool IsInstalled(string family)
    {
        try
        {
            foreach (FontFamily installed in Fonts.SystemFontFamilies)
            {
                if (string.Equals(installed.Source, family, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception)
        {
        }

        return false;
    }

    private static void ApplyFont(ElementHost host, SD.Font? font)
    {
        if (font is null)
        {
            return;
        }

        var container = host.HostContainer;
        // Only a family WPF knows: winforms-nt substitutes missing fonts (Segoe UI) with its own embedded ones.
        if (IsInstalled(font.FontFamily.Name))
        {
            TextElement.SetFontFamily(container, new FontFamily(font.FontFamily.Name));
        }
        else
        {
            container.ClearValue(TextElement.FontFamilyProperty);
        }

        TextElement.SetFontSize(container, font.SizeInPoints * 96.0 / 72.0);
        TextElement.SetFontWeight(container, font.Bold ? FontWeights.Bold : FontWeights.Normal);
        TextElement.SetFontStyle(container, font.Italic ? WpfFontStyles.Italic : WpfFontStyles.Normal);
    }
}
