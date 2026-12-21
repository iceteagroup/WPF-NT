// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Devices;

// The types of WpfNt.Devices.Device.AI (PresentationFramework) that the platform backends also use (IPlatformAI).

/// <summary>Whether the on-device language model can be used (<c>Device.AI.GetStatusAsync</c>).</summary>
public enum AIModelAvailability
{
    /// <summary>The status could not be read.</summary>
    Unknown,

    /// <summary>The model is ready.</summary>
    Available,

    /// <summary>The model is not on the device yet; <c>Device.AI.DownloadModelAsync</c> downloads it (Android).</summary>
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

/// <summary>The status of the on-device language model (<c>Device.AI.GetStatusAsync</c>).</summary>
/// <param name="Availability">Whether the model can be used now.</param>
/// <param name="Capabilities">What the model (and the client of the platform) can do.</param>
public sealed record AIModelStatus(AIModelAvailability Availability, AIModelCapabilities Capabilities)
{
    internal static AIModelStatus NotSupported { get; } = new(AIModelAvailability.NotSupported, AIModelCapabilities.None);

    internal static AIModelStatus Unknown { get; } = new(AIModelAvailability.Unknown, AIModelCapabilities.None);

    /// <summary>Whether <see cref="Availability"/> is <see cref="AIModelAvailability.Available"/>.</summary>
    public bool IsAvailable => Availability == AIModelAvailability.Available;
}
