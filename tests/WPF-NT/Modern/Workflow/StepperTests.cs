// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

public sealed class StepperTests : ModernTest
{
    internal static Stepper Create(StepperAppearance appearance = StepperAppearance.Numbers, Orientation orientation = Orientation.Horizontal)
    {
        var stepper = new Stepper { Appearance = appearance, Orientation = orientation, AllowStepClick = true };
        stepper.Steps.Add(new Step { Text = "Account", Description = "Company and contacts", State = StepState.Completed });
        stepper.Steps.Add(new Step { Text = "Billing", Description = "Payment method" });
        stepper.Steps.Add(new Step { Text = "Delivery", Description = "Choose a date", Optional = true });
        stepper.Steps.Add(new Step { Text = "Review", Description = "Sign and submit", State = StepState.Error });
        stepper.ActiveIndex = 1;
        return stepper;
    }

    [Test]
    public void Defaults()
    {
        var stepper = new Stepper();
        Equal(-1, stepper.ActiveIndex);
        Equal(Orientation.Horizontal, stepper.Orientation);
        Equal(StepperAppearance.Numbers, stepper.Appearance);
        Equal(false, stepper.AllowStepClick);
        Equal(true, stepper.Linear);
        Equal<string>(null, stepper.OptionalText);
        Throws<ArgumentOutOfRangeException>(() => stepper.ActiveIndex = 0);
        Throws<System.ComponentModel.InvalidEnumArgumentException>(() => stepper.Appearance = (StepperAppearance)9);
        var step = new Step();
        stepper.Steps.Add(step);
        Throws<ArgumentException>(() => new Stepper().Steps.Add(step));
    }

    [Test]
    public void NextPreviousValidateAndComplete()
    {
        Stepper stepper = Create();
        stepper.Steps[3].State = StepState.Pending;
        var validations = new List<(int From, int To)>();
        int changes = 0;
        stepper.Validating += (s, e) => validations.Add((e.Index, e.TargetIndex));
        stepper.ActiveIndexChanged += (s, e) => changes++;

        True(stepper.Next());
        Equal(2, stepper.ActiveIndex);
        Equal(StepState.Completed, stepper.Steps[1].State);
        True(stepper.Previous());
        Equal(1, stepper.ActiveIndex);
        Equal("1>2,2>1", string.Join(",", validations.Select(v => $"{v.From}>{v.To}")));
        Equal(2, changes);

        stepper.Validating += (s, e) => e.Cancel = true;
        True(!stepper.Next());
        Equal(1, stepper.ActiveIndex);

        // The selection follows the step when steps are inserted before it, and resets when it is removed.
        stepper.Steps.Insert(0, new Step { Text = "Intro" });
        Equal(2, stepper.ActiveIndex);
        stepper.Steps.RemoveAt(2);
        Equal(-1, stepper.ActiveIndex);
    }

    [Test]
    public void ClickAndKeyboardNavigateReachableSteps()
    {
        Stepper stepper = Create();
        stepper.Steps[3].State = StepState.Pending;
        stepper.Steps[2].Optional = false;
        var window = Host(stepper, 640, 120);
        var clicks = new List<int>();
        stepper.StepClick += (s, e) => clicks.Add(e.Index);

        // Linear: step 3 is not reachable from step 1 (step 2 is required and pending).
        Point p = PointIn(stepper, Center(stepper.GetStepBounds(3)));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(0, clicks.Count);
        Equal(1, stepper.ActiveIndex);

        p = PointIn(stepper, Center(stepper.GetStepBounds(2)));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("2", string.Join(",", clicks));
        Equal(2, stepper.ActiveIndex);
        Equal(StepState.Completed, stepper.Steps[1].State);
        True(stepper.IsKeyboardFocused);

        // Keyboard: Left moves the focus cue to the previous step, Enter activates it.
        window.Key(0x25); // Left
        window.Key(0x0D); // Enter
        DoEvents();
        Equal("2,1", string.Join(",", clicks));
        Equal(1, stepper.ActiveIndex);
    }

    [Test]
    public void NarrowWidthEllipsizesLabels()
    {
        Stepper stepper = Create();
        stepper.Steps[0].Text = "Extraordinarily long account title";
        var window = Host(stepper, 300, 90);
        // One line per header: the marker row plus one description line.
        Rect header = stepper.GetStepBounds(0);
        True(header.Height < 60, $"header {header}");
        True(stepper.DesiredSize.Height < 70, $"height {stepper.DesiredSize.Height}");
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "Stepper", 700, 420, () =>
        {
            var panel = new StackPanel();
            Stepper numbers = Create();
            numbers.Margin = new Thickness(0, 0, 0, 10);
            Stepper bars = Create(StepperAppearance.Bars);
            bars.Margin = new Thickness(0, 0, 0, 10);
            Stepper vertical = Create(StepperAppearance.Dots, Orientation.Vertical);
            vertical.Width = 300;
            vertical.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(numbers);
            panel.Children.Add(bars);
            panel.Children.Add(vertical);
            return panel;
        });
    }

    internal static Point Center(Rect r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));
}
