// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace WpfNt.Perf;

/// <summary>
/// Startup to first frame of an application, in separate processes: the application writes the time from its process
/// start to its first frame into a file (WpfNt.Perf --startup-hello does it itself; any WPF NT application does it with
/// <c>WPFNT_PERF_FIRST_FRAME</c>, see <c>WpfNt.Platform.Diagnostics.RenderStatistics</c>).
/// </summary>
public static class StartupBenchmark
{
    /// <summary>
    /// Runs <paramref name="command"/> <paramref name="runs"/> times (an extra first run warms the disk cache and is
    /// reported apart as cold) and returns the median, or null with an error.
    /// </summary>
    public static (double Median, double Cold, double Min)? Measure(string command, IEnumerable<string> arguments, int runs, IDictionary<string, string>? environment, Action<string> log, out string? error)
    {
        error = null;
        var times = new List<double>();
        double cold = 0;
        for (int i = 0; i < runs + 1; i++)
        {
            string file = Path.Combine(Path.GetTempPath(), $"wpfnt-startup-{Environment.ProcessId}-{i}.txt");
            File.Delete(file);
            var info = new ProcessStartInfo(command) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            info.Environment["WPFNT_PERF_FIRST_FRAME"] = file;
            info.Environment["WPFNT_PERF_EXIT_AFTER_FIRST_FRAME"] = "1";
            info.Environment["WPFNT_STARTUP_OUTPUT"] = file;
            if (environment is not null)
            {
                foreach (KeyValuePair<string, string> pair in environment)
                {
                    info.Environment[pair.Key] = pair.Value;
                }
            }

            using Process process = Process.Start(info)!;
            process.OutputDataReceived += (s, e) => { };
            process.ErrorDataReceived += (s, e) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                error = $"{command}: no first frame within 120 s";
                return null;
            }

            if (!File.Exists(file))
            {
                error = $"{command}: exited with {process.ExitCode} before its first frame";
                return null;
            }

            double ms = double.Parse(File.ReadAllText(file).Trim(), CultureInfo.InvariantCulture);
            File.Delete(file);
            log($"  run {i}: {ms:0} ms");
            if (i == 0)
            {
                cold = ms;
            }
            else
            {
                times.Add(ms);
            }
        }

        return (PerfHarness.Median(times), cold, times.Min());
    }

    /// <summary>Measures and records a startup scenario.</summary>
    public static void Record(PerfResults results, string name, string description, string command, IEnumerable<string> arguments, int runs, IDictionary<string, string>? environment = null)
    {
        PerfScenarioResult result = results.Scenario(name);
        result.Description = description;
        Console.WriteLine($"{name}: {command} {string.Join(' ', arguments)}");
        if (Measure(command, arguments, runs, environment, Console.WriteLine, out string? error) is { } r)
        {
            result.Metrics["startup_ms"] = r.Median;
            result.Metrics["startup_min_ms"] = r.Min;
            result.Metrics["startup_cold_ms"] = r.Cold;
            Console.WriteLine($"{name}: startup_ms={r.Median:0} (min {r.Min:0}, cold {r.Cold:0})");
        }
        else
        {
            result.Error = error;
            Console.WriteLine($"{name}: FAILED {error}");
        }
    }
}
