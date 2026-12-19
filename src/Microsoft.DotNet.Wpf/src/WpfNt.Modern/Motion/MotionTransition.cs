// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

/// <summary>
/// A CSS transition of one property (<c>"Background 150ms ease-out 50ms"</c>): when the property's value changes, the
/// element shows it moving from the old value to the new one. Numbers, <c>Thickness</c>, <c>Point</c>, <c>Color</c> and
/// solid color brushes transition. <c>Width</c>/<c>Height</c> and other layout properties work but lay the element out
/// again on every frame (unlike Motion's transforms): keep them for small trees.
/// </summary>
public sealed class MotionTransition
{
    /// <summary>Creates a transition.</summary>
    public MotionTransition(string property, TimeSpan duration, MotionEasing easing = null, TimeSpan delay = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        Property = property.Trim();
        Duration = duration;
        Easing = easing ?? MotionEasing.Ease;
        Delay = delay;
    }

    /// <summary>Gets the property's name (<c>Opacity</c>, <c>Background</c>, <c>Margin</c>).</summary>
    public string Property { get; }

    /// <summary>Gets the duration.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Gets the easing (CSS default: ease).</summary>
    public MotionEasing Easing { get; }

    /// <summary>Gets the time the old value holds before the transition moves.</summary>
    public TimeSpan Delay { get; }

    /// <inheritdoc/>
    public override string ToString() =>
        Property + " " + MotionShorthand.FormatTime(Duration) + " " + Easing + (Delay > TimeSpan.Zero ? " " + MotionShorthand.FormatTime(Delay) : string.Empty);
}

/// <summary>
/// The transitions of an element (<see cref="Motion.TransitionProperty"/>), written in XAML as CSS's
/// <c>transition</c>: comma-separated <c>property duration [easing] [delay]</c>.
/// </summary>
[TypeConverter(typeof(MotionTransitionCollectionConverter))]
public sealed class MotionTransitionCollection : Collection<MotionTransition>
{
    /// <summary>Creates an empty collection.</summary>
    public MotionTransitionCollection()
    {
    }

    /// <summary>Creates a collection of transitions.</summary>
    public MotionTransitionCollection(IEnumerable<MotionTransition> transitions)
    {
        foreach (MotionTransition t in transitions)
        {
            Add(t);
        }
    }

    /// <summary>Parses <c>"Opacity 200ms ease-out, Background 150ms"</c> (duration 0 when missing, as CSS).</summary>
    public static MotionTransitionCollection Parse(string text)
    {
        var collection = new MotionTransitionCollection();
        if (string.IsNullOrWhiteSpace(text))
        {
            return collection;
        }

        foreach (string part in SplitTopLevel(text))
        {
            string property = null;
            TimeSpan? duration = null, delay = null;
            MotionEasing easing = null;
            foreach (string token in MotionShorthand.Tokens(part))
            {
                if (MotionShorthand.TryParseTime(token, out TimeSpan time))
                {
                    if (duration is null)
                    {
                        duration = time;
                    }
                    else
                    {
                        delay = time;
                    }
                }
                else if (MotionEasing.TryParse(token, out MotionEasing e))
                {
                    easing = e;
                }
                else if (property is null)
                {
                    property = token;
                }
                else
                {
                    throw new FormatException($"'{part}' is not a transition (property duration [easing] [delay]).");
                }
            }

            if (property is null)
            {
                throw new FormatException($"'{part}': no property.");
            }

            collection.Add(new MotionTransition(property, duration ?? TimeSpan.Zero, easing, delay ?? TimeSpan.Zero));
        }

        return collection;
    }

    /// <inheritdoc/>
    public override string ToString() => string.Join(", ", this);

    // Commas outside parentheses: cubic-bezier(.2, .9, .3, 1) keeps its commas.
    private static IEnumerable<string> SplitTopLevel(string text)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                if (text[start..i].Trim() is { Length: > 0 } part)
                {
                    yield return part;
                }

                start = i + 1;
            }
        }

        if (text[start..].Trim() is { Length: > 0 } last)
        {
            yield return last;
        }
    }
}

/// <summary>Converts CSS <c>transition</c> text to a <see cref="MotionTransitionCollection"/> (XAML).</summary>
public sealed class MotionTransitionCollectionConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) =>
        value is string s ? MotionTransitionCollection.Parse(s) : base.ConvertFrom(context, culture, value);

    /// <inheritdoc/>
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType) =>
        destinationType == typeof(string) && value is MotionTransitionCollection c ? c.ToString() : base.ConvertTo(context, culture, value, destinationType);
}
