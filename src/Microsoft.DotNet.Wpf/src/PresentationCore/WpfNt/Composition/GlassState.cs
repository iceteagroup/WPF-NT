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

        /// <summary>A plate of metal.</summary>
        internal static GlassState Metal(Rect bounds, double cornerRadius, System.Windows.Media.Color color, bool polished, double highlight) =>
            new(bounds, cornerRadius, new GlassStyle { Tint = Color.FromArgb(255, color.R, color.G, color.B), BlurRadius = 0, ShadowRadius = MetalPainter.Margin / 3 })
            {
                IsMetal = true,
                IsPolished = polished,
                MetalHighlight = (float)highlight,
            };

        internal static bool IsDarkMetal(System.Windows.Media.Color color) => MetalPainter.IsDark(Color.FromArgb(255, color.R, color.G, color.B));

        /// <summary>Gets whether it is metal, of the color of <see cref="Style"/>'s tint, and not glass.</summary>
        internal bool IsMetal { get; private init; }

        internal bool IsPolished { get; private init; }

        internal float MetalHighlight { get; private init; }

        internal Rect Bounds { get; }

        internal double CornerRadius { get; }

        internal Action<float> Measured { get; private init; }

        /// <summary>How SDM draws the glass, in the visual's units.</summary>
        internal GlassStyle Style { get; }

        /// <summary>Gets what the glass draws and reads: the pane and what its shadow and blur reach around it.</summary>
        internal Rect Reach => Rect.Inflate(Bounds, Style.Margin, Style.Margin);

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
