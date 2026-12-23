[![WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install.](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/banner/banner-dark.svg)](https://wpf-nt.org)

[Live demo](https://wpf-nt.org) · [Gallery](https://wpf-nt.org/gallery) · [Docs](https://wpf-nt.org/docs/) · [Designer](https://wpf-nt.org/gallery#designer)

# WPF-NT AI

`IceTeaGroup.WPF-NT.AI` adds **`Device.AI`** to [WPF-NT](https://wpf-nt.org): the language model that
runs on the phone or tablet itself, as a [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai)
`IChatClient`.

| Platform | Model | Requirements |
|---|---|---|
| Android | Gemini Nano (ML Kit GenAI Prompt API, run by AICore) | Android 8 (API 26) or later, a device with AICore |
| iOS, iPadOS | Apple Intelligence (Foundation Models) | iOS 26 or later, Apple Intelligence turned on |
| Windows, macOS, Linux, browser | none | `Device.AI.IsSupported` is `false` |

No cloud service and no API key: prompts and answers stay on the device, and it works offline.

The package is separate from WPF-NT so that applications that don't use it don't carry its dependencies.
On Android these are the ML Kit and Google Play services libraries, several MB before trimming. The model itself
is never in your app: the system downloads it and shares it between apps.

## Install

```shell
dotnet add package IceTeaGroup.WPF-NT.AI --prerelease
```

Use the same version as your `IceTeaGroup.WPF-NT` SDK. On Android the application needs
`<SupportedOSPlatformVersion>26</SupportedOSPlatformVersion>` or later (ML Kit GenAI's minimum); the package adds
the AICore permission and package query to the application's manifest by itself. The package adds `AI` to
`WpfNt.Devices.Device` with a C# 14 extension member, so it appears next to `Device.Media`,
`Device.Share` and the other modules. Visual Basic has no extension members and uses `DeviceAI.Current`, which is the same object.

## Quick start

```csharp
using WpfNt.Devices;

private async void SummarizeButton_Click(object sender, RoutedEventArgs e)
{
    AIModelStatus status = await Device.AI.GetStatusAsync();
    if (!status.IsAvailable)
    {
        MessageBox.Show($"The on-device model is not available: {status.Availability}.");
        return;
    }

    summaryText.Text = await Device.AI.AskAsync(noteTextBox.Text, "Summarize the note in one sentence.");
}
```

```vb
Imports WpfNt.Devices

Dim ai = DeviceAI.Current
If (Await ai.GetStatusAsync()).IsAvailable Then
    summaryText.Text = Await ai.AskAsync(noteTextBox.Text, "Summarize the note in one sentence.")
End If
```

## Checking availability

`GetStatusAsync` never downloads anything. Check it before you show a feature that needs the model.

| `AIModelAvailability` | Meaning | What to do |
|---|---|---|
| `Available` | Ready | Use it |
| `Downloadable` | Android: the device can run it but doesn't have it yet | Offer `DownloadModelAsync` |
| `Downloading` | The system is downloading or preparing it | Try again later |
| `NotEnabled` | iOS: Apple Intelligence is turned off | Ask the user to turn it on in Settings |
| `DeviceNotEligible` | The hardware, region or system can't run it | Hide the feature |
| `NotSupported` | The platform has no on-device model (desktop, older systems) | Hide the feature |
| `Unknown` | The status could not be read | Try again later |

`AIModelStatus.Capabilities` tells you what the model can do (`Text`, `Streaming`, `ImageInput`, `ToolCalling`,
`StructuredOutput`, `Reasoning`).

## Downloading the model (Android)

Gemini Nano can be large. Only download it after the user chooses to:

```csharp
if ((await Device.AI.GetStatusAsync()).Availability == AIModelAvailability.Downloadable)
{
    bool ready = await Device.AI.DownloadModelAsync(
        new Progress<double>(p => downloadProgressBar.Value = p * 100));
}
```

On iOS the system manages the model; `DownloadModelAsync` only reports whether it is available.

## Conversations and streaming

`Device.AI.ChatClient` is a standard `IChatClient`, so everything written for Microsoft.Extensions.AI works with it,
and the same code can switch to a cloud model by changing the client:

```csharp
IChatClient chat = Device.AI.ChatClient;

List<ChatMessage> history =
[
    new(ChatRole.System, "You are a helpful assistant inside an inventory app."),
    new(ChatRole.User, "Suggest a name for a new product category for garden tools."),
];

await foreach (ChatResponseUpdate update in chat.GetStreamingResponseAsync(history))
{
    answerTextBox.AppendText(update.Text);
}
```

## What each platform supports

Both platforms support the same subset of `IChatClient`:

| | Android (Gemini Nano) | iOS (Apple Intelligence) |
|---|---|---|
| Text, system instructions, conversation history | ✓ | ✓ |
| Streaming | ✓ | ✓ |
| `ChatOptions.Temperature`, `ChatOptions.MaxOutputTokens` | ✓ | ✓ |
| Images, tool calling, JSON schema responses | throws `NotSupportedException` | throws `NotSupportedException` |

## API

```csharp
public sealed class DeviceAI
{
    public static DeviceAI Current { get; }      // the same object as Device.AI (for Visual Basic)
    public bool IsSupported { get; }
    public string? ModelName { get; }            // "Gemini Nano", "Apple Intelligence"
    public IChatClient ChatClient { get; }       // throws PlatformNotSupportedException when not supported
    public Task<AIModelStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    public Task<bool> DownloadModelAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    public Task<string?> AskAsync(string prompt, string? instructions = null, CancellationToken cancellationToken = default);
}

public static class DeviceAIExtensions
{
    extension(Device) { public static DeviceAI AI { get; } }
}

public sealed record AIModelStatus(AIModelAvailability Availability, AIModelCapabilities Capabilities)
{
    public bool IsAvailable { get; }
}
```

`AskAsync` completes with `null` when its token cancels it. The tasks complete on the thread pool; when you await them
on the UI thread, the code after `await` runs on the UI thread as usual.

## Notes

- The package talks to the platform models through two small bridges of its own, with no other .NET AI library in
  between: a Java class over ML Kit's GenAI Prompt API 1.0.0 on Android, and a Swift framework (`NTAI`) over Foundation
  Models on iOS, whose API is Swift-only.
- On Android the package brings ML Kit GenAI and the libraries it needs (Google Play services, Guava, Kotlin) from
  the Xamarin binding packages. Trimming and R8 remove what the application doesn't use.
- The on-device models are small. They're good for summaries, rewriting, classification, extraction and short
  answers, not for broad knowledge or long reasoning.

MIT license. Copyright (c) Ice Tea Group LLC.
