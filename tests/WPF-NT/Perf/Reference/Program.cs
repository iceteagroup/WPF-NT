// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;

namespace WpfNt.Perf;

/// <summary>
/// The benchmark scenes on Microsoft's WPF (Windows only), for the comparison with WPF NT (docs/PERFORMANCE.md):
///
///   WpfNt.Perf.Reference [--out dir] [--size WxH] [--frames N] [--repetitions N] [filter...]
///   WpfNt.Perf.Reference --bindings [--counts 1000,10000,100000] [--repetitions N] [--label name] [--out dir] [filter...]
///   WpfNt.Perf.Reference --startup [--runs N] [--out dir] [--append]
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string defaultOutput = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "perf-wpf");
        if (PerfProgram.RunTools(args, defaultOutput) is int code)
        {
            return code;
        }

        if (Array.IndexOf(args, "--startup-hello") >= 0)
        {
            return PerfProgram.StartupHello(PerfProgram.Option(args, "--startup-output") ?? Environment.GetEnvironmentVariable("WPFNT_STARTUP_OUTPUT"));
        }

        if (Array.IndexOf(args, "--bindings") >= 0)
        {
            return BindingBenchmark.Main(args, "wpf");
        }

        var results = new PerfResults { Implementation = "WPF", Platform = "Windows", Runtime = "JIT" };
        string output = PerfProgram.Option(args, "--out", defaultOutput);
        string json = Path.Combine(output, "results.json");
        if (Array.IndexOf(args, "--startup") >= 0)
        {
            if (Array.IndexOf(args, "--append") >= 0 && File.Exists(json))
            {
                results = PerfProgram.Read(json);
            }

            int runs = int.Parse(PerfProgram.Option(args, "--runs", "5"), CultureInfo.InvariantCulture);
            StartupBenchmark.Record(results, "startup-hello", "A window with a text block, a text box and a button: process start to first frame", Environment.ProcessPath!, new[] { "--startup-hello" }, runs);
            Directory.CreateDirectory(output);
            PerfProgram.Write(results, json);
            File.WriteAllText(Path.Combine(output, "report.md"), PerfProgram.Report(new[] { results }));
            return 0;
        }

        return PerfProgram.RunBenchmarks(args, results, null, defaultOutput);
    }
}
