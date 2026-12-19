// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace System.Windows.Controls.Modern;

/// <summary>
/// WinUI's custom title bars on WPF's <see cref="WindowChrome"/>: <c>window.ExtendsContentIntoTitleBar = true</c> lets
/// the window's content fill the whole window (no system title bar) with minimize, maximize and close buttons drawn
/// over its top right corner; <c>window.SetTitleBar(element)</c> makes the element the caption (dragging it moves the
/// window, a double click maximizes), its buttons, text boxes and other controls staying interactive.
/// </summary>
/// <remarks>
/// The caption is the band from the window's top to the title bar element's bottom, as tall as the element; the
/// controls in it get <see cref="WindowChrome.IsHitTestVisibleInChrome"/>. The caption buttons are 46 by 32 pixels (as
/// tall as the title bar up to 48), as WinUI's; WinUI apps leave room for them on the right of their title bar.
/// wpf-nt-import keeps the calls as they are (docs/MIGRATION.md, "From WinUI 3").
/// </remarks>
public static class WindowTitleBar
{
    /// <summary>Whether the window's content extends into the title bar (attached to a <see cref="Window"/>).</summary>
    public static readonly DependencyProperty ExtendsContentIntoTitleBarProperty = DependencyProperty.RegisterAttached(
        "ExtendsContentIntoTitleBar", typeof(bool), typeof(WindowTitleBar), new PropertyMetadata(false, (d, e) => Apply((Window)d)));

    /// <summary>The element that is the window's caption (attached to a <see cref="Window"/>).</summary>
    public static readonly DependencyProperty TitleBarProperty = DependencyProperty.RegisterAttached(
        "TitleBar", typeof(UIElement), typeof(WindowTitleBar), new PropertyMetadata(null, OnTitleBarChanged));

    /// <summary>The default caption height without a title bar element, as WinUI's.</summary>
    public const double DefaultHeight = 32;

    private static readonly ConditionalWeakTable<Window, State> s_states = new();

    /// <summary>Gets whether the window's content extends into the title bar.</summary>
    public static bool GetExtendsContentIntoTitleBar(Window window) => (bool)window.GetValue(ExtendsContentIntoTitleBarProperty);

    /// <summary>Sets whether the window's content extends into the title bar.</summary>
    public static void SetExtendsContentIntoTitleBar(Window window, bool value) => window.SetValue(ExtendsContentIntoTitleBarProperty, value);

    /// <summary>Gets the element that is the window's caption.</summary>
    public static UIElement GetTitleBar(Window window) => (UIElement)window.GetValue(TitleBarProperty);

    /// <summary>Sets the element that is the window's caption (null: the top 32 pixels).</summary>
    public static void SetTitleBar(Window window, UIElement titleBar) => window.SetValue(TitleBarProperty, titleBar);

    private static State StateOf(Window window) => s_states.GetValue(window, w => new State(w));

    private static void OnTitleBarChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        State state = StateOf((Window)d);
        if (e.OldValue is UIElement old)
        {
            old.LayoutUpdated -= state.OnTitleBarLayoutUpdated;
        }

        if (e.NewValue is UIElement titleBar)
        {
            titleBar.LayoutUpdated += state.OnTitleBarLayoutUpdated;
        }

        state.Update();
    }

    private static void Apply(Window window)
    {
        State state = StateOf(window);
        if (GetExtendsContentIntoTitleBar(window))
        {
            if (WindowChrome.GetWindowChrome(window) is null)
            {
                WindowChrome.SetWindowChrome(window, new WindowChrome
                {
                    CaptionHeight = DefaultHeight,
                    ResizeBorderThickness = new Thickness(4),
                    GlassFrameThickness = new Thickness(0),
                    CornerRadius = default,
                    UseAeroCaptionButtons = false,
                });
            }

            state.Attach();
        }
        else
        {
            state.Detach();
            WindowChrome.SetWindowChrome(window, null);
        }
    }

    // Interactive elements of a title bar: what the pointer must reach instead of moving the window.
    internal static void MarkInteractive(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase or TextBoxBase or PasswordBox or Selector or RangeBase or AutoSuggestBox
                || child is Control { Focusable: true, IsTabStop: true })
            {
                child.SetValue(WindowChrome.IsHitTestVisibleInChromeProperty, true);
                continue;
            }

            MarkInteractive(child);
        }
    }

    private sealed class State
    {
        private readonly Window _window;
        private CaptionButtonsAdorner _adorner;
        private UIElement _adorned;
        private bool _attached;

        public State(Window window)
        {
            _window = window;
        }

        public void Attach()
        {
            if (!_attached)
            {
                _attached = true;
                _window.Loaded += OnWindowChanged;
                _window.StateChanged += OnStateChanged;
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(Window)).AddValueChanged(_window, OnWindowChanged);
            }

            AttachButtons();
            Update();
        }

        public void Detach()
        {
            if (_attached)
            {
                _attached = false;
                _window.Loaded -= OnWindowChanged;
                _window.StateChanged -= OnStateChanged;
                System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(Window)).RemoveValueChanged(_window, OnWindowChanged);
            }

            RemoveButtons();
        }

        public void OnTitleBarLayoutUpdated(object sender, EventArgs e) => Update();

        private void OnWindowChanged(object sender, EventArgs e)
        {
            AttachButtons();
            Update();
        }

        private void OnStateChanged(object sender, EventArgs e) => _adorner?.Refresh();

        // The caption: from the window's top to the title bar's bottom; the title bar's controls interactive.
        public void Update()
        {
            if (WindowChrome.GetWindowChrome(_window) is not { } chrome)
            {
                return;
            }

            double height = DefaultHeight;
            if (GetTitleBar(_window) is FrameworkElement titleBar && titleBar.IsVisible && _window.IsAncestorOf(titleBar))
            {
                height = Math.Max(0, titleBar.TransformToAncestor(_window).Transform(new Point(0, titleBar.ActualHeight)).Y - chrome.ResizeBorderThickness.Top);
                MarkInteractive(titleBar);
            }

            if (!chrome.CaptionHeight.Equals(height))
            {
                chrome.CaptionHeight = height;
            }

            _adorner?.SetHeight(Math.Clamp(height + chrome.ResizeBorderThickness.Top, DefaultHeight, 48));
        }

        private void AttachButtons()
        {
            if (_window.Content is UIElement content && !ReferenceEquals(content, _adorned))
            {
                RemoveButtons();
                if (AdornerLayer.GetAdornerLayer(content) is { } layer)
                {
                    _adorned = content;
                    _adorner = new CaptionButtonsAdorner(content, _window);
                    layer.Add(_adorner);
                }
            }
        }

        private void RemoveButtons()
        {
            if (_adorner is not null && AdornerLayer.GetAdornerLayer(_adorned) is { } layer)
            {
                layer.Remove(_adorner);
            }

            _adorner = null;
            _adorned = null;
        }
    }

    // Minimize, maximize (restore) and close over the top right corner of the window's content.
    private sealed class CaptionButtonsAdorner : Adorner
    {
        private readonly StackPanel _panel;
        private readonly VisualCollection _children;

        public CaptionButtonsAdorner(UIElement adorned, Window window)
            : base(adorned)
        {
            _panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            _panel.Children.Add(new CaptionButton(window, CaptionButtonKind.Minimize));
            _panel.Children.Add(new CaptionButton(window, CaptionButtonKind.Maximize));
            _panel.Children.Add(new CaptionButton(window, CaptionButtonKind.Close));
            _panel.SetValue(WindowChrome.IsHitTestVisibleInChromeProperty, true);
            _children = new VisualCollection(this) { _panel };
        }

        public void SetHeight(double height)
        {
            foreach (CaptionButton button in _panel.Children)
            {
                button.Height = height;
            }
        }

        public void Refresh()
        {
            foreach (CaptionButton button in _panel.Children)
            {
                button.InvalidateVisual();
            }
        }

        protected override int VisualChildrenCount => _children.Count;

        protected override Visual GetVisualChild(int index) => _children[index];

        protected override Size MeasureOverride(Size constraint)
        {
            _panel.Measure(constraint);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Size size = _panel.DesiredSize;
            _panel.Arrange(new Rect(Math.Max(0, finalSize.Width - size.Width), 0, size.Width, size.Height));
            return finalSize;
        }
    }

    private enum CaptionButtonKind
    {
        Minimize,
        Maximize,
        Close,
    }

    // A caption button drawn as WinUI's: no frame, a light highlight under the pointer (red for close), a 10-pixel glyph.
    private sealed class CaptionButton : ButtonBase
    {
        private readonly Window _window;
        private readonly CaptionButtonKind _kind;

        public CaptionButton(Window window, CaptionButtonKind kind)
        {
            _window = window;
            _kind = kind;
            Width = 46;
            Height = DefaultHeight;
            Focusable = false;
            Background = Brushes.Transparent;
            AutomationProperties.SetName(this, kind switch
            {
                CaptionButtonKind.Minimize => "Minimize",
                CaptionButtonKind.Maximize => "Maximize",
                _ => "Close",
            });
        }

        protected override void OnClick()
        {
            base.OnClick();
            switch (_kind)
            {
                case CaptionButtonKind.Minimize:
                    SystemCommands.MinimizeWindow(_window);
                    break;
                case CaptionButtonKind.Maximize when _window.WindowState == WindowState.Maximized:
                    SystemCommands.RestoreWindow(_window);
                    break;
                case CaptionButtonKind.Maximize:
                    SystemCommands.MaximizeWindow(_window);
                    break;
                default:
                    SystemCommands.CloseWindow(_window);
                    break;
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            InvalidateVisual();
        }

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            Brush foreground = (_window.Content as UIElement)?.GetValue(TextElement.ForegroundProperty) as Brush ?? _window.Foreground ?? SystemColors.ControlTextBrush;
            Color glyphColor = foreground is SolidColorBrush solid ? solid.Color : Colors.Black;
            Brush background = Brushes.Transparent;
            if (IsMouseOver || IsPressed)
            {
                if (_kind == CaptionButtonKind.Close)
                {
                    background = new SolidColorBrush(IsPressed ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xE8, 0x11, 0x23));
                    glyphColor = Colors.White;
                }
                else
                {
                    background = new SolidColorBrush(Color.FromArgb(IsPressed ? (byte)0x30 : (byte)0x18, glyphColor.R, glyphColor.G, glyphColor.B));
                }
            }

            dc.DrawRectangle(background, null, new Rect(RenderSize));
            var pen = new Pen(new SolidColorBrush(glyphColor), 1);
            double x = Math.Round((RenderSize.Width - 10) / 2) + 0.5;
            double y = Math.Round((RenderSize.Height - 10) / 2) + 0.5;
            switch (_kind)
            {
                case CaptionButtonKind.Minimize:
                    dc.DrawLine(pen, new Point(x, y + 5), new Point(x + 10, y + 5));
                    break;
                case CaptionButtonKind.Maximize when _window.WindowState == WindowState.Maximized:
                    dc.DrawRectangle(null, pen, new Rect(x, y + 2, 8, 8));
                    dc.DrawLine(pen, new Point(x + 2, y + 2), new Point(x + 2, y));
                    dc.DrawLine(pen, new Point(x + 2, y), new Point(x + 10, y));
                    dc.DrawLine(pen, new Point(x + 10, y), new Point(x + 10, y + 8));
                    dc.DrawLine(pen, new Point(x + 10, y + 8), new Point(x + 8, y + 8));
                    break;
                case CaptionButtonKind.Maximize:
                    dc.DrawRectangle(null, pen, new Rect(x, y, 10, 10));
                    break;
                default:
                    dc.DrawLine(pen, new Point(x, y), new Point(x + 10, y + 10));
                    dc.DrawLine(pen, new Point(x + 10, y), new Point(x, y + 10));
                    break;
            }
        }
    }
}

/// <summary>WinUI's title bar members of <c>Window</c> and <c>UIElement</c> in C# (<see cref="WindowTitleBar"/>).</summary>
public static class WindowTitleBarExtensions
{
    /// <summary>The C# of WinUI's <c>Window</c>: <c>window.ExtendsContentIntoTitleBar</c>, <c>window.SetTitleBar(e)</c>, <c>window.AppWindow</c>.</summary>
    extension(Window window)
    {
        /// <summary>Gets or sets whether the window's content extends into the title bar.</summary>
        public bool ExtendsContentIntoTitleBar
        {
            get => WindowTitleBar.GetExtendsContentIntoTitleBar(window);
            set => WindowTitleBar.SetExtendsContentIntoTitleBar(window, value);
        }

        /// <summary>Makes an element the window's caption (null: the top 32 pixels).</summary>
        public void SetTitleBar(UIElement titleBar) => WindowTitleBar.SetTitleBar(window, titleBar);

        /// <summary>Gets the window's <see cref="Modern.AppWindow"/> (its size, position and title in physical pixels).</summary>
        public AppWindow AppWindow => Modern.AppWindow.For(window);
    }

    /// <summary>The C# of WinUI's <c>UIElement.XamlRoot</c>.</summary>
    extension(UIElement element)
    {
        /// <summary>Gets the root the element is shown in (null: not shown).</summary>
        public XamlRoot XamlRoot => Modern.XamlRoot.Of(element);
    }
}

/// <summary>WinUI's <c>Windows.Graphics.SizeInt32</c>: a size in physical pixels.</summary>
public struct SizeInt32
{
    /// <summary>The width.</summary>
    public int Width;

    /// <summary>The height.</summary>
    public int Height;

    /// <summary>Initializes a size.</summary>
    public SizeInt32(int width, int height)
    {
        Width = width;
        Height = height;
    }
}

/// <summary>WinUI's <c>Windows.Graphics.PointInt32</c>: a point in physical pixels.</summary>
public struct PointInt32
{
    /// <summary>The horizontal position.</summary>
    public int X;

    /// <summary>The vertical position.</summary>
    public int Y;

    /// <summary>Initializes a point.</summary>
    public PointInt32(int x, int y)
    {
        X = x;
        Y = y;
    }
}

/// <summary>WinUI's <c>Windows.Graphics.RectInt32</c>: a rectangle in physical pixels.</summary>
public struct RectInt32 : IEquatable<RectInt32>
{
    /// <summary>The left edge.</summary>
    public int X;

    /// <summary>The top edge.</summary>
    public int Y;

    /// <summary>The width.</summary>
    public int Width;

    /// <summary>The height.</summary>
    public int Height;

    /// <summary>Initializes a rectangle.</summary>
    public RectInt32(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>Whether two rectangles are the same.</summary>
    public readonly bool Equals(RectInt32 other) => X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

    /// <inheritdoc/>
    public override readonly bool Equals(object obj) => obj is RectInt32 other && Equals(other);

    /// <inheritdoc/>
    public override readonly int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
}

/// <summary>WinUI's <c>Microsoft.UI.WindowId</c>: the identity of a window's <see cref="AppWindow"/>.</summary>
public readonly record struct WindowId(ulong Value);

/// <summary>
/// WinUI's <c>AppWindow</c> over a WPF <see cref="Window"/>: its size and position in physical pixels, its title, its
/// title bar's <see cref="AppWindowTitleBar.ExtendsContentIntoTitleBar"/>.
/// </summary>
public sealed class AppWindow
{
    private static readonly ConditionalWeakTable<Window, AppWindow> s_windows = new();
    private static readonly List<WeakReference<AppWindow>> s_all = new();
    private static ulong s_next;

    private AppWindow(Window window)
    {
        Window = window;
        Id = new WindowId(++s_next);
        TitleBar = new AppWindowTitleBar(window);
    }

    /// <summary>Gets the WPF window.</summary>
    public Window Window { get; }

    /// <summary>Gets the window's identity.</summary>
    public WindowId Id { get; }

    /// <summary>Gets the window's title bar.</summary>
    public AppWindowTitleBar TitleBar { get; }

    /// <summary>Gets or sets the window's title.</summary>
    public string Title
    {
        get => Window.Title;
        set => Window.Title = value;
    }

    /// <summary>Gets whether the window is shown.</summary>
    public bool IsVisible => Window.IsVisible;

    /// <summary>Gets the window's size in physical pixels.</summary>
    public SizeInt32 Size => new((int)Math.Round(Window.ActualWidth * Scale), (int)Math.Round(Window.ActualHeight * Scale));

    /// <summary>Gets the window's position in physical pixels.</summary>
    public PointInt32 Position => new((int)Math.Round(Window.Left * Scale), (int)Math.Round(Window.Top * Scale));

    private double Scale => PresentationSource.FromVisual(Window) is { } ? VisualTreeHelper.GetDpi(Window).DpiScaleX : 1;

    /// <summary>Gets the <see cref="AppWindow"/> of a WPF window.</summary>
    public static AppWindow For(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return s_windows.GetValue(window, w =>
        {
            var created = new AppWindow(w);
            lock (s_all)
            {
                s_all.RemoveAll(r => !r.TryGetTarget(out _));
                s_all.Add(new WeakReference<AppWindow>(created));
            }

            return created;
        });
    }

    /// <summary>Gets the <see cref="AppWindow"/> of an identity (null: none).</summary>
    public static AppWindow GetFromWindowId(WindowId id)
    {
        lock (s_all)
        {
            foreach (WeakReference<AppWindow> r in s_all)
            {
                if (r.TryGetTarget(out AppWindow w) && w.Id == id)
                {
                    return w;
                }
            }
        }

        return null;
    }

    /// <summary>Sizes the window (physical pixels).</summary>
    public void Resize(SizeInt32 size)
    {
        Window.Width = size.Width / Scale;
        Window.Height = size.Height / Scale;
    }

    /// <summary>Moves the window (physical pixels).</summary>
    public void Move(PointInt32 position)
    {
        Window.Left = position.X / Scale;
        Window.Top = position.Y / Scale;
    }

    /// <summary>Moves and sizes the window (physical pixels).</summary>
    public void MoveAndResize(RectInt32 rect)
    {
        Move(new PointInt32(rect.X, rect.Y));
        Resize(new SizeInt32(rect.Width, rect.Height));
    }

    /// <summary>Shows the window.</summary>
    public void Show() => Window.Show();

    /// <summary>Hides the window.</summary>
    public void Hide() => Window.Hide();
}

/// <summary>WinUI's <c>AppWindowTitleBar</c>: whether the content extends into the title bar, the caption buttons' room.</summary>
public sealed class AppWindowTitleBar
{
    private readonly Window _window;

    internal AppWindowTitleBar(Window window)
    {
        _window = window;
    }

    /// <summary>Gets or sets whether the window's content extends into the title bar.</summary>
    public bool ExtendsContentIntoTitleBar
    {
        get => WindowTitleBar.GetExtendsContentIntoTitleBar(_window);
        set => WindowTitleBar.SetExtendsContentIntoTitleBar(_window, value);
    }

    /// <summary>Gets the room on the left the system keeps (none).</summary>
    public int LeftInset => 0;

    /// <summary>Gets the room on the right the caption buttons take (physical pixels).</summary>
    public int RightInset => ExtendsContentIntoTitleBar ? (int)Math.Round(3 * 46 * (PresentationSource.FromVisual(_window) is { } ? VisualTreeHelper.GetDpi(_window).DpiScaleX : 1)) : 0;

    /// <summary>Gets the title bar's height (physical pixels).</summary>
    public int Height => (int)Math.Round((WindowChrome.GetWindowChrome(_window)?.CaptionHeight ?? WindowTitleBar.DefaultHeight) * (PresentationSource.FromVisual(_window) is { } ? VisualTreeHelper.GetDpi(_window).DpiScaleX : 1));
}

/// <summary>The parts of a window's non-client area (WinUI's <c>NonClientRegionKind</c>).</summary>
public enum NonClientRegionKind
{
    /// <summary>The close button.</summary>
    Close,

    /// <summary>The maximize button.</summary>
    Maximize,

    /// <summary>The minimize button.</summary>
    Minimize,

    /// <summary>The icon.</summary>
    Icon,

    /// <summary>The caption.</summary>
    Caption,

    /// <summary>The top border.</summary>
    TopBorder,

    /// <summary>The left border.</summary>
    LeftBorder,

    /// <summary>The bottom border.</summary>
    BottomBorder,

    /// <summary>The right border.</summary>
    RightBorder,

    /// <summary>Content in the caption that gets the pointer.</summary>
    Passthrough,
}

/// <summary>
/// WinUI's <c>InputNonClientPointerSource</c>: <see cref="SetRegionRects"/> with <see cref="NonClientRegionKind.Passthrough"/>
/// makes the elements under the rectangles (physical pixels) interactive in the caption
/// (<see cref="WindowChrome.IsHitTestVisibleInChrome"/>). The other kinds have no effect: WPF's caption is the title
/// bar's band (<see cref="WindowTitleBar"/>).
/// </summary>
public sealed class InputNonClientPointerSource
{
    private static readonly ConditionalWeakTable<Window, InputNonClientPointerSource> s_sources = new();
    private readonly Window _window;
    private readonly Dictionary<NonClientRegionKind, RectInt32[]> _regions = new();
    private readonly List<WeakReference<UIElement>> _passthrough = new();

    private InputNonClientPointerSource(Window window)
    {
        _window = window;
    }

    /// <summary>Gets the source of a window (null: no window has that identity).</summary>
    public static InputNonClientPointerSource GetForWindowId(WindowId id)
        => AppWindow.GetFromWindowId(id) is { } appWindow ? s_sources.GetValue(appWindow.Window, w => new InputNonClientPointerSource(w)) : null;

    /// <summary>Gets the rectangles of a region.</summary>
    public RectInt32[] GetRegionRects(NonClientRegionKind kind) => _regions.TryGetValue(kind, out RectInt32[] rects) ? rects : Array.Empty<RectInt32>();

    /// <summary>Sets the rectangles (physical pixels, relative to the window's content) of a region.</summary>
    public void SetRegionRects(NonClientRegionKind kind, RectInt32[] rects)
    {
        rects ??= Array.Empty<RectInt32>();
        bool same = _regions.TryGetValue(kind, out RectInt32[] previous) && previous.AsSpan().SequenceEqual(rects);
        _regions[kind] = rects;

        // Apps set the regions on every layout pass (LayoutUpdated): the same rectangles change nothing.
        if (kind != NonClientRegionKind.Passthrough || (same && _passthrough.Count > 0))
        {
            return;
        }

        foreach (WeakReference<UIElement> r in _passthrough)
        {
            if (r.TryGetTarget(out UIElement element))
            {
                element.ClearValue(WindowChrome.IsHitTestVisibleInChromeProperty);
            }
        }

        _passthrough.Clear();
        if (PresentationSource.FromVisual(_window) is null)
        {
            return;
        }

        double scale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        foreach (RectInt32 rect in _regions[kind])
        {
            var area = new Rect(rect.X / scale, rect.Y / scale, rect.Width / scale, rect.Height / scale);
            if (area.Width < 2 || area.Height < 2)
            {
                continue;
            }

            // The outermost element under the rectangle's centre that fits in it.
            UIElement found = null;
            for (DependencyObject d = _window.InputHitTest(new Point(area.X + area.Width / 2, area.Y + area.Height / 2)) as DependencyObject; d is not null and not Window; d = VisualTreeHelper.GetParent(d))
            {
                if (d is UIElement element && element.RenderSize.Width <= area.Width + 1 && element.RenderSize.Height <= area.Height + 1)
                {
                    found = element;
                }
            }

            if (found is not null)
            {
                found.SetValue(WindowChrome.IsHitTestVisibleInChromeProperty, true);
                _passthrough.Add(new WeakReference<UIElement>(found));
            }
        }
    }

    /// <summary>Clears the rectangles of a region.</summary>
    public void ClearRegionRects(NonClientRegionKind kind) => SetRegionRects(kind, Array.Empty<RectInt32>());

    /// <summary>Clears every region.</summary>
    public void ClearAllRegionRects()
    {
        foreach (NonClientRegionKind kind in new List<NonClientRegionKind>(_regions.Keys))
        {
            ClearRegionRects(kind);
        }
    }
}

/// <summary>WinUI's <c>XamlRoot</c>: the scale and size of the window an element is shown in.</summary>
public sealed class XamlRoot
{
    private readonly UIElement _element;

    private XamlRoot(UIElement element, Visual root)
    {
        _element = element;
        Content = root as UIElement;
    }

    /// <summary>Gets the window's content root.</summary>
    public UIElement Content { get; }

    /// <summary>Gets the scale of physical pixels to device-independent ones.</summary>
    public double RasterizationScale => VisualTreeHelper.GetDpi(_element).DpiScaleX;

    /// <summary>Gets the size of the root (device-independent pixels).</summary>
    public Size Size => Content?.RenderSize ?? default;

    /// <summary>Gets whether the window is shown.</summary>
    public bool IsHostVisible => Content?.IsVisible ?? false;

    /// <summary>Gets the root of a shown element (null: not shown).</summary>
    public static XamlRoot Of(UIElement element)
        => element is not null && PresentationSource.FromVisual(element) is { RootVisual: { } root } ? new XamlRoot(element, root) : null;
}
