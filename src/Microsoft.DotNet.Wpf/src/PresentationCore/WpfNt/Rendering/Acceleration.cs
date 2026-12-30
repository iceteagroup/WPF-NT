// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing;
using System.Drawing.Engine;
using System.Drawing.Engine.Pixels;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// Large blurs, shadows and rotated images through SDM's operations that its optional GPU package
    /// (IceTeaGroup.SystemDrawing-NT.Gpu, <c>GpuAcceleration.Mode</c>) can take over: it runs each one on the GPU or on the
    /// CPU, whichever it expects to be faster. While the application has not turned the package on, blurs and shadows still
    /// use SDM's blur, on the CPU (much faster than the renderer's own); rotated images are drawn by the renderer.
    /// </summary>
    /// <remarks>
    /// The CPU form is SDM's too, not the renderer's own: both give the same pixels (to one level), so nothing shows which one
    /// drew a frame, or a part of it, and the package compares the times of the same work.
    /// </remarks>
    internal static class Acceleration
    {
        /// <summary>
        /// The device pixels an image covers from which it is drawn here: the package leaves smaller operations to the CPU.
        /// </summary>
        internal const int MinimumPixels = 1 << 16;

        /// <summary>The least blur radius (a standard deviation of 2) SDM blurs with boxes, as the GPU does.</summary>
        private const int MinimumRadius = 6;

        /// <summary>Gets whether the application turned the GPU package on.</summary>
        internal static bool IsOn => PixelAccelerator.Current is not null;

        /// <summary>
        /// Whether a Gaussian blur of this radius goes to SDM, with the package or without it. Its size does not count: a part of an element drawn again must
        /// have the pixels of the whole.
        /// </summary>
        internal static bool Blurs(int radius) => radius >= MinimumRadius;

        /// <summary>Blurs a layer in place, with a standard deviation of a third of the radius as WPF.</summary>
        internal static void Blur(Layer layer, int radius) => Blur(layer, radius, null);

        /// <summary>Blurs the alpha of a layer into <paramref name="alpha"/> (one byte per pixel); the layer does not change.</summary>
        internal static void BlurAlpha(Layer layer, int radius, byte[] alpha) => Blur(layer, radius, alpha);

        private static void Blur(Layer layer, int radius, byte[] alpha)
        {
            float deviation = radius / 3f;
            if (alpha is null && layer.Surface.TryBlur(deviation, null))
            {
                return;
            }

            if (layer.Pixels is null)
            {
                BlurMemory(layer, deviation, alpha);
                return;
            }

            // A layer's pixels are pinned.
            IntPtr pixels = Marshal.UnsafeAddrOfPinnedArrayElement(layer.Pixels, 0);
            int stride = layer.Width * 4;
            AcceleratorTiming timing = default;
            if (PixelAccelerator.Current?.TryBlur(new BlurJob(pixels, stride, new Size(layer.Width, layer.Height), deviation, BlurEdge.Transparent, alpha), AcceleratorMode.Default, out timing) != true)
            {
                var area = new Rectangle(0, 0, layer.Width, layer.Height);
                if (alpha is null)
                {
                    GaussianBlur.BlurPArgb(layer.Pixels, stride, area, deviation, deviation, BlurEdge.Transparent);
                }
                else
                {
                    GaussianBlur.BlurAlpha(layer.Pixels, stride, area, deviation, deviation, BlurEdge.Transparent, alpha);
                }
            }

            timing.Stop();
        }

        // The layer of a surface on the GPU that has its pixels in memory: it is small, or was drawn there.
        private static void BlurMemory(Layer layer, float deviation, byte[] alpha)
        {
            var area = new Rectangle(0, 0, layer.Width, layer.Height);
            Span<byte> pixels = MemoryMarshal.AsBytes(layer.Texels);
            byte[] copy = pixels.ToArray();
            if (alpha is null)
            {
                GaussianBlur.BlurPArgb(copy, layer.Width * 4, area, deviation, deviation, BlurEdge.Transparent);
                copy.CopyTo(pixels);
            }
            else
            {
                GaussianBlur.BlurAlpha(copy, layer.Width * 4, area, deviation, deviation, BlurEdge.Transparent, alpha);
            }
        }

        /// <summary>Samples an image bilinearly for every pixel of a device rectangle (transparent outside the image).</summary>
        /// <param name="image">The image.</param>
        /// <param name="deviceToTexel">Maps device coordinates to texels (texel 0 covers [0, 1)).</param>
        /// <param name="region">The device pixels.</param>
        /// <param name="result">Receives the rows of the region.</param>
        internal static void Resample(PixelBuffer image, System.Windows.Media.Matrix deviceToTexel, Rectangle region, uint[] result)
        {
            var matrix = new System.Numerics.Matrix3x2(
                (float)deviceToTexel.M11, (float)deviceToTexel.M12, (float)deviceToTexel.M21, (float)deviceToTexel.M22, (float)deviceToTexel.OffsetX, (float)deviceToTexel.OffsetY);
            using var sampler = new ImageSampler(image, new RectangleF(0, 0, image.Width, image.Height), matrix, InterpolationKind.Bilinear, halfPixelOffset: true);
            AcceleratorTiming timing = default;
            if (PixelAccelerator.Current?.TryResample(sampler, region, result, AcceleratorMode.Default, out timing) != true)
            {
                Parallel.For(0, ((region.Height - 1) / RowsPerBlock) + 1, sampler.Fork, (block, _, fork) =>
                {
                    int first = block * RowsPerBlock;
                    for (int y = first; y < Math.Min(first + RowsPerBlock, region.Height); y++)
                    {
                        fork.Sample(region.Y + y, region.X, result.AsSpan(y * region.Width, region.Width));
                    }

                    return fork;
                }, static fork => fork.Dispose());
            }

            timing.Stop();
        }

        private const int RowsPerBlock = 16;
    }
}
