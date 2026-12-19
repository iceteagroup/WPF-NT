// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE0060 // unused parameters of the native signatures

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition;
using MS.Internal.WpfNt.Media;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's media entry points (MILMedia*, the event proxy, the media player's channel command): a managed media
    // player over the platform layer's media backend (docs/MEDIA.md) instead of Windows Media Player.
    internal static unsafe partial class MilCore
    {
        internal static int MILCreateEventProxy(ref EventProxyDescriptor pEPD, out SafeMILHandle ppEventProxy)
        {
            ppEventProxy = ToSafeHandle(new SafeMILHandle(), new MediaEventProxy(pEPD));
            return HResult.Ok;
        }

        internal static int MILFactoryCreateMediaPlayer(IntPtr THIS_PTR, SafeMILHandle pEventProxy, bool canOpenAllMedia, out SafeMediaHandle ppMedia)
        {
            MediaEventProxy proxy = pEventProxy is null || pEventProxy.IsInvalid ? null : NativeObject.FromPointer<MediaEventProxy>(pEventProxy.DangerousGetHandle());
            ppMedia = ToSafeHandle(new SafeMediaHandle(), new MilMediaPlayer(proxy));
            return HResult.Ok;
        }

        internal static int MilResource_SendCommandMedia(DUCE.ResourceHandle handle, SafeMediaHandle pMedia, IntPtr pChannel, bool notifyUceDirect)
        {
            // PresentationCore added a reference to the player for the command; the media player resource takes it over.
            MilMediaPlayer player = Player(pMedia);
            var command = new MediaPlayerCommand
            {
                Type = MILCMD.MilCmdMediaPlayer,
                Handle = (uint)handle,
                Player = player.Pointer,
                NotifyUceDirect = notifyUceDirect ? 1 : 0,
            };
            return ChannelFrom(pChannel).SendCommand((byte*)&command, (uint)sizeof(MediaPlayerCommand), separateBatch: false);
        }

        internal static int MILMediaOpen(SafeMediaHandle THIS_PTR, string src) => Player(THIS_PTR).Open(src);

        internal static int MILMediaStop(SafeMediaHandle THIS_PTR) => Player(THIS_PTR).Stop();

        internal static int MILMediaClose(SafeMediaHandle THIS_PTR) => Player(THIS_PTR).Close();

        internal static int MILMediaGetPosition(SafeMediaHandle THIS_PTR, ref long pllTime)
        {
            pllTime = Player(THIS_PTR).Position.Ticks;
            return HResult.Ok;
        }

        internal static int MILMediaSetPosition(SafeMediaHandle THIS_PTR, long llTime) => Player(THIS_PTR).SetPosition(TimeSpan.FromTicks(llTime));

        internal static int MILMediaSetVolume(SafeMediaHandle THIS_PTR, double dblVolume) => Player(THIS_PTR).SetVolume(dblVolume);

        internal static int MILMediaSetBalance(SafeMediaHandle THIS_PTR, double dblBalance) => Player(THIS_PTR).SetBalance(dblBalance);

        internal static int MILMediaSetIsScrubbingEnabled(SafeMediaHandle THIS_PTR, bool isScrubbingEnabled) => Player(THIS_PTR).SetScrubbingEnabled(isScrubbingEnabled);

        internal static int MILMediaIsBuffering(SafeMediaHandle THIS_PTR, ref bool pIsBuffering)
        {
            pIsBuffering = Player(THIS_PTR).IsBuffering;
            return HResult.Ok;
        }

        internal static int MILMediaCanPause(SafeMediaHandle THIS_PTR, ref bool pCanPause)
        {
            pCanPause = Player(THIS_PTR).CanPause;
            return HResult.Ok;
        }

        internal static int MILMediaGetDownloadProgress(SafeMediaHandle THIS_PTR, ref double pProgress)
        {
            pProgress = Player(THIS_PTR).DownloadProgress;
            return HResult.Ok;
        }

        internal static int MILMediaGetBufferingProgress(SafeMediaHandle THIS_PTR, ref double pProgress)
        {
            pProgress = Player(THIS_PTR).BufferingProgress;
            return HResult.Ok;
        }

        internal static int MILMediaSetRate(SafeMediaHandle THIS_PTR, double dblRate) => Player(THIS_PTR).SetRate(dblRate);

        internal static int MILMediaHasVideo(SafeMediaHandle THIS_PTR, ref bool pfHasVideo)
        {
            pfHasVideo = Player(THIS_PTR).HasVideo;
            return HResult.Ok;
        }

        internal static int MILMediaHasAudio(SafeMediaHandle THIS_PTR, ref bool pfHasAudio)
        {
            pfHasAudio = Player(THIS_PTR).HasAudio;
            return HResult.Ok;
        }

        internal static int MILMediaGetNaturalHeight(SafeMediaHandle THIS_PTR, ref uint puiHeight)
        {
            puiHeight = (uint)Player(THIS_PTR).NaturalHeight;
            return HResult.Ok;
        }

        internal static int MILMediaGetNaturalWidth(SafeMediaHandle THIS_PTR, ref uint puiWidth)
        {
            puiWidth = (uint)Player(THIS_PTR).NaturalWidth;
            return HResult.Ok;
        }

        internal static int MILMediaGetMediaLength(SafeMediaHandle THIS_PTR, ref long pllLength)
        {
            pllLength = Player(THIS_PTR).Length.Ticks;
            return HResult.Ok;
        }

        internal static int MILMediaNeedUIFrameUpdate(SafeMediaHandle THIS_PTR)
        {
            Player(THIS_PTR).NeedUIFrameUpdate();
            return HResult.Ok;
        }

        internal static int MILMediaShutdown(IntPtr THIS_PTR)
        {
            if (THIS_PTR != IntPtr.Zero)
            {
                NativeObject.FromPointer<MilMediaPlayer>(THIS_PTR).Shutdown();
            }

            return HResult.Ok;
        }

        internal static int MILMediaProcessExitHandler(SafeMediaHandle THIS_PTR)
        {
            if (THIS_PTR is not null && !THIS_PTR.IsInvalid)
            {
                Player(THIS_PTR).Shutdown();
            }

            return HResult.Ok;
        }

        private static MilMediaPlayer Player(SafeMediaHandle handle) => NativeObject.FromPointer<MilMediaPlayer>(handle.DangerousGetHandle());
    }

    /// <summary>milcore's <c>MILCMD_MEDIAPLAYER</c>: the media player behind a <c>TYPE_MEDIAPLAYER</c> resource (a referenced pointer).</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Pack = 1)]
    internal struct MediaPlayerCommand
    {
        [System.Runtime.InteropServices.FieldOffset(0)]
        public MILCMD Type;

        [System.Runtime.InteropServices.FieldOffset(4)]
        public uint Handle;

        [System.Runtime.InteropServices.FieldOffset(8)]
        public IntPtr Player;

        [System.Runtime.InteropServices.FieldOffset(16)]
        public int NotifyUceDirect;
    }
}
