// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;

namespace System.Windows.Controls.Modern;

/// <summary>How the values of a column compare.</summary>
internal enum FilterKind
{
    Text,
    Number,
    Date,
    Time,
    Boolean,
}

/// <summary>The comparison of a <see cref="FilterCondition"/>.</summary>
internal enum FilterOperator
{
    Contains,
    NotContains,
    StartsWith,
    EndsWith,
    Like,
    Equal,
    NotEqual,
    Greater,
    GreaterOrEqual,
    Less,
    LessOrEqual,
    Between,
    Blank,
    NotBlank,
}

/// <summary>
/// A condition of the filter row, parsed: the operator and its operands. <see cref="Format"/> is the reverse of
/// <see cref="Parse"/>, so the filter's menu and the filter row edit the same text.
/// </summary>
internal sealed class FilterCondition
{
    private readonly FilterKind _kind;

    // Numbers, dates and times: the operands as ranges of numbers or milliseconds (a day, a month or a year is a range).
    private (double From, double To) _first, _second;
    private readonly CultureInfo _culture;
    private readonly CompareInfo _compare;

    private FilterCondition(FilterKind kind, FilterOperator op, string text, string to, CultureInfo culture)
    {
        _culture = culture;
        _compare = culture.CompareInfo;
        _kind = kind;
        Operator = op;
        Text = text;
        To = to;
    }

    internal FilterOperator Operator { get; private set; }

    /// <summary>The operand (the lower end of a range).</summary>
    internal string Text { get; }

    /// <summary>The upper end of a range.</summary>
    internal string To { get; }

    /// <summary>Whether it filters: an unfinished condition (">", "10..") or one whose number or date can't be read doesn't.</summary>
    internal bool IsValid { get; private set; } = true;

    /// <summary>The operand as a number, date or time (milliseconds): the first and the last value that it means.</summary>
    internal (double From, double To) First => _first;

    /// <summary>The upper end of a range as numbers.</summary>
    internal (double From, double To) Second => _second;

    /// <summary>Whether numbers, dates or times are compared by value (not by their texts).</summary>
    internal bool ByValue { get; private set; }

    /// <summary>Reads a condition; null when it is empty.</summary>
    internal static FilterCondition Parse(string condition, FilterKind kind, CultureInfo culture)
    {
        string text = condition?.Trim() ?? "";
        if (text.Length == 0)
        {
            return null;
        }

        (FilterOperator op, int length) = text switch
        {
            "=" => (FilterOperator.Blank, 1),
            "<>" or "!=" => (FilterOperator.NotBlank, 2),
            ['>', '=', ..] => (FilterOperator.GreaterOrEqual, 2),
            ['<', '=', ..] => (FilterOperator.LessOrEqual, 2),
            ['<', '>', ..] or ['!', '=', ..] => (FilterOperator.NotEqual, 2),
            ['>', ..] => (FilterOperator.Greater, 1),
            ['<', ..] => (FilterOperator.Less, 1),
            ['=', ..] => (FilterOperator.Equal, 1),
            ['!', ..] => (FilterOperator.NotContains, 1),
            _ => (FilterOperator.Contains, 0),
        };

        string operand = text[length..].Trim();
        string to = "";
        bool quoted = operand.Length >= 2 && operand[0] == '"' && operand[^1] == '"';
        if (quoted)
        {
            operand = operand[1..^1];
        }
        else if (op == FilterOperator.Contains)
        {
            int range = operand.IndexOf("..", StringComparison.Ordinal);
            if (range >= 0)
            {
                (op, to, operand) = (FilterOperator.Between, operand[(range + 2)..].Trim(), operand[..range].Trim());
            }
            else if (operand.AsSpan().ContainsAny('*', '?'))
            {
                string inner = operand.Trim('*');
                op = operand.Contains('?') || inner.Contains('*') ? FilterOperator.Like
                    : operand[0] == '*' && operand[^1] == '*' ? FilterOperator.Contains
                    : operand[0] == '*' ? FilterOperator.EndsWith : FilterOperator.StartsWith;
                operand = op == FilterOperator.Like ? operand : inner;
                if (op != FilterOperator.Like && operand.Length == 0)
                {
                    op = FilterOperator.NotBlank;
                }
            }
        }

        var result = new FilterCondition(kind, op, operand, to, culture);
        result.Resolve(quoted);
        return result;
    }

    /// <summary>The text of a condition: what <see cref="Parse"/> reads as this operator with these operands.</summary>
    internal static string Format(FilterOperator op, string text, string to = "")
    {
        text = text?.Trim() ?? "";
        if (op is not (FilterOperator.Blank or FilterOperator.NotBlank) && text.Length == 0)
        {
            return "";
        }

        return op switch
        {
            FilterOperator.Contains => NeedsQuotes(text) ? $"\"{text}\"" : text,
            FilterOperator.StartsWith => text + "*",
            FilterOperator.EndsWith => "*" + text,
            FilterOperator.NotContains => "!" + Quote(text),
            FilterOperator.Equal => "=" + Quote(text),
            FilterOperator.NotEqual => "<>" + Quote(text),
            FilterOperator.Greater => ">" + Quote(text),
            FilterOperator.GreaterOrEqual => ">=" + text,
            FilterOperator.Less => "<" + Quote(text),
            FilterOperator.LessOrEqual => "<=" + text,
            FilterOperator.Between => $"{text}..{to?.Trim()}",
            FilterOperator.Blank => "=",
            FilterOperator.NotBlank => "<>",
            _ => text,
        };

        // An operand that begins like the rest of a longer operator ("=" after ">").
        static string Quote(string text) => text[0] is '=' or '>' or '"' ? $"\"{text}\"" : text;
    }

    private static bool NeedsQuotes(string text) => text[0] is '=' or '<' or '>' or '!' or '"' || text.AsSpan().ContainsAny('*', '?') || text.Contains("..", StringComparison.Ordinal);

    /// <summary>Whether a value passes. <paramref name="display"/> is called only when the text decides.</summary>
    internal bool Matches(object value, Func<object, string> display)
    {
        if (Operator is FilterOperator.Blank or FilterOperator.NotBlank)
        {
            return FilterValues.IsBlank(value) == (Operator == FilterOperator.Blank);
        }

        if (ByValue)
        {
            if (!FilterValues.TryNumber(value, _kind, out double number))
            {
                return Operator == FilterOperator.NotEqual;
            }

            return Operator switch
            {
                FilterOperator.Equal => (number >= _first.From && number <= _first.To) || (_kind == FilterKind.Number && IsShownAs(display(value))),
                FilterOperator.NotEqual => !((number >= _first.From && number <= _first.To) || (_kind == FilterKind.Number && IsShownAs(display(value)))),
                FilterOperator.Greater => number > _first.To,
                FilterOperator.GreaterOrEqual => number >= _first.From,
                FilterOperator.Less => number < _first.From,
                FilterOperator.LessOrEqual => number <= _first.To,
                _ => number >= _first.From && number <= _second.To,
            };
        }

        string text = display(value) ?? "";
        return Operator switch
        {
            FilterOperator.Contains => FilterValues.Contains(text, Text, _compare),
            FilterOperator.NotContains => !FilterValues.Contains(text, Text, _compare),
            FilterOperator.StartsWith => _compare.IsPrefix(text, Text, FilterValues.Loose),
            FilterOperator.EndsWith => _compare.IsSuffix(text, Text, FilterValues.Loose),
            FilterOperator.Like => Like(text, Text),
            FilterOperator.Equal => Compare(text, Text) == 0,
            FilterOperator.NotEqual => Compare(text, Text) != 0,
            FilterOperator.Greater => text.Length > 0 && Compare(text, Text) > 0,
            FilterOperator.GreaterOrEqual => text.Length > 0 && Compare(text, Text) >= 0,
            FilterOperator.Less => text.Length > 0 && Compare(text, Text) < 0,
            FilterOperator.LessOrEqual => text.Length > 0 && Compare(text, Text) <= 0,
            _ => text.Length > 0 && Compare(text, Text) >= 0 && (Compare(text, To) <= 0 || _compare.IsPrefix(text, To, FilterValues.Loose)),
        };
    }

    private int Compare(string a, string b) => _compare.Compare(a, b, FilterValues.Loose);

    // "12.35" finds 12.348 in a column that shows two decimals.
    private bool IsShownAs(string display) => string.Equals(display, Text, StringComparison.OrdinalIgnoreCase);

    private void Resolve(bool quoted)
    {
        if (Operator is FilterOperator.Blank or FilterOperator.NotBlank)
        {
            return;
        }

        if (Text.Length == 0 || (Operator == FilterOperator.Between && To.Length == 0))
        {
            IsValid = false;
            return;
        }

        if (_kind is FilterKind.Text or FilterKind.Boolean || quoted
            || Operator is FilterOperator.NotContains or FilterOperator.StartsWith or FilterOperator.EndsWith or FilterOperator.Like)
        {
            return;
        }

        bool read = FilterValues.TryRead(Text, _kind, _culture, out _first) && (Operator != FilterOperator.Between || FilterValues.TryRead(To, _kind, _culture, out _second));
        if (read)
        {
            ByValue = true;
            // A number, date or time typed alone is meant exactly.
            if (Operator == FilterOperator.Contains)
            {
                Operator = FilterOperator.Equal;
            }
        }
        else if (Operator is not (FilterOperator.Contains or FilterOperator.Equal or FilterOperator.NotEqual))
        {
            IsValid = false;
        }
    }

    /// <summary>Whether a text matches a pattern with * (any characters) and ? (one character).</summary>
    internal bool Like(string text, string pattern)
    {
        int t = 0, p = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (p < pattern.Length && (pattern[p] == '?' || SameLetter(text[t], pattern[p])))
            {
                t++;
                p++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private bool SameLetter(char a, char b) =>
        a == b || (char.IsAscii(a) && char.IsAscii(b) ? char.ToLowerInvariant(a) == char.ToLowerInvariant(b) : _compare.Compare([a], [b], FilterValues.Loose) == 0);
}

/// <summary>Values of a column as the filters compare them.</summary>
internal static class FilterValues
{
    /// <summary>Texts are compared without case and accents: "geneve" finds "Genève".</summary>
    internal const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    internal static bool IsBlank(object value) => value is null || value == DBNull.Value || (value is string text && string.IsNullOrWhiteSpace(text));

    internal static bool Contains(string text, string part, CompareInfo compare)
    {
        // Most data is plain ASCII, where the ordinal search gives the same answer many times faster.
        if (Text.Ascii.IsValid(text) && Text.Ascii.IsValid(part))
        {
            return text.Contains(part, StringComparison.OrdinalIgnoreCase);
        }

        return compare.IndexOf(text, part, Loose) >= 0;
    }

    internal static FilterKind KindOf(Type type)
    {
        type = type is null ? typeof(string) : Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum)
        {
            return FilterKind.Text;
        }

        if (type == typeof(DateTime) || type == typeof(DateOnly) || type == typeof(DateTimeOffset))
        {
            return FilterKind.Date;
        }

        if (type == typeof(TimeSpan) || type == typeof(TimeOnly))
        {
            return FilterKind.Time;
        }

        return Type.GetTypeCode(type) switch
        {
            TypeCode.Boolean => FilterKind.Boolean,
            >= TypeCode.SByte and <= TypeCode.Decimal => FilterKind.Number,
            _ => FilterKind.Text,
        };
    }

    // Whole milliseconds: a double holds them exactly for every date, but not the ticks.
    private static double Milliseconds(long ticks) => ticks / TimeSpan.TicksPerMillisecond;

    /// <summary>The value as the number that conditions compare: milliseconds for dates and times.</summary>
    internal static bool TryNumber(object value, FilterKind kind, out double number)
    {
        number = 0;
        switch (value)
        {
            case null or DBNull:
                return false;
            case DateTime date:
                number = Milliseconds(date.Ticks);
                return kind == FilterKind.Date;
            case DateOnly date:
                number = Milliseconds(date.ToDateTime(default).Ticks);
                return kind == FilterKind.Date;
            case DateTimeOffset date:
                number = Milliseconds(date.DateTime.Ticks);
                return kind == FilterKind.Date;
            case TimeSpan time:
                number = Milliseconds(time.Ticks);
                return kind == FilterKind.Time;
            case TimeOnly time:
                number = Milliseconds(time.Ticks);
                return kind == FilterKind.Time;
            case IConvertible convertible when kind == FilterKind.Number && convertible.GetTypeCode() is >= TypeCode.SByte and <= TypeCode.Decimal:
                number = convertible.ToDouble(CultureInfo.InvariantCulture);
                return !double.IsNaN(number);
            default:
                return false;
        }
    }

    /// <summary>
    /// Reads an operand: a number, a time, or a date, where a year, a month or a day means all
    /// of it.
    /// </summary>
    internal static bool TryRead(string text, FilterKind kind, CultureInfo culture, out (double From, double To) range)
    {
        range = default;
        switch (kind)
        {
            case FilterKind.Number:
                if (!double.TryParse(text, NumberStyles.Any, culture, out double number) || !double.IsFinite(number))
                {
                    return false;
                }

                range = (number, number);
                return true;

            case FilterKind.Time:
                if (!TimeSpan.TryParse(text, culture, out TimeSpan time))
                {
                    return false;
                }

                // Without seconds the whole minute is meant.
                double start = Milliseconds(time.Ticks);
                range = (start, text.Count(c => c == ':') == 1 ? start + 59_999 : start);
                return true;

            case FilterKind.Date:
                if (text.Length == 4 && int.TryParse(text, NumberStyles.None, culture, out int year) && year >= 1)
                {
                    range = Until(new DateTime(year, 1, 1), d => d.AddYears(1));
                    return true;
                }

                if (DateTime.TryParseExact(text, ["yyyy-M", "yyyy/M", "M/yyyy", "M.yyyy", "MMMM yyyy", "MMM yyyy"], culture, DateTimeStyles.None, out DateTime month))
                {
                    range = Until(month, d => d.AddMonths(1));
                    return true;
                }

                if (!DateTime.TryParse(text, culture, DateTimeStyles.None, out DateTime date))
                {
                    return false;
                }

                range = date.TimeOfDay == default ? Until(date, d => d.AddDays(1))
                    : date.Second == 0 && date.Millisecond == 0 ? Until(date, d => d.AddMinutes(1))
                    : Until(date, d => d.AddSeconds(1));
                return true;

            default:
                return false;
        }

        static (double, double) Until(DateTime start, Func<DateTime, DateTime> next)
        {
            double end;
            try
            {
                end = Milliseconds(next(start).Ticks) - 1;
            }
            catch (ArgumentOutOfRangeException)
            {
                end = Milliseconds(DateTime.MaxValue.Ticks);
            }

            return (Milliseconds(start.Ticks), end);
        }
    }

    /// <summary>
    /// What a value is in the list of values: equal numbers of different types are one value, a date counts without
    /// its time, blanks are null.
    /// </summary>
    internal static object Key(object value)
    {
        switch (value)
        {
            case string text:
                return string.IsNullOrWhiteSpace(text) ? null : text;
            case null or DBNull:
                return null;
            case DateTime date:
                return DateOnly.FromDateTime(date);
            case DateTimeOffset date:
                return DateOnly.FromDateTime(date.DateTime);
            case long:
                return value;
            case ulong number:
                return number <= long.MaxValue ? (long)number : (decimal)number;
            case decimal number:
                return decimal.Truncate(number) == number && number is >= long.MinValue and <= long.MaxValue ? (long)number : number;
            case double or float:
                double real = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return Math.Truncate(real) == real && Math.Abs(real) < 1L << 53 ? (long)real : real;
            case Enum:
                return value;
            case IConvertible convertible when convertible.GetTypeCode() is >= TypeCode.SByte and <= TypeCode.Int64:
                return convertible.ToInt64(CultureInfo.InvariantCulture);
            default:
                return value;
        }
    }

    /// <summary>Compares two keys for the order of the list: blanks last, values by their own order, else by text.</summary>
    internal static int CompareKeys(object a, object b, string textA, string textB)
    {
        if (a is null || b is null)
        {
            return (a is null ? 1 : 0) - (b is null ? 1 : 0);
        }

        if (a is string || b is string || a is Enum)
        {
            return string.Compare(textA, textB, StringComparison.CurrentCultureIgnoreCase);
        }

        if (a.GetType() == b.GetType() && a is IComparable comparable)
        {
            return comparable.CompareTo(b);
        }

        return TryNumber(a, FilterKind.Number, out double x) && TryNumber(b, FilterKind.Number, out double y) ? x.CompareTo(y)
            : string.Compare(textA, textB, StringComparison.CurrentCultureIgnoreCase);
    }
}
