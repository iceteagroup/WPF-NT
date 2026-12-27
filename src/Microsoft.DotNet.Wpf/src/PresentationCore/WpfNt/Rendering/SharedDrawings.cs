// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Threading;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// What the bands of a frame drawn on several threads draw once for all of them: the layers of blurs and shadows, which
    /// each band would blur whole again, and, while the GPU package is on (<see cref="Acceleration"/>), rotated images. The
    /// GPU does one operation at a time, so bands that each did the same one would wait for the slowest CPU.
    /// </summary>
    internal sealed class SharedDrawings : IDisposable
    {
        private readonly ConcurrentDictionary<object, Lazy<Layer>> _layers = new();
        private readonly ConcurrentDictionary<object, Lazy<uint[]>> _images = new();

        /// <param name="area">The device pixels the bands draw together.</param>
        internal SharedDrawings(Rectangle area)
        {
            Area = area;
        }

        /// <summary>Gets the device pixels the bands draw together.</summary>
        internal Rectangle Area { get; }

        /// <summary>
        /// Returns the finished layer of a visual (null: nothing visible); the first band that asks draws it, the others wait. The layer is released
        /// with this object.
        /// </summary>
        internal Layer GetLayer(object visual, Func<Layer> draw) => _layers.GetOrAdd(visual, _ => new Lazy<Layer>(draw, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        /// <summary>Returns the pixels of an image drawn with a mapping, sampled by the first band that asks.</summary>
        internal uint[] GetImage(object key, Func<uint[]> draw) => _images.GetOrAdd(key, _ => new Lazy<uint[]>(draw, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        /// <summary>Releases the layers: no band draws any more.</summary>
        public void Dispose()
        {
            foreach (Lazy<Layer> layer in _layers.Values)
            {
                if (layer.IsValueCreated)
                {
                    layer.Value?.Release();
                }
            }
        }
    }
}
