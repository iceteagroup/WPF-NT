// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace WpfNt.Devices;

/// <summary>
///  The on-device language model: Gemini Nano on Android (ML Kit GenAI, through AICore), Apple
///  Intelligence on iOS (Foundation Models). No cloud service is used. The model is exposed as a
///  <c>Microsoft.Extensions.AI</c> <see cref="IChatClient"/> (<see cref="ChatClient"/>), so that the code written for it
///  also works with any other chat client.
/// </summary>
/// <remarks>
///  <para>
///  This is the IceTeaGroup.WPF-NT.AI package: it adds <c>Device.AI</c> to <see cref="Device"/> (a C# 14 extension member) and
///  <see cref="Current"/> for the languages without extension members (Visual Basic).
///  </para>
///  <para>
///  Check <see cref="GetStatusAsync"/> before offering a feature that needs the model: the device may not be eligible,
///  the user may have turned the model off, or (Android) the model may still have to be downloaded with
///  <see cref="DownloadModelAsync"/>. Generating never downloads the model.
///  </para>
///  <para>
///  Android needs API 26 or later and a device with AICore; iOS needs iOS 26 or later and a device with Apple
///  Intelligence turned on. On other platforms and older systems <see cref="IsSupported"/> is
///  <see langword="false"/> and <see cref="ChatClient"/> throws <see cref="PlatformNotSupportedException"/>.
///  </para>
///  <para>
///  The tasks complete on the thread pool; awaited on a UI thread, the code after the <see langword="await"/> runs on
///  that thread as usual.
///  </para>
/// </remarks>
public sealed class DeviceAI
{
    private readonly IDeviceAIBackend? _backend;

    private DeviceAI(IDeviceAIBackend? backend)
    {
        _backend = backend;
    }

    /// <summary>The on-device language model of the current platform (the same object as <c>Device.AI</c>).</summary>
    public static DeviceAI Current { get; } = new(CreateBackend());

    /// <summary>Whether the platform has an on-device language model (the device may still not be eligible: see <see cref="GetStatusAsync"/>).</summary>
    public bool IsSupported => _backend is not null;

    /// <summary>The name of the model ("Gemini Nano", "Apple Intelligence"), or <see langword="null"/> when not supported.</summary>
    public string? ModelName => _backend?.ModelName;

    /// <summary>The chat client of the on-device model. Its methods can be called from any thread.</summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no on-device model (<see cref="IsSupported"/>).</exception>
    public IChatClient ChatClient => Required.ChatClient;

    private IDeviceAIBackend Required => _backend ?? throw new PlatformNotSupportedException(
        "Device.AI is not supported on this platform: it needs Android 8 (API 26) or iOS 26 or later. Check Device.AI.IsSupported.");

    /// <summary>
    ///  Whether the model can be used now, and what it can do; without platform support,
    ///  <see cref="AIModelAvailability.NotSupported"/>. It never downloads the model.
    /// </summary>
    public Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => _backend is { } backend ? backend.GetStatusAsync(cancellationToken) : Task.FromResult(AIModelStatus.NotSupported);

    /// <summary>
    ///  Downloads the model when its status is <see cref="AIModelAvailability.Downloadable"/> (Android), reporting the
    ///  progress from 0 to 1, and completes with whether the model is now available. Start it only after an explicit
    ///  decision of the application or of the user: the model is large (it is shared by the applications of the device).
    ///  On iOS the system manages the model, and this only reports whether it is available.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no on-device model (<see cref="IsSupported"/>).</exception>
    public Task<bool> DownloadModelAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        => Required.DownloadModelAsync(progress, cancellationToken);

    /// <summary>
    ///  Sends <paramref name="prompt"/> (with optional system <paramref name="instructions"/>) to the model and completes
    ///  with the text of its answer, or with <see langword="null"/> when <paramref name="cancellationToken"/> cancels it.
    ///  For a conversation, streaming, tools or structured responses, use <see cref="ChatClient"/>.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no on-device model (<see cref="IsSupported"/>).</exception>
    public async Task<string?> AskAsync(string prompt, string? instructions = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(prompt);
        IChatClient client = ChatClient;
        List<ChatMessage> messages = [];
        if (!string.IsNullOrEmpty(instructions))
        {
            messages.Add(new ChatMessage(ChatRole.System, instructions));
        }

        messages.Add(new ChatMessage(ChatRole.User, prompt));
        try
        {
            ChatResponse response = await client.GetResponseAsync(messages, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Text;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static IDeviceAIBackend? CreateBackend()
    {
#if ANDROID
        return OperatingSystem.IsAndroidVersionAtLeast(26) ? new GeminiNanoBackend() : null;
#elif IOS
        return OperatingSystem.IsIOSVersionAtLeast(26) && AppleIntelligenceBackend.IsPresent ? new AppleIntelligenceBackend() : null;
#else
        return null;
#endif
    }
}

/// <summary>Adds <c>Device.AI</c> to <see cref="Device"/> (the IceTeaGroup.WPF-NT.AI package).</summary>
public static class DeviceAIExtensions
{
    extension(WpfNt.Devices.Device)
    {
        /// <summary>The on-device language model (Gemini Nano on Android, Apple Intelligence on iOS) as an <c>IChatClient</c>.</summary>
        public static DeviceAI AI => DeviceAI.Current;
    }
}

/// <summary>Whether the on-device language model can be used (<see cref="DeviceAI.GetStatusAsync"/>).</summary>
public enum AIModelAvailability
{
    /// <summary>The status could not be read.</summary>
    Unknown,

    /// <summary>The model is ready.</summary>
    Available,

    /// <summary>The model is not on the device yet; <see cref="DeviceAI.DownloadModelAsync"/> downloads it (Android).</summary>
    Downloadable,

    /// <summary>The model is being downloaded or prepared by the system.</summary>
    Downloading,

    /// <summary>The device can run the model, but the user turned it off (iOS: Apple Intelligence is not enabled).</summary>
    NotEnabled,

    /// <summary>The device cannot run the model (hardware, region, or a missing system component such as AICore).</summary>
    DeviceNotEligible,

    /// <summary>The platform or the system version has no on-device model.</summary>
    NotSupported,
}

/// <summary>What the on-device language model can do.</summary>
[Flags]
public enum AIModelCapabilities
{
    /// <summary>Nothing known.</summary>
    None = 0,

    /// <summary>Text generation.</summary>
    Text = 1,

    /// <summary>Streamed responses (<c>IChatClient.GetStreamingResponseAsync</c>).</summary>
    Streaming = 2,

    /// <summary>Images in the prompt.</summary>
    ImageInput = 4,

    /// <summary>Tool (function) calling.</summary>
    ToolCalling = 8,

    /// <summary>Responses that follow a JSON schema.</summary>
    StructuredOutput = 16,

    /// <summary>A reasoning (thinking) mode.</summary>
    Reasoning = 32,
}

/// <summary>The status of the on-device language model (<see cref="DeviceAI.GetStatusAsync"/>).</summary>
/// <param name="Availability">Whether the model can be used now.</param>
/// <param name="Capabilities">What the model (and the client of the platform) can do.</param>
public sealed record AIModelStatus(AIModelAvailability Availability, AIModelCapabilities Capabilities)
{
    internal static AIModelStatus NotSupported { get; } = new(AIModelAvailability.NotSupported, AIModelCapabilities.None);

    /// <summary>Whether <see cref="Availability"/> is <see cref="AIModelAvailability.Available"/>.</summary>
    public bool IsAvailable => Availability == AIModelAvailability.Available;
}

/// <summary>The model of a platform.</summary>
internal interface IDeviceAIBackend
{
    string ModelName { get; }

    IChatClient ChatClient { get; }

    Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task<bool> DownloadModelAsync(IProgress<double>? progress, CancellationToken cancellationToken);
}
