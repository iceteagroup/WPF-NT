// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SD = System.Drawing;

namespace System.Windows.Forms.Integration;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

/// <summary>
/// The WPF element of a <see cref="SurfaceWindow"/>: draws the last frame winforms-nt presented and forwards its WPF
/// mouse, keyboard, text and focus events to winforms-nt. Its <see cref="Overlay"/> canvas holds the WPF content of
/// the <see cref="ElementHost"/> controls shown on the surface, above the winforms-nt pixels.
/// </summary>
internal sealed class SurfaceElement : FrameworkElement
{
    private readonly SurfaceWindow _window;
    private readonly Canvas _overlay = new() { ClipToBounds = true };

    internal SurfaceElement(SurfaceWindow window)
    {
        _window = window;
        Focusable = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        AddVisualChild(_overlay);
        AddLogicalChild(_overlay);
    }

    internal SurfaceWindow Window => _window;

    /// <summary>The WPF content of the <see cref="ElementHost"/> controls of the surface.</summary>
    internal Canvas Overlay => _overlay;

    /// <summary>The WPF DPI scale of the element (1 until it is in a window).</summary>
    internal double DpiScale
    {
        get
        {
            try
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                return scale > 0 ? scale : 1;
            }
            catch (Exception)
            {
                return 1;
            }
        }
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => index == 0 ? _overlay : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Collections.IEnumerator LogicalChildren => new[] { _overlay }.GetEnumerator();

    internal void OnBitmapChanged()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _overlay.Measure(availableSize);
        SD.Rectangle bounds = _window.Bounds;
        return new Size(Math.Max(0, bounds.Width), Math.Max(0, bounds.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _overlay.Arrange(new Rect(finalSize));
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Transparent background: the whole surface is hit-testable even before the first frame.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_window.Bitmap is { } bitmap)
        {
            double scale = _window.Scale > 0 ? _window.Scale : 1;
            dc.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelWidth / scale, bitmap.PixelHeight / scale));
        }
    }

    // -------------------------------------------------------------------------------------------------------------
    // Input. Events that come from the overlay (ElementHost content) are WPF's: they are not forwarded.
    // -------------------------------------------------------------------------------------------------------------

    private bool IsOwnEvent(RoutedEventArgs e) => ReferenceEquals(e.OriginalSource, this) && !_window.IsDisposed;

    private SD.Point Logical(MouseEventArgs e)
    {
        Point p = e.GetPosition(this);
        var location = new SD.Point((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
        SD.Rectangle bounds = _window.Bounds;
        _window.Platform.CursorPosition = new SD.Point(bounds.X + location.X, bounds.Y + location.Y);
        return location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsOwnEvent(e))
        {
            return;
        }

        SD.Point location = Logical(e);
        if (!_window.OnMouseMovePreview(location))
        {
            _window.Sink.OnMouseMove(location);
        }

        WinFormsBridge.Pump();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (!IsOwnEvent(e))
        {
            return;
        }

        e.Handled = true;
        SD.Point location = Logical(e);
        MouseButtons button = InputMapping.ToButton(e.ChangedButton);
        if (_window.OnMouseDownPreview(location, button))
        {
            WinFormsBridge.Pump();
            return;
        }

        if (!IsMouseCaptured)
        {
            CaptureMouse();
        }

        _window.Sink.OnMouseDown(location, button, Math.Max(1, e.ClickCount));
        WinFormsBridge.Pump();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (!IsOwnEvent(e))
        {
            return;
        }

        e.Handled = true;
        SD.Point location = Logical(e);
        MouseButtons button = InputMapping.ToButton(e.ChangedButton);
        if (!_window.OnMouseUpPreview(location, button))
        {
            _window.Sink.OnMouseUp(location, button);
        }

        if (IsMouseCaptured && !_window.WinFormsCapture && AllButtonsUp(e))
        {
            ReleaseMouseCapture();
        }

        WinFormsBridge.Pump();
    }

    private static bool AllButtonsUp(MouseEventArgs e)
        => e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released && e.MiddleButton == MouseButtonState.Released
           && e.XButton1 == MouseButtonState.Released && e.XButton2 == MouseButtonState.Released;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!IsOwnEvent(e))
        {
            return;
        }

        e.Handled = true;
        _window.Sink.OnMouseWheel(Logical(e), 0, e.Delta);
        WinFormsBridge.Pump();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_window.IsDisposed || IsMouseCaptured)
        {
            return;
        }

        _window.Sink.OnMouseLeave();
        WinFormsBridge.Pump();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsOwnEvent(e) || e.Handled)
        {
            return;
        }

        // As with Win32, a handled key down produces no text: keys that type characters stay unhandled so that WPF
        // delivers their text input (forwarded by OnTextInput).
        Keys keyData = InputMapping.ToKeyData(e);
        e.Handled = !InputMapping.ProducesText(keyData);
        _window.EnsureActive();
        if (_window.OnKeyDownPreview(e))
        {
            e.Handled = true;
        }
        else
        {
            _window.Sink.OnKeyDown(keyData, e.IsRepeat);
        }

        WinFormsBridge.Pump();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (!IsOwnEvent(e) || e.Handled)
        {
            return;
        }

        e.Handled = true;
        _window.Sink.OnKeyUp(InputMapping.ToKeyData(e));
        WinFormsBridge.Pump();
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (!IsOwnEvent(e) || e.Handled)
        {
            return;
        }

        e.Handled = true;
        string text = string.IsNullOrEmpty(e.Text) ? e.SystemText : e.Text;
        if (InputMapping.IsCommittedText(text))
        {
            _window.EnsureActive();
            _window.Sink.OnTextInput(text);
            WinFormsBridge.Pump();
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (ReferenceEquals(e.NewFocus, this))
        {
            _window.OnKeyboardFocusChanged(true);
            WinFormsBridge.Pump();
        }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (ReferenceEquals(e.OldFocus, this))
        {
            _window.OnKeyboardFocusChanged(false);
            WinFormsBridge.Pump();
        }
    }
}
