// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input.Manipulations;
using WpfNt.Platform.Input;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Touch flings: the mobile backends' fling (<see cref="TouchFling"/>, stepped once per frame) moves as far at 30, 60
/// and 120 frames per second, with late frames, as WPF's own inertia (<c>InertiaProcessor2D</c> with a scroll viewer's
/// <c>PanningDeceleration</c>) ticked by its 15 ms timer or once per frame.
/// </summary>
public sealed class TouchFlingTests : ModernTest
{
    // A 292 unit swipe in 120 ms, as the Android emulator test's fling: 2.43 units per millisecond.
    private const double Velocity = 292.0 / 120.0;

    /// <summary>Steps a fling at a frame interval (milliseconds) until it rests; returns the distance moved.</summary>
    private static double Fling(double frameMs, Func<int, double> lateness = null)
    {
        var fling = new TouchFling(0, Velocity, TouchFling.DefaultDeceleration, 1000);
        double time = 1000, moved = 0;
        for (int frame = 1; frame < 100_000; frame++)
        {
            time += frameMs + (lateness?.Invoke(frame) ?? 0);
            bool moving = fling.Step(time, out double dx, out double dy);
            Equal(0.0, dx);
            moved += dy;
            if (!moving)
            {
                break;
            }
        }

        True(fling.IsFinished, "the fling came to rest");
        return moved;
    }

    /// <summary>WPF's inertia for the same release, ticked every <paramref name="tickMs"/> milliseconds.</summary>
    private static double WpfInertia(double tickMs)
    {
        var inertia = new InertiaProcessor2D();
        inertia.TranslationBehavior.InitialVelocityX = 0;
        inertia.TranslationBehavior.InitialVelocityY = (float)Velocity;
        inertia.TranslationBehavior.DesiredDeceleration = (float)TouchFling.DefaultDeceleration;
        double moved = 0;
        bool completed = false;
        inertia.Delta += (_, e) => moved += e.Delta.TranslationY;
        inertia.Completed += (_, _) => completed = true;
        long ticks = 10_000_000; // 100 ns units
        for (int i = 0; i < 100_000 && inertia.Process(ticks); i++)
        {
            ticks += (long)(tickMs * TimeSpan.TicksPerMillisecond);
        }

        True(completed, "WPF's inertia completed");
        return moved;
    }

    /// <summary>
    /// The same swipe flung at 30, 60 and 120 frames per second, and at 60 with every seventh frame 70 ms late, moves
    /// the same distance (within 1%), the distance of WPF's inertia ticked by its 15 ms timer and once per frame (within
    /// 2%): speed² / (2 · PanningDeceleration), about 2960 units for this swipe, more than 1.5 times the swipe (what the
    /// emulator test requires).
    /// </summary>
    [Test]
    public void Fling_SameDistanceAtAnyFrameRate_AsWpfInertia()
    {
        double expected = Velocity * Velocity / (2 * TouchFling.DefaultDeceleration);
        double at30 = Fling(1000.0 / 30), at60 = Fling(1000.0 / 60), at120 = Fling(1000.0 / 120);
        double late = Fling(1000.0 / 60, frame => frame % 7 == 0 ? 70 : 0);
        foreach (double moved in new[] { at30, at60, at120, late })
        {
            Near(expected, moved, expected * 0.01);
        }

        double timer = WpfInertia(15);
        Near(expected, timer, expected * 0.02);
        Near(timer, WpfInertia(1000.0 / 30), expected * 0.02);
        Near(timer, WpfInertia(1000.0 / 120), expected * 0.02);
        Near(timer, at60, expected * 0.02);
        True(at60 > 292 * 1.5, $"a {at60:0} unit fling for a 292 unit swipe");

        // The duration is speed / deceleration; a release without speed does not move; no deceleration does not stop.
        Near(Velocity / TouchFling.DefaultDeceleration, new TouchFling(Velocity, 0, TouchFling.DefaultDeceleration, 0).Duration, 1e-6);
        Equal(0.0, new TouchFling(0, 0, TouchFling.DefaultDeceleration, 0).TotalDistance);
        True(double.IsPositiveInfinity(new TouchFling(1, 0, 0, 0).Duration), "no deceleration: no end");

        // Diagonal: the deceleration acts along the release direction, both axes stop together.
        var diagonal = new TouchFling(-3, 4, 0.001, 0);
        diagonal.Step(diagonal.Duration, out double x, out double y);
        Near(-3 * 2500, x, 1e-6);
        Near(4 * 2500, y, 1e-6);
    }

    /// <summary>
    /// The first finger's timing rules (<see cref="TouchPress"/>, Android and iOS TouchInput) with the fling: a press
    /// held still opens the context menu after 600 ms and its lift does not fling (also with jitter under the slop); a
    /// press held for 450 ms that then moves drags; a quick swipe pans and flings with its release velocity (the last
    /// 100 ms of moves), the distance of WPF's inertia for it; a swipe that rested more than 100 ms before the lift
    /// does not fling, one that rested less does; a slow release does not fling.
    /// </summary>
    [Test]
    public void LongPress_OpensTheMenuWithoutFling_SwipeFlings()
    {
        const double Slop = 24; // 8 dp at 3 pixels per dp
        const double MinimumSpeed = 0.9; // 0.3 dp per ms

        // Held still: the context menu is due at 450 ms (the long press of every target, docs/TOUCH.md); the lift flings nothing.
        var press = new TouchPress();
        press.Down(1000, 500, 800);
        True(!press.IsContextMenuDue(1449), "no menu before 450 ms");
        True(press.IsContextMenuDue(1450), "the menu at 450 ms");
        True(!press.TryGetFlingVelocity(2200, 500, 800, MinimumSpeed, out _, out _), "a long press does not fling");

        // Held with jitter under the slop (as a real finger): still a long press, and no fling.
        press.Down(1000, 500, 800);
        for (int t = 1016, i = 0; t <= 2200; t += 16, i++)
        {
            True(!press.Move(t, 500 + ((i % 3) - 1) * 4, 800 + ((i % 2) * 3), Slop), "jitter stays under the slop");
        }

        True(press.IsContextMenuDue(1600) && !press.Moved, "jitter keeps the long press");
        True(!press.TryGetFlingVelocity(2210, 500, 800, MinimumSpeed, out _, out _), "jitter does not fling");

        // Held 450 ms, then moved: a drag (thumbs, cards), no context menu any more.
        press.Down(1000, 500, 800);
        True(press.Move(1500, 500, 860, Slop), "past the slop");
        True(press.IsHeld(1500), "held before it moved: a drag, not a pan");
        True(!press.IsContextMenuDue(1700), "a press that moved opens no menu");

        // A quick swipe up (3 px/ms for 150 ms): pans (not held), flings at the release velocity.
        press.Down(1000, 500, 1400);
        bool moved = false;
        for (int t = 1010; t <= 1150; t += 10)
        {
            moved = press.Move(t, 500, 1400 - (3 * (t - 1000)), Slop);
        }

        True(moved && !press.IsHeld(1010), "a quick swipe pans");
        True(press.TryGetFlingVelocity(1160, 500, 1400 - (3 * 160), MinimumSpeed, out double vx, out double vy), "a quick swipe flings");
        Near(0, vx, 1e-9);
        Near(-3, vy, 0.05);
        var fling = new TouchFling(vx / 3, vy / 3, TouchFling.DefaultDeceleration, 0);
        Near(1.0 * 1.0 / (2 * TouchFling.DefaultDeceleration), fling.TotalDistance, 20);

        // The same swipe resting before the lift: over 100 ms no fling, under it a fling.
        True(!press.TryGetFlingVelocity(1150 + 120, 500, 1400 - (3 * 150), MinimumSpeed, out _, out _), "rested 120 ms: no fling");
        True(press.TryGetFlingVelocity(1150 + 80, 500, 1400 - (3 * 150), MinimumSpeed, out _, out _), "rested 80 ms: a fling");

        // A slow drag (0.2 px/ms) released while moving: below the minimum speed.
        press.Down(1000, 500, 800);
        for (int t = 1100; t <= 1600; t += 20)
        {
            press.Move(t, 500, 800 + (0.2 * (t - 1000)), Slop);
        }

        True(!press.TryGetFlingVelocity(1610, 500, 800 + (0.2 * 610), MinimumSpeed, out _, out _), "a slow release does not fling");
    }
}
