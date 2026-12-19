// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WpfNt.Platform.DBus;

/// <summary>
/// A small D-Bus client (https://dbus.freedesktop.org/doc/dbus-specification.html): unix socket (path or abstract) and
/// TCP transports, EXTERNAL (then ANONYMOUS) authentication, method calls with replies, signals, and an object
/// handler answering incoming method calls. Incoming messages are read on a background thread, where
/// <see cref="MethodCallHandler"/> and <see cref="SignalReceived"/> run.
/// </summary>
internal sealed partial class DBusConnection : IDisposable
{
    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<DBusMessage>> _pending = new();
    private int _serial;
    private Thread? _reader;
    private volatile bool _disposed;

    private DBusConnection(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
    }

    /// <summary>Gets the unique bus name (<c>:1.42</c>) after <see cref="ConnectAsync"/>.</summary>
    public string UniqueName { get; private set; } = string.Empty;

    /// <summary>Answers a method call (reader thread): returns the reply, or null to answer later (or not at all).</summary>
    public Func<DBusMessage, DBusMessage?>? MethodCallHandler { get; set; }

    /// <summary>Raised for signals (reader thread).</summary>
    public event Action<DBusMessage>? SignalReceived;

    /// <summary>Raised when the connection is closed by the peer or fails (reader thread).</summary>
    public event Action<Exception?>? Closed;

    /// <summary>Gets whether the connection is open.</summary>
    public bool IsConnected => !_disposed;

    /// <summary>Connects to a bus address, authenticates and says Hello.</summary>
    public static async Task<DBusConnection> ConnectAsync(string address, CancellationToken cancellationToken = default)
    {
        Exception? last = null;
        foreach (string entry in address.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                Socket socket = await OpenAsync(entry, cancellationToken).ConfigureAwait(false);
                var connection = new DBusConnection(socket);
                try
                {
                    await connection.AuthenticateAsync(cancellationToken).ConfigureAwait(false);
                    connection.StartReader();
                    DBusMessage hello = await connection.CallAsync(DBusMessage.MethodCall("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "Hello"), cancellationToken).ConfigureAwait(false);
                    connection.UniqueName = (string)hello.Values[0]!;
                    return connection;
                }
                catch
                {
                    connection.Dispose();
                    throw;
                }
            }
            catch (Exception e) when (e is SocketException or IOException or DBusException or FormatException)
            {
                last = e;
            }
        }

        throw new DBusException("org.freedesktop.DBus.Error.NoServer", $"Cannot connect to D-Bus at '{address}': {last?.Message}");
    }

    /// <summary>Parses one address entry (<c>transport:key=value,...</c>).</summary>
    public static (string Transport, Dictionary<string, string> Keys) ParseAddress(string entry)
    {
        int colon = entry.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            throw new FormatException($"Invalid D-Bus address '{entry}'.");
        }

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in entry[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                keys[pair[..eq]] = Uri.UnescapeDataString(pair[(eq + 1)..]);
            }
        }

        return (entry[..colon], keys);
    }

    private static async Task<Socket> OpenAsync(string entry, CancellationToken cancellationToken)
    {
        (string transport, Dictionary<string, string> keys) = ParseAddress(entry);
        Socket socket;
        switch (transport)
        {
            case "unix":
            {
                UnixDomainSocketEndPoint endPoint = keys.TryGetValue("path", out string? path) ? new UnixDomainSocketEndPoint(path)
                    : keys.TryGetValue("abstract", out string? name) ? new UnixDomainSocketEndPoint("\0" + name)
                    : throw new FormatException($"Unsupported D-Bus unix address '{entry}'.");
                socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(endPoint, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }

                return socket;
            }

            case "tcp":
            {
                string host = keys.TryGetValue("host", out string? h) ? h : "localhost";
                int port = int.Parse(keys["port"], CultureInfo.InvariantCulture);
                socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }

                return socket;
            }

            default:
                throw new FormatException($"Unsupported D-Bus transport '{transport}'.");
        }
    }

    // SASL: EXTERNAL with the user id (Unix), then ANONYMOUS.
    private async Task AuthenticateAsync(CancellationToken cancellationToken)
    {
        await WriteLineAsync("\0", newline: false, cancellationToken).ConfigureAwait(false);
        var mechanisms = new List<string>();
        if (!OperatingSystem.IsWindows())
        {
            mechanisms.Add("AUTH EXTERNAL " + Hex(GetUid().ToString(CultureInfo.InvariantCulture)));
        }

        mechanisms.Add("AUTH ANONYMOUS " + Hex("WPF NT"));
        foreach (string mechanism in mechanisms)
        {
            await WriteLineAsync(mechanism, newline: true, cancellationToken).ConfigureAwait(false);
            string reply = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (reply.StartsWith("OK", StringComparison.Ordinal))
            {
                await WriteLineAsync("BEGIN", newline: true, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (reply.StartsWith("DATA", StringComparison.Ordinal))
            {
                // Some servers ask for the (empty) EXTERNAL data again.
                await WriteLineAsync("DATA", newline: true, cancellationToken).ConfigureAwait(false);
                reply = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (reply.StartsWith("OK", StringComparison.Ordinal))
                {
                    await WriteLineAsync("BEGIN", newline: true, cancellationToken).ConfigureAwait(false);
                    return;
                }

                await WriteLineAsync("CANCEL", newline: true, cancellationToken).ConfigureAwait(false);
                await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        throw new DBusException("org.freedesktop.DBus.Error.AuthFailed", "D-Bus authentication failed.");
    }

    private static string Hex(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text)).ToLowerInvariant();

    private async Task WriteLineAsync(string line, bool newline, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(newline ? line + "\r\n" : line);
        await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
    {
        var line = new StringBuilder();
        byte[] one = new byte[1];
        while (true)
        {
            int read = await _stream.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("D-Bus connection closed during authentication.");
            }

            if (one[0] == '\n')
            {
                return line.ToString().TrimEnd('\r');
            }

            line.Append((char)one[0]);
            if (line.Length > 4096)
            {
                throw new IOException("D-Bus authentication line too long.");
            }
        }
    }

    [LibraryImport("libc", EntryPoint = "getuid")]
    private static partial uint GetUidNative();

    private static uint GetUid()
    {
        try
        {
            return GetUidNative();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return 0;
        }
    }

    private void StartReader()
    {
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "WPF NT D-Bus" };
        _reader.Start();
    }

    private void ReadLoop()
    {
        Exception? error = null;
        try
        {
            byte[] fixedHeader = new byte[16];
            while (!_disposed)
            {
                if (!ReadExactly(fixedHeader, 0, 16))
                {
                    break;
                }

                int length = DBusMessage.MessageLength(fixedHeader);
                byte[] data = new byte[length];
                fixedHeader.CopyTo(data, 0);
                if (!ReadExactly(data, 16, length - 16))
                {
                    break;
                }

                DBusMessage message = DBusMessage.Parse(data);
                Dispatch(message);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or DBusException)
        {
            error = e;
        }

        bool wasOpen = !_disposed;
        _disposed = true;
        foreach (KeyValuePair<uint, TaskCompletionSource<DBusMessage>> pending in _pending)
        {
            pending.Value.TrySetException(new DBusException("org.freedesktop.DBus.Error.Disconnected", "D-Bus connection closed."));
        }

        _pending.Clear();
        if (wasOpen)
        {
            Closed?.Invoke(error);
        }
    }

    private bool ReadExactly(byte[] buffer, int offset, int count)
    {
        while (count > 0)
        {
            int read = _stream.Read(buffer, offset, count);
            if (read == 0)
            {
                return false;
            }

            offset += read;
            count -= read;
        }

        return true;
    }

    private void Dispatch(DBusMessage message)
    {
        switch (message.Type)
        {
            case DBusMessageType.MethodReturn:
            case DBusMessageType.Error:
                if (_pending.TryRemove(message.ReplySerial, out TaskCompletionSource<DBusMessage>? completion))
                {
                    if (message.Type == DBusMessageType.Error)
                    {
                        string text = message.Signature.StartsWith('s') ? (string)message.Values[0]! : message.ErrorName!;
                        completion.TrySetException(new DBusException(message.ErrorName ?? "org.freedesktop.DBus.Error.Failed", text));
                    }
                    else
                    {
                        completion.TrySetResult(message);
                    }
                }

                break;
            case DBusMessageType.Signal:
                try
                {
                    SignalReceived?.Invoke(message);
                }
                catch (Exception e)
                {
                    Log(e);
                }

                break;
            case DBusMessageType.MethodCall:
            {
                DBusMessage? reply;
                try
                {
                    reply = MethodCallHandler?.Invoke(message)
                        ?? DBusMessage.Error(message, "org.freedesktop.DBus.Error.UnknownMethod", $"No handler for {message.Interface}.{message.Member}.");
                }
                catch (DBusException e)
                {
                    reply = DBusMessage.Error(message, e.ErrorName, e.Message);
                }
                catch (Exception e)
                {
                    Log(e);
                    reply = DBusMessage.Error(message, "org.freedesktop.DBus.Error.Failed", e.Message);
                }

                if ((message.Flags & DBusMessage.NoReplyExpected) == 0)
                {
                    TrySend(reply);
                }

                break;
            }
        }
    }

    internal static void Log(Exception e)
    {
        if (Environment.GetEnvironmentVariable("WPFNT_ACCESSIBILITY_TRACE") is { Length: > 0 } || Environment.GetEnvironmentVariable("WPFNT_DBUS_TRACE") is { Length: > 0 })
        {
            Console.Error.WriteLine("WPF NT D-Bus: " + e);
        }
    }

    /// <summary>Sends a message (any thread); sets its serial. Throws when the connection is closed.</summary>
    public uint Send(DBusMessage message)
    {
        if (_disposed)
        {
            throw new DBusException("org.freedesktop.DBus.Error.Disconnected", "D-Bus connection closed.");
        }

        lock (_writeLock)
        {
            message.Serial = (uint)Interlocked.Increment(ref _serial);
            byte[] data = message.Serialize();
            _stream.Write(data, 0, data.Length);
            return message.Serial;
        }
    }

    /// <summary>Sends a message; returns false when the connection is closed or failed.</summary>
    public bool TrySend(DBusMessage message)
    {
        try
        {
            Send(message);
            return true;
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or DBusException)
        {
            return false;
        }
    }

    /// <summary>Calls a method and waits for its reply; an error reply throws <see cref="DBusException"/>.</summary>
    public Task<DBusMessage> CallAsync(DBusMessage call, CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<DBusMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_writeLock)
        {
            if (_disposed)
            {
                throw new DBusException("org.freedesktop.DBus.Error.Disconnected", "D-Bus connection closed.");
            }

            call.Serial = (uint)Interlocked.Increment(ref _serial);
            _pending[call.Serial] = completion;
            byte[] data = call.Serialize();
            _stream.Write(data, 0, data.Length);
        }

        if (cancellationToken.CanBeCanceled)
        {
            uint serial = call.Serial;
            cancellationToken.Register(() =>
            {
                if (_pending.TryRemove(serial, out TaskCompletionSource<DBusMessage>? pending))
                {
                    pending.TrySetCanceled(cancellationToken);
                }
            });
        }

        return completion.Task;
    }

    /// <summary>Calls a method on the bus daemon (<c>org.freedesktop.DBus</c>).</summary>
    public Task<DBusMessage> CallBusAsync(string member, string signature = "", params object?[] args) =>
        CallAsync(DBusMessage.MethodCall("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", member, signature, args));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
        }

        _stream.Dispose();
    }
}
