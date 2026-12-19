// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfNt.Mcp;

namespace WpfNt.Runner.Mcp;

/// <summary>
/// What the MCP server and the command line share (docs/MCP.md): discovers the applications in the registry directory,
/// chooses the one a call addresses, starts, restarts and ends them, and forwards the application's tools. Nothing is
/// kept between calls but the application used last, so applications and wpf-nt mcp start and end in any order.
/// </summary>
internal sealed class McpHub
{
    private static readonly TimeSpan s_connectTimeout = TimeSpan.FromSeconds(5);
    private readonly Dictionary<int, Process> _started = [];
    private readonly Dictionary<int, McpLauncher.OutputTail> _output = [];
    private string? _lastUsed;

    /// <summary>
    /// Whether applications started here have their output redirected: always (the MCP server's standard output is the
    /// protocol, and a command line's must end when the command does). The application's output stays readable with
    /// the logs tool.
    /// </summary>
    public bool RedirectOutput { get; init; } = true;

    /// <summary>
    /// The one application this hub serves (wpf-nt mcp --app, WPF_NT_MCP_APP): its pid, id, name#2 or name. Every tool
    /// acts on it, another application is refused, and the tools that manage applications are off. Its first call waits
    /// for it to register (<see cref="PinWait"/>): an assistant may start before the application it was given.
    /// </summary>
    public string? Pinned { get; init; }

    /// <summary>How long a call waits for the pinned application to register.</summary>
    public TimeSpan PinWait { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The application a call addresses when it names none (the CLI with WPF_NT_MCP_APP).</summary>
    public string? DefaultApp { get; init; }

    /// <summary>A running application: its registry entry and the name it is shown with (name#2 for a second instance).</summary>
    public sealed record App(JsonObject Entry, string DisplayName)
    {
        public string Id => McpWire.Text(Entry["id"]) ?? "";

        public string Name => McpWire.Text(Entry["name"]) ?? "?";

        public int Pid => McpWire.Int(Entry["pid"]) ?? 0;

        /// <summary>The application's own process id (a bridged application's entry has the bridge's as pid).</summary>
        public int AppPid => McpWire.Int(Entry["app_pid"]) ?? Pid;

        public bool ViaBridge => Entry["bridge"] is not null;
    }

    /// <summary>The applications whose process runs, oldest first; the entries of ended processes are removed.</summary>
    public static List<App> Discover()
    {
        var alive = new List<JsonObject>();
        foreach (JsonObject entry in McpRegistry.ReadAll())
        {
            if (McpRegistry.IsAlive(entry))
            {
                alive.Add(entry);
            }
            else if (McpWire.Text(entry["id"]) is { } stale)
            {
                McpRegistry.Delete(stale);
            }
        }

        // Old exit records go.
        foreach (JsonObject record in McpRegistry.ReadAll(McpRegistry.ExitSuffix))
        {
            if (DateTime.TryParse(McpWire.Text(record["ended"]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime ended)
                && DateTime.UtcNow - ended > TimeSpan.FromDays(1) && McpWire.Text(record["id"]) is { } id)
            {
                McpRegistry.Delete(id, McpRegistry.ExitSuffix);
            }
        }

        alive.Sort((a, b) => string.CompareOrdinal(McpWire.Text(a["started"]) ?? "", McpWire.Text(b["started"]) ?? "")
            is var order and not 0 ? order : (McpWire.Int(a["pid"]) ?? 0).CompareTo(McpWire.Int(b["pid"]) ?? 0));
        var apps = new List<App>();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonObject entry in alive)
        {
            string name = McpWire.Text(entry["name"]) ?? "?";
            int count = counts[name] = counts.GetValueOrDefault(name) + 1;
            apps.Add(new App(entry, count == 1 ? name : $"{name}#{count}"));
        }

        return apps;
    }

    /// <summary>The application a call addresses: by id, pid, name#n or name; none given: the only one, else the one used last.</summary>
    public App Select(string? spec)
    {
        List<App> apps = Discover();
        App? app;
        if (string.IsNullOrWhiteSpace(spec))
        {
            app = apps.Count == 1 ? apps[0] : apps.FirstOrDefault(a => a.Id == _lastUsed);
            if (app is null)
            {
                throw new McpToolException(apps.Count == 0
                    ? "no WPF NT application with MCP is running: start one with apps_launch, or run it with WPF_NT_MCP=1 (or Application.EnableMcp())"
                    : $"{apps.Count} applications are running: say which with app ({string.Join(", ", apps.Select(a => $"{a.DisplayName} pid {a.AppPid}"))})");
            }
        }
        else
        {
            spec = spec.Trim();
            app = apps.FirstOrDefault(a => a.Id == spec)
                ?? apps.FirstOrDefault(a => int.TryParse(spec, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && a.AppPid == pid)
                ?? apps.FirstOrDefault(a => a.DisplayName.Equals(spec, StringComparison.OrdinalIgnoreCase));
            if (app is null)
            {
                List<App> named = [.. apps.Where(a => a.Name.Equals(spec, StringComparison.OrdinalIgnoreCase))];
                app = named.Count == 1 ? named[0] : named.FirstOrDefault(a => a.Id == _lastUsed) ?? named.FirstOrDefault();
            }

            if (app is null)
            {
                string ended = ExitRecord(spec) is { } record ? $" It ended at {record["ended"]} with exit code {record["exit_code"]}: exceptions and logs still answer for it." : "";
                throw new McpToolException($"no application '{spec}' is running.{ended} Running: {(apps.Count == 0 ? "none" : string.Join(", ", apps.Select(a => a.DisplayName)))}");
            }
        }

        _lastUsed = app.Id;
        return app;
    }

    /// <summary>The record an application left when it ended (its exceptions and last output), by id, pid or name.</summary>
    public static JsonObject? ExitRecord(string? spec)
    {
        List<JsonObject> records = McpRegistry.ReadAll(McpRegistry.ExitSuffix);
        records.Sort((a, b) => string.CompareOrdinal(McpWire.Text(b["ended"]) ?? "", McpWire.Text(a["ended"]) ?? ""));
        return string.IsNullOrWhiteSpace(spec)
            ? records.FirstOrDefault()
            : records.FirstOrDefault(r => McpWire.Text(r["id"]) == spec || r["pid"]?.ToJsonString() == spec
                || string.Equals(McpWire.Text(r["name"]), spec.Split('#')[0], StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Calls
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>A tool by name: the hub's own, or forwarded to the application.</summary>
    public async Task<JsonObject> CallAsync(string name, JsonObject args)
    {
        McpTool tool = McpCatalog.Find(name) ?? throw new McpToolException($"unknown tool '{name}' (wpf-nt mcp tools)", McpWire.MethodNotFound);
        if (Pinned is not null)
        {
            if (tool.Scope == McpToolScope.Server)
            {
                throw new McpToolException($"this server is attached to one application ({Pinned}): '{tool.Name}' is not available", McpWire.MethodNotFound);
            }

            string? asked = Str(args, "app");
            if (!string.IsNullOrEmpty(asked) && !asked.Equals(Pinned, StringComparison.OrdinalIgnoreCase))
            {
                throw new McpToolException($"this server is attached to {Pinned}, not {asked}");
            }

            args["app"] = Pinned;
            await WaitForPinnedAsync(tool.Name is "exceptions" or "logs").ConfigureAwait(false);
        }
        else if (string.IsNullOrEmpty(Str(args, "app")) && !string.IsNullOrEmpty(DefaultApp) && tool.Scope == McpToolScope.Application)
        {
            args["app"] = DefaultApp;
        }

        switch (tool.Name)
        {
            case "apps_list":
                return await ListAsync().ConfigureAwait(false);
            case "apps_wait":
                return await WaitForAppAsync(Str(args, "name"), Timeout(args, 30000)).ConfigureAwait(false);
            case "apps_launch":
                return await LaunchAsync(args).ConfigureAwait(false);
            case "apps_restart":
                return await RestartAsync(args).ConfigureAwait(false);
            case "apps_terminate":
                return await TerminateAsync(Select(Str(args, "app")), McpWire.Bool(args["force"]) ?? false, Timeout(args, 5000)).ConfigureAwait(false);
        }

        string? spec = Str(args, "app");
        var forwarded = (JsonObject)args.DeepClone();
        forwarded.Remove("app");

        // An application that ended still answers for its exceptions and its output, from its exit record.
        if (tool.Name is "exceptions" or "logs" && !string.IsNullOrEmpty(spec) && !Discover().Any(a => Answers(a, spec))
            && ExitRecord(spec) is { } record)
        {
            return tool.Name == "exceptions"
                ? new JsonObject { ["ended"] = record["ended"]?.DeepClone(), ["exit_code"] = record["exit_code"]?.DeepClone(), ["exceptions"] = record["exceptions"]?.DeepClone(), ["unhandled"] = record["unhandled"]?.DeepClone() }
                : new JsonObject { ["ended"] = record["ended"]?.DeepClone(), ["lines"] = record["logs"]?.DeepClone() };
        }

        App app = Select(spec);
        if (tool.Name == "wait" && Str(args, "for") == "exit")
        {
            return await WaitForExitAsync(app, Timeout(args, 15000)).ConfigureAwait(false);
        }

        // A picture to save is saved here, not by the application (which may be a browser page).
        string? savePath = null;
        if (tool.Name == "screenshot")
        {
            savePath = Str(forwarded, "path");
            forwarded.Remove("path");
        }

        TimeSpan timeout = TimeSpan.FromMilliseconds((Timeout(args, 15000) ?? 15000) + 60000);
        await using McpClient client = await McpClient.ConnectAsync(app.Entry, s_connectTimeout).ConfigureAwait(false);
        JsonObject result = await client.CallAsync(tool.Name, forwarded, timeout).ConfigureAwait(false);
        result["app"] = app.DisplayName;
        if (savePath is not null && result["image"] is JsonObject image)
        {
            string full = Path.GetFullPath(savePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, Convert.FromBase64String(McpWire.Text(image["data"]) ?? "")).ConfigureAwait(false);
            result.Remove("image");
            result["path"] = full;
        }

        return result;
    }

    /// <summary>Whether an application answers to a spec: its id, pid (its own pid behind the bridge), name#2 or name.</summary>
    private static bool Answers(App app, string spec)
        => app.Id == spec || app.DisplayName.Equals(spec, StringComparison.OrdinalIgnoreCase) || app.Name.Equals(spec, StringComparison.OrdinalIgnoreCase)
            || int.TryParse(spec, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && (app.Pid == pid || app.AppPid == pid);

    /// <summary>
    /// Waits until the pinned application is registered (it may still be starting), for at most <see cref="PinWait"/>;
    /// fails at once when it is a pid and that process is gone. An ended application still answers exceptions and logs.
    /// </summary>
    private async Task WaitForPinnedAsync(bool endedIsFine)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            if (Discover().Any(a => Answers(a, Pinned!)))
            {
                return;
            }

            if (endedIsFine && ExitRecord(Pinned) is not null)
            {
                return;
            }

            if (int.TryParse(Pinned, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && !ProcessRuns(pid))
            {
                string ended = ExitRecord(Pinned) is { } record ? $": it ended at {record["ended"]} with exit code {record["exit_code"]} (exceptions and logs still answer for it)" : "";
                throw new McpToolException($"the application with pid {pid} is not running{ended}");
            }

            if (watch.Elapsed > PinWait)
            {
                throw new McpToolException($"the application {Pinned} has not registered within {PinWait.TotalSeconds:0} s: does it call Application.EnableMcp() (or run with WPF_NT_MCP=1)?");
            }

            await Task.Delay(200).ConfigureAwait(false);
        }
    }

    private static bool ProcessRuns(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static string? Str(JsonObject args, string name) => args[name] switch
    {
        null => null,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonNode node => node.ToJsonString(),
    };

    private static int? Timeout(JsonObject args, int fallback) => args["timeout"] switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.Number => (int)McpWire.Number(value),
        JsonValue value when int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) => parsed,
        _ => fallback,
    };

    // ---------------------------------------------------------------------------------------------------------
    // Discovery
    // ---------------------------------------------------------------------------------------------------------

    private static async Task<JsonObject> ListAsync()
    {
        List<App> apps = Discover();
        List<Task<JsonObject>> pings = [.. apps.Select(async app =>
        {
            var node = new JsonObject
            {
                ["app"] = app.DisplayName,
                ["name"] = app.Name,
                ["id"] = app.Id,
                ["pid"] = app.AppPid,
                ["platform"] = app.Entry["platform"]?.DeepClone(),
                ["started"] = app.Entry["started"]?.DeepClone(),
                ["readonly"] = app.Entry["readonly"]?.DeepClone(),
            };
            if (app.ViaBridge)
            {
                node["bridge"] = true;
            }

            try
            {
                await using McpClient client = await McpClient.ConnectAsync(app.Entry, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                JsonObject ping = await client.RequestAsync("ping", null, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                node["state"] = ping["ui"]?.DeepClone();
                node["windows"] = ping["windows"]?.DeepClone();
                node["uptime_s"] = ping["uptime_s"]?.DeepClone();
                node["platform"] = ping["platform"]?.DeepClone() ?? node["platform"]?.DeepClone();
            }
            catch (McpToolException ex)
            {
                node["state"] = "unreachable";
                node["error"] = ex.Message;
            }

            return node;
        })];
        JsonObject[] nodes = await Task.WhenAll(pings).ConfigureAwait(false);

        var ended = new JsonArray();
        foreach (JsonObject record in McpRegistry.ReadAll(McpRegistry.ExitSuffix)
            .Where(r => DateTime.TryParse(McpWire.Text(r["ended"]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime t) && DateTime.UtcNow - t < TimeSpan.FromMinutes(30))
            .OrderByDescending(r => McpWire.Text(r["ended"]), StringComparer.Ordinal).Take(10))
        {
            ended.Add(new JsonObject
            {
                ["name"] = record["name"]?.DeepClone(),
                ["id"] = record["id"]?.DeepClone(),
                ["ended"] = record["ended"]?.DeepClone(),
                ["exit_code"] = record["exit_code"]?.DeepClone(),
                ["exceptions"] = (record["exceptions"] as JsonArray)?.Count ?? 0,
            });
        }

        return new JsonObject
        {
            ["apps"] = new JsonArray([.. nodes]),
            ["recently_ended"] = ended,
            ["directory"] = McpRegistry.DirectoryPath,
        };
    }

    private async Task<JsonObject> WaitForAppAsync(string? name, int? timeoutMs)
    {
        var watch = Stopwatch.StartNew();
        TimeSpan timeout = TimeSpan.FromMilliseconds(timeoutMs ?? 30000);
        while (true)
        {
            App? app = Discover().LastOrDefault(a => string.IsNullOrEmpty(name) || a.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || a.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (app is not null)
            {
                _lastUsed = app.Id;
                return Summary(app);
            }

            if (watch.Elapsed > timeout)
            {
                throw new McpToolException($"no application{(name is null ? "" : $" '{name}'")} registered within {timeout.TotalSeconds:0} s");
            }

            await Task.Delay(200).ConfigureAwait(false);
        }
    }

    private static JsonObject Summary(App app) => new()
    {
        ["app"] = app.DisplayName,
        ["name"] = app.Name,
        ["id"] = app.Id,
        ["pid"] = app.AppPid,
        ["platform"] = app.Entry["platform"]?.DeepClone(),
    };

    // ---------------------------------------------------------------------------------------------------------
    // Processes
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The value of WPFNT_PLATFORM for a platform named as apps_launch names them.</summary>
    internal static string PlatformVariable(string platform) => platform.ToLowerInvariant() switch
    {
        "headless" => "Headless",
        "x11" => "X11",
        "wayland" => "Wayland",
        "sdl" or "sdl3" => "Sdl",
        "windows" or "win32" => "Windows",
        "macos" or "mac" => "MacOS",
        _ => platform,
    };

    private async Task<JsonObject> LaunchAsync(JsonObject args)
    {
        string given = Str(args, "path") ?? throw new McpToolException("apps_launch needs the path of the application");
        AppTarget target = AppInspector.Resolve(given, null);
        if (target.Kind != AppKind.FrameworkDependent || target.EntryAssembly is null)
        {
            throw new McpToolException(target.Problem ?? $"{given} cannot be started", McpWire.InvalidParams);
        }

        string[] arguments = args["args"] is JsonArray list ? [.. list.Select(a => McpWire.Text(a) ?? a?.ToJsonString() ?? "")] : [];
        ProcessStartInfo start = McpLauncher.StartInfo(given, target.EntryAssembly, arguments, RedirectOutput);

        string launch = Guid.NewGuid().ToString("N");
        start.Environment["WPF_NT_MCP"] = Str(args, "name") is { Length: > 0 } name ? name : "1";
        start.Environment["WPF_NT_MCP_LAUNCH"] = launch;
        string? platform = Str(args, "platform");
        if (platform is null && (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            // No display here: headless.
            platform = "headless";
        }

        if (platform is not null)
        {
            start.Environment["WPFNT_PLATFORM"] = PlatformVariable(platform);
        }

        if (args["scale"] is JsonNode scale)
        {
            start.Environment["WPFNT_HEADLESS_SCALE"] = McpWire.Text(scale) ?? scale.ToJsonString();
        }

        if (Str(args, "screen") is { Length: > 0 } screen)
        {
            start.Environment["WPFNT_HEADLESS_SCREEN"] = screen;
        }

        if (Str(args, "theme") is { Length: > 0 } theme)
        {
            start.Environment["WPFNT_THEME"] = theme;
        }

        if (Str(args, "culture") is { Length: > 0 } culture)
        {
            start.Environment["LANG"] = culture.Replace('-', '_') + ".UTF-8";
            start.Environment["LC_ALL"] = culture.Replace('-', '_') + ".UTF-8";
            start.Environment["DOTNET_SYSTEM_GLOBALIZATION_PREDEFINED_CULTURES_ONLY"] = "false";
        }

        if (args["env"] is JsonObject environment)
        {
            foreach ((string key, JsonNode? value) in environment)
            {
                start.Environment[key] = value is null ? null : McpWire.Text(value) ?? value.ToJsonString();
            }
        }

        if (Str(args, "cwd") is { Length: > 0 } cwd)
        {
            start.WorkingDirectory = Path.GetFullPath(cwd);
        }

        return await StartAndWaitAsync(start, launch, McpWire.Bool(args["wait"]) ?? true, Timeout(args, 60000) ?? 60000).ConfigureAwait(false);
    }

    private async Task<JsonObject> StartAndWaitAsync(ProcessStartInfo start, string launch, bool wait, int timeoutMs)
    {
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new McpToolException("the process did not start");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new McpToolException($"cannot start {start.FileName}: {ex.Message}");
        }

        var tail = new McpLauncher.OutputTail();
        if (start.RedirectStandardOutput)
        {
            tail.Attach(process);
        }

        _started[process.Id] = process;
        _output[process.Id] = tail;

        var watch = Stopwatch.StartNew();
        TimeSpan timeout = TimeSpan.FromMilliseconds(timeoutMs);
        JsonObject? entry = await McpLauncher.WaitForEntryAsync(launch, process, timeout).ConfigureAwait(false);
        if (entry is null)
        {
            string reason = process.HasExited
                ? $"it ended with exit code {process.ExitCode}"
                : $"it did not register within {timeout.TotalSeconds:0} s (is it a WPF NT application? MCP may be turned off by its feature switch)";
            throw new McpToolException($"the application did not come up: {reason}. Output: {tail.Lines().ToJsonString()}");
        }

        App app = Discover().FirstOrDefault(a => a.Id == McpWire.Text(entry["id"])) ?? new App(entry, McpWire.Text(entry["name"]) ?? "?");
        _lastUsed = app.Id;
        JsonObject result = Summary(app);
        if (wait)
        {
            await using McpClient client = await McpClient.ConnectAsync(app.Entry, s_connectTimeout).ConfigureAwait(false);
            int remaining = Math.Max(1000, timeoutMs - (int)watch.ElapsedMilliseconds);
            await client.CallAsync("wait", new JsonObject { ["for"] = "ready", ["timeout"] = remaining }, TimeSpan.FromMilliseconds(remaining + 5000)).ConfigureAwait(false);
            result["ready_ms"] = watch.ElapsedMilliseconds;
            JsonObject info = await client.CallAsync("app_info", [], TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            result["windows"] = info["windows"]?.DeepClone();
            result["screens"] = info["screens"]?.DeepClone();
        }

        return result;
    }

    private async Task<JsonObject> RestartAsync(JsonObject args)
    {
        App app = Select(Str(args, "app"));
        if (app.ViaBridge)
        {
            throw new McpToolException("an application connected through the bridge (a browser page, a phone) is restarted where it runs");
        }

        JsonArray command = app.Entry["command"] as JsonArray ?? throw new McpToolException("the registry entry has no command line");
        var start = new ProcessStartInfo { FileName = McpWire.Text(command[0]) ?? "", UseShellExecute = false };
        foreach (JsonNode? argument in command.Skip(1))
        {
            start.ArgumentList.Add(McpWire.Text(argument) ?? "");
        }

        start.WorkingDirectory = McpWire.Text(app.Entry["cwd"]) ?? Environment.CurrentDirectory;
        if (app.Entry["env"] is JsonObject environment)
        {
            foreach ((string key, JsonNode? value) in environment)
            {
                start.Environment[key] = McpWire.Text(value);
            }
        }

        string launch = Guid.NewGuid().ToString("N");
        start.Environment["WPF_NT_MCP"] = app.Name;
        start.Environment["WPF_NT_MCP_LAUNCH"] = launch;
        if (RedirectOutput)
        {
            start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        }

        await TerminateAsync(app, force: false, Timeout(args, 5000)).ConfigureAwait(false);
        JsonObject result = await StartAndWaitAsync(start, launch, McpWire.Bool(args["wait"]) ?? true, Timeout(args, 60000) ?? 60000).ConfigureAwait(false);
        result["restarted"] = app.DisplayName;
        return result;
    }

    private async Task<JsonObject> TerminateAsync(App app, bool force, int? timeoutMs)
    {
        TimeSpan timeout = TimeSpan.FromMilliseconds(timeoutMs ?? 5000);
        Process? process = null;
        if (!app.ViaBridge)
        {
            try
            {
                process = Process.GetProcessById(app.Pid);
            }
            catch (ArgumentException)
            {
                return new JsonObject { ["app"] = app.DisplayName, ["ended"] = "already" };
            }
        }

        string how = "exit";
        if (!force)
        {
            try
            {
                await using McpClient client = await McpClient.ConnectAsync(app.Entry, s_connectTimeout).ConfigureAwait(false);
                await client.RequestAsync("exit", null, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (McpToolException)
            {
                // Not answering: ended below.
            }
        }

        if (process is null)
        {
            return new JsonObject { ["app"] = app.DisplayName, ["ended"] = "asked to exit" };
        }

        using (process)
        {
            if (force || !await ExitedAsync(process, timeout).ConfigureAwait(false))
            {
                how = force ? "killed" : $"killed (it did not exit within {timeout.TotalSeconds:0} s)";
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                await ExitedAsync(process, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }

            McpRegistry.Delete(app.Id);
            var result = new JsonObject { ["app"] = app.DisplayName, ["ended"] = how };
            if (process.HasExited)
            {
                try
                {
                    result["exit_code"] = (_started.GetValueOrDefault(app.Pid) ?? process).ExitCode;
                }
                catch (InvalidOperationException)
                {
                    // Not our child: the code is not known.
                }
            }

            return result;
        }
    }

    private static async Task<bool> ExitedAsync(Process process, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (process.HasExited)
            {
                return true;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        return process.HasExited;
    }

    private static async Task<JsonObject> WaitForExitAsync(App app, int? timeoutMs)
    {
        TimeSpan timeout = TimeSpan.FromMilliseconds(timeoutMs ?? 15000);
        Process process;
        try
        {
            process = Process.GetProcessById(app.AppPid);
        }
        catch (ArgumentException)
        {
            return new JsonObject { ["app"] = app.DisplayName, ["exited"] = true };
        }

        using (process)
        {
            if (!await ExitedAsync(process, timeout).ConfigureAwait(false))
            {
                throw new McpToolException($"{app.DisplayName} is still running after {timeout.TotalSeconds:0} s");
            }
        }

        await Task.Delay(200).ConfigureAwait(false);
        JsonObject? record = ExitRecord(app.Id);
        return new JsonObject { ["app"] = app.DisplayName, ["exited"] = true, ["exit_code"] = record?["exit_code"]?.DeepClone() };
    }
}
