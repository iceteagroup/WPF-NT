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

        /// <summary>A layer on a surface that the GPU holds: it is there too, and its pixels are in memory only when something reads them.</summary>
        private Layer(int x, int y, RenderSurface surface)
        {
            X = x;
            Y = y;
            Width = surface.Width;
            Height = surface.Height;
            Surface = surface;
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
        /// <param name="gpu">Whether the surface it is for is on the GPU (<see cref="RenderSurface.OnGpu"/>).</param>
        internal static Layer Rent(int x, int y, int width, int height, bool gpu = false)
        {
            if (gpu)
            {
                return new Layer(x, y, new RenderSurface(width, height));
            }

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
            if (Pixels is null)
            {
                Surface.Release();
                return;
            }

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

        /// <summary>Gets the pinned memory of the layer, or null of one that may be on the GPU.</summary>
        internal byte[] Pixels { get; }

        internal RenderSurface Surface { get; private set; }

        internal Span<uint> Texels => Pixels is null ? Surface.Texels : MemoryMarshal.Cast<byte, uint>(Pixels.AsSpan());

        /// <summary>Puts a shadow of the layer under it, on the GPU; false when the layer is not there (nothing changed).</summary>
        /// <param name="deviation">The standard deviation of the blur.</param>
        /// <param name="color">The premultiplied color.</param>
        internal bool TryAddShadow(float deviation, int dx, int dy, uint color)
        {
            if (!Surface.OnGpu)
            {
                return false;
            }

            var shadow = new RenderSurface(Width, Height);
            shadow.FillPolygon(Composition.DirtyRegions.Polygon(new System.Drawing.Rectangle(dx, dy, Width, Height)), new LayerPaint(this, 1, dx, dy), antialias: false);
            if (!shadow.TryBlur(deviation, color))
            {
                shadow.Release();
                return false;
            }

            shadow.FillPolygon(Composition.DirtyRegions.Polygon(new System.Drawing.Rectangle(0, 0, Width, Height)), new LayerPaint(this, 1, 0, 0), antialias: false);
            Surface.Release();
            Surface = shadow;
            return true;
        }

        /// <summary>Multiplies every texel by the alpha of the corresponding texel of <paramref name="mask"/>.</summary>
        internal void MultiplyByAlpha(Layer mask)
        {
            if (Pixels is null)
            {
                if (!Surface.TryKeepInside(mask.Surface))
                {
                    Span<uint> texels = Texels, maskTexels = mask.Texels;
                    for (int i = 0; i < texels.Length; i++)
                    {
                        texels[i] = Scale(texels[i], (maskTexels[i] >> 24) + (maskTexels[i] >> 31));
                    }
                }

                return;
            }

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
    internal sealed class LayerPaint : ICopyPaintSource
    {
        private readonly Layer _layer;
        private readonly int _x;
        private readonly int _y;
        private readonly uint _alpha;

        internal LayerPaint(Layer layer, double opacity)
            : this(layer, opacity, layer.X, layer.Y)
        {
        }

        internal LayerPaint(Layer layer, double opacity, int x, int y)
        {
            _layer = layer;
            _x = x;
            _y = y;
            _alpha = (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 256);
        }

        public bool IsOpaque => false;

        public bool TryGetSource(out System.Drawing.Engine.Pixels.PixelBuffer source, out int dx, out int dy)
        {
            (source, dx, dy) = (_layer.Surface.Buffer, _x, _y);
            return _alpha >= 256;
        }

        public bool TryGetScaled(out System.Drawing.Engine.Pixels.PixelBuffer source, out int dx, out int dy, out System.Numerics.Vector4 factors, out bool ofAlpha)
        {
            (source, dx, dy, factors, ofAlpha) = (_layer.Surface.Buffer, _x, _y, new System.Numerics.Vector4(_alpha / 256f), false);
            return true;
        }

        public void GetSpan(int x, int y, Span<uint> destination)
        {
            int ly = y - _y;
            if (ly < 0 || ly >= _layer.Height)
            {
                destination.Clear();
                return;
            }

            ReadOnlySpan<uint> row = _layer.Texels.Slice(ly * _layer.Width, _layer.Width);
            for (int i = 0; i < destination.Length; i++)
            {
                int lx = x + i - _x;
                destination[i] = (uint)lx < (uint)_layer.Width ? Layer.Scale(row[lx], _alpha) : 0;
            }
        }
    }
}
