// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using NT.Reactor;

// The NT Reactor source generator writes Badge(), .Count(), .Caption() and .OnCountChanged() for this control.
[assembly: ReactorWrapper(typeof(ReactorSample.Badge))]

namespace ReactorSample;

/// <summary>An application's own control: a text block that shows a caption and a count.</summary>
public class Badge : TextBlock
{
    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int), typeof(Badge), new PropertyMetadata(0, (d, _) => ((Badge)d).OnCountChanged()));

    public Badge() => Update();

    /// <summary>The count (a dependency property).</summary>
    public int Count
    {
        get => (int)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    /// <summary>The caption before the count (a CLR property, reset to its [DefaultValue]).</summary>
    [DefaultValue("Badge")]
    public string Caption
    {
        get;
        set { field = value; Update(); }
    } = "Badge";

    /// <summary>Raised when <see cref="Count"/> changes.</summary>
    public event EventHandler? CountChanged;

    private void OnCountChanged()
    {
        Update();
        CountChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Update() => Text = $"{Caption}: {Count}";
}
