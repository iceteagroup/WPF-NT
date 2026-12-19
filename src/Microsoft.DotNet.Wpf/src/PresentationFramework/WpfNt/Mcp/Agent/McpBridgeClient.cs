// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// The agent where no pipe can be served (the browser, Android, iOS; or WPF_NT_MCP_BRIDGE set): the application
    /// dials back to <c>wpf-nt mcp bridge</c> over a WebSocket on the loopback address, registers itself, and serves the
    /// requests the bridge forwards (docs/MCP.md, "Browser, Android, iOS").
    /// </summary>
    internal static class McpBridgeClient
    {
        internal static void Start(string? url)
        {
            url ??= AppContext.GetData(McpBridge.Variable) as string;
            if (string.IsNullOrEmpty(url))
            {
                Trace.WriteLine($"WPF NT MCP: no pipe can be served on this platform; set {McpBridge.Variable} to the address wpf-nt mcp bridge prints");
                return;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || address.Scheme is not ("ws" or "wss") || !McpBridge.IsLoopback(address.Host))
            {
                Trace.WriteLine($"WPF NT MCP: {McpBridge.Variable} must be a ws:// address on the loopback interface (127.0.0.1, localhost, ::1)");
                return;
            }

            _ = Task.Run(() => RunAsync(address));
        }

        private static async Task RunAsync(Uri address)
        {
            // The bridge may start after the application: try again, then less often.
            int delay = 500;
            while (true)
            {
                try
                {
                    using var socket = new ClientWebSocket();
                    await socket.ConnectAsync(address, CancellationToken.None).ConfigureAwait(false);
                    Stream stream = WebSocketStream.Create(socket, WebSocketMessageType.Text, ownsWebSocket: false);
                    await using System.Runtime.CompilerServices.ConfiguredAsyncDisposable disposeStream = stream.ConfigureAwait(false);
                    using var wire = new McpWire(stream);
                    await wire.WriteAsync(McpWire.Notification("register", McpAgent.Entry())).ConfigureAwait(false);
                    delay = 500;
                    await McpAgent.ServeAsync(wire, authenticated: true).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or InvalidOperationException)
                {
                    // Not there (yet), or gone.
                }

                await Task.Delay(delay).ConfigureAwait(false);
                delay = Math.Min(delay * 2, 10000);
            }
        }
    }
}
