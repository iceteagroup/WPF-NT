// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Threading;
using MS.Internal;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using Screen = global::WpfNt.Platform.Screen;

namespace MS.Internal.WpfNt.Hosting
{
    // Windows kept on the screen where the platform asks for it (IWindowingPlatform.KeepsWindowsOnScreen: the remote and
    // browser backends, where the screen is a page that can be as small as a phone; docs/REMOTE.md and docs/WASM.md,
    // "Dialogs and other windows"): dialogs, owned and other windows open centered on the work area when they do not fit
    // where they would open, never larger than it (as far as MinWidth/MinHeight allow), with their caption on screen,
    // and are fitted again when the screen changes its size. The page itself (the main window) is not one of them.
    internal sealed partial class PlatformWindowHost
    {
        // Placed on the screen once (the first show).
        private bool _placedOnScreen;

        // The position the window was centered at: a window still there is centered again when the screen changes.
        private Point? _centeredAt;

        // The client size the application (or the user, resizing) asked for, a dimension the window does not size to
        // its content: a window shrunk to a small screen grows back to it when the screen grows (a phone rotated).
        private Size _desiredSize;

        // The window is being fitted (its size is not one the application asked for).
        private bool _fitting;

        // The size the window was fitted to: reported again (the window shown), it is not a size the user chose.
        private Size _fittedSize;

        private bool _watchingScreens;

        /// <summary>
        /// Gets the largest client size of a window kept on the screen (the work area less the platform's frame), or
        /// null: <see cref="Window.GetWindowMinMax"/> lays the window out no larger.
        /// </summary>
        internal Size? ScreenLimit { get; private set; }

        private bool KeepsOnScreen =>
            _source?.Window is { IsApplicationSurface: false }
            && global::WpfNt.Platform.PlatformServices.Current.Windowing?.KeepsWindowsOnScreen == true;

        /// <summary>The part of the primary screen's work area the client area can take (the frame's caption on screen), in logical units.</summary>
        private static Rect ClientArea(IPlatformWindow window)
        {
            IReadOnlyList<Screen> screens = global::WpfNt.Platform.PlatformServices.Current.Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                return Rect.Empty;
            }

            Screen screen = screens[0];
            double scale = window.Scale > 0 ? window.Scale : 1;
            global::WpfNt.Platform.Windowing.PlatformFrameExtents frame = window.FrameExtents ?? default;
            double left = (screen.WorkArea.X + frame.Left) / scale, top = (screen.WorkArea.Y + frame.Top) / scale;
            double width = (screen.WorkArea.Width - frame.Left - frame.Right) / scale;
            double height = (screen.WorkArea.Height - frame.Top - frame.Bottom) / scale;
            return width > 0 && height > 0 ? new Rect(left, top, width, height) : Rect.Empty;
        }

        /// <summary>
        /// The first show, once the window has its size and start position: made no larger than the work area and
        /// moved inside it, centered when it does not fit where it would open (unless the application placed it).
        /// </summary>
        private void PlaceOnScreen()
        {
            if (!KeepsOnScreen || _placedOnScreen)
            {
                return;
            }

            _placedOnScreen = true;
            _desiredSize = _source.ClientSize;
            WatchScreens();
            if (_window.WindowState == WindowState.Normal)
            {
                bool placedByApplication = _window.WindowStartupLocation == WindowStartupLocation.Manual && !double.IsNaN(_window.Left) && !double.IsNaN(_window.Top);
                FitToScreen(center: placedByApplication ? false : null);
            }
        }

        /// <summary>
        /// Fits the window in the work area at the size it was asked to have, as far as it fits; <paramref name="center"/>
        /// true centers it, false only moves it inside, null centers it when its size changed or it is not inside.
        /// </summary>
        private void FitToScreen(bool? center)
        {
            IPlatformWindow window = _source?.Window;
            Rect area = window is null ? Rect.Empty : ClientArea(window);
            if (area.IsEmpty)
            {
                return;
            }

            ScreenLimit = area.Size;
            Size before = _source.ClientSize;
            Size size = before;
            SizeToContent sizeToContent = _window.SizeToContent;
            if ((sizeToContent & SizeToContent.Width) == 0)
            {
                size.Width = Math.Max(Math.Min(_desiredSize.Width, area.Width), _window.MinWidth);
            }

            if ((sizeToContent & SizeToContent.Height) == 0)
            {
                size.Height = Math.Max(Math.Min(_desiredSize.Height, area.Height), _window.MinHeight);
            }

            _fitting = true;
            try
            {
                if (Math.Abs(size.Width - before.Width) > 0.5 || Math.Abs(size.Height - before.Height) > 0.5)
                {
                    _source.Resize(size.Width, size.Height);
                }

                // The content lays itself out at the new limit (a window sized to its content takes the size it gets).
                _window.InvalidateMeasure();
                _source.UpdateLayout();
            }
            finally
            {
                _fitting = false;
            }

            Size client = _source.ClientSize;
            _fittedSize = client;
            Point position = Position;
            bool resized = Math.Abs(client.Width - before.Width) > 0.5 || Math.Abs(client.Height - before.Height) > 0.5;
            bool inside = position.X >= area.X - 0.5 && position.Y >= area.Y - 0.5
                && position.X + client.Width <= area.Right + 0.5 && position.Y + client.Height <= area.Bottom + 0.5;
            bool centering = center ?? (resized || !inside);
            Rect bounds = Constrain(new Rect(position, client), area, centering);
            if (Math.Abs(bounds.X - position.X) > 0.5 || Math.Abs(bounds.Y - position.Y) > 0.5)
            {
                window.Move(Math.Round(bounds.X), Math.Round(bounds.Y));
            }

            // Centered here, or where the window opened (on its owner, the page): kept centered when the screen changes.
            _centeredAt = centering || IsCentered(new Rect(Position, client), area) ? Position : null;
        }

        /// <summary>
        /// <paramref name="bounds"/> moved inside <paramref name="area"/>, centered when <paramref name="center"/>; a
        /// window larger than the area (its minimum size) keeps its top-left corner (the caption) on screen.
        /// </summary>
        internal static Rect Constrain(Rect bounds, Rect area, bool center)
        {
            double x = center ? area.X + ((area.Width - bounds.Width) / 2) : bounds.X;
            double y = center ? area.Y + ((area.Height - bounds.Height) / 2) : bounds.Y;
            x = Math.Max(area.X, Math.Min(x, area.Right - bounds.Width));
            y = Math.Max(area.Y, Math.Min(y, area.Bottom - bounds.Height));
            return new Rect(x, y, bounds.Width, bounds.Height);
        }

        private static bool IsCentered(Rect bounds, Rect area) =>
            Math.Abs(bounds.X + (bounds.Width / 2) - (area.X + (area.Width / 2))) <= 2
            && Math.Abs(bounds.Y + (bounds.Height / 2) - (area.Y + (area.Height / 2))) <= 2;

        private bool IsAtCenteredPosition => _centeredAt is { } at && Math.Abs(at.X - Position.X) <= 1 && Math.Abs(at.Y - Position.Y) <= 1;

        /// <summary>A size set by code on a window kept on the screen: the size to keep, no larger than the work area.</summary>
        private void TrackDesiredSize(double width, double height)
        {
            if (!_placedOnScreen || _window.WindowState != WindowState.Normal || !KeepsOnScreen)
            {
                return;
            }

            _desiredSize = new Size(double.IsNaN(width) ? _desiredSize.Width : width, double.IsNaN(height) ? _desiredSize.Height : height);
        }

        /// <summary>The user resized the window: the size to keep when the screen changes.</summary>
        private void OnResizedOnScreen(Size size)
        {
            if (_placedOnScreen && !_fitting && _source is { IsResizingFromCode: false } && _window.WindowState == WindowState.Normal
                && (Math.Abs(size.Width - _fittedSize.Width) > 0.5 || Math.Abs(size.Height - _fittedSize.Height) > 0.5))
            {
                _desiredSize = size;
            }
        }

        /// <summary>A position set by code on a window kept on the screen: moved inside the work area.</summary>
        private Point ConstrainPosition(Point position)
        {
            if (!_placedOnScreen || !KeepsOnScreen || _source?.Window is not { } window)
            {
                return position;
            }

            Rect area = ClientArea(window);
            return area.IsEmpty ? position : Constrain(new Rect(position, _source.ClientSize), area, center: false).Location;
        }

        private void WatchScreens()
        {
            if (!_watchingScreens && global::WpfNt.Platform.PlatformServices.Current.Screens is { } screens)
            {
                _watchingScreens = true;
                screens.Changed += OnScreensChanged;
            }
        }

        private void UnwatchScreens()
        {
            if (_watchingScreens)
            {
                _watchingScreens = false;
                if (global::WpfNt.Platform.PlatformServices.Current.Screens is { } screens)
                {
                    screens.Changed -= OnScreensChanged;
                }
            }
        }

        /// <summary>
        /// The screen changed its size (the page was resized, a phone rotated): fitted again, centered again when the
        /// window is still where it was centered.
        /// </summary>
        private void OnScreensChanged(object sender, EventArgs e)
        {
            // Whether it is centered is seen now, before the platform moves its windows into the new screen.
            bool? centered = _window.Dispatcher.CheckAccess() ? IsAtCenteredPosition : null;
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
            {
                if (_source is { IsDisposed: false, IsShown: true } && _shown && _window.WindowState == WindowState.Normal && KeepsOnScreen)
                {
                    FitToScreen(center: centered ?? IsAtCenteredPosition);
                }
            }));
        }
    }
}
