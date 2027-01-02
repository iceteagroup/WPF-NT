// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Threading;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MS.Internal.WpfNt.Composition;

/// <summary>Draws a rounded plate of metal. WinForms-NT and MAUI-NT draw the same.</summary>
internal static class MetalPainter
{
    private const int GrainWidth = 256, GrainHeight = 128;

    private static readonly Lock s_lock = new();
    private static Bitmap? s_grain;

    private static readonly Color s_shadowColor = Color.FromArgb(56, 0, 0, 20);
    private const float ShadowRadius = 6, ShadowOffset = 3;

    /// <summary>How far the shadow reaches around the plate.</summary>
    internal const float Margin = (3 * ShadowRadius) + 2 + ShadowOffset;

    /// <summary>Whether white text is easier to read on the color than black text.</summary>
    internal static bool IsDark(Color color)
    {
        static double Linear(byte value) => value <= 10 ? value / 3294.6 : Math.Pow(((value / 255.0) + 0.055) / 1.055, 2.4);
        return (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B)) < 0.2;
    }

    internal static void Draw(Graphics g, RectangleF bounds, float radius, Color color, bool polished, float highlight)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        GraphicsState state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.CompositingMode = CompositingMode.SourceOver;
            using GraphicsPath shape = Shape(bounds, radius);
            ImageEffects.DropShadow(g, shape, s_shadowColor, ShadowRadius, new PointF(0, ShadowOffset));

            // Polished metal mirrors a horizon; brushed metal scatters it into a soft light from above.
            RectangleF box = RectangleF.Inflate(bounds, 1, 1);
            using (LinearGradientBrush body = new(box, color, color, LinearGradientMode.Vertical))
            {
                body.InterpolationColors = polished
                    ? new ColorBlend
                    {
                        Positions = [0, 0.3f, 0.49f, 0.51f, 1],
                        Colors = [Lit(color, 0.55f * highlight), Lit(color, 0.18f * highlight), Lit(color, 0.05f), Lit(color, -0.14f), Lit(color, 0.22f * highlight)],
                    }
                    : new ColorBlend
                    {
                        Positions = [0, 0.35f, 1],
                        Colors = [Lit(color, 0.22f * highlight), color, Lit(color, -0.1f)],
                    };
                g.FillPath(body, shape);
            }

            if (!polished)
            {
                lock (s_lock)
                {
                    using TextureBrush grain = new(s_grain ??= CreateGrain(), WrapMode.Tile);
                    grain.TranslateTransform(bounds.X, bounds.Y);
                    g.FillPath(grain, shape);
                }

                // The light lies across the grain.
                using LinearGradientBrush sheen = new(box, Color.Empty, Color.Empty, 20f);
                Color bright = Color.FromArgb((int)(70 * highlight), Color.White), none = Color.FromArgb(0, Color.White);
                sheen.InterpolationColors = new ColorBlend { Positions = [0, 0.15f, 0.4f, 0.65f, 1], Colors = [none, none, bright, none, none] };
                g.FillPath(sheen, shape);
            }

            using GraphicsPath edge = Shape(RectangleF.Inflate(bounds, -0.5f, -0.5f), radius - 0.5f);
            using Pen dark = new(Color.FromArgb(70, Color.Black));
            g.DrawPath(dark, edge);
            using GraphicsPath rim = Shape(RectangleF.Inflate(bounds, -1.5f, -1.5f), radius - 1.5f);
            using LinearGradientBrush light = new(box, Color.FromArgb((int)(210 * highlight), Color.White), Color.FromArgb((int)(40 * highlight), Color.White), LinearGradientMode.Vertical);
            using Pen lit = new(light);
            g.DrawPath(lit, rim);
        }
        finally
        {
            g.Restore(state);
        }
    }

    /// <summary>The color, lighter (to white, 1) or darker (to black, -1).</summary>
    private static Color Lit(Color color, float amount)
    {
        float to = amount > 0 ? 255 : 0, part = Math.Abs(amount);
        int Mix(int value) => (int)MathF.Round(value + ((to - value) * part));
        return Color.FromArgb(Mix(color.R), Mix(color.G), Mix(color.B));
    }

    private static GraphicsPath Shape(RectangleF bounds, float radius)
    {
        GraphicsPath path = new();
        bounds = new RectangleF(bounds.X, bounds.Y, Math.Max(bounds.Width, 0.1f), Math.Max(bounds.Height, 0.1f));
        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        if (radius > 0)
        {
            path.AddRoundedRectangle(bounds, new SizeF(2 * radius, 2 * radius));
        }
        else
        {
            path.AddRectangle(bounds);
        }

        return path;
    }

    /// <summary>Fine horizontal scratches, lighter and darker, that continue at the sides.</summary>
    private static Bitmap CreateGrain()
    {
        Bitmap bitmap = new(GrainWidth, GrainHeight, PixelFormat.Format32bppArgb);
        Random random = new(7);
        float[] noise = new float[GrainWidth];
        for (int y = 0; y < GrainHeight; y++)
        {
            for (int x = 0; x < GrainWidth; x++)
            {
                noise[x] = random.NextSingle() - 0.5f;
            }

            int length = 24 + random.Next(72);
            float row = (random.NextSingle() - 0.5f) * 16, sum = 0;
            for (int x = 0; x < length; x++)
            {
                sum += noise[x];
            }

            for (int x = 0; x < GrainWidth; x++)
            {
                float value = row + (sum / MathF.Sqrt(length) * 40);
                bitmap.SetPixel(x, y, Color.FromArgb((int)Math.Min(40, Math.Abs(value)), value > 0 ? Color.White : Color.Black));
                sum += noise[(x + length) % GrainWidth] - noise[x];
            }
        }

        return bitmap;
    }
}
