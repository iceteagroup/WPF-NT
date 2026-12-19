// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// SVG image sources (docs/SVG.md) as seen from <see cref="BitmapSource"/>: whether a source is an SVG image, and
    /// tinted variants of images (<c>WpfNt.Imaging.Svg</c> in PresentationFramework is the public API).
    /// </summary>
    internal static class SvgImageSources
    {
        /// <summary>The tinted variants kept per source.</summary>
        private const int TintCacheSize = 8;

        private static readonly ConditionalWeakTable<BitmapSource, List<(uint Tint, BitmapSource Image)>> s_tinted = new();

        /// <summary>Returns whether the source is an SVG image (a <see cref="BitmapSource"/> over an SVG document).</summary>
        internal static bool IsSvg(ImageSource source) => FrameOf(source) is not null;

        /// <summary>
        /// Returns the source tinted with a colour: every painted pixel takes the colour, its alpha scaled by the
        /// colour's alpha. An SVG image stays vector-backed (same document, rendered with the tint); another bitmap is
        /// tinted pixel by pixel. Other sources (drawing images, sources still downloading) are returned unchanged.
        /// The result is frozen and cached per source and colour.
        /// </summary>
        internal static ImageSource Tinted(ImageSource source, Color color)
        {
            if (source is not BitmapSource bitmap || bitmap.IsDownloading)
            {
                return source;
            }

            uint tint = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
            List<(uint Tint, BitmapSource Image)> cache = s_tinted.GetValue(bitmap, _ => new List<(uint, BitmapSource)>());
            lock (cache)
            {
                for (int i = 0; i < cache.Count; i++)
                {
                    if (cache[i].Tint == tint)
                    {
                        return cache[i].Image;
                    }
                }
            }

            BitmapSource result = FrameOf(bitmap) is { } frame ? TintSvg(frame, tint) : TintPixels(bitmap, color);
            result.Freeze();
            lock (cache)
            {
                cache.Insert(0, (tint, result));
                if (cache.Count > TintCacheSize)
                {
                    cache.RemoveAt(cache.Count - 1);
                }
            }

            return result;
        }

        /// <summary>Returns the SVG frame under a bitmap source, or null.</summary>
        internal static WicSvgFrame FrameOf(ImageSource source)
        {
            if (source is not BitmapSource bitmap || bitmap.IsDownloading)
            {
                return null;
            }

            try
            {
                BitmapSourceSafeMILHandle handle = bitmap.WicSourceHandle;
                return handle is null || handle.IsInvalid ? null : NativeObject.FromPointer(handle.DangerousGetHandle()) as WicSvgFrame;
            }
            catch (Exception e) when (e is InvalidOperationException or InvalidCastException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        private static CachedBitmap TintSvg(WicSvgFrame frame, uint tint)
        {
            WicSvgFrame tinted = frame.WithTint(tint);
            return new CachedBitmap(MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), tinted));
        }

        private static BitmapSource TintPixels(BitmapSource bitmap, Color color)
        {
            BitmapSource source = bitmap.Format == PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
            byte[] pixels = new byte[checked(stride * height)];
            source.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = color.B;
                pixels[i + 1] = color.G;
                pixels[i + 2] = color.R;
                pixels[i + 3] = (byte)(((pixels[i + 3] * color.A) + 127) / 255);
            }

            return BitmapSource.Create(width, height, bitmap.DpiX, bitmap.DpiY, PixelFormats.Bgra32, null, pixels, stride);
        }
    }
}
