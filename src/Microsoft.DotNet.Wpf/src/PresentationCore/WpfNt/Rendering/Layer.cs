// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing.Engine.Paint;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// An offscreen premultiplied layer covering a rectangle of device pixels (opacity masks, effects): content is
    /// rendered into it, processed, then composited back through <see cref="LayerPaint"/>.
    /// </summary>
    internal sealed class Layer
    {
        internal Layer(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Pixels = GC.AllocateArray<byte>(checked(width * height * 4), pinned: true);
            Surface = new RenderSurface(Pixels, width, height, width * 4);
        }

        /// <summary>The layers released for reuse, by size (an element's layer has the same size frame after frame).</summary>
        private static readonly System.Collections.Generic.Dictionary<(int Width, int Height), System.Collections.Generic.Stack<Layer>> s_pool = new();
        private static readonly System.Collections.Generic.LinkedList<Layer> s_order = new();
        private static long s_pooledBytes;

        /// <summary>The most bytes of released layers kept for reuse.</summary>
        private const long MaxPooledBytes = 64L * 1024 * 1024;

        private System.Collections.Generic.LinkedListNode<Layer> _node;

        /// <summary>
        /// Gets a cleared layer, reusing a released one of the same size (its pixels, surface and rasterizer buffers):
        /// the layers of effects, opacity masks and group opacity are made again every frame. Release it with
        /// <see cref="Release"/> when it is composited.
        /// </summary>
        internal static Layer Rent(int x, int y, int width, int height)
        {
            lock (s_pool)
            {
                if (s_pool.TryGetValue((width, height), out System.Collections.Generic.Stack<Layer> stack) && stack.Count > 0)
                {
                    Layer layer = stack.Pop();
                    s_order.Remove(layer._node);
                    layer._node = null;
                    s_pooledBytes -= layer.Pixels.LongLength;
                    layer.X = x;
                    layer.Y = y;
                    layer.Surface.Clip = null;
                    Array.Clear(layer.Pixels);
                    return layer;
                }
            }

            return new Layer(x, y, width, height);
        }

        /// <summary>Returns a layer from <see cref="Rent"/> for reuse; it must not be used afterwards.</summary>
        internal void Release()
        {
            if (Pixels.LongLength > MaxPooledBytes / 4)
            {
                return;
            }

            lock (s_pool)
            {
                if (_node is not null)
                {
                    return;
                }

                if (!s_pool.TryGetValue((Width, Height), out System.Collections.Generic.Stack<Layer> stack))
                {
                    s_pool[(Width, Height)] = stack = new System.Collections.Generic.Stack<Layer>();
                }

                stack.Push(this);
                _node = s_order.AddLast(this);
                s_pooledBytes += Pixels.LongLength;

                // The least recently released go first.
                while (s_pooledBytes > MaxPooledBytes && s_order.First is { } oldest)
                {
                    Layer dropped = oldest.Value;
                    s_order.RemoveFirst();
                    dropped._node = null;
                    s_pooledBytes -= dropped.Pixels.LongLength;
                    System.Collections.Generic.Stack<Layer> bucket = s_pool[(dropped.Width, dropped.Height)];
                    var kept = new System.Collections.Generic.Stack<Layer>();
                    foreach (Layer item in bucket)
                    {
                        if (!ReferenceEquals(item, dropped))
                        {
                            kept.Push(item);
                        }
                    }

                    s_pool[(dropped.Width, dropped.Height)] = kept;
                }
            }
        }

        internal int X { get; private set; }

        internal int Y { get; private set; }

        internal int Width { get; }

        internal int Height { get; }

        internal byte[] Pixels { get; }

        internal RenderSurface Surface { get; }

        internal Span<uint> Texels => MemoryMarshal.Cast<byte, uint>(Pixels.AsSpan());

        /// <summary>Multiplies every texel by the alpha of the corresponding texel of <paramref name="mask"/>.</summary>
        internal void MultiplyByAlpha(Layer mask)
        {
            byte[] pixels = Pixels, maskPixels = mask.Pixels;
            Parallel.For(0, Height, y =>
            {
                Span<uint> row = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan(y * Width * 4, Width * 4));
                ReadOnlySpan<uint> maskRow = MemoryMarshal.Cast<byte, uint>(maskPixels.AsSpan(y * Width * 4, Width * 4));
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = Scale(row[x], (maskRow[x] >> 24) + ((maskRow[x] >> 31) & 1));
                }
            });
        }

        /// <summary>Scales a premultiplied color by alpha / 256.</summary>
        internal static uint Scale(uint c, uint alpha)
        {
            if (alpha >= 256)
            {
                return c;
            }

            uint rb = (((c & 0x00FF00FF) * alpha) >> 8) & 0x00FF00FF;
            uint ag = (((c >> 8) & 0x00FF00FF) * alpha) & 0xFF00FF00;
            return ag | rb;
        }
    }

    /// <summary>Paints a layer at its device position with an opacity (transparent outside the layer).</summary>
    internal sealed class LayerPaint : IPaintSource
    {
        private readonly Layer _layer;
        private readonly uint _alpha;

        internal LayerPaint(Layer layer, double opacity)
        {
            _layer = layer;
            _alpha = (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 256);
        }

        public bool IsOpaque => false;

        public void GetSpan(int x, int y, Span<uint> destination)
        {
            int ly = y - _layer.Y;
            if (ly < 0 || ly >= _layer.Height)
            {
                destination.Clear();
                return;
            }

            ReadOnlySpan<uint> row = _layer.Texels.Slice(ly * _layer.Width, _layer.Width);
            for (int i = 0; i < destination.Length; i++)
            {
                int lx = x + i - _layer.X;
                destination[i] = (uint)lx < (uint)_layer.Width ? Layer.Scale(row[lx], _alpha) : 0;
            }
        }
    }
}
