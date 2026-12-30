// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing.Engine.Paint;
using System.Windows;
using System.Windows.Media;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// Samples an image for a fill: the device pixel center maps into tile space (the tile is [0, 1]², repeated or
    /// mirrored per <see cref="TileMode"/>), then axis-aligned into texel space. Nearest neighbor or bilinear; in high
    /// quality, an image reduced by more than √2 is first prefiltered (WIC's Fant area averaging) to the size milcore
    /// picks (<c>CBaseMatrix::ComputePrefilteringDimensions</c>) and then sampled bilinearly. Texels outside the image are
    /// transparent unless the image covers the tile exactly (then edges wrap or clamp, so tiles join seamlessly).
    /// </summary>
    internal sealed class ImagePaint : ICanvasPaintSource
    {
        private readonly ImageTexture _texture;
        private readonly Matrix _deviceToTile;
        private readonly TileMode _tileMode;
        private readonly double _ax;
        private readonly double _bx;
        private readonly double _ay;
        private readonly double _by;
        private readonly bool _fits;
        private readonly bool _nearest;
        private readonly uint _alpha;
        private readonly ImageTexture _level0;
        private readonly double _levelScaleX = 1;
        private readonly double _levelScaleY = 1;
        private readonly bool _valid;
        private uint[] _resampled;
        private System.Drawing.Rectangle _region;

        /// <summary>milcore's prefilter threshold (√2, as a float): smaller reductions are left to the bilinear filter.</summary>
        private const float PrefilterThreshold = 1.41421356f;

        /// <param name="texture">The image.</param>
        /// <param name="tileToDevice">Maps the tile [0, 1]² to device pixels.</param>
        /// <param name="tileToTexel">The image rectangle in tile space, in texels: texel = (u * W + X, v * H + Y).</param>
        /// <param name="tileMode">How the tile repeats (None paints it once).</param>
        /// <param name="scalingMode">WPF's bitmap scaling mode.</param>
        /// <param name="opacity">Opacity multiplied into the texels.</param>
        internal ImagePaint(ImageTexture texture, Matrix tileToDevice, Rect tileToTexel, TileMode tileMode, BitmapScalingMode scalingMode, double opacity)
        {
            _texture = texture;
            _tileMode = tileMode;
            _ax = tileToTexel.Width;
            _bx = tileToTexel.X;
            _ay = tileToTexel.Height;
            _by = tileToTexel.Y;
            _fits = Math.Abs(_ax - texture.Width) < 1e-6 && Math.Abs(_ay - texture.Height) < 1e-6 && Math.Abs(_bx) < 1e-6 && Math.Abs(_by) < 1e-6;
            _nearest = scalingMode == BitmapScalingMode.NearestNeighbor;
            _alpha = (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 256);
            _valid = tileToDevice.HasInverse && _ax != 0 && _ay != 0;
            if (!_valid)
            {
                return;
            }

            _level0 = texture;
            if (scalingMode == BitmapScalingMode.HighQuality)
            {
                // Device pixels per texel along the texture's axes (milcore's GetScaleDimensions).
                Matrix texelToDevice = new Matrix(1 / _ax, 0, 0, 1 / _ay, -_bx / _ax, -_by / _ay) * tileToDevice;
                float scaleX = (float)Math.Sqrt((texelToDevice.M11 * texelToDevice.M11) + (texelToDevice.M12 * texelToDevice.M12));
                float scaleY = (float)Math.Sqrt((texelToDevice.M21 * texelToDevice.M21) + (texelToDevice.M22 * texelToDevice.M22));
                int width = PrefilteredSize(texture.Width, scaleX), height = PrefilteredSize(texture.Height, scaleY);
                if (width != texture.Width || height != texture.Height)
                {
                    _level0 = texture.Prefiltered(width, height);
                    _levelScaleX = (double)width / texture.Width;
                    _levelScaleY = (double)height / texture.Height;
                }
            }

            tileToDevice.Invert();
            _deviceToTile = tileToDevice;

            IsOpaque = texture.IsOpaque && _fits && tileMode != TileMode.None && _alpha >= 256;
        }

        public bool IsOpaque { get; }

        /// <summary>
        /// Gets whether SDM's bilinear filter samples this image like <see cref="GetSpan"/>, and may do it on the GPU: one tile,
        /// rotated or skewed (an upright image takes less time than its copy to the GPU).
        /// </summary>
        internal bool CanResample => _valid && !_nearest && _tileMode == TileMode.None && (_deviceToTile.M12 != 0 || _deviceToTile.M21 != 0);

        /// <summary>Gets what the pixels of <see cref="Resample"/> depend on, apart from the region.</summary>
        internal object ResampleKey => (_level0, DeviceToTexel);

        /// <summary>Maps device pixels to the texels of the level sampled.</summary>
        private Matrix DeviceToTexel => _deviceToTile * new Matrix(_ax * _levelScaleX, 0, 0, _ay * _levelScaleY, _bx * _levelScaleX, _by * _levelScaleY);

        /// <summary>Samples the pixels of a device rectangle in advance (<see cref="Acceleration.Resample"/>).</summary>
        internal uint[] Resample(System.Drawing.Rectangle region)
        {
            uint[] pixels = GC.AllocateUninitializedArray<uint>(checked(region.Width * region.Height));
            Acceleration.Resample(_level0.GetPixelBuffer(), DeviceToTexel, region, pixels);
            return pixels;
        }

        /// <summary>Uses the pixels of <see cref="Resample"/> for the spans, which must lie in the region.</summary>
        internal void SetResampled(uint[] pixels, System.Drawing.Rectangle region)
        {
            _resampled = pixels;
            _region = region;
        }

        /// <summary>Describes the image for the GPU.</summary>
        public bool TryDescribe(out CanvasPaint paint)
        {
            paint = default;
            if (!_valid || _resampled is not null)
            {
                return false;
            }

            ImageTexture texture = _nearest ? _texture : _level0;
            double scaleX = _nearest ? 1 : _levelScaleX, scaleY = _nearest ? 1 : _levelScaleY;
            paint = new CanvasPaint
            {
                Kind = CanvasPaintKind.Image,
                XX = _deviceToTile.M11,
                XY = _deviceToTile.M12,
                YX = _deviceToTile.M21,
                YY = _deviceToTile.M22,
                X0 = _deviceToTile.OffsetX,
                Y0 = _deviceToTile.OffsetY,
                SpreadX = Spread(TileMode.FlipX),
                SpreadY = Spread(TileMode.FlipY),
                Image = texture.GetPixelBuffer(),
                Size = new System.Numerics.Vector2((float)(_ax * scaleX), (float)(_ay * scaleY)),
                Origin = new System.Numerics.Vector2((float)(_bx * scaleX), (float)(_by * scaleY)),
                Transparent = !_fits,
                Wraps = _fits && _tileMode != TileMode.None,
                Nearest = _nearest,
                Opacity = _alpha / 256f,
            };
            return true;

            CanvasSpread Spread(TileMode flip) =>
                _tileMode == TileMode.None ? CanvasSpread.Pad : _tileMode == flip || _tileMode == TileMode.FlipXY ? CanvasSpread.Reflect : CanvasSpread.Repeat;
        }

        public void GetSpan(int x, int y, Span<uint> destination)
        {
            if (!_valid)
            {
                destination.Clear();
                return;
            }

            double py = y + 0.5;
            double u0 = (_deviceToTile.M11 * (x + 0.5)) + (_deviceToTile.M21 * py) + _deviceToTile.OffsetX;
            double v0 = (_deviceToTile.M12 * (x + 0.5)) + (_deviceToTile.M22 * py) + _deviceToTile.OffsetY;
            double du = _deviceToTile.M11, dv = _deviceToTile.M12;
            int resampled = 0, resampledEnd = 0;
            if (_resampled is not null)
            {
                // The pixels whose four texels are in the image; the others clamp to its edge, which SDM reads as transparent.
                double first = 0, last = destination.Length - 1;
                Inside(u0 * _ax + _bx, du * _ax, _levelScaleX, _level0.Width, ref first, ref last);
                Inside(v0 * _ay + _by, dv * _ay, _levelScaleY, _level0.Height, ref first, ref last);
                if (first <= last)
                {
                    resampled = (int)Math.Ceiling(first);
                    resampledEnd = Math.Max(resampled, (int)Math.Floor(last) + 1);
                    _resampled.AsSpan(((y - _region.Y) * _region.Width) + x + resampled - _region.X, resampledEnd - resampled).CopyTo(destination.Slice(resampled));
                }
            }

            for (int i = 0; i < destination.Length; i++)
            {
                if (i >= resampled && i < resampledEnd)
                {
                    if (_alpha >= 256)
                    {
                        i = resampledEnd - 1;
                    }
                    else
                    {
                        destination[i] = Scale(destination[i], _alpha);
                    }

                    continue;
                }

                double u = u0 + (du * i), v = v0 + (dv * i);
                uint color = Sample(u, v);
                destination[i] = _alpha >= 256 ? color : Scale(color, _alpha);
            }
        }

        /// <summary>
        /// Narrows a range of pixels to those whose bilinear texels along one axis are in the image: the texel coordinate
        /// (<paramref name="start"/> + i <paramref name="step"/>) <paramref name="scale"/> is half a texel or more from its sides.
        /// </summary>
        private static void Inside(double start, double step, double scale, int size, ref double first, ref double last)
        {
            // The margin is above the rounding of SDM's single-precision transform.
            const double Margin = 0.01;
            start *= scale;
            step *= scale;
            double low = 0.5 + Margin, high = size - 0.5 - Margin;
            if (Math.Abs(step) < 1e-12)
            {
                if (start < low || start > high)
                {
                    last = first - 1;
                }

                return;
            }

            double a = (low - start) / step, b = (high - start) / step;
            first = Math.Max(first, Math.Min(a, b));
            last = Math.Min(last, Math.Max(a, b));
        }

        private uint Sample(double u, double v)
        {
            bool flipX = false, flipY = false;
            if (_tileMode != TileMode.None)
            {
                double fu = Math.Floor(u), fv = Math.Floor(v);
                if (_tileMode is TileMode.FlipX or TileMode.FlipXY && ((long)fu & 1) != 0)
                {
                    flipX = true;
                }

                if (_tileMode is TileMode.FlipY or TileMode.FlipXY && ((long)fv & 1) != 0)
                {
                    flipY = true;
                }

                u -= fu;
                v -= fv;
                if (flipX)
                {
                    u = 1 - u;
                }

                if (flipY)
                {
                    v = 1 - v;
                }
            }

            double tx = (u * _ax) + _bx;
            double ty = (v * _ay) + _by;
            if (!_fits && (tx < 0 || ty < 0 || tx >= _texture.Width || ty >= _texture.Height))
            {
                return 0;
            }

            if (_nearest)
            {
                // A sample on a texel boundary takes the texel after it (WPF's phase), whatever the rounding of the
                // inverted transform.
                return Fetch(_texture, (int)Math.Floor(tx + NearestBias), (int)Math.Floor(ty + NearestBias));
            }

            return Bilinear(_level0, tx * _levelScaleX, ty * _levelScaleY);
        }

        /// <summary>Texel-space nudge of nearest-neighbor samples (far below a texel, above the transform's rounding).</summary>
        private const double NearestBias = 1e-6;

        /// <summary>
        /// The size an image dimension is prefiltered to for a scale (device pixels per texel): unchanged above 1/√2,
        /// otherwise the original size times the largest power of 1/√2 not exceeding the scale, rounded up, so the bilinear
        /// filter always reduces a little (milcore's <c>ComputePrefilteredSize</c>, in single precision like it).
        /// </summary>
        internal static int PrefilteredSize(int size, float scale)
        {
            float threshold = 1 / PrefilterThreshold;
            if (!(scale <= threshold) || size <= 1)
            {
                return size;
            }

            if (scale * size <= 1)
            {
                return 1;
            }

            float exponent = MathF.Log(scale) / MathF.Log(threshold);
            float factor = !float.IsFinite(exponent) || exponent >= size ? scale : MathF.Pow(threshold, MathF.Floor(exponent));
            return Math.Clamp((int)MathF.Ceiling(size * factor), 1, size);
        }

        private uint Bilinear(ImageTexture texture, double tx, double ty)
        {
            double sx = tx - 0.5, sy = ty - 0.5;
            double fx = Math.Floor(sx), fy = Math.Floor(sy);
            int x0 = (int)fx, y0 = (int)fy;
            uint wx = (uint)((sx - fx) * 256), wy = (uint)((sy - fy) * 256);
            uint c00 = Fetch(texture, x0, y0), c10 = Fetch(texture, x0 + 1, y0);
            uint c01 = Fetch(texture, x0, y0 + 1), c11 = Fetch(texture, x0 + 1, y0 + 1);
            return Lerp(Lerp(c00, c10, wx), Lerp(c01, c11, wx), wy);
        }

        /// <summary>Fetches a texel; outside the image: wrapped (tiled, fitting image) or clamped.</summary>
        private uint Fetch(ImageTexture texture, int x, int y)
        {
            int w = texture.Width, h = texture.Height;
            if (_fits && _tileMode != TileMode.None)
            {
                x = Wrap(x, w, _tileMode is TileMode.FlipX or TileMode.FlipXY);
                y = Wrap(y, h, _tileMode is TileMode.FlipY or TileMode.FlipXY);
            }
            else
            {
                x = Math.Clamp(x, 0, w - 1);
                y = Math.Clamp(y, 0, h - 1);
            }

            return texture.Texels[(y * w) + x];
        }

        private static int Wrap(int i, int size, bool mirror)
        {
            if ((uint)i < (uint)size)
            {
                return i;
            }

            if (!mirror)
            {
                int m = i % size;
                return m < 0 ? m + size : m;
            }

            // Mirrored neighbor tiles: the texel next to an edge is the edge texel itself.
            return i < 0 ? Math.Min(-i - 1, size - 1) : Math.Max(size - 1 - (i - size), 0);
        }

        private static uint Lerp(uint a, uint b, uint t)
        {
            if (t == 0 || a == b)
            {
                return a;
            }

            uint inv = 256 - t;
            uint rb = ((((a & 0x00FF00FF) * inv) + ((b & 0x00FF00FF) * t)) >> 8) & 0x00FF00FF;
            uint ag = ((((a >> 8) & 0x00FF00FF) * inv) + (((b >> 8) & 0x00FF00FF) * t)) & 0xFF00FF00;
            return ag | rb;
        }

        private static uint Scale(uint c, uint alpha)
        {
            uint rb = (((c & 0x00FF00FF) * alpha) >> 8) & 0x00FF00FF;
            uint ag = (((c >> 8) & 0x00FF00FF) * alpha) & 0xFF00FF00;
            return ag | rb;
        }
    }
}
