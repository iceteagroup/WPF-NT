// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;

// Smoke test: create every public, non-abstract DependencyObject type with a parameterless constructor in
// WindowsBase, PresentationCore and PresentationFramework, and group the failures by their root cause.
//
//   CreateTypes [--verbose]
bool verbose = args.Contains("--verbose");
var assemblies = new[] { typeof(DependencyObject).Assembly, typeof(UIElement).Assembly, typeof(FrameworkElement).Assembly };
var outcomes = new Dictionary<string, List<string>>();
int created = 0, total = 0;

foreach (Type type in assemblies.SelectMany(a => a.GetExportedTypes())
    .Where(t => !t.IsAbstract && !t.ContainsGenericParameters && typeof(DependencyObject).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
    .OrderBy(t => t.FullName))
{
    total++;
    try
    {
        Activator.CreateInstance(type);
        created++;
    }
    catch (Exception e)
    {
        Exception root = e;
        while (root.InnerException is not null)
        {
            root = root.InnerException;
        }

        string frame = root.StackTrace?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("at ", StringComparison.Ordinal) && !l.Contains("System.Reflection", StringComparison.Ordinal)) ?? "";
        string key = $"{root.GetType().Name}: {Shorten(root.Message)} | {Shorten(frame)}";
        if (!outcomes.TryGetValue(key, out var types))
        {
            outcomes[key] = types = new List<string>();
        }

        types.Add(type.FullName!);
    }
}

Console.WriteLine($"{created} of {total} public DependencyObject types created");
foreach ((string outcome, List<string> types) in outcomes.OrderByDescending(o => o.Value.Count))
{
    Console.WriteLine($"{types.Count,5}  {outcome}  (e.g. {types[0]})");
    if (verbose)
    {
        foreach (string t in types)
        {
            Console.WriteLine("         " + t);
        }
    }
}

return created == total ? 0 : 1;

static string Shorten(string message)
{
    message = message.Split('\n')[0].Trim();
    return message.Length > 100 ? message[..100] + "…" : message;
}
