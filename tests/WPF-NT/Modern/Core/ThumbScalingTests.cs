// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls.Primitives;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>The distances a <see cref="Thumb"/> reports on a scaled screen.</summary>
public sealed class ThumbScalingTests : ModernTest
{
    [Test]
    public void DragCompleted_ReportsDeviceIndependentUnits()
    {
        foreach (double scale in new[] { 1.0, 2.0 })
        {
            foreach (bool cancel in new[] { false, true })
            {
                var thumb = new Thumb { Width = 100, Height = 100 };
                HeadlessWindow window = Host(thumb, 300, 300);
                window.ChangeScale(scale);
                DoEvents();
                Vector total = default, completed = default;
                thumb.DragDelta += (_, e) => total = new Vector(e.HorizontalChange, e.VerticalChange);
                thumb.DragCompleted += (_, e) => completed = new Vector(e.HorizontalChange, e.VerticalChange);
                Point p = CenterOf(thumb);
                window.MouseMove(p.X * scale, p.Y * scale); // device pixels
                window.MouseDown(p.X * scale, p.Y * scale);
                window.MouseMove((p.X + 20) * scale, (p.Y + 30) * scale);
                DoEvents();
                if (cancel)
                {
                    thumb.CancelDrag();
                }

                window.MouseUp((p.X + 20) * scale, (p.Y + 30) * scale);
                DoEvents();
                Near(20, total.X);
                Near(30, total.Y);
                Near(20, completed.X);
                Near(30, completed.Y);
                CloseWindows();
            }
        }
    }
}
