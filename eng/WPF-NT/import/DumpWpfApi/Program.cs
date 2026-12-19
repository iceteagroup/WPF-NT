// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

// The assemblies whose types XAML names: WPF NT's, WPF NT's additional controls (the m: namespace).
string folder = args.Length == 1 ? args[0] : throw new ArgumentException("usage: DumpWpfApi <folder with WPF NT's assemblies>");
string[] xamlAssemblies = { "WindowsBase", "PresentationCore", "PresentationFramework", "WpfNt.Modern" };
var paths = Directory.GetFiles(folder, "*.dll").Concat(Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"))
    .GroupBy(Path.GetFileName).Select(g => g.First());
using var context = new MetadataLoadContext(new PathAssemblyResolver(paths), "System.Private.CoreLib");
var types = new SortedDictionary<string, object>(StringComparer.Ordinal);
foreach (string name in xamlAssemblies)
{
    string path = Path.Combine(folder, name + ".dll");
    if (!File.Exists(path))
    {
        continue;
    }

    foreach (Type type in SafeTypes(context.LoadFromAssemblyPath(path)).Where(t => t.IsPublic && t.IsClass))
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
        var properties = SafeList(() => type.GetProperties(all)).Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name);
        var events = SafeList(() => type.GetEvents(all)).Select(e => e.Name);
        // Attached properties: static GetX(DependencyObject or UIElement...) with a SetX, or a static XProperty field.
        var statics = SafeList(() => type.GetMethods(BindingFlags.Public | BindingFlags.Static)).Select(m => m.Name).ToHashSet();
        var attached = statics.Where(m => m.StartsWith("Get", StringComparison.Ordinal) && statics.Contains("Set" + m[3..])).Select(m => m[3..]);
        var routed = SafeList(() => type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
            .Where(f => f.Name.EndsWith("Event", StringComparison.Ordinal) && f.FieldType.Name == "RoutedEvent").Select(f => f.Name[..^5]);
        types[type.Name] = new
        {
            @namespace = type.Namespace,
            @base = Safe(() => type.BaseType?.Name),
            properties = properties.Distinct().OrderBy(p => p, StringComparer.Ordinal),
            events = events.Concat(routed).Distinct().OrderBy(e => e, StringComparer.Ordinal),
            attached = attached.Distinct().OrderBy(a => a, StringComparer.Ordinal),
        };
    }
}

Console.WriteLine(JsonSerializer.Serialize(new { types }, new JsonSerializerOptions { WriteIndented = true }));

static IEnumerable<Type> SafeTypes(Assembly assembly)
{
    try
    {
        return assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException e)
    {
        return e.Types.Where(t => t is not null)!;
    }
}

static T Safe<T>(Func<T> get)
{
    try
    {
        return get();
    }
    catch (Exception e) when (e is FileNotFoundException or TypeLoadException or NotSupportedException)
    {
        return default!;
    }
}

static IEnumerable<T> SafeList<T>(Func<IEnumerable<T>> get)
{
    try
    {
        return get().ToList();
    }
    catch (Exception e) when (e is FileNotFoundException or TypeLoadException or NotSupportedException)
    {
        return Array.Empty<T>();
    }
}
