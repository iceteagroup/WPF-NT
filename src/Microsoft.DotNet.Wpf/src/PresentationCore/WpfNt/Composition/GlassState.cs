// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Composition;
using Color = System.Drawing.Color;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>The glass and acrylic of System.Drawing-NT.</summary>
    internal enum GlassLook
    {
        Clear,
        Frosted,
        Acrylic,
    }

    /// <summary>The plates of System.Drawing-NT nothing shows through.</summary>
    internal enum SurfaceKind
    {
        Metal,
        PolishedMetal,
        Wood,
        CarbonFiber,
        Leather,
        StitchedLeather,
        Paper,
        Marble,
        Slate,
        Concrete,
        Plastic,
        MattePlastic,
        Soft,
        PressedSoft,
        Holographic,
    }

    /// <summary>
    /// The material behind a visual's content (<c>Nt.Material</c>, docs/MATERIALS.md): immutable, made on the UI thread,
    /// sent to the visual's resource with <see cref="Send"/> and drawn by <see cref="RenderWalker"/>.
    /// </summary>
    internal sealed class GlassState
    {
        private GlassState(Rect bounds, double cornerRadius, GlassStyle style)
        {
            Bounds = bounds;
            CornerRadius = cornerRadius;
            Style = style;
        }

        /// <summary>A pane that shows what is behind it. Its lengths are in the visual's units.</summary>
        /// <param name="bounds">The pane, in the visual's space.</param>
        /// <param name="cornerRadius">The radius of its corners.</param>
        /// <param name="blur">The blur of what is behind it.</param>
        /// <param name="refraction">How far its edge bends that.</param>
        /// <param name="edgeWidth">The width of that edge.</param>
        /// <param name="highlight">The strength of the light on the rim.</param>
        /// <param name="saturation">The saturation of what is behind it.</param>
        /// <param name="tint">The color over it.</param>
        /// <param name="measured">Gets how bright what is behind the pane is (0 to 1), on the composition thread, whenever that is drawn again; or null.</param>
        internal static GlassState Glass(Rect bounds, double cornerRadius, double blur, double refraction, double edgeWidth, double highlight, double saturation, System.Windows.Media.Color tint, Action<float> measured) =>
            new(bounds, cornerRadius, new GlassStyle
            {
                BlurRadius = (float)blur,
                Refraction = (float)refraction,
                EdgeWidth = (float)edgeWidth,
                Highlight = (float)highlight,
                Saturation = (float)saturation,
                Tint = Color.FromArgb(tint.A, tint.R, tint.G, tint.B),
            })
            {
                Measured = measured,
            };

        /// <summary>A plate nothing shows through, such as metal or wood.</summary>
        /// <param name="bounds">The plate, in the visual's space.</param>
        /// <param name="cornerRadius">The radius of its corners.</param>
        /// <param name="kind">What it is.</param>
        /// <param name="color">Its color; a transparent one for that of the material.</param>
        /// <param name="highlight">The strength of the light on it.</param>
        internal static GlassState Plate(Rect bounds, double cornerRadius, SurfaceKind kind, System.Windows.Media.Color color, double highlight)
        {
            SurfaceStyle surface = CreateSurface(kind, color);
            surface.Highlight = (float)highlight;
            return new(bounds, cornerRadius, new GlassStyle { Tint = surface.Color }) { Surface = surface };
        }

        /// <summary>Whether white text is easier to read on the plate than black text.</summary>
        internal static bool IsDarkPlate(SurfaceKind kind, System.Windows.Media.Color color) => CreateSurface(kind, color).IsDark;

        /// <summary>The tint of glass or acrylic between light (0) and dark (1).</summary>
        internal static System.Windows.Media.Color GetTint(GlassLook look, double darkness)
        {
            (GlassStyle light, GlassStyle dark) = look switch
            {
                GlassLook.Frosted => (GlassStyle.FrostedLight, GlassStyle.FrostedDark),
                GlassLook.Acrylic => (GlassStyle.AcrylicLight, GlassStyle.AcrylicDark),
                _ => (GlassStyle.Light, GlassStyle.Dark),
            };
            Color tint = GlassStyle.MixTint(light.Tint, dark.Tint, (float)darkness);
            return System.Windows.Media.Color.FromArgb(tint.A, tint.R, tint.G, tint.B);
        }

        /// <summary>Whether glass is dark over a picture of the brightness; a tint of its own (or a transparent one) counts.</summary>
        internal static bool IsDarkOver(float brightness, bool isDark, System.Windows.Media.Color tint) =>
            GlassStyle.IsDarkOver(brightness, isDark, Color.FromArgb(tint.A, tint.R, tint.G, tint.B));

        private static SurfaceStyle CreateSurface(SurfaceKind kind, System.Windows.Media.Color color)
        {
            SurfaceStyle style = kind switch
            {
                SurfaceKind.Metal => new MetalStyle(),
                SurfaceKind.PolishedMetal => new MetalStyle { Polished = true },
                SurfaceKind.Wood => new WoodStyle(),
                SurfaceKind.CarbonFiber => new CarbonFiberStyle(),
                SurfaceKind.Leather => new LeatherStyle(),
                SurfaceKind.StitchedLeather => new LeatherStyle { Stitched = true },
                SurfaceKind.Paper => new PaperStyle(),
                SurfaceKind.Marble => new StoneStyle(),
                SurfaceKind.Slate => new StoneStyle { Pattern = StonePattern.Slate },
                SurfaceKind.Concrete => new StoneStyle { Pattern = StonePattern.Concrete },
                SurfaceKind.Plastic => new PlasticStyle(),
                SurfaceKind.MattePlastic => new PlasticStyle { Matte = true },
                SurfaceKind.Soft => new SoftStyle(),
                SurfaceKind.PressedSoft => new SoftStyle { Pressed = true },
                _ => new HolographicStyle(),
            };
            if (color.A != 0)
            {
                style.Color = Color.FromArgb(255, color.R, color.G, color.B);
            }

            return style;
        }

        /// <summary>Gets how SDM draws a plate; null for glass.</summary>
        internal SurfaceStyle Surface { get; private init; }

        internal Rect Bounds { get; }

        internal double CornerRadius { get; }

        internal Action<float> Measured { get; private init; }

        /// <summary>How SDM draws the glass, in the visual's units.</summary>
        internal GlassStyle Style { get; }

        /// <summary>Gets what the glass draws and reads: the pane and what its shadow and blur reach around it.</summary>
        internal Rect Reach => Rect.Inflate(Bounds, Margin, Margin);

        internal double Margin => Surface?.Margin ?? Style.Margin;

        /// <summary>Gets the style with its lengths in device pixels.</summary>
        internal GlassStyle Scaled(float scale, bool shadow) => new()
        {
            BlurRadius = Style.BlurRadius * scale,
            EdgeWidth = Style.EdgeWidth * scale,
            Refraction = Style.Refraction * scale,
            Saturation = Style.Saturation,
            Highlight = Style.Highlight,
            Tint = Style.Tint,
            ShadowRadius = Style.ShadowRadius * scale,
            ShadowOffset = new(Style.ShadowOffset.X * scale, Style.ShadowOffset.Y * scale),
            ShadowColor = shadow ? Style.ShadowColor : Color.Empty,
        };

        /// <summary>The command that gives a visual's resource its glass (not one of milcore's).</summary>
        internal const MILCMD Command = (MILCMD)0x4e540001;

        [StructLayout(LayoutKind.Explicit, Pack = 1)]
        internal struct CommandData
        {
            [FieldOffset(0)] internal MILCMD Type;
            [FieldOffset(4)] internal DUCE.ResourceHandle Handle;
            [FieldOffset(8)] internal IntPtr State;
        }

        /// <summary>Gives the visual's resource the glass, or none (null).</summary>
        internal static unsafe void Send(DUCE.Channel channel, DUCE.ResourceHandle visual, GlassState state)
        {
            // The command carries a handle, which the resource frees.
            CommandData command;
            command.Type = Command;
            command.Handle = visual;
            command.State = state is null ? IntPtr.Zero : GCHandle.ToIntPtr(GCHandle.Alloc(state));
            channel.SendCommand((byte*)&command, sizeof(CommandData));
        }

        /// <summary>Gets the glass a command carries, once.</summary>
        internal static unsafe GlassState Receive(byte* command)
        {
            IntPtr pointer = ((CommandData*)command)->State;
            if (pointer == IntPtr.Zero)
            {
                return null;
            }

            GCHandle handle = GCHandle.FromIntPtr(pointer);
            var state = (GlassState)handle.Target;
            handle.Free();
            return state;
        }
    }
}
