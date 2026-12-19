// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace WpfNt.Platform.Remote;

/// <summary>
///  Where the clients of the remote backend come from (docs/REMOTE.md), from WPFNT_REMOTE:
///  <list type="bullet">
///   <item><c>http://127.0.0.1:8090</c>, <c>127.0.0.1:8090</c> or <c>8090</c> (the default): the application serves the
///   page itself, for one user at a time (development, a single-user tool). Other addresses than loopback need
///   WPFNT_REMOTE_TOKEN (the page is then opened with <c>?token=</c>).</item>
///   <item><c>unix:/path/to.sock</c>: wpf-nt serve connects there, already authenticated, and
///   relays one browser's WebSocket; the application opens no network port.</item>
///  </list>
/// </summary>
internal static class RemoteServer
{
    internal const string Variable = "WPFNT_REMOTE";
    internal const string TokenVariable = "WPFNT_REMOTE_TOKEN";
    internal const string KeepVariable = "WPFNT_REMOTE_KEEP";
    internal const string LeaveVariable = "WPFNT_REMOTE_LEAVE";
    internal const string ConnectTimeoutVariable = "WPFNT_REMOTE_WAIT";
    internal const string MaxUploadVariable = "WPFNT_REMOTE_MAX_UPLOAD";
    internal const string ClientKeyVariable = "WPFNT_REMOTE_CLIENT_KEY";
    internal const string BrokerVariable = "WPFNT_REMOTE_BROKER";

    /// <summary>Starts the remote host as the environment says, and waits for the first client (its screen is needed).</summary>
    internal static RemoteHost Start()
    {
        string target = Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } value ? value.Trim() : "127.0.0.1:8090";
        string? token = Environment.GetEnvironmentVariable(TokenVariable) is { Length: > 0 } t ? t : null;
        RemoteHost host = new() { ClientKeyPolicy = RemoteClientKeys.ParsePolicy(Environment.GetEnvironmentVariable(ClientKeyVariable)) };
        if (double.TryParse(Environment.GetEnvironmentVariable(KeepVariable), System.Globalization.CultureInfo.InvariantCulture, out double keep))
        {
            host.Keep = TimeSpan.FromMinutes(keep);
        }

        if (double.TryParse(Environment.GetEnvironmentVariable(LeaveVariable), System.Globalization.CultureInfo.InvariantCulture, out double leave))
        {
            host.LeaveGrace = TimeSpan.FromSeconds(leave);
        }

        host.MaxUpload = double.TryParse(Environment.GetEnvironmentVariable(MaxUploadVariable), System.Globalization.CultureInfo.InvariantCulture, out double megabytes) && megabytes > 0
            ? (long)(megabytes * 1024 * 1024) : RemoteHost.DefaultMaxUpload;

        if (target.StartsWith("unix:", StringComparison.Ordinal))
        {
            ListenUnix(host, target[5..]);
            WatchBroker(host);
        }
        else
        {
            ListenHttp(host, target, token);
        }

        TimeSpan wait = double.TryParse(Environment.GetEnvironmentVariable(ConnectTimeoutVariable), System.Globalization.CultureInfo.InvariantCulture, out double minutes)
            ? TimeSpan.FromMinutes(minutes) : Timeout.InfiniteTimeSpan;
        if (!host.WaitForClient(wait))
        {
            throw new TimeoutException("WPF NT: no browser connected to the remote backend in time.");
        }

        return host;
    }

    private static void ListenHttp(RemoteHost host, string target, string? token)
    {
        string address = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? target[7..].TrimEnd('/') : target;
        int colon = address.LastIndexOf(':');
        string hostName = colon < 0 ? "127.0.0.1" : address[..colon].Trim('[', ']');
        int port = int.Parse(colon < 0 ? address : address[(colon + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        IPAddress ip = hostName is "localhost" ? IPAddress.Loopback : IPAddress.Parse(hostName);
        if (!IPAddress.IsLoopback(ip) && token is null)
        {
            throw new InvalidOperationException($"WPF NT: the remote backend serves {ip} (not loopback) only with {TokenVariable} set; use wpf-nt serve for more.");
        }

        TcpListener listener = new(ip, port);
        listener.Start();
        int actual = ((IPEndPoint)listener.LocalEndpoint).Port;
        string url = $"http://{(ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip)}:{actual}/{(token is null ? "" : "?token=" + Uri.EscapeDataString(token))}";
        Console.Error.WriteLine($"wpf-nt: remote backend at {url}");
        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _ = Task.Run(() => HandleHttpAsync(host, client, token));
            }
        });
    }

    private static async Task HandleHttpAsync(RemoteHost host, TcpClient client, string? token)
    {
        using (client)
        {
            client.NoDelay = true;
            NetworkStream stream = client.GetStream();
            try
            {
                RemoteHttp.Request? request = await RemoteHttp.ReadRequestAsync(stream, CancellationToken.None).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                // The scripts are the same for everyone; the page and the session need the token.
                bool secret = request.Path is "/" or "/index.html" or "/ws";
                if (secret && token is not null && !RemoteHttp.SecretEquals(request.QueryValue("token"), token))
                {
                    await RemoteHttp.RespondTextAsync(stream, 403, "This session needs its token.", CancellationToken.None).ConfigureAwait(false);
                    return;
                }

                if (request.Path == "/ws" && request.IsWebSocket)
                {
                    if (!RemoteHttp.SameOrigin(request))
                    {
                        await RemoteHttp.RespondTextAsync(stream, 403, "Another site cannot open this session.", CancellationToken.None).ConfigureAwait(false);
                        return;
                    }

                    using WebSocket socket = await RemoteHttp.AcceptWebSocketAsync(stream, request, CancellationToken.None).ConfigureAwait(false);
                    await host.ServeAsync(socket, CancellationToken.None).ConfigureAwait(false);
                    return;
                }

                if (request.Method != "GET")
                {
                    await RemoteHttp.RespondTextAsync(stream, 405, "Only GET.", CancellationToken.None).ConfigureAwait(false);
                    return;
                }

                if (RemoteHttp.ClientFile(request.Path, host.ClientKeyPolicy) is { } file)
                {
                    await RemoteHttp.RespondAsync(stream, 200, file.ContentType, file.Body, CancellationToken.None, RemoteHttp.PageHeaders).ConfigureAwait(false);
                }
                else
                {
                    await RemoteHttp.RespondTextAsync(stream, 404, "Not found.", CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>The broker that started this session is gone (killed, crashed): the session ends, no one can reach it.</summary>
    private static void WatchBroker(RemoteHost host)
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(BrokerVariable), System.Globalization.CultureInfo.InvariantCulture, out int pid))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(2000).ConfigureAwait(false);
                bool alive;
                try
                {
                    using System.Diagnostics.Process broker = System.Diagnostics.Process.GetProcessById(pid);
                    alive = !broker.HasExited;
                }
                catch (ArgumentException)
                {
                    alive = false;
                }

                if (!alive)
                {
                    Console.Error.WriteLine("WPF NT: wpf-nt serve has ended; so does this session.");
                    host.Abandoned?.Invoke();
                    await Task.Delay(5000).ConfigureAwait(false);
                    Environment.Exit(0);
                }
            }
        });
    }

    /// <summary>The broker's socket: each connection is one browser, relayed as WebSocket frames (no HTTP).</summary>
    private static void ListenUnix(RemoteHost host, string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen(4);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        };

        _ = Task.Run(async () =>
        {
            while (true)
            {
                Socket accepted = await listener.AcceptAsync().ConfigureAwait(false);
                _ = Task.Run(async () =>
                {
                    using NetworkStream stream = new(accepted, ownsSocket: true);
                    using WebSocket socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.Zero });
                    try
                    {
                        await host.ServeAsync(socket, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or WebSocketException)
                    {
                    }
                });
            }
        });
    }
}
