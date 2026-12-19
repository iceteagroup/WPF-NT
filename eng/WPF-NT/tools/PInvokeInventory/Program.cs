// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// PInvokeInventory: the P/Invoke imports of managed assemblies, against the Win32 compatibility layer's export table.
//
//   PInvokeInventory [--exports <Exports.tsv>] [--libraries user32,dwmapi,...] [--missing] <assembly | folder | .nupkg>...
//
// Reads each assembly's metadata (System.Reflection.Metadata; nothing is loaded or run): every method with an
// ImplMap row is one import (module, entry point). A .nupkg is read as a zip (the newest .NET target framework of its
// lib/ folder); a folder is searched for *.dll and *.exe.
// Prints one line per distinct import:
//     <library>\t<entry point>\t<have|MISSING|not-covered>\t<assemblies that import it>
// "have": Exports.tsv has the name as the import spells it (on Linux and macOS the runtime binds an import to that
// name only; it does not try NameW or NameA); "not-covered": the table has no function of that library (the layer
// may still not answer for it: Win32Compat.cs lists the libraries). --missing prints only the MISSING lines.
// The summary goes to stderr.

using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

string? exportsPath = null;
HashSet<string>? only = null;
bool missingOnly = false;
var inputs = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--exports": exportsPath = args[++i]; break;
        case "--libraries": only = new HashSet<string>(args[++i].Split(','), StringComparer.OrdinalIgnoreCase); break;
        case "--missing": missingOnly = true; break;
        default: inputs.Add(args[i]); break;
    }
}

if (inputs.Count == 0)
{
    Console.Error.WriteLine("usage: PInvokeInventory [--exports <Exports.tsv>] [--libraries a,b] [--missing] <assembly | folder | .nupkg>...");
    return 2;
}

// The export table: every exported name, and the libraries the table has functions for.
var exports = new HashSet<string>(StringComparer.Ordinal);
var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
if (exportsPath is not null)
{
    foreach (string line in File.ReadLines(exportsPath))
    {
        if (line.Length == 0 || line[0] == '#')
        {
            continue;
        }

        string[] columns = line.Split('\t');
        if (columns.Length >= 2)
        {
            covered.Add(columns[0]);
            exports.Add(columns[1]);
        }
    }
}

// (library, entry point) -> importing assemblies.
var imports = new SortedDictionary<(string Library, string Entry), SortedSet<string>>();

void ReadAssembly(Stream stream, string label)
{
    try
    {
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            return;
        }

        MetadataReader reader = pe.GetMetadataReader();
        foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
        {
            MethodDefinition method = reader.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0)
            {
                continue;
            }

            MethodImport import = method.GetImport();
            if (import.Module.IsNil)
            {
                continue;
            }

            string library = Library(reader.GetString(reader.GetModuleReference(import.Module).Name));
            string entry = import.Name.IsNil ? reader.GetString(method.Name) : reader.GetString(import.Name);
            if (only is not null && !only.Contains(library))
            {
                continue;
            }

            if (!imports.TryGetValue((library, entry), out SortedSet<string>? found))
            {
                imports[(library, entry)] = found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            found.Add(label);
        }
    }
    catch (BadImageFormatException)
    {
    }
}

static string Library(string module)
{
    string name = Path.GetFileName(module.Replace('\\', '/')).ToLowerInvariant();
    foreach (string extension in new[] { ".dll", ".drv", ".exe" })
    {
        if (name.EndsWith(extension, StringComparison.Ordinal))
        {
            name = name[..^extension.Length];
        }
    }

    return name;
}

// The newest .NET target framework folder of a package's lib/ (net10.0-windows7.0 > net8.0-windows > netcoreapp3.1 > net462).
static double Rank(string tfm)
{
    string t = tfm.ToLowerInvariant();
    string digits = new string(t.SkipWhile(c => !char.IsDigit(c)).TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
    bool core = t.StartsWith("netcoreapp", StringComparison.Ordinal) || (t.StartsWith("net", StringComparison.Ordinal) && digits.Contains('.'));
    return core && double.TryParse(digits, System.Globalization.CultureInfo.InvariantCulture, out double version) ? version : 0;
}

foreach (string input in inputs)
{
    if (Directory.Exists(input))
    {
        foreach (string file in Directory.EnumerateFiles(input, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            using FileStream stream = File.OpenRead(file);
            ReadAssembly(stream, Path.GetFileNameWithoutExtension(file));
        }
    }
    else if (input.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
    {
        using ZipArchive zip = ZipFile.OpenRead(input);
        var assemblies = zip.Entries.Where(e => e.FullName.StartsWith("lib/", StringComparison.OrdinalIgnoreCase)
            && e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && e.FullName.Count(c => c == '/') == 2).ToList();
        string? best = assemblies.Select(e => e.FullName.Split('/')[1]).Distinct().OrderByDescending(Rank).FirstOrDefault();
        foreach (ZipArchiveEntry entry in assemblies.Where(e => e.FullName.Split('/')[1] == best))
        {
            using var memory = new MemoryStream();
            using (Stream stream = entry.Open())
            {
                stream.CopyTo(memory);
            }

            memory.Position = 0;
            ReadAssembly(memory, Path.GetFileNameWithoutExtension(entry.Name));
        }
    }
    else
    {
        using FileStream stream = File.OpenRead(input);
        ReadAssembly(stream, Path.GetFileNameWithoutExtension(input));
    }
}

int have = 0, missing = 0, notCovered = 0;
foreach (var ((library, entry), assemblies) in imports)
{
    string status;
    if (exportsPath is null)
    {
        status = "-";
    }
    else if (exports.Contains(entry))
    {
        // One native library exports every DLL's names: the name decides.
        status = "have";
        have++;
    }
    else if (!covered.Contains(library))
    {
        status = "not-covered";
        notCovered++;
    }
    else
    {
        status = "MISSING";
        missing++;
    }

    if (!missingOnly || status == "MISSING")
    {
        Console.WriteLine($"{library}\t{entry}\t{status}\t{string.Join(", ", assemblies)}");
    }
}

Console.Error.WriteLine($"PInvokeInventory: {imports.Count} imports; {have} in the export table, {missing} missing, {notCovered} of libraries the table has no function of");
return 0;
