// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>
///  What a column shows and how it behaves, without anything that is seen. A view model can make them for its
///  <see cref="TreeDataGridSource"/>; each column of a control has one. Changes show at once.
/// </summary>
public class TreeDataGridColumnDefinition : INotifyPropertyChanged
{
    private object? _header;
    private TreeDataGridAccessor? _accessor;
    private TreeDataGridLength _width = TreeDataGridLength.Auto;
    private double _minWidth = 24;
    private double _maxWidth = double.PositiveInfinity;
    private bool _isVisible = true;
    private bool _isReadOnly;
    private string? _format;
    private bool _showsExpander;
    private string? _sortMemberPath;
    private Func<object, bool>? _isEnabledSelector;
    private bool _wraps;
    private bool _trims = true;
    private TreeDataGridTextAlignment _alignment;

    /// <summary>Creates a definition.</summary>
    public TreeDataGridColumnDefinition(TreeDataGridColumnKind kind = TreeDataGridColumnKind.Text, object? header = null, TreeDataGridAccessor? accessor = null)
        => (Kind, _header, _accessor, _alignment) = (kind, header, accessor, kind switch
        {
            TreeDataGridColumnKind.CheckBox or TreeDataGridColumnKind.RowHeader => TreeDataGridTextAlignment.Center,
            TreeDataGridColumnKind.RowNumber => TreeDataGridTextAlignment.End,
            _ => TreeDataGridTextAlignment.Start,
        });

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>What the column shows.</summary>
    public TreeDataGridColumnKind Kind { get; }

    /// <summary>What is in the header.</summary>
    public object? Header { get => _header; set => Set(ref _header, value); }

    /// <summary>Reads and writes the value of an item.</summary>
    public TreeDataGridAccessor? Accessor { get => _accessor; set => Set(ref _accessor, value); }

    /// <summary>The width that is asked for.</summary>
    public TreeDataGridLength Width { get => _width; set => Set(ref _width, value); }

    /// <summary>The least width.</summary>
    public double MinWidth { get => _minWidth; set => Set(ref _minWidth, value); }

    /// <summary>The greatest width.</summary>
    public double MaxWidth { get => _maxWidth; set => Set(ref _maxWidth, value); }

    /// <summary>Whether the column shows.</summary>
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    /// <summary>Whether the user can't change the values. Those that can't be written never can be changed.</summary>
    public bool IsReadOnly { get => _isReadOnly; set => Set(ref _isReadOnly, value); }

    /// <summary>How the value is written, as in <see cref="string.Format(string, object)"/>: <c>{0:C2}</c>, or only <c>C2</c>.</summary>
    public string? StringFormat { get => _format; set => Set(ref _format, value); }

    /// <summary>The culture for texts and what the user writes, null for the current one.</summary>
    public CultureInfo? Culture { get; set; }

    /// <summary>Whether the texts go on in further lines. The rows get the height that they need.</summary>
    public bool WrapsText { get => _wraps; set => Set(ref _wraps, value); }

    /// <summary>Whether a text that is too long ends with dots.</summary>
    public bool TrimsText { get => _trims; set => Set(ref _trims, value); }

    /// <summary>Where the texts and the header are.</summary>
    public TreeDataGridTextAlignment TextAlignment { get => _alignment; set => Set(ref _alignment, value); }

    /// <summary>Whether the arrows of a hierarchy are in this column. When none says so, they are in the first one that can have them.</summary>
    public bool ShowsExpander { get => _showsExpander; set => Set(ref _showsExpander, value); }

    /// <summary>The property that the rows are ordered by, null for the one that the column shows.</summary>
    public string? SortMemberPath { get => _sortMemberPath; set => Set(ref _sortMemberPath, value); }

    /// <summary>Compares the values when rows are ordered, null for their own order.</summary>
    public IComparer? SortComparer { get; set; }

    /// <summary>Whether a click on the header orders the rows.</summary>
    public bool CanUserSort { get; set; } = true;

    /// <summary>Whether a third click on the header takes the order away; null as the control says.</summary>
    public bool? AllowTriStateSorting { get; set; }

    /// <summary>Whether the user can change the width.</summary>
    public bool CanUserResize { get; set; } = true;

    /// <summary>What starts the editing.</summary>
    public TreeDataGridEditGestures BeginEditGestures { get; set; } = TreeDataGridEditGestures.Default;

    /// <summary>Whether a check box has a third state.</summary>
    public bool IsThreeState { get; set; }

    /// <summary>Whether letters that are typed search in this column.</summary>
    public bool IsTextSearchEnabled { get; set; } = true;

    /// <summary>Finds the text of an item for the search, null for the one that the column shows.</summary>
    public Func<object, string?>? TextSearchSelector { get; set; }

    /// <summary>Says for each item whether its cell can be used, null for all.</summary>
    public Func<object, bool>? IsEnabledSelector { get => _isEnabledSelector; set => Set(ref _isEnabledSelector, value); }

    /// <summary>For a template: its name in the resources of the view.</summary>
    public string? TemplateKey { get; set; }

    /// <summary>For a template: the name of the one for editing.</summary>
    public string? EditingTemplateKey { get; set; }

    /// <summary>A name for tests and screen readers.</summary>
    public string? AutomationId { get; set; }

    /// <summary>Anything of the application.</summary>
    public object? Tag { get; set; }

    /// <summary>A text in place of the value, for bindings with a converter.</summary>
    internal Func<object, object?>? Display { get; set; }

    internal string HeaderText => Header as string ?? Header?.ToString() ?? AutomationId ?? _accessor?.Path ?? string.Empty;

    internal string? EffectiveSortPath => string.IsNullOrEmpty(SortMemberPath) ? _accessor?.Path : SortMemberPath;

    internal bool CanSort => CanUserSort && (_accessor is not null || !string.IsNullOrEmpty(SortMemberPath));

    internal bool HasCells => Kind is TreeDataGridColumnKind.Text or TreeDataGridColumnKind.CheckBox or TreeDataGridColumnKind.Template;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    internal void RaiseChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>The value of a row.</summary>
    public object? GetValue(TreeDataGridRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Kind == TreeDataGridColumnKind.RowNumber || (Kind == TreeDataGridColumnKind.RowHeader && _accessor is null) ? row.Index + 1 : _accessor?.GetValue(row.Item);
    }

    /// <summary>The text of a row, as it is shown and copied.</summary>
    public string GetText(TreeDataGridRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return TextOf(Display is null ? GetValue(row) : Display(row.Item));
    }

    /// <summary>The text of an item, also of one without a row.</summary>
    internal string GetItemText(object item) => TextOf(Display is null ? _accessor?.GetValue(item) : Display(item));

    private string TextOf(object? value)
    {
        CultureInfo culture = Culture ?? CultureInfo.CurrentCulture;
        if (value is null)
        {
            return string.Empty;
        }

        if (string.IsNullOrEmpty(_format))
        {
            return value as string ?? Convert.ToString(value, culture) ?? string.Empty;
        }

        return _format.Contains('{') ? string.Format(culture, _format.StartsWith("{}", StringComparison.Ordinal) ? _format[2..] : _format, value)
            : value is IFormattable formattable ? formattable.ToString(_format, culture) : value.ToString() ?? string.Empty;
    }

    /// <summary>The text that the user changes: without the format, so that it can be read again.</summary>
    internal string GetEditText(TreeDataGridRow row)
    {
        object? value = GetValue(row);
        return value is null ? string.Empty : value as string ?? TypeDescriptor.GetConverter(value).ConvertToString(null, Culture ?? CultureInfo.CurrentCulture, value) ?? string.Empty;
    }

    internal string? GetSearchText(TreeDataGridRow row)
        => !IsTextSearchEnabled ? null : TextSearchSelector is not null ? TextSearchSelector(row.Item) : Kind == TreeDataGridColumnKind.Text ? GetText(row) : null;

    /// <summary>Whether the cell of an item can be used.</summary>
    public bool IsEnabledFor(object item) => _isEnabledSelector?.Invoke(item) != false;

    /// <summary>Whether the user can change the value of an item.</summary>
    public bool CanEdit(object item)
        => !IsReadOnly && IsEnabledFor(item) && (Kind == TreeDataGridColumnKind.Template ? HasEditor : HasCells && _accessor?.CanWrite(item) == true);

    /// <summary>For a template: whether there is one for editing.</summary>
    internal bool HasEditor { get; set; }

    internal void SetValue(object item, object? value)
        => (_accessor ?? throw new InvalidOperationException("The column has no accessor.")).SetValue(item, value, Culture);
}
