// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Fidelity;

/// <summary>Per-scene image metrics (WPF NT against Microsoft's WPF).</summary>
public sealed class ImageMetrics
{
    /// <summary>Percentage of pixels whose largest channel difference exceeds the tolerance.</summary>
    public double DiffPercent { get; set; }
    public int MaxDelta { get; set; }
    /// <summary>Mean absolute channel difference (0..255) over all pixels and the three color channels.</summary>
    public double MeanDelta { get; set; }
    /// <summary>Mean structural similarity of the luminance (8x8 windows, stride 4); 1 means identical.</summary>
    public double Ssim { get; set; }
    public bool SizeMismatch { get; set; }
    /// <summary>
    /// Ink of WPF NT's image relative to WPF's: the sums of (255 - luminance) over the common area, WPF NT's divided by
    /// WPF's (1 = the same amount of dark paint; below 1 = lighter). Meaningful for dark content on light backgrounds,
    /// such as text.
    /// </summary>
    public double InkRatio { get; set; }
}

public static class ImageCompare
{
    /// <summary>Compares two straight-BGRA images (over their common area when the sizes differ).</summary>
    public static ImageMetrics Compare(byte[] expected, int ew, int eh, byte[] actual, int aw, int ah, int tolerance, out byte[] diff)
    {
        int w = Math.Min(ew, aw), h = Math.Min(eh, ah);
        diff = new byte[w * h * 4];
        long differing = 0, sum = 0;
        int max = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int e = (y * ew + x) * 4, a = (y * aw + x) * 4, d = (y * w + x) * 4;
                int delta = 0;
                for (int c = 0; c < 3; c++)
                {
                    int v = Math.Abs(expected[e + c] - actual[a + c]);
                    sum += v;
                    delta = Math.Max(delta, v);
                }

                max = Math.Max(max, delta);
                // Diff image: the reference faded to light gray; differences in red (beyond tolerance) or orange.
                byte gray = (byte)(255 - (255 - Luma(expected, e)) / 4);
                if (delta > tolerance)
                {
                    differing++;
                    diff[d] = 0; diff[d + 1] = 0; diff[d + 2] = 255;
                }
                else if (delta > 0)
                {
                    diff[d] = (byte)(gray * 2 / 3); diff[d + 1] = (byte)(gray * 5 / 6); diff[d + 2] = gray;
                }
                else
                {
                    diff[d] = diff[d + 1] = diff[d + 2] = gray;
                }

                diff[d + 3] = 255;
            }
        }

        int pixels = Math.Max(1, w * h);
        bool mismatch = ew != aw || eh != ah;
        return new ImageMetrics
        {
            DiffPercent = 100.0 * (differing + (mismatch ? Math.Abs(ew * eh - aw * ah) : 0)) / Math.Max(ew * eh, aw * ah),
            MaxDelta = max,
            MeanDelta = (double)sum / (pixels * 3),
            Ssim = Ssim(expected, ew, actual, aw, w, h),
            SizeMismatch = mismatch,
            InkRatio = InkRatio(expected, ew, actual, aw, 0, h, w),
        };
    }

    /// <summary>The ink ratio (see <see cref="ImageMetrics.InkRatio"/>) of rows [<paramref name="top"/>, <paramref name="bottom"/>).</summary>
    public static double InkRatio(byte[] expected, int ew, byte[] actual, int aw, int top, int bottom, int width)
    {
        double e = 0, a = 0;
        for (int y = top; y < bottom; y++)
        {
            for (int x = 0; x < width; x++)
            {
                e += 255 - Luma(expected, (y * ew + x) * 4);
                a += 255 - Luma(actual, (y * aw + x) * 4);
            }
        }

        return e < 1 ? 1 : a / e;
    }

    /// <summary>
    /// Splits the images into bands of rows that hold ink (separated by blank rows) and returns each band's rows and
    /// ink ratio: per line of text, how much lighter or darker WPF NT draws it.
    /// </summary>
    public static List<(int Top, int Bottom, double Ratio)> InkBands(byte[] expected, int ew, int eh, byte[] actual, int aw, int ah)
    {
        int w = Math.Min(ew, aw), h = Math.Min(eh, ah);
        var bands = new List<(int, int, double)>();
        int start = -1;
        for (int y = 0; y <= h; y++)
        {
            bool ink = false;
            for (int x = 0; y < h && x < w && !ink; x++)
            {
                ink = 255 - Luma(expected, (y * ew + x) * 4) > 8 || 255 - Luma(actual, (y * aw + x) * 4) > 8;
            }

            if (ink && start < 0)
            {
                start = y;
            }
            else if (!ink && start >= 0)
            {
                bands.Add((start, y, InkRatio(expected, ew, actual, aw, start, y, w)));
                start = -1;
            }
        }

        return bands;
    }

    private static double Luma(byte[] p, int i) => 0.114 * p[i] + 0.587 * p[i + 1] + 0.299 * p[i + 2];

    private static double Ssim(byte[] expected, int ew, byte[] actual, int aw, int w, int h)
    {
        const int Window = 8, Step = 4;
        const double C1 = 6.5025, C2 = 58.5225; // (0.01 * 255)^2, (0.03 * 255)^2
        double total = 0;
        int count = 0;
        for (int y0 = 0; y0 + Window <= h; y0 += Step)
        {
            for (int x0 = 0; x0 + Window <= w; x0 += Step)
            {
                double se = 0, sa = 0, see = 0, saa = 0, sea = 0;
                for (int y = y0; y < y0 + Window; y++)
                {
                    for (int x = x0; x < x0 + Window; x++)
                    {
                        double e = Luma(expected, (y * ew + x) * 4), a = Luma(actual, (y * aw + x) * 4);
                        se += e; sa += a; see += e * e; saa += a * a; sea += e * a;
                    }
                }

                const double N = Window * Window;
                double me = se / N, ma = sa / N;
                double ve = see / N - me * me, va = saa / N - ma * ma, cov = sea / N - me * ma;
                total += (2 * me * ma + C1) * (2 * cov + C2) / ((me * me + ma * ma + C1) * (ve + va + C2));
                count++;
            }
        }

        return count == 0 ? 1 : total / count;
    }

    /// <summary>Places the images side by side (WPF | WPF NT | diff) on a gray background, 4 px apart.</summary>
    public static (byte[] Bgra, int Width, int Height) SideBySide(params (byte[] Bgra, int Width, int Height)[] images)
    {
        const int Gap = 4;
        int width = images.Sum(i => i.Width) + Gap * (images.Length + 1);
        int height = images.Max(i => i.Height) + Gap * 2;
        var result = new byte[width * height * 4];
        for (int i = 0; i < result.Length; i += 4)
        {
            result[i] = result[i + 1] = result[i + 2] = 128;
            result[i + 3] = 255;
        }

        int left = Gap;
        foreach ((byte[] bgra, int w, int h) in images)
        {
            for (int y = 0; y < h; y++)
            {
                Array.Copy(bgra, y * w * 4, result, ((y + Gap) * width + left) * 4, w * 4);
            }

            left += w + Gap;
        }

        return (result, width, height);
    }
}
