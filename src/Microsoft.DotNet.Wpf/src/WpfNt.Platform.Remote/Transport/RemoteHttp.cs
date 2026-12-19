// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net.WebSockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace WpfNt.Platform.Remote;

/// <summary>
///  The little HTTP of the remote backend (docs/REMOTE.md): one request per connection, read from a stream, answered
///  with a file of the display client or upgraded to a WebSocket. No dependency on the rest of the backend: the broker
///  (<c>wpf-nt serve</c>, WpfNt.Runner) compiles this file too, with RemoteClientKey.cs.
/// </summary>
internal static class RemoteHttp
{
    private const int MaxHeaderBytes = 16 * 1024;

    /// <summary>A request: its method, path (without the query), query values and headers (names in lower case).</summary>
    internal sealed record Request(string Method, string Path, IReadOnlyDictionary<string, string> Query, IReadOnlyDictionary<string, string> Headers)
    {
        internal string? Header(string name) => Headers.TryGetValue(name, out string? value) ? value : null;

        internal string? QueryValue(string name) => Query.TryGetValue(name, out string? value) ? value : null;

        internal bool IsWebSocket => string.Equals(Header("upgrade"), "websocket", StringComparison.OrdinalIgnoreCase) && Header("sec-websocket-key") is not null;
    }

    /// <summary>Reads the request line and the headers (null: not HTTP, or too long). Leaves the stream after them.</summary>
    internal static async Task<Request?> ReadRequestAsync(Stream stream, CancellationToken cancel)
    {
        byte[] buffer = new byte[MaxHeaderBytes];
        int length = 0;
        while (true)
        {
            if (length == buffer.Length)
            {
                return null;
            }

            // One byte at a time: nothing after the headers may be read (a WebSocket's first frame can follow).
            int read = await stream.ReadAsync(buffer.AsMemory(length, 1), cancel).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            length++;
            if (length >= 4 && buffer[length - 4] == '\r' && buffer[length - 3] == '\n' && buffer[length - 2] == '\r' && buffer[length - 1] == '\n')
            {
                break;
            }
        }

        string[] lines = Encoding.ASCII.GetString(buffer, 0, length - 4).Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length < 3)
        {
            return null;
        }

        Dictionary<string, string> headers = new(StringComparer.Ordinal);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
            }
        }

        string target = first[1];
        int question = target.IndexOf('?');
        string path = Uri.UnescapeDataString(question < 0 ? target : target[..question]);
        Dictionary<string, string> query = new(StringComparer.Ordinal);
        if (question >= 0)
        {
            foreach (string pair in target[(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = pair.IndexOf('=');
                string name = Uri.UnescapeDataString(equals < 0 ? pair : pair[..equals]);
                query[name] = equals < 0 ? "" : Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
            }
        }

        return new Request(first[0], path, query, headers);
    }

    /// <summary>Answers with a status and a body.</summary>
    internal static async Task RespondAsync(Stream stream, int status, string contentType, byte[] body, CancellationToken cancel, string? extraHeaders = null)
    {
        string reason = status switch { 200 => "OK", 308 => "Permanent Redirect", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 503 => "Service Unavailable", _ => "Error" };
        string head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\n"
            + "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n"
            + (extraHeaders ?? "") + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancel).ConfigureAwait(false);
        await stream.WriteAsync(body, cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
    }

    internal static Task RespondTextAsync(Stream stream, int status, string text, CancellationToken cancel)
        => RespondAsync(stream, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text), cancel);

    /// <summary>Completes the WebSocket handshake of <paramref name="request"/> and returns the server side of the socket.</summary>
    internal static async Task<WebSocket> AcceptWebSocketAsync(Stream stream, Request request, CancellationToken cancel)
    {
        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(request.Header("sec-websocket-key") + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        string head = $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
        return WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(20) });
    }

    /// <summary>
    ///  Whether a WebSocket request comes from the page it serves: the Origin header names the host of the request (a page
    ///  of another site cannot open the session with the user's cookies or a guessed token). No Origin: not a browser.
    /// </summary>
    internal static bool SameOrigin(Request request)
    {
        string? origin = request.Header("origin");
        string? host = request.Header("host");
        if (origin is null)
        {
            return true;
        }

        return host is not null && Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) && string.Equals(uri.Authority, host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Compares two secrets in constant time.</summary>
    internal static bool SecretEquals(string? given, string expected)
        => given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));

    /// <summary>A new secret: 32 random bytes, URL-safe base64.</summary>
    internal static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The prefix of the embedded files of the display client (<see cref="ClientFile"/>).</summary>
    internal const string ClientResources = "WpfNt.Remote.";

    /// <summary>
    ///  A file of the display client: the page (<c>/</c>, <c>/index.html</c>) and its scripts (<c>/name.js</c>), embedded in
    ///  the assembly that compiled this file as <see cref="ClientResources"/> + the file's name. Null for anything else.
    ///  The page tells its script the policy of client keys (<c>data-client-key</c>: whether it may connect without Web
    ///  Crypto, and whether it signs at all).
    /// </summary>
    internal static (string ContentType, byte[] Body)? ClientFile(string path, RemoteClientKeyPolicy clientKeys = RemoteClientKeyPolicy.Required)
    {
        string name = path is "/" or "/index.html" ? "index.html" : path.Length > 1 ? path[1..] : "";
        bool script = name.EndsWith(".js", StringComparison.Ordinal) && name[..^3].Length > 0 && name[..^3].All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
        if (name != "index.html" && !script)
        {
            return null;
        }

        using Stream? source = typeof(RemoteHttp).Assembly.GetManifestResourceStream(ClientResources + name);
        if (source is null)
        {
            return null;
        }

        using MemoryStream copy = new();
        source.CopyTo(copy);
        if (script)
        {
            return ("text/javascript; charset=utf-8", copy.ToArray());
        }

        string page = Encoding.UTF8.GetString(copy.ToArray()).Replace("data-client-key=\"required\"", $"data-client-key=\"{RemoteClientKeys.PolicyName(clientKeys)}\"", StringComparison.Ordinal);
        return ("text/html; charset=utf-8", Encoding.UTF8.GetBytes(page));
    }

    /// <summary>The headers that keep the page from being framed by another site or loading anything but its own scripts.</summary>
    internal const string PageHeaders = "Content-Security-Policy: default-src 'self'; script-src 'self' 'unsafe-eval'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; "
        + "connect-src 'self'; frame-src *; frame-ancestors 'self'\r\nX-Frame-Options: SAMEORIGIN\r\n";
}
