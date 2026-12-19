// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

// Spike S1: load WPF libraries built against Microsoft's WPF (their references bind to WPF NT's assemblies, which
// keep Microsoft's identities), then create every public DependencyObject type with a parameterless constructor.
//
//   BinaryCompat <directory with the library DLLs>...
var outcomes = new Dictionary<string, int>();
var examples = new Dictionary<string, string>();
int created = 0, total = 0;

AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string name = new AssemblyName(e.Name).Name + ".dll";
    string? path = args.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
    return path is null ? null : Assembly.LoadFrom(path);
};

foreach (string directory in args)
{
    foreach (string file in Directory.GetFiles(directory, "*.dll"))
    {
        Assembly assembly = Assembly.LoadFrom(file);
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            Console.WriteLine($"{Path.GetFileName(file)}: type load failures: {e.LoaderExceptions.First()?.Message}");
            types = e.Types.Where(t => t is not null).ToArray()!;
        }

        foreach (Type type in types.Where(t => t.IsPublic && !t.IsAbstract && typeof(DependencyObject).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            total++;
            string outcome;
            try
            {
                Activator.CreateInstance(type);
                created++;
                outcome = "created";
            }
            catch (Exception e)
            {
                Exception root = e;
                while (root.InnerException is not null)
                {
                    root = root.InnerException;
                }

                outcome = root.GetType().Name + ": " + Shorten(root.Message);
                examples.TryAdd(outcome, type.FullName!);
            }

            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }
    }
}

Console.WriteLine($"{created} of {total} DependencyObject types created");
foreach ((string outcome, int count) in outcomes.OrderByDescending(o => o.Value))
{
    Console.WriteLine($"{count,5}  {outcome}" + (examples.TryGetValue(outcome, out string? example) ? $"  (e.g. {example})" : ""));
}

static string Shorten(string message)
{
    message = message.Split('\n')[0];
    return message.Length > 110 ? message[..110] + "…" : message;
}
