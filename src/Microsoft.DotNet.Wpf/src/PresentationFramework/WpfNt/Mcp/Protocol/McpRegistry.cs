// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfNt.Mcp;

/// <summary>
/// The per-user directory where every application with MCP enabled registers itself (docs/MCP.md, "Transport and
/// discovery"): one JSON file per running application, &lt;id&gt;.json, written by the application and read by
/// <c>wpf-nt mcp</c>; &lt;id&gt;.exit.json when it ended. Shared source: compiled into PresentationFramework and into
/// the wpf-nt tool.
/// </summary>
internal static class McpRegistry
{
    /// <summary>The version of the protocol between wpf-nt mcp and the applications.</summary>
    public const int ProtocolVersion = 1;

    /// <summary>Overrides the directory (tests, several isolated sessions).</summary>
    public const string DirectoryVariable = "WPF_NT_MCP_DIR";

    /// <summary>The suffix of the record an application writes when it ends.</summary>
    public const string ExitSuffix = ".exit.json";

    /// <summary>
    /// Windows: %LOCALAPPDATA%\WPF-NT\mcp. Unix: $XDG_RUNTIME_DIR/wpf-nt/mcp, else ~/.local/state/wpf-nt/mcp.
    /// </summary>
    public static string DirectoryPath
    {
        get
        {
            string? overridden = Environment.GetEnvironmentVariable(DirectoryVariable);
            if (!string.IsNullOrEmpty(overridden))
            {
                return Path.GetFullPath(overridden);
            }

            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WPF-NT", "mcp");
            }

            string? runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (!string.IsNullOrEmpty(runtime) && Directory.Exists(runtime))
            {
                return Path.Combine(runtime, "wpf-nt", "mcp");
            }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state", "wpf-nt", "mcp");
        }
    }

    /// <summary>Creates the directory, readable by the current user only (0700 on Unix).</summary>
    public static string EnsureDirectory()
    {
        string path = DirectoryPath;
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            // %LOCALAPPDATA% is private to the user already.
            Directory.CreateDirectory(path);
        }

        return path;
    }

    /// <summary>Whether the directory (and so its entries) can be trusted: on Unix, nobody but its owner can write it.</summary>
    public static bool IsTrusted(string path)
    {
        if (!Directory.Exists(path))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        UnixFileMode mode = File.GetUnixFileMode(path);
        return (mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) == 0;
    }

    /// <summary>Writes the entry of an application atomically (a temporary file renamed), readable by its owner only.</summary>
    public static void Write(string id, JsonObject entry, string suffix = ".json")
    {
        string directory = EnsureDirectory();
        string path = Path.Combine(directory, id + suffix);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, entry.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(temporary, path, overwrite: true);
    }

    public static void Delete(string id, string suffix = ".json")
    {
        try
        {
            File.Delete(Path.Combine(DirectoryPath, id + suffix));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The entries of the directory with that suffix (not checked for life; see <see cref="IsAlive"/>): ".json" reads
    /// the registry entries (not the exit records), <see cref="ExitSuffix"/> the exit records.
    /// </summary>
    public static List<JsonObject> ReadAll(string suffix = ".json")
    {
        var entries = new List<JsonObject>();
        string directory = DirectoryPath;
        if (!IsTrusted(directory))
        {
            return entries;
        }

        foreach (string file in Directory.GetFiles(directory, "*" + suffix))
        {
            // <id>.json only: the exit records (<id>.exit.json) are not entries.
            if (suffix == ".json" && Path.GetFileNameWithoutExtension(file).Contains('.'))
            {
                continue;
            }

            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject entry && entry["id"] is not null)
                {
                    entries.Add(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Being written or removed: the next scan reads it.
            }
        }

        return entries;
    }

    /// <summary>The start time of a process as written in the entries: against a process id that was reused.</summary>
    public static string? StartTime(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Whether the process of an entry still runs (the same process: its start time matches).</summary>
    public static bool IsAlive(JsonObject entry)
    {
        if (McpWire.Int(entry["pid"]) is not int pid)
        {
            return false;
        }

        try
        {
            using Process process = Process.GetProcessById(pid);
            if (process.HasExited)
            {
                return false;
            }

            string? expected = McpWire.Text(entry["started"]);
            string? actual = StartTime(process);
            if (expected is null || actual is null)
            {
                return true;
            }

            // Times read back may differ by rounding: the same second is the same process.
            return DateTime.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime a)
                && DateTime.TryParse(actual, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime b)
                && Math.Abs((a - b).TotalSeconds) < 2;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
