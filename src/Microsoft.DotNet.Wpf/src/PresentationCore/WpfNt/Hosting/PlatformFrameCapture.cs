// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using MS.Internal.WpfNt.Composition.Resources;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// What the platform windows show, for pictures of them on every backend, with or without a display (the MCP agent's
    /// screenshots and the scripts' <c>shot</c>, docs/MCP.md): the frame each window's composition target rendered and
    /// presented, read back from its back buffer.
    /// </summary>
    internal static class PlatformFrameCapture
    {
        /// <summary>The shown platform sources (top-level windows and popups), bottom first: the last is on top.</summary>
        internal static List<PlatformPresentationSource> ShownSources() => PlatformPresentationSource.ShownSources();

        /// <summary>
        /// Copies the frame <paramref name="source"/>'s window presented last: premultiplied BGRA, 4 bytes per pixel, rows
        /// without padding, in device pixels. False when the window has not presented anything (hidden, minimized, or not
        /// yet shown). It renders nothing: a render pass would raise the application's events (CompositionTarget.Rendering,
        /// LayoutUpdated); callers wait until the renderer is idle first. On the source's thread.
        /// </summary>
        internal static bool TryCapture(PlatformPresentationSource source, out byte[] pixels, out int width, out int height)
        {
            pixels = null;
            width = height = 0;
            if (source is null || source.IsDisposed || source.Window is not { } window)
            {
                return false;
            }

            return WindowRenderTargetResource.TryCopyFrame(window.Surface, out pixels, out width, out height);
        }
    }
}
