// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace System.Windows.Controls.Modern;

/// <summary>The Motion shorthand (CSS <c>animation</c> and <c>transition</c> values): tokens, times, formatting.</summary>
internal static class MotionShorthand
{
    /// <summary>Parses <c>name duration easing delay iterations direction fill</c> (any order, as CSS).</summary>
    internal static MotionAnimation Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("An empty Motion animation.");
        }

        string name = null;
        TimeSpan? duration = null, delay = null;
        MotionEasing easing = null;
        double? iterations = null;
        MotionDirection? direction = null;
        MotionFill? fill = null;
        foreach (string token in Tokens(text))
        {
            string t = token.ToLowerInvariant();
            if (TryParseTime(t, out TimeSpan time))
            {
                if (duration is null)
                {
                    duration = time;
                }
                else if (delay is null)
                {
                    delay = time;
                }
                else
                {
                    throw new FormatException($"'{text}': more than two times.");
                }
            }
            else if (t is "infinite" or "forever")
            {
                iterations = double.PositiveInfinity;
            }
            else if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double count) && count > 0 && !double.IsNaN(count))
            {
                iterations = count;
            }
            else if (t is "normal" or "reverse" or "alternate" or "alternate-reverse")
            {
                direction = t switch
                {
                    "reverse" => MotionDirection.Reverse,
                    "alternate" => MotionDirection.Alternate,
                    "alternate-reverse" => MotionDirection.AlternateReverse,
                    _ => MotionDirection.Normal,
                };
            }
            else if (t is "none" or "forwards" or "backwards" or "both")
            {
                fill = t switch
                {
                    "forwards" => MotionFill.Forwards,
                    "backwards" => MotionFill.Backwards,
                    "both" => MotionFill.Both,
                    _ => MotionFill.None,
                };
            }
            else if (MotionEasing.TryParse(t, out MotionEasing e))
            {
                easing = e;
            }
            else if (name is null)
            {
                name = t;
            }
            else
            {
                throw new FormatException($"'{text}': '{token}' is not a time, easing, iteration count, direction or fill.");
            }
        }

        if (name is null)
        {
            throw new FormatException($"'{text}': no animation name (a Motion preset such as fade-in).");
        }

        if (!MotionPresets.TryGet(name, out MotionAnimation preset))
        {
            throw new FormatException($"'{text}': '{name}' is not a Motion preset.");
        }

        return preset.With(duration, easing, delay, iterations, direction, fill);
    }

    /// <summary>Splits on white space outside parentheses (<c>cubic-bezier(.2, .9, .3, 1.4)</c> is one token).</summary>
    internal static List<string> Tokens(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        int depth = 0;
        foreach (char c in text)
        {
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = Math.Max(0, depth - 1);
            }

            if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else if (!char.IsWhiteSpace(c))
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    /// <summary>Parses a CSS time: <c>400ms</c>, <c>1s</c>, <c>.5s</c>.</summary>
    internal static bool TryParseTime(string token, out TimeSpan time)
    {
        time = default;
        string number;
        double scale;
        if (token.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
        {
            number = token[..^2];
            scale = 1;
        }
        else if (token.EndsWith('s') || token.EndsWith('S'))
        {
            number = token[..^1];
            scale = 1000;
        }
        else
        {
            return false;
        }

        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value < 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            return false;
        }

        time = TimeSpan.FromMilliseconds(value * scale);
        return true;
    }

    internal static string FormatTime(TimeSpan time) =>
        time.TotalMilliseconds % 1000 == 0 && time.TotalMilliseconds > 0
            ? (time.TotalMilliseconds / 1000).ToString(CultureInfo.InvariantCulture) + "s"
            : time.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + "ms";

    /// <summary>Formats an animation as the shorthand (keyframes of an unnamed animation are not part of it).</summary>
    internal static string Format(MotionAnimation animation)
    {
        var parts = new List<string> { animation.Name ?? "(keyframes)", FormatTime(animation.Duration), animation.Easing?.ToString() ?? "ease" };
        if (animation.Delay > TimeSpan.Zero)
        {
            parts.Add(FormatTime(animation.Delay));
        }

        if (animation.Iterations != 1)
        {
            parts.Add(animation.IsInfinite ? "infinite" : animation.Iterations.ToString(CultureInfo.InvariantCulture));
        }

        if (animation.Direction != MotionDirection.Normal)
        {
            parts.Add(animation.Direction switch
            {
                MotionDirection.Reverse => "reverse",
                MotionDirection.Alternate => "alternate",
                _ => "alternate-reverse",
            });
        }

        if (animation.Fill != MotionFill.None)
        {
            parts.Add(animation.Fill.ToString().ToLowerInvariant());
        }

        return string.Join(" ", parts);
    }
}
