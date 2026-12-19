// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// A <c>BitmapCache</c> (milcore's <c>CMilBitmapCacheDuce</c>): how a visual whose <c>CacheMode</c> it is caches its
    /// content (<see cref="BitmapCacheStore"/>). <c>EnableClearType</c> changes nothing here: text is grayscale in this
    /// renderer.
    /// </summary>
    internal sealed class BitmapCacheResource : ServerResource
    {
        private DUCE.MILCMD_BITMAPCACHE _data;

        internal BitmapCacheResource(Channel channel)
            : base(channel)
        {
            _data.RenderAtScale = 1;
        }

        /// <summary>Gets the scale the cache is rendered at, relative to the visual's device scale (animated values included; at least 1/64, at most 16).</summary>
        internal double RenderAtScale
        {
            get
            {
                double scale = _data.RenderAtScale;
                if (!_data.hRenderAtScaleAnimations.IsNull && Resolve<ValueResource>(_data.hRenderAtScaleAnimations) is { } animated)
                {
                    scale = animated.Double;
                }

                return double.IsFinite(scale) ? System.Math.Clamp(scale, 1.0 / 64, 16) : 1;
            }
        }

        /// <summary>Gets whether the cache is composited on whole device pixels when it is not scaled or rotated.</summary>
        internal bool SnapsToDevicePixels => _data.SnapsToDevicePixels != 0;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdBitmapCache && size >= sizeof(DUCE.MILCMD_BITMAPCACHE))
            {
                _data = *(DUCE.MILCMD_BITMAPCACHE*)data;
                if (!_data.hRenderAtScaleAnimations.IsNull)
                {
                    // Recorded as a dependent: an animated scale changes the visuals cached with it.
                    Resolve<ValueResource>(_data.hRenderAtScaleAnimations);
                }
            }
        }
    }
}
