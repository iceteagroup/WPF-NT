// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The calls of the backend into its page (client/wpf-nt.js in the browser), through <see cref="RemoteHost"/>: those
/// without a result are sent to the page by the name of their JavaScript function; the others (the screen, the queued
/// events, the files, the pixels, the wait) are answered by the host. The names and arguments are those of the browser
/// backend's interop (WpfNt.Platform.Browser), whose platform classes this backend started from.
/// </summary>
internal static class RemoteInterop
{
    /// <summary>The connection to the page (set when the platform starts).</summary>
    internal static RemoteHost? Remote { get; set; }

    private static RemoteHost Host => Remote ?? throw new InvalidOperationException("WPF NT: the remote backend has not started.");

    internal static void Wakeup() => Host.Wakeup();

    /// <summary>A call of the page's script by name (the web views' <c>webview*</c> functions).</summary>
    internal static void Call(string function, object?[] arguments) => Host.Call(function, arguments);

    internal static bool HasEvents => Host.HasEvents;

    internal static double[] TakeEvents() => Host.TakeEvents();

    internal static string[] TakeTexts() => Host.TakeTexts();

    /// <summary>[width, height, devicePixelRatio, prefers dark (1/0), reduced motion (1/0), touch-first (1/0)] of the page.</summary>
    internal static double[] ScreenInfo() => Host.ScreenInfo();

    internal static void CreateWindow(int id, int kind, bool transparent, bool decorated, string title) => Host.Call("createWindow", id, kind, transparent, decorated, title);

    internal static void SetDecorated(int id, bool decorated) => Host.Call("setDecorated", id, decorated);

    internal static void SetPageIcon(byte[] rgba, int width, int height) => Host.Call("setPageIcon", rgba, width, height);

    internal static void EndApplication(string text, string exitUrl) => Host.Call("endApplication", text, exitUrl);

    internal static void DestroyWindow(int id) => Host.Call("destroyWindow", id);

    /// <summary>Position and size in CSS pixels, the canvas size in device pixels.</summary>
    internal static void SetBounds(int id, double x, double y, double width, double height, int surfaceWidth, int surfaceHeight) =>
        Host.Call("setBounds", id, x, y, width, height, surfaceWidth, surfaceHeight);

    internal static void SetVisible(int id, bool visible) => Host.Call("setVisible", id, visible);

    internal static void SetOpacity(int id, double opacity) => Host.Call("setOpacity", id, opacity);

    internal static void SetZOrder(int[] ids) => Host.Call("setZOrder", ids);

    internal static void SetTitle(int id, string title, bool page) => Host.Call("setTitle", id, title, page);

    internal static void SetCursor(string css) => Host.Call("setCursor", css);

    /// <summary>The changed tiles of a window's frame (premultiplied BGRA), sent as a frame (<see cref="RemoteFrames"/>).</summary>
    /// <remarks>With the window's scroll regions as of these pixels and the input they show (docs/REMOTE.md, "Local scrolling"; null: unchanged).</remarks>
    internal static void Present(int id, int width, int height, System.Drawing.Rectangle tiles, nint pixels, int stride, bool transparent, RemoteFrames.ScrollRegion[]? regions = null, long applied = 0) =>
        Host.Present(id, width, height, tiles, pixels, stride, transparent, regions, applied);

    /// <summary>Where text is entered (CSS pixels of the page): the hidden textarea moves there.</summary>
    internal static void SetTextInput(double x, double y, double height) => Host.Call("setTextInput", x, y, height);

    internal static void ResetTextInput() => Host.Call("resetTextInput");

    internal static void SetTouchTarget(int id, bool editable, string mode, string hint) => Host.Call("setTouchTarget", id, editable, mode, hint);

    /// <remarks><paramref name="touchUps"/>: the touch ups applied so far (the page ignores a close decided before it saw the tap that opened the keyboard).</remarks>
    /// <summary>The invisible text field over the focused text box of window <paramref name="id"/> (TextMirror; values[0] 0: none).</summary>
    internal static void SetTextMirror(int id, double[] values, string text, string fontFamily) => Host.Call("setTextMirror", id, values, text, fontFamily);

    internal static void SetKeyboard(bool editing, string mode, string hint, string capitalize, int touchUps) => Host.Call("setKeyboard", editing, mode, hint, capitalize, touchUps);

    /// <summary>Where a tap opens the soft keyboard in window <paramref name="id"/>: x, y, width, height (CSS pixels of its canvas) and inputmode, enterkeyhint each.</summary>
    internal static void SetTextAreas(int id, int[] rects, string[] modes) => Host.Call("setTextAreas", id, rects, modes);

    internal static void ClipboardWriteText(string text) => Host.Call("clipboardWriteText", text);

    internal static string FileName(int index) => Host.FileName(index);

    internal static byte[] FileData(int index) => Host.FileData(index);

    internal static long FileSize(int index) => Host.FileSize(index);

    internal static void FilesDone() => Host.FilesDone();

    /// <summary>The most the page may upload at once, in bytes.</summary>
    internal static long MaxUpload => Host.MaxUpload;

    /// <summary>A short message in the page's status line (a refused upload), shown for a few seconds.</summary>
    internal static void Notice(string text) => Host.Call("notice", text);

    /// <summary>What the element under a drag accepts (copy, move, link, none): the browser's drop cursor.</summary>
    internal static void SetDropEffect(string effect) => Host.Call("setDropEffect", effect);

    internal static void PickFiles(int request, string accept, bool multiple) => Host.Call("pickFiles", request, accept, multiple);

    internal static void Download(string name, byte[] data, string contentType) => Host.Call("download", name, data, contentType);

    internal static void OpenUri(string uri) => Host.Call("openUri", uri);

    /// <summary>Plays a system sound (a Win32 MessageBeep type) in the page: a short WebAudio tone (wpf-nt.js <c>playSystemSound</c>).</summary>
    internal static void PlaySystemSound(int sound) => Host.Call("playSystemSound", sound);

    /// <summary>Waits for an event, a wakeup or the timeout (-1: none).</summary>
    internal static void Wait(int milliseconds) => Host.Wait(milliseconds);
}
