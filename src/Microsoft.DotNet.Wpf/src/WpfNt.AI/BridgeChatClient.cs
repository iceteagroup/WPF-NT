// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace WpfNt.Devices;

/// <summary>
///  The <see cref="IChatClient"/> over a native bridge of the model (Android/NTAIBridge.java, iOS/Native/NTAI): the
///  conversation goes to the bridge as JSON (<c>{"messages":[{"role":"system|user|assistant","text":"..."}],
///  "temperature":0.7,"maxTokens":200}</c>), the text comes back through a <see cref="BridgeResponse"/>.
/// </summary>
/// <remarks>
///  Text, streaming, system instructions, temperature and maximum output tokens. Tools, structured (JSON schema)
///  responses and non-text content throw <see cref="NotSupportedException"/>.
/// </remarks>
internal abstract class BridgeChatClient : IChatClient
{
    private readonly string _modelId;
    private readonly ChatClientMetadata _metadata;

    protected BridgeChatClient(string providerName, string modelId)
    {
        _modelId = modelId;
        _metadata = new ChatClientMetadata(providerName, null, modelId);
    }

    /// <summary>Starts a request; <paramref name="response"/> receives the deltas and the end. Disposing the result cancels it.</summary>
    protected abstract IDisposable Start(string requestJson, bool stream, BridgeResponse response);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        string request = CreateRequest(messages, options);
        cancellationToken.ThrowIfCancellationRequested();
        BridgeResponse response = new();
        using IDisposable cancellation = Start(request, stream: false, response);
        using CancellationTokenRegistration registration = cancellationToken.Register(cancellation.Dispose);
        string text = await response.Completion.ConfigureAwait(false);
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = _modelId,
            FinishReason = ChatFinishReason.Stop,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string request = CreateRequest(messages, options);
        cancellationToken.ThrowIfCancellationRequested();
        BridgeResponse response = new();
        using IDisposable cancellation = Start(request, stream: true, response);
        using CancellationTokenRegistration registration = cancellationToken.Register(cancellation.Dispose);
        string responseId = Guid.NewGuid().ToString("N");
        await foreach (string delta in response.Deltas.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = _modelId, ResponseId = responseId };
        }

        await response.Completion.ConfigureAwait(false);
        yield return new ChatResponseUpdate { Role = ChatRole.Assistant, ModelId = _modelId, ResponseId = responseId, FinishReason = ChatFinishReason.Stop };
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is not null ? null
            : serviceType == typeof(ChatClientMetadata) ? _metadata
            : serviceType.IsInstanceOfType(this) ? this
            : null;
    }

    public void Dispose()
    {
    }

    /// <summary>The JSON request of the bridge: text messages, temperature, maximum output tokens.</summary>
    private static string CreateRequest(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (options?.Tools is { Count: > 0 })
        {
            throw new NotSupportedException("Tool calling is not supported by the on-device model client.");
        }

        if (options?.ResponseFormat is ChatResponseFormatJson)
        {
            throw new NotSupportedException("Structured (JSON) responses are not supported by the on-device model client.");
        }

        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("messages");
            int count = 0;
            foreach (ChatMessage message in messages)
            {
                string role = message.Role == ChatRole.System ? "system"
                    : message.Role == ChatRole.User ? "user"
                    : message.Role == ChatRole.Assistant ? "assistant"
                    : throw new NotSupportedException($"Messages with the role '{message.Role}' are not supported by the on-device model client.");
                foreach (AIContent content in message.Contents)
                {
                    if (content is not TextContent and not TextReasoningContent)
                    {
                        throw new NotSupportedException($"{content.GetType().Name} is not supported by the on-device model client: only text.");
                    }
                }

                writer.WriteStartObject();
                writer.WriteString("role", role);
                writer.WriteString("text", message.Text);
                writer.WriteEndObject();
                count++;
            }

            writer.WriteEndArray();
            if (count == 0)
            {
                throw new ArgumentException("The conversation has no messages.", nameof(messages));
            }

            if (options?.Temperature is float temperature)
            {
                writer.WriteNumber("temperature", temperature);
            }

            if (options?.MaxOutputTokens is int maxTokens)
            {
                writer.WriteNumber("maxTokens", maxTokens);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}

/// <summary>The response of a bridge: its deltas into a channel, its end into a task.</summary>
internal sealed class BridgeResponse
{
    private readonly Channel<string> _deltas = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource<string> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ChannelReader<string> Deltas => _deltas.Reader;

    public Task<string> Completion => _completion.Task;

    public void OnDelta(string? text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            _deltas.Writer.TryWrite(text);
        }
    }

    public void OnComplete(string? text, string? error, bool cancelled)
    {
        if (cancelled)
        {
            _deltas.Writer.TryComplete(new OperationCanceledException());
            _completion.TrySetCanceled();
        }
        else if (error is not null)
        {
            InvalidOperationException exception = new(error);
            _deltas.Writer.TryComplete(exception);
            _completion.TrySetException(exception);
        }
        else
        {
            _deltas.Writer.TryComplete();
            _completion.TrySetResult(text ?? string.Empty);
        }
    }
}
