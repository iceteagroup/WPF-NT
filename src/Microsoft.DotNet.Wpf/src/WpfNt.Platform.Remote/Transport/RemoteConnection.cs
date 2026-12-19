// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace WpfNt.Platform.Remote;

/// <summary>One client's socket: a queue of messages sent in order by one loop.</summary>
internal sealed class RemoteConnection(WebSocket socket, int generation)
{
    private readonly System.Threading.Channels.Channel<(byte[] Data, bool Binary)> _queue
        = System.Threading.Channels.Channel.CreateUnbounded<(byte[], bool)>(new() { SingleReader = true });

    private string? _closeReason;
    private WebSocketCloseStatus _closeStatus = WebSocketCloseStatus.NormalClosure;
    private TaskCompletionSource? _flushed;

    internal int Generation { get; } = generation;

    internal void Enqueue(byte[] data, bool binary = false) => _queue.Writer.TryWrite((data, binary));

    /// <summary>
    ///  Stops sending (after what is queued) and closes the socket, with a reason for the page and a close status
    ///  (normal, or a code the page acts on: 4403 another window took the session over, 4401 refused for its key). The
    ///  first reason given wins.
    /// </summary>
    internal void Close(string? reason, int status = (int)WebSocketCloseStatus.NormalClosure)
    {
        if (_closeReason is null && reason is not null)
        {
            _closeReason = reason;
            _closeStatus = (WebSocketCloseStatus)status;
        }

        _queue.Writer.TryComplete();
    }

    /// <summary>Waits until the queued messages are sent (or the timeout).</summary>
    internal void Flush(TimeSpan timeout)
    {
        _flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Close(null);
        _flushed.Task.Wait(timeout);
    }

    internal async Task SendLoopAsync(CancellationToken cancel)
    {
        try
        {
            await foreach ((byte[] data, bool binary) in _queue.Reader.ReadAllAsync(cancel).ConfigureAwait(false))
            {
                await socket.SendAsync(data, binary ? WebSocketMessageType.Binary : WebSocketMessageType.Text, true, cancel).ConfigureAwait(false);
            }

            if (socket.State == WebSocketState.Open)
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(2));
                await socket.CloseOutputAsync(_closeStatus, _closeReason ?? "", timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
        finally
        {
            _flushed?.TrySetResult();
        }
    }

    /// <summary>The largest hello a page may send (its screen, its locale, its public key).</summary>
    internal const long HelloLimit = 64 * 1024;

    /// <summary>The largest message a page may send by default (its files go in one message, as base64).</summary>
    internal const long MessageLimit = 64L * 1024 * 1024;

    /// <summary>Receives one whole message (null data: the socket closed); a larger one than <paramref name="limit"/> ends the connection.</summary>
    internal static async Task<(WebSocketMessageType Type, byte[]? Data)> ReceiveAsync(WebSocket socket, CancellationToken cancel, long limit = MessageLimit)
    {
        byte[] buffer = new byte[64 * 1024];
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
                throw new WebSocketException("A message of the page is too large.");
            }

            if (result.EndOfMessage)
            {
                return (result.MessageType, message.ToArray());
            }
        }
    }

    /// <summary>A message's JSON, or null when it is not JSON.</summary>
    internal static JsonDocument? ParseJson(ReadOnlyMemory<byte> json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    ///  Closes a socket that was refused before it became a connection (its hello), with a status and a reason for the
    ///  page, and waits a little for the page's answer so that the page sees them.
    /// </summary>
    internal static async Task RefuseAsync(WebSocket socket, int status, string reason)
    {
        try
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(2));
            await socket.CloseOutputAsync((WebSocketCloseStatus)status, reason, timeout.Token).ConfigureAwait(false);
            await DrainAsync(socket, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>Reads and drops what the page still sends until its close (or the cancellation).</summary>
    internal static async Task DrainAsync(WebSocket socket, CancellationToken cancel)
    {
        byte[] buffer = new byte[16 * 1024];
        while (socket.State is WebSocketState.Open or WebSocketState.CloseSent)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancel).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }
        }
    }
}
