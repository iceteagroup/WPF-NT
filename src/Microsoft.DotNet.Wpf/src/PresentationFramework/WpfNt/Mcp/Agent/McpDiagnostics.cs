// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// What the agent keeps about the application's health (docs/MCP.md): its exceptions (dispatcher operations,
    /// unhandled, unobserved tasks) and its recent console and trace output; and, when it ends, a record of both next to
    /// the registry entry (&lt;id&gt;.exit.json), so that a crash can still be read afterwards.
    /// </summary>
    internal static class McpDiagnostics
    {
        private const int MaxExceptions = 200;
        private const int MaxLines = 2000;

        private static readonly Lock s_lock = new();
        private static readonly List<JsonObject> s_exceptions = [];
        private static readonly Queue<string> s_lines = new();
        private static int s_sequence;
        private static bool s_installed;
        private static bool s_exitWritten;
        private static string? s_unhandled;

        internal static void Install()
        {
            lock (s_lock)
            {
                if (s_installed)
                {
                    return;
                }

                s_installed = true;
            }

            // Every dispatcher's exceptions, before the application's handlers (they still decide).
            System.Windows.Threading.Dispatcher.WpfNtExceptionObserver += ex => Record(ex, "dispatcher");
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    // A dispatcher's exception that nobody handled was recorded already.
                    if (!IsRecorded(ex))
                    {
                        Record(ex, "unhandled");
                    }

                    s_unhandled = ex.ToString();
                }

                if (e.IsTerminating)
                {
                    WriteExitRecord();
                }
            };
            TaskScheduler.UnobservedTaskException += (_, e) => Record(e.Exception, "unobserved-task");

            try
            {
                Console.SetOut(TextWriter.Synchronized(new Tee(Console.Out, "")));
                Console.SetError(TextWriter.Synchronized(new Tee(Console.Error, "stderr: ")));
            }
            catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
            {
            }

            Trace.Listeners.Add(new Listener());
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Exception, object> s_recorded = new();

        private static bool IsRecorded(Exception exception) => s_recorded.TryGetValue(exception, out _);

        /// <summary>Records an exception; the new ones are added to the result of the tool call that saw them.</summary>
        internal static void Record(Exception exception, string source)
        {
            try
            {
                s_recorded.AddOrUpdate(exception, source);
                lock (s_lock)
                {
                    s_exceptions.Add(new JsonObject
                    {
                        ["seq"] = ++s_sequence,
                        ["time"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                        ["source"] = source,
                        ["type"] = exception.GetType().FullName,
                        ["message"] = exception.Message,
                        ["stack"] = McpEngine.Shorten(exception.ToString(), 8000),
                    });
                    if (s_exceptions.Count > MaxExceptions)
                    {
                        s_exceptions.RemoveAt(0);
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // An observer must not throw.
            }
        }

        internal static int Sequence
        {
            get
            {
                lock (s_lock)
                {
                    return s_sequence;
                }
            }
        }

        internal static JsonArray Exceptions(int since = 0, bool clear = false)
        {
            lock (s_lock)
            {
                var result = new JsonArray(s_exceptions.Where(e => (McpWire.Int(e["seq"]) ?? 0) > since).Select(e => (JsonNode)e.DeepClone()).ToArray());
                if (clear)
                {
                    s_exceptions.Clear();
                }

                return result;
            }
        }

        internal static JsonArray Lines(int count = 200, bool clear = false)
        {
            lock (s_lock)
            {
                var result = new JsonArray(s_lines.Skip(Math.Max(0, s_lines.Count - count)).Select(l => (JsonNode)l).ToArray());
                if (clear)
                {
                    s_lines.Clear();
                }

                return result;
            }
        }

        private static void AddLine(string line)
        {
            lock (s_lock)
            {
                s_lines.Enqueue(line);
                while (s_lines.Count > MaxLines)
                {
                    s_lines.Dequeue();
                }
            }
        }

        /// <summary>The record of an application that ended: its exit code, exceptions and last output.</summary>
        internal static void WriteExitRecord()
        {
            if (s_exitWritten || string.IsNullOrEmpty(McpAgent.Id))
            {
                return;
            }

            s_exitWritten = true;
            var record = new JsonObject
            {
                ["id"] = McpAgent.Id,
                ["name"] = McpAgent.Name,
                ["pid"] = Environment.ProcessId,
                ["ended"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                ["exit_code"] = Environment.ExitCode,
                ["exceptions"] = Exceptions(),
                ["logs"] = Lines(100),
            };
            if (s_unhandled is not null)
            {
                record["unhandled"] = McpEngine.Shorten(s_unhandled, 8000);
            }

            try
            {
                McpRegistry.Write(McpAgent.Id, record, McpRegistry.ExitSuffix);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Writes through to the console and keeps the lines.</summary>
        private sealed class Tee(TextWriter inner, string prefix) : TextWriter
        {
            private readonly StringBuilder _line = new();

            public override Encoding Encoding => inner.Encoding;

            public override void Write(char value)
            {
                inner.Write(value);
                Keep(value);
            }

            public override void Write(string? value)
            {
                inner.Write(value);
                foreach (char c in value ?? "")
                {
                    Keep(c);
                }
            }

            public override void WriteLine(string? value)
            {
                inner.WriteLine(value);
                foreach (char c in value ?? "")
                {
                    Keep(c);
                }

                Keep('\n');
            }

            public override void Flush() => inner.Flush();

            private void Keep(char c)
            {
                if (c == '\n')
                {
                    AddLine(prefix + _line.ToString().TrimEnd('\r'));
                    _line.Clear();
                }
                else if (_line.Length < 4000)
                {
                    _line.Append(c);
                }
            }
        }

        private sealed class Listener : TraceListener
        {
            private readonly StringBuilder _line = new();

            public override void Write(string? message) => _line.Append(message);

            public override void WriteLine(string? message)
            {
                _line.Append(message);
                AddLine("trace: " + _line);
                _line.Clear();
            }
        }
    }
}
