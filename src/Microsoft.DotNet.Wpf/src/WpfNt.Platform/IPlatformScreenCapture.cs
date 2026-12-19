// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform;

/// <summary>
/// Reads the screen back, as the display shows it (other applications' windows, the window manager's frames and
/// shadows included): implemented by platforms that can (X11). Optional: pictures of WPF NT's windows come from the
/// frames WPF NT rendered on every platform; this is what the MCP agent's <c>screenshot</c> uses with
/// <c>source: screen</c> (docs/MCP.md).
/// </summary>
public interface IPlatformScreenCapture
{
    /// <summary>
    /// Copies an area of the screen (device pixels of the virtual desktop) as BGRA, 4 bytes per pixel with opaque alpha,
    /// rows without padding. False when the area cannot be read. Any thread.
    /// </summary>
    bool TryCaptureScreen(PixelRect area, out byte[]? pixels);
}
