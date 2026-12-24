// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfNt.Modern.Tests;

/// <summary>Panels whose children change while the panel lays them out.</summary>
public sealed class ChildrenAddedInLayoutTests : ModernTest
{
    /// <summary>Runs an action the first time it is measured or arranged.</summary>
    private sealed class Mutator : FrameworkElement
    {
        public Action WhenMeasured, WhenArranged;

        protected override Size MeasureOverride(Size availableSize)
        {
            Action action = WhenMeasured;
            WhenMeasured = null;
            action?.Invoke();
            return new Size(10, 10);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Action action = WhenArranged;
            WhenArranged = null;
            action?.Invoke();
            return finalSize;
        }
    }

    [Test]
    public void Canvas_MeasuresAChildInsertedWhileItMeasures()
    {
        foreach (bool before in new[] { true, false })
        {
            var added = new Button { Content = "added" };
            var canvas = new Canvas();
            var mutator = new Mutator();
            mutator.WhenMeasured = () => canvas.Children.Insert(before ? 0 : 1, added);
            canvas.Children.Add(mutator);
            canvas.Children.Add(new Border());
            Host(canvas, 200, 100);
            True(added.ActualWidth > 0 && added.ActualHeight > 0, $"before {before}: the added button has the size {added.RenderSize}");
        }
    }

    [Test]
    public void Canvas_MeasuresAChildReplacedWhileItMeasures()
    {
        var added = new Button { Content = "added" };
        var canvas = new Canvas();
        canvas.Children.Add(new Border());
        canvas.Children.Add(new Mutator { WhenMeasured = () =>
        {
            canvas.Children.RemoveAt(0);
            canvas.Children.Insert(0, added);
        } });
        Host(canvas, 200, 100);
        True(added.ActualWidth > 0 && added.ActualHeight > 0, $"the added button has the size {added.RenderSize}");
    }

    [Test]
    public void Canvas_ChildRemovedWhileItMeasures_DoesNotThrow()
    {
        var canvas = new Canvas();
        var last = new Border();
        canvas.Children.Add(new Mutator { WhenMeasured = () => canvas.Children.Remove(last) });
        canvas.Children.Add(last);
        Host(canvas, 200, 100);
        Equal(1, canvas.Children.Count);
    }

    [Test]
    public void CanvasAndUniformGrid_ShowAChildAddedWhileTheyArrange()
    {
        foreach (Panel panel in new Panel[] { new Canvas(), new UniformGrid() })
        {
            var added = new Button { Content = "added" };
            panel.Children.Add(new Mutator { WhenArranged = () => panel.Children.Add(added) });
            panel.Children.Add(new Border());
            Host(panel, 200, 100);
            True(added.ActualWidth > 0 && added.ActualHeight > 0, $"{panel.GetType().Name}: the added button has the size {added.RenderSize}");
        }
    }
}
