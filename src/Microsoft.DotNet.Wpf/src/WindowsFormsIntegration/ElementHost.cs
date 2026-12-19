// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Forms.Platform;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using WpfPanel = System.Windows.Controls.Panel;

namespace System.Windows.Forms.Integration;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfModifierKeys = System.Windows.Input.ModifierKeys;

/// <summary>
/// A winforms-nt control that hosts WPF NT content. When its form is shown by the WPF NT bridge (a form in a WPF NT
/// application, or any form once <see cref="WindowsFormsHost.EnableWindowsFormsInterop"/> ran), the content is a real
/// WPF element placed over the control, in an overlay of the WPF element that shows the form: it renders, animates
/// and takes input like any WPF content, and follows the control's position, size, visibility and clipping.
/// Otherwise (another winforms-nt platform) the content is rendered into the control as a static image.
/// </summary>
[ContentProperty(nameof(Child))]
[DesignerCategory("code")]
[DefaultEvent(nameof(ChildChanged))]
public class ElementHost : Control
{
    private readonly HostContainerPanel _hostContainer;
    private readonly List<Control> _ancestors = new();
    private UIElement? _child;
    private SurfaceWindow? _surface;
    private bool _backColorTransparent;
    private bool _focusingChild;

    static ElementHost()
    {
        try
        {
            WinFormsBridge.EnsureInitialized();
        }
        catch (InvalidOperationException)
        {
            // Another winforms-nt platform is already in use: the content is drawn as an image.
        }
    }

    public ElementHost()
    {
        SetStyle(ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        _hostContainer = new HostContainerPanel(this);
        PropertyMap = new ElementHostPropertyMap(this);
        PropertyMap.ApplyAll();
    }

    /// <summary>The hosted WPF element.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public UIElement? Child
    {
        get => _child;
        set
        {
            if (ReferenceEquals(_child, value))
            {
                return;
            }

            UIElement? previous = _child;
            _hostContainer.Children.Clear();
            _child = value;
            if (value is not null)
            {
                _hostContainer.Children.Add(value);
            }

            if (AutoSize)
            {
                PerformLayout();
            }

            Invalidate();
            ChildChanged?.Invoke(this, new ChildChangedEventArgs(previous));
        }
    }

    /// <summary>The WPF panel that holds <see cref="Child"/> (it carries the mapped properties).</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public WpfPanel HostContainer => _hostContainer;

    /// <summary>The translations of the control's properties to the WPF content.</summary>
    [Browsable(false)]
    public PropertyMap PropertyMap { get; }

    /// <summary>Whether the WPF content has no background (the control's BackColor is not mapped to it).</summary>
    [DefaultValue(false)]
    public bool BackColorTransparent
    {
        get => _backColorTransparent;
        set
        {
            _backColorTransparent = value;
            PropertyMap.Apply("BackColor");
        }
    }

    [Browsable(true)]
    [EditorBrowsable(EditorBrowsableState.Always)]
    public override bool AutoSize
    {
        get => base.AutoSize;
        set => base.AutoSize = value;
    }

    protected override SD.Size DefaultSize => new(200, 100);

    public event EventHandler<ChildChangedEventArgs>? ChildChanged;

    public override SD.Size GetPreferredSize(SD.Size proposedSize)
    {
        if (_child is null)
        {
            return base.GetPreferredSize(proposedSize);
        }

        _hostContainer.Measure(new Size(
            proposedSize.Width <= 1 ? double.PositiveInfinity : proposedSize.Width,
            proposedSize.Height <= 1 ? double.PositiveInfinity : proposedSize.Height));
        Size desired = _hostContainer.DesiredSize;
        return new SD.Size((int)Math.Ceiling(desired.Width), (int)Math.Ceiling(desired.Height));
    }

    // -------------------------------------------------------------------------------------------------------------
    // Placement of the WPF content over the control
    // -------------------------------------------------------------------------------------------------------------

    /// <summary>The surface the content is shown on, if any.</summary>
    internal SurfaceWindow? Surface => _surface;

    /// <summary>Moves the WPF content to the control's place on its surface (or removes it).</summary>
    internal void UpdatePlacement()
    {
        SurfaceWindow? surface = null;
        if (IsHandleCreated && !IsDisposed && WinFormsBridge.IsInitialized && ReferenceEquals(Application.Platform, WinFormsBridge.Platform))
        {
            surface = WinFormsBridge.Platform.FromControl(this);
        }

        if (!ReferenceEquals(surface, _surface))
        {
            _surface?.Element.Overlay.Children.Remove(_hostContainer);
            _surface = surface;
            if (surface is not null)
            {
                surface.Element.Overlay.Children.Add(_hostContainer);
            }
        }

        if (surface is null)
        {
            return;
        }

        bool visible = Visible && Width > 0 && Height > 0;
        _hostContainer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            return;
        }

        SD.Point screen = PointToScreen(SD.Point.Empty);
        SD.Point origin = surface.Bounds.Location;
        Canvas.SetLeft(_hostContainer, screen.X - origin.X);
        Canvas.SetTop(_hostContainer, screen.Y - origin.Y);
        _hostContainer.Width = Width;
        _hostContainer.Height = Height;

        // Clipped by the client areas of the parents (a scrolled panel, a smaller group box).
        var visibleRect = new SD.Rectangle(SD.Point.Empty, Size);
        for (Control? parent = Parent; parent is not null; parent = parent.Parent)
        {
            SD.Rectangle client = parent.RectangleToScreen(parent.ClientRectangle);
            client.Offset(-screen.X, -screen.Y);
            visibleRect.Intersect(client);
        }

        _hostContainer.Clip = visibleRect.Size == Size && visibleRect.Location == SD.Point.Empty
            ? null
            : new RectangleGeometry(new Rect(visibleRect.X, visibleRect.Y, Math.Max(0, visibleRect.Width), Math.Max(0, visibleRect.Height)));
    }

    private void TrackAncestors()
    {
        foreach (Control ancestor in _ancestors)
        {
            ancestor.LocationChanged -= OnAncestorChanged;
            ancestor.SizeChanged -= OnAncestorChanged;
            ancestor.VisibleChanged -= OnAncestorChanged;
            ancestor.ParentChanged -= OnAncestorParentChanged;
            if (ancestor is ScrollableControl scrollable)
            {
                scrollable.Scroll -= OnAncestorScroll;
            }
        }

        _ancestors.Clear();
        for (Control? parent = Parent; parent is not null; parent = parent.Parent)
        {
            _ancestors.Add(parent);
            parent.LocationChanged += OnAncestorChanged;
            parent.SizeChanged += OnAncestorChanged;
            parent.VisibleChanged += OnAncestorChanged;
            parent.ParentChanged += OnAncestorParentChanged;
            if (parent is ScrollableControl scrollable)
            {
                scrollable.Scroll += OnAncestorScroll;
            }
        }
    }

    private void OnAncestorChanged(object? sender, EventArgs e) => UpdatePlacement();

    private void OnAncestorScroll(object? sender, ScrollEventArgs e) => UpdatePlacement();

    private void OnAncestorParentChanged(object? sender, EventArgs e)
    {
        TrackAncestors();
        UpdatePlacement();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        TrackAncestors();
        UpdatePlacement();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        base.OnHandleDestroyed(e);
        _surface?.Element.Overlay.Children.Remove(_hostContainer);
        _surface = null;
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        TrackAncestors();
        UpdatePlacement();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        UpdatePlacement();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdatePlacement();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdatePlacement();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        // The surface may have been created after the handle (or moved to another one).
        UpdatePlacement();
        if (_surface is null && _child is not null)
        {
            PaintSnapshot(e.Graphics);
        }
    }

    /// <summary>Without the bridge: the WPF content rendered as an image (no input).</summary>
    private void PaintSnapshot(SD.Graphics g)
    {
        int width = Math.Max(1, Width);
        int height = Math.Max(1, Height);
        try
        {
            _hostContainer.Measure(new Size(width, height));
            _hostContainer.Arrange(new Rect(0, 0, width, height));
            _hostContainer.UpdateLayout();
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(_hostContainer);
            using var bitmap = new SD.Bitmap(width, height, SDI.PixelFormat.Format32bppPArgb);
            SDI.BitmapData data = bitmap.LockBits(new SD.Rectangle(0, 0, width, height), SDI.ImageLockMode.WriteOnly, SDI.PixelFormat.Format32bppPArgb);
            try
            {
                target.CopyPixels(new Int32Rect(0, 0, width, height), data.Scan0, data.Stride * height, data.Stride);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            g.DrawImageUnscaled(bitmap, 0, 0);
        }
        catch (Exception)
        {
            // Nothing to draw.
        }
    }

    // -------------------------------------------------------------------------------------------------------------
    // Focus
    // -------------------------------------------------------------------------------------------------------------

    /// <summary>The control has the focus when the WPF content has the keyboard focus.</summary>
    public override bool Focused => base.Focused || _hostContainer.IsKeyboardFocusWithin;

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_surface is null || _hostContainer.IsKeyboardFocusWithin || _focusingChild)
        {
            return;
        }

        // winforms-nt focused the control (Tab, a click, Focus()): the keyboard goes to the WPF content.
        bool forward = (Control.ModifierKeys & System.Windows.Forms.Keys.Shift) == 0;
        _hostContainer.MoveFocus(new TraversalRequest(forward ? FocusNavigationDirection.First : FocusNavigationDirection.Last));
    }

    /// <summary>The WPF content got the keyboard focus (a click on it): winforms-nt focuses the control.</summary>
    internal void OnContentFocused()
    {
        if (!base.Focused && CanFocus)
        {
            _focusingChild = true;
            try
            {
                Focus();
            }
            finally
            {
                _focusingChild = false;
            }

            WinFormsBridge.PostPump();
        }
    }

    /// <summary>Tab from the last (Shift+Tab from the first) WPF element continues with the next winforms-nt control.</summary>
    internal void OnContentTab(KeyEventArgs e)
    {
        if (_surface is null || Keyboard.FocusedElement is not UIElement focused)
        {
            return;
        }

        bool forward = (Keyboard.Modifiers & WpfModifierKeys.Shift) == 0;
        focused.MoveFocus(new TraversalRequest(forward ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
        e.Handled = true;
        if (_hostContainer.IsKeyboardFocusWithin)
        {
            return;
        }

        _surface.Element.Focus();
        Control? top = TopLevelControl ?? Parent;
        top?.SelectNextControl(this, forward, true, true, true);
        WinFormsBridge.Pump();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _surface?.Element.Overlay.Children.Remove(_hostContainer);
            _surface = null;
            foreach (Control ancestor in _ancestors.ToArray())
            {
                ancestor.LocationChanged -= OnAncestorChanged;
                ancestor.SizeChanged -= OnAncestorChanged;
                ancestor.VisibleChanged -= OnAncestorChanged;
                ancestor.ParentChanged -= OnAncestorParentChanged;
            }

            _ancestors.Clear();
        }

        base.Dispose(disposing);
    }

    // -------------------------------------------------------------------------------------------------------------
    // Property mapping
    // -------------------------------------------------------------------------------------------------------------

    private void Map(string name, object value)
    {
        if (PropertyMap is not null)
        {
            PropertyMap.OnPropertyChanged(this, name, value);
        }
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        Map(nameof(BackColor), BackColor);
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        base.OnForeColorChanged(e);
        Map(nameof(ForeColor), ForeColor);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Map(nameof(Font), Font);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Map(nameof(Enabled), Enabled);
    }

    protected override void OnRightToLeftChanged(EventArgs e)
    {
        base.OnRightToLeftChanged(e);
        Map(nameof(RightToLeft), RightToLeft);
    }

    /// <summary>The panel that holds the WPF content: it reports focus and Tab back to the <see cref="ElementHost"/>.</summary>
    private sealed class HostContainerPanel : DockPanel
    {
        private readonly ElementHost _owner;

        internal HostContainerPanel(ElementHost owner)
        {
            _owner = owner;
            LastChildFill = true;
            ClipToBounds = true;
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Continue);
        }

        protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusWithinChanged(e);
            if ((bool)e.NewValue)
            {
                _owner.OnContentFocused();
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key == Key.Tab && (Keyboard.Modifiers & (WpfModifierKeys.Control | WpfModifierKeys.Alt)) == 0)
            {
                _owner.OnContentTab(e);
            }
        }
    }
}
