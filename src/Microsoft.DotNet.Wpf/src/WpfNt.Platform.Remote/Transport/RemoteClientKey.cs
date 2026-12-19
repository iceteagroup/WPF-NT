// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WpfNt.Platform.Remote;

/// <summary>
///  Whether an application's session is bound to a key of its browser (WPFNT_REMOTE_CLIENT_KEY;
///  docs/REMOTE.md, "Security").
/// </summary>
internal enum RemoteClientKeyPolicy
{
    /// <summary>The default: the first page's hello must carry its public key and be signed; so must every later message.</summary>
    Required,

    /// <summary>A page that sends a key is bound to it; a page without one (no Web Crypto) gets an unbound session.</summary>
    Optional,

    /// <summary>No keys: the messages of the page are not signed, and signatures are ignored.</summary>
    Off,
}

/// <summary>
///  A public key of a browser and the counters it signed with (docs/REMOTE.md, "Security"). The page creates an ECDSA
///  P-256 key pair with Web Crypto whose private key cannot be read by script, keeps it in IndexedDB for its tab, and
///  signs every message it sends: the message goes as <c>{epoch}.{sequence}.{signature}</c>, a new line, then its JSON
///  text. The signed bytes are the UTF-8 of <c>{session}.{epoch}.{sequence}</c>: the session's id (made by the page with
///  its key, bound with it) and the counter, not the message, so that signing costs the same for an acknowledgement and
///  a large upload; the content of the messages is protected by TLS, the counter against replays. The signature is r||s
///  (64 bytes, Web Crypto's format and .NET's default), in base64url.
///  <para>
///   The counter is accepted once (<see cref="Accept"/>): the epoch is the time the page started (a reload starts a
///   higher one) and the sequence counts the messages of that page. Messages of one page arrive in order on a socket,
///   but a page that reconnects may have messages of its old socket still on the way, so a sequence up to
///   <see cref="Window"/> below the highest is still accepted once. A captured message cannot be sent again, and a
///   routing id or a socket address copied from the browser does not open the session without the key.
///  </para>
/// </summary>
internal sealed class RemoteClientKey : IDisposable
{
    /// <summary>How far below the highest sequence of an epoch a sequence not seen yet is still accepted.</summary>
    internal const int Window = 64;

    /// <summary>The longest first line accepted (two counters of up to 18 digits and 86 characters of signature).</summary>
    internal const int MaxLineLength = 160;

    /// <summary>
    ///  The sequence of the page's <c>leave</c>, signed ahead of time (a page that unloads cannot wait for a signature).
    ///  It is above every sequence a page reaches, so once accepted nothing else of its epoch is.
    /// </summary>
    internal const long LeaveSequence = 1L << 50;

    private readonly object _lock = new();
    private readonly byte[] _session;
    private readonly ECDsa _ecdsa;
    private readonly byte[] _x;
    private readonly byte[] _y;
    private long _epoch;
    private long _highest;
    private ulong _mask; // bit n: the sequence _highest - 1 - n was accepted.

    private RemoteClientKey(string session, ECDsa ecdsa, byte[] x, byte[] y)
    {
        Session = session;
        _session = Encoding.ASCII.GetBytes(session + ".");
        _ecdsa = ecdsa;
        _x = x;
        _y = y;
    }

    /// <summary>The id of the session the key signs for (the page's, sent with the key in its first hello).</summary>
    internal string Session { get; }

    /// <summary>Whether a session id is well formed: 16 to 64 characters of base64url.</summary>
    internal static bool IsSessionId(string? id)
        => id is { Length: >= 16 and <= 64 } && id.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');

    /// <summary>
    ///  The key of a JWK (<c>{"kty": "EC", "crv": "P-256", "x": ..., "y": ...}</c>) for a session, or null when it is not
    ///  a P-256 public key whose point is on the curve, or the session id is not well formed.
    /// </summary>
    internal static RemoteClientKey? FromJwk(JsonElement jwk, string? session)
    {
        if (!IsSessionId(session) || jwk.ValueKind != JsonValueKind.Object
            || !IsString(jwk, "kty", "EC") || !IsString(jwk, "crv", "P-256")
            || Base64Url(jwk, "x") is not { Length: 32 } x || Base64Url(jwk, "y") is not { Length: 32 } y)
        {
            return null;
        }

        ECDsa ecdsa = ECDsa.Create();
        try
        {
            // ImportParameters refuses a point that is not on the curve.
            ecdsa.ImportParameters(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = x, Y = y } });
            return new RemoteClientKey(session!, ecdsa, x, y);
        }
        catch (CryptographicException)
        {
            ecdsa.Dispose();
            return null;
        }
    }

    /// <summary>Whether a JWK is this key.</summary>
    internal bool IsSame(JsonElement jwk)
        => jwk.ValueKind == JsonValueKind.Object && Base64Url(jwk, "x") is { } x && Base64Url(jwk, "y") is { } y
            && x.AsSpan().SequenceEqual(_x) && y.AsSpan().SequenceEqual(_y);

    /// <summary>
    ///  Splits a message of the page into its first line (the counter and the signature) and its JSON text. A text that
    ///  does not start with a digit has no first line (<paramref name="line"/> empty, the JSON is all of it). False: the
    ///  text starts with a digit but has no line end within <see cref="MaxLineLength"/>.
    /// </summary>
    internal static bool TrySplit(ReadOnlyMemory<byte> data, out ReadOnlyMemory<byte> line, out ReadOnlyMemory<byte> json)
    {
        ReadOnlySpan<byte> span = data.Span;
        if (span.IsEmpty || span[0] is < (byte)'0' or > (byte)'9')
        {
            line = default;
            json = data;
            return true;
        }

        int end = span[..Math.Min(span.Length, MaxLineLength + 1)].IndexOf((byte)'\n');
        if (end < 0)
        {
            line = default;
            json = default;
            return false;
        }

        line = data[..end];
        json = data[(end + 1)..];
        return true;
    }

    /// <summary>
    ///  Whether <paramref name="line"/> (<c>{epoch}.{sequence}.{signature}</c>) is this key's signature of its session
    ///  and counter, with a counter not used before. A valid signature uses its counter up.
    /// </summary>
    internal bool Verify(ReadOnlySpan<byte> line)
    {
        if (!TryParseLine(line, out long epoch, out long sequence, out int prefix, out byte[]? signature) || signature is null)
        {
            return false;
        }

        // "{session}.{epoch}.{sequence}": the session, then the counter without its last dot.
        byte[] signed = new byte[_session.Length + prefix - 1];
        _session.CopyTo(signed, 0);
        line[..(prefix - 1)].CopyTo(signed.AsSpan(_session.Length));
        lock (_lock)
        {
            return _ecdsa.VerifyData(signed, signature, HashAlgorithmName.SHA256) && Accept(epoch, sequence);
        }
    }

    /// <summary>
    ///  The anti-replay window: whether a counter is new. A lower epoch than the current one is refused; a higher one
    ///  starts again from its sequence; in the current epoch a sequence is accepted once, if it is above the highest or
    ///  at most <see cref="Window"/> below it.
    /// </summary>
    internal bool Accept(long epoch, long sequence)
    {
        lock (_lock)
        {
            if (epoch < _epoch || epoch <= 0 || sequence < 0)
            {
                return false;
            }

            if (epoch > _epoch)
            {
                _epoch = epoch;
                _highest = sequence;
                _mask = 0;
                return true;
            }

            if (sequence > _highest)
            {
                long shift = sequence - _highest;
                _mask = shift > Window ? 0 : shift == Window ? 1UL << (Window - 1) : (_mask << (int)shift) | (1UL << (int)(shift - 1));
                _highest = sequence;
                return true;
            }

            long distance = _highest - sequence;
            if (distance == 0 || distance > Window)
            {
                return false;
            }

            ulong bit = 1UL << (int)(distance - 1);
            if ((_mask & bit) != 0)
            {
                return false;
            }

            _mask |= bit;
            return true;
        }
    }

    public void Dispose() => _ecdsa.Dispose();

    /// <summary>Reads <c>{epoch}.{sequence}.{signature}</c>; <paramref name="prefix"/>: the length of <c>{epoch}.{sequence}.</c>.</summary>
    private static bool TryParseLine(ReadOnlySpan<byte> line, out long epoch, out long sequence, out int prefix, out byte[]? signature)
    {
        epoch = sequence = prefix = 0;
        signature = null;
        if (line.Length > MaxLineLength)
        {
            return false;
        }

        int first = line.IndexOf((byte)'.');
        if (first < 0)
        {
            return false;
        }

        int second = line[(first + 1)..].IndexOf((byte)'.');
        if (second < 0)
        {
            return false;
        }

        second += first + 1;
        if (!TryParseCounter(line[..first], out epoch) || !TryParseCounter(line[(first + 1)..second], out sequence))
        {
            return false;
        }

        prefix = second + 1;
        signature = Base64Url(Encoding.ASCII.GetString(line[prefix..]));
        return signature is { Length: 64 };
    }

    // Digits only (no sign, no spaces), at most 18 of them: always a long.
    private static bool TryParseCounter(ReadOnlySpan<byte> text, out long value)
    {
        value = 0;
        if (text.IsEmpty || text.Length > 18)
        {
            return false;
        }

        foreach (byte c in text)
        {
            if (c is < (byte)'0' or > (byte)'9')
            {
                return false;
            }

            value = (value * 10) + (c - '0');
        }

        return true;
    }

    private static bool IsString(JsonElement element, string name, string value)
        => element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String && property.ValueEquals(value);

    private static byte[]? Base64Url(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String ? Base64Url(property.GetString()!) : null;

    /// <summary>Decodes base64url without padding (null: not base64url).</summary>
    internal static byte[]? Base64Url(string text)
    {
        if (text.Length % 4 == 1 || text.Length > 1024)
        {
            return null;
        }

        foreach (char c in text)
        {
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_'))
            {
                return null;
            }
        }

        string base64 = text.Replace('-', '+').Replace('_', '/') + (text.Length % 4) switch { 2 => "==", 3 => "=", _ => "" };
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>
///  The key an application instance is bound to (docs/REMOTE.md, "Security"), and the checks of what its pages send:
///  the first valid signed hello binds its public key, which is never replaced; every later hello and message, on any
///  connection, must be signed with it. Both remote hosts use it; thread-safe.
/// </summary>
internal sealed class RemoteClientKeys : IDisposable
{
    /// <summary>The page's text for a hello without a key or a signature, when keys are required.</summary>
    internal const string NeedsSecureConnection = "This application needs a secure connection (HTTPS).";

    /// <summary>The page's text for a hello the bound key did not sign (another browser, or a key it lost).</summary>
    internal const string OpenElsewhere = "This application is open in another browser.";

    /// <summary>The page's text for a later message that is not signed with the bound key, or was sent before.</summary>
    internal const string NotVerified = "A message of this page could not be verified.";

    /// <summary>The close status of a connection refused for its key (a WebSocket close code of the application range).</summary>
    internal const int RefusedStatus = 4401;

    private readonly object _lock = new();
    private RemoteClientKey? _bound;

    /// <summary>The policy (the default: <see cref="RemoteClientKeyPolicy.Required"/>).</summary>
    internal RemoteClientKeyPolicy Policy { get; set; } = RemoteClientKeyPolicy.Required;

    /// <summary>Whether a page's key is bound to this instance.</summary>
    internal bool IsBound
    {
        get
        {
            lock (_lock)
            {
                return _bound is not null;
            }
        }
    }

    /// <summary>The policy of a variable's value: <c>optional</c>, <c>off</c>, or else <c>required</c>.</summary>
    internal static RemoteClientKeyPolicy ParsePolicy(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "optional" => RemoteClientKeyPolicy.Optional,
        "off" => RemoteClientKeyPolicy.Off,
        _ => RemoteClientKeyPolicy.Required,
    };

    /// <summary>The policy's name, as the page reads it (<c>data-client-key</c> of its page).</summary>
    internal static string PolicyName(RemoteClientKeyPolicy policy) => policy switch
    {
        RemoteClientKeyPolicy.Optional => "optional",
        RemoteClientKeyPolicy.Off => "off",
        _ => "required",
    };

    /// <summary>
    ///  Checks a page's hello: its JSON (<paramref name="json"/>, as signed) on success, else the reason for the page
    ///  (<paramref name="refusal"/>). The first valid signed hello binds its key.
    /// </summary>
    internal bool CheckHello(ReadOnlyMemory<byte> data, out ReadOnlyMemory<byte> json, out string? refusal)
    {
        refusal = null;
        if (!RemoteClientKey.TrySplit(data, out ReadOnlyMemory<byte> line, out json))
        {
            refusal = NotVerified;
            return false;
        }

        if (Policy == RemoteClientKeyPolicy.Off)
        {
            return true;
        }

        JsonElement jwk;
        bool hasKey;
        string? session = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            JsonElement key = default;
            hasKey = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("key", out key) && key.ValueKind == JsonValueKind.Object;
            jwk = hasKey ? key.Clone() : default;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("sid", out JsonElement sid) && sid.ValueKind == JsonValueKind.String)
            {
                session = sid.GetString();
            }
        }
        catch (JsonException)
        {
            refusal = NotVerified;
            return false;
        }

        lock (_lock)
        {
            if (_bound is { } bound)
            {
                // A bound instance: the same key, and its signature.
                if (line.IsEmpty || (hasKey && !bound.IsSame(jwk)) || (session is not null && session != bound.Session) || !bound.Verify(line.Span))
                {
                    refusal = line.IsEmpty && !hasKey ? NeedsSecureConnection : OpenElsewhere;
                    return false;
                }

                return true;
            }

            if (!hasKey)
            {
                // No Web Crypto in the page (not a secure context): an unbound session, if the policy allows.
                if (Policy == RemoteClientKeyPolicy.Required)
                {
                    refusal = NeedsSecureConnection;
                    return false;
                }

                return true;
            }

            // The first key: its hello proves the page holds the private key.
            RemoteClientKey? key = RemoteClientKey.FromJwk(jwk, session);
            if (key is null || line.IsEmpty || !key.Verify(line.Span))
            {
                key?.Dispose();
                refusal = NotVerified;
                return false;
            }

            _bound = key;
            return true;
        }
    }

    /// <summary>Checks a later message of a page: its JSON (as signed) when it is valid.</summary>
    internal bool CheckMessage(ReadOnlyMemory<byte> data, out ReadOnlyMemory<byte> json)
    {
        if (!RemoteClientKey.TrySplit(data, out ReadOnlyMemory<byte> line, out json))
        {
            return false;
        }

        RemoteClientKey? bound;
        lock (_lock)
        {
            bound = _bound;
        }

        // Unbound (keys off, or optional and no key yet): nothing to check.
        return Policy == RemoteClientKeyPolicy.Off || bound is null || (!line.IsEmpty && bound.Verify(line.Span));
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _bound?.Dispose();
            _bound = null;
        }
    }
}
