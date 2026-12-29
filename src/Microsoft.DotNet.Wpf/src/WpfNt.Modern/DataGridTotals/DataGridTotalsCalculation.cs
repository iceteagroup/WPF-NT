// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;

namespace System.Windows.Controls.Modern;

/// <summary>The total of one column.</summary>
internal sealed record DataGridTotal(DataGridTotalFunction Function, object Value, string Label, string Text)
{
    /// <summary>The name of the function and the value, or the text that the application's format made.</summary>
    internal string FullText => Label.Length == 0 ? Text : Text.Length == 0 ? "" : $"{Label} {Text}";
}

/// <summary>Adds up one column, row by row.</summary>
internal sealed class DataGridTotalsAccumulator(DataGridTotalFunction function, FilterReader reader)
{
    private readonly HashSet<object> _distinct = function == DataGridTotalFunction.CountDistinct ? [] : null;
    private decimal _sum;
    private double _double, _lost;
    private bool _usesDouble, _isDuration, _hasFraction;
    private long _count;
    private object _best;

    internal DataGridTotalFunction Function => function;

    internal void Add(object item)
    {
        if (function == DataGridTotalFunction.Count)
        {
            _count++;
            return;
        }

        object value;
        try
        {
            value = reader?.Value(item);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A property that throws shows nothing in its cell either.
            return;
        }

        if (value is null or "")
        {
            return;
        }

        switch (function)
        {
            case DataGridTotalFunction.CountFilled:
                _count += value is false ? 0 : 1;
                break;
            case DataGridTotalFunction.CountDistinct:
                _distinct.Add(value);
                break;
            case DataGridTotalFunction.Min or DataGridTotalFunction.Max:
                Compare(value);
                break;
            case DataGridTotalFunction.Sum or DataGridTotalFunction.Average:
                Sum(value);
                break;
        }
    }

    internal object Result()
    {
        switch (function)
        {
            case DataGridTotalFunction.Count or DataGridTotalFunction.CountFilled:
                return _count;
            case DataGridTotalFunction.CountDistinct:
                return (long)_distinct.Count;
            case DataGridTotalFunction.Min or DataGridTotalFunction.Max:
                return _best;
            case DataGridTotalFunction.Average when _count == 0:
                return null;
            case DataGridTotalFunction.Sum when _count == 0:
                return FilterValues.KindOf(reader?.Type) == FilterKind.Number ? (object)0L : null;
        }

        bool average = function == DataGridTotalFunction.Average;
        if (_isDuration)
        {
            decimal ticks = average ? Math.Round(_sum / _count) : _sum;
            return ticks is >= long.MinValue and <= long.MaxValue ? new TimeSpan((long)ticks) : null;
        }

        if (_usesDouble)
        {
            double sum = _double + _lost;
            return average ? sum / _count : sum;
        }

        // Whole numbers stay whole: a format such as D6 takes no others.
        return average ? _sum / _count : !_hasFraction && _sum is >= long.MinValue and <= long.MaxValue ? (object)(long)_sum : _sum;
    }

    /// <summary>Whether a value can be added: not a number behind an enumeration's name, a check or a letter.</summary>
    internal static bool IsNumber(object value) => value is not Enum && Type.GetTypeCode(value.GetType()) is >= TypeCode.SByte and <= TypeCode.Decimal;

    private void Compare(object value)
    {
        if (value is not IComparable comparable || value is double.NaN or float.NaN)
        {
            return;
        }

        if (_best is null)
        {
            _best = value;
            return;
        }

        try
        {
            int order = comparable.CompareTo(_best);
            if (function == DataGridTotalFunction.Min ? order < 0 : order > 0)
            {
                _best = value;
            }
        }
        catch (ArgumentException)
        {
            // A value of another type.
        }
    }

    private void Sum(object value)
    {
        if (value is TimeSpan duration)
        {
            _isDuration = true;
            _sum += duration.Ticks;
            _count++;
            return;
        }

        if (!IsNumber(value))
        {
            return;
        }

        _count++;
        if (value is double or float)
        {
            // A float as it is shown, not as its nearest double.
            AddDouble(value is float f ? (double.TryParse(f.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, out double d) ? d : f) : (double)value);
            return;
        }

        decimal number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        _hasFraction |= value is decimal;
        if (!_usesDouble)
        {
            try
            {
                _sum += number;
                return;
            }
            catch (OverflowException)
            {
            }
        }

        AddDouble((double)number);
    }

    // Neumaier's sum: what the additions lose is kept, so 0.1 added ten times is 1.
    private void AddDouble(double value)
    {
        if (!_usesDouble)
        {
            _usesDouble = true;
            _double = (double)_sum;
        }

        double sum = _double + value;
        if (double.IsFinite(sum))
        {
            _lost += Math.Abs(_double) >= Math.Abs(value) ? _double - sum + value : value - sum + _double;
        }

        _double = sum;
    }
}
