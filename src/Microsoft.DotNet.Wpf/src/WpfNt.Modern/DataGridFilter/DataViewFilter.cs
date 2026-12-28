// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Data;
using System.Globalization;
using System.Text;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The filters as an expression of a <see cref="DataView"/>, whose rows WPF can filter only by its own
/// <see cref="DataView.RowFilter"/>.
/// </summary>
internal static class DataViewFilter
{
    /// <summary>The rows of a table with an expression, without the filter that its shown view has.</summary>
    internal static DataView Rows(DataView view, string expression) => new(view.Table, expression ?? "", null, DataViewRowState.CurrentRows);

    internal static string Combine(string a, string b) => string.IsNullOrWhiteSpace(a) ? b : string.IsNullOrWhiteSpace(b) ? a : $"({a}) AND ({b})";

    /// <summary>
    /// The expression of the filters and the search. Texts that only the cells know (formats, converters, lookups, patterns
    /// inside a text) are looked up in <paramref name="rows"/> and become a list of values.
    /// </summary>
    internal static string Expression(IEnumerable<(FilterReader Reader, DataGridColumnFilter Filter)> filters, IEnumerable<FilterReader> searched, string search, DataView rows)
    {
        string result = "";
        foreach ((FilterReader reader, DataGridColumnFilter filter) in filters)
        {
            if (!rows.Table.Columns.Contains(reader.Member))
            {
                continue;
            }

            if (FilterCondition.Parse(filter.Condition, reader.Kind, reader.Culture) is { IsValid: true } condition)
            {
                result = Combine(result, Condition(reader, condition, rows));
            }

            if (filter.Values is not null)
            {
                result = Combine(result, In(reader, filter.Values, rows));
            }
        }

        FilterReader[] columns = [.. searched.Where(r => rows.Table.Columns.Contains(r.Member))];
        foreach (string word in FilterSnapshot.Words(search))
        {
            CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
            string any = string.Join(" OR ", columns.Select(r => r.Kind == FilterKind.Text && r.IsPlain
                ? $"{Name(r)} LIKE '%{Pattern(word)}%'"
                : In(r, Distinct(r, rows).Where(v => FilterValues.Contains(r.Display(v), word, compare)), rows)));
            result = Combine(result, any.Length == 0 ? "1 = 0" : any);
        }

        return result;
    }

    private static string Condition(FilterReader reader, FilterCondition condition, DataView rows)
    {
        string name = Name(reader);
        if (condition.Operator is FilterOperator.Blank or FilterOperator.NotBlank)
        {
            string blank = Blank(reader, rows);
            return condition.Operator == FilterOperator.Blank ? blank : $"NOT ({blank})";
        }

        if (reader.Kind == FilterKind.Text && reader.IsPlain && rows.Table.Columns[reader.Member].DataType == typeof(string))
        {
            string pattern = Pattern(condition.Text);
            switch (condition.Operator)
            {
                case FilterOperator.Contains:
                    return $"{name} LIKE '%{pattern}%'";
                case FilterOperator.NotContains:
                    return $"({name} IS NULL OR {name} NOT LIKE '%{pattern}%')";
                case FilterOperator.StartsWith:
                    return $"{name} LIKE '{pattern}%'";
                case FilterOperator.EndsWith:
                    return $"{name} LIKE '%{pattern}'";
                case FilterOperator.Equal:
                    return $"{name} = {Literal(condition.Text)}";
                case FilterOperator.NotEqual:
                    return $"({name} IS NULL OR {name} <> {Literal(condition.Text)})";
            }
        }
        else if (condition.ByValue && reader.Kind == FilterKind.Number)
        {
            string low = condition.First.From.ToString("R", CultureInfo.InvariantCulture), high = condition.Second.To.ToString("R", CultureInfo.InvariantCulture);
            switch (condition.Operator)
            {
                case FilterOperator.Greater:
                    return $"{name} > {low}";
                case FilterOperator.GreaterOrEqual:
                    return $"{name} >= {low}";
                case FilterOperator.Less:
                    return $"{name} < {low}";
                case FilterOperator.LessOrEqual:
                    return $"{name} <= {low}";
                case FilterOperator.Between:
                    return $"{name} >= {low} AND {name} <= {high}";
            }
        }

        return In(reader, Distinct(reader, rows).Where(v => condition.Matches(v, reader.Display)), rows, exact: true);
    }

    private static string Blank(FilterReader reader, DataView rows) =>
        rows.Table.Columns[reader.Member].DataType == typeof(string) ? $"{Name(reader)} IS NULL OR TRIM({Name(reader)}) = ''" : $"{Name(reader)} IS NULL";

    /// <summary>The distinct values of a column, null for none.</summary>
    private static IEnumerable<object> Distinct(FilterReader reader, DataView rows)
    {
        var seen = new HashSet<object>();
        bool blank = false;
        int column = rows.Table.Columns.IndexOf(reader.Member);
        foreach (DataRowView row in rows)
        {
            object value = row[column];
            if (value == DBNull.Value)
            {
                blank = true;
            }
            else
            {
                seen.Add(value);
            }
        }

        return blank ? seen.Append(null) : seen;
    }

    /// <summary>A list of values. A date means its whole day, unless the values are <paramref name="exact"/>.</summary>
    private static string In(FilterReader reader, IEnumerable<object> values, DataView rows, bool exact = false)
    {
        string name = Name(reader);
        Type type = rows.Table.Columns[reader.Member].DataType;
        var list = new StringBuilder();
        string other = "";
        foreach (object value in values)
        {
            object key = exact ? value : FilterValues.Key(value);
            if (key is null || (exact && FilterValues.IsBlank(value)))
            {
                other = Or(other, Blank(reader, rows));
            }
            else if (key is DateOnly day && type != typeof(DateOnly))
            {
                DateTime start = day.ToDateTime(default);
                other = Or(other, day == DateOnly.MaxValue ? $"{name} >= {Literal(start)}" : $"({name} >= {Literal(start)} AND {name} < {Literal(start.AddDays(1))})");
            }
            else
            {
                list.Append(list.Length == 0 ? "" : ",").Append(Literal(key));
            }
        }

        string result = list.Length == 0 ? other : Or($"{name} IN ({list})", other);
        return result.Length == 0 ? "1 = 0" : $"({result})";
    }

    private static string Or(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : $"{a} OR {b}";

    private static string Name(FilterReader reader) => "[" + reader.Member.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("]", "\\]", StringComparison.Ordinal) + "]";

    private static string Literal(object value) => value switch
    {
        DateTime date => "#" + date.ToString(date.Ticks % TimeSpan.TicksPerSecond == 0 ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture) + "#",
        bool flag => flag ? "True" : "False",
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        float number => number.ToString("R", CultureInfo.InvariantCulture),
        sbyte or byte or short or ushort or int or uint or long or ulong or decimal => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture),
        _ => "'" + Convert.ToString(value, CultureInfo.InvariantCulture).Replace("'", "''", StringComparison.Ordinal) + "'",
    };

    /// <summary>A text inside a LIKE pattern: its wildcards and brackets are meant as they are.</summary>
    private static string Pattern(string text)
    {
        var result = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            _ = c is '*' or '%' or '[' or ']' ? result.Append('[').Append(c).Append(']') : c == '\'' ? result.Append("''") : result.Append(c);
        }

        return result.ToString();
    }
}
