// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Text.Json.Nodes;
using WpfNt.Mcp;

namespace WpfNt.Runner.Mcp;

/// <summary>
/// Starts applications as their own processes (docs/MCP.md, "Two kinds of application"): WPF NT applications directly,
/// with their own WPF NT; compiled Windows builds through <c>wpf-nt run</c> (Linux, macOS).
/// </summary>
internal static class McpLauncher
{
    /// <summary>Whether an application is built on WPF NT: its folder carries WPF NT's platform layer.</summary>
    public static bool IsWpfNtApplication(string assembly)
        => File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(assembly))!, "WpfNt.Platform.dll"));

    /// <summary>
    /// How to start an application: a WPF NT application with its apphost or dotnet, a Windows build with
    /// <c>wpf-nt run</c>. <paramref name="given"/> is what was named (App.exe, App.dll, a folder), <paramref name="assembly"/>
    /// the application's assembly.
    /// </summary>
    public static ProcessStartInfo StartInfo(string given, string assembly, IEnumerable<string> arguments, bool redirect)
    {
        var start = new ProcessStartInfo { UseShellExecute = false };
        foreach (string part in Command(given, assembly))
        {
            if (start.FileName.Length == 0)
            {
                start.FileName = part;
            }
            else
            {
                start.ArgumentList.Add(part);
            }
        }

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.WorkingDirectory = Path.GetDirectoryName(assembly)!;

        GiveDotnetRoot(start);
        if (redirect)
        {
            // An application started by the MCP server must not write into its protocol stream or read from it.
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
        }

        return start;
    }

    /// <summary>The command line that starts an application (without its own arguments).</summary>
    public static List<string> Command(string given, string assembly)
    {
        if (!IsWpfNtApplication(assembly))
        {
            if (OperatingSystem.IsWindows())
            {
                throw new McpToolException($"{Path.GetFileName(assembly)} is a Windows build without WPF NT: on Windows it runs on Microsoft's WPF (wpf-nt runs such builds on Linux and macOS)", McpWire.InvalidParams);
            }

            return [.. Program.Launcher(), "run", "--", assembly];
        }

        string full = Path.GetFullPath(given);
        if (File.Exists(full) && !full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && IsExecutable(full))
        {
            return [full];
        }

        // The apphost next to the assembly, when there is one.
        string apphost = Path.ChangeExtension(assembly, OperatingSystem.IsWindows() ? ".exe" : null).TrimEnd('.');
        if (File.Exists(apphost) && apphost != assembly && IsExecutable(apphost))
        {
            return [apphost];
        }

        return [DotnetHost(), assembly];
    }

    /// <summary>
    /// An apphost looks for .NET in DOTNET_ROOT and the default locations only: an apphost started without DOTNET_ROOT
    /// gets the .NET running wpf-nt (a private install, as a repository's .dotnet folder, is otherwise not found).
    /// </summary>
    public static void GiveDotnetRoot(ProcessStartInfo start)
    {
        if (Path.IsPathRooted(start.FileName) && !IsDotnet(start.FileName)
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_ROOT"))
            && DotnetHost() is { } host && Path.IsPathRooted(host) && File.Exists(host))
        {
            start.Environment["DOTNET_ROOT"] = Path.GetDirectoryName(host);
        }
    }

    private static bool IsDotnet(string path) => Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

    private static bool IsExecutable(string path)
        => OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;

    /// <summary>The dotnet host: the one running wpf-nt, else DOTNET_ROOT's, else the one on the PATH.</summary>
    public static string DotnetHost()
    {
        string? process = Environment.ProcessPath;
        if (process is not null && Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return process;
        }

        string name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        string? root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(root) && File.Exists(Path.Combine(root, name)))
        {
            return Path.Combine(root, name);
        }

        string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string candidate = Path.GetFullPath(Path.Combine(runtime, "..", "..", "..", name));
        return File.Exists(candidate) ? candidate : name;
    }

    /// <summary>Keeps the last lines a process wrote (when its output is redirected), for when it ends early.</summary>
    public sealed class OutputTail
    {
        private readonly Queue<string> _lines = new();

        public void Attach(Process process)
        {
            process.OutputDataReceived += (_, e) => Add(e.Data);
            process.ErrorDataReceived += (_, e) => Add(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }

        private void Add(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (_lines)
            {
                _lines.Enqueue(line);
                while (_lines.Count > 40)
                {
                    _lines.Dequeue();
                }
            }
        }

        public JsonArray Lines()
        {
            lock (_lines)
            {
                return new JsonArray([.. _lines.Select(l => (JsonNode)l)]);
            }
        }
    }

    /// <summary>Waits for the registry entry of a process started with WPF_NT_MCP_LAUNCH=<paramref name="launch"/>.</summary>
    public static async Task<JsonObject?> WaitForEntryAsync(string launch, Process? process, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            JsonObject? entry = McpRegistry.ReadAll().FirstOrDefault(e => McpWire.Text(e["launch"]) == launch);
            if (entry is not null)
            {
                return entry;
            }

            if (process is { HasExited: true })
            {
                return null;
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        return null;
    }
}
