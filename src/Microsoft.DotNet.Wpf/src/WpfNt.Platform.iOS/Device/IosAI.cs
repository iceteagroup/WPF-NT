// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using WpfNt.Devices;
using Foundation;
using Microsoft.Extensions.AI;
using ObjCRuntime;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Apple Intelligence (Foundation Models, iOS 26+). Foundation Models has a Swift-only API: the NTAI framework
///  (Native/NTAI, built by the <c>XcodeProject</c> item of this project, as Microsoft.Maui.Essentials.AI builds its own
///  bridge) exposes it as Objective-C classes, called here through the Objective-C runtime. The module is created only
///  on iOS 26 or later, when the framework is linked (<see cref="IsPresent"/>).
/// </summary>
/// <remarks>
///  The chat client supports text, streaming, system instructions, temperature and maximum output tokens. Tools,
///  structured (JSON schema) responses and images throw <see cref="NotSupportedException"/>. iOS manages the model:
///  <see cref="DownloadModelAsync"/> only reports whether it is available.
/// </remarks>
internal sealed class IosAI : IPlatformAI
{
    private const int StatusAvailable = 0;
    private const int StatusDeviceNotEligible = 1;
    private const int StatusNotEnabled = 2;
    private const int StatusModelNotReady = 3;
    private const int StatusSystemTooOld = 4;

    private static readonly IntPtr s_bridge = Class.GetHandle("NTAIBridge");
    private static readonly IntPtr s_availability = Selector.GetHandle("availability");
    private static readonly IntPtr s_respond = Selector.GetHandle("respond:stream:handler:");
    private static readonly IntPtr s_cancel = Selector.GetHandle("cancel");

    private AppleChatClient? _chatClient;

    /// <summary>Whether the NTAI framework is linked into the application.</summary>
    internal static bool IsPresent => s_bridge != IntPtr.Zero;

    public string ModelName => "Apple Intelligence";

    public IChatClient ChatClient => LazyInitializer.EnsureInitialized(ref _chatClient, static () => new AppleChatClient());

    public Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        AIModelAvailability availability = (int)nint_objc_msgSend(s_bridge, s_availability) switch
        {
            StatusAvailable => AIModelAvailability.Available,
            StatusDeviceNotEligible => AIModelAvailability.DeviceNotEligible,
            StatusNotEnabled => AIModelAvailability.NotEnabled,
            StatusModelNotReady => AIModelAvailability.Downloading,
            StatusSystemTooOld => AIModelAvailability.NotSupported,
            _ => AIModelAvailability.Unknown,
        };

        return Task.FromResult(new AIModelStatus(availability, AIModelCapabilities.Text | AIModelCapabilities.Streaming));
    }

    public async Task<bool> DownloadModelAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        // The system downloads and updates the model when Apple Intelligence is turned on.
        bool available = (await GetStatusAsync(cancellationToken).ConfigureAwait(false)).IsAvailable;
        if (available)
        {
            progress?.Report(1);
        }

        return available;
    }

    [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern nint nint_objc_msgSend(IntPtr receiver, IntPtr selector);

    [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr IntPtr_objc_msgSend_IntPtr_byte_IntPtr(IntPtr receiver, IntPtr selector, IntPtr arg1, byte arg2, IntPtr arg3);

    [DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void void_objc_msgSend(IntPtr receiver, IntPtr selector);

    /// <summary>Starts a request; the handler receives the deltas and the end. Disposing the result cancels it.</summary>
    private static IDisposable Start(string requestJson, bool stream, ResponseHandler handler)
    {
        using NSString json = new(requestJson);
        IntPtr cancellation = IntPtr_objc_msgSend_IntPtr_byte_IntPtr(s_bridge, s_respond, json.Handle, stream ? (byte)1 : (byte)0, handler.Handle);
        NSObject? token = cancellation == IntPtr.Zero ? null : ObjCRuntime.Runtime.GetNSObject<NSObject>(cancellation);
        return new Cancellation(token);
    }

    private sealed class Cancellation(NSObject? token) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (token is not null && Interlocked.Exchange(ref _done, 1) == 0)
            {
                void_objc_msgSend(token.Handle, s_cancel);
            }
        }
    }

    /// <summary>The NTAIResponseHandler protocol of the bridge: deltas into a channel, the end into a task.</summary>
    [Register("WpfNtAIResponseHandler")]
    private sealed class ResponseHandler : NSObject
    {
        private readonly Channel<string> _deltas = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        private readonly TaskCompletionSource<string> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ChannelReader<string> Deltas => _deltas.Reader;

        public Task<string> Completion => _completion.Task;

        [Export("onDelta:")]
        public void OnDelta(NSString text) => _deltas.Writer.TryWrite(text.ToString());

        [Export("onCompleteWithText:error:cancelled:")]
        public void OnComplete(NSString? text, NSString? error, bool cancelled)
        {
            if (cancelled)
            {
                OperationCanceledException exception = new();
                _deltas.Writer.TryComplete(exception);
                _completion.TrySetCanceled();
            }
            else if (error is not null)
            {
                InvalidOperationException exception = new(error.ToString());
                _deltas.Writer.TryComplete(exception);
                _completion.TrySetException(exception);
            }
            else
            {
                _deltas.Writer.TryComplete();
                _completion.TrySetResult(text?.ToString() ?? string.Empty);
            }
        }
    }

    /// <summary>The <see cref="IChatClient"/> over the bridge.</summary>
    private sealed class AppleChatClient : IChatClient
    {
        private const string ModelId = "apple-intelligence";

        private static readonly ChatClientMetadata s_metadata = new("apple-intelligence", null, ModelId);

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            string request = CreateRequest(messages, options);
            cancellationToken.ThrowIfCancellationRequested();
            ResponseHandler handler = new();
            using IDisposable cancellation = Start(request, stream: false, handler);
            using CancellationTokenRegistration registration = cancellationToken.Register(cancellation.Dispose);
            string text = await handler.Completion.ConfigureAwait(false);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
            {
                ModelId = ModelId,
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
            ResponseHandler handler = new();
            using IDisposable cancellation = Start(request, stream: true, handler);
            using CancellationTokenRegistration registration = cancellationToken.Register(cancellation.Dispose);
            string responseId = Guid.NewGuid().ToString("N");
            await foreach (string delta in handler.Deltas.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = ModelId, ResponseId = responseId };
            }

            await handler.Completion.ConfigureAwait(false);
            yield return new ChatResponseUpdate { Role = ChatRole.Assistant, ModelId = ModelId, ResponseId = responseId, FinishReason = ChatFinishReason.Stop };
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            return serviceKey is not null ? null
                : serviceType == typeof(ChatClientMetadata) ? s_metadata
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
                throw new NotSupportedException("Tool calling is not supported by the on-device model client on iOS.");
            }

            if (options?.ResponseFormat is ChatResponseFormatJson)
            {
                throw new NotSupportedException("Structured (JSON) responses are not supported by the on-device model client on iOS.");
            }

            using System.IO.MemoryStream buffer = new();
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
                        : throw new NotSupportedException($"Messages with the role '{message.Role}' are not supported by the on-device model client on iOS.");
                    foreach (AIContent content in message.Contents)
                    {
                        if (content is not TextContent and not TextReasoningContent)
                        {
                            throw new NotSupportedException($"{content.GetType().Name} is not supported by the on-device model client on iOS: only text.");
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
}
