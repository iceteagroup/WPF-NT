// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A floating window with one or more groups of panes: its layout and its bounds. The <see cref="Window"/> itself is there
///  only while the workspace is shown, so a workspace that comes back (a page, a tab) has its windows again.
/// </summary>
internal sealed class DockFloatingWindow
{
    private Rect _bounds;
    private bool _maximized;

    internal DockFloatingWindow(DockWorkspace workspace, DockNode root, Rect bounds, bool maximized)
    {
        Workspace = workspace;
        Surface = new DockSurface(workspace, this) { Root = root };
        Surface.PlaceNodes(new Size(Math.Max(0, bounds.Width - 2), Math.Max(0, bounds.Height - 2)));
        Frame = new DockWindowFrame(this);
        _bounds = bounds;
        _maximized = maximized;
        workspace.Adopt(Frame);
    }

    internal DockWorkspace Workspace { get; }

    internal DockSurface Surface { get; }

    /// <summary>What the window shows. Its logical parent is the workspace: it has its fonts, colors and resources.</summary>
    internal DockWindowFrame Frame { get; }

    internal DockWindow? Window { get; private set; }

    internal string Title { get; private set; } = string.Empty;

    internal IEnumerable<DockPane> Panes => Surface.Groups.SelectMany(g => g.Panes);

    /// <summary>The bounds when it is not maximized.</summary>
    internal Rect Bounds
    {
        get => _bounds;
        set
        {
            if (_bounds != value)
            {
                _bounds = value;
                Window?.SetBounds(value);
                Workspace.NoteLayoutChanged();
            }
        }
    }

    internal bool Maximized
    {
        get => _maximized;
        set
        {
            if (_maximized != value)
            {
                _maximized = value;
                if (Window is not null)
                {
                    Window.WindowState = value ? WindowState.Maximized : WindowState.Normal;
                }

                Workspace.NoteLayoutChanged();
            }
        }
    }

    /// <summary>The user moved or resized the window.</summary>
    internal void NoteWindow(DockWindow window)
    {
        if (window != Window || window.WindowState == WindowState.Minimized)
        {
            return;
        }

        bool maximized = window.WindowState == WindowState.Maximized;
        Rect bounds = maximized || !double.IsFinite(window.Left) || !double.IsFinite(window.Top) || window.ActualWidth <= 0 ? _bounds
            : new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
        if (maximized != _maximized || bounds != _bounds)
        {
            _maximized = maximized;
            _bounds = bounds;
            Workspace.NoteLayoutChanged();
        }
    }

    /// <summary>The tree has changed.</summary>
    internal void Sync()
    {
        Frame.Bar.Visibility = Surface.Groups.Count(g => g.IsShown) > 1 ? Visibility.Visible : Visibility.Collapsed;
        Surface.Update();
        Frame.InvalidateMeasure();
        UpdateTitle();
    }

    internal void UpdateTitle()
    {
        DockPane? pane = Panes.FirstOrDefault(p => p.IsActive) ?? Surface.Groups.FirstOrDefault(g => g.Selected is not null)?.Selected;
        Title = pane?.Text ?? string.Empty;
        Frame.Bar.SetText(Title);
        if (Window is not null)
        {
            Window.Title = Title;
        }
    }

    /// <summary>Shows it over the window of the workspace, or takes the window away.</summary>
    internal void ShowFor(bool shown, Window? host)
    {
        if (!shown)
        {
            CloseWindow();
        }
        else if (Window is null)
        {
            Window = new DockWindow(this, host is { IsVisible: true } ? host : null);
            Window.Show();
            if (_maximized && Window is not null)
            {
                Window.WindowState = WindowState.Maximized;
            }
        }
    }

    internal void CloseWindow()
    {
        if (Window is { } window)
        {
            Window = null;
            window.Discard();
        }
    }

    /// <summary>The window is gone, with the one of the workspace for example.</summary>
    internal void OnWindowClosed(DockWindow window)
    {
        if (Window == window)
        {
            Window = null;
        }
    }

    internal void Activate()
    {
        if (Window is { IsActive: false } window)
        {
            window.Activate();
        }
    }

    /// <summary>Its panes are gone.</summary>
    internal void Discard()
    {
        CloseWindow();
        Workspace.Disown(Frame);
    }

    internal void ClosePanes()
    {
        foreach (DockPane pane in Panes.ToArray())
        {
            if (pane.CanClose && pane.Workspace == Workspace && !Workspace.Close(pane))
            {
                break;
            }
        }
    }
}

/// <summary>The window. It has no title bar of its own: the caption or the tabs of its group move it, and with several groups a bar above them.</summary>
internal sealed class DockWindow : Window
{
    private readonly DockFloatingWindow _owner;
    private readonly DockVisualHost _host;
    private bool _discarded;

    internal DockWindow(DockFloatingWindow owner, Window? host)
    {
        _owner = owner;
        Style = null;
        Title = owner.Title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        MinWidth = 120;
        MinHeight = 80;
        FocusVisualStyle = null;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(5), GlassFrameThickness = new Thickness(0), CornerRadius = default, UseAeroCaptionButtons = false });
        Template = CreateTemplate();
        Content = _host = new DockVisualHost(owner.Frame);
        SetBounds(owner.Bounds);
        if (host is not null)
        {
            Owner = host;
            Topmost = host.Topmost;
        }

        Follow();
        CommandManager.AddCanExecuteHandler(this, OnCanExecute);
        CommandManager.AddExecutedHandler(this, OnExecuted);
    }

    private static ControlTemplate CreateTemplate()
    {
        FrameworkElementFactory adorners = new(typeof(System.Windows.Documents.AdornerDecorator));
        adorners.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        ControlTemplate template = new(typeof(Window)) { VisualTree = adorners };
        template.Seal();
        return template;
    }

    /// <summary>The theme of the workspace, for what looks at the window itself.</summary>
    internal void Follow() => Background = DockPart.Brush(_owner.Frame.Palette.Back);

    internal void SetBounds(Rect bounds)
    {
        Left = bounds.X;
        Top = bounds.Y;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        _owner.NoteWindow(this);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _owner.NoteWindow(this);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        _owner.NoteWindow(this);
    }

    /// <summary>Closes the window without asking anyone.</summary>
    internal void Discard()
    {
        _discarded = true;
        _host.Release();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_discarded)
        {
            return;
        }

        // Alt+F4 closes the panes, as their buttons do, and the window goes with the last one. When the window of the
        // workspace closes, this one goes with it whatever is said here, and its panes stay in the layout, which may
        // still be saved.
        e.Cancel = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (_owner.Window == this)
            {
                _owner.ClosePanes();
            }
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _host.Release();
        _owner.OnWindowClosed(this);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && _owner.Workspace.ProcessKey(e))
        {
            e.Handled = true;
        }
    }

    // What the panes of this window leave goes to the workspace: the commands and the shortcuts of the application's
    // window work here too.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.InputSource is not null && !_discarded)
        {
            KeyEventArgs again = new(e.KeyboardDevice, e.InputSource, e.Timestamp, e.Key == Key.System ? e.SystemKey : e.Key) { RoutedEvent = Keyboard.KeyDownEvent };
            _owner.Workspace.RaiseEvent(again);
            e.Handled = again.Handled;
        }
    }

    private void OnCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (!e.Handled && e.Command is RoutedCommand command && command.CanExecute(e.Parameter, _owner.Workspace))
        {
            e.CanExecute = true;
            e.Handled = true;
        }
    }

    private void OnExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (!e.Handled && e.Command is RoutedCommand command)
        {
            command.Execute(e.Parameter, _owner.Workspace);
            e.Handled = true;
        }
    }
}

/// <summary>Holds the frame of a floating window as its visual child only.</summary>
internal sealed class DockVisualHost : FrameworkElement
{
    private FrameworkElement? _child;

    internal DockVisualHost(FrameworkElement child)
    {
        _child = child;
        AddVisualChild(child);
    }

    internal void Release()
    {
        if (_child is { } child)
        {
            _child = null;
            RemoveVisualChild(child);
        }
    }

    protected override int VisualChildrenCount => _child is null ? 0 : 1;

    protected override Visual GetVisualChild(int index) => _child ?? throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size availableSize)
    {
        _child?.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}

/// <summary>The border, the bar and the surface of a floating window.</summary>
internal sealed class DockWindowFrame : DockPart
{
    private readonly DockFloatingWindow _window;

    internal DockWindowFrame(DockFloatingWindow window)
    {
        _window = window;
        FlowDirection = FlowDirection.LeftToRight;
        Bar = new DockWindowBar(window);
        Children.Add(Bar);
        Children.Add(window.Surface);
    }

    internal DockWindowBar Bar { get; }

    protected override void OnPaletteChanged() => _window?.Window?.Follow();

    protected override Size MeasureOverride(Size availableSize)
    {
        Size size = new(double.IsFinite(availableSize.Width) ? availableSize.Width : _window.Bounds.Width, double.IsFinite(availableSize.Height) ? availableSize.Height : _window.Bounds.Height);
        Bar.Measure(new Size(Math.Max(0, size.Width - 2), size.Height));
        _window.Surface.Measure(new Size(Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2 - Bar.DesiredSize.Height)));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double bar = Bar.DesiredSize.Height, width = Math.Max(0, finalSize.Width - 2);
        Bar.Arrange(new Rect(1, 1, width, bar));
        _window.Surface.Arrange(new Rect(1, 1 + bar, width, Math.Max(0, finalSize.Height - 2 - bar)));
        return finalSize;
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        g.DrawRectangle(Brush(Palette.Back), null, new Rect(RenderSize));
        DrawBorder(g, Palette.Border, new Rect(RenderSize));
    }
}

/// <summary>The bar that moves a window with several groups.</summary>
internal sealed class DockWindowBar : DockPart
{
    private readonly DockFloatingWindow _window;
    private readonly TextBlock _title = NewText();
    private readonly DockButton _close = new(DockGlyph.Close, "Close");
    private Point? _pressed;

    internal DockWindowBar(DockFloatingWindow window)
    {
        _window = window;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        FollowDirection(this, window.Workspace);
        Children.Add(_title);
        Children.Add(_close);
        _close.Click += (_, _) => window.ClosePanes();
        OnPaletteChanged();
    }

    internal DockButton CloseButton => _close;

    internal void SetText(string text) => _title.Text = text;

    protected override void OnPaletteChanged() => _title.Foreground = Brush(Palette.Text);

    protected override Size MeasureOverride(Size availableSize)
    {
        _title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _close.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(0, Math.Ceiling(Math.Max(_title.DesiredSize.Height, DockButton.Extent)) + 6);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _close.Arrange(new Rect(Math.Max(0, finalSize.Width - 24), (finalSize.Height - DockButton.Extent) / 2, DockButton.Extent, DockButton.Extent));
        double room = Math.Max(0, finalSize.Width - 36);
        _title.Measure(new Size(room, finalSize.Height));
        _title.Arrange(new Rect(8, 0, room, finalSize.Height));
        return finalSize;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_window.Workspace.Drag is { } drag)
        {
            drag.Cancel();
            e.Handled = true;
        }
        else if (!e.Handled && e.ChangedButton == MouseButton.Left)
        {
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                _pressed = null;
                _window.Maximized = !_window.Maximized;
            }
            else if (CaptureMouse())
            {
                _pressed = e.GetPosition(this);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_window.Workspace.Drag is { } drag && drag.Source == this)
        {
            drag.Move();
            return;
        }

        Point p = e.GetPosition(this);
        if (_pressed is { } from && (Math.Abs(p.X - from.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(p.Y - from.Y) > SystemParameters.MinimumVerticalDragDistance))
        {
            _pressed = null;
            _window.Workspace.StartDrag(this, [.. _window.Panes], wholeWindow: true, from);
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        _pressed = null;
        if (_window.Workspace.Drag is { } drag && drag.Source == this)
        {
            drag.Move();
            drag.Drop();
        }
        else if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptured)
        {
            _pressed = null;
            if (_window.Workspace.Drag is { } drag && drag.Source == this)
            {
                drag.Cancel();
            }
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DockPartAutomationPeer(this, AutomationControlType.TitleBar, () => _title.Text);
}
