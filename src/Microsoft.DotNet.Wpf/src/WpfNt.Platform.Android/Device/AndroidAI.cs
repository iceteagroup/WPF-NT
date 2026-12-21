// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Maui.Essentials.AI;

// Essentials.AI is a preview package: its API is marked experimental.
#pragma warning disable MAUIAI0001

namespace WpfNt.Platform.Android;

/// <summary>
///  Gemini Nano through ML Kit's GenAI Prompt API, with the client of Microsoft.Maui.Essentials.AI
///  (<see cref="GeminiNanoChatClient"/>), which does not depend on .NET MAUI. Needs API 26 or later (the device
///  module is not created on older systems) and a device with AICore.
/// </summary>
[SupportedOSPlatform("android26.0")]
internal sealed class AndroidAI : IPlatformAI
{
    private GeminiNanoChatClient? _chatClient;

    public string ModelName => "Gemini Nano";

    public IChatClient ChatClient => LazyInitializer.EnsureInitialized(ref _chatClient, static () => new GeminiNanoChatClient());

    public async Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken)
        => Convert(await GeminiNanoChatClient.GetModelStatusAsync(cancellationToken).ConfigureAwait(false));

    public async Task<bool> DownloadModelAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        AIModelStatus status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status.Availability is not (AIModelAvailability.Downloadable or AIModelAvailability.Downloading))
        {
            return status.IsAvailable;
        }

        long total = 0;
        await foreach (GeminiNanoDownloadUpdate update in GeminiNanoChatClient.DownloadModelAsync(cancellationToken).ConfigureAwait(false))
        {
            switch (update.State)
            {
                case GeminiNanoDownloadState.Started:
                    total = update.BytesToDownload ?? 0;
                    progress?.Report(0);
                    break;
                case GeminiNanoDownloadState.Progress when total > 0 && update.BytesDownloaded is long downloaded:
                    progress?.Report(Math.Clamp((double)downloaded / total, 0, 1));
                    break;
                case GeminiNanoDownloadState.Completed:
                    progress?.Report(1);
                    break;
            }
        }

        return (await GetStatusAsync(cancellationToken).ConfigureAwait(false)).IsAvailable;
    }

    internal static AIModelStatus Convert(ChatModelStatus status)
    {
        AIModelAvailability availability = status.Availability switch
        {
            ChatModelAvailability.Available => AIModelAvailability.Available,
            ChatModelAvailability.NotReady => AIModelAvailability.Downloadable,
            ChatModelAvailability.Downloading => AIModelAvailability.Downloading,
            ChatModelAvailability.Disabled => AIModelAvailability.NotEnabled,
            ChatModelAvailability.Unavailable or ChatModelAvailability.RequirementsNotMet => AIModelAvailability.DeviceNotEligible,
            ChatModelAvailability.NotSupported => AIModelAvailability.NotSupported,
            _ => AIModelAvailability.Unknown,
        };

        AIModelCapabilities capabilities = AIModelCapabilities.None;
        foreach (ChatModelCapability capability in status.Capabilities ?? (IReadOnlyCollection<ChatModelCapability>)[])
        {
            capabilities |= capability switch
            {
                ChatModelCapability.Text => AIModelCapabilities.Text,
                ChatModelCapability.Streaming => AIModelCapabilities.Streaming,
                ChatModelCapability.ImageInput => AIModelCapabilities.ImageInput,
                ChatModelCapability.ToolCalling => AIModelCapabilities.ToolCalling,
                ChatModelCapability.StructuredOutput => AIModelCapabilities.StructuredOutput,
                ChatModelCapability.Reasoning => AIModelCapabilities.Reasoning,
                _ => AIModelCapabilities.None,
            };
        }

        return new AIModelStatus(availability, capabilities);
    }
}
