// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The filter of one column of a <see cref="DataGrid"/> (see <see cref="DataGridFilter"/>): a condition, a list of
/// values, or both. A row is shown when it passes the filters of all columns.
/// </summary>
/// <example>
/// <code>
/// DataGridColumnFilterCollection filters = DataGridFilter.GetFilters(grid);
/// filters.Add(new DataGridColumnFilter("Total", ">=100"));
/// filters.Add(new DataGridColumnFilter("City") { Values = ["Berlin", "Seattle"] });
/// </code>
/// </example>
public sealed class DataGridColumnFilter : INotifyPropertyChanged
{
    private string _member = "";
    private string _condition = "";
    private IReadOnlyList<object> _values;

    /// <summary>Creates an empty filter, for XAML.</summary>
    public DataGridColumnFilter()
    {
    }

    /// <summary>Creates a filter of <paramref name="member"/> with an optional <paramref name="condition"/>.</summary>
    public DataGridColumnFilter(string member, string condition = "")
    {
        ArgumentNullException.ThrowIfNull(member);
        _member = member;
        _condition = condition ?? "";
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Gets or sets the property of the row it filters: the path that the column is bound to.</summary>
    [Category("Data")]
    [Description("The property of the row that is filtered: the path that the column is bound to.")]
    public string Member
    {
        get => _member;
        set
        {
            if (_member != (value ?? ""))
            {
                _member = value ?? "";
                Raise(nameof(Member));
            }
        }
    }

    /// <summary>
    /// Gets or sets the condition as the filter row takes it: <c>berlin</c> (contains), <c>=x</c>, <c>&lt;&gt;x</c>,
    /// <c>!x</c> (does not contain), <c>a*</c>, <c>*z</c>, <c>&gt;10</c>, <c>&lt;=10</c>, <c>10..20</c>, <c>=</c> (blank),
    /// <c>&lt;&gt;</c> (not blank). Numbers and dates are read in the grid's language, as the cells show them. Empty: no condition.
    /// </summary>
    [Category("Data")]
    [Description("The condition, as typed into the filter row: berlin, =x, <>x, !x, a*, >10, 10..20.")]
    public string Condition
    {
        get => _condition;
        set
        {
            if (_condition != (value ?? ""))
            {
                _condition = value ?? "";
                Raise(nameof(Condition));
            }
        }
    }

    /// <summary>
    /// Gets or sets the values that are shown, or null for all of them. A null in the list stands for blank values.
    /// </summary>
    [Category("Data")]
    [Description("The values that are shown; none: all of them.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<object> Values
    {
        get => _values;
        set
        {
            if (!ReferenceEquals(_values, value))
            {
                _values = value is null ? null : [.. value];
                Raise(nameof(Values));
            }
        }
    }

    /// <summary>Gets whether it lets every row through.</summary>
    [Browsable(false)]
    public bool IsEmpty => _values is null && string.IsNullOrWhiteSpace(_condition);

    /// <inheritdoc />
    public override string ToString() => _values is null ? $"{_member}: {_condition}" : $"{_member}: {_condition} [{_values.Count}]";

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>The column filters of a <see cref="DataGrid"/> (<see cref="DataGridFilter.GetFilters"/>).</summary>
public sealed class DataGridColumnFilterCollection : ObservableCollection<DataGridColumnFilter>
{
    private int _updating;
    private bool _pending;

    internal DataGridColumnFilterCollection()
    {
    }

    /// <summary>Raised after a filter was added, changed or removed, and the rows were filtered.</summary>
    public event EventHandler Changed;

    /// <summary>Applies the filters; set by the grid's state.</summary>
    internal Action Apply { get; set; }

    /// <summary>Gets the filter of a member, or null.</summary>
    public DataGridColumnFilter this[string member] => this.FirstOrDefault(f => string.Equals(f.Member, member, StringComparison.Ordinal));

    /// <summary>Changes several filters and filters the rows once, at the end.</summary>
    public void Update(Action change)
    {
        ArgumentNullException.ThrowIfNull(change);
        _updating++;
        try
        {
            change();
        }
        finally
        {
            _updating--;
            if (_updating == 0 && _pending)
            {
                OnFiltersChanged();
            }
        }
    }

    /// <summary>Sets the condition and the values of a member; its filter is removed when both are empty.</summary>
    public void Set(string member, string condition, IReadOnlyList<object> values = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(member);
        Update(() =>
        {
            DataGridColumnFilter filter = this[member];
            if (string.IsNullOrWhiteSpace(condition) && values is null)
            {
                if (filter is not null)
                {
                    Remove(filter);
                }

                return;
            }

            if (filter is null)
            {
                Add(new DataGridColumnFilter(member, condition) { Values = values });
                return;
            }

            filter.Condition = condition;
            filter.Values = values;
        });
    }

    /// <inheritdoc />
    protected override void InsertItem(int index, DataGridColumnFilter item)
    {
        ArgumentNullException.ThrowIfNull(item);
        base.InsertItem(index, item);
        item.PropertyChanged += OnFilterChanged;
        OnFiltersChanged();
    }

    /// <inheritdoc />
    protected override void SetItem(int index, DataGridColumnFilter item)
    {
        ArgumentNullException.ThrowIfNull(item);
        this[index].PropertyChanged -= OnFilterChanged;
        base.SetItem(index, item);
        item.PropertyChanged += OnFilterChanged;
        OnFiltersChanged();
    }

    /// <inheritdoc />
    protected override void RemoveItem(int index)
    {
        this[index].PropertyChanged -= OnFilterChanged;
        base.RemoveItem(index);
        OnFiltersChanged();
    }

    /// <inheritdoc />
    protected override void ClearItems()
    {
        if (Count == 0)
        {
            return;
        }

        foreach (DataGridColumnFilter filter in this)
        {
            filter.PropertyChanged -= OnFilterChanged;
        }

        base.ClearItems();
        OnFiltersChanged();
    }

    private void OnFilterChanged(object sender, PropertyChangedEventArgs e) => OnFiltersChanged();

    private void OnFiltersChanged()
    {
        if (_updating > 0)
        {
            _pending = true;
            return;
        }

        _pending = false;
        Apply?.Invoke();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
