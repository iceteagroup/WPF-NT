// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Threading;

namespace WpfNt.Platform;

/// <summary>
/// A platform backend: the services WPF needs from the operating system (windowing, input, the message loop, ...).
/// </summary>
/// <remarks>
/// The interface grows as subsystems move onto the platform layer (docs/PLAN.md, section 7.1).
/// </remarks>
public interface IPlatform
{
    /// <summary>Short name of the platform, such as "Headless" or "X11".</summary>
    string Name { get; }

    /// <summary>Creates the message loop for a dispatcher running on the calling thread.</summary>
    /// <param name="client">Receives the loop's notifications. Called on the dispatcher thread only.</param>
    IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client);

    /// <summary>Gets the user and system settings.</summary>
    ISystemSettings SystemSettings { get; }

    /// <summary>Gets the screens.</summary>
    IScreens Screens { get; }

    /// <summary>Gets the directories with the system's fonts; the main system directory first.</summary>
    /// <summary>Gets the windowing services, or null when the platform has no windows (headless).</summary>
    Windowing.IWindowingPlatform? Windowing => null;

    System.Collections.Generic.IReadOnlyList<string> FontDirectories => WpfNt.Platform.FontDirectories.Default;

    /// <summary>
    /// Gets the system clipboard, or null when the platform has none (WPF NT then keeps the clipboard in the process).
    /// </summary>
    IPlatformClipboard? Clipboard => null;

    /// <summary>
    /// Gets the primary selection (X11: text selected in a text box, pasted with the middle mouse button), or null when
    /// the platform has none.
    /// </summary>
    IPlatformPrimarySelection? PrimarySelection => null;

    /// <summary>
    /// Gets the platform's media backend, or null to use the operating system's default (Media Foundation on Windows,
    /// GStreamer on Linux, AVFoundation on Apple platforms; see <see cref="Media.PlatformMedia"/>).
    /// </summary>
    global::WpfNt.Platform.Media.IPlatformMedia? Media => null;

    /// <summary>
    /// Gets the platform's web engine (WPF NT's WebView2, docs/WEBVIEW.md), or null to use the operating system's
    /// default (WebKitGTK on Linux; see <see cref="Web.PlatformWeb"/>).
    /// </summary>
    global::WpfNt.Platform.Web.IPlatformWebEngine? Web => null;

    /// <summary>
    /// Gets the system's message box and file dialogs, or null for the default: the XDG desktop portal's file chooser
    /// on Linux and the BSDs (<see cref="global::WpfNt.Platform.Dialogs.PortalDialogs"/>), and WPF NT's own dialogs drawn by WPF for what the
    /// platform cannot show (see <see cref="global::WpfNt.Platform.Dialogs.IPlatformDialogs"/>).
    /// </summary>
    global::WpfNt.Platform.Dialogs.IPlatformDialogs? Dialogs => null;

    /// <summary>
    /// Gets the web page the application is shown in (<see cref="global::WpfNt.Web.Browser"/>): the browser backend
    /// (WebAssembly) and the remote backend implement it; null elsewhere.
    /// </summary>
    IPlatformBrowser? Browser => null;

    /// <summary>
    /// Gets the native device features (mobile platforms: pickers, permissions, location, notifications...), or null
    /// (the default): <c>WpfNt.Devices.Device</c> then reports its modules as unsupported or uses desktop fallbacks. A
    /// platform with a web page (<see cref="Browser"/>) and no device of its own gets the page's
    /// (<see cref="PlatformServices.Device"/>). See <see cref="IPlatformDevice"/>.
    /// </summary>
    IPlatformDevice? Device => null;

    /// <summary>
    /// Gets the location of a desktop platform (Windows: the Windows location service; macOS: Core Location), for
    /// <c>WpfNt.Devices.Device.Geolocation</c> where the platform has no <see cref="Device"/> (a device's own location
    /// wins). See <see cref="PlatformServices.Geolocation"/>.
    /// </summary>
    IPlatformGeolocation? Geolocation => null;

    /// <summary>
    /// Gets whether the calling thread can block in a message loop: <c>Dispatcher.Run</c>, <c>Dispatcher.PushFrame</c>,
    /// <c>Window.ShowDialog</c>, <c>MessageBox.Show</c>, <c>DragDrop.DoDragDrop</c> and the common dialogs'
    /// <c>ShowDialog</c>. True everywhere (the default) except in a web page whose browser has no JavaScript Promise
    /// Integration (docs/WASM.md): there those methods throw <see cref="System.PlatformNotSupportedException"/> and an
    /// application uses their asynchronous forms (<c>RunAsync</c>, <c>PushFrameAsync</c>, <c>ShowDialogAsync</c>,
    /// <c>MessageBox.ShowAsync</c>, <c>DoDragDropAsync</c>), which work on every platform.
    /// </summary>
    bool BlockingCallsSupported => true;

    /// <summary>
    /// Gets whether a dispatcher's outermost frame may run although <see cref="BlockingCallsSupported"/> is false: the
    /// headless platform's "no nested loops" mode, where tests pump the dispatcher themselves and only nested frames
    /// are refused. The default is <see cref="BlockingCallsSupported"/>.
    /// </summary>
    bool OutermostFrameSupported => BlockingCallsSupported;

    /// <summary>
    /// Plays a system sound (Win32's <c>MessageBeep</c>, <c>System.Media.SystemSounds</c>; WPF and the Win32
    /// compatibility layer call it through <see cref="PlatformSounds"/>). Returns false when the platform has no system
    /// sounds (the default): <see cref="PlatformSounds"/> then calls user32's <c>MessageBeep</c> on Windows and plays
    /// nothing elsewhere. Called on any thread; it should not block.
    /// </summary>
    bool PlaySystemSound(PlatformSystemSound sound) => false;
}
