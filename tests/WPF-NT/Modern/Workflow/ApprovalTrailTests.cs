// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class ApprovalTrailTests : ModernTest
{
    internal static ApprovalTrail Create(Orientation orientation = Orientation.Horizontal)
    {
        var trail = new ApprovalTrail { Orientation = orientation };
        trail.Steps.Add(new ApprovalStep { Text = "Maria Lopez", SubText = "Team lead", State = ApprovalState.Approved, Date = new DateTime(2026, 3, 2, 10, 30, 0), Comment = "Budget fits the quarter." });
        trail.Steps.Add(new ApprovalStep { Text = "Ken Adams", SubText = "Finance", State = ApprovalState.Pending });
        trail.Steps.Add(new ApprovalStep { Text = "Sofia Rossi", SubText = "Director", State = ApprovalState.Waiting });
        return trail;
    }

    [Test]
    public void Defaults()
    {
        var trail = new ApprovalTrail();
        Equal(Orientation.Horizontal, trail.Orientation);
        Equal(true, trail.ShowActions);
        Equal(true, trail.ShowComments);
        Equal<string>(null, trail.ApproveText);
        Equal(ApprovalState.Waiting, new ApprovalStep().State);
    }

    [Test]
    public void ActionsTargetFirstPendingStep()
    {
        ApprovalTrail trail = Create();
        var window = Host(trail, 620, 320);
        var events = new List<string>();
        trail.Approved += (s, e) => events.Add("approved:" + e.Step.Text);
        trail.Rejected += (s, e) => events.Add("rejected:" + e.Step.Text);
        trail.StepClick += (s, e) => events.Add("step:" + e.Index);
        trail.CommentClick += (s, e) => events.Add("comment:" + e.Step.Text);

        void Click(Rect r)
        {
            Point p = PointIn(trail, StepperTests.Center(r));
            window.Click(p.X, p.Y);
            DoEvents();
        }

        Click(trail.GetActionBounds(approve: true));
        Click(trail.GetActionBounds(approve: false));
        Click(trail.GetPortraitBounds(2));
        Click(trail.GetCommentBounds(0));
        Equal("approved:Ken Adams,rejected:Ken Adams,step:2,comment:Maria Lopez", string.Join(",", events));

        // Keyboard: End focuses the last part (Approve), Enter activates it.
        window.Key(0x23);
        window.Key(0x0D);
        DoEvents();
        Equal("approved:Ken Adams", events[^1]);

        trail.ShowActions = false;
        DoEvents();
        True(trail.GetActionBounds(approve: true).IsEmpty);
    }

    [Test]
    public void PortraitImagesDraw()
    {
        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(8, 8, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        var pixels = Enumerable.Repeat(unchecked((int)0xFF00C000), 64).ToArray();
        bitmap.WritePixels(new Int32Rect(0, 0, 8, 8), pixels, 32, 0);
        ApprovalTrail trail = Create();
        trail.Steps[2].Image = bitmap;
        var window = Host(trail, 620, 320);
        Wait(300);
        Snapshot(window, "Workflow", "ApprovalTrail.image");
        Point p = PointIn(trail, StepperTests.Center(trail.GetPortraitBounds(2)));
        Equal(System.Windows.Media.Color.FromRgb(0, 0xC0, 0), PixelAt(window, (int)p.X, (int)p.Y));
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "ApprovalTrail", 660, 560, () =>
        {
            var panel = new StackPanel();
            ApprovalTrail horizontal = Create();
            horizontal.Margin = new Thickness(0, 0, 0, 12);
            ApprovalTrail vertical = Create(Orientation.Vertical);
            vertical.ShowComments = false;
            vertical.Width = 360;
            vertical.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(horizontal);
            panel.Children.Add(vertical);
            return panel;
        });
    }
}
