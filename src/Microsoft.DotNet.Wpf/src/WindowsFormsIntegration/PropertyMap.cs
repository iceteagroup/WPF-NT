// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Generic;

namespace System.Windows.Forms.Integration;

/// <summary>Translates the value of a property of a host to the hosted side.</summary>
/// <param name="host">The host (<see cref="WindowsFormsHost"/> or <see cref="ElementHost"/>).</param>
/// <param name="propertyName">The name of the property that changed.</param>
/// <param name="value">Its new value.</param>
public delegate void PropertyTranslator(object host, string propertyName, object value);

/// <summary>
/// The properties of a host that are translated to the hosted content, as in the Windows WindowsFormsIntegration:
/// a name to <see cref="PropertyTranslator"/> map applied when a mapped property changes. Applications add, replace or
/// remove translators; <see cref="Reset"/> restores the default one.
/// </summary>
public class PropertyMap
{
    private readonly Dictionary<string, PropertyTranslator> _map = new();
    private readonly Dictionary<string, PropertyTranslator> _defaults = new();

    public PropertyMap()
    {
    }

    public PropertyMap(object source) => SourceObject = source;

    /// <summary>The host whose properties are mapped.</summary>
    protected object? SourceObject { get; }

    /// <summary>The default translators (restored by <see cref="Reset"/> and <see cref="ResetAll"/>).</summary>
    protected Dictionary<string, PropertyTranslator> DefaultTranslators => _defaults;

    public PropertyTranslator? this[string propertyName]
    {
        get => _map.TryGetValue(propertyName, out PropertyTranslator? t) ? t : null;
        set
        {
            ArgumentNullException.ThrowIfNull(propertyName);
            if (value is null)
            {
                Remove(propertyName);
            }
            else
            {
                _map[propertyName] = value;
                Apply(propertyName);
            }
        }
    }

    public ICollection Keys => _map.Keys;

    public ICollection Values => _map.Values;

    /// <summary>Raised when a translator throws. Set <see cref="IntegrationExceptionEventArgs.ThrowException"/> to rethrow.</summary>
    public event EventHandler<PropertyMappingExceptionEventArgs>? PropertyMappingError;

    public void Add(string propertyName, PropertyTranslator translator)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        ArgumentNullException.ThrowIfNull(translator);
        if (_map.ContainsKey(propertyName))
        {
            throw new ArgumentException($"The property '{propertyName}' is already mapped.", nameof(propertyName));
        }

        _map.Add(propertyName, translator);
        Apply(propertyName);
    }

    /// <summary>Registers a default translator (mapped and restored by <see cref="Reset"/>), without applying it.</summary>
    protected void AddDefault(string propertyName, PropertyTranslator translator)
    {
        _defaults[propertyName] = translator;
        _map[propertyName] = translator;
    }

    public bool Contains(string propertyName) => _map.ContainsKey(propertyName);

    public void Remove(string propertyName) => _map.Remove(propertyName);

    public void Clear() => _map.Clear();

    /// <summary>Restores the default translator of <paramref name="propertyName"/> (or removes it if there is none).</summary>
    public void Reset(string propertyName)
    {
        if (_defaults.TryGetValue(propertyName, out PropertyTranslator? t))
        {
            _map[propertyName] = t;
            Apply(propertyName);
        }
        else
        {
            _map.Remove(propertyName);
        }
    }

    /// <summary>Restores all the default translators.</summary>
    public void ResetAll()
    {
        _map.Clear();
        foreach (KeyValuePair<string, PropertyTranslator> pair in _defaults)
        {
            _map[pair.Key] = pair.Value;
        }

        ApplyAll();
    }

    /// <summary>Runs the translator of <paramref name="propertyName"/> with the current value of the property.</summary>
    public void Apply(string propertyName)
    {
        if (_map.ContainsKey(propertyName) && SourceObject is not null && TryGetValue(propertyName, out object? value))
        {
            OnPropertyChanged(SourceObject, propertyName, value);
        }
    }

    /// <summary>Runs every translator.</summary>
    public void ApplyAll()
    {
        foreach (string name in new List<string>(_map.Keys))
        {
            Apply(name);
        }
    }

    /// <summary>Reads the current value of a mapped property of the source (public instance property).</summary>
    protected virtual bool TryGetValue(string propertyName, out object? value)
    {
        value = null;
        Reflection.PropertyInfo? property = SourceObject?.GetType().GetProperty(propertyName);
        if (property is null || !property.CanRead)
        {
            return false;
        }

        value = property.GetValue(SourceObject);
        return true;
    }

    /// <summary>Calls the translator of <paramref name="propertyName"/>, reporting its exceptions.</summary>
    internal void OnPropertyChanged(object host, string propertyName, object? value)
    {
        if (!_map.TryGetValue(propertyName, out PropertyTranslator? translator))
        {
            return;
        }

        try
        {
            translator(host, propertyName, value!);
        }
        catch (Exception e)
        {
            var args = new PropertyMappingExceptionEventArgs(e, propertyName, value!);
            PropertyMappingError?.Invoke(SourceObject, args);
            if (args.ThrowException)
            {
                throw;
            }
        }
    }
}

/// <summary>An exception raised by the integration layer.</summary>
public class IntegrationExceptionEventArgs : EventArgs
{
    public IntegrationExceptionEventArgs(bool throwException, Exception exception)
    {
        ThrowException = throwException;
        Exception = exception;
    }

    public Exception Exception { get; }

    /// <summary>Whether the exception is rethrown after the event.</summary>
    public bool ThrowException { get; set; }
}

/// <summary>An exception thrown by a <see cref="PropertyTranslator"/>.</summary>
public class PropertyMappingExceptionEventArgs : IntegrationExceptionEventArgs
{
    public PropertyMappingExceptionEventArgs(Exception exception, string propertyName, object propertyValue)
        : base(false, exception)
    {
        PropertyName = propertyName;
        PropertyValue = propertyValue;
    }

    public string PropertyName { get; }

    public object PropertyValue { get; }
}

/// <summary>An exception thrown while laying out the hosted content.</summary>
public class LayoutExceptionEventArgs : IntegrationExceptionEventArgs
{
    public LayoutExceptionEventArgs(Exception exception)
        : base(false, exception)
    {
    }
}

/// <summary>Data of the ChildChanged events.</summary>
public class ChildChangedEventArgs : EventArgs
{
    public ChildChangedEventArgs(object? previousChild) => PreviousChild = previousChild;

    public object? PreviousChild { get; }
}
