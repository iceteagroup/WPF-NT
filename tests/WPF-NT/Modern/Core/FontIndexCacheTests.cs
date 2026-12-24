// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Diagnostics;
using System.Reflection;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The persistent index of the installed fonts (<c>MS.Internal.WpfNt.Text.FontIndexCache</c>, docs/PERFORMANCE.md,
/// "Startup"): the faces from the cache are those SDM reads from the files, a changed folder is noticed, a damaged or
/// unwritable cache means building without it, and <c>WPFNT_FONT_CACHE=0</c> turns it off.
/// </summary>
public sealed class FontIndexCacheTests : ModernTest
{
    private static readonly Assembly Core = typeof(System.Windows.Media.FontFamily).Assembly;
    private static readonly Type CacheType = Core.GetType("MS.Internal.WpfNt.Text.FontIndexCache", throwOnError: true);
    private static readonly Type ResultType = Core.GetType("MS.Internal.WpfNt.Text.FontIndexCacheResult", throwOnError: true);
    private static readonly Assembly Sdm = Type.GetType("System.Drawing.Engine.Text.OpenType.SystemFonts, System.Drawing.Managed", throwOnError: true).Assembly;
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;

    // On Windows the installed fonts also include files outside the font folders (the registry's fonts with a full
    // path, app packages' shared fonts: SDM's WindowsFontSources). The cache lists them after the folders' files, as
    // SDM's SystemFonts.Build(directories, files), and leaves out a file whose name a folder gave already.
    [Test]
    public void ExtraFiles_SameFacesAsSdm_AndCached()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        using var other = new Folder();
        string duplicate = other.AddFont("DejaVuSans.ttf");
        string extra = other.AddFont("LiberationSans-Regular.ttf");
        string missing = Path.Combine(other.Fonts, "missing.ttf");
        string[] files = [duplicate, extra, missing];

        object sdm = Sdm.GetType("System.Drawing.Engine.Text.OpenType.SystemFonts", true)
            .GetMethod("Build", [typeof(IEnumerable<string>), typeof(IEnumerable<string>)]).Invoke(null, [t.Directories, files]);
        string expected = string.Join("\n", Describe(sdm));
        True(Faces(sdm).Any(f => (string)f.GetType().GetProperty("Path").GetValue(f) == extra), "SDM indexes the extra file");

        (object cold, Result r1) = Load(t.Directories, files, t.CacheFile);
        Equal(3, r1.Files); // DejaVuSans.ttf of the folder, the extra file and the missing one; not the duplicate
        Equal(expected, string.Join("\n", Describe(cold)));

        (object warm, Result r2) = Load(t.Directories, files, t.CacheFile);
        Equal("valid", r2.Outcome);
        Equal(3, r2.Reused);
        Equal(expected, string.Join("\n", Describe(warm)));
    }

    [Test]
    public void RoundTrip_SameFacesAsReadingTheFiles()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        t.AddFont("LiberationSans-Regular.ttf");
        File.WriteAllBytes(Path.Combine(t.Fonts, "broken.ttf"), new byte[100]);
        string[] expected = Describe(Build(t.Directories));
        Equal(2, expected.Length);

        (object cold, Result r1) = Load(t.Directories, t.CacheFile);
        Equal("created", r1.Outcome);
        Equal(3, r1.Files);
        Equal(3, r1.Read);
        True(r1.Written && File.Exists(t.CacheFile), "cache written");
        Equal(string.Join("\n", expected), string.Join("\n", Describe(cold)));

        (object warm, Result r2) = Load(t.Directories, t.CacheFile);
        Equal("valid", r2.Outcome);
        Equal(3, r2.Reused);
        Equal(0, r2.Read);
        True(!r2.Written, "a valid cache is not written again");
        Equal(string.Join("\n", expected), string.Join("\n", Describe(warm)));

        // A face from the cache loads its font, and the index matches by name as before.
        object face = Faces(warm).First();
        True(face.GetType().GetMethod("LoadFace").Invoke(face, null) is not null, "face loads");
        Type flags = Sdm.GetType("System.Drawing.Engine.Text.OpenType.FontStyleFlags", true);
        object match = warm.GetType().GetMethod("Match", [typeof(string), flags]).Invoke(warm, ["Liberation Sans", Enum.ToObject(flags, 0)]);
        True(match is not null, "Liberation Sans matched from the cache");
        True(Directory.GetFiles(t.CacheFolder, "*.tmp").Length == 0, "no temporary files left");
    }

    [Test]
    public void Invalidation_AddedRemovedAndChangedFiles()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        Load(t.Directories, t.CacheFile);

        // Added.
        string added = t.AddFont("LiberationSans-Regular.ttf");
        (object index, Result r) = Load(t.Directories, t.CacheFile);
        Equal("updated", r.Outcome);
        Equal(1, r.Reused);
        Equal(1, r.Read);
        True(r.Written, "rewritten");
        Equal(string.Join("\n", Describe(Build(t.Directories))), string.Join("\n", Describe(index)));
        Equal("valid", Load(t.Directories, t.CacheFile).Result.Outcome);

        // Changed: another font under the same name (other size and time).
        File.Copy(Path.Combine(AssetFonts, "DejaVuSans.ttf"), added, overwrite: true);
        File.SetLastWriteTimeUtc(added, DateTime.UtcNow.AddMinutes(5));
        (index, r) = Load(t.Directories, t.CacheFile);
        Equal("updated", r.Outcome);
        Equal(1, r.Read);
        True(Describe(index).All(d => d.Contains("|DejaVu Sans|")), "the changed file's faces are read again");
        Equal(string.Join("\n", Describe(Build(t.Directories))), string.Join("\n", Describe(index)));

        // Changed time only (same size and content).
        File.SetLastWriteTimeUtc(added, DateTime.UtcNow.AddMinutes(10));
        Equal(1, Load(t.Directories, t.CacheFile).Result.Read);

        // Removed.
        File.Delete(added);
        (index, r) = Load(t.Directories, t.CacheFile);
        Equal("updated", r.Outcome);
        Equal(0, r.Read);
        Equal(1, r.Removed);
        Equal(1, Describe(index).Length);
        Equal("valid", Load(t.Directories, t.CacheFile).Result.Outcome);

        // Another set of folders: the files still listed are reused.
        using var other = new Folder();
        other.AddFont("LiberationSans-Regular.ttf");
        (index, r) = Load([.. t.Directories, other.Fonts], t.CacheFile);
        Equal(1, r.Reused);
        Equal(1, r.Read);
        Equal(2, Describe(index).Length);
    }

    [Test]
    public void Corrupt_Truncated_OrOtherVersion_FallsBackToBuilding()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        t.AddFont("LiberationSans-Regular.ttf");
        string expected = string.Join("\n", Describe(Build(t.Directories)));
        Load(t.Directories, t.CacheFile);
        byte[] good = File.ReadAllBytes(t.CacheFile);

        var damaged = new List<(string Name, byte[] Data)>
        {
            ("empty", []),
            ("garbage", Enumerable.Range(0, 4096).Select(i => (byte)(i * 31 + 7)).ToArray()),
            ("truncated", good[..(good.Length / 2)]),
            ("longer", [.. good, 1, 2, 3]),
        };
        byte[] flipped = (byte[])good.Clone();
        flipped[good.Length - 20] ^= 0x40;
        damaged.Add(("flipped", flipped));

        // Another format or WPF NT version (the key at the start of the file: "<format>|<version>|<SDM build>").
        byte[] otherVersion = (byte[])good.Clone();
        // u32 magic, u16 format, u16 0, the key's length (one byte), the key.
        Equal((byte)'|', otherVersion[10]);
        otherVersion[9] = (byte)'9';
        damaged.Add(("other version", otherVersion));

        foreach ((string name, byte[] data) in damaged)
        {
            File.WriteAllBytes(t.CacheFile, data);
            (object index, Result r) = Load(t.Directories, t.CacheFile);
            Equal("invalid " + name, r.Outcome + " " + name);
            Equal(2, r.Read);
            Equal(expected, string.Join("\n", Describe(index)));
            True(r.Written, $"rewritten ({name})");
            Equal("valid", Load(t.Directories, t.CacheFile).Result.Outcome);
        }
    }

    [Test]
    public void UnwritableCache_BuildsInMemory()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");

        // The cache folder cannot be created (a file is in the way).
        string blocker = Path.Combine(t.Root, "blocker");
        File.WriteAllText(blocker, "");
        string cacheFile = Path.Combine(blocker, "cache", "index.bin");
        (object index, Result r) = Load(t.Directories, cacheFile);
        Equal("created", r.Outcome);
        True(!r.Written, "not written");
        Equal(1, Describe(index).Length);
        (_, r) = Load(t.Directories, cacheFile);
        Equal(1, r.Read);
    }

    [Test]
    public void ConcurrentWriters_LeaveAWholeFile()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        t.AddFont("LiberationSans-Regular.ttf");
        string expected = string.Join("\n", Describe(Build(t.Directories)));
        for (int round = 0; round < 3; round++)
        {
            File.Delete(t.CacheFile);
            var results = new string[8];
            Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                (object index, Result r) = Load(t.Directories, t.CacheFile);
                results[i] = r.Outcome + ":" + string.Join("\n", Describe(index));
            });
            True(results.All(x => x.EndsWith(":" + expected, StringComparison.Ordinal)), "every process gets the same faces");
            True(results.All(x => x.StartsWith("created", StringComparison.Ordinal) || x.StartsWith("valid", StringComparison.Ordinal)), string.Join(", ", results.Select(x => x[..x.IndexOf(':')])));
            Equal("valid", Load(t.Directories, t.CacheFile).Result.Outcome);
            Equal(0, Directory.GetFiles(t.CacheFolder, "*.tmp").Length);
        }
    }

    [Test]
    public void Switch_Disables_AndFolderSetting()
    {
        string saved = Environment.GetEnvironmentVariable("WPFNT_FONT_CACHE");
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        try
        {
            Environment.SetEnvironmentVariable("WPFNT_FONT_CACHE", t.CacheFolder);
            string path = (string)CacheType.GetMethod("CacheFilePath", Static).Invoke(null, null);
            True(path is not null && path.StartsWith(t.CacheFolder, StringComparison.Ordinal), path);
            InvokeLoad(t.Directories);
            True(File.Exists(path), "the cache is kept in the folder WPFNT_FONT_CACHE names");

            Environment.SetEnvironmentVariable("WPFNT_FONT_CACHE", "0");
            Equal(null, (string)CacheType.GetMethod("CacheFilePath", Static).Invoke(null, null));
            File.Delete(path);
            Equal(1, Describe(InvokeLoad(t.Directories)).Length);
            True(!File.Exists(path), "no cache written with WPFNT_FONT_CACHE=0");
            True(Directory.GetFiles(t.CacheFolder).Length == 0, "nothing in the cache folder");

            // No cache file at all: built in memory.
            (object index, Result r) = Load(t.Directories, null);
            Equal("disabled", r.Outcome);
            True(!r.Written, "not written");
            Equal(1, Describe(index).Length);
        }
        finally
        {
            Environment.SetEnvironmentVariable("WPFNT_FONT_CACHE", saved);
        }

        // The default folder (whatever the machine's) ends in the per-user cache folder named in the documentation.
        string defaultPath = (string)CacheType.GetMethod("CacheFilePath", Static).Invoke(null, null);
        if (saved is null && defaultPath is not null)
        {
            string folder = Path.GetFileName(Path.GetDirectoryName(defaultPath));
            True(folder is "wpfnt" or "Cache", defaultPath);
            True(Path.GetFileName(defaultPath).StartsWith("font-index-", StringComparison.Ordinal), defaultPath);
        }
    }

    [Test]
    public void VariableFont_NamedInstancesKeepTheirCoordinates()
    {
        // WpfNtVariableTest.ttf: "ABCabc" of DejaVu Sans with a wght axis (100-900, default 400), gvar deltas and the
        // named instances Light (300), Regular (400) and Bold (700). SDM lists the instances as faces; the cache keeps
        // their coordinates, so a warm start draws each instance, not the default one.
        using var t = new Folder();
        t.AddFont("WpfNtVariableTest.ttf");
        string[] expected = Describe(Build(t.Directories));
        True(expected.Length > 1, $"named instances listed as faces: {expected.Length}");
        True(Faces(Build(t.Directories)).Any(f => f.GetType().GetProperty("Coordinates").GetValue(f) is float[] { Length: 1 } c && c[0] == 700), "the Bold instance at wght 700");

        (object cold, Result created) = Load(t.Directories, t.CacheFile);
        Equal("created", created.Outcome);
        Equal(string.Join("\n", expected), string.Join("\n", Describe(cold)));
        (object warm, Result valid) = Load(t.Directories, t.CacheFile);
        Equal("valid", valid.Outcome);
        Equal(string.Join("\n", expected), string.Join("\n", Describe(warm)));
    }

    [Test]
    public void ShareWithSystemDrawing_SdmUsesTheSameIndex()
    {
        if (CacheType.GetMethod("CacheFilePath", Static).Invoke(null, null) is null)
        {
            Console.WriteLine("  (skipped: the font cache is off)");
            return;
        }

        // SDM's SystemFonts.SetIndexFactory: System.Drawing's installed fonts are WPF NT's cached index, built once.
        Type systemFonts = Sdm.GetType("System.Drawing.Engine.Text.OpenType.SystemFonts", true);
        systemFonts.GetMethod("Reset").Invoke(null, null);
        CacheType.GetMethod("ShareWithSystemDrawing", Static).Invoke(null, null);
        object sdm = systemFonts.GetProperty("Index").GetValue(null);
        object wpf = CacheType.GetProperty("SystemIndex", Static).GetValue(null);
        True(ReferenceEquals(sdm, wpf), "SystemFonts.Index is FontIndexCache.SystemIndex");

        // Once built, sharing again leaves SDM's index as it is (no exception).
        CacheType.GetMethod("ShareWithSystemDrawing", Static).Invoke(null, null);
        True(ReferenceEquals(sdm, systemFonts.GetProperty("Index").GetValue(null)), "the built index is kept");
    }

    [Test]
    public void Listing_MatchesSdm()
    {
        using var t = new Folder();
        t.AddFont("DejaVuSans.ttf");
        string sub = Path.Combine(t.Fonts, "b", "nested");
        Directory.CreateDirectory(sub);
        File.Copy(Path.Combine(AssetFonts, "LiberationSans-Regular.ttf"), Path.Combine(sub, "Liberation.TTF"));
        File.WriteAllText(Path.Combine(t.Fonts, "readme.txt"), "not a font");
        Directory.CreateDirectory(Path.Combine(t.Fonts, "a"));
        if (!OperatingSystem.IsWindows())
        {
            // A link to a font already listed (once), a link to a folder, a broken link.
            File.CreateSymbolicLink(Path.Combine(t.Fonts, "a", "link.ttf"), Path.Combine(t.Fonts, "DejaVuSans.ttf"));
            Directory.CreateSymbolicLink(Path.Combine(t.Fonts, "c"), sub);
            File.CreateSymbolicLink(Path.Combine(t.Fonts, "dangling.otf"), Path.Combine(t.Fonts, "missing.otf"));
        }

        var system = (IEnumerable<string>)Sdm.GetType("System.Drawing.Engine.Text.OpenType.FontDirectories", true).GetMethod("GetSystemDirectories").Invoke(null, null);
        foreach (string[] directories in new[] { t.Directories, system.ToArray(), [t.Fonts, t.Fonts, Path.Combine(t.Root, "none")] })
        {
            string[] sdm = SdmListing(directories);
            string[] ours = Listing(directories);
            Equal(string.Join("\n", sdm), string.Join("\n", ours));
        }
    }

    /// <summary>
    /// The installed fonts: cold (no cache), warm (valid cache) and changed (one font added) times. Prints them; run it
    /// by name (CI's startup measurements).
    /// </summary>
    [Test]
    [OnlyWhenSelected]
    public void Timing_InstalledFonts()
    {
        using var t = new Folder();
        var system = ((IEnumerable<string>)Sdm.GetType("System.Drawing.Engine.Text.OpenType.FontDirectories", true).GetMethod("GetSystemDirectories").Invoke(null, null)).ToArray();

        // Compiled first, on another folder.
        using var jit = new Folder();
        jit.AddFont("DejaVuSans.ttf");
        Load(jit.Directories, jit.CacheFile);
        Load(jit.Directories, jit.CacheFile);

        var watch = Stopwatch.StartNew();
        int sdmFaces = Faces(Build(system)).Count();
        double sdm = watch.Elapsed.TotalMilliseconds;
        (_, Result cold) = Load(system, t.CacheFile);
        (_, Result warm) = Load(system, t.CacheFile);
        (_, Result warm2) = Load(system, t.CacheFile);
        t.AddFont("LiberationSans-Regular.ttf");
        (_, Result changed) = Load([.. system, t.Fonts], t.CacheFile);
        Equal(sdmFaces, cold.Faces);
        Equal(sdmFaces, warm.Faces);
        Console.WriteLine($"font index: {cold.Files} files, {cold.Faces} faces, cache {new FileInfo(t.CacheFile).Length / 1024} KB; " +
            $"SDM without cache {sdm:0.0} ms (files in the disk cache), cold {cold.Milliseconds:0.0} ms ({cold.Outcome}), " +
            $"warm {warm.Milliseconds:0.0} / {warm2.Milliseconds:0.0} ms ({warm.Outcome}), one font added {changed.Milliseconds:0.0} ms ({changed.Outcome}, {changed.Read} read)");
        Equal("valid", warm.Outcome);
        Equal(1, changed.Read);
    }

    // ---- Helpers ----

    private sealed record Result(string Outcome, int Files, int Reused, int Read, int Removed, int Faces, bool Written, double Milliseconds);

    private static string AssetFonts => Path.Combine(FindRepoRoot(), "tests", "WPF-NT", "Modern", "Assets", "Fonts");

    private static (object Index, Result Result) Load(string[] directories, string[] files, string cacheFile)
    {
        MethodInfo load = CacheType.GetMethod("Load", Static, [typeof(IReadOnlyList<string>), typeof(IReadOnlyList<string>), typeof(string), ResultType.MakeByRefType()]);
        object[] args = [directories, files, cacheFile, null];
        object index = load.Invoke(null, args);
        object r = args[3];
        T F<T>(string name) => (T)ResultType.GetField(name).GetValue(r);
        return (index, new Result(F<string>("Outcome"), F<int>("Files"), F<int>("Reused"), F<int>("Read"), F<int>("Removed"), F<int>("Faces"), F<bool>("Written"), F<double>("Milliseconds")));
    }

    private static (object Index, Result Result) Load(string[] directories, string cacheFile)
    {
        MethodInfo load = CacheType.GetMethod("Load", Static, [typeof(IReadOnlyList<string>), typeof(string), ResultType.MakeByRefType()]);
        object[] args = [directories, cacheFile, null];
        object index = load.Invoke(null, args);
        object r = args[2];
        T F<T>(string name) => (T)ResultType.GetField(name).GetValue(r);
        return (index, new Result(F<string>("Outcome"), F<int>("Files"), F<int>("Reused"), F<int>("Read"), F<int>("Removed"), F<int>("Faces"), F<bool>("Written"), F<double>("Milliseconds")));
    }

    private static object InvokeLoad(string[] directories) =>
        CacheType.GetMethod("Load", Static, [typeof(IReadOnlyList<string>)]).Invoke(null, [directories]);

    private static object Build(string[] directories) =>
        Sdm.GetType("System.Drawing.Engine.Text.OpenType.SystemFonts", true).GetMethod("Build", [typeof(IEnumerable<string>)]).Invoke(null, [directories]);

    private static IEnumerable<object> Faces(object index) => ((IEnumerable)index.GetType().GetProperty("Faces").GetValue(index)).Cast<object>();

    // Everything the index keeps of a face (not the name table, which the cache does not keep).
    private static string[] Describe(object index) => Faces(index).Select(face =>
        string.Join("|", face.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.Name != "Names")
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => p.GetValue(face) switch
            {
                null => "null",
                string s => s,
                byte[] b => Convert.ToHexString(b),
                IEnumerable e => "[" + string.Join(",", e.Cast<object>()) + "]",
                object o => o.ToString(),
            }))).ToArray();

    private static string[] SdmListing(string[] directories) =>
        ((IEnumerable<string>)Sdm.GetType("System.Drawing.Engine.Text.OpenType.FontDirectories", true).GetMethod("EnumerateFontFiles").Invoke(null, [directories])).ToArray();

    private static string[] Listing(string[] directories) =>
        ((IEnumerable)CacheType.GetMethod("EnumerateFontFiles", Static).Invoke(null, [directories])).Cast<object>()
            .Select(x => (string)x.GetType().GetProperty("Path").GetValue(x)).ToArray();

    private sealed class Folder : IDisposable
    {
        public Folder()
        {
            Root = Path.Combine(Path.GetTempPath(), "wpfnt-fontcache-" + Guid.NewGuid().ToString("N"));
            Fonts = Path.Combine(Root, "fonts");
            CacheFolder = Path.Combine(Root, "cache");
            Directory.CreateDirectory(Fonts);
            Directory.CreateDirectory(CacheFolder);
        }

        public string Root { get; }

        public string Fonts { get; }

        public string CacheFolder { get; }

        public string CacheFile => Path.Combine(CacheFolder, "font-index.bin");

        public string[] Directories => [Fonts];

        public string AddFont(string name)
        {
            string target = Path.Combine(Fonts, name);
            File.Copy(Path.Combine(AssetFonts, name), target, overwrite: true);
            return target;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
