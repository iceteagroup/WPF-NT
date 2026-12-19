// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Threading;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using PlatformWindowState = global::WpfNt.Platform.Windowing.PlatformWindowState;
using Win32ShowCommand = global::WpfNt.Platform.Interop.Win32ShowCommand;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// A platform presentation source's window as a Win32 window (<c>WpfNt.Platform.Interop.Win32Handles</c>): its handle
    /// is the platform window's, which <c>WindowInteropHelper.Handle</c> returns, and the Win32 compatibility layer's
    /// <c>user32</c> functions read and change it through this. Popups use it as it is; <c>Window</c>s use
    /// PresentationFramework's subclass, which goes through the <c>Window</c> (visibility, state, title, owner).
    /// </summary>
    internal class PlatformSourceWin32Window : global::WpfNt.Platform.Interop.Win32Window
    {
        private readonly PlatformPresentationSource _source;

        internal PlatformSourceWin32Window(PlatformPresentationSource source, IntPtr handle, bool isPopup)
            : base(handle, isPopup)
        {
            _source = source;
        }

        internal PlatformPresentationSource Source => _source;

        public override IPlatformWindow PlatformWindow => _source.Window;

        public override string Title
        {
            get => Run(() => _source.Window?.Title ?? string.Empty);
            set => Run(() =>
            {
                if (_source.Window is { } window)
                {
                    window.Title = value ?? string.Empty;
                }
            });
        }

        public override bool IsVisible => _source.IsShown;

        public override bool IsEnabled => _source.IsInputEnabled;

        public override void SetBounds(int? x, int? y, int? width, int? height) => Run(() =>
        {
            if (_source.Window is not { } window)
            {
                return;
            }

            double scale = window.Scale <= 0 ? 1.0 : window.Scale;
            if (width is not null || height is not null)
            {
                window.Resize((width ?? window.ClientSize.Width) / scale, (height ?? window.ClientSize.Height) / scale);
            }

            if (x is not null || y is not null)
            {
                window.Move((x ?? window.ScreenPosition.X) / scale, (y ?? window.ScreenPosition.Y) / scale);
            }
        });

        public override bool Show(Win32ShowCommand command) => Run(() =>
        {
            bool wasVisible = _source.IsShown;
            switch (command)
            {
                case Win32ShowCommand.Hide:
                    _source.Hide();
                    break;
                case Win32ShowCommand.ShowMinimized:
                case Win32ShowCommand.Minimize:
                case Win32ShowCommand.ShowMinNoActive:
                    _source.Window?.SetState(PlatformWindowState.Minimized);
                    break;
                case Win32ShowCommand.ShowMaximized:
                    _source.Show(activate: true);
                    _source.Window?.SetState(PlatformWindowState.Maximized);
                    break;
                case Win32ShowCommand.Restore:
                    _source.Window?.SetState(PlatformWindowState.Normal);
                    _source.Show(activate: true);
                    break;
                case Win32ShowCommand.ShowNoActivate:
                case Win32ShowCommand.ShowNA:
                    _source.Show(activate: false);
                    break;
                default:
                    _source.Show(activate: !IsPopup);
                    break;
            }

            return wasVisible;
        });

        public override bool Activate() => Run(() =>
        {
            if (IsPopup || _source.Window is null || !_source.IsShown)
            {
                return false;
            }

            _source.Show(activate: true);
            return true;
        });

        /// <summary>
        /// <c>WM_NCLBUTTONDOWN</c> with <c>HTCAPTION</c> sent by the application. When the button went down in this
        /// window (MahApps.Metro moves a window so from its title bar's drag) it is what <c>Window.DragMove</c> does:
        /// the platform's move takes the button over and WPF gets its release, so the element that started the drag
        /// is not left pressed; where the platform has no move of its own, the window follows the pointer. When the
        /// button went down elsewhere (AvalonDock drags a floating window it just created), only the platform's move
        /// is started: the other window still owns the drag.
        /// </summary>
        public override bool BeginMove() => Run(() =>
        {
            if (IsPopup || _source.Window is null || !_source.IsShown)
            {
                return false;
            }

            if (!_source.MouseProvider.IsLeftButtonDownHere)
            {
                return _source.Window.BeginMove();
            }

            _source.DragMove();
            return true;
        });

        /// <summary><c>ReleaseCapture</c>: WPF gives up the mouse capture an element of this window holds.</summary>
        public override bool ReleaseCapture() => Run(() =>
        {
            if (System.Windows.Input.Mouse.Captured is null)
            {
                return false;
            }

            System.Windows.Input.Mouse.Capture(null);
            return true;
        });

        /// <summary>A message an application sends to the window (<c>SendMessage</c>): the source's hooks, on its thread.</summary>
        public override bool SendMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
        {
            (bool handled, IntPtr value) = Run(() =>
            {
                bool h = _source.SendApplicationMessage(message, wParam, lParam, out IntPtr r);
                return (h, r);
            });
            result = value;
            return handled;
        }

        /// <summary>Runs an action on the window's dispatcher thread later (<c>PostMessage</c>).</summary>
        public override void Post(Action action)
        {
            Dispatcher dispatcher = _source.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted)
            {
                return;
            }

            dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }

        /// <summary>SWP_FRAMECHANGED: the hooks are asked for the client area (WM_NCCALCSIZE), which tells custom chrome.</summary>
        public override void FrameChanged() => Run(() => _source.ProbeApplicationChrome());

        public override bool RequestAttention(bool attention) => Run(() => _source.Window?.RequestAttention(attention) ?? false);

        public override void SetTextInputArea(global::WpfNt.Platform.PixelRect area, int cursorOffset) => Run(() => _source.Window?.SetTextInputArea(area, cursorOffset));

        public override bool EndComposition(bool complete) => Run(() => _source.EndImeComposition(complete));

        /// <summary>Runs on the window's dispatcher thread (synchronously), as Win32 sends messages to the window's thread.</summary>
        protected T Run<T>(Func<T> action)
        {
            Dispatcher dispatcher = _source.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                return action();
            }

            return dispatcher.HasShutdownStarted ? default : dispatcher.Invoke(action);
        }

        /// <summary>Runs on the window's dispatcher thread (synchronously).</summary>
        protected void Run(Action action) => Run(() =>
        {
            action();
            return true;
        });
    }
}
