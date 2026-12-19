// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>Base of the drawings the render walker draws.</summary>
    internal abstract class DrawingResource : ServerResource
    {
        protected DrawingResource(Channel channel)
            : base(channel)
        {
        }
    }

    internal sealed class GeometryDrawingResource : DrawingResource
    {
        internal GeometryDrawingResource(Channel channel)
            : base(channel)
        {
        }

        internal BrushResource Brush { get; private set; }

        internal PenResource Pen { get; private set; }

        internal GeometryResource Geometry { get; private set; }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_GEOMETRYDRAWING*)data;
            Brush = Resolve<BrushResource>(cmd->hBrush);
            Pen = Resolve<PenResource>(cmd->hPen);
            Geometry = Resolve<GeometryResource>(cmd->hGeometry);
        }
    }

    internal sealed class GlyphRunDrawingResource : DrawingResource
    {
        internal GlyphRunDrawingResource(Channel channel)
            : base(channel)
        {
        }

        internal GlyphRunResource GlyphRun { get; private set; }

        internal BrushResource Foreground { get; private set; }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_GLYPHRUNDRAWING*)data;
            GlyphRun = Resolve<GlyphRunResource>(cmd->hGlyphRun);
            Foreground = Resolve<BrushResource>(cmd->hForegroundBrush);
        }
    }

    internal sealed class DrawingGroupResource : DrawingResource
    {
        private DUCE.MILCMD_DRAWINGGROUP _data;
        private uint[] _children = Array.Empty<uint>();

        internal DrawingGroupResource(Channel channel)
            : base(channel)
        {
        }

        internal double Opacity => _data.hOpacityAnimations.IsNull ? _data.Opacity : Resolve<ValueResource>(_data.hOpacityAnimations)?.Double ?? _data.Opacity;

        internal TransformResource Transform => Resolve<TransformResource>(_data.hTransform);

        internal GeometryResource Clip => Resolve<GeometryResource>(_data.hClipGeometry);

        internal BitmapScalingMode BitmapScalingMode => _data.bitmapScalingMode;

        internal BrushResource OpacityMask => _data.hOpacityMask.IsNull ? null : Resolve<BrushResource>(_data.hOpacityMask);

        /// <summary>Gets the guideline set (<c>DrawingGroup.GuidelineSet</c>), or null.</summary>
        internal GuidelineSetResource GuidelineSet => _data.hGuidelineSet.IsNull ? null : Resolve<GuidelineSetResource>(_data.hGuidelineSet);

        internal System.Collections.Generic.IEnumerable<DrawingResource> Children
        {
            get
            {
                foreach (uint handle in _children)
                {
                    DrawingResource found;
                    using (Channel.Reading(null))
                    {
                        // The group's own handles, not those of the render data being read.
                        found = Channel.GetResource<DrawingResource>(handle);
                    }

                    if (found is { } child)
                    {
                        yield return child;
                    }
                }
            }
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_DRAWINGGROUP*)data;
            int count = (int)Math.Min(_data.ChildrenSize, (uint)Math.Max(0, size - sizeof(DUCE.MILCMD_DRAWINGGROUP))) / sizeof(uint);
            var handles = (uint*)(data + sizeof(DUCE.MILCMD_DRAWINGGROUP));
            _children = new uint[count];
            for (int i = 0; i < count; i++)
            {
                _children[i] = handles[i];
            }
        }
    }
}
