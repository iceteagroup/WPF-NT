// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Resources;

namespace System.Windows.Controls.Suite;

/// <summary>The built-in texts of the Suite: Resources/Suite.resx and its translations, in the current UI culture.</summary>
internal static class SuiteText
{
    private static readonly ResourceManager s_resources = new("System.Windows.Controls.Suite.Resources.Suite", typeof(SuiteText).Assembly);

    internal static string Get(string name) => s_resources.GetString(name, CultureInfo.CurrentUICulture) ?? name;

    internal static string Format(string name, params object?[] values) => string.Format(CultureInfo.CurrentCulture, Get(name), values);
}
