// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using WpfNt.Platform.Diagnostics;

namespace WpfNt.Perf;

/// <summary>
/// WPF NT's benchmarks (docs/PERFORMANCE.md):
///
///   WpfNt.Perf [--platform Headless|X11|Sdl|Windows] [--out dir] [--size WxH] [--frames N] [--repetitions N] [--append] [filter...]
///   WpfNt.Perf --startup [--runs N] [--out dir] [--append] [--app name path [args...] --end]...
///   WpfNt.Perf --northwind path/to/NorthwindDashboard(.dll) [--size WxH] [--scale S] [--out dir] [--append]
///   WpfNt.Perf --bindings [--counts 1000,10000,100000] [--repetitions N] [--label name] [--out dir] [filter...]
///   WpfNt.Perf --report results.json [more.json...] [--out dir]
///   WpfNt.Perf --check results.json --baseline tests/WPF-NT/Perf/baseline.json [--tolerance 0.5]
///
/// Results go to artifacts/perf (results.json, report.md).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string root = FindRepoRoot();
        string defaultOutput = Path.Combine(root, "artifacts", "perf");
        if (PerfProgram.RunTools(args, defaultOutput) is int code)
        {
            return code;
        }

        if (Array.IndexOf(args, "--startup-hello") >= 0)
        {
            UsePlatform(args);
            return PerfProgram.StartupHello(PerfProgram.Option(args, "--startup-output") ?? Environment.GetEnvironmentVariable("WPFNT_STARTUP_OUTPUT"));
        }

        if (Array.IndexOf(args, "--bindings") >= 0)
        {
            UsePlatform(args);
            return BindingBenchmark.Main(args, "wpf-nt");
        }

        string output = PerfProgram.Option(args, "--out", defaultOutput);
        string platform = PerfProgram.Option(args, "--platform", Environment.GetEnvironmentVariable("WPFNT_PLATFORM") ?? "Headless");
        var results = new PerfResults { Implementation = "WPF NT", Platform = platform };
        string json = Path.Combine(output, "results.json");
        if (Array.IndexOf(args, "--append") >= 0 && File.Exists(json))
        {
            PerfResults earlier = PerfProgram.Read(json);
            results.Scenarios.AddRange(earlier.Scenarios);
            results.Width = earlier.Width;
            results.Height = earlier.Height;
            results.Runtime = earlier.Runtime;
            results.Machine = earlier.Machine;
            results.Date = earlier.Date;
        }

        if (Array.IndexOf(args, "--startup") >= 0)
        {
            return Startup(args, results, platform, json, output);
        }

        if (PerfProgram.Option(args, "--northwind") is string northwind)
        {
            // The dashboard's designed layout (1600x1000) and the Tablet profile at the window a 1024x768 screen gives
            // (1028x749 on Windows): the orders grid, its rows and the views differ between them.
            // --scale: headless windows of that many device pixels per logical unit (a high-DPI screen: 1600x1000 at 2.0
            // is 3200x2000 pixels); the scenarios are named with -x<scale>.
            string[] sizes = PerfProgram.Option(args, "--size") is string size ? [size] : ["1600x1000", "1028x749"];
            string? scale = PerfProgram.Option(args, "--scale");
            int northwindCode = 0;
            foreach (string s in sizes)
            {
                string suffix = (s == "1600x1000" ? "" : "-" + s) + (scale is null ? "" : "-x" + scale);
                northwindCode = Math.Max(northwindCode, Northwind(northwind, results, platform, s, scale, suffix));
            }

            return Math.Max(northwindCode, Save(results, json, output));
        }

        UsePlatform(args);
        return PerfProgram.RunBenchmarks(args, results, new Counters(), defaultOutput);
    }

    private static void UsePlatform(string[] args)
    {
        string? platform = PerfProgram.Option(args, "--platform");
        if (platform is not null)
        {
            Environment.SetEnvironmentVariable("WPFNT_PLATFORM", platform);
        }
        else if (Environment.GetEnvironmentVariable("WPFNT_PLATFORM") is null)
        {
            WpfNt.Platform.PlatformServices.Use(new WpfNt.Platform.Headless.HeadlessPlatform());
        }
    }

    // Startup to the first frame: this program's hello window, and the applications named with --app.
    private static int Startup(string[] args, PerfResults results, string platform, string json, string output)
    {
        int runs = int.Parse(PerfProgram.Option(args, "--runs", "5"), CultureInfo.InvariantCulture);
        var environment = new Dictionary<string, string> { ["WPFNT_PLATFORM"] = platform };
        string self = Environment.ProcessPath!;
        bool dll = Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        string[] selfArgs = dll ? new[] { typeof(Program).Assembly.Location, "--startup-hello" } : new[] { "--startup-hello" };
        StartupBenchmark.Record(results, "startup-hello", "A window with a text block, a text box and a button: process start to first frame", self, selfArgs, runs, environment);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--app" || i + 2 >= args.Length)
            {
                continue;
            }

            string name = args[i + 1], path = Path.GetFullPath(args[i + 2]);
            var appArgs = new List<string>();
            int j = i + 3;
            for (; j < args.Length && args[j] != "--end"; j++)
            {
                appArgs.Add(args[j]);
            }

            i = j;
            bool managed = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            string command = managed ? DotNet() : path;
            if (managed)
            {
                appArgs.Insert(0, path);
            }

            StartupBenchmark.Record(results, "startup-" + name, $"{Path.GetFileNameWithoutExtension(path)} ({(managed ? "JIT" : "NativeAOT")}): process start to first frame", command, appArgs, runs, environment);
        }

        return Save(results, json, output);
    }

    // The Northwind Dashboard's own measurement (NorthwindDashboard --perf): first frame, view switches and the
    // interactions (hover, the orders grid's selection, wheel steps, wheel burst and fling, the board's drag).
    private static int Northwind(string path, PerfResults results, string platform, string size, string? scale, string suffix)
    {
        path = Path.GetFullPath(path);
        bool managed = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        string file = Path.Combine(Path.GetTempPath(), $"wpfnt-northwind-{Environment.ProcessId}.txt");
        var info = new ProcessStartInfo(managed ? DotNet() : path) { UseShellExecute = false };
        if (managed)
        {
            info.ArgumentList.Add(path);
        }

        info.ArgumentList.Add("--perf");
        info.ArgumentList.Add(file);
        info.ArgumentList.Add("--size");
        info.ArgumentList.Add(size);
        if (scale is not null)
        {
            info.ArgumentList.Add("--scale");
            info.ArgumentList.Add(scale);
        }

        info.Environment["WPFNT_PLATFORM"] = platform;
        string name = (managed ? "northwind" : "northwind-aot") + suffix;
        PerfScenarioResult result = results.Scenario(name);
        result.Description = $"Northwind Dashboard ({(managed ? "JIT" : "NativeAOT")}, {size}{(scale is null ? "" : " at scale " + scale)}): first frame, every view shown for the first time (created) and again, and the interactions";
        using (Process process = Process.Start(info)!)
        {
            if (!process.WaitForExit(300_000))
            {
                process.Kill(entireProcessTree: true);
            }
        }

        if (!File.Exists(file))
        {
            result.Error = "NorthwindDashboard --perf wrote no results";
            Console.WriteLine($"{name}: FAILED");
        }
        else
        {
            foreach (string line in File.ReadAllLines(file))
            {
                string[] kv = line.Split('=', 2);
                if (kv.Length == 2 && double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                {
                    result.Metrics[kv[0]] = v;
                }
            }

            File.Delete(file);
            Console.WriteLine($"{name}: " + string.Join(", ", result.Metrics.Select(m => $"{m.Key}={m.Value:0.#}")));
        }

        return result.Error is null ? 0 : 2;
    }

    private static int Save(PerfResults results, string json, string output)
    {
        if (string.IsNullOrEmpty(results.Machine))
        {
            results.Machine = $"{Environment.ProcessorCount} cpu, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}";
            results.Date = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
            results.Runtime = "JIT";
        }

        Directory.CreateDirectory(output);
        PerfProgram.Write(results, json);
        File.WriteAllText(Path.Combine(output, "report.md"), PerfProgram.Report(new[] { results }));
        Console.WriteLine(json);
        return results.Scenarios.Any(s => s.Error is not null) ? 2 : 0;
    }

    private static string DotNet()
    {
        string? root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        string candidate = root is null ? "" : Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(candidate) ? candidate : "dotnet";
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "WPF-NT.slnx")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? Directory.GetCurrentDirectory();
    }

    private sealed class Counters : IRendererCounters
    {
        public (long Frames, long RenderTicks, long PresentTicks, long PixelsRendered, long PixelsPresented) Read() =>
            (RenderStatistics.Frames, RenderStatistics.RenderTicks, RenderStatistics.PresentTicks, RenderStatistics.PixelsRendered, RenderStatistics.PixelsPresented);

        public (long Hits, long Misses, long Bytes) Glyphs() => (RenderStatistics.GlyphCacheHits, RenderStatistics.GlyphCacheMisses, RenderStatistics.GlyphCacheBytes);
    }
}
