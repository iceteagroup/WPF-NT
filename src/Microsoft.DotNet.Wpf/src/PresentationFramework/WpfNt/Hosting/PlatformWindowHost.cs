// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using PlatformWindowKind = global::WpfNt.Platform.Windowing.PlatformWindowKind;
using PlatformWindowOptions = global::WpfNt.Platform.Windowing.PlatformWindowOptions;
using Screen = global::WpfNt.Platform.Screen;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// Hosts a <see cref="Window"/> in a platform window outside Win32 (docs/PLAN.md, section 7): what
    /// <c>Window.CreateSourceWindow</c> and its <c>HwndSource</c> do on Windows. Positions and sizes are the client
    /// area's (platform windows have no non-client area WPF lays out).
    /// </summary>
    internal sealed partial class PlatformWindowHost : IDisposable
    {
        private const double DefaultWidth = 800;
        private const double DefaultHeight = 600;

        /// <summary>The AppContext switch that gives windows without a size Win32's default size (see <see cref="DefaultSize"/>).</summary>
        internal const string DefaultSizeFromWorkAreaSwitch = "WpfNt.Window.DefaultSizeFromWorkArea";

        private readonly Window _window;
        private PlatformPresentationSource _source;
        private bool _shown;
        private bool _showing;
        private Rect _restoreBounds = Rect.Empty;

        // Window.RestoreBounds where the platform maximizes the window itself (the window manager on X11, AppKit):
        // the bounds the window last had while it was Normal. A window manager resizes the window before it reports
        // the new state, so bounds seen while Normal only count once the dispatcher got past them with the state
        // still Normal.
        private Rect _normalBounds = Rect.Empty;
        private Rect _pendingNormalBounds = Rect.Empty;
        private bool _normalBoundsPosted;
        private bool _stateFromPlatform;
        private WindowState _appliedState = WindowState.Normal;

        internal PlatformWindowHost(Window window)
        {
            TapOutsideEditor.EnsureRegistered();
            PrimarySelectionEditor.EnsureRegistered();
            WinFormsInteropHook.EnsureInstalled();
            _window = window;
            SizeToContent sizeToContent = window.SizeToContent;
            (double defaultWidth, double defaultHeight) = DefaultSize();
            double width = Pick(window.Width, window.MinWidth, window.MaxWidth, defaultWidth);
            double height = Pick(window.Height, window.MinHeight, window.MaxHeight, defaultHeight);
            var options = new PlatformWindowOptions
            {
                Kind = PlatformWindowKind.TopLevel,
                Title = window.Title ?? string.Empty,
                Width = width,
                Height = height,
                Resizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip,
                Minimizable = window.ResizeMode != ResizeMode.NoResize,
                Position = double.IsNaN(window.Left) || double.IsNaN(window.Top) ? null : (window.Left, window.Top),
                Owner = window.Owner?.PlatformHost?.Source?.Window,
                Decorated = window.WindowStyle != WindowStyle.None,
                Topmost = window.Topmost,
                Role = window.WindowStyle == WindowStyle.ToolWindow ? global::WpfNt.Platform.Windowing.PlatformWindowRole.Utility
                    : window.Owner is not null || window.IsShowingAsDialog ? global::WpfNt.Platform.Windowing.PlatformWindowRole.Dialog
                    : global::WpfNt.Platform.Windowing.PlatformWindowRole.Normal,
                Modal = window.IsShowingAsDialog,
                MinSize = window.MinWidth > 0 || window.MinHeight > 0 ? (window.MinWidth, window.MinHeight) : null,
                MaxSize = !double.IsPositiveInfinity(window.MaxWidth) || !double.IsPositiveInfinity(window.MaxHeight) ? (window.MaxWidth, window.MaxHeight) : null,
                Transparent = window.AllowsTransparency && global::WpfNt.Platform.PlatformServices.Current.Windowing?.SupportsTransparency == true,
                ApplicationMain = Application.Current is { } application && application.MainWindowInternal == window,
            };
            _source = new PlatformPresentationSource(options) { PlatformSizeToContent = sizeToContent };

            // An application without Application starts the MCP agent and its script with its first window (docs/MCP.md).
            MS.Internal.WpfNt.Mcp.McpStartup.OnFrameworkStarted();

            // The window's pseudo HWND goes through the Window (ShowWindow, SetWindowText, GetParent: Win32Handles).
            _source.SetWin32Window(new WindowWin32Window(window, _source));

            // AllowsTransparency on a platform that shows alpha: what the window does not draw is see-through.
            if (options.Transparent)
            {
                _source.Target.PlatformBackgroundColor = Colors.Transparent;
            }
            _source.Closing += OnClosing;
            _source.CloseQuery += (_, e) => e.Cancel = !_window.QueryClosing();
            _source.Closed += OnClosed;
            _source.ActivationChanged += OnActivationChanged;
            _source.ClientSizeChanged += OnClientSizeChanged;
            _source.Moved += OnMoved;
            _source.StateChanged += OnStateChanged;
        }

        internal PlatformPresentationSource Source => _source;

        /// <summary>Shows the window; the first call makes the <see cref="Window"/> the root of the platform window.</summary>
        internal void Show()
        {
            if (_source is null)
            {
                return;
            }

            // Set here rather than in the constructor: the window's layout asks for its host (Window._platformHost).
            if (_source.RootVisual is null)
            {
                _source.RootVisual = _window;
            }

            if (!_shown)
            {
                _shown = true;

                // As Window.CreateSourceWindow on Win32: SourceInitialized once the window has its source and handle,
                // before it is shown. Applications restore the window's bounds and state there (ILSpy), take the
                // handle, add hooks (the shell integration library's WindowChromeWorker).
                _window.RaiseSourceInitialized();
                if (_source is null)
                {
                    // A handler closed the window.
                    return;
                }

                // As Window.CreateSourceWindow on Win32: an application theme (ThemeMode) styles the new window.
                if (ThemeManager.IsFluentThemeEnabled)
                {
                    ThemeManager.ApplyStyleOnWindow(_window);
                }

                PlaceAtStartup();
                SetIcon(_window.Icon);
                WatchOpacity();

                // WindowChrome: the platform window's custom chrome (WindowChromeWorker hooks the HWND on Win32).
                System.Windows.Shell.WindowChromeWorker.GetWindowChromeWorker(_window)?.PlatformChrome?.Apply();
                if (_window.WindowState == WindowState.Maximized)
                {
                    SetWindowState(WindowState.Maximized);
                }
            }

            _showing = true;
            try
            {
                _source.Show(activate: true);
            }
            finally
            {
                _showing = false;
            }
        }

        internal void Hide() => _source?.Hide();

        /// <summary>
        /// Gets whether the platform shows this window as the application's surface (a web page's main window,
        /// <c>IPlatformWindow.IsApplicationSurface</c>): it stays visible and the system commands do nothing to it.
        /// </summary>
        internal bool IsApplicationSurface => _source?.Window is { IsApplicationSurface: true };

        /// <summary><c>Application.MainWindow</c> was assigned: the platform windows of the old and the new one are told.</summary>
        internal static void MainWindowChanged(Window oldWindow, Window newWindow)
        {
            // A main window that is closing keeps its role to the end: the platform ends the application's surface
            // when that window is gone, not when Application forgets it.
            if (oldWindow is { IsClosingOrClosed: false })
            {
                oldWindow.PlatformHost?.Source?.Window?.SetApplicationMain(false);
            }

            newWindow?.PlatformHost?.Source?.Window?.SetApplicationMain(true);
        }

        /// <summary>Activates the shown window (<c>Window.Activate</c>, <c>SetForegroundWindow</c>); false when it is not shown.</summary>
        internal bool Activate()
        {
            if (_source is not { IsDisposed: false, IsShown: true } source)
            {
                return false;
            }

            source.Show(activate: true);
            return true;
        }

        private bool _watchingOpacity;

        /// <summary>
        /// <see cref="UIElement.Opacity"/> of a window without per-pixel transparency is the platform window's opacity
        /// (<c>IPlatformWindow.SetOpacity</c>: the whole window fades, frame included, over what is behind it), and the
        /// renderer then draws the window's tree without it. Where the platform has no window opacity, the tree is drawn
        /// with it, as on Win32 (over the window's background color).
        /// </summary>
        private void WatchOpacity()
        {
            if (_watchingOpacity || _source is null || _source.Target.PlatformBackgroundColor.A < 255 || _window.AllowsTransparency)
            {
                return;
            }

            _watchingOpacity = true;
            DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Window)).AddValueChanged(_window, OnOpacityChanged);
            if (_window.Opacity != 1)
            {
                OnOpacityChanged(_window, EventArgs.Empty);
            }
        }

        private void UnwatchOpacity()
        {
            if (_watchingOpacity)
            {
                _watchingOpacity = false;
                DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Window)).RemoveValueChanged(_window, OnOpacityChanged);
            }
        }

        private void OnOpacityChanged(object sender, EventArgs e)
        {
            if (_source?.Window is { } window && window.SetOpacity(_window.Opacity))
            {
                _source.Target.OpacityByWindow = true;
            }
        }

        /// <summary>Gives the platform window the window's icon (<see cref="Window.Icon"/>), as 32-bit BGRA pixels.</summary>
        internal void SetIcon(ImageSource icon)
        {
            if (_source?.Window is not { } window || icon is not System.Windows.Media.Imaging.BitmapSource bitmap)
            {
                return;
            }

            try
            {
                // Window managers scale icons themselves; very large ones are reduced to 256 pixels.
                System.Windows.Media.Imaging.BitmapSource source = bitmap;
                double largest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
                if (largest > 256)
                {
                    source = new System.Windows.Media.Imaging.TransformedBitmap(bitmap, new ScaleTransform(256 / largest, 256 / largest));
                }

                var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int width = converted.PixelWidth, height = converted.PixelHeight;
                byte[] pixels = new byte[width * height * 4];
                converted.CopyPixels(pixels, width * 4, 0);
                window.SetIcon(pixels, width, height);
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException or System.IO.IOException or ArgumentException)
            {
                // An icon that cannot be decoded leaves the window without one.
            }
        }

        internal void SetTitle(string title)
        {
            if (_source?.Window is { } window)
            {
                window.Title = title ?? string.Empty;
            }
        }

        /// <summary>Resizes the window's client area to the window's Width/Height (NaN keeps a dimension).</summary>
        internal void SetSize(double width, double height)
        {
            if (_source?.Window is null)
            {
                return;
            }

            if (_source.Window.IsApplicationSurface)
            {
                // The application's surface keeps its size; the platform remembers the size the window asks for.
                if (!double.IsNaN(width) && !double.IsNaN(height))
                {
                    _source.Window.Resize(width, height);
                }

                return;
            }

            if (_window.WindowState != WindowState.Normal)
            {
                if (_restoreBounds.IsEmpty)
                {
                    return;
                }

                // As Win32: the size of a maximized window is its restore size.
                _restoreBounds.Width = double.IsNaN(width) ? _restoreBounds.Width : width;
                _restoreBounds.Height = double.IsNaN(height) ? _restoreBounds.Height : height;
                return;
            }

            TrackDesiredSize(width, height);
            Size client = _source.ClientSize;
            double maxWidth = ScreenLimit is { } limit ? Math.Min(_window.MaxWidth, limit.Width) : _window.MaxWidth;
            double maxHeight = ScreenLimit is { } limitHeight ? Math.Min(_window.MaxHeight, limitHeight.Height) : _window.MaxHeight;
            _source.Resize(
                Pick(double.IsNaN(width) ? client.Width : width, _window.MinWidth, maxWidth, client.Width),
                Pick(double.IsNaN(height) ? client.Height : height, _window.MinHeight, maxHeight, client.Height));
        }

        /// <summary>Moves the window's client area to (left, top) in logical screen units (NaN keeps a coordinate).</summary>
        internal void SetPosition(double left, double top)
        {
            if (_source?.Window is not { } window || _window.WindowState != WindowState.Normal)
            {
                return;
            }

            Point current = Position;
            Point position = ConstrainPosition(new Point(double.IsNaN(left) ? current.X : left, double.IsNaN(top) ? current.Y : top));
            window.Move(position.X, position.Y);
        }

        /// <summary>Applies a new size-to-content mode.</summary>
        internal void SetSizeToContent(SizeToContent sizeToContent)
        {
            _source?.PlatformSizeToContent = sizeToContent;
        }

        /// <summary>
        /// Moves the window with the pointer (<c>Window.DragMove</c>): the platform's own move, or WPF NT moves it by the
        /// pointer's movement until the left button is released.
        /// </summary>
        internal void DragMove() => _source?.DragMove();

        /// <summary>Maximizes the window to its screen's work area, or restores it (minimized windows stay as they are).</summary>
        internal void SetWindowState(WindowState state)
        {
            if (_source?.Window is not { } window)
            {
                return;
            }

            // The application's surface (the main window of a web page) stays as it is: once the property change is
            // done, WindowState shows the state the window has (as when a window manager refuses a state).
            if (window.IsApplicationSurface && !_stateFromPlatform)
            {
                if (state != WindowState.Maximized)
                {
                    _window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(() =>
                    {
                        if (IsApplicationSurface)
                        {
                            OnStateChanged(global::WpfNt.Platform.Windowing.PlatformWindowState.Maximized);
                        }
                    }));
                }

                return;
            }

            // The application leaves Normal: the bounds of this moment are the ones to restore (RestoreBounds).
            if (!_stateFromPlatform && _appliedState == WindowState.Normal && state != WindowState.Normal)
            {
                _normalBounds = new Rect(Position, _source.ClientSize);
                _pendingNormalBounds = Rect.Empty;
            }

            _appliedState = state;

            // Platforms with window states of their own (Win32) minimize, maximize and restore natively.
            if (window.SetState(state switch
            {
                WindowState.Maximized => global::WpfNt.Platform.Windowing.PlatformWindowState.Maximized,
                WindowState.Minimized => global::WpfNt.Platform.Windowing.PlatformWindowState.Minimized,
                _ => global::WpfNt.Platform.Windowing.PlatformWindowState.Normal,
            }) || _stateFromPlatform)
            {
                // Also a state the platform reported: the window has its bounds already.
                return;
            }

            double scale = window.Scale;
            if (state == WindowState.Maximized)
            {
                if (_restoreBounds.IsEmpty)
                {
                    _restoreBounds = new Rect(Position, _source.ClientSize);
                }

                if (FindScreen(window) is { } screen)
                {
                    window.Move(screen.WorkArea.X / scale, screen.WorkArea.Y / scale);
                    _source.Resize(screen.WorkArea.Width / scale, screen.WorkArea.Height / scale);
                }
            }
            else if (state == WindowState.Normal && !_restoreBounds.IsEmpty)
            {
                Rect restore = _restoreBounds;
                _restoreBounds = Rect.Empty;
                window.Move(restore.X, restore.Y);
                _source.Resize(restore.Width, restore.Height);
            }
        }

        /// <summary>
        /// <c>Window.RestoreBounds</c>: the window's bounds while it is Normal, otherwise the bounds it goes back to
        /// (as the normal position of Win32's <c>GetWindowPlacement</c>); empty without a platform window.
        /// </summary>
        internal Rect RestoreBounds
        {
            get
            {
                if (_source?.Window is null)
                {
                    return Rect.Empty;
                }

                var current = new Rect(Position, _source.ClientSize);
                if (_window.WindowState == WindowState.Normal)
                {
                    return current;
                }

                if (!_restoreBounds.IsEmpty)
                {
                    return _restoreBounds;
                }

                return _normalBounds.IsEmpty ? current : _normalBounds;
            }
        }

        private void TrackNormalBounds()
        {
            if (_source?.Window is null || !_shown || _window.WindowState != WindowState.Normal)
            {
                return;
            }

            _pendingNormalBounds = new Rect(Position, _source.ClientSize);
            if (!_normalBoundsPosted)
            {
                _normalBoundsPosted = true;
                _window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(CommitNormalBounds));
            }
        }

        private void CommitNormalBounds()
        {
            _normalBoundsPosted = false;
            if (!_pendingNormalBounds.IsEmpty && _source?.Window is not null && _window.WindowState == WindowState.Normal)
            {
                _normalBounds = _pendingNormalBounds;
            }

            _pendingNormalBounds = Rect.Empty;
        }

        /// <summary>Gets the client area's position in logical screen units.</summary>
        internal Point Position
        {
            get
            {
                if (_source?.Window is not { } window)
                {
                    return default;
                }

                return new Point(window.ScreenPosition.X / window.Scale, window.ScreenPosition.Y / window.Scale);
            }
        }

        public void Dispose()
        {
            UnwatchOpacity();
            UnwatchScreens();
            PlatformPresentationSource source = _source;
            _source = null;
            if (source is not null)
            {
                source.Closing -= OnClosing;
                source.Closed -= OnClosed;
                source.ActivationChanged -= OnActivationChanged;
                source.ClientSizeChanged -= OnClientSizeChanged;
                source.Moved -= OnMoved;
                source.StateChanged -= OnStateChanged;
                source.Dispose();
            }
        }

        /// <summary>Applies <see cref="Window.WindowStartupLocation"/> once the first layout gave the window its size.</summary>
        private void PlaceAtStartup()
        {
            IPlatformWindow window = _source.Window;
            Size size = _source.ClientSize;
            Point? position = null;
            switch (_window.WindowStartupLocation)
            {
                case WindowStartupLocation.CenterOwner when _window.Owner?.PlatformHost?.Source?.Window is { } owner:
                    {
                        double scale = owner.Scale;
                        double x = owner.ScreenPosition.X / scale;
                        double y = owner.ScreenPosition.Y / scale;
                        position = new Point(
                            x + (((owner.ClientSize.Width / scale) - size.Width) / 2),
                            y + (((owner.ClientSize.Height / scale) - size.Height) / 2));
                        break;
                    }

                case WindowStartupLocation.CenterOwner:
                case WindowStartupLocation.CenterScreen:
                    if (FindScreen(window) is { } screen)
                    {
                        double scale = window.Scale;
                        position = new Point(
                            (screen.WorkArea.X / scale) + (((screen.WorkArea.Width / scale) - size.Width) / 2),
                            (screen.WorkArea.Y / scale) + (((screen.WorkArea.Height / scale) - size.Height) / 2));
                    }

                    break;
            }

            if (position is { } p)
            {
                window.Move(Math.Round(p.X), Math.Round(p.Y));
            }

            // Where the screen is a page (a phone's): no larger than it, inside it (PlatformWindowHost.KeepOnScreen.cs).
            PlaceOnScreen();

            // As Win32 after CreateWindow: Left and Top report where the window is (also when it starts maximized).
            _window.OnPlatformPlaced(Position);
        }

        private static Screen? FindScreen(IPlatformWindow window)
        {
            IReadOnlyList<Screen> screens = global::WpfNt.Platform.PlatformServices.Current.Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                return null;
            }

            global::WpfNt.Platform.Windowing.PixelPoint origin = window.ScreenPosition;
            foreach (Screen screen in screens)
            {
                if (origin.X >= screen.Bounds.X && origin.Y >= screen.Bounds.Y && origin.X < screen.Bounds.X + screen.Bounds.Width && origin.Y < screen.Bounds.Y + screen.Bounds.Height)
                {
                    return screen;
                }
            }

            return screens[0];
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            // The window decides (Closing event, then disposal through Window.InternalDispose).
            e.Cancel = true;
            _window.Dispatcher.BeginInvoke(new Action(_window.Close));
        }

        private void OnClosed(object sender, EventArgs e)
        {
            UnwatchOpacity();
            UnwatchScreens();
            _source = null;
        }

        private void OnActivationChanged(bool active) => _window.HandleActivate(active);

        private void OnClientSizeChanged(Size size)
        {
            // As Win32's WM_SIZING: a user resize ends size to content.
            if (_source is { IsResizingFromCode: false } && _shown && !_showing && _window.SizeToContent != SizeToContent.Manual)
            {
                _window.SizeToContent = SizeToContent.Manual;
            }

            OnResizedOnScreen(size);
            _window.OnPlatformResized(size);
            TrackNormalBounds();
        }

        private void OnMoved(Point position)
        {
            _window.OnPlatformMoved(position);
            TrackNormalBounds();
        }

        // As WM_SIZE with SIZE_MAXIMIZED/SIZE_MINIMIZED/SIZE_RESTORED: the user changed the state with the system's
        // controls; WindowState follows (applying it again to the platform window changes nothing).
        private void OnStateChanged(global::WpfNt.Platform.Windowing.PlatformWindowState state)
        {
            WindowState windowState = state switch
            {
                global::WpfNt.Platform.Windowing.PlatformWindowState.Maximized => WindowState.Maximized,
                global::WpfNt.Platform.Windowing.PlatformWindowState.Minimized => WindowState.Minimized,
                _ => WindowState.Normal,
            };
            if (windowState != WindowState.Normal)
            {
                // The size the window manager gave the window for this state came before the state.
                _pendingNormalBounds = Rect.Empty;
            }

            if (_window.WindowState != windowState)
            {
                _stateFromPlatform = true;
                try
                {
                    _window.SetCurrentValue(Window.WindowStateProperty, windowState);
                }
                finally
                {
                    _stateFromPlatform = false;
                }
            }

            _appliedState = windowState;
        }

        /// <summary>
        /// The size of a window that sets no Width or Height: 800 x 600, or, with the AppContext switch
        /// <see cref="DefaultSizeFromWorkAreaSwitch"/> (the desktop runtime for applications built for Windows sets it),
        /// the size Win32 gives a window created with CW_USEDEFAULT, as WPF does on Windows: three quarters of the
        /// primary screen's work area. Applications written for that (LINQPad) lay their toolbars out for it.
        /// </summary>
        internal static (double Width, double Height) DefaultSize()
        {
            if (AppContext.TryGetSwitch(DefaultSizeFromWorkAreaSwitch, out bool fromWorkArea) && fromWorkArea)
            {
                IReadOnlyList<Screen> screens = global::WpfNt.Platform.PlatformServices.Current.Screens?.All;
                if (screens is { Count: > 0 })
                {
                    Screen screen = screens[0];
                    double scale = screen.Scale > 0 ? screen.Scale : 1;
                    double width = Math.Floor(screen.WorkArea.Width / scale * 3 / 4);
                    double height = Math.Floor(screen.WorkArea.Height / scale * 3 / 4);
                    if (width >= 1 && height >= 1)
                    {
                        return (width, height);
                    }
                }
            }

            return (DefaultWidth, DefaultHeight);
        }

        private static double Pick(double value, double min, double max, double fallback)
        {
            double result = double.IsNaN(value) ? fallback : value;
            if (!double.IsNaN(min))
            {
                result = Math.Max(result, min);
            }

            if (!double.IsNaN(max) && !double.IsPositiveInfinity(max))
            {
                result = Math.Min(result, max);
            }

            return result;
        }
    }
}
