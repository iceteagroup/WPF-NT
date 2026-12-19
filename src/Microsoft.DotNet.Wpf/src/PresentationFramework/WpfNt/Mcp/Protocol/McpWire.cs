// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace WpfNt.Mcp;

/// <summary>
/// JSON-RPC 2.0 messages, one per line (UTF-8, '\n'), over a stream: the pipe between <c>wpf-nt mcp</c> and an
/// application, the loopback bridge, and the standard input and output of the MCP server (docs/MCP.md). Shared source:
/// compiled into PresentationFramework and into the wpf-nt tool.
/// </summary>
internal sealed class McpWire : IDisposable
{
    private readonly Stream _stream;
    private readonly StreamReader _reader;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private static readonly byte[] s_newLine = [(byte)'\n'];

    // Quotes in strings as \", not \u0022 (the text content of MCP results is JSON in a string): still valid JSON.
    private static readonly JsonSerializerOptions s_options = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public McpWire(Stream stream)
        : this(stream, stream)
    {
    }

    public McpWire(Stream input, Stream output)
    {
        _stream = output;
        _reader = new StreamReader(input, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 65536, leaveOpen: true);
    }

    /// <summary>The next message, or <see langword="null"/> at the end of the stream. Lines that are not JSON objects are skipped.</summary>
    public async Task<JsonObject?> ReadAsync(CancellationToken cancellation = default)
    {
        while (true)
        {
            string? line = await _reader.ReadLineAsync(cancellation).ConfigureAwait(false);
            if (line is null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                if (JsonNode.Parse(line) is JsonObject message)
                {
                    return message;
                }
            }
            catch (JsonException)
            {
                // Not JSON: ignored, as MCP clients ignore stray output.
            }
        }
    }

    public async Task WriteAsync(JsonObject message, CancellationToken cancellation = default)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(message.ToJsonString(s_options));
        await _writeLock.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
            await _stream.WriteAsync(s_newLine, cancellation).ConfigureAwait(false);
            await _stream.FlushAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
        _writeLock.Dispose();
    }

    public static JsonObject Request(JsonNode? id, string method, JsonObject? parameters = null)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["method"] = method };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        return message;
    }

    public static JsonObject Notification(string method, JsonObject? parameters = null)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        return message;
    }

    public static JsonObject Result(JsonNode? id, JsonNode? result)
        => new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result ?? new JsonObject() };

    public static JsonObject Error(JsonNode? id, int code, string message, JsonNode? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
        {
            error["data"] = data;
        }

        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = error };
    }

    /// <summary>
    /// A JSON number as a double, whatever it was made from (parsed text, or an int/long/double put into a node): from
    /// its JSON text, without the serializer, which trimmed applications may not have (no <c>GetValue&lt;double&gt;</c>).
    /// </summary>
    public static double Number(JsonNode node)
        => double.Parse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>A JSON number as an int (see <see cref="Number"/>), or null when the node is not a number.</summary>
    public static int? Int(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number ? (int)Number(value) : null;

    /// <summary>A JSON string's text, or null when the node is not a string.</summary>
    public static string? Text(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>A JSON boolean, or null when the node is not one.</summary>
    public static bool? Bool(JsonNode? node)
        => node is JsonValue value ? value.GetValueKind() switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;

    /// <summary>JSON-RPC error codes.</summary>
    public const int ParseError = -32700;
    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;

    /// <summary>A tool failed (the target does not exist, a value cannot be converted...): the message says why.</summary>
    public const int ToolFailed = -32000;

    /// <summary>The token of hello is wrong, or a call came before hello.</summary>
    public const int Unauthorized = -32001;

    /// <summary>The application is read-only (WPF_NT_MCP_READONLY) and the tool changes something.</summary>
    public const int ReadOnly = -32002;

    /// <summary>The UI thread did not run the request in time.</summary>
    public const int Busy = -32003;
}

/// <summary>An error a tool reports to its caller, with a message meant for a person (or an agent).</summary>
internal sealed class McpToolException(string message, int code = McpWire.ToolFailed) : Exception(message)
{
    public int Code { get; } = code;
}
