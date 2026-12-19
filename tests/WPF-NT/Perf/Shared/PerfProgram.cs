// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Perf;

/// <summary>
/// The command line shared by WpfNt.Perf (WPF NT) and WpfNt.Perf.Reference (Microsoft's WPF):
///
///   [--out dir] [--size WxH] [--frames N] [--repetitions N] [scenario filter...]   run the scenes
///   --startup-hello                                                                  show a window, report the time to its first frame, exit
///   --report results.json [more.json...] [--out dir]                                 write report.md from results
///   --check results.json --baseline baseline.json                                   fail on regressions (exit code 1)
///
/// See docs/PERFORMANCE.md.
/// </summary>
public static class PerfProgram
{
    /// <summary>Metrics the regression check compares (lower is better) and their minimal absolute change.</summary>
    private static readonly Dictionary<string, double> Gated = new(StringComparer.Ordinal)
    {
        ["render_ms_per_frame"] = 1.0,
        ["cpu_ms_per_frame"] = 2.0,
        ["ui_ms_per_frame"] = 1.0,
        ["full_render_ms"] = 3.0,
        ["alloc_kb_per_frame"] = 64.0,
        ["first_layout_ms"] = 10.0,
        ["relayout_ms"] = 10.0,
        ["startup_ms"] = 150.0,
        ["first_frame_ms"] = 150.0,
        ["switch_first_ms"] = 50.0,
        ["switch_again_ms"] = 20.0,
    };

    public static string Option(string[] args, string name, string? fallback = null)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback!;
    }

    /// <summary>The positional arguments (scenario filters): everything that is not an option or an option's value.</summary>
    public static List<string> Filters(string[] args, params string[] optionsWithValues)
    {
        var filters = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (optionsWithValues.Contains(args[i]))
            {
                i++;
            }
            else if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                filters.Add(args[i]);
            }
        }

        return filters;
    }

    /// <summary>Shows a small window and reports the time from the process start to its first frame.</summary>
    public static int StartupHello(string? output)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Hello, WPF", FontSize = 24 });
        panel.Children.Add(new TextBox { Text = "Edit me", Margin = new Thickness(0, 8, 0, 8) });
        panel.Children.Add(new Button { Content = "OK", Width = 80, HorizontalAlignment = HorizontalAlignment.Left });
        var window = new Window { Title = "Startup", Width = 400, Height = 240, Content = panel };
        window.ContentRendered += (s, e) =>
        {
            double ms;
            using (var process = Process.GetCurrentProcess())
            {
                ms = (DateTime.Now - process.StartTime).TotalMilliseconds;
            }

            string text = ms.ToString("0.0", CultureInfo.InvariantCulture);
            if (output is not null)
            {
                File.WriteAllText(output, text);
            }

            Console.WriteLine("startup_ms=" + text);
            window.Close();
        };
        return app.Run(window);
    }

    public static void Write(PerfResults results, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("implementation", results.Implementation);
        json.WriteString("platform", results.Platform);
        json.WriteString("runtime", results.Runtime);
        json.WriteString("machine", results.Machine);
        json.WriteString("date", results.Date);
        json.WriteNumber("width", results.Width);
        json.WriteNumber("height", results.Height);
        json.WriteStartArray("scenarios");
        foreach (PerfScenarioResult scenario in results.Scenarios)
        {
            json.WriteStartObject();
            json.WriteString("name", scenario.Name);
            json.WriteString("description", scenario.Description);
            if (scenario.Error is not null)
            {
                json.WriteString("error", scenario.Error);
            }

            json.WriteStartObject("metrics");
            foreach (KeyValuePair<string, double> metric in scenario.Metrics)
            {
                json.WriteNumber(metric.Key, Math.Round(metric.Value, 3));
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    public static PerfResults Read(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        string Text(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var results = new PerfResults
        {
            Implementation = Text(root, "implementation"),
            Platform = Text(root, "platform"),
            Runtime = Text(root, "runtime"),
            Machine = Text(root, "machine"),
            Date = Text(root, "date"),
            Width = root.TryGetProperty("width", out JsonElement w) ? w.GetInt32() : 0,
            Height = root.TryGetProperty("height", out JsonElement h) ? h.GetInt32() : 0,
        };
        if (root.TryGetProperty("scenarios", out JsonElement scenarios))
        {
            foreach (JsonElement s in scenarios.EnumerateArray())
            {
                var scenario = new PerfScenarioResult { Name = Text(s, "name"), Description = Text(s, "description") };
                if (s.TryGetProperty("error", out JsonElement error))
                {
                    scenario.Error = error.GetString();
                }

                if (s.TryGetProperty("metrics", out JsonElement metrics))
                {
                    foreach (JsonProperty metric in metrics.EnumerateObject())
                    {
                        scenario.Metrics[metric.Name] = metric.Value.GetDouble();
                    }
                }

                results.Scenarios.Add(scenario);
            }
        }

        return results;
    }

    /// <summary>A markdown report of one or more runs side by side (WPF NT and Microsoft's WPF, headless and windowed).</summary>
    public static string Report(IReadOnlyList<PerfResults> runs)
    {
        var md = new StringBuilder();
        md.AppendLine("# WPF NT performance");
        md.AppendLine();
        md.AppendLine("| Run | Implementation | Platform | Runtime | Window | Machine | Date |");
        md.AppendLine("|---|---|---|---|---|---|---|");
        for (int i = 0; i < runs.Count; i++)
        {
            PerfResults r = runs[i];
            md.AppendLine($"| {i + 1} | {r.Implementation} | {r.Platform} | {r.Runtime} | {r.Width}x{r.Height} | {r.Machine} | {r.Date} |");
        }

        md.AppendLine();
        md.AppendLine("Times in milliseconds (lower is better). `render` is the composition thread's render walk per frame, `cpu` the process's CPU time per frame (all threads), `ui` the scenario's change plus layout per frame, `full render` a whole-window RenderTargetBitmap, `dirty` the share of the window redrawn per frame.");
        md.AppendLine();
        var names = runs.SelectMany(r => r.Scenarios.Select(s => s.Name)).Distinct().ToList();
        foreach (string name in names)
        {
            PerfScenarioResult? any = runs.Select(r => r.Scenarios.FirstOrDefault(s => s.Name == name)).FirstOrDefault(s => s is not null);
            md.AppendLine($"## {name}");
            md.AppendLine();
            if (!string.IsNullOrEmpty(any?.Description))
            {
                md.AppendLine(any.Description);
                md.AppendLine();
            }

            var metrics = runs.SelectMany(r => r.Scenarios.Where(s => s.Name == name).SelectMany(s => s.Metrics.Keys)).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
            md.Append("| Metric |");
            foreach (PerfResults r in runs.Where(r => r.Scenarios.Any(s => s.Name == name)))
            {
                md.Append($" {r.Implementation} ({r.Platform}, {r.Runtime}) |");
            }

            md.AppendLine();
            md.Append("|---|");
            foreach (PerfResults r in runs.Where(r => r.Scenarios.Any(s => s.Name == name)))
            {
                md.Append("---:|");
            }

            md.AppendLine();
            foreach (string metric in metrics)
            {
                md.Append($"| {metric} |");
                foreach (PerfResults r in runs.Where(r => r.Scenarios.Any(s => s.Name == name)))
                {
                    PerfScenarioResult s = r.Scenarios.First(s => s.Name == name);
                    md.Append(s.Metrics.TryGetValue(metric, out double v) ? $" {Format(v)} |" : " |");
                }

                md.AppendLine();
            }

            foreach (PerfResults r in runs)
            {
                if (r.Scenarios.FirstOrDefault(s => s.Name == name)?.Error is string error)
                {
                    md.AppendLine();
                    md.AppendLine($"{r.Implementation} ({r.Platform}): error: {error}");
                }
            }

            md.AppendLine();
        }

        return md.ToString();
    }

    private static string Format(double v) => Math.Abs(v) >= 100 ? v.ToString("0", CultureInfo.InvariantCulture) : Math.Abs(v) >= 10 ? v.ToString("0.0", CultureInfo.InvariantCulture) : v.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// Compares a run with the baseline: a gated metric regresses when it exceeds the baseline by more than
    /// <paramref name="tolerance"/> (relative) and by more than its minimal absolute change; returns the regressions.
    /// </summary>
    public static List<string> Check(PerfResults run, PerfResults baseline, double tolerance, StringBuilder log)
    {
        var regressions = new List<string>();
        foreach (PerfScenarioResult b in baseline.Scenarios)
        {
            PerfScenarioResult? s = run.Scenarios.FirstOrDefault(x => x.Name == b.Name);
            if (s is null)
            {
                log.AppendLine($"{b.Name}: not run");
                continue;
            }

            if (s.Error is not null)
            {
                regressions.Add($"{b.Name}: {s.Error}");
                continue;
            }

            foreach (KeyValuePair<string, double> metric in b.Metrics)
            {
                if (!Gated.TryGetValue(metric.Key, out double minimum) || !s.Metrics.TryGetValue(metric.Key, out double value))
                {
                    continue;
                }

                double limit = Math.Max(metric.Value * (1 + tolerance), metric.Value + minimum);
                string line = $"{b.Name}.{metric.Key}: {Format(value)} (baseline {Format(metric.Value)}, limit {Format(limit)})";
                log.AppendLine(line);
                if (value > limit)
                {
                    regressions.Add(line);
                }
            }
        }

        return regressions;
    }

    /// <summary>Report and check modes; null when the arguments ask for a benchmark run.</summary>
    public static int? RunTools(string[] args, string defaultOutput)
    {
        string output = Option(args, "--out", defaultOutput);
        int report = Array.IndexOf(args, "--report");
        if (report >= 0)
        {
            var runs = args.Skip(report + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).Select(Read).ToList();
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "report.md"), Report(runs));
            Console.WriteLine(Path.Combine(output, "report.md"));
            return 0;
        }

        if (Option(args, "--check") is string check)
        {
            PerfResults run = Read(check);
            PerfResults baseline = Read(Option(args, "--baseline"));
            double tolerance = double.Parse(Option(args, "--tolerance", "0.5"), CultureInfo.InvariantCulture);
            var log = new StringBuilder();
            List<string> regressions = Check(run, baseline, tolerance, log);
            Console.Write(log);
            if (regressions.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine($"{regressions.Count} regression(s):");
                regressions.ForEach(r => Console.WriteLine("  " + r));
                return 1;
            }

            Console.WriteLine("No regressions.");
            return 0;
        }

        return null;
    }

    /// <summary>Runs the scenes and writes results.json and report.md.</summary>
    public static int RunBenchmarks(string[] args, PerfResults results, IRendererCounters? counters, string defaultOutput)
    {
        string output = Option(args, "--out", defaultOutput);
        string size = Option(args, "--size", "1920x1080");
        string[] parts = size.Split('x');
        results.Width = int.Parse(parts[0], CultureInfo.InvariantCulture);
        results.Height = int.Parse(parts[1], CultureInfo.InvariantCulture);
        results.Machine = $"{Environment.ProcessorCount} cpu, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}";
        results.Date = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(results.Runtime))
        {
            results.Runtime = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT";
        }

        if (Application.Current is null)
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

        var harness = new PerfHarness(results, counters)
        {
            Frames = int.Parse(Option(args, "--frames", "60"), CultureInfo.InvariantCulture),
            Repetitions = int.Parse(Option(args, "--repetitions", "3"), CultureInfo.InvariantCulture),
        };
        harness.Run(Filters(args, "--out", "--size", "--frames", "--repetitions", "--platform", "--baseline", "--tolerance", "--startup-output"), Console.WriteLine);
        Directory.CreateDirectory(output);
        string json = Path.Combine(output, "results.json");
        if (File.Exists(json) && Array.IndexOf(args, "--append") >= 0)
        {
            // Merges with the scenarios measured by an earlier invocation (startup runs, Northwind).
            PerfResults earlier = Read(json);
            foreach (PerfScenarioResult s in earlier.Scenarios.Where(s => results.Scenarios.All(r => r.Name != s.Name)))
            {
                results.Scenarios.Add(s);
            }
        }

        Write(results, json);
        File.WriteAllText(Path.Combine(output, "report.md"), Report(new[] { results }));
        Console.WriteLine(json);
        return results.Scenarios.Any(s => s.Error is not null) ? 2 : 0;
    }
}
