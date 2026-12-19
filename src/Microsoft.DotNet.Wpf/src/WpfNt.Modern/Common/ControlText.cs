// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The built-in (English) texts of the modern controls. <see cref="Get(string, string)"/> returns the override set on
/// the control, or the default text registered under <c>key</c>. Each control group registers its texts in its own
/// partial file (<c>Common/ControlText.&lt;Group&gt;.cs</c>) with <see cref="Register"/>.
/// </summary>
internal static partial class ControlText
{
    // Not initialized inline: the registrations of the partial files run in the same type initializer, in any order.
    private static ConcurrentDictionary<string, string> s_texts;

    internal static string Get(string key, string value) => value ?? (s_texts is not null && s_texts.TryGetValue(key, out string text) ? text : key);

    private static bool Register(params (string Key, string Value)[] texts)
    {
        s_texts ??= new(StringComparer.Ordinal);
        foreach ((string key, string value) in texts)
        {
            s_texts[key] = value;
        }

        return true;
    }
}
