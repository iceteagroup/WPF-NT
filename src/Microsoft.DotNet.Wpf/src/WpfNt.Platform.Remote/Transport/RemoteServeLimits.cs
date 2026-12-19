// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace WpfNt.Platform.Remote;

/// <summary>
///  The limits of <c>wpf-nt serve</c> on what reaches it from the network (docs/REMOTE.md, "Hosting" and "Limits"): the
///  time a connection has for its request, how many connections it takes at once, the pause after a failed accept, and
///  the page's hello it reads before it starts a process. Compiled into the runner too (WpfNt.Runner.csproj links this
///  file, with RemoteHttp.cs and RemoteClientKey.cs), so the tests of the backend test what serve does.
/// </summary>
internal static class RemoteServeLimits
{
    /// <summary>The time a connection has for the TLS handshake and its request line and headers.</summary>
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The time a WebSocket that names no session has for its first message, the page's hello.</summary>
    internal static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The largest hello (the application's limit, RemoteConnection.HelloLimit).</summary>
    internal const int HelloLimit = 64 * 1024;

    /// <summary>The close text of a WebSocket that sent no hello in time, or not a text (status 1008).</summary>
    internal const string NoHello = "No hello.";

    /// <summary>The file handles of this process when they cannot be read.</summary>
    internal const int DefaultFileHandles = 1024;

    /// <summary>
    ///  The file handles this process may open: RLIMIT_NOFILE (on Linux the "Max open files" line of
    ///  /proc/self/limits; unlimited: 65536), 16384 on Windows, else <see cref="DefaultFileHandles"/>.
    /// </summary>
    internal static int FileHandleLimit()
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                return ParseMaxOpenFiles(File.ReadLines("/proc/self/limits")) ?? DefaultFileHandles;
            }

            if (OperatingSystem.IsWindows())
            {
                return 16384;
            }
        }
        catch (Exception)
        {
            // No /proc, or not readable: the default.
        }

        return DefaultFileHandles;
    }

    /// <summary>The soft limit of the "Max open files" line of /proc/self/limits (unlimited: 65536), or null.</summary>
    internal static int? ParseMaxOpenFiles(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            if (!line.StartsWith("Max open files", StringComparison.Ordinal))
            {
                continue;
            }

            string[] parts = line["Max open files".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return null;
            }

            if (parts[0] == "unlimited")
            {
                return 65536;
            }

            return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : null;
        }

        return null;
    }

    /// <summary>
    ///  The connections serve takes at once: its file handles less what the runtime and the listener need (64) and
    ///  what each possible session needs (8: the pipes and the socket of its process, its relay), between 16 and 4096.
    ///  The system queues the next ones until one ends: running out of handles makes the runtime's socket layer fail
    ///  where serve cannot catch it.
    /// </summary>
    internal static int MaxConnections(int fileHandles, int sessions)
        => (int)Math.Clamp((long)fileHandles - 64 - ((long)sessions * 8), 16, 4096);

    /// <summary>The pause after the <paramref name="failures"/>th accept in a row that failed: 50 ms each, at most 5 s.</summary>
    internal static int AcceptPause(int failures) => (int)Math.Min(5000, 50L * Math.Max(1, failures));

    /// <summary>
    ///  Checks a page's hello as the application checks it (<see cref="RemoteClientKeys.CheckHello"/> with the same
    ///  policy, on an instance of its own: nothing is bound): null when the application will accept it, else the text
    ///  it would refuse it with (status <see cref="RemoteClientKeys.RefusedStatus"/>).
    /// </summary>
    internal static string? CheckHello(ReadOnlyMemory<byte> hello, RemoteClientKeyPolicy policy)
    {
        using RemoteClientKeys keys = new() { Policy = policy };
        return keys.CheckHello(hello, out _, out string? refusal) ? null : refusal ?? RemoteClientKeys.NotVerified;
    }

    /// <summary>
    ///  The first message of a page that has no session yet, within <paramref name="timeout"/>: its type and data (null
    ///  data: the socket closed). Null when it did not come in time: then the page was told so (1008,
    ///  <see cref="NoHello"/>). The receive is not cancelled (that would abort the socket without a close status): the
    ///  close goes out while it waits, and it ends with the page's answer.
    /// </summary>
    internal static async Task<(WebSocketMessageType Type, byte[]? Data)?> ReceiveHelloAsync(WebSocket socket, TimeSpan timeout, CancellationToken cancel)
    {
        Task<(WebSocketMessageType Type, byte[]? Data)> receive = ReceiveAsync(socket, HelloLimit, cancel);
        if (await Task.WhenAny(receive, Task.Delay(timeout, cancel)).ConfigureAwait(false) == receive)
        {
            return await receive.ConfigureAwait(false);
        }

        _ = receive.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                using CancellationTokenSource closing = new(TimeSpan.FromSeconds(2));
                await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, NoHello, closing.Token).ConfigureAwait(false);
            }

            // The page answers the close (and so sees the status) before its socket goes.
            await Task.WhenAny(receive, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }

        return null;
    }

    /// <summary>
    ///  One whole message of <paramref name="socket"/> (null data: it closed); larger than <paramref name="limit"/>, a
    ///  WebSocketException.
    /// </summary>
    internal static async Task<(WebSocketMessageType Type, byte[]? Data)> ReceiveAsync(WebSocket socket, int limit, CancellationToken cancel)
    {
        byte[] buffer = new byte[16 * 1024];
        using MemoryStream message = new();
        while (true)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancel).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (result.MessageType, null);
            }

            message.Write(buffer, 0, result.Count);
            if (message.Length > limit)
            {
                throw new WebSocketException("The page's hello is too large.");
            }

            if (result.EndOfMessage)
            {
                return (result.MessageType, message.ToArray());
            }
        }
    }
}
