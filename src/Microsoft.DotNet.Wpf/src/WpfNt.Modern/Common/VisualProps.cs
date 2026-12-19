// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Registration helpers for the dependency properties of the visual modern controls: a default value, metadata
/// options (render/measure), a typed change callback and an optional validation (enums are validated by default).
/// </summary>
internal static class VisualProps
{
    internal const FrameworkPropertyMetadataOptions None = FrameworkPropertyMetadataOptions.None;
    internal const FrameworkPropertyMetadataOptions Render = FrameworkPropertyMetadataOptions.AffectsRender;
    internal const FrameworkPropertyMetadataOptions Measure = FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure;

    /// <summary>Registers a dependency property of <typeparamref name="TOwner"/>.</summary>
    internal static DependencyProperty Register<TOwner, T>(string name, T defaultValue, FrameworkPropertyMetadataOptions options = Render,
        Action<TOwner, T, T> changed = null, Func<T, bool> validate = null, Func<TOwner, T, T> coerce = null, bool bindsTwoWay = false)
        where TOwner : DependencyObject
    {
        if (bindsTwoWay)
        {
            options |= FrameworkPropertyMetadataOptions.BindsTwoWayByDefault;
        }

        var metadata = new FrameworkPropertyMetadata(defaultValue, options,
            changed is null ? null : (d, e) => changed((TOwner)d, (T)e.OldValue, (T)e.NewValue),
            coerce is null ? null : (d, v) => coerce((TOwner)d, (T)v));
        ValidateValueCallback validation = null;
        if (validate is not null)
        {
            validation = v => v is T t ? validate(t) : v is null && default(T) is null;
        }
        else if (typeof(T).IsEnum)
        {
            validation = v => v is T && Enum.IsDefined(typeof(T), v);
        }

        return DependencyProperty.Register(name, typeof(T), typeof(TOwner), metadata, validation);
    }

    /// <summary>Throws <see cref="InvalidEnumArgumentException"/> when <paramref name="value"/> is not a defined value.</summary>
    internal static void ValidateEnum<T>(T value, string name = "value") where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new InvalidEnumArgumentException(name, Convert.ToInt32(value, Globalization.CultureInfo.InvariantCulture), typeof(T));
        }
    }
}
