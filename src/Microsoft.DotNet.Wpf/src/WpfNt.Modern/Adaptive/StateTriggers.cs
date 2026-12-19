// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Collections.ObjectModel;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The base of the triggers that activate a <see cref="VisualState"/> (<c>m:Adaptive.StateTriggers</c>, <see cref="Adaptive.GetStateTriggers"/>):
/// a state applies while one of its triggers is active.
/// </summary>
/// <remarks>
/// A trigger is an element outside the visual tree whose <see cref="FrameworkElement.DataContext"/> follows the
/// element that holds the visual state groups, so its properties can be bound to the view model
/// (<c>IsActive="{Binding IsEditing}"</c>). Derived triggers call <see cref="SetActive"/>.
/// </remarks>
public abstract class StateTriggerBase : FrameworkElement
{
    private bool _active;

    /// <summary>Gets whether the trigger is active.</summary>
    public bool IsTriggerActive => _active;

    /// <summary>Raised when <see cref="IsTriggerActive"/> changes.</summary>
    internal event EventHandler ActiveChanged;

    /// <summary>Sets whether the trigger is active; the state groups are evaluated again when it changes.</summary>
    protected void SetActive(bool isActive)
    {
        if (_active != isActive)
        {
            _active = isActive;
            ActiveChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The precedence among the active triggers of a group (higher wins): custom triggers before adaptive ones, wider
    /// and taller minimums before smaller ones.
    /// </summary>
    internal virtual (int Kind, double Width, double Height) Precedence => (1, 0, 0);

    /// <summary>Called with the window's (viewport's, screen's) size in device-independent pixels.</summary>
    internal virtual void OnWindowSize(Size size)
    {
    }
}

/// <summary>A trigger active while the window is at least <see cref="MinWindowWidth"/> wide and <see cref="MinWindowHeight"/> tall.</summary>
/// <remarks>
/// The window is the element's window: the client area of a desktop window, the browser's viewport for an application
/// in a web page, the screen of a phone or tablet (rotation changes it). Of the qualifying states of a group, the one
/// with the largest minimum width (then height) applies.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class AdaptiveTrigger : StateTriggerBase
{
    /// <summary>The minimum window width (device-independent pixels).</summary>
    public static readonly DependencyProperty MinWindowWidthProperty = DependencyProperty.Register(
        nameof(MinWindowWidth), typeof(double), typeof(AdaptiveTrigger), new PropertyMetadata(0.0, OnMinimumChanged));

    /// <summary>The minimum window height (device-independent pixels).</summary>
    public static readonly DependencyProperty MinWindowHeightProperty = DependencyProperty.Register(
        nameof(MinWindowHeight), typeof(double), typeof(AdaptiveTrigger), new PropertyMetadata(0.0, OnMinimumChanged));

    private Size _window = Size.Empty;

    /// <summary>Gets or sets the minimum window width.</summary>
    public double MinWindowWidth
    {
        get => (double)GetValue(MinWindowWidthProperty);
        set => SetValue(MinWindowWidthProperty, value);
    }

    /// <summary>Gets or sets the minimum window height.</summary>
    public double MinWindowHeight
    {
        get => (double)GetValue(MinWindowHeightProperty);
        set => SetValue(MinWindowHeightProperty, value);
    }

    internal override (int Kind, double Width, double Height) Precedence => (0, MinWindowWidth, MinWindowHeight);

    internal override void OnWindowSize(Size size)
    {
        _window = size;
        Update();
    }

    private static void OnMinimumChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((AdaptiveTrigger)d).Update();

    private void Update() =>
        SetActive(!_window.IsEmpty && _window.Width >= MinWindowWidth && _window.Height >= MinWindowHeight);
}

/// <summary>A trigger active while <see cref="IsActive"/> is true (usually bound to the view model).</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class StateTrigger : StateTriggerBase
{
    /// <summary>Whether the trigger is active.</summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(StateTrigger),
        new PropertyMetadata(false, (d, e) => ((StateTrigger)d).SetActive((bool)e.NewValue)));

    /// <summary>Gets or sets whether the trigger is active.</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }
}

/// <summary>The triggers of a <see cref="VisualState"/> (<c>m:Adaptive.StateTriggers</c>, <see cref="Adaptive.GetStateTriggers"/>).</summary>
public sealed class StateTriggerCollection : Collection<StateTriggerBase>
{
}

/// <summary>The setters of a <see cref="VisualState"/> (<c>m:Adaptive.Setters</c>, <see cref="Adaptive.GetSetters"/>).</summary>
public sealed class StateSetterCollection : Collection<StateSetter>
{
}
