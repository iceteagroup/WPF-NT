// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using PlatformWindowKind = global::WpfNt.Platform.Windowing.PlatformWindowKind;
using PlatformWindowOptions = global::WpfNt.Platform.Windowing.PlatformWindowOptions;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The window of a <c>Popup</c> outside Win32 (what <c>Popup.PopupSecurityHelper</c> builds as an HwndSource): an
    /// undecorated platform window owned by the placement target's window, sized to its content, never activated.
    /// Positions and sizes are in device pixels, as the popup computes them.
    /// </summary>
    internal sealed class PlatformPopupWindow : IDisposable
    {
        private readonly AutoResizedEventHandler _autoResized;
        private PlatformPresentationSource _source;

        internal PlatformPopupWindow(int x, int y, Visual mainTreeVisual, bool transparent, AutoResizedEventHandler autoResized)
        {
            _autoResized = autoResized;
            IPlatformWindow owner = (mainTreeVisual is null ? null : PresentationSource.CriticalFromVisual(mainTreeVisual) as PlatformPresentationSource)?.Window;
            double scale = owner?.Scale ?? 1.0;

            // Platforms that show per-pixel alpha (X11 with a compositing manager) get a transparent popup: the
            // theme's rounded menus and drop shadows over whatever is below.
            bool alpha = transparent && global::WpfNt.Platform.PlatformServices.Current.Windowing?.SupportsTransparency == true;
            var options = new PlatformWindowOptions
            {
                Kind = PlatformWindowKind.Popup,
                Owner = owner,
                Width = 1,
                Height = 1,
                Position = (x / scale, y / scale),
                Resizable = false,
                Transparent = alpha,
            };
            _source = new PlatformPresentationSource(options) { PlatformSizeToContent = SizeToContent.WidthAndHeight };

            // Elsewhere platform surfaces are opaque: transparent popups are cleared with the background of the window
            // they open over (a theme's rounded menus and their shadows then sit on the right color), else the system
            // window color.
            _source.Target.PlatformBackgroundColor = alpha ? Colors.Transparent : transparent ? UnderlyingColor(mainTreeVisual) : Colors.Black;
            _source.ContentAutoResized += OnAutoResized;
        }

        // The opaque background color of the window (or root element) hosting the popup's placement target.
        private static Color UnderlyingColor(Visual mainTreeVisual)
        {
            Visual root = mainTreeVisual is null ? null : PresentationSource.CriticalFromVisual(mainTreeVisual)?.RootVisual;
            Brush background = root switch
            {
                System.Windows.Controls.Control control => control.Background,
                System.Windows.Controls.Panel panel => panel.Background,
                System.Windows.Controls.Border border => border.Background,
                _ => null,
            };
            return background is SolidColorBrush { Color.A: 255 } solid ? solid.Color : SystemColors.WindowColor;
        }

        internal bool IsAlive => _source is { IsDisposed: false };

        internal PlatformPresentationSource Source => _source;

        internal void SetRootVisual(Visual visual)
        {
            if (_source is not null)
            {
                _source.RootVisual = visual;
            }
        }

        private static readonly bool s_trace = Environment.GetEnvironmentVariable("WPFNT_TRACE_POPUP") is not null;

        internal void Show()
        {
            if (s_trace)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT popup show: {GetWindowRect()} root={_source?.RootVisual}");
            }

            _source?.Window?.SetRole(RoleOf(_source.RootVisual));
            _source?.Show(activate: false);
        }

        // What the popup is for (EWMH window types on X11): a tooltip, a context menu, a submenu or menu bar menu, a
        // combo box's list, or a popup of no particular kind.
        private static global::WpfNt.Platform.Windowing.PlatformWindowRole RoleOf(Visual rootVisual)
        {
            var popupRoot = rootVisual as System.Windows.Controls.Primitives.PopupRoot;
            UIElement child = popupRoot?.Child;
            System.Windows.Controls.Primitives.Popup popup = popupRoot?.Parent as System.Windows.Controls.Primitives.Popup;
            return child switch
            {
                System.Windows.Controls.ToolTip => global::WpfNt.Platform.Windowing.PlatformWindowRole.ToolTip,
                System.Windows.Controls.ContextMenu => global::WpfNt.Platform.Windowing.PlatformWindowRole.Menu,
                _ => popup?.TemplatedParent switch
                {
                    System.Windows.Controls.MenuItem => global::WpfNt.Platform.Windowing.PlatformWindowRole.DropDownMenu,
                    System.Windows.Controls.ComboBox => global::WpfNt.Platform.Windowing.PlatformWindowRole.ComboBox,
                    _ => global::WpfNt.Platform.Windowing.PlatformWindowRole.Normal,
                },
            };
        }

        internal void Hide()
        {
            if (s_trace)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine("WPF NT popup hide");
            }

            _source?.Hide();
        }

        internal void SetPosition(bool position, int x, int y, bool size, int width, int height)
        {
            IPlatformWindow window = _source?.Window;
            if (window is null)
            {
                return;
            }

            double scale = window.Scale;
            if (s_trace)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT popup pos: position={position} {x},{y} size={size} {width}x{height}");
            }

            if (position)
            {
                window.Move(x / scale, y / scale);
            }

            if (size)
            {
                window.Resize(width / scale, height / scale);
            }
        }

        /// <summary>Gets the window's bounds on the screen, in device pixels.</summary>
        internal Rect GetWindowRect()
        {
            IPlatformWindow window = _source?.Window;
            if (window is null)
            {
                return Rect.Empty;
            }

            global::WpfNt.Platform.Windowing.PixelPoint origin = window.ScreenPosition;
            return new Rect(origin.X, origin.Y, window.ClientSize.Width, window.ClientSize.Height);
        }

        internal Matrix TransformToDevice => _source?.CompositionTarget is { IsDisposed: false } target ? target.TransformToDevice : Matrix.Identity;

        internal Matrix TransformFromDevice => _source?.CompositionTarget is { IsDisposed: false } target ? target.TransformFromDevice : Matrix.Identity;

        public void Dispose()
        {
            PlatformPresentationSource source = _source;
            _source = null;
            if (source is not null)
            {
                source.ContentAutoResized -= OnAutoResized;
                source.Dispose();
            }
        }

        private void OnAutoResized(Size size)
        {
            if (s_trace)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT popup autoresized: {size}");
            }

            _autoResized?.Invoke(this, new AutoResizedEventArgs(size));
        }
    }
}
