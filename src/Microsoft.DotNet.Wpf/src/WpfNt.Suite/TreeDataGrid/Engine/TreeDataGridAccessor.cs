// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>
///  Reads a value of an item, and writes it: with a property path (<c>Category.Name</c>, <c>[Key]</c>) or with functions of the
///  application.
/// </summary>
public sealed class TreeDataGridAccessor
{
    private static readonly ConcurrentDictionary<string, TreeDataGridAccessor> s_paths = new();
    private static readonly ConcurrentDictionary<(Type Type, string Name), PropertyInfo?> s_properties = new();

    private readonly string[]? _segments;
    private readonly Func<object, object?>? _get;
    private readonly Action<object, object?>? _set;
    private readonly Type? _type;

    private TreeDataGridAccessor(string path)
    {
        Path = path;
        _segments = Split(path);
    }

    private TreeDataGridAccessor(Func<object, object?> get, Action<object, object?>? set, Type? type, string? path)
        => (_get, _set, _type, Path) = (get, set, type, path);

    /// <summary>The property path, null for functions whose path isn't known.</summary>
    public string? Path { get; }

    /// <summary>The properties on the way whose changes matter.</summary>
    internal string[] Segments => _segments ?? (Path is null ? [] : Split(Path));

    /// <summary>The accessor of a property path.</summary>
    public static TreeDataGridAccessor FromPath(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return s_paths.GetOrAdd(path, static p => new TreeDataGridAccessor(p));
    }

    /// <summary>An accessor of functions.</summary>
    /// <param name="get">Reads the value.</param>
    /// <param name="set">Writes it, null when it can't be written.</param>
    /// <param name="path">The property that it reads: its changes are followed, and rows are ordered by it.</param>
    public static TreeDataGridAccessor FromDelegate<TItem, TValue>(Func<TItem, TValue> get, Action<TItem, TValue>? set = null, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(get);
        return new TreeDataGridAccessor(i => get((TItem)i), set is null ? null : (i, v) => set((TItem)i, (TValue)v!), typeof(TValue), path);
    }

    /// <summary>An accessor of an expression, <c>x => x.Category.Name</c>. When something on the way is null, the value is null.</summary>
    public static TreeDataGridAccessor FromExpression<TItem, TValue>(Expression<Func<TItem, TValue>> get, Action<TItem, TValue>? set = null)
    {
        ArgumentNullException.ThrowIfNull(get);
        string? path = PathOf(get.Body);
        Func<TItem, TValue> read = get.Compile();
        bool nested = path?.Contains('.') == true;
        return new TreeDataGridAccessor(
            i =>
            {
                try
                {
                    return read((TItem)i);
                }
                catch (NullReferenceException) when (nested)
                {
                    return null;
                }
            },
            set is null ? null : (i, v) => set((TItem)i, (TValue)v!), typeof(TValue), path);
    }

    private static string? PathOf(System.Linq.Expressions.Expression body)
    {
        List<string> names = [];
        for (System.Linq.Expressions.Expression? e = body; ;)
        {
            switch (e)
            {
                case UnaryExpression { NodeType: ExpressionType.Convert } convert:
                    e = convert.Operand;
                    break;
                case MemberExpression member:
                    names.Add(member.Member.Name);
                    e = member.Expression;
                    break;
                case ParameterExpression when names.Count > 0:
                    names.Reverse();
                    return string.Join('.', names);
                default:
                    return null;
            }
        }
    }

    private static string[] Split(string path)
    {
        List<string> parts = [];
        int start = 0;
        for (int i = 0; i <= path.Length; i++)
        {
            if (i == path.Length || path[i] is '.' or '[')
            {
                if (i > start)
                {
                    parts.Add(path[start..i]);
                }

                start = i + 1;
                if (i < path.Length && path[i] == '[')
                {
                    int end = path.IndexOf(']', i);
                    if (end < 0)
                    {
                        throw new FormatException($"'{path}' is no property path.");
                    }

                    parts.Add(path[i..(end + 1)]);
                    i = end;
                    start = end + 1;
                }
            }
        }

        return [.. parts];
    }

    /// <summary>Reads the value. Something that isn't there gives null.</summary>
    public object? GetValue(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_get is not null)
        {
            return _get(item);
        }

        object? value = item;
        foreach (string segment in _segments!)
        {
            if (value is null)
            {
                return null;
            }

            value = Read(value, segment);
        }

        return value is DBNull ? null : value;
    }

    /// <summary>Whether the value of an item can be written.</summary>
    public bool CanWrite(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_get is not null)
        {
            return _set is not null;
        }

        return OwnerOf(item) is { } owner && CanWrite(owner, _segments![^1]);
    }

    /// <summary>The type of the value.</summary>
    public Type? GetValueType(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_get is not null)
        {
            return _type;
        }

        if (OwnerOf(item) is not { } owner)
        {
            return null;
        }

        string name = _segments![^1];
        return owner is ICustomTypeDescriptor described
            ? Described(described, name)?.PropertyType
            : name[0] == '[' ? Read(owner, name)?.GetType() ?? typeof(object) : Property(owner.GetType(), name)?.PropertyType;
    }

    /// <summary>Writes a value, changing its type when that is needed: a text becomes a number, an empty one null.</summary>
    /// <exception cref="FormatException">The text can't become a value.</exception>
    public void SetValue(object item, object? value, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!CanWrite(item))
        {
            throw new InvalidOperationException($"'{Path}' can't be written.");
        }

        value = Change(value, GetValueType(item) ?? typeof(object), culture ?? CultureInfo.CurrentCulture);
        if (_set is not null)
        {
            _set(item, value);
            return;
        }

        object owner = OwnerOf(item)!;
        string name = _segments![^1];
        if (owner is ICustomTypeDescriptor described)
        {
            PropertyDescriptor property = Described(described, name)!;
            property.SetValue(owner, value ?? (property.PropertyType.IsValueType || owner.GetType().FullName == "System.Data.DataRowView" ? DBNull.Value : null));
        }
        else if (name[0] == '[')
        {
            WriteIndexed(owner, name[1..^1], value);
        }
        else
        {
            try
            {
                Property(owner.GetType(), name)!.SetValue(owner, value);
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                // What the application's setter says.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException);
            }
        }
    }

    /// <summary>A value in another type.</summary>
    internal static object? Change(object? value, Type type, CultureInfo culture)
    {
        Type target = Nullable.GetUnderlyingType(type) ?? type;
        if (value is null || value is DBNull)
        {
            return type.IsValueType && target == type ? throw new FormatException(null, new ArgumentNullException(nameof(value))) : null;
        }

        if (target.IsInstanceOfType(value))
        {
            return value;
        }

        if (value is string text)
        {
            if (text.Length == 0 && (target != type || !type.IsValueType))
            {
                return null;
            }

            if (Grouped(text, culture) is { } number && Type.GetTypeCode(target) is >= TypeCode.SByte and <= TypeCode.Decimal && !target.IsEnum
                && (Type.GetTypeCode(target) >= TypeCode.Single || number == decimal.Truncate(number)))
            {
                return Convert(() => System.Convert.ChangeType(number, target, culture));
            }

            return TypeDescriptor.GetConverter(target) is { } converter && converter.CanConvertFrom(typeof(string))
                ? Convert(() => converter.ConvertFrom(null, culture, text.Trim()))
                : throw new FormatException();
        }

        return target.IsEnum ? Enum.ToObject(target, value) : target == typeof(string) ? System.Convert.ToString(value, culture) : Convert(() => System.Convert.ChangeType(value, target, culture));
    }

    /// <summary>
    ///  A number as it is shown: with its thousands apart and a currency. Only when they are where the culture has them: 1,5
    ///  doesn't become 15 because somebody is used to another comma.
    /// </summary>
    private static decimal? Grouped(string text, CultureInfo culture)
    {
        NumberFormatInfo format = culture.NumberFormat;
        text = text.Replace(format.CurrencySymbol, string.Empty, StringComparison.Ordinal).Trim();
        if (!decimal.TryParse(text, NumberStyles.Number, culture, out decimal number))
        {
            return null;
        }

        int point = text.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal);
        int places = point < 0 ? 0 : text.Length - point - format.NumberDecimalSeparator.Length;
        return places <= 28 && number.ToString("N" + places, culture) == text ? number : null;
    }

    private static object? Convert(Func<object?> convert)
    {
        try
        {
            return convert();
        }
        catch (Exception e) when (e is not FormatException and not OutOfMemoryException)
        {
            // The converters throw ArgumentException and others around the real one.
            throw new FormatException((e.InnerException ?? e).Message, e);
        }
    }

    private object? OwnerOf(object item)
    {
        object? owner = item;
        foreach (string segment in _segments.AsSpan(0, _segments!.Length - 1))
        {
            if (owner is null)
            {
                return null;
            }

            owner = Read(owner, segment);
        }

        return owner;
    }

    private static PropertyDescriptor? Described(ICustomTypeDescriptor item, string name)
        => item.GetProperties().Find(name[0] == '[' ? name[1..^1] : name, ignoreCase: true);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "An application that is trimmed keeps the properties that it binds, or uses functions.")]
    private static PropertyInfo? Property(Type type, string name) => s_properties.GetOrAdd((type, name), static k =>
    {
        // The one of the most derived type, when a class hides one of its base.
        for (Type? t = k.Type; t is not null; t = t.BaseType)
        {
            if (t.GetProperty(k.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } found && found.GetIndexParameters().Length == 0)
            {
                return found;
            }
        }

        return k.Type.GetInterfaces().Select(i => i.GetProperty(k.Name)).FirstOrDefault(p => p is not null);
    });

    internal static object? Read(object owner, string name)
    {
        if (owner is ICustomTypeDescriptor described && Described(described, name) is { } property)
        {
            return property.GetValue(owner);
        }

        if (name[0] != '[')
        {
            return Property(owner.GetType(), name)?.GetValue(owner);
        }

        string key = name[1..^1];
        switch (owner)
        {
            case IDictionary map:
                return map.Contains(key) ? map[key] : int.TryParse(key, out int number) && map.Contains(number) ? map[number] : null;
            case IList list when int.TryParse(key, out int index):
                return index >= 0 && index < list.Count ? list[index] : null;
        }

        try
        {
            return Indexer(owner.GetType(), key, out object? argument)?.GetValue(owner, [argument]);
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }

    private static bool CanWrite(object owner, string name) => owner switch
    {
        ICustomTypeDescriptor described => Described(described, name) is { IsReadOnly: false },
        IDictionary map when name[0] == '[' => !map.IsReadOnly,
        IList list when name[0] == '[' => !list.IsReadOnly,
        _ => (name[0] == '[' ? Indexer(owner.GetType(), name[1..^1], out _) : Property(owner.GetType(), name)) is { SetMethod.IsPublic: true },
    };

    private static void WriteIndexed(object owner, string key, object? value)
    {
        switch (owner)
        {
            case IDictionary map:
                map[key] = value;
                break;
            case IList list:
                list[int.Parse(key, CultureInfo.InvariantCulture)] = value;
                break;
            default:
                Indexer(owner.GetType(), key, out object? argument)!.SetValue(owner, value, [argument]);
                break;
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "An application that is trimmed keeps the properties that it binds, or uses functions.")]
    private static PropertyInfo? Indexer(Type type, string key, out object? argument)
    {
        argument = null;
        foreach (PropertyInfo property in type.GetProperties())
        {
            ParameterInfo[] parameters = property.GetIndexParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(string))
            {
                argument = key;
                return property;
            }

            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(int) && int.TryParse(key, out int index))
            {
                argument = index;
                return property;
            }
        }

        return null;
    }
}
