// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Text;

namespace WpfNt.Platform.Diagnostics;

/// <summary>
/// Where WPF NT's traces go (<c>WPFNT_TRACE_RENDER</c>, <c>WPFNT_TRACE_STARTUP</c>, <c>WPFNT_TRACE_SCROLL</c>, ...):
/// standard error, and the file <c>WPFNT_TRACE_FILE</c> names (appended, flushed line by line). A process without
/// standard error (a Windows GUI application started without a console or a redirection) writes to
/// <c>wpfnt-trace-&lt;process id&gt;.txt</c> in the temporary folder instead, when no file is named. docs/PERFORMANCE.md,
/// "Measuring".
/// </summary>
public static class TraceOutput
{
    private static readonly object s_lock = new();
    private static TextWriter s_file;
    private static bool s_fileOpened;
    private static bool? s_hasStandardError;

    /// <summary>Gets the trace file's path, or null (standard error only).</summary>
    public static string FilePath { get; private set; }

    /// <summary>
    /// Gets whether a trace switch is on: the variable is set to anything but empty, "0", "false" or "off" (spaces
    /// around the value, which <c>set NAME=1 &amp;&amp; app</c> leaves in cmd, do not count).
    /// </summary>
    public static bool IsOn(string variable)
    {
        string value = Environment.GetEnvironmentVariable(variable)?.Trim();
        return !string.IsNullOrEmpty(value) && value != "0" && !value.Equals("false", StringComparison.OrdinalIgnoreCase) && !value.Equals("off", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Writes a line of trace output.</summary>
    public static void WriteLine(string line) => Write(line + Environment.NewLine);

    /// <summary>Writes trace output (whole lines).</summary>
    public static void Write(string text)
    {
        lock (s_lock)
        {
            TextWriter file = File();
            if (file is not null)
            {
                try
                {
                    file.Write(text);
                    file.Flush();
                }
                catch (IOException)
                {
                }
            }

            if (HasStandardError())
            {
                Console.Error.Write(text);
                Console.Error.Flush();
            }
        }
    }

    // Lock held.
    private static bool HasStandardError()
    {
        if (s_hasStandardError is bool known)
        {
            return known;
        }

        bool has;
        try
        {
            using Stream stream = Console.OpenStandardError();
            has = stream != Stream.Null;
        }
        catch (Exception)
        {
            has = false;
        }

        s_hasStandardError = has;
        return has;
    }

    // Lock held: the file WPFNT_TRACE_FILE names, or a temporary file when there is no standard error.
    private static TextWriter File()
    {
        if (s_fileOpened)
        {
            return s_file;
        }

        s_fileOpened = true;
        string path = Environment.GetEnvironmentVariable("WPFNT_TRACE_FILE")?.Trim().Trim('"');
        if (string.IsNullOrEmpty(path) && !HasStandardError())
        {
            path = Path.Combine(Path.GetTempPath(), $"wpfnt-trace-{Environment.ProcessId}.txt");
        }

        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        try
        {
            var stream = new FileStream(Path.GetFullPath(path), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            s_file = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };
            FilePath = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            s_file = null;
            if (HasStandardError())
            {
                Console.Error.WriteLine($"WPF NT: cannot write the trace file {path}: {e.Message}");
            }
        }

        return s_file;
    }
}
