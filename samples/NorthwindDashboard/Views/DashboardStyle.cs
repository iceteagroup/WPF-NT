// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Ported from the Wisej Northwind Dashboard (Views/DashboardStyle.cs).

using System.Globalization;
using System.Windows.Media;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;

namespace NorthwindDashboard.Views;

/// <summary>Formatting, color and icon conventions shared by the dashboard views.</summary>
public static class DashboardStyle
{
    /// <summary>
    /// The categorical chart palette, in fixed slot order, validated for color-vision deficiencies on white. Slot 1 is
    /// the brand indigo. Assign slots by entity (category or shipper identifier), never by rank.
    /// </summary>
    public static Color[] CategoryPalette { get; } = new[] { "#4f46e5", "#eb6834", "#1baf7a", "#eda100", "#e87ba4", "#008300", "#2a78d6", "#e34948" }
        .Select(c => (Color)ColorConverter.ConvertFromString(c)).ToArray();

    /// <summary>The accent color for the emphasized series.</summary>
    public static Color Accent => CategoryPalette[0];

    /// <summary>The de-emphasis gray for comparison series.</summary>
    public static Color Comparison { get; } = (Color)ColorConverter.ConvertFromString("#a3adbf");

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    /// <summary>Formats an amount as whole US dollars, such as "$12,345".</summary>
    public static string Money(decimal value) => value.ToString("C0", Culture);

    /// <summary>Formats an amount with cents, such as "$12.50".</summary>
    public static string MoneyCents(decimal value) => value.ToString("C2", Culture);

    /// <summary>Formats an amount compactly, such as "$440.6K" or "$1.27M".</summary>
    public static string CompactMoney(decimal value)
    {
        decimal magnitude = Math.Abs(value);
        if (magnitude >= 1_000_000)
        {
            return (value / 1_000_000).ToString("$#,0.00M", Culture);
        }

        if (magnitude >= 10_000)
        {
            return (value / 1_000).ToString("$#,0.0K", Culture);
        }

        return value.ToString("C0", Culture);
    }

    /// <summary>Formats a count, such as "1,234".</summary>
    public static string Count(int value) => value.ToString("N0", Culture);

    /// <summary>Formats a percentage value (0–100) with one decimal, such as "95.4%".</summary>
    public static string Percent(double value) => value.ToString("0.0", Culture) + "%";

    /// <summary>Formats a date as "May 6, 1998".</summary>
    public static string Date(DateTime value) => value.ToString("MMM d, yyyy", Culture);

    /// <summary>Formats a signed percentage change, such as "+12.4%", or "—" when unavailable.</summary>
    public static string Change(decimal? change) =>
        change is decimal value ? value.ToString("+0.0'%';-0.0'%';0'%'", Culture) : "—";

    /// <summary>The tone of a change: green up, red down, neutral otherwise.</summary>
    public static ChipTone ChangeTone(decimal? change) =>
        change is decimal value ? value > 0 ? ChipTone.Success : value < 0 ? ChipTone.Danger : ChipTone.Neutral : ChipTone.Neutral;

    /// <summary>The categorical color of a category.</summary>
    public static Color CategoryColor(Category category) => CategoryPalette[(category.Id - 1) % 8];

    /// <summary>The caption of an order status.</summary>
    public static string StatusText(OrderStatus status) => status switch
    {
        OrderStatus.Open => "Open",
        OrderStatus.Overdue => "Overdue",
        OrderStatus.Shipped => "Shipped",
        _ => "Shipped late"
    };

    /// <summary>The chip tone of an order status.</summary>
    public static ChipTone StatusTone(OrderStatus status) => status switch
    {
        OrderStatus.Open => ChipTone.Primary,
        OrderStatus.Overdue => ChipTone.Danger,
        OrderStatus.Shipped => ChipTone.Success,
        _ => ChipTone.Warning
    };

    /// <summary>The caption of a stock status.</summary>
    public static string StockText(StockStatus status) => status switch
    {
        StockStatus.InStock => "In stock",
        StockStatus.Incoming => "Incoming",
        StockStatus.Reorder => "Reorder",
        StockStatus.OutOfStock => "Out of stock",
        _ => "Discontinued"
    };

    /// <summary>The chip tone of a stock status.</summary>
    public static ChipTone StockTone(StockStatus status) => status switch
    {
        StockStatus.InStock => ChipTone.Success,
        StockStatus.Incoming => ChipTone.Primary,
        StockStatus.Reorder => ChipTone.Warning,
        StockStatus.OutOfStock => ChipTone.Danger,
        _ => ChipTone.Neutral
    };

    /// <summary>The icon name of a dashboard area (Assets/Icons).</summary>
    public static string AreaIcon(DashboardArea area) => area.ToString().ToLowerInvariant();

    /// <summary>
    /// An icon of Assets/Icons as an SVG <c>data:</c> URI, for the string icons of the modern controls (KpiPanel,
    /// ChipLabel, SegmentedButton, EmptyState, Avatar, CommandPalette, the grid action columns), which draw SVG as vector
    /// geometry. With a color, the icon's <c>currentColor</c> becomes that color; without one, the control tints it
    /// (with its tone or text color).
    /// </summary>
    public static string IconSvg(string name, string color = null) => SvgIcon.SvgUri(name, color);

    /// <summary>"week", "day" or "month": the bucket of a period.</summary>
    public static string BucketUnit(DashboardPeriod period) => period.BucketSize switch { BucketSize.Day => "day", BucketSize.Week => "week", _ => "month" };

    /// <summary>A compact text of a series ("12 points · 0–58,231"), for placeholders.</summary>
    public static string Series(IEnumerable<double> values)
    {
        double[] v = values?.ToArray() ?? Array.Empty<double>();
        return v.Length == 0 ? "no data" : v.Length + " points · " + v.Min().ToString("#,0", Culture) + "–" + v.Max().ToString("#,0", Culture);
    }
}
