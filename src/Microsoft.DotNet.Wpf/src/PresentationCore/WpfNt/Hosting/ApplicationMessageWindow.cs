// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Threading;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using Win32Handles = global::WpfNt.Platform.Interop.Win32Handles;
using Win32ShowCommand = global::WpfNt.Platform.Interop.Win32ShowCommand;
using Win32Window = global::WpfNt.Platform.Interop.Win32Window;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The window of an <c>HwndSource</c> an application creates itself (<c>new HwndSource(parameters)</c>) outside
    /// Windows, where there is no Win32 window to create (docs/COMPATIBILITY.md, "HwndSource"). Applications create such
    /// sources for a window that only receives messages: a tray icon's callback window (WPF UI's NotifyIcon,
    /// Hardcodet's TaskbarIcon), hot keys, clipboard and session notifications. This is that window for the Win32
    /// compatibility layer: it has a handle (registered in <see cref="Win32Handles"/>, so <c>FindWindow</c>,
    /// <c>IsWindow</c>, <c>SendMessage</c> and <c>PostMessage</c> find it, and <c>HwndSource.FromHwnd</c> finds the
    /// source), the title the parameters give, and its messages go to the source's hooks (<c>AddHook</c>) on its
    /// dispatcher thread. It is never shown: content set as the source's <c>RootVisual</c> is not displayed.
    /// </summary>
    internal sealed class ApplicationMessageWindow : Win32Window, IDisposable
    {
        // Above the handles of the platforms' windows (X11 window ids are below 2^29) and within 32 bits, as HWNDs are.
        private static int s_next = 0x7F000000;

        private readonly HwndSource _source;
        private readonly Dispatcher _dispatcher;
        private string _title;
        private bool _disposed;

        internal ApplicationMessageWindow(HwndSource source, string title)
            : base((IntPtr)Interlocked.Add(ref s_next, 4), isPopup: false)
        {
            _source = source;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _title = title ?? string.Empty;
            Win32Handles.Register(this);
        }

        public override IPlatformWindow PlatformWindow => null;

        public override string Title
        {
            get => _title;
            set => _title = value ?? string.Empty;
        }

        public override bool IsVisible => false;

        public override void SetBounds(int? x, int? y, int? width, int? height)
        {
        }

        public override bool Show(Win32ShowCommand command) => false;

        public override bool Activate() => false;

        /// <summary>A message for the window (<c>SendMessage</c>): the source's hooks, on its dispatcher thread.</summary>
        public override bool SendMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (_disposed || _dispatcher.HasShutdownStarted)
            {
                return false;
            }

            (bool Handled, IntPtr Result) Deliver()
            {
                bool handled = false;
                IntPtr value = _source.IsDisposed ? IntPtr.Zero : _source.RaisePlatformHooks(message, wParam, lParam, ref handled);
                return (handled, value);
            }

            (bool h, IntPtr r) = _dispatcher.CheckAccess() ? Deliver() : _dispatcher.Invoke(Deliver);
            result = r;
            return h;
        }

        /// <summary>Runs an action on the window's dispatcher thread later (<c>PostMessage</c>).</summary>
        public override void Post(Action action)
        {
            if (!_disposed && !_dispatcher.HasShutdownStarted)
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
            }
        }

        /// <summary><c>DestroyWindow</c> and <c>WM_CLOSE</c>: the source is disposed, as its Win32 window would be destroyed.</summary>
        public override void Close() => Post(() => _source.Dispose());

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                Win32Handles.Unregister(this);
            }
        }
    }
}
