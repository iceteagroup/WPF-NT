// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace WpfNt.Platform.Browser;

/// <summary>The calls into wpf-nt.js (registered by the page as the "wpf-nt" module) and the entry points it calls.</summary>
internal static partial class BrowserInterop
{
    internal const string Module = "wpf-nt";

    /// <summary>"jspi" when the loop can suspend (JavaScript Promise Integration and the runtime hooks), else "none".</summary>
    [JSImport("blockingMode", Module)]
    internal static partial string BlockingMode();

    /// <summary>Starts the loop: calls <see cref="Entry"/> (through WebAssembly.promising with JSPI) after the current task.</summary>
    [JSImport("startLoop", Module)]
    internal static partial void StartLoop();

    /// <summary>
    /// Arms a wait of at most <paramref name="milliseconds"/> (-1: until an event or a wake-up). Returns 1 when the
    /// caller must now call <see cref="Suspend"/>, the import that suspends the stack; 0 when events are pending or
    /// the stack cannot suspend here (then nothing waits).
    /// </summary>
    [JSImport("armWait", Module)]
    internal static partial int ArmWait(int milliseconds);

    /// <summary>
    /// Arms a zero-delay suspension (the page's timers, the runtime's thread pool and rendering get a turn): 1 when the
    /// caller must now call <see cref="Suspend"/>, 0 when the stack cannot suspend here.
    /// </summary>
    [JSImport("armYield", Module)]
    internal static partial int ArmYield();

    /// <summary>Whether the code runs on the loop's own stack, which can suspend (not in a callback run on top of it).</summary>
    [JSImport("canSuspend", Module)]
    internal static partial bool CanSuspend();

    /// <summary>How the loop suspends: 2 WPF NT's own import (a native build), 1 the import behind <c>Console.Clear()</c>, 0 not at all.</summary>
    [JSImport("waitKind", Module)]
    internal static partial int WaitKind();

    /// <summary>Records a startup mark (wpf-nt.js <c>mark</c>).</summary>
    [JSImport("mark", Module)]
    internal static partial void Mark(string name);

    // The wait linked into dotnet.native.wasm by native builds (native/wpfnt_browser.c): its import is the one wpf-nt.js
    // wraps with WebAssembly.Suspending. Builds without a native link have no such library and never call it.
    [DllImport("wpfnt_browser", EntryPoint = "wpfnt_wait")]
    private static extern void NativeWait();

    private static int s_waitKind = -1;

    /// <summary>
    /// Calls the suspending import after <see cref="ArmWait"/> or <see cref="ArmYield"/> returned 1: the WebAssembly
    /// stack is suspended until the armed wait's promise resolves. A native build calls WPF NT's own import; the
    /// runtime as it ships has none, and there the import behind <c>Console.Clear()</c> is the suspending one
    /// (docs/WASM.md).
    /// </summary>
    internal static void Suspend()
    {
        if (s_waitKind < 0)
        {
            s_waitKind = WaitKind();
        }

        if (s_waitKind == 2)
        {
            NativeWait();
        }
        else
        {
            Console.Clear();
        }
    }

    /// <summary>The names of the assemblies that are loaded after startup (the project's WpfNtBrowserLazyAssembly items).</summary>
    [JSImport("lazyAssemblies", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    internal static partial string[] LazyAssemblies();

    /// <summary>Downloads one of them (once); false when it cannot be downloaded.</summary>
    [JSImport("fetchAssembly", Module)]
    [return: JSMarshalAs<JSType.Promise<JSType.Boolean>>]
    internal static partial Task<bool> FetchAssembly(string name);

    /// <summary>The downloaded bytes of one of them; empty when it is not downloaded yet.</summary>
    [JSImport("assemblyData", Module)]
    internal static partial byte[] AssemblyData(string name);

    [JSImport("releaseAssembly", Module)]
    internal static partial void ReleaseAssembly(string name);

    /// <summary>Arms a suspension until the assembly is downloaded: 1 when the caller must now call <see cref="Suspend"/>, 0 when the stack cannot suspend here.</summary>
    [JSImport("armFetch", Module)]
    internal static partial int ArmFetch(string name);

    [JSImport("wakeup", Module)]
    internal static partial void Wakeup();

    [JSImport("fatal", Module)]
    internal static partial void Fatal(string text);

    [JSImport("traceEnabled", Module)]
    internal static partial bool TraceEnabled();

    [JSImport("log", Module)]
    internal static partial void Log(string text);

    [JSImport("eventCount", Module)]
    internal static partial int EventCount();

    /// <summary>The queued events, <see cref="BrowserPlatform.Slot"/> numbers each; clears the queue.</summary>
    [JSImport("takeEvents", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial double[] TakeEvents();

    /// <summary>The strings the events taken last refer to (text input, compositions, clipboard).</summary>
    [JSImport("takeTexts", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    internal static partial string[] TakeTexts();

    /// <summary>[width, height, devicePixelRatio, prefers dark (1/0), reduced motion (1/0)] of the page.</summary>
    [JSImport("screenInfo", Module)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial double[] ScreenInfo();

    [JSImport("createWindow", Module)]
    internal static partial void CreateWindow(int id, int kind, bool transparent, bool decorated, string title);

    /// <summary>Gives a floating top-level window its frame (title bar, shadow) or takes it away.</summary>
    [JSImport("setDecorated", Module)]
    internal static partial void SetDecorated(int id, bool decorated);

    /// <summary>The page's icon (the tab's), 32-bit RGBA pixels.</summary>
    [JSImport("setPageIcon", Module)]
    internal static partial void SetPageIcon(byte[] rgba, int width, int height);

    /// <summary>The application has ended: closes the tab where the browser allows it, else navigates to the exit URL or shows the end page.</summary>
    [JSImport("endApplication", Module)]
    internal static partial void EndApplication(string text, string exitUrl);

    [JSImport("destroyWindow", Module)]
    internal static partial void DestroyWindow(int id);

    /// <summary>Position and size in CSS pixels, the canvas size in device pixels.</summary>
    [JSImport("setBounds", Module)]
    internal static partial void SetBounds(int id, double x, double y, double width, double height, int surfaceWidth, int surfaceHeight);

    [JSImport("setVisible", Module)]
    internal static partial void SetVisible(int id, bool visible);

    [JSImport("setOpacity", Module)]
    internal static partial void SetOpacity(int id, double opacity);

    [JSImport("setZOrder", Module)]
    internal static partial void SetZOrder([JSMarshalAs<JSType.Array<JSType.Number>>] int[] ids);

    [JSImport("setTitle", Module)]
    internal static partial void SetTitle(int id, string title, bool page);

    [JSImport("setCursor", Module)]
    internal static partial void SetCursor(string css);

    /// <summary>Plays a system sound (a Win32 MessageBeep type) as a short WebAudio tone; false when the page cannot.</summary>
    [JSImport("playSystemSound", Module)]
    internal static partial bool PlaySystemSound(int sound);

    [JSImport("setCapture", Module)]
    internal static partial void SetCapture(bool capture);

    /// <summary>Puts a rectangle (x, y, w, h of a surface width x height) on the window's canvas: its RGBA pixels, w x h, at pointer in WebAssembly memory.</summary>
    [JSImport("present", Module)]
    internal static partial void Present(int id, int pointer, int width, int height, int x, int y, int w, int h);

    /// <summary>Where text is entered (CSS pixels of the page): the hidden textarea moves there and takes the focus.</summary>
    [JSImport("setTextInput", Module)]
    internal static partial void SetTextInput(double x, double y, double height);

    [JSImport("resetTextInput", Module)]
    internal static partial void ResetTextInput();

    /// <summary>What the finger now down is on: whether it takes text, and the keyboard's inputmode and enterkeyhint.</summary>
    [JSImport("setTouchTarget", Module)]
    internal static partial void SetTouchTarget(int id, bool editable, string mode, string hint);

    /// <summary>The invisible text field over the focused text box of window <paramref name="id"/> (TextMirror; values[0] 0: none).</summary>
    [JSImport("setTextMirror", Module)]
    internal static partial void SetTextMirror(int id, [JSMarshalAs<JSType.Array<JSType.Number>>] double[] values, string text, string fontFamily);

    /// <summary>The keyboard focus moved: whether the focused element takes text, and the soft keyboard it asks for.</summary>
    [JSImport("setKeyboard", Module)]
    internal static partial void SetKeyboard(bool editing, string mode, string hint, string capitalize);

    /// <summary>Whether the page detected a touch-first device (a coarse primary pointer that cannot hover, or a mobile browser).</summary>
    [JSImport("touchUi", Module)]
    internal static partial bool TouchUi();

    [JSImport("clipboardWriteText", Module)]
    internal static partial void ClipboardWriteText(string text);

    /// <summary>Reads the system clipboard (the browser may ask the user), then queues a clipboard event with its text (empty when refused).</summary>
    [JSImport("clipboardRefresh", Module)]
    internal static partial void ClipboardRefresh();

    [JSImport("fetchFiles", Module)]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    internal static partial Task<int> FetchFiles([JSMarshalAs<JSType.Array<JSType.String>>] string[] urls);

    // The page (WpfNt.Web.Browser, BrowserPage).

    /// <summary>What the browser says about itself and the page, as JSON: {ua, url, ref, os, langs, tz, mobile, caps}.</summary>
    [JSImport("browserInfo", Module)]
    internal static partial string BrowserInfo();

    // Web views: iframes in the window's element (WpfNt.Platform.Web.PageFrameWebEngine).

    [JSImport("webviewCreate", Module)]
    internal static partial void WebViewCreate(int windowId, int id);

    [JSImport("webviewDestroy", Module)]
    internal static partial void WebViewDestroy(int id);

    [JSImport("webviewBounds", Module)]
    internal static partial void WebViewBounds(int id, double x, double y, double width, double height);

    [JSImport("webviewVisible", Module)]
    internal static partial void WebViewVisible(int id, bool visible);

    [JSImport("webviewFocus", Module)]
    internal static partial void WebViewFocus(int id);

    [JSImport("webviewNavigate", Module)]
    internal static partial void WebViewNavigate(int id, string url);

    [JSImport("webviewHtml", Module)]
    internal static partial void WebViewHtml(int id, string html);

    [JSImport("webviewStop", Module)]
    internal static partial void WebViewStop(int id);

    [JSImport("webviewEval", Module)]
    internal static partial void WebViewEval(int id, int request, string script);

    [JSImport("webviewScripts", Module)]
    internal static partial void WebViewScripts(int id, [JSMarshalAs<JSType.Array<JSType.String>>] string[] scripts);

    [JSImport("webviewPost", Module)]
    internal static partial void WebViewPost(int id, string json);

    /// <summary>Runs a script in the page's global scope: {"ok": true, "v": its value as JSON or null} or {"ok": false, "e": why}.</summary>
    [JSImport("evalScript", Module)]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static partial Task<string> EvalScript(string script);

    [JSImport("storageGet", Module)]
    internal static partial string? StorageGet(string key);

    [JSImport("storageSet", Module)]
    internal static partial void StorageSet(string key, string? value);

    /// <summary>The application's keys in localStorage, as a JSON array.</summary>
    [JSImport("storageKeys", Module)]
    internal static partial string StorageKeys();

    [JSImport("fileData", Module)]
    internal static partial byte[] FileData(int index);

    [JSImport("filesDone", Module)]
    internal static partial void FilesDone();

    /// <summary>Whether the file picker may open now (the user's action that asked for it is still active).</summary>
    [JSImport("canPickFiles", Module)]
    internal static partial bool CanPickFiles();

    /// <summary>The browser's file picker: the number of files picked (0: canceled).</summary>
    [JSImport("pickFiles", Module)]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    internal static partial Task<int> PickFiles(string accept, bool multiple);

    [JSImport("pickedName", Module)]
    internal static partial string PickedName(int index);

    [JSImport("pickedData", Module)]
    internal static partial byte[] PickedData(int index);

    [JSImport("pickedDone", Module)]
    internal static partial void PickedDone();

    /// <summary>Whether the browser has a save picker (the File System Access API) and may open it now.</summary>
    [JSImport("canPickSaveFile", Module)]
    internal static partial bool CanPickSaveFile();

    /// <summary>The browser's save picker: "handle id|file name", or empty when canceled.</summary>
    [JSImport("pickSaveFile", Module)]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static partial Task<string> PickSaveFile(string suggestedName, string description, string extensions);

    [JSImport("writeSaveFile", Module)]
    internal static partial void WriteSaveFile(int handle, byte[] data);

    [JSImport("download", Module)]
    internal static partial void Download(string name, byte[] data, string contentType);

    [JSImport("openUri", Module)]
    internal static partial void OpenUri(string uri);

    [JSImport("accessibilityStart", Module)]
    internal static partial bool AccessibilityStart(int mode);

    /// <summary>The elements of a window that changed (<see cref="AriaDocument"/>).</summary>
    [JSImport("accessibilityUpdate", Module)]
    internal static partial void AccessibilityUpdate(int id, string changes);

    [JSImport("accessibilityRemove", Module)]
    internal static partial void AccessibilityRemove(int id);

    [JSImport("accessibilityFocus", Module)]
    internal static partial void AccessibilityFocus(int id, int node);

    [JSImport("accessibilityBlocked", Module)]
    internal static partial void AccessibilityBlocked(int id, bool blocked);

    [JSImport("accessibilityAnnounce", Module)]
    internal static partial void AccessibilityAnnounce(string text, bool assertive);

    [JSImport("now", Module)]
    internal static partial double Now();

    /// <summary>The loop's entry point: runs the application's Main inside the loop (see <see cref="BrowserApplication"/>).</summary>
    [JSExport]
    internal static void Entry() => BrowserApplication.Enter();

    /// <summary>
    /// One pass of the dispatcher, called by the page for each event, wake-up and due timer where the loop cannot
    /// suspend. Returns the milliseconds until the next pass is needed (0: at once, -1: on the next event).
    /// </summary>
    [JSExport]
    internal static int Pump() => BrowserApplication.Pump();

    /// <summary>
    /// The page is being closed or left (beforeunload): raises <c>Window.Closing</c> on the main window. True when a
    /// handler canceled: the browser then asks the user whether to leave.
    /// </summary>
    [JSExport]
    internal static bool BeforeUnload() => BrowserApplication.BeforeUnload();
}
