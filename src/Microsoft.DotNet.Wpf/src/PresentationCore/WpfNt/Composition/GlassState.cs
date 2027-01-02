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
    /// The glass behind a visual's content (<c>Glass.Material</c>, docs/MODERN.md): immutable, made on the UI thread,
    /// sent to the visual's resource with <see cref="Send"/> and drawn by <see cref="RenderWalker"/>.
    /// </summary>
    internal sealed class GlassState
    {
        /// <param name="bounds">The pane, in the visual's space.</param>
        /// <param name="cornerRadius">The radius of its corners.</param>
        /// <param name="sheet">Whether it is the thicker, more blurred glass of sheets and dialogs.</param>
        /// <param name="darkness">0 for light glass (dark content) to 1 for dark glass (white content).</param>
        /// <param name="measured">Gets how bright what is behind the pane is (0 to 1), on the composition thread, whenever that is drawn again; or null.</param>
        internal GlassState(Rect bounds, double cornerRadius, bool sheet, double darkness, Action<float> measured)
        {
            Bounds = bounds;
            CornerRadius = cornerRadius;
            Measured = measured;
            Style = StyleOf(sheet, (float)darkness);
        }

        internal Rect Bounds { get; }

        internal double CornerRadius { get; }

        internal Action<float> Measured { get; }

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

        // The looks of MAUI-NT's glass (MauiNt.Sdm/SdmPlatform.cs), so that both toolkits show the same.
        private static GlassStyle StyleOf(bool sheet, float darkness)
        {
            GlassStyle style = GlassStyle.Light;
            if (sheet)
            {
                style.BlurRadius = 12;
            }

            Color light = sheet ? Color.FromArgb(188, 250, 251, 255) : style.Tint;
            Color dark = sheet ? Color.FromArgb(178, 36, 38, 46) : GlassStyle.Dark.Tint;
            float t = Math.Clamp(darkness, 0, 1);
            int Mix(int a, int b) => (int)MathF.Round(a + ((b - a) * t));
            style.Tint = Color.FromArgb(Mix(light.A, dark.A), Mix(light.R, dark.R), Mix(light.G, dark.G), Mix(light.B, dark.B));
            return style;
        }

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
