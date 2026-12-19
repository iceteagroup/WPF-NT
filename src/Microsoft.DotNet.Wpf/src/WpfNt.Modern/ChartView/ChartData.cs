// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;

namespace System.Windows.Controls;

internal static class ChartData
{

    internal static void ValidateEnum<T>(T value) where T : struct, Enum
    {
        if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), Convert.ToInt32(value), typeof(T));
    }

    internal static object Read(object item, string path)
    {
        if (string.IsNullOrEmpty(path)) return item;
        foreach (string part in path.Split('.'))
        {
            if (item == null) return null;
            item = item is IDictionary map ? map[part] : System.Windows.Controls.Modern.DataMembers.Of(item)[part]?.GetValue(item);
        }
        return item;
    }

    internal static double? Number(object value)
    {
        if (value == null || value == DBNull.Value) return null;
        if (value is DateTime date) return new DateTimeOffset(date.ToUniversalTime()).ToUnixTimeMilliseconds();
        if (!double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double result) || !double.IsFinite(result))
            throw new ArgumentException("Chart samples must be finite numbers.");
        return result;
    }

    internal static ChartPoint[] Points(ChartSeries series, object sharedSource)
    {
        object source = series.DataSource ?? sharedSource;
        if (source == null) return series.Points.ToArray();
        if (source is IListSource listSource) source = listSource.GetList();
        if (source is not IEnumerable items || source is string) throw new ArgumentException("Chart DataSource must implement IEnumerable or IListSource.");
        var rows = items.Cast<object>().ToArray();
        if (series.AxisMembers.Length > 0 && rows.Length > 0)
            return series.AxisMembers.Select(member => new ChartPoint { Category = member, Value = Number(Read(rows[0], member)) ?? 0, Tag = rows[0] }).ToArray();
        return rows.Select((row, index) => new ChartPoint
        {
            Category = string.IsNullOrEmpty(series.CategoryMember) ? index.ToString(CultureInfo.CurrentCulture) : Convert.ToString(Read(row, series.CategoryMember), CultureInfo.CurrentCulture),
            Value = SampleValue(row, series),
            X = series.XMember.Length > 0 ? Number(Read(row, series.XMember)) : null,
            Y = series.YMember.Length > 0 ? Number(Read(row, series.YMember)) : null,
            Size = series.SizeMember.Length > 0 ? Math.Max(0, Number(Read(row, series.SizeMember)) ?? 0) : 1,
            Low = series.LowMember.Length > 0 ? Number(Read(row, series.LowMember)) : null,
            High = series.HighMember.Length > 0 ? Number(Read(row, series.HighMember)) : null,
            Open = series.OpenMember.Length > 0 ? Number(Read(row, series.OpenMember)) : null,
            Close = series.CloseMember.Length > 0 ? Number(Read(row, series.CloseMember)) : null,
            ColorValue = series.ColorMember.Length > 0 ? Number(Read(row, series.ColorMember)) : null,
            IsTotal = series.TotalMember.Length > 0 && Convert.ToBoolean(Read(row, series.TotalMember), CultureInfo.InvariantCulture),
            Tag = row
        }).ToArray();
    }

    private static double SampleValue(object row, ChartSeries series)
    {
        string member = series.ValueMember.Length > 0 ? series.ValueMember : series.YMember.Length > 0 ? series.YMember : series.CloseMember;
        if (member.Length > 0) return Number(Read(row, member)) ?? 0;
        return row is IConvertible ? Number(row) ?? 0 : 0;
    }
}
