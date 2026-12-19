// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MS.Internal.WpfNt.Automation;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// The script language (docs/MCP.md, Scripts; WinForms-NT's, with WPF's names) on the shared engine: one command
    /// per line, run on the UI thread one after the other, waiting for the UI between them; a command that opens a
    /// modal dialog does not block the script (the next commands address the dialog). Used by every application's own
    /// <c>--script</c>, <c>--do</c> and <c>--shot</c> (<see cref="StartUnattended"/>) and by the MCP tool <c>run</c>.
    /// </summary>
    internal static class McpScript
    {
        internal const string Prefix = "wpf-nt: ";

        /// <summary>The exit code of a run where a step failed.</summary>
        internal const int ScriptFailed = 3;

        /// <summary>The exit code of a run that did not end within its timeout.</summary>
        internal const int TimedOut = 5;

        /// <summary>The outcome of one step: a message to show (a picture saved, a printed value), or why it failed.</summary>
        internal readonly record struct StepResult(bool Ok, string? Message, bool Print = false, bool Exit = false);

        /// <summary>The exit code the <c>exit</c> command shuts the application down with (3 once an unattended run failed).</summary>
        internal static int ExitCode { get; set; }

        /// <summary>What <c>$OUT</c> stands for (<c>--out</c>; default: the current directory).</summary>
        internal static string OutDirectory { get; set; } = Environment.CurrentDirectory;

        /// <summary>Splits a line at white space; "double quotes" keep words together.</summary>
        internal static List<string> Split(string line)
        {
            var parts = new List<string>();
            int i = 0;
            while (i < line.Length)
            {
                if (char.IsWhiteSpace(line[i]))
                {
                    i++;
                    continue;
                }

                if (line[i] == '"')
                {
                    int end = line.IndexOf('"', i + 1);
                    if (end < 0)
                    {
                        end = line.Length;
                    }

                    parts.Add(line[(i + 1)..end]);
                    i = end + 1;
                }
                else
                {
                    int end = i;
                    while (end < line.Length && !char.IsWhiteSpace(line[end]))
                    {
                        end++;
                    }

                    parts.Add(line[i..end]);
                    i = end;
                }
            }

            return parts;
        }

        /// <summary>The steps of a script: without empty lines and comments.</summary>
        internal static List<string> Steps(IEnumerable<string> lines)
            => [.. lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))];

        /// <summary>Runs one script command.</summary>
        internal static async Task<StepResult> ExecuteAsync(string line)
        {
            line = line.Replace("$OUT", OutDirectory, StringComparison.Ordinal);
            List<string> args = Split(line);
            if (args.Count == 0)
            {
                return new StepResult(true, null);
            }

            string command = args[0].ToLowerInvariant();
            string Arg(int index) => index < args.Count ? args[index] : throw new McpToolException($"'{command}' needs {index} arguments");
            string Rest(int index) => index < args.Count ? string.Join(" ", args.Skip(index)) : throw new McpToolException($"'{command}' needs {index} arguments");
            static double Coordinate(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

            switch (command)
            {
                case "wait":
                    await Task.Delay(int.Parse(Arg(1), CultureInfo.InvariantCulture)).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "wait-for":
                {
                    if (args.Count < 4)
                    {
                        throw new McpToolException("'wait-for' needs a target, a property and a value");
                    }

                    string expected = Rest(3);
                    var watch = Stopwatch.StartNew();
                    while (true)
                    {
                        string actual = await McpUi.RunAsync(() =>
                        {
                            try
                            {
                                return McpEngine.Text(McpEngine.GetProperty(McpEngine.Find(args[1]), args[2]));
                            }
                            catch (McpToolException ex)
                            {
                                // The target may not exist yet (a window that is still to open).
                                return "(" + ex.Message + ")";
                            }
                        }).ConfigureAwait(false);
                        if (string.Equals(actual, expected, StringComparison.Ordinal))
                        {
                            return new StepResult(true, null);
                        }

                        if (watch.Elapsed > TimeSpan.FromSeconds(15))
                        {
                            throw new McpToolException($"{args[1]}.{args[2]} is '{McpEngine.Shorten(actual, 120)}' after 15 s, expected '{expected}'");
                        }

                        await Task.Delay(100).ConfigureAwait(false);
                    }
                }

                case "shot":
                {
                    string path = Path.GetFullPath(Rest(1));
                    await McpUi.WaitIdleAsync(TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(30)).ConfigureAwait(false);
                    return new StepResult(true, await McpUi.RunAsync(() => Shot(path)).ConfigureAwait(false));
                }

                case "click":
                    await Action(() => McpTools.Click(McpEngine.Find(Rest(1)), doubleClick: false)).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "doubleclick" or "double-click":
                    await Action(() => McpTools.Click(McpEngine.Find(Rest(1)), doubleClick: true)).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "click-at":
                    // A click at a point of the target (logical units), negative coordinates from its right or bottom edge.
                    await Action(() => PlatformAutomationInput.Click(PlatformAutomationInput.At(McpEngine.Find(Arg(1)), Coordinate(Arg(2)), Coordinate(Arg(3))))).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "menu":
                    await Action(() => McpEngine.Menu(Rest(1))).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "type":
                    await Action(() => PlatformAutomationInput.Type(PlatformAutomationInput.ActiveSource(), Rest(1))).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "key":
                    await Action(() => PlatformAutomationInput.Press(PlatformAutomationInput.ActiveSource(), PlatformAutomationInput.ParseKeys(Arg(1)))).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "set":
                    await Action(() => SetText(McpEngine.Find(Arg(1)), args.Count > 2 ? Rest(2) : "")).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "select":
                    // The control's own select action (the same as invoke select).
                    await Action(() =>
                    {
                        DependencyObject target = McpEngine.Find(Arg(1));
                        if (!McpActions.TryRun(target, "select", new JsonObject { ["value"] = Rest(2) }, out _))
                        {
                            throw new McpToolException($"{target.GetType().Name} has no select action (wpf-nt mcp actions shows what it has)");
                        }
                    }).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "close":
                    await Action(() => (args.Count > 1
                        ? McpEngine.FindWindow(Rest(1)) ?? throw new McpToolException($"no window '{Rest(1)}' ({McpEngine.Titles()})")
                        : McpEngine.ShownWindows().FirstOrDefault() ?? throw new McpToolException("no window is shown")).Close()).ConfigureAwait(false);
                    return new StepResult(true, null);

                case "expect-title":
                    return await Check(() => McpEngine.ShownWindows().Any(w => (w.Title ?? "").Contains(Rest(1), StringComparison.Ordinal))
                        ? null : $"no window has '{Rest(1)}' in its title ({McpEngine.Titles()})").ConfigureAwait(false);

                case "expect-window" or "expect-form":
                    return await Check(() => McpEngine.FindWindow(Rest(1)) is not null ? null : $"no window '{Rest(1)}' ({McpEngine.Titles()})").ConfigureAwait(false);

                case "expect-no-window" or "expect-no-form":
                    return await Check(() => McpEngine.FindWindow(Rest(1)) is null ? null : $"the window '{Rest(1)}' is shown").ConfigureAwait(false);

                case "expect-text":
                    return await Check(() =>
                    {
                        string actual = McpEngine.TextOf(McpEngine.Find(Arg(1))) ?? "";
                        return actual.Contains(Rest(2), StringComparison.Ordinal) ? null : $"the text of {Arg(1)} is '{McpEngine.Shorten(actual, 120)}', expected to contain '{Rest(2)}'";
                    }).ConfigureAwait(false);

                case "expect":
                    return await Check(() =>
                    {
                        string expected = args.Count > 3 ? Rest(3) : "";
                        string actual = McpEngine.Text(McpEngine.GetProperty(McpEngine.Find(Arg(1)), Arg(2)));
                        return string.Equals(actual, expected, StringComparison.Ordinal) ? null : $"{Arg(1)}.{Arg(2)} is '{McpEngine.Shorten(actual, 120)}', expected '{expected}'";
                    }).ConfigureAwait(false);

                case "print":
                {
                    string value = await McpUi.RunAsync(() => McpEngine.Text(McpEngine.GetProperty(McpEngine.Find(Arg(1)), Arg(2)))).ConfigureAwait(false);
                    return new StepResult(true, $"{Arg(1)}.{Arg(2)} = {value}", Print: true);
                }

                case "exit":
                    await McpUi.RunAsync(() =>
                    {
                        McpEngine.Shutdown(ExitCode);
                        return 0;
                    }).ConfigureAwait(false);
                    return new StepResult(true, null, Exit: true);

                default:
                    throw new McpToolException("unknown command (click, doubleclick, click-at, menu, type, key, set, select, expect, expect-text, expect-title, expect-window, expect-no-window, print, shot, wait, wait-for, close, exit)");
            }

            static async Task Action(Action action)
                => await McpUi.RunActionAsync(() =>
                {
                    try
                    {
                        action();
                    }
                    catch (McpToolException)
                    {
                        throw;
                    }
                    catch (AutomationException ex)
                    {
                        throw new McpToolException(ex.Message);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        Exception cause = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;
                        McpDiagnostics.Record(cause, "script");
                        throw new McpToolException($"{cause.GetType().Name}: {cause.Message}\n{cause.StackTrace}");
                    }

                    return [];
                }).ConfigureAwait(false);

            static async Task<StepResult> Check(Func<string?> check)
            {
                string? failure = await McpUi.RunAsync(check).ConfigureAwait(false);
                return failure is null ? new StepResult(true, null) : throw new McpToolException(failure);
            }
        }

        /// <summary>The text of an element, as a user types it: Text, a PasswordBox's Password, else Content.</summary>
        private static void SetText(DependencyObject target, string text)
        {
            switch (target)
            {
                case TextBox box:
                    box.Text = text;
                    box.CaretIndex = text.Length;
                    break;
                case PasswordBox password:
                    password.Password = text;
                    break;
                case ComboBox combo:
                    combo.Text = text;
                    break;
                case Window window:
                    window.Title = text;
                    break;
                default:
                    try
                    {
                        McpEngine.SetProperty(target, "Text", JsonValue.Create(text));
                    }
                    catch (McpToolException) when (target is ContentControl)
                    {
                        McpEngine.SetProperty(target, "Content", JsonValue.Create(text));
                    }

                    break;
            }
        }

        /// <summary>
        /// The picture of the shot command: the windows' frames (every backend); on a display whose screen can be read
        /// back (X11), the screen.
        /// </summary>
        private static string Shot(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (McpAgent.PlatformName is not "Headless" && McpEngine.CaptureScreen() is { } screen)
            {
                File.WriteAllBytes(path, McpEngine.Png(screen));
                return $"screenshot: {path} ({screen.Width}x{screen.Height}, {McpAgent.PlatformName})";
            }

            McpEngine.Picture picture = McpEngine.CaptureWindows(out int windows);
            File.WriteAllBytes(path, McpEngine.Png(picture));
            return $"screenshot: {path} ({picture.Width}x{picture.Height}, {windows} windows)";
        }

        /// <summary>Waits until the UI has taken the last step in: a short pause, then idle (or a few seconds).</summary>
        internal static async Task SettleAsync()
        {
            await Task.Delay(120).ConfigureAwait(false);
            await McpUi.WaitIdleAsync(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
        }

        // ---------------------------------------------------------------------------------------------------------
        // The MCP tool "run"
        // ---------------------------------------------------------------------------------------------------------

        internal static async Task<JsonObject> RunToolAsync(JsonObject args)
        {
            bool stopOnError = McpTools.Bool(args, "stop_on_error") ?? false;
            var results = new JsonArray();
            int failed = 0;
            if (McpTools.Str(args, "script") is { Length: > 0 } script)
            {
                List<string> steps = Steps(script.Split('\n'));
                for (int i = 0; i < steps.Count; i++)
                {
                    var result = new JsonObject { ["step"] = i + 1, ["line"] = steps[i] };
                    bool exit = false;
                    try
                    {
                        StepResult step = await ExecuteAsync(steps[i]).ConfigureAwait(false);
                        result["ok"] = true;
                        if (step.Message is not null)
                        {
                            result["message"] = step.Message;
                            if (step.Print)
                            {
                                result["print"] = true;
                            }
                        }

                        exit = step.Exit;
                    }
                    catch (Exception ex) when (ex is McpToolException or FormatException or OverflowException)
                    {
                        failed++;
                        result["ok"] = false;
                        result["error"] = ex.Message;
                    }

                    results.Add(result);
                    if (exit || (failed > 0 && stopOnError))
                    {
                        break;
                    }

                    await SettleAsync().ConfigureAwait(false);
                }

                return new JsonObject { ["results"] = results, ["failed"] = failed, ["steps"] = steps.Count };
            }

            if (args["steps"] is not JsonArray list)
            {
                throw new McpToolException("run needs steps or a script");
            }

            for (int i = 0; i < list.Count; i++)
            {
                JsonObject step = list[i] as JsonObject ?? throw new McpToolException($"step {i + 1} is not {{tool, args}}");
                string tool = McpTools.Str(step, "tool") ?? throw new McpToolException($"step {i + 1} has no tool");
                var result = new JsonObject { ["step"] = i + 1, ["tool"] = tool };
                try
                {
                    if (McpCatalog.Find(tool) is { Name: "run" })
                    {
                        throw new McpToolException("run cannot run itself");
                    }

                    result["result"] = await McpTools.CallAsync(tool, (step["args"] as JsonObject)?.DeepClone() as JsonObject ?? []).ConfigureAwait(false);
                    result["ok"] = true;
                }
                catch (McpToolException ex)
                {
                    failed++;
                    result["ok"] = false;
                    result["error"] = ex.Message;
                }

                results.Add(result);
                if (failed > 0 && stopOnError)
                {
                    break;
                }

                await SettleAsync().ConfigureAwait(false);
            }

            return new JsonObject { ["results"] = results, ["failed"] = failed, ["steps"] = list.Count };
        }

        // ---------------------------------------------------------------------------------------------------------
        // App --script / --do / --shot, in the application's process
        // ---------------------------------------------------------------------------------------------------------

        private static int s_unattended;

        /// <summary>Whether the application runs a script of its own command line.</summary>
        internal static bool IsUnattended => Volatile.Read(ref s_unattended) != 0;

        /// <summary>
        /// Runs <paramref name="steps"/> once the application shows its first window (300 ms later), each when the UI
        /// has taken the previous one in; reports each failure and a summary on the standard error; exit code 3 when a
        /// step failed, 5 after <paramref name="timeoutSeconds"/>. Without <paramref name="stay"/> the application is
        /// shut down after the last step.
        /// </summary>
        internal static void StartUnattended(List<string> steps, int timeoutSeconds, bool stay)
        {
            if (Interlocked.Exchange(ref s_unattended, 1) != 0)
            {
                return;
            }

            if (!stay)
            {
                steps.Add("exit");
            }

            var state = new Unattended(steps);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => state.Report();
            if (!stay)
            {
                state.Watchdog = new Timer(_ =>
                {
                    int at = state.Next;
                    Console.Error.WriteLine(Prefix + $"script: timeout after {timeoutSeconds} s at step {at} of {steps.Count}"
                        + (at > 0 && at <= steps.Count ? $" ({steps[at - 1].Trim()})" : " (no window was shown)"));
                    // The exit code is 5: the steps that were not reached are not reported as failed on top of it.
                    state.TimedOut = true;
                    Environment.Exit(TimedOut);
                }, null, TimeSpan.FromSeconds(timeoutSeconds), Timeout.InfiniteTimeSpan);
            }

            _ = Task.Run(state.RunAsync);
        }

        private sealed class Unattended(List<string> steps)
        {
            private int _failures;
            private bool _reported;
            private volatile int _next;

            public Timer? Watchdog { get; set; }

            public bool TimedOut { get; set; }

            public int Next => _next;

            public async Task RunAsync()
            {
                // The application has not shown anything yet: wait for its first window.
                while (true)
                {
                    if (McpUi.HasUIThread)
                    {
                        try
                        {
                            if (await McpUi.RunAsync(() => McpEngine.FirstShownWindow() is not null, TimeSpan.FromSeconds(1)).ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                        catch (McpToolException)
                        {
                            // Busy starting up.
                        }
                    }

                    await Task.Delay(100).ConfigureAwait(false);
                }

                await Task.Delay(300).ConfigureAwait(false);
                await McpUi.WaitIdleAsync(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
                while (_next < steps.Count)
                {
                    int index = _next++;
                    string line = steps[index].Trim();
                    try
                    {
                        StepResult result = await ExecuteAsync(line).ConfigureAwait(false);
                        if (result.Message is not null)
                        {
                            if (result.Print)
                            {
                                Console.WriteLine(result.Message);
                            }
                            else
                            {
                                Console.Error.WriteLine(Prefix + result.Message);
                            }
                        }

                        if (result.Exit)
                        {
                            Watchdog?.Dispose();
                            await EndAsync().ConfigureAwait(false);
                            return;
                        }
                    }
                    catch (Exception ex) when (ex is McpToolException or FormatException or OverflowException)
                    {
                        _failures++;
                        Environment.ExitCode = ScriptFailed;
                        ExitCode = ScriptFailed;
                        Console.Error.WriteLine(Prefix + $"script: FAILED at step {index + 1} ({line}): {ex.Message}");
                    }

                    await SettleAsync().ConfigureAwait(false);
                }

                Watchdog?.Dispose();
                Report();
            }

            /// <summary>
            /// After exit: the application shuts down with the run's exit code (Application.Shutdown(3) when a step failed:
            /// Run returns it); one that does not end within 10 seconds is ended.
            /// </summary>
            private async Task EndAsync()
            {
                var watch = Stopwatch.StartNew();
                while (McpUi.Dispatcher is not null && watch.Elapsed < TimeSpan.FromSeconds(10))
                {
                    await Task.Delay(50).ConfigureAwait(false);
                }

                Report();
                if (McpUi.Dispatcher is not null)
                {
                    Environment.Exit(_failures > 0 ? ScriptFailed : 0);
                }
            }

            public void Report()
            {
                if (_reported)
                {
                    return;
                }

                _reported = true;
                if (TimedOut)
                {
                    Console.Error.WriteLine(Prefix + $"script: gave up after {Math.Max(0, _next - 1)} of {steps.Count} steps");
                    return;
                }

                // The last step is the "exit" added to the script: not reaching it is fine when the script closed the application.
                int pending = steps.Count - _next - (steps.Count > 0 && steps[^1] == "exit" && _next < steps.Count ? 1 : 0);
                if (pending > 0)
                {
                    _failures++;
                    Environment.ExitCode = ScriptFailed;
                    Console.Error.WriteLine(Prefix + $"script: FAILED: the application ended before step {_next + 1} ({steps[_next].Trim()})");
                }

                int run = Math.Min(_next, steps.Count);
                Console.Error.WriteLine(Prefix + (_failures == 0 ? $"script: {run} steps passed" : $"script: {_failures} FAILED of {run} steps run ({steps.Count} in the script)"));
                Console.Error.Flush();
            }
        }
    }
}
