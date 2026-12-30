// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Reflection;

namespace WpfNt.Modern.Tests;

/// <summary>Marks a test method (public, parameterless, in a class deriving from <see cref="ModernTest"/>).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute
{
}

/// <summary>
/// Thrown by a test that cannot run here, with what is missing (a font, a library, a display): the test is reported as
/// skipped, not as passed.
/// </summary>
public sealed class TestSkippedException(string reason) : Exception(reason)
{
}

/// <summary>
/// Runs a test class only on the named operating systems (<see cref="OperatingSystem.IsOSPlatform(string)"/> names,
/// e.g. "Linux"); elsewhere its tests are reported as skipped.
/// </summary>
/// <summary>
/// Runs a test only when a filter names it (its class or method): tests that drive the real platform (a window
/// server) after hundreds of headless tests in one process; their workflows run them on their own.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OnlyWhenSelectedAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class OnlyOnAttribute(params string[] platforms) : Attribute
{
    public string[] Platforms { get; } = platforms;
}

/// <summary>
/// Runs the tests: <c>WpfNt.Modern.Tests [filter...]</c>, where a filter matches "Class.Method" by substring
/// (e.g. "ChipLabel", "Visual."). Exit code: the number of failures.
/// </summary>
public static class TestRunner
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Application.RunAsync, probed in a process of its own (AsyncModalTests).
        if (args.Length == 2 && args[0] == RunAsyncProbe.Argument)
        {
            return RunAsyncProbe.Run(args[1]);
        }

        // Application.ThemeMode set before anything else, probed in a process of its own (ThemeModeBeforeInitTests).
        if (args.Length == 2 && args[0] == ThemeModeProbe.Argument)
        {
            return ThemeModeProbe.Run(args[1]);
        }

        ModernTest.Initialize();
        var tests = typeof(TestRunner).Assembly.GetTypes()
            .Where(t => typeof(ModernTest).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.GetCustomAttribute<TestAttribute>() is not null).Select(m => (Type: t, Method: m)))
            .Where(x => args.Length == 0 || args.Any(a => $"{x.Type.Name}.{x.Method.Name}".Contains(a, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.Type.Name).ThenBy(x => x.Method.Name)
            .ToList();
        int failed = 0, skipped = 0;
        var watch = Stopwatch.StartNew();

        // A test that never returns (a wait on something the platform does not have) must not hold the run: after
        // WPFNT_TEST_TIMEOUT seconds (default 600) the runner names the test and exits with a failure.
        int timeout = int.TryParse(Environment.GetEnvironmentVariable("WPFNT_TEST_TIMEOUT"), out int t) && t > 0 ? t : 600;
        string current = null;
        long started = 0;
        var watchdog = new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(1000);
                string name = Volatile.Read(ref current);
                if (name is not null && Stopwatch.GetElapsedTime(Interlocked.Read(ref started)).TotalSeconds > timeout)
                {
                    Console.WriteLine($"FAIL {name}: did not finish within {timeout} s (WPFNT_TEST_TIMEOUT); the run stops here");
                    Console.Out.Flush();
                    Environment.Exit(Math.Max(1, Volatile.Read(ref failed) + 1));
                }
            }
        }) { IsBackground = true, Name = "Test watchdog" };
        // A web page has one thread (tests/WPF-NT/Wasm): no watchdog there; the page's driver has a timeout of its own.
        if (!OperatingSystem.IsBrowser())
        {
            watchdog.Start();
        }

        foreach ((Type type, MethodInfo method) in tests)
        {
            string name = $"{type.Name}.{method.Name}";
            if (type.GetCustomAttribute<OnlyOnAttribute>() is { } only && !only.Platforms.Any(OperatingSystem.IsOSPlatform))
            {
                skipped++;
                Console.WriteLine($"SKIP {name}: only on {string.Join(", ", only.Platforms)}");
                continue;
            }

            if (args.Length == 0 && method.GetCustomAttribute<OnlyWhenSelectedAttribute>() is not null)
            {
                skipped++;
                Console.WriteLine($"SKIP {name}: runs only when selected (e.g. WpfNt.Modern.Tests {type.Name})");
                continue;
            }

            Interlocked.Exchange(ref started, Stopwatch.GetTimestamp());
            Volatile.Write(ref current, name);
            var instance = (ModernTest)Activator.CreateInstance(type);
            try
            {
                method.Invoke(instance, null);
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception e) when (SkipReason(e) is { } reason)
            {
                skipped++;
                Console.WriteLine($"SKIP {name}: {reason}");
            }
            catch (Exception e)
            {
                failed++;
                Exception inner = e is TargetInvocationException { InnerException: { } ie } ? ie : e;
                Console.WriteLine($"FAIL {name}: {inner.GetType().Name}: {inner.Message}");
                Console.WriteLine(inner.StackTrace?.Split('\n').Take(int.TryParse(Environment.GetEnvironmentVariable("WPFNT_STACK"), out int n) ? n : 8).Aggregate((a, b) => a + "\n" + b));
            }
            finally
            {
                // A clock the test left in effect (it failed before disposing it) must not stop the next test's time.
                TestClock.Reset();
                instance.CloseWindows();
                Volatile.Write(ref current, null);
            }
        }

        Console.WriteLine($"{tests.Count - failed - skipped}/{tests.Count - skipped} passed in {watch.Elapsed.TotalSeconds:0.0}s" + (skipped > 0 ? $" ({skipped} skipped)" : ""));
        return failed;
    }

    /// <summary>The reason of a <see cref="TestSkippedException"/>, also one thrown on a thread of the test (wrapped).</summary>
    private static string SkipReason(Exception e)
    {
        for (; e is not null; e = e.InnerException)
        {
            if (e is TestSkippedException)
            {
                return e.Message;
            }
        }

        return null;
    }
}
