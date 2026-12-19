// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Base of the self-drawn controls of the Visual group (chips, avatars, meters, gauges, charts...): paints with
/// <see cref="Paint"/> at half opacity when disabled (the mixins' "disabled" state), re-renders on focus and
/// enabled changes, and offers the Wisej <c>Click</c> event with an optional <see cref="ICommand"/>.
/// </summary>
public abstract class VisualControl : ModernControl
{
    private bool _pressed;

    /// <summary>The command executed when the control is activated (click, Enter or Space).</summary>
    public static readonly DependencyProperty CommandProperty = VisualProps.Register<VisualControl, ICommand>(nameof(Command), null, VisualProps.None);

    /// <summary>The parameter of <see cref="Command"/>.</summary>
    public static readonly DependencyProperty CommandParameterProperty = VisualProps.Register<VisualControl, object>(nameof(CommandParameter), null, VisualProps.None);

    static VisualControl()
    {
        FocusVisualStyleProperty.OverrideMetadata(typeof(VisualControl), new FrameworkPropertyMetadata(null));
        IsEnabledProperty.OverrideMetadata(typeof(VisualControl), new UIPropertyMetadata((d, _) => ((UIElement)d).InvalidateVisual()));
    }

    /// <summary>Occurs when the control is clicked (or activated with the keyboard, where the control supports it).</summary>
    [Category("Action"), Description("Occurs when the control is clicked.")]
    public event EventHandler Click;

    /// <summary>Gets or sets the command executed when the control is activated.</summary>
    [Category("Action"), DefaultValue(null)]
    public ICommand Command
    {
        get => (ICommand)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>Gets or sets the parameter of <see cref="Command"/>.</summary>
    [Category("Action"), DefaultValue(null)]
    public object CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>Raises the <see cref="Click"/> event and executes <see cref="Command"/>.</summary>
    protected virtual void OnClick(EventArgs e)
    {
        Click?.Invoke(this, e);
        ICommand command = Command;
        if (command is not null && command.CanExecute(CommandParameter))
        {
            command.Execute(CommandParameter);
        }
    }

    /// <summary>Whether the control shows its keyboard focus ring.</summary>
    protected bool ShowFocus => VisualPaint.ShowFocus(this);

    /// <summary>The control's font family at a pixel size and weight.</summary>
    internal VisualFont UIFont(double pixels, FontWeight? weight = null) => VisualPaint.UIFont(this, pixels, weight);

    /// <summary>The control's own font (FontFamily, FontSize, FontWeight).</summary>
    internal VisualFont ControlFont => new(ModernDraw.Typeface(this), FontSize);

    /// <summary>Whether the left button went down on the control and is still down (a click in progress).</summary>
    protected bool IsPressed => _pressed;

    /// <summary>Paints the control in its local coordinates (<see cref="FrameworkElement.ActualWidth"/> × ActualHeight).</summary>
    protected abstract void Paint(DrawingContext dc);

    protected sealed override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        // A transparent fill makes the whole control hit-testable (like a WinForms control), not only its strokes.
        dc.DrawRectangle(Background ?? Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        bool dim = !IsEnabled;
        if (dim)
        {
            dc.PushOpacity(0.5);
        }

        Paint(dc);
        if (dim)
        {
            dc.Pop();
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    /// <summary>Starts a press: focuses the control (when focusable) and captures the mouse.</summary>
    protected void BeginPress()
    {
        _pressed = true;
        if (Focusable)
        {
            Focus();
        }

        CaptureMouse();
        InvalidateVisual();
    }

    /// <summary>Ends a press; returns whether the pointer is still over the control (a click).</summary>
    protected bool EndPress(MouseButtonEventArgs e)
    {
        bool pressed = _pressed;
        _pressed = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        InvalidateVisual();
        Point p = e.GetPosition(this);
        return pressed && p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pressed)
        {
            _pressed = false;
            InvalidateVisual();
        }
    }
}
