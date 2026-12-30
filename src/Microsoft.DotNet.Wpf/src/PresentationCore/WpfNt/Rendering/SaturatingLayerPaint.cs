// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing.Engine.Paint;
using System.Runtime.InteropServices;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// Paints a layer whose texels may carry more color than alpha (additive light: 3D specular and emissive passes,
    /// pixel shader output) so that it composites as Direct3D's premultiplied source-over does, saturating:
    /// destination = min(1, layer + destination * (1 - layer alpha)). Such texels are resolved against the destination
    /// here (the compositor's own blending assumes valid premultiplied colors); valid texels pass through.
    /// </summary>
    internal sealed class SaturatingLayerPaint : ICopyPaintSource
    {
        private readonly Layer _layer;
        private readonly uint _alpha;
        private readonly RenderSurface _target;

        internal SaturatingLayerPaint(Layer layer, double opacity, RenderSurface target)
        {
            _layer = layer;
            _alpha = (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 256);
            _target = target;
        }

        public bool IsOpaque => false;

        // The GPU's own blending is Direct3D's: it takes the texels as they are.
        public bool TryGetSource(out System.Drawing.Engine.Pixels.PixelBuffer source, out int dx, out int dy)
        {
            (source, dx, dy) = (_layer.Surface.Buffer, _layer.X, _layer.Y);
            return _alpha >= 256;
        }

        public bool TryGetScaled(out System.Drawing.Engine.Pixels.PixelBuffer source, out int dx, out int dy, out System.Numerics.Vector4 factors, out bool ofAlpha)
        {
            (source, dx, dy, factors, ofAlpha) = (_layer.Surface.Buffer, _layer.X, _layer.Y, new System.Numerics.Vector4(_alpha / 256f), false);
            return true;
        }

        public void GetSpan(int x, int y, Span<uint> destination)
        {
            int ly = y - _layer.Y;
            if (ly < 0 || ly >= _layer.Height)
            {
                destination.Clear();
                return;
            }

            ReadOnlySpan<uint> row = _layer.Texels.Slice(ly * _layer.Width, _layer.Width);
            bool blended = _target.OnGpu;
            ReadOnlySpan<uint> target = !blended && (uint)y < (uint)_target.Height
                ? _target.Texels.Slice(y * (_target.Stride / 4), _target.Width)
                : default;
            for (int i = 0; i < destination.Length; i++)
            {
                int lx = x + i - _layer.X;
                uint c = (uint)lx < (uint)_layer.Width ? Layer.Scale(row[lx], _alpha) : 0;
                uint a = c >> 24;
                if (blended || (((c >> 16) & 0xFF) <= a && ((c >> 8) & 0xFF) <= a && (c & 0xFF) <= a))
                {
                    destination[i] = c;
                    continue;
                }

                int tx = x + i;
                uint d = (uint)tx < (uint)target.Length ? target[tx] : 0;
                uint da = d >> 24;
                uint inverse = 255 - a;
                uint r = Math.Min(255, ((c >> 16) & 0xFF) + (((((d >> 16) & 0xFF) * inverse) + 127) / 255));
                uint g = Math.Min(255, ((c >> 8) & 0xFF) + (((((d >> 8) & 0xFF) * inverse) + 127) / 255));
                uint b = Math.Min(255, (c & 0xFF) + ((((d & 0xFF) * inverse) + 127) / 255));
                uint oa = Math.Min(255, a + (((da * inverse) + 127) / 255));

                // The compositor draws the result over the destination: an opaque destination is replaced by the opaque
                // result; over a transparent one the result stands alone (its alpha raised to keep it premultiplied).
                destination[i] = da == 255
                    ? 0xFF000000 | (r << 16) | (g << 8) | b
                    : (Math.Max(oa, Math.Max(r, Math.Max(g, b))) << 24) | (r << 16) | (g << 8) | b;
            }
        }
    }
}
