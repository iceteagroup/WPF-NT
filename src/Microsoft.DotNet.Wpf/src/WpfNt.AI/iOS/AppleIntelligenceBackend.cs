// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using Microsoft.Extensions.AI;
using ObjCRuntime;

namespace WpfNt.Devices;

/// <summary>
///  Apple Intelligence (Foundation Models, iOS 26+). Foundation Models has a Swift-only API: the NTAI framework
///  (iOS/Native/NTAI, built by the <c>XcodeProject</c> item of this project's iOS target) exposes it as Objective-C
///  classes, called here through the Objective-C runtime. <see cref="DeviceAI"/> creates it only on iOS 26 or later,
///  when the framework is linked (<see cref="IsPresent"/>).
/// </summary>
/// <remarks>
///  The chat client (<see cref="BridgeChatClient"/>) supports text, streaming, system instructions, temperature and
///  maximum output tokens. iOS manages the model: <see cref="DownloadModelAsync"/> only reports whether it is available.
/// </remarks>
internal sealed class AppleIntelligenceBackend : IDeviceAIBackend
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

    private sealed class AppleChatClient() : BridgeChatClient("apple-intelligence", "apple-intelligence")
    {
        protected override IDisposable Start(string requestJson, bool stream, BridgeResponse response)
        {
            ResponseHandler handler = new(response);
            using NSString json = new(requestJson);
            IntPtr cancellation = IntPtr_objc_msgSend_IntPtr_byte_IntPtr(s_bridge, s_respond, json.Handle, stream ? (byte)1 : (byte)0, handler.Handle);
            NSObject? token = cancellation == IntPtr.Zero ? null : ObjCRuntime.Runtime.GetNSObject<NSObject>(cancellation);
            return new Cancellation(token, handler);
        }
    }

    /// <summary>Cancels the request (NTAICancellation) and keeps its handler alive until then.</summary>
    private sealed class Cancellation(NSObject? token, ResponseHandler handler) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                if (token is not null)
                {
                    void_objc_msgSend(token.Handle, s_cancel);
                }

                GC.KeepAlive(handler);
            }
        }
    }

    /// <summary>The NTAIResponseHandler protocol of the bridge, forwarded to a <see cref="BridgeResponse"/>.</summary>
    [Register("WpfNt_AIResponseHandler")]
    private sealed class ResponseHandler(BridgeResponse response) : NSObject
    {
        [Export("onDelta:")]
        public void OnDelta(NSString text) => response.OnDelta(text.ToString());

        [Export("onCompleteWithText:error:cancelled:")]
        public void OnComplete(NSString? text, NSString? error, bool cancelled)
            => response.OnComplete(text?.ToString(), error?.ToString(), cancelled);
    }
}
