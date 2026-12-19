// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Primitives;
using System.Windows.Forms.Platform;
using System.Windows.Input;
using System.Windows.Media;
using SD = System.Drawing;
using WpfWindow = System.Windows.Window;
using WpfWindowState = System.Windows.WindowState;

namespace System.Windows.Forms.Integration;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

/// <summary>
/// The surface of the adapter form of a <see cref="WindowsFormsHost"/>: the host element shows it, WPF layout gives its
/// size and position, and the WPF keyboard focus of the element is the activation of the winforms-nt window.
/// </summary>
internal sealed class HostSurface : SurfaceWindow
{
    private bool _active;

    internal HostSurface(BridgePlatform platform, PlatformWindowOptions options, IPlatformWindowSink sink, WindowsFormsHost host)
        : base(platform, options, sink)
    {
        Host = host;
        host.AttachSurface(this);
    }

    internal WindowsFormsHost Host { get; }

    internal bool IsActive => _active;

    public override void Show(bool activate)
    {
        Visible = true;
        Element.Visibility = Visibility.Visible;
        if (activate && Element.IsKeyboardFocused)
        {
            SetActive(true);
        }
    }

    public override void Hide()
    {
        Visible = false;
        SetActive(false);
    }

    public override void Activate()
    {
        if (!Element.IsKeyboardFocused && Element.IsVisible)
        {
            Element.Focus();
        }

        SetActive(Element.IsKeyboardFocused);
    }

    internal void SetActive(bool active)
    {
        if (_active != active && !IsDisposed)
        {
            _active = active;
            Sink.OnActivated(active);
        }
    }

    internal override void EnsureActive()
    {
        if (!_active && Element.IsKeyboardFocused)
        {
            SetActive(true);
        }
    }

    internal override bool OnMouseDownPreview(SD.Point location, MouseButtons button)
    {
        Host.UpdateScreenOrigin();
        if (!Element.IsKeyboardFocused)
        {
            // Clicking a control focuses it (winforms-nt restores or moves the focus in the activated window).
            Host.ActivatingByMouse = true;
            try
            {
                Element.Focus();
            }
            finally
            {
                Host.ActivatingByMouse = false;
            }
        }

        EnsureActive();
        return false;
    }

    internal override bool OnKeyDownPreview(KeyEventArgs e) => Host.HandleNavigationKey(e);

    internal override void OnKeyboardFocusChanged(bool focused)
    {
        if (focused)
        {
            SetActive(true);
            Host.OnFocusEntered();
        }
        else
        {
            SetActive(false);
        }
    }

    /// <summary>A mouse press in the WPF window outside the host and its popups: winforms-nt closes its popups.</summary>
    internal void OnOutsideMouseDown()
    {
        if (_active)
        {
            SetActive(false);
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        Host.DetachSurface(this);
    }
}

/// <summary>A winforms-nt popup or tooltip (dropdown, menu, calendar, tooltip) shown in a WPF popup.</summary>
internal sealed class PopupSurface : SurfaceWindow
{
    private readonly Popup _popup;

    internal PopupSurface(BridgePlatform platform, PlatformWindowOptions options, IPlatformWindowSink sink)
        : base(platform, options, sink)
    {
        Element.Focusable = false;
        Element.IsHitTestVisible = options.Kind != PlatformWindowKind.Tooltip;
        _popup = new Popup
        {
            Placement = PlacementMode.Absolute,
            AllowsTransparency = true,
            StaysOpen = true,
            Focusable = false,
            PopupAnimation = PopupAnimation.None,
            Child = Element,
        };
        if (options.Owner is SurfaceWindow owner)
        {
            _popup.PlacementTarget = owner.Element;
        }

        ApplyBounds();
    }

    internal Popup Popup => _popup;

    protected override void OnBoundsSet() => ApplyBounds();

    private void ApplyBounds()
    {
        SD.Rectangle bounds = Bounds;
        _popup.HorizontalOffset = bounds.X;
        _popup.VerticalOffset = bounds.Y;
        Element.Width = Math.Max(0, bounds.Width);
        Element.Height = Math.Max(0, bounds.Height);
    }

    public override void Show(bool activate)
    {
        Visible = true;
        ApplyBounds();
        _popup.IsOpen = true;
    }

    public override void Hide()
    {
        Visible = false;
        _popup.IsOpen = false;
    }

    public override void Activate()
    {
    }

    public override void Dispose()
    {
        if (!IsDisposed)
        {
            _popup.IsOpen = false;
            _popup.Child = null;
        }

        base.Dispose();
    }
}

/// <summary>
/// Any other winforms-nt top-level surface (a form shown by the application, a dialog, a message box) shown in a WPF
/// window without chrome: winforms-nt draws the caption and borders, the bridge moves and resizes the window when
/// they are dragged.
/// </summary>
internal sealed class WindowSurface : SurfaceWindow
{
    private readonly WpfWindow _window;
    private bool _updating;
    private bool _closing;
    private PlatformHitTest _dragHit = PlatformHitTest.Client;
    private Point _dragStart;
    private SD.Rectangle _dragBounds;

    internal WindowSurface(BridgePlatform platform, PlatformWindowOptions options, IPlatformWindowSink sink)
        : base(platform, options, sink)
    {
        _window = new WpfWindow
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = options.Transparent,
            Background = options.Transparent ? Brushes.Transparent : Brushes.White,
            ShowInTaskbar = options.ShowInTaskbar && options.Kind == PlatformWindowKind.Normal,
            Topmost = options.TopMost,
            Title = options.Title,
            SizeToContent = SizeToContent.Manual,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = Element,
        };
        if (options.Owner is SurfaceWindow owner && WpfWindow.GetWindow(owner.Element) is { } ownerWindow && ownerWindow != _window)
        {
            _window.Owner = ownerWindow;
        }

        _window.Activated += (_, _) =>
        {
            if (!Element.IsKeyboardFocused)
            {
                Element.Focus();
            }

            Sink.OnActivated(true);
            WinFormsBridge.Pump();
        };
        _window.Deactivated += (_, _) =>
        {
            Sink.OnActivated(false);
            WinFormsBridge.Pump();
        };
        _window.Closing += OnClosing;
        _window.LocationChanged += (_, _) => ReportWindowBounds();
        _window.SizeChanged += (_, _) => ReportWindowBounds();
        ApplyBounds();
    }

    internal WpfWindow WpfWindow => _window;

    public override FormWindowState WindowState
    {
        get => _window.WindowState switch
        {
            WpfWindowState.Maximized => FormWindowState.Maximized,
            WpfWindowState.Minimized => FormWindowState.Minimized,
            _ => FormWindowState.Normal,
        };
        set => _window.WindowState = value switch
        {
            FormWindowState.Maximized => WpfWindowState.Maximized,
            FormWindowState.Minimized => WpfWindowState.Minimized,
            _ => WpfWindowState.Normal,
        };
    }

    public override bool TopMost
    {
        get => _window.Topmost;
        set => _window.Topmost = value;
    }

    protected override void OnBoundsSet() => ApplyBounds();

    private void ApplyBounds()
    {
        SD.Rectangle bounds = Bounds;
        _updating = true;
        try
        {
            _window.Left = bounds.X;
            _window.Top = bounds.Y;
            _window.Width = Math.Max(1, bounds.Width);
            _window.Height = Math.Max(1, bounds.Height);
            Element.Width = Math.Max(0, bounds.Width);
            Element.Height = Math.Max(0, bounds.Height);
        }
        finally
        {
            _updating = false;
        }
    }

    private void ReportWindowBounds()
    {
        if (_updating || IsDisposed || double.IsNaN(_window.Left) || double.IsNaN(_window.Top))
        {
            return;
        }

        SD.Rectangle bounds = Bounds;
        ReportBounds(new SD.Rectangle((int)Math.Round(_window.Left), (int)Math.Round(_window.Top), bounds.Width, bounds.Height));
    }

    public override void Show(bool activate)
    {
        Visible = true;
        ApplyBounds();
        _window.ShowActivated = activate;
        _window.Show();
        if (activate)
        {
            _window.Activate();
        }
    }

    public override void Hide()
    {
        Visible = false;
        _window.Hide();
    }

    public override void Activate() => _window.Activate();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        // The user (or the system) closes the window: winforms-nt decides, and disposes the surface if it closes.
        e.Cancel = true;
        Sink.OnCloseRequested();
        WinFormsBridge.Pump();
    }

    // Moving and resizing through the managed chrome (PlatformHitTest).
    internal override bool OnMouseDownPreview(SD.Point location, MouseButtons button)
    {
        if (button != MouseButtons.Left)
        {
            return false;
        }

        PlatformHitTest hit = Sink.HitTest(location);
        // The maximize button (PlatformHitTest.MaximizeButton in some winforms-nt versions, for snap layouts) is a click.
        if (hit is PlatformHitTest.Client or PlatformHitTest.Transparent || hit.ToString() == "MaximizeButton")
        {
            return false;
        }

        _dragHit = hit;
        _dragStart = Element.PointToScreen(new Point(location.X, location.Y));
        _dragBounds = Bounds;
        Element.CaptureMouse();
        return true;
    }

    internal override bool OnMouseMovePreview(SD.Point location)
    {
        if (_dragHit == PlatformHitTest.Client)
        {
            return false;
        }

        double scale = Element.DpiScale;
        Point now = Element.PointToScreen(new Point(location.X, location.Y));
        int dx = (int)Math.Round((now.X - _dragStart.X) / scale);
        int dy = (int)Math.Round((now.Y - _dragStart.Y) / scale);
        SD.Rectangle b = _dragBounds;
        int left = b.Left, top = b.Top, right = b.Right, bottom = b.Bottom;
        switch (_dragHit)
        {
            case PlatformHitTest.Caption:
                left += dx; right += dx; top += dy; bottom += dy;
                break;
            default:
                if (_dragHit is PlatformHitTest.Left or PlatformHitTest.TopLeft or PlatformHitTest.BottomLeft)
                {
                    left += dx;
                }

                if (_dragHit is PlatformHitTest.Right or PlatformHitTest.TopRight or PlatformHitTest.BottomRight)
                {
                    right += dx;
                }

                if (_dragHit is PlatformHitTest.Top or PlatformHitTest.TopLeft or PlatformHitTest.TopRight)
                {
                    top += dy;
                }

                if (_dragHit is PlatformHitTest.Bottom or PlatformHitTest.BottomLeft or PlatformHitTest.BottomRight)
                {
                    bottom += dy;
                }

                break;
        }

        var bounds = SD.Rectangle.FromLTRB(left, top, Math.Max(right, left + 1), Math.Max(bottom, top + 1));
        ReportBounds(bounds);
        ApplyBounds();
        return true;
    }

    internal override bool OnMouseUpPreview(SD.Point location, MouseButtons button)
    {
        if (_dragHit == PlatformHitTest.Client)
        {
            return false;
        }

        _dragHit = PlatformHitTest.Client;
        Element.ReleaseMouseCapture();
        return true;
    }

    public override void Dispose()
    {
        if (!IsDisposed)
        {
            _closing = true;
            _window.Content = null;
            _window.Close();
        }

        base.Dispose();
    }
}
