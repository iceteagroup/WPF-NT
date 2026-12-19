// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using MS.Internal.WpfNt.Automation;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// The MCP agent inside an application (docs/MCP.md): registers the application in the per-user directory, serves
    /// requests on a pipe (desktop) or over the loopback bridge (browser, Android, iOS), and runs them on the UI thread
    /// with <see cref="McpTools"/>.
    /// </summary>
    internal static class McpAgent
    {
        private const string FeatureSwitch = "System.Windows.Mcp.IsSupported";

        /// <summary>The variable that turns the agent on: 1 (or true, on), or the name to register under.</summary>
        internal const string Variable = "WPF_NT_MCP";

        private static readonly Lock s_lock = new();
        private static bool s_enabled;
        private static bool s_started;
        private static string? s_requestedName;
        private static int s_connections;
        private static readonly List<PosixSignalRegistration> s_signals = [];

        /// <summary>The application's options (<see cref="Application.EnableMcp(McpOptions)"/>); enabled by the variable alone: none, no hooks.</summary>
        internal static McpOptions Options { get; set; } = new();

        /// <summary>Whether the agent is part of the application (false: trimmed away, WPF_NT_MCP ignored).</summary>
        [FeatureSwitchDefinition(FeatureSwitch)]
        internal static bool IsSupported => !AppContext.TryGetSwitch(FeatureSwitch, out bool supported) || supported;

        internal static bool IsRunning => s_started;

        internal static string Id { get; private set; } = "";

        internal static string Name { get; private set; } = "";

        internal static string PipeName { get; private set; } = "";

        /// <summary>Read-only: asked for by the options, the variable or the switch (whichever asks, it holds).</summary>
        internal static bool ReadOnly
        {
            get => s_readOnly || Options.ReadOnly;
            private set => s_readOnly = value;
        }

        private static bool s_readOnly;

        internal static DateTime Started { get; private set; }

        private static string Token { get; set; } = "";

        /// <summary>The name of the platform backend, as the registry entry and the tools report it.</summary>
        internal static string PlatformName => global::WpfNt.Platform.PlatformServices.Current.Name;

        /// <summary>Application.EnableMcp: starts the agent.</summary>
        internal static void Enable(string? name) => Enable(new McpOptions { Name = name });

        /// <summary>Application.EnableMcp(McpOptions): starts the agent with the application's options and hooks.</summary>
        internal static void Enable(McpOptions options)
        {
            if (!IsSupported)
            {
                return;
            }

            lock (s_lock)
            {
                s_enabled = true;
                Options = options;
                s_requestedName ??= string.IsNullOrWhiteSpace(options.Name) ? null : options.Name.Trim();
            }

            Start();
        }

        /// <summary>The framework started (the Application, or the first window): WPF_NT_MCP starts the agent.</summary>
        internal static void OnFrameworkStarted()
        {
            if (!IsSupported)
            {
                return;
            }

            string? variable = Environment.GetEnvironmentVariable(Variable)?.Trim();
            if (string.IsNullOrEmpty(variable) || variable is "0" or "false" or "off")
            {
                return;
            }

            lock (s_lock)
            {
                s_enabled = true;
                if (variable is not ("1" or "true" or "on"))
                {
                    s_requestedName ??= variable;
                }
            }

            Start();
        }

        private static void Start()
        {
            lock (s_lock)
            {
                if (s_started || !s_enabled)
                {
                    return;
                }

                s_started = true;
            }

            Started = DateTime.UtcNow;
            Name = s_requestedName ?? Assembly.GetEntryAssembly()?.GetName().Name ?? "application";
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            ReadOnly = Environment.GetEnvironmentVariable("WPF_NT_MCP_READONLY") is "1" or "true"
                || (AppContext.TryGetSwitch("System.Windows.Mcp.ReadOnly", out bool readOnly) && readOnly);
            McpUi.CaptureDispatcher();
            McpDiagnostics.Install();

            string? bridge = Environment.GetEnvironmentVariable(McpBridge.Variable);
            if (!string.IsNullOrEmpty(bridge) || OperatingSystem.IsBrowser() || OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS())
            {
                // No pipe can be served here (or the bridge was asked for): the application dials back to wpf-nt mcp bridge.
                McpBridgeClient.Start(bridge);
                return;
            }

            PipeName = $"wpfnt-mcp-{Environment.ProcessId}-{Id}";
            var listening = new TaskCompletionSource();
            _ = Task.Run(() => ListenAsync(listening));
            try
            {
                // The entry is written once the pipe exists, so that whoever reads it can connect.
                if (listening.Task.Wait(TimeSpan.FromSeconds(5)))
                {
                    McpRegistry.Write(Id, Entry());
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AggregateException)
            {
                Trace.WriteLine("WPF NT MCP: cannot register the application: " + ex.Message);
                return;
            }

            AppDomain.CurrentDomain.ProcessExit += (_, _) => OnExit();

            // A termination signal (kill, the end of a session) ends the process without ProcessExit: the entry is removed
            // and the exit record written here, then the signal's default action ends the process (exit code 128 + signal).
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsBrowser())
            {
                foreach (PosixSignal signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGQUIT })
                {
                    s_signals.Add(PosixSignalRegistration.Create(signal, context =>
                    {
                        Environment.ExitCode = 128 + context.Signal switch { PosixSignal.SIGINT => 2, PosixSignal.SIGQUIT => 3, _ => 15 };
                        OnExit();
                    }));
                }
            }
        }

        /// <summary>The registry entry (docs/MCP.md): who the application is, how to reach it and how to start it again.</summary>
        internal static JsonObject Entry()
        {
            using var process = Process.GetCurrentProcess();
            var environment = new JsonObject();
            foreach (System.Collections.DictionaryEntry variable in Environment.GetEnvironmentVariables())
            {
                string key = (string)variable.Key;
                if (key.StartsWith("WPF_NT_", StringComparison.Ordinal) || key.StartsWith("WPFNT_", StringComparison.Ordinal)
                    || key is "DISPLAY" or "WAYLAND_DISPLAY" or "LANG" or "LC_ALL" or "DOTNET_ROOT" or "XAUTHORITY")
                {
                    environment[key] = (string?)variable.Value;
                }
            }

            return new JsonObject
            {
                ["id"] = Id,
                ["name"] = Name,
                ["pid"] = Environment.ProcessId,
                ["started"] = McpRegistry.StartTime(process),
                ["pipe"] = PipeName,
                ["token"] = Token,
                ["protocol"] = McpRegistry.ProtocolVersion,
                ["platform"] = PlatformName,
                ["wpf_nt"] = typeof(McpAgent).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
                ["runtime"] = Environment.Version.ToString(),
                ["readonly"] = ReadOnly,
                ["command"] = new JsonArray(Command().Select(a => (JsonNode)a).ToArray()),
                ["cwd"] = Environment.CurrentDirectory,
                ["launch"] = Environment.GetEnvironmentVariable("WPF_NT_MCP_LAUNCH"),
                ["env"] = environment,
            };
        }

        /// <summary>
        /// The command line that starts the application again: the one wpf-nt ran it with (AppContext data
        /// wpf-nt.command), "dotnet App.dll ...", or the executable and its arguments.
        /// </summary>
        private static string[] Command()
        {
            if (AppContext.GetData("wpf-nt.command") is string[] { Length: > 0 } command)
            {
                return command;
            }

            string[] arguments = Environment.GetCommandLineArgs();
            string? executable = Environment.ProcessPath;
            if (executable is null)
            {
                return arguments;
            }

            string host = Path.GetFileNameWithoutExtension(executable);
            return host.Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? [executable, .. arguments] : [executable, .. arguments.Skip(1)];
        }

        private static void OnExit()
        {
            try
            {
                McpRegistry.Delete(Id);
                McpDiagnostics.WriteExitRecord();
            }
            catch (Exception)
            {
                // Nothing to do at this point.
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // The pipe
        // ---------------------------------------------------------------------------------------------------------

        private static async Task ListenAsync(TaskCompletionSource listening)
        {
            while (true)
            {
                NamedPipeServerStream server;
                try
                {
                    server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    listening.TrySetException(ex);
                    Trace.WriteLine("WPF NT MCP: cannot open the pipe: " + ex.Message);
                    return;
                }

                listening.TrySetResult();
                try
                {
                    await server.WaitForConnectionAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                _ = Task.Run(() => ServeAsync(server));
            }
        }

        private static async Task ServeAsync(Stream stream)
        {
            Interlocked.Increment(ref s_connections);
            try
            {
                using var wire = new McpWire(stream);
                await ServeAsync(wire).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // The client went away.
            }
            finally
            {
                await stream.DisposeAsync().ConfigureAwait(false);
                if (Interlocked.Decrement(ref s_connections) == 0)
                {
                    // Keys or buttons a client held and did not release.
                    PlatformAutomationInput.ReleaseHeld();
                }
            }
        }

        /// <summary>
        /// Serves one connection: hello first (with the token of the entry), answered inline; then requests, each in a
        /// task of its own and answered when done. Over the bridge one socket carries the requests of every client of
        /// the application, so a slow request (wait, a screenshot of a busy UI) must not hold up the others.
        /// </summary>
        internal static async Task ServeAsync(McpWire wire, bool authenticated = false)
        {
            var running = new List<Task>();
            string client = authenticated ? "bridge" : "unknown";
            try
            {
                while (await wire.ReadAsync().ConfigureAwait(false) is { } message)
                {
                    JsonNode? id = message["id"];
                    string? method = McpWire.Text(message["method"]);
                    JsonObject parameters = message["params"] as JsonObject ?? [];
                    if (method == "hello" || !authenticated)
                    {
                        JsonObject response;
                        if (method == "hello")
                        {
                            string token = McpWire.Text(parameters["token"]) ?? "";
                            authenticated = authenticated || CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(token), System.Text.Encoding.UTF8.GetBytes(Token));
                            if (authenticated && McpWire.Text(parameters["client"]) is { Length: > 0 } named)
                            {
                                client = named;
                            }
                            response = authenticated
                                ? McpWire.Result(id, Hello())
                                : McpWire.Error(id, McpWire.Unauthorized, "wrong token");
                        }
                        else
                        {
                            response = McpWire.Error(id, McpWire.Unauthorized, "hello first");
                        }

                        if (id is not null)
                        {
                            await wire.WriteAsync(response).ConfigureAwait(false);
                        }

                        continue;
                    }

                    running.RemoveAll(task => task.IsCompleted);
                    string caller = client;
                    running.Add(Task.Run(() =>
                    {
                        McpHooks.SetClient(caller);
                        return AnswerAsync(wire, id, method, parameters);
                    }));
                }
            }
            finally
            {
                await Task.WhenAll(running).ConfigureAwait(false);
            }
        }

        /// <summary>Runs one request and writes its answer; a client that went away meanwhile gets none.</summary>
        private static async Task AnswerAsync(McpWire wire, JsonNode? id, string? method, JsonObject parameters)
        {
            JsonObject response;
            try
            {
                response = McpWire.Result(id, method switch
                {
                    "ping" => await PingAsync().ConfigureAwait(false),
                    "call" => await McpTools.CallAsync(McpWire.Text(parameters["tool"]) ?? "", parameters["args"] as JsonObject ?? []).ConfigureAwait(false),
                    "exit" => await McpHooks.RunAsync("exit", [], _ => ExitAsync()).ConfigureAwait(false),
                    _ => throw new McpToolException("unknown method " + method, McpWire.MethodNotFound),
                });
            }
            catch (McpToolException ex)
            {
                response = McpWire.Error(id, ex.Code, ex.Message);
            }
            catch (Exception ex)
            {
                response = McpWire.Error(id, McpWire.InternalError, ex.GetType().Name + ": " + ex.Message);
            }

            if (id is null)
            {
                return;
            }

            try
            {
                await wire.WriteAsync(response).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or System.Net.WebSockets.WebSocketException)
            {
                // The client went away.
            }
        }

        private static JsonObject Hello() => new()
        {
            ["id"] = Id,
            ["name"] = Name,
            ["pid"] = Environment.ProcessId,
            ["protocol"] = McpRegistry.ProtocolVersion,
            ["platform"] = PlatformName,
            ["readonly"] = ReadOnly,
        };

        /// <summary>Answered here, not on the UI thread: a busy UI thread is reported, not waited for.</summary>
        private static async Task<JsonObject> PingAsync()
        {
            var watch = Stopwatch.StartNew();
            bool responsive = false;
            int? windows = null;
            if (McpUi.HasUIThread)
            {
                Task<int> count = McpUi.RunAsync(() => McpEngine.Sources().Count, TimeSpan.FromMilliseconds(1500));
                await Task.WhenAny(count, Task.Delay(1500)).ConfigureAwait(false);
                responsive = count.IsCompletedSuccessfully;
                windows = responsive ? count.Result : null;
            }

            return new JsonObject
            {
                ["name"] = Name,
                ["pid"] = Environment.ProcessId,
                ["platform"] = PlatformName,
                ["ui"] = !McpUi.HasUIThread ? "starting" : responsive ? "responsive" : "busy",
                ["ui_ms"] = responsive ? watch.ElapsedMilliseconds : null,
                ["windows"] = windows,
                ["uptime_s"] = (int)(DateTime.UtcNow - Started).TotalSeconds,
            };
        }

        /// <summary>Asks the application to end, as closing its main window would (Closing may cancel it).</summary>
        private static async Task<JsonObject> ExitAsync()
        {
            await McpUi.RunAsync(() =>
            {
                McpUi.Dispatcher?.BeginInvoke(new Action(() => McpEngine.Shutdown()));
                return 0;
            }, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            return new JsonObject { ["exiting"] = true };
        }
    }
}
