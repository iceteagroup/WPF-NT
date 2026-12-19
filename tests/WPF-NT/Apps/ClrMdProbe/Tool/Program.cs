// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ClrMdProbeTool;

/// <summary>
/// The process ClrMdProbe inspects: threads whose stacks change all the time (calls of changing depth, allocations,
/// exceptions thrown and caught, calls into the runtime's native code and the operating system, locks, garbage
/// collections), so that a reader of this process's memory that does not stop it sees stacks in every state, and one
/// thread that waits. Prints "ready" once the threads run, and ends when its standard input closes or after
/// <c>--seconds n</c>.
/// </summary>
public static class Program
{
    private static readonly object s_lock = new();
    private static volatile bool s_stop;
    private static readonly ManualResetEventSlim s_waiting = new();
    private static readonly ManualResetEvent s_never = new(false);
    private static long s_work;

    public static int Main(string[] args)
    {
        int seconds = 60;
        int threads = Math.Clamp(Environment.ProcessorCount, 2, 4);
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--seconds")
            {
                seconds = int.Parse(args[i + 1]);
            }
            else if (args[i] == "--threads")
            {
                threads = int.Parse(args[i + 1]);
            }
        }

        var workers = new List<Thread>();
        for (int i = 0; i < threads; i++)
        {
            int seed = i;
            var thread = new Thread(() => ProbeToolWork(seed)) { IsBackground = true, Name = $"work {i}" };
            thread.Start();
            workers.Add(thread);
        }

        // One thread that waits: its stack does not change, so a reader always finds it.
        var waiter = new Thread(ProbeToolWait) { IsBackground = true, Name = "wait" };
        waiter.Start();
        s_waiting.Wait();

        Console.WriteLine("ready");
        Console.Out.Flush();
        var input = new Thread(() =>
        {
            try
            {
                while (Console.In.ReadLine() is not null)
                {
                }
            }
            catch (IOException)
            {
            }

            s_stop = true;
        }) { IsBackground = true };
        input.Start();
        var watch = Stopwatch.StartNew();
        long collected = 0;
        while (!s_stop && watch.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(20);
            if (watch.ElapsedMilliseconds - collected >= 300)
            {
                collected = watch.ElapsedMilliseconds;
                GC.Collect(0);
            }
        }

        s_stop = true;
        foreach (Thread worker in workers)
        {
            worker.Join(2000);
        }

        Console.WriteLine($"work={Interlocked.Read(ref s_work)}");
        return 0;
    }

    /// <summary>The method ClrMdProbe finds on a stack that does not change.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ProbeToolWait()
    {
        s_waiting.Set();
        s_never.WaitOne();
    }

    /// <summary>The method of the stacks that change.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ProbeToolWork(int seed)
    {
        var random = new Random(seed);
        string temp = Path.GetTempPath();
        while (!s_stop)
        {
            Interlocked.Add(ref s_work, Recurse(random.Next(1, 40), random, temp));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Recurse(int depth, Random random, string temp)
    {
        if (depth > 0)
        {
            return 1 + Recurse(depth - 1, random, temp);
        }

        switch (random.Next(7))
        {
            case 0:
                // Into the operating system and back (a transition frame on the stack while it lasts).
                return File.Exists(Path.Combine(temp, "clrmd-probe-tool-none")) ? 1 : 2;
            case 1:
                return Environment.TickCount64 & 3;
            case 2:
                try
                {
                    throw new InvalidOperationException("probe");
                }
                catch (InvalidOperationException e)
                {
                    return e.Message.Length;
                }

            case 3:
                lock (s_lock)
                {
                    return new byte[random.Next(16, 4096)].Length;
                }

            case 4:
                return string.Join(',', new[] { "a", "b", depth.ToString() }).Length;
            case 5:
                Thread.Yield();
                return Stopwatch.GetTimestamp() & 1;
            default:
                return new List<object> { new(), new(), random.Next() }.Count;
        }
    }
}
