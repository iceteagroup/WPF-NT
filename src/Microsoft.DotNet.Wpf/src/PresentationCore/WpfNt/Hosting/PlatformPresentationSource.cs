// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using InputState = global::WpfNt.Platform.Input.InputState;
using PixelSize = global::WpfNt.Platform.Windowing.PixelSize;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using IPlatformWindowClient = global::WpfNt.Platform.Windowing.IPlatformWindowClient;
using PlatformWindowOptions = global::WpfNt.Platform.Windowing.PlatformWindowOptions;
using PointerEvent = global::WpfNt.Platform.Windowing.PointerEvent;
using KeyEvent = global::WpfNt.Platform.Windowing.KeyEvent;
using PointerEventKind = global::WpfNt.Platform.Windowing.PointerEventKind;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;
using PlatformCursor = global::WpfNt.Platform.Windowing.PlatformCursor;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;
using StartupTrace = global::WpfNt.Platform.Diagnostics.StartupTrace;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The presentation source of a platform window (WPF NT's <c>HwndSource</c>, docs/PLAN.md section 7): owns the
    /// native window and its composition target, lays out the root element in the client area, and turns the window's
    /// pointer, key and text events into WPF input reports. For applications it is an <see cref="System.Windows.Interop.HwndSource"/>
    /// (docs/COMPATIBILITY.md, "HwndSource"): <c>Handle</c> is the platform window's, <c>HwndSource.FromHwnd</c> finds it,
    /// and the hooks added with <c>AddHook</c> get the window messages of what the platform reports (<see cref="PlatformWindowMessages"/>).
    /// </summary>
    internal sealed partial class PlatformPresentationSource : System.Windows.Interop.HwndSource, IDisposable, IPlatformWindowClient
    {
        private readonly PlatformMouseInputProvider _mouse;
        private readonly PlatformKeyboardInputProvider _keyboard;
        private PlatformWindowTarget _target;
        private IPlatformWindow _window;
        private Visual _rootVisual;
        private SizeToContent _sizeToContent;
        private bool _disposed;
        private bool _inLayout;
        private bool _inputEnabled = true;
        private int _resizingFromCode;
        private readonly bool _isPopup;

        internal PlatformPresentationSource(PlatformWindowOptions options)
            : base(platformWindow: true)
        {
            // The startup trace (docs/PERFORMANCE.md): the first window's source is created when the application shows
            // it (before: its resources and the window's content); an application without Application starts the
            // startup work here.
            if (options.Kind != global::WpfNt.Platform.Windowing.PlatformWindowKind.Popup)
            {
                StartupTrace.Mark("window");
            }

            StartupWarmup.Start();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            global::WpfNt.Platform.Windowing.IWindowingPlatform windowing = global::WpfNt.Platform.PlatformServices.Current.Windowing
                ?? throw new PlatformNotSupportedException($"WPF NT: the '{(global::WpfNt.Platform.PlatformServices.Current.Name)}' platform has no windows.");
            _isPopup = options.Kind == global::WpfNt.Platform.Windowing.PlatformWindowKind.Popup;
            _window = windowing.CreateWindow(options, this);
            StartupTrace.AddDuration("platform_window", start);
            _target = new PlatformWindowTarget(_window);
            _mouse = new PlatformMouseInputProvider(this);
            _keyboard = new PlatformKeyboardInputProvider(this);

            // As HwndSource creates its pointer provider: stylus plug-ins (InkCanvas) need the window's plug-in manager.
            _stylus = PlatformStylusInputProvider.Create(this);
            _stylusChecked = true;
            AddSource();

            // The window's pseudo HWND (WindowInteropHelper.Handle, the Win32 compatibility layer's user32).
            _win32 = new PlatformSourceWin32Window(this, _window.Handle, _isPopup);
            global::WpfNt.Platform.Interop.Win32Handles.Register(_win32);
            _handle = _window.Handle;
            AttachNativeMessages();
        }

        // The window's handle (HwndSource.Handle), kept until the window is destroyed (WM_DESTROY's hooks see it).
        private IntPtr _handle;

        /// <summary>Gets the platform window's handle (<c>HwndSource.Handle</c>), zero once it is destroyed.</summary>
        internal IntPtr PlatformHandle => _handle;

        private PlatformSourceWin32Window _win32;

        /// <summary>Gets the window as a Win32 window (<c>Win32Handles</c>), or null once it is destroyed.</summary>
        internal PlatformSourceWin32Window Win32Window => _win32;

        /// <summary>
        /// Replaces the window's Win32 view (PresentationFramework's <c>Window</c> registers one that goes through the
        /// <c>Window</c>).
        /// </summary>
        internal void SetWin32Window(PlatformSourceWin32Window window)
        {
            if (_win32 is null || _disposed)
            {
                return;
            }

            global::WpfNt.Platform.Interop.Win32Handles.Unregister(_win32);
            _win32 = window;
            global::WpfNt.Platform.Interop.Win32Handles.Register(window);
        }

        private void UnregisterWin32Window()
        {
            if (_win32 is { } win32)
            {
                _win32 = null;
                global::WpfNt.Platform.Interop.Win32Handles.Unregister(win32);
            }
        }

        /// <summary>Gets whether the window is shown (Win32's <c>WS_VISIBLE</c>).</summary>
        internal bool IsShown => s_shown.Contains(this);

        /// <summary>Raised when the user asks to close the window; set Cancel to keep it open.</summary>
        internal event System.ComponentModel.CancelEventHandler Closing;

        /// <summary>Raised after the native window was destroyed.</summary>
        internal event EventHandler Closed;

        /// <summary>Raised when the window gains (true) or loses (false) activation.</summary>
        internal event Action<bool> ActivationChanged;

        /// <summary>Raised when the client area changed size (logical units).</summary>
        internal event Action<Size> ClientSizeChanged;

        /// <summary>Raised when the client area moved on the screen (logical units).</summary>
        internal event Action<Point> Moved;

        /// <summary>Raised when the user minimized, maximized or restored the window with the system's controls.</summary>
        internal event Action<global::WpfNt.Platform.Windowing.PlatformWindowState> StateChanged;

        /// <summary>Raised when size-to-content resized the window (logical size), before <c>HwndSource.AutoResized</c>.</summary>
        internal event Action<Size> ContentAutoResized;

        /// <summary>Gets the client area's origin on the screen, in device pixels.</summary>
        internal Point ScreenOrigin
        {
            get
            {
                if (_window is null)
                {
                    return default;
                }

                global::WpfNt.Platform.Windowing.PixelPoint origin = _window.ScreenPosition;
                return new Point(origin.X, origin.Y);
            }
        }

        internal IPlatformWindow Window => _window;

        /// <summary>
        /// Gets or sets whether the window takes pointer and keyboard input (false while a modal dialog is open, as a
        /// disabled Win32 window).
        /// </summary>
        internal bool IsInputEnabled
        {
            get => _inputEnabled;
            set
            {
                if (_inputEnabled == value)
                {
                    return;
                }

                _inputEnabled = value;

                // As EnableWindow: the platform window itself takes no input (Win32: no messages, clicks beep).
                _window?.SetEnabled(value);
                if (!value)
                {
                    // As EnableWindow(false): the window loses the capture and the pointer.
                    if (Mouse.Captured is DependencyObject captured && InputElement.GetContainingVisual(captured) is Visual visual && CriticalFromVisual(visual) == this)
                    {
                        Mouse.Capture(null);
                    }

                    _mouse.Report(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, KeyModifiers.None, Environment.TickCount));
                }
            }
        }

        /// <summary>Gets whether the window is being resized by WPF (size to content, window properties) rather than the user.</summary>
        internal bool IsResizingFromCode => _resizingFromCode > 0;

        /// <summary>Resizes the client area (logical units) from code.</summary>
        internal void Resize(double width, double height)
        {
            if (_window is null)
            {
                return;
            }

            _resizingFromCode++;
            try
            {
                _window.Resize(width, height);
            }
            finally
            {
                _resizingFromCode--;
            }
        }

        /// <summary>Returns the mouse provider of the most recently shown live window of the current thread, or null.</summary>
        internal static PlatformMouseInputProvider FirstLiveMouseProvider()
        {
            for (int i = s_shown.Count - 1; i >= 0; i--)
            {
                PlatformPresentationSource source = s_shown[i];
                if (!source._disposed && source._window is not null && source.CheckAccess() && source._mouse.IsAlive)
                {
                    return source._mouse;
                }
            }

            return null;
        }

        /// <summary>Returns the shown top-level sources of the current thread whose input is enabled.</summary>
        internal static System.Collections.Generic.List<PlatformPresentationSource> GetEnabledTopLevelSources()
        {
            var result = new System.Collections.Generic.List<PlatformPresentationSource>();
            foreach (PlatformPresentationSource source in s_shown)
            {
                if (!source._isPopup && source._inputEnabled && !source._disposed && source.CheckAccess())
                {
                    result.Add(source);
                }
            }

            return result;
        }

        /// <summary>The live platform sources, most recently shown last (WPF NT's window z-order).</summary>
        private static readonly System.Collections.Generic.List<PlatformPresentationSource> s_shown = new();

        /// <summary>A copy of the shown sources, top-level windows and popups, bottom first (the MCP agent, docs/MCP.md).</summary>
        internal static System.Collections.Generic.List<PlatformPresentationSource> ShownSources() => new(s_shown);

        internal bool IsPopup => _isPopup;

        internal PlatformMouseInputProvider MouseProvider => _mouse;

        /// <summary>Returns the shown source whose window is <paramref name="handle"/>, or null.</summary>
        internal static PlatformPresentationSource FromHandle(IntPtr handle)
        {
            foreach (PlatformPresentationSource source in s_shown)
            {
                if (source._window is { } window && window.Handle == handle)
                {
                    return source;
                }
            }

            return null;
        }

        /// <summary>Returns the topmost shown source containing a screen point (device pixels), like WindowFromPoint.</summary>
        internal static PlatformPresentationSource FromScreenPoint(Point screen)
        {
            // Popups are above top-level windows; among each kind the most recently shown is on top.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = s_shown.Count - 1; i >= 0; i--)
                {
                    PlatformPresentationSource source = s_shown[i];
                    if (source._isPopup != (pass == 0) || source._window is not { } window)
                    {
                        continue;
                    }

                    global::WpfNt.Platform.Windowing.PixelPoint origin = window.ScreenPosition;
                    PixelSize size = window.ClientSize;
                    if (screen.X >= origin.X && screen.Y >= origin.Y && screen.X < origin.X + size.Width && screen.Y < origin.Y + size.Height)
                    {
                        return source;
                    }
                }
            }

            return null;
        }

        internal PlatformWindowTarget Target => _target;

        /// <summary>Gets the client size in logical units.</summary>
        internal Size ClientSize => _window is null ? default : new Size(_window.ClientSize.Width / _window.Scale, _window.ClientSize.Height / _window.Scale);

        /// <summary>Gets or sets how the window sizes itself to its content (<c>HwndSource.SizeToContent</c>).</summary>
        internal SizeToContent PlatformSizeToContent
        {
            get => _sizeToContent;
            set
            {
                _sizeToContent = value;
                UpdateLayout();
            }
        }

        public override Visual RootVisual
        {
            get => _rootVisual;
            set
            {
                VerifyAccess();
                if (_disposed || ReferenceEquals(_rootVisual, value))
                {
                    return;
                }

                Visual old = _rootVisual;
                if (old is UIElement oldElement)
                {
                    oldElement.LayoutUpdated -= OnRootLayoutUpdated;
                }

                _rootVisual = value;
                _target.RootVisual = value;
                RootChanged(old, value);
                if (value is UIElement element)
                {
                    element.LayoutUpdated += OnRootLayoutUpdated;
                }

                UpdateLayout();
                if (value is not null && !_isPopup)
                {
                    StartupTrace.Mark("layout");
                }
            }
        }

        public override bool IsDisposed => _disposed;

        protected override CompositionTarget GetCompositionTargetCore() => _target;

        internal override IInputProvider GetInputProvider(Type inputDevice) =>
            inputDevice == typeof(MouseDevice) ? _mouse : inputDevice == typeof(KeyboardDevice) ? _keyboard : null;

        /// <summary>Shows the window.</summary>
        internal void Show(bool activate = true)
        {
            UpdateLayout();
            _window?.Show(activate);
            s_shown.Remove(this);
            s_shown.Add(this);
            if (_win32 is { } win32)
            {
                global::WpfNt.Platform.Interop.Win32Handles.NotifyShown(win32);
            }
        }

        internal void Hide()
        {
            s_shown.Remove(this);
            _window?.Hide();
        }

        /// <summary>Lays out the root in the client area (or sizes the window to the root's content).</summary>
        internal void UpdateLayout()
        {
            if (_inLayout || _disposed || _rootVisual is not UIElement root)
            {
                return;
            }

            _inLayout = true;
            try
            {
                Size client = ClientSize;
                Size constraint = new(
                    (_sizeToContent & SizeToContent.Width) != 0 ? double.PositiveInfinity : client.Width,
                    (_sizeToContent & SizeToContent.Height) != 0 ? double.PositiveInfinity : client.Height);
                root.Measure(constraint);
                Size desired = root.DesiredSize;
                Size arrange = new(
                    (_sizeToContent & SizeToContent.Width) != 0 ? desired.Width : client.Width,
                    (_sizeToContent & SizeToContent.Height) != 0 ? desired.Height : client.Height);
                if (_sizeToContent != SizeToContent.Manual && (Math.Abs(arrange.Width - client.Width) > 0.5 || Math.Abs(arrange.Height - client.Height) > 0.5))
                {
                    Resize(arrange.Width, arrange.Height);
                }

                root.Arrange(new Rect(arrange));
            }
            finally
            {
                _inLayout = false;
            }

            // As HwndSource.SetLayoutSize: complete the layout pass (elements that measure at Render priority, e.g.
            // DataGrid star columns, need the viewport sizes), then report the content size.
            root.UpdateLayout();
            OnRootLayoutUpdated(this, EventArgs.Empty);
        }

        private void OnRootLayoutUpdated(object sender, EventArgs e)
        {
            if (_sizeToContent == SizeToContent.Manual || _rootVisual is not UIElement root || _inLayout || _disposed)
            {
                return;
            }

            // As HwndSource: when the content's size changed, resize the window to it and report it.
            Size size = root.RenderSize;
            if (_previousSize is { } previous && DoubleUtil.AreClose(previous.Width, size.Width) && DoubleUtil.AreClose(previous.Height, size.Height))
            {
                return;
            }

            _previousSize = size;
            Size client = ClientSize;
            if (Math.Abs(size.Width - client.Width) > 0.5 || Math.Abs(size.Height - client.Height) > 0.5)
            {
                Resize(size.Width, size.Height);
            }

            ContentAutoResized?.Invoke(size);
            RaisePlatformAutoResized(size);
        }

        private Size? _previousSize;

        /// <summary>Destroys the window (<c>HwndSource.Dispose</c>): raises <c>Disposed</c>, then releases everything.</summary>
        public new void Dispose()
        {
            if (_disposed || _disposing)
            {
                return;
            }

            // As HwndSource.Dispose: Disposed first, while the source still works; the hooks see WM_DESTROY.
            _disposing = true;
            RaisePlatformDisposed();
            SendDestroyMessages();
            _disposed = true;
            s_shown.Remove(this);
            UnregisterWin32Window();
            if (_rootVisual is UIElement element)
            {
                element.LayoutUpdated -= OnRootLayoutUpdated;
            }

            Visual old = _rootVisual;
            _rootVisual = null;

            // As HwndSource.Dispose: detach the root from the composition target, so it can be the root of another
            // source (a popup's root is shown again in a new window when the popup reopens).
            if (_target is { IsDisposed: false } target && old is not null)
            {
                target.RootVisual = null;
                old.IsRootElement = false;
            }

            if (old is not null)
            {
                RootChanged(old, null);
            }

            _mouse.Dispose();
            _keyboard.Dispose();
            _stylus?.Dispose();
            _stylus = null;
            RemoveSource();
            _target?.Dispose();
            _target = null;
            IPlatformWindow window = _window;
            _window = null;
            _handle = IntPtr.Zero;
            window?.Dispose();
        }

        private bool _disposing;

        // HwndSource's menu mode hides the Win32 caret; platform windows have none.
        internal override void OnEnterMenuMode()
        {
        }

        internal override void OnLeaveMenuMode()
        {
        }

        // IPlatformWindowClient (raised on this source's dispatcher thread)
        void IPlatformWindowClient.OnResized(PixelSize size, double scale)
        {
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordWindowEvent(global::WpfNt.Platform.Diagnostics.WindowEvent.Resized);
            _target?.OnResized(size, scale);
            UpdateLayout();
            ClientSizeChanged?.Invoke(ClientSize);
            SendResizeMessages(scale);
        }

        void IPlatformWindowClient.RenderNow() => _target?.RenderNow();

        void IPlatformWindowClient.OnMoved(global::WpfNt.Platform.Windowing.PixelPoint position)
        {
            double scale = _window?.Scale ?? 1.0;
            Moved?.Invoke(new Point(position.X / scale, position.Y / scale));
            SendMoveMessages(position);
        }

        void IPlatformWindowClient.OnExposed()
        {
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordWindowEvent(global::WpfNt.Platform.Diagnostics.WindowEvent.Exposed);
            _target?.OnResized(_window.ClientSize, _window.Scale);
        }

        void IPlatformWindowClient.OnStateChanged(global::WpfNt.Platform.Windowing.PlatformWindowState state)
        {
            StateChanged?.Invoke(state);
            SendStateMessages(state);
        }

        void IPlatformWindowClient.OnVisibilityChanged(bool visible)
        {
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordWindowEvent(visible ? global::WpfNt.Platform.Diagnostics.WindowEvent.Shown : global::WpfNt.Platform.Diagnostics.WindowEvent.Hidden);
            _target?.SetRenderingEnabled(visible);
            SendShowMessages(visible);
        }

        void IPlatformWindowClient.OnActivated(bool active)
        {
            // Popups are never activated (WS_EX_NOACTIVATE): keyboard input stays with their owner window.
            if (_isPopup)
            {
                return;
            }

            // The hooks get WM_ACTIVATE and its companions before WPF sees the activation, as HwndSource's public hooks.
            IntPtr previous = global::WpfNt.Platform.Interop.Win32Handles.ForegroundWindow;
            SendActivationMessages(active, active && previous != _handle ? previous : IntPtr.Zero);
            _keyboard.OnActivated(active);
            if (_win32 is { } win32)
            {
                global::WpfNt.Platform.Interop.Win32Handles.NotifyActivated(win32, active);
            }

            ActivationChanged?.Invoke(active);
        }

        bool IPlatformWindowClient.OnCloseRequested()
        {
            // As Win32's close button: WM_SYSCOMMAND(SC_CLOSE), then WM_CLOSE; a hook that handles either keeps the window.
            if (!SendCloseMessages())
            {
                return false;
            }

            var args = new System.ComponentModel.CancelEventArgs();
            Closing?.Invoke(this, args);
            return !args.Cancel;
        }

        /// <summary>The platform asks whether the window would close (a page's beforeunload): handlers cancel through the argument.</summary>
        internal event System.ComponentModel.CancelEventHandler CloseQuery;

        bool IPlatformWindowClient.OnCloseQuery()
        {
            var args = new System.ComponentModel.CancelEventArgs();
            CloseQuery?.Invoke(this, args);
            return !args.Cancel;
        }

        void IPlatformWindowClient.OnClosed()
        {
            UnregisterWin32Window();
            _window = null;
            Closed?.Invoke(this, EventArgs.Empty);
            Dispose();
        }

        void IPlatformWindowClient.OnPointer(in PointerEvent e)
        {
            if (s_traceInput)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT input: {e.Kind} {e.X},{e.Y} {e.Button}");
            }

            // A drag between the application's windows (platforms without a system drag) takes the pointer.
            if (PlatformDragSource.InterceptPointer(this, e))
            {
                return;
            }

            // Window.DragMove on a platform without a system move: the pointer moves the window.
            if (_move is not null && ContinueMove(e))
            {
                return;
            }

            // A disabled window (below a modal dialog) gets no pointer input.
            if (!_inputEnabled && e.Kind != PointerEventKind.Leave)
            {
                return;
            }

            _mouse.Report(e);
        }

        // Window.DragMove without a system move: where the window and the pointer (device pixels, screen) were when it began.
        private sealed class ManagedMove
        {
            internal double WindowX { get; init; }

            internal double WindowY { get; init; }

            internal double PointerX { get; init; }

            internal double PointerY { get; init; }

            internal bool Captured { get; set; }
        }

        private ManagedMove _move;

        /// <summary>Gets whether <see cref="DragMove"/> moves the window with the pointer itself (no system move).</summary>
        internal bool IsMovingWithPointer => _move is not null;

        /// <summary>
        /// Moves the window with the pointer while the left button is down (<c>Window.DragMove</c>, WPF's
        /// <c>WM_SYSCOMMAND SC_MOVE</c>). The platform's own move when it has one (Win32's move loop, the window manager's
        /// move, the macOS backend's move tracking): the button is then released as WPF does after the move loop.
        /// Otherwise the window follows the pointer's movement until the button is released (Escape puts it back), and
        /// WPF gets no pointer moves meanwhile, as during Win32's move loop.
        /// </summary>
        internal void DragMove()
        {
            if (_disposed || _window is null || _move is not null)
            {
                return;
            }

            if (_window.BeginMove())
            {
                if (InputState.IsDown(0x01))
                {
                    _mouse.ReleaseLeftButton();
                }

                return;
            }

            (int x, int y) = (_window.ScreenPosition.X, _window.ScreenPosition.Y);
            (double px, double py) = _mouse.LastPosition;
            _move = new ManagedMove { WindowX = x, WindowY = y, PointerX = x + px, PointerY = y + py };
            if (InputState.CaptureWindow != _window.Handle)
            {
                _move.Captured = true;
                _window.SetCapture(true);
            }
        }

        // A pointer event during a managed move: moves the window (true: WPF does not see it) or ends the move.
        private bool ContinueMove(in PointerEvent e)
        {
            switch (e.Kind)
            {
                case PointerEventKind.Move:
                {
                    // The pointer on the screen, through where the window is now.
                    global::WpfNt.Platform.Windowing.PixelPoint origin = _window.ScreenPosition;
                    double x = _move.WindowX + (origin.X + e.X - _move.PointerX);
                    double y = _move.WindowY + (origin.Y + e.Y - _move.PointerY);
                    MoveTo(x, y);
                    return true;
                }

                case PointerEventKind.ButtonUp when e.Button == PointerButton.Left:
                    EndMove();
                    return false;

                case PointerEventKind.Enter:
                case PointerEventKind.Leave:
                case PointerEventKind.Wheel:
                    return true;

                default:
                    return false;
            }
        }

        private void MoveTo(double x, double y)
        {
            double scale = _window.Scale;
            _window.Move(Math.Round(x) / scale, Math.Round(y) / scale);
        }

        private void EndMove()
        {
            ManagedMove move = _move;
            _move = null;
            if (move.Captured && InputState.CaptureWindow != _window?.Handle)
            {
                _window?.SetCapture(false);
            }
        }

        private static readonly bool s_traceInput = Environment.GetEnvironmentVariable("WPFNT_TRACE_INPUT") is not null;

        void IPlatformWindowClient.OnKey(in KeyEvent e)
        {
            // Escape cancels a managed move (as Win32's move loop): the window goes back.
            if (_move is { } move && e.IsDown && e.VirtualKey == 0x1B)
            {
                MoveTo(move.WindowX, move.WindowY);
                EndMove();
                return;
            }

            if (PlatformDragSource.InterceptKey(e))
            {
                return;
            }

            if (_inputEnabled)
            {
                _keyboard.ReportKey(e);
            }
        }

        void IPlatformWindowClient.OnTextInput(string text)
        {
            if (_inputEnabled && !PlatformDragSource.InProcessDragActive)
            {
                _keyboard.ReportText(text);
            }
        }

        private PlatformStylusInputProvider _stylus;
        private bool _stylusChecked;

        void IPlatformWindowClient.OnPen(in global::WpfNt.Platform.Windowing.PenEvent e)
        {
            if (_disposed || (!_inputEnabled && e.Kind != global::WpfNt.Platform.Windowing.PenEventKind.Leave))
            {
                return;
            }

            if (!_stylusChecked)
            {
                _stylusChecked = true;
                _stylus = PlatformStylusInputProvider.Create(this);
            }

            if (_stylus is not null && _stylus.Report(e))
            {
                return;
            }

            // Without WPF's stylus stack: the mouse (the barrel button is the right one).
            var button = e.Barrel ? PointerButton.Right : PointerButton.Left;
            switch (e.Kind)
            {
                case global::WpfNt.Platform.Windowing.PenEventKind.Down:
                    _mouse.Report(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, global::WpfNt.Platform.Windowing.KeyModifiers.None, e.Timestamp) { Source = global::WpfNt.Platform.Windowing.PointerSource.Pen });
                    _mouse.Report(new PointerEvent(PointerEventKind.ButtonDown, e.X, e.Y, button, 1, 0, 0, global::WpfNt.Platform.Windowing.KeyModifiers.None, e.Timestamp) { Source = global::WpfNt.Platform.Windowing.PointerSource.Pen });
                    break;
                case global::WpfNt.Platform.Windowing.PenEventKind.Up:
                    _mouse.Report(new PointerEvent(PointerEventKind.ButtonUp, e.X, e.Y, button, 1, 0, 0, global::WpfNt.Platform.Windowing.KeyModifiers.None, e.Timestamp) { Source = global::WpfNt.Platform.Windowing.PointerSource.Pen });
                    break;
                case global::WpfNt.Platform.Windowing.PenEventKind.Leave:
                    _mouse.Report(new PointerEvent(PointerEventKind.Leave, e.X, e.Y, PointerButton.None, 0, 0, 0, global::WpfNt.Platform.Windowing.KeyModifiers.None, e.Timestamp) { Source = global::WpfNt.Platform.Windowing.PointerSource.Pen });
                    break;
                default:
                    _mouse.Report(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, global::WpfNt.Platform.Windowing.KeyModifiers.None, e.Timestamp) { Source = global::WpfNt.Platform.Windowing.PointerSource.Pen });
                    break;
            }
        }

        private PlatformTouchInput _touch;

        /// <summary>Gets the window's touch input (created by its first touch).</summary>
        internal PlatformTouchInput TouchInput => _touch;

        void IPlatformWindowClient.OnTouch(in global::WpfNt.Platform.Windowing.TouchEvent e)
        {
            // A disabled window (below a modal dialog) takes no new touches; the ones down end.
            if (_disposed || (!_inputEnabled && e.Kind == global::WpfNt.Platform.Windowing.TouchEventKind.Down))
            {
                return;
            }

            (_touch ??= new PlatformTouchInput(this)).Report(e);
        }

        /// <summary>
        /// Gets or sets what is under a point of the window's client area (logical units) when the window has custom
        /// chrome (<c>WindowChrome</c>, set by PresentationFramework's <c>PlatformWindowChrome</c>); null for the client area.
        /// </summary>
        internal Func<Point, global::WpfNt.Platform.Windowing.PlatformHitTest> ChromeHitTest { get; set; }

        global::WpfNt.Platform.Windowing.PlatformHitTest IPlatformWindowClient.HitTest(double x, double y)
        {
            // WM_NCHITTEST: a hook's answer decides (custom chrome drawn by the application).
            if (!_disposed && HitTestByHooks(x, y) is { } hooked)
            {
                return hooked;
            }

            if (_disposed || ChromeHitTest is not { } hitTest || _window is not { } window || _rootVisual is null)
            {
                return global::WpfNt.Platform.Windowing.PlatformHitTest.Client;
            }

            return hitTest(new Point(x / window.Scale, y / window.Scale));
        }

        void IPlatformWindowClient.OnComposition(in global::WpfNt.Platform.Windowing.CompositionEvent e)
        {
            if (_inputEnabled || e.Kind == global::WpfNt.Platform.Windowing.CompositionEventKind.Cancel)
            {
                // WM_IME_*: a hook that handles the composition takes it from WPF.
                if (SendImeMessages(e))
                {
                    return;
                }

                _keyboard.ReportComposition(e);
            }
        }

        private PlatformDropTarget _drop;

        bool IPlatformWindowClient.OnFileDrop(in global::WpfNt.Platform.Windowing.FileDropEvent e)
        {
            // A disabled window (below a modal dialog) accepts no drops.
            if (_disposed || (!_inputEnabled && e.Kind != global::WpfNt.Platform.Windowing.FileDropEventKind.Leave))
            {
                return false;
            }

            return (_drop ??= new PlatformDropTarget(this)).Handle(e);
        }

        global::WpfNt.Platform.Windowing.PlatformDragEffects IPlatformWindowClient.OnDragDrop(in global::WpfNt.Platform.Windowing.FileDropEvent e)
        {
            if (_disposed || (!_inputEnabled && e.Kind != global::WpfNt.Platform.Windowing.FileDropEventKind.Leave))
            {
                return global::WpfNt.Platform.Windowing.PlatformDragEffects.None;
            }

            return (global::WpfNt.Platform.Windowing.PlatformDragEffects)(int)(_drop ??= new PlatformDropTarget(this)).HandleEffect(e);
        }
    }
}
