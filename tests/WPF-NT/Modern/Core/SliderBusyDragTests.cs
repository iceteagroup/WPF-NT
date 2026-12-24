// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfNt.Modern.Tests;

/// <summary>Dragging a <see cref="Slider"/> while the app is too busy to arrange it between two mouse moves.</summary>
public sealed class SliderBusyDragTests : ModernTest
{
    [Test]
    public void ASecondDeltaBeforeTheLayout_IsMeasuredFromTheShownThumb()
    {
        var slider = new Slider { Minimum = 0, Maximum = 1000, Value = 500, Width = 300 };
        Host(slider, 400, 100);
        Track track = slider.Track;
        double perPixel = track.ValueFromDistance(1, 0);

        // The thumb hasn't moved on screen after the first delta, so the second one is the whole distance again.
        track.Thumb.RaiseEvent(new DragDeltaEventArgs(-20, 0));
        Near(500 - 20 * perPixel, slider.Value, 0.01);
        track.Thumb.RaiseEvent(new DragDeltaEventArgs(-21, 0));
        Near(500 - 21 * perPixel, slider.Value, 0.01);

        // After a layout the thumb has moved, and the next delta counts from there.
        DoEvents();
        track.Thumb.RaiseEvent(new DragDeltaEventArgs(-4, 0));
        Near(500 - 25 * perPixel, slider.Value, 0.01);
    }
}
