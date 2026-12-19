// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using Win32ShowCommand = global::WpfNt.Platform.Interop.Win32ShowCommand;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// A <see cref="Window"/>'s platform window as a Win32 window (<c>WpfNt.Platform.Interop.Win32Handles</c>): what
    /// <c>user32</c>'s <c>ShowWindow</c>, <c>SetWindowText</c>, <c>GetParent</c> and <c>SetForegroundWindow</c> do to an
    /// <c>HwndSource</c>'s window on Windows, which WPF then sees as messages, goes through the <see cref="Window"/> here
    /// (its <c>Visibility</c>, <c>WindowState</c>, <c>Title</c> follow).
    /// </summary>
    internal sealed class WindowWin32Window : PlatformSourceWin32Window
    {
        private readonly Window _window;

        internal WindowWin32Window(Window window, PlatformPresentationSource source)
            : base(source, source.Window?.Handle ?? IntPtr.Zero, isPopup: false)
        {
            _window = window;
        }

        public override string Title
        {
            get => Run(() => _window.Title ?? string.Empty);
            set => Run(() => _window.Title = value ?? string.Empty);
        }

        public override IntPtr Owner => Run(() => _window.Owner?.PlatformHost?.Source?.Window?.Handle ?? IntPtr.Zero);

        public override int State => Run(() => _window.WindowState switch
        {
            WindowState.Minimized => 1,
            WindowState.Maximized => 2,
            _ => 0,
        });

        public override bool IsTopmost => Run(() => _window.Topmost);

        public override bool Show(Win32ShowCommand command) => Run(() =>
        {
            bool wasVisible = _window.IsVisible;
            switch (command)
            {
                case Win32ShowCommand.Hide:
                    _window.Hide();
                    break;
                case Win32ShowCommand.ShowMinimized:
                case Win32ShowCommand.Minimize:
                case Win32ShowCommand.ShowMinNoActive:
                    _window.WindowState = WindowState.Minimized;
                    break;
                case Win32ShowCommand.ShowMaximized:
                    _window.Show();
                    _window.WindowState = WindowState.Maximized;
                    break;
                case Win32ShowCommand.Restore:
                    _window.WindowState = WindowState.Normal;
                    _window.Show();
                    break;
                default:
                    _window.Show();
                    break;
            }

            return wasVisible;
        });

        public override bool Activate() => Run(() => _window.IsVisible && _window.Activate());

        public override void Close() => Run(() => _window.Close());
    }
}
