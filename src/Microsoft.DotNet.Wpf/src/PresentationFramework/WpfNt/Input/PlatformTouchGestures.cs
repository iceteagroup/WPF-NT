// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MS.Internal.WpfNt.Hosting;
using WpfNt.Platform.Windowing;

namespace WpfNt.Windows.Input
{
    /// <summary>
    /// The touch recognizer (<see cref="TouchGestures"/>) of a window whose backend delivers raw fingers through
    /// <c>IPlatformWindowClient.OnTouch</c> (Wayland's <c>wl_touch</c>, the native Windows backend's pointer messages, the
    /// headless platform): one window, positions in its device pixels, the mouse straight to the window's mouse input
    /// (marked as touch). A desktop backend does not pan scroll viewers itself: they pan through WPF's manipulation where
    /// their <c>PanningMode</c> says so, as on Windows.
    /// </summary>
    internal sealed class PlatformTouchGestures : IPlatformTouchRecognizer, ITouchGestureHost
    {
        private readonly PlatformPresentationSource _source;
        private readonly TouchGestures _gestures;

        private PlatformTouchGestures(PlatformPresentationSource source)
        {
            _source = source;
            _gestures = new TouchGestures(this);
        }

        /// <summary>Makes it the recognizer of every window that gets raw fingers (PresentationCore's hook).</summary>
        [ModuleInitializer]
        internal static void Register() => PlatformTouchInput.RecognizerFactory = static source => new PlatformTouchGestures(source);

        int IPlatformTouchRecognizer.ActiveCount => _gestures.FingerCount;

        void IPlatformTouchRecognizer.Report(in TouchEvent e)
        {
            switch (e.Kind)
            {
                case TouchEventKind.Down:
                    _gestures.Down(e.Id, e.X, e.Y, e.Timestamp);
                    break;
                case TouchEventKind.Move:
                    _gestures.Move(e.Id, e.X, e.Y, e.Timestamp);
                    break;
                case TouchEventKind.Up:
                    _gestures.Up(e.Id, e.X, e.Y, e.Timestamp);
                    break;
                default:
                    _gestures.Cancel(e.Id, e.X, e.Y, e.Timestamp);
                    break;
            }
        }

        void IPlatformTouchRecognizer.CancelAll()
        {
            _gestures.StopFling();
        }

        private double WindowScale => _source.Window is { Scale: > 0 } window ? window.Scale : 1;

        double ITouchGestureHost.Scale => WindowScale;

        object? ITouchGestureHost.WindowAt(double x, double y) => _source;

        PresentationSource? ITouchGestureHost.SourceOf(object window) =>
            !_source.IsDisposed && _source.IsInputEnabled && _source.RootVisual is not null ? _source : null;

        Point ITouchGestureHost.ToClient(object window, double x, double y) => new(x / WindowScale, y / WindowScale);

        double ITouchGestureHost.WindowScale(object window) => WindowScale;

        bool ITouchGestureHost.PansScrollViewers => false;

        void ITouchGestureHost.SendPointer(int kind, double x, double y, int button, int time, int clicks)
        {
            if (_source.IsDisposed || (!_source.IsInputEnabled && kind is 0 or 1))
            {
                return;
            }

            PointerButton pointerButton = button == 2 ? PointerButton.Right : PointerButton.Left;
            PointerEvent e = kind switch
            {
                0 => new PointerEvent(PointerEventKind.Move, x, y, PointerButton.None, 0, 0, 0, KeyModifiers.None, time),
                1 => new PointerEvent(PointerEventKind.ButtonDown, x, y, pointerButton, clicks, 0, 0, KeyModifiers.None, time),
                _ => new PointerEvent(PointerEventKind.ButtonUp, x, y, pointerButton, 1, 0, 0, KeyModifiers.None, time),
            };
            _source.MouseProvider.Report(e with { Source = PointerSource.Touch });
            if (kind == 0)
            {
                // The mouse that appears where the finger went down has not hit-tested yet.
                Mouse.PrimaryDevice.Synchronize();
            }
            else if (kind >= 2 && button == 0)
            {
                // No hover on a touch screen: the pointer leaves when the finger is lifted.
                ((ITouchGestureHost)this).Leave();
            }
        }

        void ITouchGestureHost.Leave()
        {
            if (!_source.IsDisposed)
            {
                _source.MouseProvider.Report(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, KeyModifiers.None, Environment.TickCount) { Source = PointerSource.Touch });
            }
        }

        ITouchPanTarget? ITouchGestureHost.FindPan(object window, Visual root, Point client, Action<int> wheel) => null;
    }
}
