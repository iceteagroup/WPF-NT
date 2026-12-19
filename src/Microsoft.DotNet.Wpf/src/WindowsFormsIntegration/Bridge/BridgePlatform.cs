// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Windows.Forms.Platform;
using System.Windows.Input;
using System.Windows.Threading;
using SD = System.Drawing;
using WpfClipboard = System.Windows.Clipboard;

namespace System.Windows.Forms.Integration;

/// <summary>
/// The winforms-nt platform backend of the WPF NT bridge (<see cref="IPlatform"/>): every winforms-nt top-level surface
/// becomes a WPF thing. The surface of a <see cref="WindowsFormsHost"/> is drawn by the host element itself; popups
/// (dropdowns, menus, tooltips) become WPF popups; other forms (dialogs, message boxes, forms shown by the
/// application) become WPF windows. Input comes from the WPF input events of those elements.
/// </summary>
/// <remarks>
/// Coordinates: winforms-nt logical units are WPF device-independent units (both are 1/96 inch), so a WPF point maps
/// to a winforms-nt point without scaling; <see cref="IPlatformWindow.Scale"/> is the WPF DPI scale of the element.
/// "Screen" coordinates are WPF screen coordinates in device-independent units.
/// </remarks>
internal sealed class BridgePlatform : IPlatform
{
    private readonly List<SurfaceWindow> _windows = new();
    private readonly Stack<DispatcherFrame> _waits = new();

    internal BridgePlatform(Dispatcher dispatcher)
    {
        Dispatcher = dispatcher;
        Clipboard = new BridgeClipboard();
    }

    internal Dispatcher Dispatcher { get; }

    /// <summary>The host whose adapter form is being shown: its <see cref="CreateWindow"/> call creates the host's surface.</summary>
    internal WindowsFormsHost? PendingHost { get; set; }

    /// <summary>The last mouse position seen by a surface, in screen coordinates.</summary>
    internal SD.Point CursorPosition { get; set; }

    internal bool HasWindows => _windows.Count > 0;

    internal IReadOnlyList<SurfaceWindow> Windows => _windows;

    public string Name => "WPF NT";

    public IPlatformClipboard Clipboard { get; }

    public PlatformMetrics Metrics { get; } = new();

    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowSink sink)
    {
        SurfaceWindow window;
        if (PendingHost is { } host)
        {
            PendingHost = null;
            window = new HostSurface(this, options, sink, host);
        }
        else if (options.Kind is PlatformWindowKind.Popup or PlatformWindowKind.Tooltip)
        {
            window = new PopupSurface(this, options, sink);
        }
        else
        {
            window = new WindowSurface(this, options, sink);
        }

        _windows.Add(window);
        return window;
    }

    internal void Remove(SurfaceWindow window) => _windows.Remove(window);

    /// <summary>
    /// The surface that shows a control's top-level control. winforms-nt has no public API for it (docs/INTEROP.md,
    /// "Changes needed in winforms-nt"): the sink winforms-nt passed to <see cref="CreateWindow"/> is its top-level
    /// window object, whose internal <c>Root</c> is the top-level control (read by reflection).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "winforms-nt's top-level window object is kept by its own references.")]
    internal SurfaceWindow? FromControl(Control control)
    {
        Control top = control;
        while (top.Parent is { } parent)
        {
            top = parent;
        }

        foreach (SurfaceWindow window in _windows)
        {
            System.Reflection.PropertyInfo? root = window.Sink.GetType().GetProperty("Root", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (ReferenceEquals(root?.GetValue(window.Sink), top))
            {
                return window;
            }
        }

        return null;
    }

    internal SurfaceWindow? FromHandle(nint handle)
    {
        foreach (SurfaceWindow window in _windows)
        {
            if (window.NativeHandle == handle)
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>
    /// A winforms-nt loop of its own (ShowDialog, MessageBox, a drag loop) waits for events: run a nested WPF frame
    /// until something happens (input forwarded to winforms-nt, a <see cref="Wakeup"/>, the dispatcher going idle
    /// after some work, or the timeout). DoEvents (the bridge's own iterations) never waits.
    /// </summary>
    /// <remarks>
    /// A winforms-nt loop that still has work (layout, painting, queued invokes) asks with a zero timeout. When that
    /// loop is the outermost one (<c>Application.Run</c> of a Windows Forms application, docs/COMPATIBILITY.md) or a modal
    /// loop, nothing else pumps WPF: the WPF work and platform input already waiting are processed then, without
    /// waiting (<see cref="PumpPending"/>). Not inside the bridge's own iterations, which WPF's loop runs.
    /// </remarks>
    public void ProcessEvents(TimeSpan? timeout)
    {
        if (Dispatcher.Thread != System.Threading.Thread.CurrentThread)
        {
            return;
        }

        if (timeout == TimeSpan.Zero)
        {
            if (!WinFormsBridge.IsPumping)
            {
                PumpPending();
            }

            return;
        }

        var frame = new DispatcherFrame(exitWhenRequested: true);
        DispatcherTimer? timer = null;
        if (timeout is { } t)
        {
            timer = new DispatcherTimer(t, DispatcherPriority.Send, (_, _) => frame.Continue = false, Dispatcher);
            timer.Start();
        }

        _waits.Push(frame);
        OperationsDuringWait = 0;
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            _waits.Pop();
            timer?.Stop();
        }
    }

    /// <summary>
    /// Runs the WPF work that is already queued, and the platform input already waiting, down to background priority,
    /// without waiting for more (WPF handles input before background work).
    /// </summary>
    private void PumpPending()
    {
        var frame = new DispatcherFrame(exitWhenRequested: true);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Dispatcher operations completed since the innermost <see cref="ProcessEvents"/> wait began.</summary>
    internal int OperationsDuringWait { get; set; }

    /// <summary>Whether a winforms-nt loop waits in <see cref="ProcessEvents"/>.</summary>
    internal bool IsWaiting => _waits.Count > 0;

    /// <summary>Ends the innermost waiting <see cref="ProcessEvents"/> frame. Returns whether there was one.</summary>
    internal bool EndWait()
    {
        if (_waits.Count == 0)
        {
            return false;
        }

        _waits.Peek().Continue = false;
        return true;
    }

    public void Wakeup() => WinFormsBridge.PostPump();

    /// <summary>
    /// The user's reduce-motion setting as WPF NT's platform reports it, for winforms-nt's animations
    /// (<c>IPlatform.PrefersReducedMotion</c> of current winforms-nt; older builds do not ask).
    /// </summary>
    public bool PrefersReducedMotion
    {
        get
        {
            try
            {
                return WpfNt.Platform.PlatformServices.Current.SystemSettings.ReduceMotion;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public IReadOnlyList<PlatformScreen> GetScreens()
    {
        var screens = new List<PlatformScreen>();
        try
        {
            foreach (WpfNt.Platform.Screen s in WpfNt.Platform.PlatformServices.Current.Screens.All)
            {
                double k = s.Scale > 0 ? s.Scale : 1;
                screens.Add(new PlatformScreen(
                    $"WPFNT{screens.Count + 1}",
                    new SD.Rectangle((int)(s.Bounds.X / k), (int)(s.Bounds.Y / k), (int)(s.Bounds.Width / k), (int)(s.Bounds.Height / k)),
                    new SD.Rectangle((int)(s.WorkArea.X / k), (int)(s.WorkArea.Y / k), (int)(s.WorkArea.Width / k), (int)(s.WorkArea.Height / k)),
                    s.IsPrimary,
                    32,
                    (float)k));
            }
        }
        catch (Exception)
        {
            screens.Clear();
        }

        if (screens.Count == 0)
        {
            screens.Add(new PlatformScreen("WPFNT1", new SD.Rectangle(0, 0, 1920, 1080), new SD.Rectangle(0, 0, 1920, 1040), true));
        }

        return screens;
    }

    public SD.Point GetCursorPosition() => CursorPosition;

    public MouseButtons GetMouseButtons()
    {
        MouseButtons buttons = MouseButtons.None;
        if (Mouse.LeftButton == MouseButtonState.Pressed)
        {
            buttons |= MouseButtons.Left;
        }

        if (Mouse.RightButton == MouseButtonState.Pressed)
        {
            buttons |= MouseButtons.Right;
        }

        if (Mouse.MiddleButton == MouseButtonState.Pressed)
        {
            buttons |= MouseButtons.Middle;
        }

        if (Mouse.XButton1 == MouseButtonState.Pressed)
        {
            buttons |= MouseButtons.XButton1;
        }

        if (Mouse.XButton2 == MouseButtonState.Pressed)
        {
            buttons |= MouseButtons.XButton2;
        }

        return buttons;
    }

    public Keys GetModifierKeys() => InputMapping.ToKeys(Keyboard.Modifiers);

    public bool IsKeyLocked(Keys key)
    {
        try
        {
            return Keyboard.IsKeyToggled(KeyInterop.KeyFromVirtualKey((int)(key & Keys.KeyCode)));
        }
        catch (Exception)
        {
            return false;
        }
    }

    // winforms-nt's beep (MessageBeep(0) in Windows Forms): WPF NT's platform plays the default system sound.
    public void Beep() => WpfNt.Platform.PlatformSounds.Play(WpfNt.Platform.PlatformSystemSound.Beep);

    private static Func<IPlatformWindow, IPlatformWebView?>? s_createWebView;
    private static bool s_webViewsLooked;

    /// <summary>
    /// The web view of winforms-nt's own controls (<c>System.Windows.Forms.WebBrowser</c>): WPF NT's web engine, drawn
    /// by the control from the engine's frames (docs/WEBVIEW.md). The factory is in WPF NT's
    /// Microsoft.Web.WebView2.WinForms, found by name: applications and runtimes without it get no web view (winforms-nt
    /// then paints "Web content is not available on this platform").
    /// </summary>
    public IPlatformWebView? CreateWebView(IPlatformWindow host)
    {
        if (!s_webViewsLooked)
        {
            s_webViewsLooked = true;
            if (!(AppContext.TryGetSwitch("WpfNt.WindowsForms.DisableWebViews", out bool disabled) && disabled))
            {
                try
                {
                    Type? factory = Type.GetType("Microsoft.Web.WebView2.WinForms.WinFormsNtWebViews, Microsoft.Web.WebView2.WinForms", throwOnError: false);
                    s_createWebView = factory?.GetMethod("Create", [typeof(IPlatformWindow)])?.CreateDelegate<Func<IPlatformWindow, IPlatformWebView?>>();
                }
                catch (Exception e) when (e is IO.IOException or BadImageFormatException or ArgumentException or TypeLoadException)
                {
                }
            }
        }

        try
        {
            return s_createWebView?.Invoke(host);
        }
        catch (Exception e) when (e is IO.IOException or BadImageFormatException or TypeLoadException or MissingMethodException)
        {
            // The factory's own dependencies (Microsoft.Web.WebView2.Core) are missing: no web views.
            s_createWebView = null;
            return null;
        }
    }

    public void Dispose()
    {
    }

    /// <summary>The WPF clipboard for text, an in-process store for images.</summary>
    private sealed class BridgeClipboard : IPlatformClipboard
    {
        private byte[]? _image;
        private string? _text;

        public string? GetText()
        {
            try
            {
                return WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null;
            }
            catch (Exception)
            {
                return _text;
            }
        }

        public void SetText(string text)
        {
            _text = text;
            _image = null;
            try
            {
                WpfClipboard.SetText(text);
            }
            catch (Exception)
            {
            }
        }

        public bool ContainsText() => !string.IsNullOrEmpty(GetText());

        public byte[]? GetImage() => _image;

        public void SetImage(byte[] png) => _image = png;

        public void Clear()
        {
            _text = null;
            _image = null;
            try
            {
                WpfClipboard.Clear();
            }
            catch (Exception)
            {
            }
        }
    }
}
