// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windows;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The native Windows backend's live resize (<see cref="LiveResizePacer"/>, a border drag inside Windows' sizing loop):
/// a step is rendered synchronously in <c>WM_SIZE</c> only while that fits a frame's time, the steps of a window too
/// large for it coalesce into the asynchronous renders, and the last size always gets its frame. A whole layout and
/// frame per mouse move at 1920x1080 had blocked the sizing loop ("a simple resize almost locks the app"). The clock is
/// the test's: each synchronous render costs what the test says, whatever the machine.
/// </summary>
public sealed class LiveResizeTests : ModernTest
{
    private const long Frequency = 1000; // ticks of the fake clock: milliseconds

    /// <summary>A storm of size steps faster than a frame on a window whose synchronous frame costs 40 ms: one step probes, the rest coalesce, the last size is rendered when the drag ends.</summary>
    [Test]
    public void ExpensiveWindow_StepsCoalesce_LastSizeRendered()
    {
        long now = 0;
        var pacer = new LiveResizePacer(() => now, Frequency);
        var rendered = new List<(int Width, int Height)>();
        (int Width, int Height) size = (1920, 1080);
        void Render()
        {
            rendered.Add(size);
            now += 40; // a whole layout and frame at 1920x1080
        }

        pacer.Begin();
        const int steps = 60;
        for (int i = 0; i < steps; i++)
        {
            size = (1920 - (i * 8), 1080 - (i * 4));
            pacer.Step((long)size.Width * size.Height, Render);
            now += 4; // mouse moves at 250 Hz
        }

        True(pacer.SynchronousSteps <= 1, $"at most the first step blocks the sizing loop ({pacer.SynchronousSteps} of {steps})");
        Equal(steps - pacer.SynchronousSteps, pacer.CoalescedSteps);
        True(pacer.End(Render), "the last size, left to the asynchronous render, is rendered when the drag ends");
        Equal(size, rendered[^1]);

        // The next drag knows the cost: no step of it blocks.
        int before = rendered.Count;
        pacer.Begin();
        for (int i = 0; i < 20; i++)
        {
            size = (1440 + (i * 8), 800 + (i * 4));
            pacer.Step((long)size.Width * size.Height, Render);
        }

        Equal(before, rendered.Count);
        True(pacer.End(Render));
        Equal(size, rendered[^1]);
    }

    /// <summary>A window whose frame fits the budget renders every step synchronously (no stretched or cut frame), and nothing more when the drag ends.</summary>
    [Test]
    public void CheapWindow_EveryStepSynchronous()
    {
        long now = 0;
        var pacer = new LiveResizePacer(() => now, Frequency);
        int renders = 0;
        pacer.Begin();
        for (int i = 0; i < 30; i++)
        {
            True(pacer.Step(800L * 600, () => { renders++; now += 6; }), $"step {i} is synchronous");
        }

        Equal(30, renders);
        True(!pacer.End(() => renders++), "every size had its frame");
        Equal(30, renders);
    }

    /// <summary>The cost is per pixel: after a drag of a large window, a small one is predicted cheap and drawn synchronously; a cost measured once on a busy moment decays over the drags.</summary>
    [Test]
    public void Cost_ScalesWithTheWindow_AndDecays()
    {
        long now = 0;
        var pacer = new LiveResizePacer(() => now, Frequency);
        pacer.Begin();
        pacer.Step(2560L * 1440, () => now += 40);
        True(pacer.PredictedMilliseconds(2560L * 1440) > 16);
        True(pacer.PredictedMilliseconds(800L * 600) < 16, $"a small window is predicted cheap ({pacer.PredictedMilliseconds(800L * 600):0.0} ms)");
        True(pacer.Step(800L * 600, () => now += 5), "the small window's step is synchronous");

        // A step measured at 20 ms (a collection, code compiled for the first time) for a window that costs 10.
        pacer.Begin();
        pacer.Step(1000L * 1000, () => now += 20);
        int drags = 0;
        bool synchronous = false;
        while (!synchronous && drags < 20)
        {
            drags++;
            pacer.Begin();
            synchronous = pacer.Step(1000L * 1000, () => now += 10);
        }

        True(synchronous && drags <= 5, $"probed again after {drags} drags");
    }

    /// <summary>
    /// A resize drag does not allocate a back buffer per frame: the composition thread's back buffer and the window's
    /// surface are kept while they hold the new size (a new 8 MB buffer per resize frame at 1920x1080 before; a
    /// guard against it coming back). Whole frames of a narrower window allocate less than half a frame's bytes.
    /// </summary>
    [Test]
    public void ResizeFrames_KeepTheBackBuffer()
    {
        var panel = new StackPanel { Background = Brushes.White };
        for (int i = 0; i < 8; i++)
        {
            panel.Children.Add(new TextBlock { Text = $"Line {i}", FontFamily = TestFonts.DejaVuSans, FontSize = 14 });
        }

        HeadlessWindow window = Host(panel, 1000, 800);
        DoEvents(50);
        window.UserResize(1000, 800);
        DoEvents(30);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        long allocated = RenderStatistics.RenderAllocatedBytes;
        const int steps = 8;
        for (int i = 1; i <= steps; i++)
        {
            window.UserResize(1000 - (i * 12), 800 - (i * 6));
            DoEvents(30);
        }

        int frames = RenderStatistics.FramesSince(start).Count(f => f.Width < 1000);
        True(frames >= steps / 2, $"the resize steps were rendered ({frames} frames)");
        double perFrame = (RenderStatistics.RenderAllocatedBytes - allocated) / (double)frames;
        True(perFrame < 1000 * 800 * 4 / 2, $"{perFrame / 1024:0} KB allocated per resize frame (a frame is {1000 * 800 * 4 / 1024} KB)");
    }

    /// <summary>
    /// The pacer over a real window (headless, WPF NT's RenderNow): a storm of size steps on a window whose synchronous
    /// frames are made to cost 30 ms renders few of them synchronously, and the window's last frame has the final size.
    /// </summary>
    [Test]
    public void HeadlessWindow_SizeStorm_RendersFewSynchronously_AndTheFinalSize()
    {
        var grid = new Grid { Background = Brushes.White };
        for (int i = 0; i < 6; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            var text = new TextBlock { Text = $"Row {i}", FontFamily = TestFonts.DejaVuSans, FontSize = 14, Margin = new Thickness(8) };
            Grid.SetRow(text, i);
            grid.Children.Add(text);
        }

        HeadlessWindow window = Host(grid, 400, 300);
        DoEvents(50);
        long now = 0;
        var pacer = new LiveResizePacer(() => now, Frequency);
        int renders = 0;
        void Render()
        {
            window.Client.RenderNow();
            renders++;
            now += 30;
        }

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        pacer.Begin();
        const int steps = 40;
        int width = 0, height = 0;
        for (int i = 0; i < steps; i++)
        {
            width = 400 - (i * 3);
            height = 300 - (i * 2);
            window.UserResize(width, height);
            pacer.Step((long)width * height, Render);
        }

        pacer.End(Render);
        True(renders <= 2, $"{renders} synchronous renders for {steps} steps faster than a frame");
        IReadOnlyList<FrameRecord> frames = RenderStatistics.FramesSince(start);
        True(frames.Count > 0, "a frame was presented");
        FrameRecord last = frames[^1];
        Equal((width, height), (last.Width, last.Height));
    }
}
