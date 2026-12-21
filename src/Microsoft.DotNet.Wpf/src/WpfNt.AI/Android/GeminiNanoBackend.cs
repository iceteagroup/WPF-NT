// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Com.Iceteagroup.Ntai;
using Microsoft.Extensions.AI;

namespace WpfNt.Devices;

/// <summary>
///  Gemini Nano through ML Kit's GenAI Prompt API (AICore runs the model). Android/NTAIBridge.java is a small Java
///  bridge over ML Kit's Java API, compiled and bound with this project (AndroidJavaSource), as iOS/Native/NTAI is over
///  Foundation Models. Needs API 26 or later (<see cref="DeviceAI"/> does not create it on older systems) and a device
///  with AICore.
/// </summary>
/// <remarks>
///  The chat client (<see cref="BridgeChatClient"/>) supports text, streaming, system instructions, temperature and
///  maximum output tokens. The model is downloaded only by <see cref="DownloadModelAsync"/>.
/// </remarks>
[SupportedOSPlatform("android26.0")]
internal sealed class GeminiNanoBackend : IDeviceAIBackend
{
    // ML Kit's FeatureStatus and Feature values.
    private const int StatusUnavailable = 0;
    private const int StatusDownloadable = 1;
    private const int StatusDownloading = 2;
    private const int StatusAvailable = 3;
    private const int FeatureThinkingMode = 2;

    private GeminiChatClient? _chatClient;

    public string ModelName => "Gemini Nano";

    public IChatClient ChatClient => LazyInitializer.EnsureInitialized(ref _chatClient, static () => new GeminiChatClient());

    public async Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        StatusHandler handler = new();
        NTAIBridge.CheckStatus(handler);
        (int status, int features) = await handler.Result.WaitAsync(cancellationToken).ConfigureAwait(false);
        AIModelAvailability availability = status switch
        {
            StatusAvailable => AIModelAvailability.Available,
            StatusDownloadable => AIModelAvailability.Downloadable,
            StatusDownloading => AIModelAvailability.Downloading,
            StatusUnavailable => AIModelAvailability.DeviceNotEligible,
            _ => AIModelAvailability.Unknown,
        };

        AIModelCapabilities capabilities = AIModelCapabilities.Text | AIModelCapabilities.Streaming;
        if ((features & (1 << FeatureThinkingMode)) != 0)
        {
            capabilities |= AIModelCapabilities.Reasoning;
        }

        return new AIModelStatus(availability, capabilities);
    }

    public async Task<bool> DownloadModelAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        AIModelStatus status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status.Availability is not (AIModelAvailability.Downloadable or AIModelAvailability.Downloading))
        {
            return status.IsAvailable;
        }

        DownloadHandler handler = new(progress);
        NTAIBridge.Cancellation? download = NTAIBridge.Download(handler);
        using (cancellationToken.Register(() => download?.Cancel()))
        {
            await handler.Completion.ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (await GetStatusAsync(cancellationToken).ConfigureAwait(false)).IsAvailable;
    }

    private sealed class GeminiChatClient() : BridgeChatClient("gemini-nano", "gemini-nano")
    {
        protected override IDisposable Start(string requestJson, bool stream, BridgeResponse response)
        {
            ResponseHandler handler = new(response);
            NTAIBridge.Cancellation? cancellation = NTAIBridge.Respond(requestJson, stream, handler);
            return new Cancellation(cancellation, handler);
        }
    }

    /// <summary>Cancels the request and keeps its handler alive until then.</summary>
    private sealed class Cancellation(NTAIBridge.Cancellation? token, ResponseHandler handler) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                token?.Cancel();
                GC.KeepAlive(handler);
            }
        }
    }

    private sealed class StatusHandler : Java.Lang.Object, NTAIBridge.IStatusHandler
    {
        private readonly TaskCompletionSource<(int Status, int Features)> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<(int Status, int Features)> Result => _result.Task;

        public void OnStatus(int status, int features, string? error) => _result.TrySetResult((status, features));
    }

    private sealed class DownloadHandler(IProgress<double>? progress) : Java.Lang.Object, NTAIBridge.IDownloadHandler
    {
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Completion => _completion.Task;

        public void OnProgress(long downloaded, long total)
        {
            if (total > 0)
            {
                progress?.Report(Math.Clamp((double)downloaded / total, 0, 1));
            }
        }

        public void OnComplete(bool succeeded, string? error)
        {
            if (succeeded)
            {
                progress?.Report(1);
                _completion.TrySetResult();
            }
            else if (error is not null)
            {
                _completion.TrySetException(new InvalidOperationException(error));
            }
            else
            {
                _completion.TrySetResult();
            }
        }
    }

    private sealed class ResponseHandler(BridgeResponse response) : Java.Lang.Object, NTAIBridge.IResponseHandler
    {
        public void OnDelta(string? text) => response.OnDelta(text);

        public void OnComplete(string? text, string? error, bool cancelled) => response.OnComplete(text, error, cancelled);
    }
}
