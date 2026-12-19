// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using WpfNt.Mcp;

namespace WpfNt.Runner.Mcp;

/// <summary>
///  wpf-nt mcp bridge: the loopback WebSocket bridge (docs/MCP.md, "Browser, Android, iOS"). Applications that
///  cannot serve a pipe dial back to ws://127.0.0.1:&lt;port&gt;/&lt;token&gt;; for each one the bridge serves a pipe of
///  its own and writes a registry entry for it, so that the hub, the CLI and the MCP server reach it like any other
///  application. It is the only listener of the design: opt-in, loopback only, and guarded by a random token.
/// </summary>
internal static class McpBridgeServer
{
    /// <summary>The GUID of RFC 6455 that the Sec-WebSocket-Accept hash is computed with.</summary>
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    /// <summary>Larger upgrade requests are not WebSocket clients of ours.</summary>
    private const int MaxRequestBytes = 16384;

    private const string Prefix = "wpf-nt: ";

    private static readonly ConcurrentDictionary<string, Session> s_sessions = new(StringComparer.Ordinal);

    public static async Task<int> RunAsync(string[] args)
    {
        int port = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--port" or "-p" && i + 1 < args.Length
                && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= 65535)
            {
                i++;
            }
            else if (args[i].StartsWith("--port=", StringComparison.Ordinal)
                && int.TryParse(args[i]["--port=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= 65535)
            {
            }
            else if (args[i] is "--port" or "-p" || args[i].StartsWith("--port=", StringComparison.Ordinal))
            {
                Console.Error.WriteLine(Prefix + "mcp bridge: --port needs a port number (0 to 65535; 0: any free port)");
                return ExitCodes.Usage;
            }
            else
            {
                Console.Error.WriteLine(Prefix + $"mcp bridge: unexpected argument '{args[i]}' (wpf-nt mcp bridge [--port <n>])");
                return ExitCodes.Usage;
            }
        }

        // Loopback only: the browser, adb reverse and the iOS simulator all arrive there; nothing else may.
        var listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            listener.Start();
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine(Prefix + $"mcp bridge: cannot listen on 127.0.0.1:{port}: {ex.Message}");
            return ExitCodes.Environment;
        }

        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        string address = $"ws://127.0.0.1:{port}/{token}";

        using var stop = new CancellationTokenSource();
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteEntries();

        // Ends with standard input, so that whoever started the bridge (an agent, a script) ends it by closing it.
        _ = Task.Run(async () =>
        {
            try
            {
                while (await Console.In.ReadLineAsync(stop.Token).ConfigureAwait(false) is not null)
                {
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }

            Cancel(stop);
        });

        Console.Out.WriteLine(address);
        Console.Out.Flush();
        Console.Error.WriteLine($"""
            {Prefix}mcp bridge: listening on 127.0.0.1:{port} (Ctrl+C or end of input to stop).
              Give the application the address above: {McpBridge.Variable}={address}
              (environment variable, or AppContext data {McpBridge.Variable} in the browser and on iOS).
              Android: adb reverse tcp:{port} tcp:{port} first. Connected applications appear in wpf-nt mcp list.
            """);

        try
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
                _ = Task.Run(() => AcceptAsync(client, token, stop.Token));
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            listener.Stop();
            foreach (Session session in s_sessions.Values)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            DeleteEntries();
        }

        Console.Error.WriteLine(Prefix + "mcp bridge: stopped");
        return 0;

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            Cancel(stop);
        }
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void DeleteEntries()
    {
        foreach (string id in s_sessions.Keys)
        {
            McpRegistry.Delete(id);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The WebSocket upgrade
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>One TCP connection: the upgrade (the path must be the token), then the application's session.</summary>
    private static async Task AcceptAsync(TcpClient client, string token, CancellationToken stop)
    {
        NetworkStream stream = client.GetStream();
        try
        {
            string? key;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                key = await HandshakeAsync(stream, token, timeout.Token).ConfigureAwait(false);
            }

            if (key is null)
            {
                client.Dispose();
                return;
            }

            WebSocket socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions
            {
                IsServer = true,
                KeepAliveInterval = TimeSpan.FromSeconds(30),
            });
            await RunSessionAsync(socket, stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // Gone before or during the session.
        }
        finally
        {
            client.Dispose();
        }
    }

    /// <summary>
    ///  Reads the HTTP upgrade request and answers it: 101 with Sec-WebSocket-Accept when the path is /&lt;token&gt; and
    ///  the request is a WebSocket upgrade (its key returned), 403 or 400 otherwise (null returned).
    /// </summary>
    private static async Task<string?> HandshakeAsync(NetworkStream stream, string token, CancellationToken cancellation)
    {
        // Byte by byte up to the empty line: nothing of the WebSocket frames that follow the 101 may be read here.
        var request = new List<byte>(1024);
        var one = new byte[1];
        while (!EndsWithEmptyLine(request))
        {
            if (request.Count >= MaxRequestBytes || await stream.ReadAsync(one, cancellation).ConfigureAwait(false) == 0)
            {
                return null;
            }

            request.Add(one[0]);
        }

        string[] lines = Encoding.ASCII.GetString([.. request]).Split("\r\n");
        string[] requestLine = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        // The token first, in constant time: a wrong path learns nothing, not even whether the request was well formed.
        string path = requestLine.Length == 3 ? requestLine[1] : "";
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(path), Encoding.UTF8.GetBytes("/" + token)))
        {
            await RespondAsync(stream, "403 Forbidden", cancellation).ConfigureAwait(false);
            return null;
        }

        if (requestLine[0] != "GET"
            || !headers.TryGetValue("Upgrade", out string? upgrade) || !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase)
            || !headers.TryGetValue("Connection", out string? connection)
            || !connection.Split(',').Any(c => c.Trim().Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
            || !headers.TryGetValue("Sec-WebSocket-Version", out string? version) || version != "13"
            || !headers.TryGetValue("Sec-WebSocket-Key", out string? key) || string.IsNullOrEmpty(key))
        {
            await RespondAsync(stream, "400 Bad Request", cancellation).ConfigureAwait(false);
            return null;
        }

        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        byte[] response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
        await stream.WriteAsync(response, cancellation).ConfigureAwait(false);
        return key;
    }

    private static bool EndsWithEmptyLine(List<byte> bytes)
        => bytes.Count >= 4 && bytes[^4] == '\r' && bytes[^3] == '\n' && bytes[^2] == '\r' && bytes[^1] == '\n';

    private static async Task RespondAsync(NetworkStream stream, string status, CancellationToken cancellation)
    {
        byte[] response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(response, cancellation).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Sessions
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>A connected application: its register notification first, then its proxy until the socket closes.</summary>
    private static async Task RunSessionAsync(WebSocket socket, CancellationToken stop)
    {
        await using Stream stream = WebSocketStream.Create(socket, WebSocketMessageType.Text, ownsWebSocket: true);
        var wire = new McpWire(stream);
        JsonObject? register;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            register = await wire.ReadAsync(timeout.Token).ConfigureAwait(false);
        }

        if (McpWire.Text(register?["method"]) != "register" || register?["params"] is not JsonObject entry
            || McpWire.Text(entry["id"]) is not { } id || !IsSafeId(id))
        {
            wire.Dispose();
            return;
        }

        var session = new Session(id, entry, wire);
        if (s_sessions.TryRemove(id, out Session? previous))
        {
            // The application reconnected (its earlier socket is not closed yet here): the new one is it.
            await previous.DisposeAsync().ConfigureAwait(false);
        }

        s_sessions[id] = session;
        try
        {
            await session.RunAsync(stop).ConfigureAwait(false);
        }
        finally
        {
            if (s_sessions.TryRemove(new KeyValuePair<string, Session>(id, session)))
            {
                McpRegistry.Delete(id);
            }

            await session.DisposeAsync().ConfigureAwait(false);
            wire.Dispose();
        }
    }

    /// <summary>The id becomes a file name in the registry: letters, digits and '-' only.</summary>
    private static bool IsSafeId(string id)
        => id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>
    ///  The proxy of one application: a pipe and a registry entry of the bridge, whose clients say hello with the
    ///  entry's token (answered here) and whose other requests go over the socket, renumbered so that the requests of
    ///  several clients never share an id, and their answers come back to the client that asked.
    /// </summary>
    private sealed class Session(string id, JsonObject appEntry, McpWire socket) : IAsyncDisposable
    {
        private readonly string _pipeName = $"wpfnt-mcp-bridge-{Environment.ProcessId}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant()}";
        private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        private readonly ConcurrentDictionary<long, Pending> _pending = new();
        private readonly ConcurrentDictionary<NamedPipeServerStream, byte> _clients = new();
        private readonly CancellationTokenSource _closed = new();
        private long _nextId;
        private int _disposed;

        private sealed record Pending(McpWire Client, JsonNode? Id);

        public async Task RunAsync(CancellationToken stop)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, _closed.Token);
            var listening = new TaskCompletionSource();
            Task listen = ListenAsync(listening, linked.Token);
            await listening.Task.ConfigureAwait(false);
            McpRegistry.Write(id, Entry());
            Console.Error.WriteLine(Prefix + $"mcp bridge: {appEntry["name"]} connected (id {id}, {appEntry["platform"]})");
            try
            {
                while (await socket.ReadAsync(linked.Token).ConfigureAwait(false) is { } message)
                {
                    if (McpWire.Int(message["id"]) is int bridgeId && _pending.TryRemove(bridgeId, out Pending? pending))
                    {
                        message["id"] = pending.Id?.DeepClone();
                        await WriteAsync(pending.Client, message).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException or ObjectDisposedException)
            {
                // The application went away (or the bridge stops).
            }
            finally
            {
                Console.Error.WriteLine(Prefix + $"mcp bridge: {appEntry["name"]} disconnected (id {id})");
                Cancel(_closed);
                foreach ((long key, Pending pending) in _pending)
                {
                    if (_pending.TryRemove(key, out _))
                    {
                        await WriteAsync(pending.Client, McpWire.Error(pending.Id, McpWire.ToolFailed, "the application closed the connection (it may have ended)")).ConfigureAwait(false);
                    }
                }

                await listen.ConfigureAwait(false);
            }
        }

        /// <summary>The entry of the application, reached through this bridge: its pipe, its token, its process.</summary>
        private JsonObject Entry()
        {
            using Process process = Process.GetCurrentProcess();
            var entry = (JsonObject)appEntry.DeepClone();
            entry["app_pid"] = appEntry["pid"]?.DeepClone();
            entry["pipe"] = _pipeName;
            entry["token"] = _token;
            entry["pid"] = Environment.ProcessId;
            entry["started"] = McpRegistry.StartTime(process);
            entry["bridge"] = true;
            return entry;
        }

        private async Task ListenAsync(TaskCompletionSource listening, CancellationToken cancellation)
        {
            while (!cancellation.IsCancellationRequested)
            {
                NamedPipeServerStream server;
                try
                {
                    server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    Console.Error.WriteLine(Prefix + "mcp bridge: cannot open the pipe: " + ex.Message);
                    listening.TrySetException(ex);
                    Cancel(_closed);
                    return;
                }

                listening.TrySetResult();
                try
                {
                    await server.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                _clients[server] = 0;
                _ = Task.Run(() => ServeClientAsync(server));
            }
        }

        private async Task ServeClientAsync(NamedPipeServerStream pipe)
        {
            var client = new McpWire(pipe);
            bool authenticated = false;
            try
            {
                while (await client.ReadAsync(_closed.Token).ConfigureAwait(false) is { } message)
                {
                    JsonNode? requestId = message["id"];
                    string? method = McpWire.Text(message["method"]);
                    if (method == "hello")
                    {
                        string token = McpWire.Text((message["params"] as JsonObject)?["token"]) ?? "";
                        authenticated = authenticated || CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(_token));
                        await WriteAsync(client, authenticated
                            ? McpWire.Result(requestId, Hello())
                            : McpWire.Error(requestId, McpWire.Unauthorized, "wrong token")).ConfigureAwait(false);
                        continue;
                    }

                    if (!authenticated)
                    {
                        if (requestId is not null)
                        {
                            await WriteAsync(client, McpWire.Error(requestId, McpWire.Unauthorized, "hello first")).ConfigureAwait(false);
                        }

                        continue;
                    }

                    if (requestId is not null)
                    {
                        long bridgeId = Interlocked.Increment(ref _nextId);
                        _pending[bridgeId] = new Pending(client, requestId.DeepClone());
                        message["id"] = bridgeId;
                    }

                    try
                    {
                        await socket.WriteAsync(message, _closed.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException or ObjectDisposedException)
                    {
                        if (McpWire.Int(message["id"]) is int sent && _pending.TryRemove(sent, out _))
                        {
                            await WriteAsync(client, McpWire.Error(requestId, McpWire.ToolFailed, "the application closed the connection (it may have ended)")).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The client went away, or the application did.
            }
            finally
            {
                // Its requests still running in the application are answered to nobody.
                foreach ((long key, Pending pending) in _pending)
                {
                    if (pending.Client == client)
                    {
                        _pending.TryRemove(key, out _);
                    }
                }

                _clients.TryRemove(pipe, out _);
                client.Dispose();
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }

        private JsonObject Hello() => new()
        {
            ["id"] = id,
            ["name"] = appEntry["name"]?.DeepClone(),
            ["pid"] = appEntry["pid"]?.DeepClone(),
            ["protocol"] = McpRegistry.ProtocolVersion,
            ["platform"] = appEntry["platform"]?.DeepClone(),
            ["readonly"] = appEntry["readonly"]?.DeepClone(),
            ["bridge"] = true,
        };

        private static async Task WriteAsync(McpWire client, JsonObject message)
        {
            try
            {
                await client.WriteAsync(message).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
            {
                // That client went away.
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Cancel(_closed);
            foreach (NamedPipeServerStream pipe in _clients.Keys)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }

            // The reader of RunAsync ends with _closed; the socket itself is closed by whoever opened it.
        }
    }
}
