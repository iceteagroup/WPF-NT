// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Media;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// What the glass in a frame needs to draw what is behind it (<see cref="RenderWalker"/>): the tree and how the frame
    /// draws it, and the finished panes, which the bands and dirty rectangles of the frame share.
    /// </summary>
    internal sealed class GlassScene
    {
        private readonly ConcurrentDictionary<VisualResource, Lazy<GlassPicture>> _pictures = new();

        internal GlassScene(VisualResource root, int width, int height, uint clear)
        {
            Root = root;
            Width = width;
            Height = height;
            Clear = clear;
        }

        internal VisualResource Root { get; }

        internal int Width { get; }

        internal int Height { get; }

        /// <summary>Gets the premultiplied colour under the tree.</summary>
        internal uint Clear { get; }

        /// <summary>
        /// Gets or sets whether these are the window's frames: a pane whose background did not change since the last
        /// frame (<see cref="DirtyRegions"/>) is taken from it, and the glass hears how bright its background is.
        /// </summary>
        internal bool IsWindow { get; init; }

        /// <summary>Gets a pane; the first thread that asks draws it.</summary>
        internal GlassPicture Get(VisualResource visual, Func<GlassPicture> draw) =>
            _pictures.GetOrAdd(visual, _ => new Lazy<GlassPicture>(draw, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    /// <summary>A finished pane with its shadow, at its place in the window.</summary>
    internal sealed record GlassPicture(Layer Layer, GlassState State, System.Drawing.Rectangle Pane);
}
