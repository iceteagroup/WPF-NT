// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Diagnostics.Runtime;

namespace ClrMdProbe;

/// <summary>
/// A Windows WPF application that inspects a .NET process it started with ClrMD, as LINQPad tracks its running
/// queries: <see cref="DataTarget.AttachToProcess(int, bool, DataTargetOptions?)"/> without suspending, then the
/// managed stacks of the process's threads, again and again from thread pool threads, while the process runs
/// (tool/ClrMdProbeTool.exe). Exit code: the number of failed checks; the failure this covers is a crash of this
/// process inside the runtime's data access library (docs/COMPATIBILITY.md, "In-process ClrMD").
/// <c>--seconds n</c> sets how long it walks (default 8), <c>--walkers n</c> how many thread pool threads take turns
/// (default 2), <c>--threads n</c> how many threads of the tool work (0: it only waits), <c>--suspend</c> attaches
/// with suspension (ptrace), for comparison.
/// </summary>
public static class Program
{
    private static int s_checks;
    private static int s_failures;

    [STAThread]
    public static int Main(string[] args)
    {
        // A WPF application: the desktop runtime (and on Linux and macOS its compatibility layer) is loaded.
        _ = typeof(Application);
        string tool = Path.Combine(AppContext.BaseDirectory, "tool", "ClrMdProbeTool.exe");
        double seconds = 8;
        int walkers = 2;
        string? threads = null;
        bool suspend = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--seconds" && i + 1 < args.Length)
            {
                seconds = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (args[i] == "--walkers" && i + 1 < args.Length)
            {
                walkers = int.Parse(args[++i]);
            }
            else if (args[i] == "--threads" && i + 1 < args.Length)
            {
                threads = args[++i];
            }
            else if (args[i] == "--suspend")
            {
                suspend = true;
            }
            else
            {
                tool = args[i];
            }
        }

        try
        {
            Run(tool, seconds, walkers, threads, suspend);
        }
        catch (Exception e)
        {
            Fail($"unexpected {e.GetType().Name}: {e.Message}");
        }

        if (!OperatingSystem.IsWindows())
        {
            object? status = AppContext.GetData("WpfNt.Win32Compat.DacFaults");
            Console.WriteLine($"info .NET {Environment.Version}; faults in the data access library are {status ?? "not handled (no compatibility layer in this process)"}");
        }

        Console.WriteLine($"ClrMdProbe: {s_checks} checks, {s_failures} failed");
        return s_failures;
    }

    private static void Run(string tool, double seconds, int walkers, string? threads, bool suspend)
    {
        Check(File.Exists(tool), $"{tool} exists");
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add("--seconds");
        start.ArgumentList.Add(((int)seconds + 60).ToString());
        if (threads is not null)
        {
            start.ArgumentList.Add("--threads");
            start.ArgumentList.Add(threads);
        }

        using Process process = Process.Start(start)!;
        try
        {
            Check(process.StandardOutput.ReadLine() == "ready", "the tool runs");

            // What LINQPad does for a running query: attach without suspending the process.
            using DataTarget target = DataTarget.AttachToProcess(process.Id, suspend);
            Check(target.ClrVersions.Length == 1, $"one .NET runtime in the tool ({target.ClrVersions.Length})");
            ClrInfo clr = target.ClrVersions[0];
            Console.WriteLine($"info the tool's runtime: {clr.Flavor}, {clr.ModuleInfo.FileName}");
            using ClrRuntime runtime = clr.CreateRuntime();

            long walks = 0, frames = 0, withWork = 0, withWait = 0, errors = 0;
            string? firstError = null;
            object gate = new();
            var watch = Stopwatch.StartNew();
            Task[] tasks = Enumerable.Range(0, walkers).Select(_ => Task.Run(() =>
            {
                while (watch.Elapsed.TotalSeconds < seconds && !process.HasExited)
                {
                    // One reader at a time, as an application that polls does; which thread pool thread it is changes.
                    lock (gate)
                    {
                        try
                        {
                            runtime.FlushCachedData();
                            foreach (ClrThread thread in runtime.Threads)
                            {
                                bool work = false, wait = false;
                                int count = 0;
                                foreach (ClrStackFrame frame in thread.EnumerateStackTrace().Take(400))
                                {
                                    count++;
                                    string? method = frame.Method?.Name;
                                    work |= method == "ProbeToolWork";
                                    wait |= method == "ProbeToolWait";
                                }

                                walks++;
                                frames += count;
                                withWork += work ? 1 : 0;
                                withWait += wait ? 1 : 0;
                            }
                        }
                        catch (Exception e)
                        {
                            // A process that runs while it is read gives inconsistent data: errors are expected, crashes are not.
                            errors++;
                            firstError ??= $"{e.GetType().Name}: {e.Message}";
                        }
                    }

                    Thread.Yield();
                }
            })).ToArray();
            Task.WaitAll(tasks);

            Console.WriteLine($"info {walks} stack walks in {watch.Elapsed.TotalSeconds:0.0} s, {frames} frames, {withWait} stacks with ProbeToolWait, {withWork} with ProbeToolWork, {errors} errors{(firstError is null ? string.Empty : $" (first: {firstError})")}");
            if (AppContext.GetData("WpfNt.Win32Compat.DacFaults.Recovered") is Func<long> recovered)
            {
                // WPF NT's compatibility layer: how often the data access library faulted and the call failed instead.
                Console.WriteLine($"info {recovered()} faults in the data access library became failed calls");
            }

            Check(!process.HasExited, "the tool still runs");
            Check(walks > 0 && frames > 0, "stacks were walked");
            Check(withWait > 0, "the waiting thread's method is on its stack");
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(5000))
                {
                    process.Kill();
                }
            }
            catch (Exception e) when (e is InvalidOperationException or IOException)
            {
            }
        }

        // The data target is disposed (ClrMD unloads the data access library): threads that end afterwards must not crash.
        var thread = new Thread(() => { });
        thread.Start();
        thread.Join();
        Check(true, "a thread ends after the data target is disposed");
    }

    private static void Check(bool condition, string what)
    {
        if (condition)
        {
            s_checks++;
            Console.WriteLine($"ok   {what}");
        }
        else
        {
            Fail(what);
        }
    }

    private static void Fail(string what)
    {
        s_checks++;
        s_failures++;
        Console.WriteLine($"FAIL {what}");
    }
}
