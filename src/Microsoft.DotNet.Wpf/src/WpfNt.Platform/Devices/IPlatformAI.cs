// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using WpfNt.Devices;

namespace WpfNt.Platform;

/// <summary>The on-device language model. See <c>Device.AI</c>.</summary>
public interface IPlatformAI
{
    /// <summary>The name of the model, for example "Gemini Nano".</summary>
    string ModelName { get; }

    /// <summary>The chat client of the model; its methods can be called from any thread.</summary>
    IChatClient ChatClient { get; }

    /// <summary>Reads whether the model can be used, without downloading it.</summary>
    Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken);

    /// <summary>
    ///  Downloads the model if needed, reporting the progress (0 to 1). Completes with whether the model is available
    ///  (cancelled when <paramref name="cancellationToken"/> is).
    /// </summary>
    Task<bool> DownloadModelAsync(IProgress<double>? progress, CancellationToken cancellationToken);
}
