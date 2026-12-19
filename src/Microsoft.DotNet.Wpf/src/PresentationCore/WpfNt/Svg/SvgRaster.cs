// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Drawing.Engine.Pixels;
using System.Drawing.Svg;

namespace MS.Internal.WpfNt.Svg;

/// <summary>
/// An SVG document for WPF NT's imaging (docs/SVG.md): SDM's <see cref="SvgImage"/> behind the few calls the managed
/// WIC in PresentationCore makes. Detection, loading and rendering are SDM's: the format is recognized by content
/// (an <c>svg</c> root element, or gzip-compressed SVG), and documents load with SDM's safe defaults (no external
/// resources or entities; the <see cref="SvgLimits"/> defaults on input size, elements, nesting, references and
/// pixels).
/// </summary>
/// <remarks>
/// Rendering is thread-safe: renders of one document are serialized (the UI thread realizes the intrinsic raster for
/// <c>CopyPixels</c>, the render thread renders at device resolution).
/// </remarks>
internal sealed class SvgRaster
{
    /// <summary>The largest raster rendered for a draw (width x height), as for SDM's metafiles: 64 megapixels.</summary>
    internal const long MaxPixels = 1L << 26;

    private readonly SvgImage _image;
    private readonly System.Drawing.Color _fileTint;
    private readonly object _sync = new();

    private SvgRaster(SvgImage image)
    {
        _image = image;
        _fileTint = image.TintColor;
        Width = image.Width;
        Height = image.Height;
    }

    /// <summary>Gets the intrinsic width in pixels at 96 dpi (the document's <c>width</c>, else its <c>viewBox</c>).</summary>
    internal int Width { get; }

    /// <summary>Gets the intrinsic height in pixels at 96 dpi.</summary>
    internal int Height { get; }

    /// <summary>Returns whether the data is an SVG or SVGZ document (by content, as SDM's <c>Image.FromStream</c>).</summary>
    /// <param name="data">The file.</param>
    /// <returns>True for SVG.</returns>
    internal static bool IsSvg(byte[] data) => SvgImageSniffer.IsSvg(data);

    /// <summary>Loads an SVG or SVGZ document.</summary>
    /// <param name="data">The file (kept, never modified).</param>
    /// <returns>The document.</returns>
    /// <exception cref="ArgumentException">The data is not a valid SVG document, or a limit was exceeded.</exception>
    internal static SvgRaster Load(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.LongLength > new SvgLimits().MaxInputBytes)
        {
            throw new ArgumentException("The SVG document exceeds the input size limit.");
        }

        return new SvgRaster(new SvgImage(data));
    }

    /// <summary>
    /// Renders the whole document stretched to <paramref name="width"/> x <paramref name="height"/> pixels (as SDM's
    /// <c>DrawImage</c> of an <see cref="SvgImage"/>), as 32-bit BGRA rows without padding.
    /// </summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="premultiplied">True for premultiplied alpha (the renderer's textures), false for straight alpha (WPF's <c>Bgra32</c>).</param>
    /// <param name="tint">
    /// 0, or a colour 0xAARRGGBB: every painted pixel takes that colour, its alpha scaled by the colour's alpha. SDM
    /// tints (<see cref="SvgImage.TintColor"/>, which uses the red, green and blue); the colour's alpha is applied here
    /// as an opacity. 0 renders with the tint stored in the document (SDM's <c>sdm-tint</c> instruction), if any.
    /// </param>
    /// <returns>The pixels.</returns>
    internal byte[] Render(int width, int height, bool premultiplied, uint tint)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The SVG raster size is out of range.");
        }

        PixelBuffer raster;
        lock (_sync)
        {
            // SDM tints every paint with the red, green and blue (its alpha is ignored); tinted variants share the
            // document, so the tint is set for each render.
            _image.TintColor = tint == 0 ? _fileTint : System.Drawing.Color.FromArgb(unchecked((int)(tint | 0xFF000000)));
            raster = _image.Rasterize(width, height);
        }

        // What is left for WPF NT: the tint's alpha (a translucent tint, a disabled foreground) as an opacity.
        uint opacity = tint == 0 ? 255 : tint >> 24;

        try
        {
            byte[] pixels = new byte[checked(width * height * 4)];
            int rowBytes = width * 4;
            for (int y = 0; y < height; y++)
            {
                raster.Row(y)[..rowBytes].CopyTo(pixels.AsSpan(y * rowBytes, rowBytes));
            }

            Finish(pixels, premultiplied, tint != 0, opacity);
            return pixels;
        }
        finally
        {
            raster.Release();
        }
    }

    /// <summary>
    /// Scales the alpha of straight BGRA pixels by an opacity and premultiplies them, in place; transparent pixels of
    /// a tinted or premultiplied raster get zero colour.
    /// </summary>
    private static void Finish(Span<byte> pixels, bool premultiplied, bool tinted, uint opacity)
    {
        if (!tinted && !premultiplied)
        {
            return;
        }

        for (int i = 0; i < pixels.Length; i += 4)
        {
            uint a = Mul(pixels[i + 3], opacity);
            if (a == 0)
            {
                pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = 0;
                continue;
            }

            pixels[i + 3] = (byte)a;
            if (premultiplied)
            {
                pixels[i] = (byte)Mul(pixels[i], a);
                pixels[i + 1] = (byte)Mul(pixels[i + 1], a);
                pixels[i + 2] = (byte)Mul(pixels[i + 2], a);
            }
        }
    }

    private static uint Mul(uint x, uint y)
    {
        uint t = (x * y) + 128;
        return (t + (t >> 8)) >> 8;
    }
}
