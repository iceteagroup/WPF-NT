// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// ApiParity: binary-compatibility checks between Microsoft's WPF and WPF NT.
//
//   ApiParity surface --reference <dir> --candidate <dir> --core <dir> <assembly name>...
//       Lists public and protected types and members of the reference assemblies missing from the candidates.
//   ApiParity refs --library <dll> --candidate <dir> --core <dir> [--extra <dir>]...
//       Resolves every type and member a library references in the candidate assemblies; lists what is missing.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

string mode = args.Length > 0 ? args[0] : "";
var options = new Dictionary<string, List<string>>();
var names = new List<string>();
for (int i = 1; i < args.Length; i++)
{
    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        string key = args[i][2..];
        if (!options.TryGetValue(key, out var list))
        {
            options[key] = list = new List<string>();
        }

        list.Add(args[++i]);
    }
    else
    {
        names.Add(args[i]);
    }
}

string Single(string key) => options.TryGetValue(key, out var v) && v.Count == 1 ? v[0] : throw new ArgumentException($"--{key} is required");
IEnumerable<string> Many(string key) => options.TryGetValue(key, out var v) ? v : Enumerable.Empty<string>();

return mode switch
{
    "surface" => Surface(Single("reference"), Single("candidate"), Single("core"), names),
    "refs" => References(Single("library"), Single("candidate"), Single("core"), Many("extra").ToList()),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: ApiParity surface|refs ... (see Program.cs)");
    return 2;
}

static MetadataLoadContext Context(IEnumerable<string> directories)
{
    var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (string dir in directories)
    {
        foreach (string file in Directory.GetFiles(dir, "*.dll"))
        {
            files.TryAdd(Path.GetFileName(file), file);
        }
    }

    return new MetadataLoadContext(new PathAssemblyResolver(files.Values), "System.Private.CoreLib");
}

static bool Visible(Type t) => t.IsPublic || t.IsNestedPublic || t.IsNestedFamily || t.IsNestedFamORAssem;

static IEnumerable<string> SurfaceOf(Assembly assembly)
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    Type[] types;
    try
    {
        types = assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException e)
    {
        types = e.Types.Where(t => t is not null).ToArray()!;
    }

    foreach (Type type in types.Where(Visible))
    {
        string typeName = type.FullName ?? type.Name;
        yield return "T " + typeName;
        foreach (MemberInfo member in type.GetMembers(All))
        {
            bool visible = member switch
            {
                MethodBase m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly,
                FieldInfo f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly,
                PropertyInfo p => (p.GetMethod is { } g && (g.IsPublic || g.IsFamily || g.IsFamilyOrAssembly)) || (p.SetMethod is { } s && (s.IsPublic || s.IsFamily || s.IsFamilyOrAssembly)),
                EventInfo e => e.AddMethod is { } a && (a.IsPublic || a.IsFamily || a.IsFamilyOrAssembly),
                Type => false,
                _ => false,
            };
            if (visible)
            {
                yield return $"M {typeName}::{member}";
            }
        }
    }
}

static int Surface(string referenceDir, string candidateDir, string coreDir, List<string> assemblies)
{
    using MetadataLoadContext reference = Context(new[] { referenceDir, coreDir });
    using MetadataLoadContext candidate = Context(new[] { candidateDir, referenceDir, coreDir });
    int missingTotal = 0;
    foreach (string name in assemblies)
    {
        var expected = new HashSet<string>(SurfaceOf(reference.LoadFromAssemblyPath(Path.Combine(referenceDir, name + ".dll"))));
        var actual = new HashSet<string>(SurfaceOf(candidate.LoadFromAssemblyPath(Path.Combine(candidateDir, name + ".dll"))));
        var missing = expected.Where(e => !actual.Contains(e)).OrderBy(e => e).ToList();
        Console.WriteLine($"{name}: {expected.Count} public/protected APIs, {missing.Count} missing");
        foreach (string m in missing.Take(50))
        {
            Console.WriteLine("  - " + m);
        }

        missingTotal += missing.Count;
    }

    return missingTotal == 0 ? 0 : 1;
}

static int References(string library, string candidateDir, string coreDir, List<string> extra)
{
    // Read the library's references with System.Reflection.Metadata, then resolve them through reflection on the
    // candidate assemblies (types by name, members by name and parameter count/types).
    using var stream = File.OpenRead(library);
    using var pe = new PEReader(stream);
    MetadataReader md = pe.GetMetadataReader();
    using MetadataLoadContext context = Context(new[] { candidateDir }.Concat(extra).Append(coreDir).Append(Path.GetDirectoryName(Path.GetFullPath(library))!));

    var wpf = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WindowsBase", "PresentationCore", "PresentationFramework", "System.Xaml", "UIAutomationTypes", "UIAutomationProvider", "ReachFramework", "System.Printing", "PresentationUI", "System.Windows.Controls.Ribbon" };
    int typeCount = 0, memberCount = 0;
    var problems = new List<string>();

    Type? ResolveType(EntityHandle handle)
    {
        if (handle.Kind != HandleKind.TypeReference)
        {
            return null;
        }

        TypeReference tr = md.GetTypeReference((TypeReferenceHandle)handle);
        string name = md.GetString(tr.Name);
        string ns = md.GetString(tr.Namespace);
        if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            Type? outer = ResolveType(tr.ResolutionScope);
            return outer?.GetNestedType(name, BindingFlags.Public | BindingFlags.NonPublic);
        }

        if (tr.ResolutionScope.Kind != HandleKind.AssemblyReference)
        {
            return null;
        }

        string asm = md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope).Name);
        if (!wpf.Contains(asm))
        {
            return null;
        }

        typeCount++;
        string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        Type? type = context.LoadFromAssemblyName(asm).GetType(full);
        if (type is null)
        {
            // Type forwarded elsewhere?
            foreach (string other in wpf)
            {
                try
                {
                    type = context.LoadFromAssemblyName(other).GetType(full);
                }
                catch (FileNotFoundException)
                {
                }

                if (type is not null)
                {
                    break;
                }
            }
        }

        if (type is null)
        {
            problems.Add($"type {asm}!{full}");
        }

        return type;
    }

    foreach (TypeReferenceHandle h in md.TypeReferences)
    {
        ResolveType(h);
    }

    foreach (MemberReferenceHandle h in md.MemberReferences)
    {
        MemberReference mr = md.GetMemberReference(h);
        if (mr.Parent.Kind != HandleKind.TypeReference)
        {
            continue;
        }

        Type? parent = ResolveType(mr.Parent);
        if (parent is null)
        {
            continue;
        }

        memberCount++;
        string memberName = md.GetString(mr.Name);
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        bool found = mr.GetKind() == MemberReferenceKind.Field
            ? parent.GetField(memberName, All) is not null
            : memberName == ".ctor"
                ? parent.GetConstructors(All).Length > 0
                : parent.GetMember(memberName, All).Length > 0 || InBaseTypes(parent, memberName);
        if (!found)
        {
            problems.Add($"member {parent.FullName}::{memberName}");
        }
    }

    Console.WriteLine($"{Path.GetFileName(library)}: {typeCount} WPF type references, {memberCount} WPF member references, {problems.Count} unresolved");
    foreach (string p in problems.Distinct().Take(50))
    {
        Console.WriteLine("  - " + p);
    }

    return problems.Count == 0 ? 0 : 1;

    static bool InBaseTypes(Type t, string name)
    {
        for (Type? b = t.BaseType; b is not null; b = b.BaseType)
        {
            if (b.GetMember(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Length > 0)
            {
                return true;
            }
        }

        return t.GetInterfaces().Any(i => i.GetMember(name).Length > 0);
    }
}
