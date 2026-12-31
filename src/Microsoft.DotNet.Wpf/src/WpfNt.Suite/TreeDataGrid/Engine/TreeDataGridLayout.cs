// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>What the layout needs to know of a column of a control, and what it says about it.</summary>
internal interface ITreeDataGridViewColumn
{
    TreeDataGridColumnDefinition Definition { get; }

    /// <summary>The widest that was measured: header and cells.</summary>
    double NaturalWidth { get; set; }

    double ActualWidth { get; set; }

    /// <summary>Where it begins, from the side where text begins, without scrolling.</summary>
    double Offset { get; set; }

    bool IsFrozen { get; set; }
}

/// <summary>Shares the width among the columns.</summary>
internal static class TreeDataGridColumnLayout
{
    internal static double Limit(TreeDataGridColumnDefinition column, double width)
        => Math.Max(Math.Max(0, column.MinWidth), Math.Min(width, double.IsNaN(column.MaxWidth) ? double.PositiveInfinity : column.MaxWidth));

    /// <summary>Gives each column its place.</summary>
    /// <returns>The width of all.</returns>
    internal static double Arrange(IReadOnlyList<ITreeDataGridViewColumn> columns, double viewport, TreeDataGridColumnFitting fitting, int frozen)
    {
        double[] widths = new double[columns.Count];
        double taken = 0, shares = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            TreeDataGridColumnDefinition column = columns[i].Definition;
            if (column.Width.IsStar)
            {
                shares += column.Width.Value;
            }
            else
            {
                widths[i] = Limit(column, column.Width.IsAuto ? columns[i].NaturalWidth : column.Width.Value);
                taken += widths[i];
            }
        }

        if (shares >= 0 && columns.Any(c => c.Definition.Width.IsStar))
        {
            Share(columns, widths, viewport - taken, shares);
        }

        if (fitting == TreeDataGridColumnFitting.FitToViewport && viewport > 0)
        {
            Fit(columns, widths, viewport);
        }

        double offset = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            columns[i].ActualWidth = widths[i];
            columns[i].Offset = offset;
            columns[i].IsFrozen = i < frozen;
            offset += widths[i];
        }

        return offset;
    }

    /// <summary>The room for shares: one that reaches its limit leaves the others more or less.</summary>
    private static void Share(IReadOnlyList<ITreeDataGridViewColumn> columns, double[] widths, double room, double shares)
    {
        List<int> open = [.. Enumerable.Range(0, widths.Length).Where(i => columns[i].Definition.Width.IsStar)];
        while (open.Count > 0)
        {
            double unit = shares > 0 ? Math.Max(0, room) / shares : 0;
            double over = 0;
            foreach (int i in open)
            {
                widths[i] = Limit(columns[i].Definition, unit * columns[i].Definition.Width.Value);
                over += widths[i] - unit * columns[i].Definition.Width.Value;
            }

            // First those that are held back in the direction that matters more keep their limit.
            List<int> held = open.FindAll(i =>
            {
                double wanted = unit * columns[i].Definition.Width.Value;
                return over > 0 ? widths[i] > wanted + 1e-9 : widths[i] < wanted - 1e-9;
            });
            if (held.Count == 0 || Math.Abs(over) < 1e-6)
            {
                return;
            }

            foreach (int i in held)
            {
                open.Remove(i);
                room -= widths[i];
                shares -= columns[i].Definition.Width.Value;
            }
        }
    }

    /// <summary>All columns become wider or narrower in proportion until they fill the width.</summary>
    private static void Fit(IReadOnlyList<ITreeDataGridViewColumn> columns, double[] widths, double viewport)
    {
        for (int pass = 0; pass < widths.Length + 1; pass++)
        {
            double difference = viewport - widths.Sum();
            if (Math.Abs(difference) < 0.01)
            {
                return;
            }

            List<int> open = [.. Enumerable.Range(0, widths.Length).Where(i =>
            {
                TreeDataGridColumnDefinition c = columns[i].Definition;
                return c.HasCells && Math.Abs(Limit(c, widths[i] + Math.Sign(difference)) - widths[i]) > 0.01;
            })];
            double sum = open.Sum(i => Math.Max(1, widths[i]));
            if (open.Count == 0)
            {
                return;
            }

            foreach (int i in open)
            {
                widths[i] = Limit(columns[i].Definition, widths[i] + difference * Math.Max(1, widths[i]) / sum);
            }
        }
    }
}

/// <summary>
///  The heights of the rows: all the same, or each its own, measured when it comes into view. Where a row is, and which row is
///  at a place, is found in a few steps also among a million rows.
/// </summary>
internal sealed class TreeDataGridRowHeights
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TreeDataGridRow, object> _known = [];
    private double[] _tree = [];
    private double[] _heights = [];
    private IReadOnlyList<TreeDataGridRow> _rows = [];
    private bool _uniform = true;

    /// <summary>The height of a row that wasn't measured.</summary>
    internal double Default { get; private set; } = 24;

    internal bool IsUniform => _uniform;

    internal int Count => _rows.Count;

    /// <summary>Takes the rows that show.</summary>
    internal void Update(IReadOnlyList<TreeDataGridRow> rows, double height, bool uniform)
    {
        if (ReferenceEquals(rows, _rows) && height == Default && uniform == _uniform)
        {
            return;
        }

        if (height != Default || uniform != _uniform)
        {
            _known.Clear();
        }

        (_rows, Default, _uniform) = (rows, height, uniform);
        if (uniform)
        {
            _tree = _heights = [];
            return;
        }

        _heights = new double[rows.Count];
        _tree = new double[rows.Count + 1];
        for (int i = 0; i < rows.Count; i++)
        {
            _heights[i] = _known.TryGetValue(rows[i], out object? known) ? (double)known : height;
            _tree[i + 1] = _heights[i];
        }

        for (int i = 1; i < _tree.Length; i++)
        {
            int next = i + (i & -i);
            if (next < _tree.Length)
            {
                _tree[next] += _tree[i];
            }
        }
    }

    /// <summary>All have to be measured again: another font or width.</summary>
    internal void Forget()
    {
        _known.Clear();
        IReadOnlyList<TreeDataGridRow> rows = _rows;
        _rows = [];
        Update(rows, Default, _uniform);
    }

    internal double HeightOf(int index) => _uniform ? Default : _heights[index];

    /// <summary>Notes the height of a row.</summary>
    /// <returns>How much more it is than before.</returns>
    internal double Set(int index, double height)
    {
        if (_uniform)
        {
            return 0;
        }

        double change = height - _heights[index];
        if (Math.Abs(change) < 0.01)
        {
            return 0;
        }

        _known.AddOrUpdate(_rows[index], height);
        _heights[index] = height;
        for (int i = index + 1; i < _tree.Length; i += i & -i)
        {
            _tree[i] += change;
        }

        return change;
    }

    internal double Total => TopOf(Count);

    /// <summary>Where a row begins.</summary>
    internal double TopOf(int index)
    {
        if (_uniform)
        {
            return index * Default;
        }

        double top = 0;
        for (int i = index; i > 0; i -= i & -i)
        {
            top += _tree[i];
        }

        return top;
    }

    /// <summary>The row at a place, the last one for a place below all; -1 without rows.</summary>
    internal int RowAt(double y)
    {
        if (Count == 0)
        {
            return -1;
        }

        if (y <= 0)
        {
            return 0;
        }

        if (_uniform)
        {
            return (int)Math.Min(Count - 1, Math.Floor(y / Default));
        }

        int index = 0;
        for (int step = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)_tree.Length); step > 0; step >>= 1)
        {
            if (index + step < _tree.Length && _tree[index + step] <= y)
            {
                index += step;
                y -= _tree[index];
            }
        }

        return Math.Min(index, Count - 1);
    }
}
