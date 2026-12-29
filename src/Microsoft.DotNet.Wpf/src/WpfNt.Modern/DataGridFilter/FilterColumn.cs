// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Reads one column of the rows: the value of its member and the text that its cells show. Has no reference to the grid
/// or the column, since the filter that a collection view keeps would hold them in memory.
/// </summary>
internal sealed class FilterReader
{
    private readonly string[] _path;
    private readonly PropertyDescriptor[] _properties;
    private readonly Type[] _types;
    private readonly IValueConverter _converter;
    private readonly object _parameter;
    private readonly CultureInfo _culture;
    private readonly string _format;
    private readonly Dictionary<object, string> _lookup;

    private FilterReader(string member, Binding binding, CultureInfo culture, Dictionary<object, string> lookup)
    {
        Member = member;
        _path = member.Split('.');
        _properties = new PropertyDescriptor[_path.Length];
        _types = new Type[_path.Length];
        _converter = binding?.Converter;
        _parameter = binding?.ConverterParameter;
        _culture = binding?.ConverterCulture ?? culture;
        _format = binding?.StringFormat;
        _lookup = lookup;
    }

    internal string Member { get; }

    /// <summary>How the values compare. A converter or a lookup shows texts, whatever is behind them.</summary>
    internal FilterKind Kind { get; private set; }

    /// <summary>The culture that the cells show their values in, and that conditions are read in.</summary>
    internal CultureInfo Culture => _culture;

    /// <summary>The type of the member, as far as it is known.</summary>
    internal Type Type { get; private set; }

    /// <summary>The binding's string format, or null.</summary>
    internal string Format => _format;

    /// <summary>Whether the text shown is the value's own, so an expression of the data source can find it.</summary>
    internal bool IsPlain => _converter is null && _lookup is null;

    /// <summary>The reader of a column, or null when it can't be filtered: it has no member, or shows no text or value.</summary>
    internal static FilterReader Create(DataGrid grid, DataGridColumn column, Func<IEnumerable> items)
    {
        return MemberOf(column) is { } member ? Create(grid, column, member, items) : null;
    }

    /// <summary>The reader of a member, with the converter and format of its column if it has one.</summary>
    internal static FilterReader Create(DataGrid grid, DataGridColumn column, string member, Func<IEnumerable> items)
    {
        Binding binding = BindingOf(column);
        // A member of its own (FilterMember) is not what the binding converts and formats.
        if (binding is not null && Plain(binding.Path?.Path) != member)
        {
            binding = null;
        }

        // Bindings format in the grid's language, whatever the user's culture is; what is typed is read the same way.
        CultureInfo culture = grid.Language.GetSpecificCulture();
        var reader = new FilterReader(member, binding, culture, Lookup(column as DataGridComboBoxColumn));
        Type type = null;
        foreach (object item in items())
        {
            if (item is null || item == CollectionView.NewItemPlaceholder)
            {
                continue;
            }

            type = reader.TypeOf(item);
            if (type is not null && type != typeof(object))
            {
                break;
            }
        }

        if (type is not null && type != typeof(string) && !typeof(IFormattable).IsAssignableFrom(type) && typeof(IEnumerable).IsAssignableFrom(type))
        {
            return null;
        }

        reader.Type = type;
        reader.Kind = reader.IsPlain ? FilterValues.KindOf(type) : FilterKind.Text;
        return reader;
    }

    /// <summary>The member that a column filters: its own setting, or what it is bound to.</summary>
    internal static string MemberOf(DataGridColumn column)
    {
        string member = DataGridFilter.GetFilterMember(column);
        if (string.IsNullOrEmpty(member))
        {
            member = BindingOf(column)?.Path?.Path;
        }

        if (string.IsNullOrEmpty(member))
        {
            member = column.SortMemberPath;
        }

        // Indexers and attached properties are not read.
        member = Plain(member);
        return string.IsNullOrEmpty(member) || member.AsSpan().ContainsAny('[', '(', '/') ? null : member;
    }

    /// <summary>A DataView's "[Unit price]" is the name of a column.</summary>
    private static string Plain(string path) => path is ['[', .., ']'] ? path[1..^1] : path;

    private static Binding BindingOf(DataGridColumn column) => column switch
    {
        DataGridBoundColumn bound => bound.Binding as Binding,
        DataGridComboBoxColumn combo => (combo.SelectedValueBinding ?? combo.SelectedItemBinding ?? combo.TextBinding) as Binding,
        _ => null,
    };

    /// <summary>The texts that a combo box column shows for its values.</summary>
    private static Dictionary<object, string> Lookup(DataGridComboBoxColumn column)
    {
        if (column?.ItemsSource is null || string.IsNullOrEmpty(column.DisplayMemberPath))
        {
            return null;
        }

        string valuePath = column.SelectedValueBinding is null ? null : column.SelectedValuePath;
        var lookup = new Dictionary<object, string>();
        foreach (object item in column.ItemsSource)
        {
            if ((string.IsNullOrEmpty(valuePath) ? item : GridVisualData.Member(item, valuePath)) is { } value)
            {
                lookup.TryAdd(value, GridVisualData.Text(GridVisualData.Member(item, column.DisplayMemberPath)));
            }
        }

        return lookup;
    }

    /// <summary>The value of the member of an item; null for DBNull.</summary>
    internal object Value(object item)
    {
        object value = item;
        for (int i = 0; i < _path.Length; i++)
        {
            switch (value)
            {
                case null or DBNull:
                    return null;
                case IDictionary dictionary:
                    value = dictionary.Contains(_path[i]) ? dictionary[_path[i]] : null;
                    continue;
                default:
                    value = Property(value, i)?.GetValue(value);
                    break;
            }
        }

        return value == DBNull.Value ? null : value;
    }

    /// <summary>The text of a value as the cells show it.</summary>
    internal string Display(object value)
    {
        if (value is string text && _converter is null && _format is null && _lookup is null)
        {
            return text;
        }

        if (_converter is not null)
        {
            value = _converter.Convert(value, typeof(string), _parameter, _culture);
        }

        if (value is null || value == DBNull.Value || value == DependencyProperty.UnsetValue)
        {
            return "";
        }

        if (_lookup is not null)
        {
            return _lookup.GetValueOrDefault(value, "");
        }

        if (!string.IsNullOrEmpty(_format))
        {
            try
            {
                return _format.Contains('{') ? string.Format(_culture, _format, value) : value is IFormattable f ? f.ToString(_format, _culture) : value.ToString();
            }
            catch (FormatException)
            {
            }
        }

        return Convert.ToString(value, _culture) ?? "";
    }

    /// <summary>The text of a key of the list of values: a date without its time.</summary>
    internal string DisplayKey(object key, object value) => key is null ? null
        : key is DateOnly date && value is not DateOnly && (string.IsNullOrEmpty(_format) || value is DateTime { TimeOfDay.Ticks: not 0 }) ? date.ToString("d", _culture)
        : Display(value);

    private PropertyDescriptor Property(object owner, int index)
    {
        Type type = owner.GetType();
        if (_types[index] == type)
        {
            return _properties[index];
        }

        // Rows of a DataView and other custom descriptors: the properties of the first row are those of all.
        PropertyDescriptorCollection all = owner is ICustomTypeDescriptor ? DataMembers.Of(owner) : DataMembers.OfType(type);
        PropertyDescriptor property = all.Find(_path[index], false) ?? all.Find(_path[index], true);
        (_types[index], _properties[index]) = (type, property);
        return property;
    }

    /// <summary>The declared type of the member; object or null when this item does not tell it.</summary>
    private Type TypeOf(object item)
    {
        object owner = item;
        for (int i = 0; i < _path.Length - 1 && owner is not null; i++)
        {
            owner = owner is IDictionary map ? (map.Contains(_path[i]) ? map[_path[i]] : null) : Property(owner, i)?.GetValue(owner);
        }

        if (owner is null or DBNull)
        {
            return null;
        }

        Type type = owner is IDictionary ? typeof(object) : Property(owner, _path.Length - 1)?.PropertyType;
        return type is null || type != typeof(object) ? type : Value(item)?.GetType();
    }
}

/// <summary>The filter that a collection view gets: the conditions, values and searched words at one moment.</summary>
internal sealed class FilterSnapshot
{
    private sealed record ColumnTest(FilterReader Reader, FilterCondition Condition, HashSet<object> Values, bool Blanks);

    private readonly ColumnTest[] _tests;
    private readonly FilterReader[] _searched;
    private readonly string[] _words;
    private readonly Predicate<object> _base;
    private readonly CompareInfo _compare = CultureInfo.CurrentCulture.CompareInfo;

    internal FilterSnapshot(IEnumerable<(FilterReader Reader, DataGridColumnFilter Filter)> filters, IEnumerable<FilterReader> searched, string search, Predicate<object> baseFilter)
    {
        _tests = [.. filters.Select(f => Test(f.Reader, f.Filter)).Where(t => t is not null)];
        _words = Words(search);
        _searched = _words.Length == 0 ? [] : [.. searched];
        _base = baseFilter;
    }

    /// <summary>Whether it hides nothing by itself.</summary>
    internal bool IsEmpty => _tests.Length == 0 && _words.Length == 0;

    /// <summary>The words of a search; "quoted text" is one.</summary>
    internal static string[] Words(string search)
    {
        var words = new List<string>();
        ReadOnlySpan<char> rest = (search ?? "").AsSpan().Trim();
        while (!rest.IsEmpty)
        {
            int end;
            if (rest[0] == '"' && (end = rest[1..].IndexOf('"')) >= 0)
            {
                Add(rest.Slice(1, end));
                rest = rest[(end + 2)..].TrimStart();
                continue;
            }

            end = rest.IndexOfAny(' ', '\t');
            Add(end < 0 ? rest : rest[..end]);
            rest = end < 0 ? default : rest[end..].TrimStart();
        }

        return [.. words];

        void Add(ReadOnlySpan<char> word)
        {
            if (!word.IsWhiteSpace())
            {
                words.Add(word.ToString());
            }
        }
    }

    internal bool Matches(object item)
    {
        if (_base is not null && !_base(item))
        {
            return false;
        }

        foreach (ColumnTest test in _tests)
        {
            object value = test.Reader.Value(item);
            if (test.Condition is not null && !test.Condition.Matches(value, test.Reader.Display))
            {
                return false;
            }

            if (test.Values is not null && !(FilterValues.Key(value) is { } key ? test.Values.Contains(key) : test.Blanks))
            {
                return false;
            }
        }

        if (_words.Length == 0)
        {
            return true;
        }

        Span<bool> found = _words.Length <= 64 ? stackalloc bool[_words.Length] : new bool[_words.Length];
        int left = _words.Length;
        foreach (FilterReader reader in _searched)
        {
            string text = reader.Display(reader.Value(item));
            for (int i = 0; i < _words.Length; i++)
            {
                if (!found[i] && FilterValues.Contains(text, _words[i], _compare))
                {
                    found[i] = true;
                    if (--left == 0)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static ColumnTest Test(FilterReader reader, DataGridColumnFilter filter)
    {
        FilterCondition condition = FilterCondition.Parse(filter.Condition, reader.Kind, reader.Culture);
        condition = condition is { IsValid: true } ? condition : null;
        if (filter.Values is null)
        {
            return condition is null ? null : new ColumnTest(reader, condition, null, false);
        }

        var values = new HashSet<object>(filter.Values.Select(FilterValues.Key).Where(k => k is not null));
        return new ColumnTest(reader, condition, values, filter.Values.Any(v => FilterValues.Key(v) is null));
    }
}
