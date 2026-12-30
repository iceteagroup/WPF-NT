// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Composition;
using System.Windows.Media.Effects;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>Base of the effects the renderer applies to a layer (milcore's <c>CMilEffectDuce</c>).</summary>
    internal abstract class EffectResource : ServerResource
    {
        /// <summary>The largest blur radius in device pixels (milcore's <c>MAX_RADIUS</c>).</summary>
        private const int MaxRadius = 100;

        protected EffectResource(Channel channel)
            : base(channel)
        {
        }

        /// <summary>Returns how far (device pixels) the effect's output extends beyond its input, at a device scale.</summary>
        internal abstract double Padding(double scale);

        /// <summary>Applies the effect to a layer in place (the layer has room for the padding).</summary>
        internal abstract void Apply(Layer layer, double scale);

        /// <summary>Applies the effect; <paramref name="walker"/> renders the effect's other inputs (brushes).</summary>
        internal virtual void Apply(Layer layer, double scale, RenderWalker walker) => Apply(layer, scale);

        /// <summary>Returns the device bounds of the effect's output for content with device bounds <paramref name="bounds"/>.</summary>
        internal virtual Rect Inflate(Rect bounds, double scale)
        {
            double padding = Padding(scale);
            bounds.Inflate(padding, padding);
            return bounds;
        }

        /// <summary>
        /// Gets whether the effect needs its whole input even where the output is not visible (its result at a pixel
        /// depends on where the pixel is in the intermediate, as for shader effects).
        /// </summary>
        internal virtual bool NeedsWholeInput => false;

        /// <summary>Scales a radius in device-independent units to whole device pixels, as milcore does.</summary>
        protected static int ScaledRadius(double radius, double scale) => (int)Math.Clamp(Math.Floor(Math.Max(0, radius) * scale), 0, MaxRadius);

        /// <summary>
        /// The normalized blur weights of offsets 0..radius (milcore's <c>CalculateSamplingWeights</c>): Gaussian with a
        /// standard deviation of a third of the radius, or a box.
        /// </summary>
        protected static float[] Weights(int radius, KernelType kernel)
        {
            var weights = new float[radius + 1];
            double sum = 0;
            for (int i = 0; i <= radius; i++)
            {
                double w;
                if (kernel == KernelType.Box)
                {
                    w = 1.0 / ((2 * radius) + 1);
                }
                else
                {
                    double sd = radius / 3.0;
                    w = 1.0 / (sd * Math.Sqrt(2 * Math.PI)) * Math.Exp(-(i * i) / (2 * sd * sd));
                }

                weights[i] = (float)w;
                sum += i == 0 ? w : 2 * w;
            }

            double difference = (1 - sum) / ((2.0 * radius) + 1);
            for (int i = 0; i <= radius; i++)
            {
                weights[i] += (float)difference;
            }

            return weights;
        }

        /// <summary>Blurs premultiplied texels in place (separable: rows, then columns).</summary>
        protected static void Blur(uint[] texels, int width, int height, int radius, KernelType kernel)
        {
            if (radius <= 0)
            {
                return;
            }

            float[] weights = Weights(radius, kernel);
            uint[] temp = System.Buffers.ArrayPool<uint>.Shared.Rent(width * height);
            try
            {
                Parallel.For(0, height, y => BlurLine(texels, temp, y * width, 1, width, radius, weights));
                Parallel.For(0, width, x => BlurLine(temp, texels, x, width, height, radius, weights));
            }
            finally
            {
                System.Buffers.ArrayPool<uint>.Shared.Return(temp);
            }
        }

        private static void BlurLine(uint[] source, uint[] destination, int start, int step, int count, int radius, float[] weights)
        {
            for (int i = 0; i < count; i++)
            {
                float a = 0, r = 0, g = 0, b = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int j = i + k;
                    if ((uint)j >= (uint)count)
                    {
                        continue;
                    }

                    uint c = source[start + (j * step)];
                    if (c == 0)
                    {
                        continue;
                    }

                    float w = weights[Math.Abs(k)];
                    a += (c >> 24) * w;
                    r += ((c >> 16) & 0xFF) * w;
                    g += ((c >> 8) & 0xFF) * w;
                    b += (c & 0xFF) * w;
                }

                uint ia = ToByte(a);
                destination[start + (i * step)] = (ia << 24) | (Math.Min(ia, ToByte(r)) << 16) | (Math.Min(ia, ToByte(g)) << 8) | Math.Min(ia, ToByte(b));
            }
        }

        private static uint ToByte(float v) => (uint)Math.Clamp((int)(v + 0.5f), 0, 255);

        /// <summary>Copies a layer's texels into a pooled array (at least <c>Width * Height</c> long; return it with <see cref="WriteTexels"/>).</summary>
        protected static uint[] ReadTexels(Layer layer)
        {
            uint[] texels = System.Buffers.ArrayPool<uint>.Shared.Rent(layer.Width * layer.Height);
            layer.Texels.CopyTo(texels);
            return texels;
        }

        /// <summary>Copies texels back into a layer and returns the pooled array.</summary>
        protected static void WriteTexels(Layer layer, uint[] texels)
        {
            texels.AsSpan(0, layer.Width * layer.Height).CopyTo(layer.Texels);
            System.Buffers.ArrayPool<uint>.Shared.Return(texels);
        }
    }

    /// <summary><c>BlurEffect</c>: Gaussian or box blur of the radius (in device-independent units).</summary>
    internal sealed class BlurEffectResource : EffectResource
    {
        private DUCE.MILCMD_BLUREFFECT _data;

        internal BlurEffectResource(Channel channel)
            : base(channel)
        {
        }

        private double Radius => _data.hRadiusAnimations.IsNull ? _data.Radius : Resolve<ValueResource>(_data.hRadiusAnimations)?.Double ?? _data.Radius;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_BLUREFFECT*)data;
        }

        internal override double Padding(double scale) => ScaledRadius(Radius, scale);

        internal override void Apply(Layer layer, double scale)
        {
            int radius = ScaledRadius(Radius, scale);
            if (_data.KernelType == KernelType.Gaussian && Acceleration.Blurs(radius))
            {
                Acceleration.Blur(layer, radius);
                return;
            }

            uint[] texels = ReadTexels(layer);
            Blur(texels, layer.Width, layer.Height, radius, _data.KernelType);
            WriteTexels(layer, texels);
        }
    }

    /// <summary><c>DropShadowEffect</c>: the content over its blurred, offset, colored silhouette.</summary>
    internal sealed class DropShadowEffectResource : EffectResource
    {
        private DUCE.MILCMD_DROPSHADOWEFFECT _data;

        internal DropShadowEffectResource(Channel channel)
            : base(channel)
        {
        }

        private double ShadowDepth => _data.hShadowDepthAnimations.IsNull ? _data.ShadowDepth : Resolve<ValueResource>(_data.hShadowDepthAnimations)?.Double ?? _data.ShadowDepth;

        private double Direction => _data.hDirectionAnimations.IsNull ? _data.Direction : Resolve<ValueResource>(_data.hDirectionAnimations)?.Double ?? _data.Direction;

        private double Opacity => _data.hOpacityAnimations.IsNull ? _data.Opacity : Resolve<ValueResource>(_data.hOpacityAnimations)?.Double ?? _data.Opacity;

        private double BlurRadius => _data.hBlurRadiusAnimations.IsNull ? _data.BlurRadius : Resolve<ValueResource>(_data.hBlurRadiusAnimations)?.Double ?? _data.BlurRadius;

        private MilColorF Color => _data.hColorAnimations.IsNull ? _data.Color : Resolve<ValueResource>(_data.hColorAnimations)?.Color ?? _data.Color;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_DROPSHADOWEFFECT*)data;
        }

        /// <summary>The shadow offset in device pixels (y down): milcore's direction is counterclockwise from +x, y up.</summary>
        private (int X, int Y) Offset(double scale)
        {
            double radians = Direction * Math.PI / 180;
            double depth = ShadowDepth * scale;
            return ((int)Math.Round(Math.Cos(radians) * depth), (int)Math.Round(-Math.Sin(radians) * depth));
        }

        internal override double Padding(double scale)
        {
            (int x, int y) = Offset(scale);
            return ScaledRadius(BlurRadius, scale) + Math.Max(Math.Abs(x), Math.Abs(y));
        }

        internal override void Apply(Layer layer, double scale)
        {
            int w = layer.Width, h = layer.Height;
            (int dx, int dy) = Offset(scale);
            uint color = ColorConversion.ToPremultipliedBgra(Color, Math.Clamp(Opacity, 0, 1));
            int radius = ScaledRadius(BlurRadius, scale);
            if (Acceleration.Blurs(radius))
            {
                if (!layer.TryAddShadow(radius / 3f, dx, dy, color))
                {
                    ApplyBlurredAlpha(layer, radius, dx, dy, color);
                }

                return;
            }

            uint[] source = ReadTexels(layer);

            // The silhouette: the content's alpha, offset, in the shadow color.
            uint[] shadow = System.Buffers.ArrayPool<uint>.Shared.Rent(w * h);
            Array.Clear(shadow, 0, w * h);
            for (int y = 0; y < h; y++)
            {
                int sy = y - dy;
                if ((uint)sy >= (uint)h)
                {
                    continue;
                }

                for (int x = 0; x < w; x++)
                {
                    int sx = x - dx;
                    if ((uint)sx < (uint)w)
                    {
                        uint a = source[(sy * w) + sx] >> 24;
                        shadow[(y * w) + x] = a == 0 ? 0 : Layer.Scale(color, a + (a >> 7));
                    }
                }
            }

            Blur(shadow, w, h, radius, KernelType.Gaussian);

            // The content over the shadow.
            for (int i = 0; i < w * h; i++)
            {
                uint c = source[i];
                uint inverse = 256 - ((c >> 24) + ((c >> 31) & 1));
                source[i] = c + Layer.Scale(shadow[i], inverse);
            }

            System.Buffers.ArrayPool<uint>.Shared.Return(shadow);
            WriteTexels(layer, source);
        }

        /// <summary>
        /// The same shadow with SDM's blur (<see cref="Acceleration"/>), which blurs only the alpha: a quarter of the work.
        /// The offset and the color come after it.
        /// </summary>
        private static void ApplyBlurredAlpha(Layer layer, int radius, int dx, int dy, uint color)
        {
            int w = layer.Width, h = layer.Height;
            byte[] alpha = System.Buffers.ArrayPool<byte>.Shared.Rent(w * h);
            Acceleration.BlurAlpha(layer, radius, alpha);
            Span<uint> texels = layer.Texels;
            int left = Math.Max(0, dx), right = Math.Min(w, w + dx);
            for (int y = Math.Max(0, dy); y < Math.Min(h, h + dy); y++)
            {
                Span<uint> row = texels.Slice(y * w, w);
                ReadOnlySpan<byte> shadow = alpha.AsSpan((y - dy) * w, w);
                for (int x = left; x < right; x++)
                {
                    uint a = shadow[x - dx];
                    if (a != 0)
                    {
                        uint c = row[x];
                        row[x] = c + Layer.Scale(Layer.Scale(color, a + (a >> 7)), 256 - ((c >> 24) + (c >> 31)));
                    }
                }
            }

            System.Buffers.ArrayPool<byte>.Shared.Return(alpha);
        }
    }
}
