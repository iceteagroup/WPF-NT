// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using PlatformFrameEdges = global::WpfNt.Platform.Windowing.PlatformFrameEdges;
using PlatformHitTest = global::WpfNt.Platform.Windowing.PlatformHitTest;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// <see cref="WindowChrome"/> on a platform window: what <c>WindowChromeWorker</c> does with window messages on
    /// Win32. The platform window gets custom chrome (<c>IPlatformWindow.SetChrome</c>: the client area covers the frame,
    /// the glass frame extends into it) and asks this object what is under the pointer: an element with
    /// <see cref="WindowChrome.GetIsHitTestVisibleInChrome"/> is client area (a maximize button bound to
    /// <see cref="SystemCommands.MaximizeWindowCommand"/> or <see cref="SystemCommands.RestoreWindowCommand"/> is reported
    /// as the maximize button, for Windows 11's snap layouts), an element with a
    /// <see cref="WindowChrome.GetResizeGripDirection"/> resizes, and the rest is the caption or the resize border
    /// (<c>CaptionHeight</c>, <c>ResizeBorderThickness</c>), as <c>WindowChromeWorker._HitTestNca</c>.
    /// </summary>
    internal sealed class PlatformWindowChrome
    {
        private readonly Window _window;
        private WindowChrome _chrome;
        private PlatformPresentationSource _attached;
        private bool _applied;

        internal PlatformWindowChrome(Window window)
        {
            _window = window;
            _window.Closed += (_, _) => Detach();
        }

        /// <summary>Sets the window's chrome (null: the system's frame), applied now if the window is shown.</summary>
        internal void SetChrome(WindowChrome chrome)
        {
            _chrome = chrome;
            Apply();
        }

        /// <summary>Applies the chrome's changed properties (glass, frame edges).</summary>
        internal void Update() => Apply();

        /// <summary>Applies the chrome to the window's platform window, once it has one (called again when it is shown).</summary>
        internal void Apply()
        {
            PlatformPresentationSource source = _window.PlatformHost?.Source;
            if (source?.Window is not { } platformWindow)
            {
                return;
            }

            _attached = source;
            if (_chrome is null)
            {
                if (_applied)
                {
                    _applied = false;
                    source.ChromeHitTest = null;
                    platformWindow.SetChrome(null);
                    source.Target.PlatformBackgroundColor = SystemColors.WindowColor;
                }

                return;
            }

            Thickness glass = _chrome.GlassFrameThickness;
            var chrome = new global::WpfNt.Platform.Windowing.PlatformWindowChrome
            {
                SheetOfGlass = glass.Left < 0 || glass.Top < 0 || glass.Right < 0 || glass.Bottom < 0,
                GlassLeft = Math.Max(0, glass.Left),
                GlassTop = Math.Max(0, glass.Top),
                GlassRight = Math.Max(0, glass.Right),
                GlassBottom = Math.Max(0, glass.Bottom),
                NonClientFrameEdges = (PlatformFrameEdges)(int)_chrome.NonClientFrameEdges,
                CaptionHeight = _chrome.CaptionHeight,
                UseSystemCaptionButtons = _chrome.UseAeroCaptionButtons && _window.WindowStyle != WindowStyle.None,
            };
            if (!platformWindow.SetChrome(chrome))
            {
                return;
            }

            _applied = true;
            source.ChromeHitTest = HitTest;

            // As WindowChromeWorker: the window's background shows the glass where WPF draws nothing.
            if (chrome.HasGlass)
            {
                source.Target.PlatformBackgroundColor = Colors.Transparent;
            }
        }

        private void Detach()
        {
            if (_attached is not null)
            {
                _attached.ChromeHitTest = null;
                _attached = null;
            }
        }

        /// <summary>What is under a point of the window (logical units, client area).</summary>
        internal PlatformHitTest HitTest(Point point)
        {
            WindowChrome chrome = _chrome;
            if (chrome is null)
            {
                return PlatformHitTest.Client;
            }

            // The app asking for content to be client takes precedence over everything (WindowChromeWorker).
            if (_window.InputHitTest(point) is IInputElement element)
            {
                if (WindowChrome.GetIsHitTestVisibleInChrome(element))
                {
                    return IsMaximizeButton(element) ? PlatformHitTest.MaximizeButton : PlatformHitTest.Client;
                }

                ResizeGripDirection direction = WindowChrome.GetResizeGripDirection(element);
                if (direction != ResizeGripDirection.None)
                {
                    return FromGripDirection(direction, _window.FlowDirection == FlowDirection.RightToLeft);
                }
            }

            Size size = _window.PlatformHost?.Source?.ClientSize ?? new Size(_window.ActualWidth, _window.ActualHeight);
            return HitTestFrame(new Rect(size), point, chrome.CaptionHeight, chrome.ResizeBorderThickness, _window.ResizeMode);
        }

        /// <summary>
        /// The caption and resize border of a window's rectangle (<c>WindowChromeWorker._HitTestNca</c>): the top band of
        /// the resize border plus the caption height is the caption, but for the resize border itself; the corners
        /// resize diagonally. A window that cannot be resized has no resize border.
        /// </summary>
        internal static PlatformHitTest HitTestFrame(Rect window, Point point, double captionHeight, Thickness border, ResizeMode resizeMode)
        {
            int row = 1;
            int column = 1;
            bool onResizeBorder = false;
            if (point.Y >= window.Top && point.Y < window.Top + border.Top + captionHeight)
            {
                onResizeBorder = point.Y < window.Top + border.Top;
                row = 0;
            }
            else if (point.Y < window.Bottom && point.Y >= window.Bottom - (int)border.Bottom)
            {
                row = 2;
            }

            if (point.X >= window.Left && point.X < window.Left + (int)border.Left)
            {
                column = 0;
            }
            else if (point.X < window.Right && point.X >= window.Right - border.Right)
            {
                column = 2;
            }

            bool inCaptionBand = row == 0;

            // In the caption's height but below the top resize border: resize left-right, not diagonally.
            if (row == 0 && column != 1 && !onResizeBorder)
            {
                row = 1;
            }

            PlatformHitTest hit = (row, column) switch
            {
                (0, 0) => PlatformHitTest.TopLeft,
                (0, 1) => onResizeBorder ? PlatformHitTest.Top : PlatformHitTest.Caption,
                (0, 2) => PlatformHitTest.TopRight,
                (1, 0) => PlatformHitTest.Left,
                (1, 2) => PlatformHitTest.Right,
                (2, 0) => PlatformHitTest.BottomLeft,
                (2, 1) => PlatformHitTest.Bottom,
                (2, 2) => PlatformHitTest.BottomRight,
                _ => PlatformHitTest.Client,
            };

            // A window the user cannot resize: its borders are the caption (top) or the client area.
            if (resizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize && hit is not (PlatformHitTest.Caption or PlatformHitTest.Client))
            {
                hit = inCaptionBand ? PlatformHitTest.Caption : PlatformHitTest.Client;
            }

            return hit;
        }

        internal static PlatformHitTest FromGripDirection(ResizeGripDirection direction, bool rightToLeft) => direction switch
        {
            ResizeGripDirection.Bottom => PlatformHitTest.Bottom,
            ResizeGripDirection.BottomLeft => rightToLeft ? PlatformHitTest.BottomRight : PlatformHitTest.BottomLeft,
            ResizeGripDirection.BottomRight => rightToLeft ? PlatformHitTest.BottomLeft : PlatformHitTest.BottomRight,
            ResizeGripDirection.Left => rightToLeft ? PlatformHitTest.Right : PlatformHitTest.Left,
            ResizeGripDirection.Right => rightToLeft ? PlatformHitTest.Left : PlatformHitTest.Right,
            ResizeGripDirection.Top => PlatformHitTest.Top,
            ResizeGripDirection.TopLeft => rightToLeft ? PlatformHitTest.TopRight : PlatformHitTest.TopLeft,
            ResizeGripDirection.TopRight => rightToLeft ? PlatformHitTest.TopLeft : PlatformHitTest.TopRight,
            _ => PlatformHitTest.Nowhere,
        };

        // A button (or an element in one) whose command maximizes or restores the window.
        private static bool IsMaximizeButton(IInputElement element)
        {
            for (DependencyObject d = element as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is ICommandSource { Command: { } command })
                {
                    return command == SystemCommands.MaximizeWindowCommand || command == SystemCommands.RestoreWindowCommand;
                }

                if (d is Window)
                {
                    break;
                }
            }

            return false;
        }
    }
}
