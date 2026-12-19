// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Threading;
using MS.Internal.Interop;
using MS.Internal.WpfNt.Composition;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's composition API: engine, connections, channels, resources and the back channel.
    internal static unsafe partial class MilCore
    {
        private static long s_perfElementId;

        // -------------------------------------------------------------------------------------------------------------
        // Engine
        // -------------------------------------------------------------------------------------------------------------

        internal static int MilVersionCheck(uint uiCallerMilSdkVersion) => HResult.Ok;

        internal static int MilCompositionEngine_InitializePartitionManager(int nPriority)
        {
            CompositionEngine.Initialize();
            return HResult.Ok;
        }

        internal static int MilCompositionEngine_DeinitializePartitionManager()
        {
            CompositionEngine.Shutdown();
            return HResult.Ok;
        }

        internal static void MilCompositionEngine_EnterCompositionEngineLock() => Monitor.Enter(CompositionEngine.EngineLock);

        internal static void MilCompositionEngine_ExitCompositionEngineLock() => Monitor.Exit(CompositionEngine.EngineLock);

        internal static void MilCompositionEngine_EnterMediaSystemLock() => Monitor.Enter(CompositionEngine.MediaSystemLock);

        internal static void MilCompositionEngine_ExitMediaSystemLock() => Monitor.Exit(CompositionEngine.MediaSystemLock);

        internal static long GetNextPerfElementId() => Interlocked.Increment(ref s_perfElementId);

        // The managed engine always renders in software for now; these settings have no effect.
        internal static void RenderOptions_ForceSoftwareRenderingModeForProcess(bool fForce)
        {
        }

        internal static bool RenderOptions_IsSoftwareRenderingForcedForProcess() => true;

        internal static void RenderOptions_EnableHardwareAccelerationInRdp(bool value)
        {
        }

        internal static void WpfGfx_SetDisableBoundsCheckProtection(bool value)
        {
        }

        internal static bool WgxConnection_ShouldForceSoftwareForGraphicsStreamClient() => false;

        // Desktop Window Manager attachment (Windows only, not needed by the managed engine).
        internal static int MilContent_AttachToHwnd(IntPtr hwnd) => HResult.Ok;

        internal static int MilContent_DetachFromHwnd(IntPtr hwnd) => HResult.Ok;

        // -------------------------------------------------------------------------------------------------------------
        // Connections and channels
        // -------------------------------------------------------------------------------------------------------------

        internal static int WgxConnection_Create(bool requestSynchronousTransport, out IntPtr ppConnection)
        {
            ppConnection = new Connection(requestSynchronousTransport).Pointer;
            return HResult.Ok;
        }

        internal static int WgxConnection_Disconnect(IntPtr pTranspManager)
        {
            NativeObject.FromPointer(pTranspManager).Release();
            return HResult.Ok;
        }

        internal static int WgxConnection_SameThreadPresent(IntPtr pConnection)
        {
            NativeObject.FromPointer<Connection>(pConnection).Partition.Present();
            return HResult.Ok;
        }

        internal static int MilConnection_CreateChannel(IntPtr pTransport, IntPtr hChannel, out IntPtr channelHandle)
        {
            // A reference channel shares the partition; channels of one connection always do.
            channelHandle = new Channel(NativeObject.FromPointer<Connection>(pTransport)).Pointer;
            return HResult.Ok;
        }

        internal static int MilConnection_DestroyChannel(IntPtr channelHandle)
        {
            NativeObject.FromPointer(channelHandle).Release();
            return HResult.Ok;
        }

        internal static int MilChannel_CloseBatch(IntPtr channelHandle) => ChannelFrom(channelHandle).CloseBatch();

        internal static int MilChannel_CommitChannel(IntPtr channelHandle) => ChannelFrom(channelHandle).Commit();

        internal static int MilChannel_GetMarshalType(IntPtr channelHandle, out ChannelMarshalType marshalType)
        {
            marshalType = ChannelFrom(channelHandle).Connection.IsSynchronous
                ? ChannelMarshalType.ChannelMarshalTypeSameThread
                : ChannelMarshalType.ChannelMarshalTypeCrossThread;
            return HResult.Ok;
        }

        internal static int MilComposition_SyncFlush(IntPtr pChannel)
        {
            Channel channel = ChannelFrom(pChannel);
            channel.Partition.Flush();
            return HResult.Ok;
        }

        internal static int MilResource_SendCommand(byte* pbData, uint cbSize, bool sendInSeparateBatch, IntPtr pChannel) =>
            ChannelFrom(pChannel).SendCommand(pbData, cbSize, sendInSeparateBatch);

        internal static int MilChannel_BeginCommand(IntPtr pChannel, byte* pbData, uint cbSize, uint cbExtra) =>
            ChannelFrom(pChannel).BeginCommand(pbData, cbSize, cbExtra);

        internal static int MilChannel_AppendCommandData(IntPtr pChannel, byte* pbData, uint cbSize) =>
            ChannelFrom(pChannel).AppendCommandData(pbData, cbSize);

        internal static int MilChannel_EndCommand(IntPtr pChannel) => ChannelFrom(pChannel).EndCommand();

        // -------------------------------------------------------------------------------------------------------------
        // Resources
        // -------------------------------------------------------------------------------------------------------------

        internal static int MilResource_CreateOrAddRefOnChannel(IntPtr pChannel, DUCE.ResourceType resourceType, ref DUCE.ResourceHandle hResource) =>
            ChannelFrom(pChannel).CreateOrAddRef(resourceType, ref hResource);

        internal static int MilResource_ReleaseOnChannel(IntPtr pChannel, DUCE.ResourceHandle hResource, out int deleted)
        {
            int hr = ChannelFrom(pChannel).Release(hResource, out bool wasDeleted);
            deleted = wasDeleted ? 1 : 0;
            return hr;
        }

        internal static int MilResource_DuplicateHandle(IntPtr pSourceChannel, DUCE.ResourceHandle original, IntPtr pTargetChannel, ref DUCE.ResourceHandle duplicate) =>
            ChannelFrom(pTargetChannel).Duplicate(ChannelFrom(pSourceChannel), original, ref duplicate);

        internal static int MilResource_GetRefCountOnChannel(IntPtr pChannel, DUCE.ResourceHandle hResource, out uint refCount) =>
            ChannelFrom(pChannel).GetRefCount(hResource, out refCount);

        // -------------------------------------------------------------------------------------------------------------
        // Back channel
        // -------------------------------------------------------------------------------------------------------------

        internal static int MilChannel_SetNotificationWindow(IntPtr pChannel, IntPtr hwnd, WindowMessage message)
        {
            Channel channel = ChannelFrom(pChannel);
            channel.SetNotificationWindow(hwnd, message);

            if (hwnd == IntPtr.Zero)
            {
                // No notification window (platforms without Win32): ask the calling media context to read the channel's
                // messages on its dispatcher, as the window would have.
                // (The media context is still being constructed here: resolve it when the notification runs.)
                Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
                int pending = 0;
                channel.NotificationCallback = () =>
                {
                    if (Interlocked.Exchange(ref pending, 1) == 0)
                    {
                        dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
                        {
                            Volatile.Write(ref pending, 0);
                            MediaContext.From(dispatcher).NotifyChannelMessage();
                        });
                    }
                };
            }

            return HResult.Ok;
        }

        internal static int MilComposition_PeekNextMessage(IntPtr pChannel, out DUCE.MilMessage.Message message, IntPtr messageSize, out int messageRetrieved)
        {
            messageRetrieved = ChannelFrom(pChannel).TryGetMessage(out message) ? 1 : 0;
            return HResult.Ok;
        }

        internal static int MilComposition_WaitForNextMessage(IntPtr pChannel, int nCount, IntPtr[] handles, int bWaitAll, uint waitTimeout, out int waitReturn)
        {
            // Wait until a message is available or the timeout elapses (handles other than the channel are not used by
            // the managed engine's callers).
            Channel channel = ChannelFrom(pChannel);
            long deadline = waitTimeout == uint.MaxValue ? long.MaxValue : Environment.TickCount64 + waitTimeout;
            if (!channel.Partition.IsThreaded)
            {
                // No composition thread (a web page, docs/WASM.md): the partition does its pending work here, which
                // posts the message waited for; nothing else could post one while this thread waits.
                channel.Partition.Flush();
                deadline = 0;
            }

            var spinner = new SpinWait();
            while (!channel.HasMessages && Environment.TickCount64 < deadline)
            {
                spinner.SpinOnce(sleep1Threshold: 10);
            }

            const int WAIT_OBJECT_0 = 0;
            const int WAIT_TIMEOUT = 0x102;
            waitReturn = channel.HasMessages ? WAIT_OBJECT_0 + nCount : WAIT_TIMEOUT;
            return HResult.Ok;
        }

        internal static Channel ChannelFrom(IntPtr pointer) => NativeObject.FromPointer<Channel>(pointer);
    }
}
