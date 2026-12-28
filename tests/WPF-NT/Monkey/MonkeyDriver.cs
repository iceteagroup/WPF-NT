// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Monkey;

/// <summary>What the driver needs from a UI stack. The same driver runs on WinForms-NT, WPF-NT and MAUI-NT.</summary>
internal interface IMonkeyStack
{
    /// <summary>The namespaces of the stack: the first frame in one of them names a failure.</summary>
    string[] Namespaces { get; }

    /// <summary>The controls that can be tested, by full type name.</summary>
    IEnumerable<string> Targets();

    /// <summary>Starts the headless platform on this thread.</summary>
    void Start();

    /// <summary>Shows a window with the control, filled with sample data; returns the control.</summary>
    object Open(string target, Random random);

    /// <summary>Does one thing a user or an application could do; <paramref name="describe"/> gets its text before it runs.</summary>
    void Act(Random random, Action<string> describe);

    /// <summary>Closes every window that <see cref="Open"/> and the actions left open.</summary>
    void Close();

    /// <summary>Runs the loop for a moment: timers of closed windows (hover, animations) end and let go of them.</summary>
    void Idle();
}

internal sealed record Failure(string Signature, string Kind, string Target, int Seed, int Step, string Message, string[] Actions, string Stack, string? Seeds = null);

/// <summary>
///  Random but repeatable input on every control: a seed always gives the same actions. One process per control, so a
///  crash or a hang of one does not stop the others.
///
///    Monkey [--seeds 1-3] [--steps 120] [--jobs 4] [--out failures.json] [--list] [filter...]
///    Monkey --replay FullTypeName --seeds 7-7 [--steps 120]     (in this process: for a debugger, prints every action)
///    Monkey --replay FullTypeName --seeds 1-3 --hold            (stays at a leak, for dotnet-dump and its gcroot command)
///    Monkey --replay FullTypeName --seeds 1,3,1 --hold          (the seeds of a leak found after another seed failed)
///
///  Exit code: 0 without failures, 1 with failures, 2 for a wrong command line.
/// </summary>
internal static class MonkeyDriver
{
    private const string Marker = "@@monkey ";
    private const int LeakWindows = 3;
    private static readonly TimeSpan s_stepLimit = TimeSpan.FromSeconds(20);

    public static int Run(string[] args, IMonkeyStack stack)
    {
        int[] seeds = Seeds(Option(args, "--seeds") ?? "1-3");
        int steps = int.Parse(Option(args, "--steps") ?? "120", CultureInfo.InvariantCulture);
        if (Option(args, "--replay") is { } target)
        {
            return Child(stack, target, seeds, steps, verbose: !args.Contains("--quiet"), hold: args.Contains("--hold"));
        }

        string[] filters = Positional(args);
        string[] targets = [.. stack.Targets().Where(t => filters.Length == 0 || filters.Any(f => t.Contains(f, StringComparison.OrdinalIgnoreCase))).Order(StringComparer.Ordinal)];
        if (args.Contains("--list"))
        {
            Array.ForEach(targets, Console.WriteLine);
            return 0;
        }

        if (targets.Length == 0)
        {
            Console.Error.WriteLine("No control matches.");
            return 2;
        }

        Stopwatch watch = Stopwatch.StartNew();
        (int first, int last) = (seeds[0], seeds[^1]);
        ConcurrentBag<Failure> found = [];
        ConcurrentBag<string> leaksNotChecked = [];
        int completed = 0;
        Parallel.ForEach(targets, new ParallelOptions { MaxDegreeOfParallelism = int.Parse(Option(args, "--jobs") ?? "4", CultureInfo.InvariantCulture) }, t =>
        {
            // A child stops at its first failure (its state can't be trusted afterwards): the next one goes on after it.
            List<int> clean = [];
            bool leaked = false;
            for (int seed = first; seed <= last;)
            {
                (Failure? failure, int done) = Spawn(t, $"{seed}-{last}", last, steps);
                Interlocked.Add(ref completed, done - seed + 1);
                if (failure is not null)
                {
                    found.Add(failure);
                }

                leaked |= failure is { Kind: "leak" };
                clean.AddRange(Enumerable.Range(seed, done - seed + (failure is null or { Kind: "leak" } ? 1 : 0)));
                seed = done + 1;
            }

            // The failure ended the process before it looked for a leak, or left it too few closed windows to tell.
            // The seeds that pass, repeated up to three, tell it without the failure.
            if (!leaked && clean.Count <= last - first)
            {
                Failure? failure = null;
                if (clean.Count > 0)
                {
                    int[] again = [.. Enumerable.Range(0, Math.Max(LeakWindows, clean.Count)).Select(i => clean[i % clean.Count])];
                    (failure, _) = Spawn(t, string.Join(',', again), last, steps);
                }

                if (failure is not null)
                {
                    found.Add(failure);
                }

                if (clean.Count == 0 || failure is { Kind: not "leak" })
                {
                    leaksNotChecked.Add(t);
                }
            }
        });

        var groups = found.GroupBy(f => f.Signature).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToArray();
        foreach (var group in groups)
        {
            Failure f = group.OrderBy(f => f.Step).ThenBy(f => f.Target, StringComparer.Ordinal).First();
            Console.WriteLine($"{group.Count(),4}  {group.Key}");
            Console.WriteLine($"      {Short(f.Message)}");
            Console.WriteLine($"      --replay {f.Target} --seeds {f.Seeds ?? $"{f.Seed}-{f.Seed}"} --steps {steps}   (step {f.Step}: {f.Actions.LastOrDefault()})");
        }

        if (!leaksNotChecked.IsEmpty)
        {
            Console.WriteLine($"Not checked for leaks, because too many runs failed: {string.Join(", ", leaksNotChecked.Order(StringComparer.Ordinal))}");
        }

        Console.WriteLine($"{targets.Length} controls, {completed} runs of {steps} steps, {found.Count} failed runs, {groups.Length} distinct failures, {watch.Elapsed.TotalSeconds:0} s");
        if (Option(args, "--out") is { } path)
        {
            var report = new
            {
                controls = targets.Length,
                runs = completed,
                steps,
                seeds = $"{first}-{last}",
                failedRuns = found.Count,
                distinct = groups.Length,
                leaksNotChecked = leaksNotChecked.Order(StringComparer.Ordinal),
                failures = groups.Select(g => new { signature = g.Key, runs = g.Count(), targets = g.Select(f => f.Target).Distinct().Order(StringComparer.Ordinal), example = g.OrderBy(f => f.Step).ThenBy(f => f.Target, StringComparer.Ordinal).First() }),
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }

        return groups.Length == 0 ? 0 : 1;
    }

    private static int Child(IMonkeyStack stack, string target, int[] seeds, int steps, bool verbose, bool hold)
    {
        List<string> actions = [];
        int seed = seeds[0], step = 0;
        long stepStarted = Stopwatch.GetTimestamp();

        // Reports a step that never returns; the main thread can't.
        Thread watchdog = new(() =>
        {
            while (true)
            {
                Thread.Sleep(500);
                long started = Interlocked.Read(ref stepStarted);
                if (started != long.MaxValue && Stopwatch.GetElapsedTime(started) > s_stepLimit)
                {
                    string[] copy = [.. actions.ToArray()];
                    string action = copy.LastOrDefault() ?? "open";
                    Emit(new Failure($"Hang | {target} | {Verb(action)}", "hang", target, seed, step, $"No answer for {s_stepLimit.TotalSeconds:0} s", copy, ""));
                    Environment.Exit(1);
                }
            }
        }) { IsBackground = true };

        void Describe(string text)
        {
            actions.Add(text);
            Interlocked.Exchange(ref stepStarted, Stopwatch.GetTimestamp());
            if (verbose)
            {
                Console.WriteLine($"{step,4}  {text}");
            }
        }

        stack.Start();
        watchdog.Start();
        List<WeakReference> closed = [];
        foreach (int next in seeds)
        {
            seed = next;
            // Written first: when the process dies, the parent knows which seed it was.
            Console.WriteLine($"{Marker}{{\"seed\":{seed}}}");
            actions.Clear();
            step = 0;
            try
            {
                closed.Add(Session());
            }
            catch (Exception e)
            {
                Exception root = e;
                while (root is System.Reflection.TargetInvocationException { InnerException: { } inner })
                {
                    root = inner;
                }

                Emit(new Failure($"{root.GetType().Name} | {Frame(root, stack.Namespaces)}", "exception", target, seed, step, root.Message, [.. actions], root.ToString()));
                return 1;
            }
        }

        // One closed control may stay behind (the last focused one, a cache of one); all but one staying is a leak.
        int alive = closed.Count;
        Interlocked.Exchange(ref stepStarted, Stopwatch.GetTimestamp());
        for (int i = 0; i < 8 && closed.Count >= LeakWindows && alive >= closed.Count - 1; i++)
        {
            stack.Idle();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            alive = closed.Count(r => r.IsAlive);
        }

        if (closed.Count >= LeakWindows && alive >= closed.Count - 1)
        {
            if (hold)
            {
                Console.WriteLine($"{alive} of {closed.Count} closed controls are still in memory; process {Environment.ProcessId} waits (Ctrl+C ends it).");
                Interlocked.Exchange(ref stepStarted, long.MaxValue);
                Thread.Sleep(Timeout.Infinite);
            }

            Emit(new Failure($"Leak | {target}", "leak", target, seed, steps, $"{alive} of {closed.Count} closed controls are still in memory", [], "", string.Join(',', seeds)));
            return 1;
        }

        return 0;

        // Its own frame: no local keeps the control alive.
        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Session()
        {
            Random random = new(seed);
            Describe("open");
            WeakReference control = new(stack.Open(target, random));
            for (step = 1; step <= steps; step++)
            {
                stack.Act(random, Describe);
            }

            Describe("close");
            stack.Close();
            return control;
        }
    }

    private static (Failure? Failure, int Done) Spawn(string target, string seeds, int last, int steps)
    {
        ProcessStartInfo info = new(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            info.ArgumentList.Add(typeof(MonkeyDriver).Assembly.Location);
        }

        foreach (string a in (string[])["--replay", target, "--seeds", seeds, "--steps", steps.ToString(CultureInfo.InvariantCulture), "--quiet"])
        {
            info.ArgumentList.Add(a);
        }

        // A dump of every crash would fill the disk.
        info.Environment["DOTNET_DbgEnableMiniDump"] = "0";
        using Process process = Process.Start(info)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        Failure? failure = null;
        int seed = Seeds(seeds)[0];
        while (process.StandardOutput.ReadLine() is { } line)
        {
            if (!line.StartsWith(Marker, StringComparison.Ordinal))
            {
                continue;
            }

            string json = line[Marker.Length..];
            if (json.StartsWith("{\"seed\"", StringComparison.Ordinal))
            {
                using JsonDocument document = JsonDocument.Parse(json);
                seed = document.RootElement.GetProperty("seed").GetInt32();
            }
            else
            {
                failure = JsonSerializer.Deserialize<Failure>(json);
            }
        }

        process.WaitForExit();
        if (failure is null && process.ExitCode != 0)
        {
            // Stack overflow, fail-fast, an exception on another thread: the runtime wrote the stack to the error stream.
            string text = error.Result;
            string[] lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string frame = lines.FirstOrDefault(l => l.StartsWith("at ", StringComparison.Ordinal) && !l.StartsWith("at System.Runtime", StringComparison.Ordinal)) ?? "?";
            failure = new Failure($"Crash {process.ExitCode} | {CutFrame(frame)}", "crash", target, seed, 0, lines.FirstOrDefault() ?? "", [], text.Length > 6000 ? text[..6000] : text);
        }

        return (failure, failure is { Kind: "leak" } || failure is null ? last : seed);
    }

    private static void Emit(Failure failure)
    {
        Console.WriteLine(Marker + JsonSerializer.Serialize(failure));
        Console.Out.Flush();
    }

    private static string Frame(Exception e, string[] namespaces)
    {
        string[] frames = (e.StackTrace ?? "").Split('\n', StringSplitOptions.TrimEntries);
        return CutFrame(frames.FirstOrDefault(f => namespaces.Any(n => f.StartsWith("at " + n, StringComparison.Ordinal))) ?? frames.FirstOrDefault() ?? "?");
    }

    // "at A.B.C(Int32 x) in /path/File.cs:line 12" => "A.B.C": the same failure keeps its name when lines move.
    private static string CutFrame(string frame)
    {
        frame = frame.StartsWith("at ", StringComparison.Ordinal) ? frame[3..] : frame;
        int end = frame.IndexOf('(');
        return end > 0 ? frame[..end] : frame;
    }

    private static string Verb(string action) => action.Split(' ')[0];

    private static string Short(string text)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length > 160 ? text[..160] + "..." : text;
    }

    // "1-3", or a list for a replay: "1,3,1".
    private static int[] Seeds(string text)
    {
        if (text.Contains(','))
        {
            return [.. text.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture))];
        }

        string[] parts = text.Split('-');
        int first = int.Parse(parts[0], CultureInfo.InvariantCulture);
        int last = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : first;
        return [.. Enumerable.Range(first, last - first + 1)];
    }

    private static string? Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string[] Positional(string[] args)
    {
        List<string> rest = [];
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--seeds" or "--steps" or "--jobs" or "--out" or "--replay")
            {
                i++;
            }
            else if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                rest.Add(args[i]);
            }
        }

        return [.. rest];
    }
}
