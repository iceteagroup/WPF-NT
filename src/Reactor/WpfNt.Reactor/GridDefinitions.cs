// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Globalization;
using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>The row and column definitions of a <see cref="Grid"/>, written as a list of sizes.</summary>
internal static class GridDefinitions
{
    public static readonly PropertyKey RowsKey = new PropertyKey<Grid, string?>("Rows", null, (g, v) => SetRows(g, v), g => g.RowDefinitions.Clear());
    public static readonly PropertyKey ColumnsKey = new PropertyKey<Grid, string?>("Columns", null, (g, v) => SetColumns(g, v), g => g.ColumnDefinitions.Clear());

    private static readonly ConcurrentDictionary<DependencyProperty, PropertyKey> s_keys = new();

    public static PropertyKey KeyOf(DependencyProperty property) =>
        s_keys.GetOrAdd(property, p => WpfKeys.Attached<object>(p, p.OwnerType.Name + "." + p.Name));

    private static void SetRows(Grid grid, string? sizes)
    {
        grid.RowDefinitions.Clear();
        foreach (var size in Parse(sizes))
            grid.RowDefinitions.Add(new RowDefinition { Height = size });
    }

    private static void SetColumns(Grid grid, string? sizes)
    {
        grid.ColumnDefinitions.Clear();
        foreach (var size in Parse(sizes))
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = size });
    }

    /// <summary>"Auto, *, 2*, 40" as grid lengths.</summary>
    public static IEnumerable<GridLength> Parse(string? sizes)
    {
        if (string.IsNullOrWhiteSpace(sizes))
            yield break;
        foreach (var raw in sizes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                yield return GridLength.Auto;
            else if (raw.EndsWith('*'))
                yield return new GridLength(raw.Length == 1 ? 1 : double.Parse(raw[..^1], CultureInfo.InvariantCulture), GridUnitType.Star);
            else
                yield return new GridLength(double.Parse(raw, CultureInfo.InvariantCulture));
        }
    }
}
