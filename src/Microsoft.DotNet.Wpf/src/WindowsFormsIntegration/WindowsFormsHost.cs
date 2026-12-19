// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Linq;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using SD = System.Drawing;
using WpfControl = System.Windows.Controls.Control;
using WpfFontStyle = System.Windows.FontStyle;
using WpfWindow = System.Windows.Window;

namespace System.Windows.Forms.Integration;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

/// <summary>
/// A WPF element that hosts a winforms-nt control. The control lives in a borderless adapter form whose surface the
/// host draws in the WPF visual tree; WPF input on the host goes to the control, WPF layout sizes it, and the mapped
/// properties (<see cref="PropertyMap"/>: background, foreground, font, enabled, visibility, flow direction) flow to
/// it. Popups of the control (combo box dropdowns, context menus, tooltips) open as WPF popups.
/// </summary>
/// <remarks>
/// Unlike the Windows version there is no child window: the control is windowless and drawn by System.Drawing.Managed
/// into a bitmap, so it composes with WPF content (opacity, clipping, z-order) and has no airspace limitation.
/// </remarks>
[ContentProperty(nameof(Child))]
public class WindowsFormsHost : FrameworkElement, IDisposable
{
    public static readonly DependencyProperty BackgroundProperty = System.Windows.Controls.Panel.BackgroundProperty.AddOwner(typeof(WindowsFormsHost));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(typeof(WindowsFormsHost));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(WindowsFormsHost));

    public static readonly DependencyProperty FontStyleProperty = TextElement.FontStyleProperty.AddOwner(typeof(WindowsFormsHost));

    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(typeof(WindowsFormsHost));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(WindowsFormsHost));

    public static readonly DependencyProperty PaddingProperty = WpfControl.PaddingProperty.AddOwner(typeof(WindowsFormsHost),
        new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty TabIndexProperty = WpfControl.TabIndexProperty.AddOwner(typeof(WindowsFormsHost));

    private readonly WinFormsAdapter _adapter;
    private Control? _child;
    private HostSurface? _surface;
    private WpfWindow? _window;
    private bool _disposed;

    /// <summary>Installs the WPF NT platform of winforms-nt. Call it before any Windows Forms control is created.</summary>
    public static void EnableWindowsFormsInterop() => WinFormsBridge.EnsureInitialized();

    public WindowsFormsHost()
    {
        EnableWindowsFormsInterop();
        _adapter = new WinFormsAdapter(this);
        PropertyMap = new WindowsFormsHostPropertyMap(this);
        PropertyMap.ApplyAll();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>The hosted control.</summary>
    public Control? Child
    {
        get => _child;
        set
        {
            if (ReferenceEquals(_child, value))
            {
                return;
            }

            Control? previous = _child;
            if (previous is not null)
            {
                _adapter.Controls.Remove(previous);
            }

            _child = value;
            if (value is not null)
            {
                _adapter.Controls.Add(value);
            }

            InvalidateMeasure();
            ChildChanged?.Invoke(this, new ChildChangedEventArgs(previous));
        }
    }

    public Brush Background
    {
        get => (Brush)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public WpfFontStyle FontStyle
    {
        get => (WpfFontStyle)GetValue(FontStyleProperty);
        set => SetValue(FontStyleProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    public int TabIndex
    {
        get => (int)GetValue(TabIndexProperty);
        set => SetValue(TabIndexProperty, value);
    }

    /// <summary>The translations of the host's properties to the hosted control.</summary>
    public PropertyMap PropertyMap { get; }

    /// <summary>The borderless form that contains <see cref="Child"/> (its surface is what the host draws).</summary>
    internal Form Adapter => _adapter;

    internal HostSurface? Surface => _surface;

    /// <summary>Set while a mouse press focuses the host (the click chooses the focused control).</summary>
    internal bool ActivatingByMouse { get; set; }

    public event EventHandler<ChildChangedEventArgs>? ChildChanged;

    public event EventHandler<LayoutExceptionEventArgs>? LayoutError;

    // -------------------------------------------------------------------------------------------------------------
    // Surface
    // -------------------------------------------------------------------------------------------------------------

    internal void AttachSurface(HostSurface surface)
    {
        _surface = surface;
        AddVisualChild(surface.Element);
        InvalidateMeasure();
    }

    internal void DetachSurface(HostSurface surface)
    {
        if (ReferenceEquals(_surface, surface))
        {
            RemoveVisualChild(surface.Element);
            _surface = null;
        }
    }

    protected override int VisualChildrenCount => _surface is null ? 0 : 1;

    protected override Visual GetVisualChild(int index)
        => index == 0 && _surface is not null ? _surface.Element : throw new ArgumentOutOfRangeException(nameof(index));

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _window = WpfWindow.GetWindow(this);
        if (_window is not null)
        {
            _window.PreviewMouseDown += OnWindowPreviewMouseDown;
            _window.Closed += OnWindowClosed;
        }

        if (Visibility == Visibility.Visible)
        {
            ShowAdapter();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.PreviewMouseDown -= OnWindowPreviewMouseDown;
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        if (!_disposed && _surface is not null)
        {
            _adapter.Hide();
            WinFormsBridge.Pump();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e) => Dispose();

    /// <summary>Shows the adapter form; its first showing creates the host's surface.</summary>
    internal void ShowAdapter()
    {
        if (_disposed || _adapter.Visible)
        {
            return;
        }

        UpdateScreenOrigin();
        BridgePlatform platform = WinFormsBridge.Platform;
        platform.PendingHost = _surface is null ? this : null;
        try
        {
            _adapter.Show();
        }
        finally
        {
            platform.PendingHost = null;
        }

        InvalidateMeasure();
        WinFormsBridge.Pump();
    }

    internal void HideAdapter()
    {
        if (!_disposed && _adapter.Visible)
        {
            _adapter.Hide();
        }
    }

    /// <summary>The position of the host on the screen, in WPF device-independent units.</summary>
    private SD.Point ScreenOrigin()
    {
        try
        {
            if (PresentationSource.FromVisual(this) is not null)
            {
                Point p = PointToScreen(new Point(0, 0));
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                scale = scale > 0 ? scale : 1;
                return new SD.Point((int)Math.Round(p.X / scale), (int)Math.Round(p.Y / scale));
            }
        }
        catch (InvalidOperationException)
        {
        }

        return _adapter.Location;
    }

    /// <summary>Tells winforms-nt where the host is on the screen (dropdown placement, Control.PointToScreen).</summary>
    internal void UpdateScreenOrigin()
    {
        SD.Point origin = ScreenOrigin();
        if (_surface is not null)
        {
            _surface.ReportBounds(new SD.Rectangle(origin, _adapter.Size));
        }
        else if (_adapter.Location != origin)
        {
            _adapter.Location = origin;
        }
    }

    // -------------------------------------------------------------------------------------------------------------
    // Layout
    // -------------------------------------------------------------------------------------------------------------

    protected override Size MeasureOverride(Size constraint)
    {
        Thickness padding = Padding;
        double padX = padding.Left + padding.Right;
        double padY = padding.Top + padding.Bottom;
        Size desired = new(padX, padY);
        if (_child is not null)
        {
            try
            {
                int width = double.IsInfinity(constraint.Width) ? 0 : (int)Math.Max(0, constraint.Width - padX);
                int height = double.IsInfinity(constraint.Height) ? 0 : (int)Math.Max(0, constraint.Height - padY);
                SD.Size preferred = _child.GetPreferredSize(new SD.Size(width, height));
                desired = new Size(preferred.Width + padX, preferred.Height + padY);
            }
            catch (Exception ex)
            {
                RaiseLayoutError(ex);
            }
        }

        _surface?.Element.Measure(constraint);
        return new Size(
            double.IsInfinity(constraint.Width) ? desired.Width : Math.Min(desired.Width, constraint.Width),
            double.IsInfinity(constraint.Height) ? desired.Height : Math.Min(desired.Height, constraint.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int width = (int)Math.Round(finalSize.Width);
        int height = (int)Math.Round(finalSize.Height);
        try
        {
            var bounds = new SD.Rectangle(ScreenOrigin(), new SD.Size(width, height));
            if (_surface is not null)
            {
                _surface.ReportBounds(bounds);
            }
            else
            {
                _adapter.Bounds = bounds;
            }

            if (_child is not null)
            {
                Thickness p = Padding;
                _child.SetBounds(
                    (int)Math.Round(p.Left),
                    (int)Math.Round(p.Top),
                    Math.Max(0, width - (int)Math.Round(p.Left + p.Right)),
                    Math.Max(0, height - (int)Math.Round(p.Top + p.Bottom)));
            }
        }
        catch (Exception ex)
        {
            RaiseLayoutError(ex);
        }

        _surface?.Element.Arrange(new Rect(0, 0, width, height));
        WinFormsBridge.PostPump();
        return finalSize;
    }

    private void RaiseLayoutError(Exception ex)
    {
        var args = new LayoutExceptionEventArgs(ex);
        LayoutError?.Invoke(this, args);
        if (args.ThrowException)
        {
            throw ex;
        }
    }

    // -------------------------------------------------------------------------------------------------------------
    // Properties
    // -------------------------------------------------------------------------------------------------------------

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (PropertyMap is not null && PropertyMap.Contains(e.Property.Name))
        {
            PropertyMap.OnPropertyChanged(this, e.Property.Name, e.NewValue);
            WinFormsBridge.PostPump();
        }
    }

    // -------------------------------------------------------------------------------------------------------------
    // Keyboard navigation
    // -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Tab and Shift+Tab move through the hosted controls, then leave the host to the next (previous) WPF element.
    /// Controls that take Tab as input (a DataGridView without StandardTab, a text box with AcceptsTab) keep it.
    /// </summary>
    internal bool HandleNavigationKey(KeyEventArgs e)
    {
        ModifierKeys modifiers = Keyboard.Modifiers;
        if (e.Key != Key.Tab || (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0 || _surface is null)
        {
            return false;
        }

        Control? active = DeepestActiveControl();
        if (WantsTab(active))
        {
            return false;
        }

        bool forward = (modifiers & ModifierKeys.Shift) == 0;
        if (_adapter.SelectNextControl(active, forward, true, true, false))
        {
            return true;
        }

        _surface.Element.MoveFocus(new TraversalRequest(forward ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
        return true;
    }

    private Control? DeepestActiveControl()
    {
        Control? control = _adapter.ActiveControl;
        while (control is ContainerControl { ActiveControl: { } inner })
        {
            control = inner;
        }

        return control;
    }

    private static bool WantsTab(Control? control)
    {
        for (Control? c = control; c is not null; c = c.Parent)
        {
            if (c is DataGridView { StandardTab: false })
            {
                return true;
            }

            if (c is TextBoxBase { AcceptsTab: true, Multiline: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The WPF keyboard focus entered the host: Tab selects the first control, Shift+Tab the last.</summary>
    internal void OnFocusEntered()
    {
        if (ActivatingByMouse || !Keyboard.IsKeyDown(Key.Tab))
        {
            return;
        }

        bool forward = (Keyboard.Modifiers & ModifierKeys.Shift) == 0;
        _adapter.SelectNextControl(null, forward, true, true, true);
    }

    /// <summary>A press anywhere else in the window closes the open winforms-nt popups (as a click outside them would).</summary>
    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_surface is null || e.OriginalSource is not DependencyObject source || IsInHost(source))
        {
            return;
        }

        if (WinFormsBridge.Platform.Windows.Any(w => w is PopupSurface { Visible: true }))
        {
            _surface.OnOutsideMouseDown();
            WinFormsBridge.Pump();
        }
    }

    private bool IsInHost(DependencyObject source)
    {
        for (DependencyObject? d = source; d is not null; d = d is Visual or Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, this))
            {
                return true;
            }
        }

        return false;
    }

    // -------------------------------------------------------------------------------------------------------------
    // Lifetime
    // -------------------------------------------------------------------------------------------------------------

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed || !disposing)
        {
            return;
        }

        _disposed = true;
        if (_window is not null)
        {
            _window.PreviewMouseDown -= OnWindowPreviewMouseDown;
            _window.Closed -= OnWindowClosed;
            _window = null;
        }

        _adapter.Dispose();
        WinFormsBridge.PostPump();
    }

    /// <summary>The borderless top-level form that contains the hosted control.</summary>
    private sealed class WinFormsAdapter : Form
    {
        internal WinFormsAdapter(WindowsFormsHost host)
        {
            Host = host;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ControlBox = false;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = SD.Size.Empty;
            Text = string.Empty;
        }

        internal WindowsFormsHost Host { get; }

        protected override bool ShowWithoutActivation => true;
    }
}
