// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using WpfNt.Platform.Media;

namespace WpfNt.Modern.Tests;

/// <summary>
/// WPF's time as a test's: <c>using var time = TestClock.Start();</c> stops the clocks that animations, storyboards,
/// media and touch inertia run on, and <see cref="Advance"/> moves them, so what a test reads after "150 ms" is the
/// state at 150 ms however long the machine took to get there. On the machine's clock such a test depends on the
/// machine's speed: on a slow or loaded one (shared CI runners) frames come further apart, and an animation, a media
/// clock or a fling has moved further than the test assumes by the time it looks (see <see cref="ModernTest.Slowdown"/>,
/// which makes a fast machine behave so).
/// </summary>
/// <remarks>
/// <para>
/// The clocks: the dispatcher's <c>TimeManager</c> (its <c>Clock</c>, an <c>IClock</c>, is replaced by WPF's own
/// <c>TimeManager.TestTimingClock</c>; animations, storyboards, <c>CompositionTarget.Rendering</c>'s time), the clock of
/// manipulations and inertia (<c>ManipulationLogic.Clock</c>, WPF NT) and the headless media backend's
/// (<see cref="HeadlessMedia.ManualClock"/>). They are WPF internals, reached by reflection: nothing in the product
/// changes for it. Dispatcher timers (tooltips, caret, <c>DispatcherTimer</c>) stay on the machine's time: wait for
/// what they do with a condition.
/// </para>
/// <para>
/// Time never goes back: starting takes the clocks over at their current time, and disposing hands the animations back
/// to the machine's clock where the test's clock stands (the time manager is paused across the change, as
/// <c>TimeManager.Pause</c> and <c>Resume</c> do it).
/// </para>
/// </remarks>
public sealed class TestClock : IDisposable
{
    private static readonly Assembly Core = typeof(UIElement).Assembly;
    private static readonly Type MediaContextType = Core.GetType("System.Windows.Media.MediaContext", throwOnError: true)!;
    private static readonly Type TimeManagerType = Core.GetType("System.Windows.Media.Animation.TimeManager", throwOnError: true)!;
    private static readonly Type TimingClockType = TimeManagerType.GetNestedType("TestTimingClock", BindingFlags.NonPublic)!;
    private static readonly PropertyInfo TimeManagerClock = TimeManagerType.GetProperty("Clock")!;
    private static readonly PropertyInfo TimingClockTime = TimingClockType.GetProperty("CurrentTime")!;
    private static readonly Type ManipulationLogic = Core.GetType("System.Windows.Input.ManipulationLogic", throwOnError: true)!;
    private static readonly PropertyInfo ManipulationClock = ManipulationLogic.GetProperty("Clock", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static TestClock s_current;

    private readonly object _mediaContext;
    private readonly object _timeManager;
    private readonly object _timingClock;
    private readonly HeadlessMedia _media;
    private readonly bool _mediaWasManual;
    private long _manipulationTicks;
    private bool _disposed;

    private TestClock()
    {
        _mediaContext = MediaContextType.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { Dispatcher.CurrentDispatcher })!;
        _timeManager = MediaContextType.GetProperty("TimeManager", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_mediaContext)!;

        // Animations: the time manager goes on from where it is, on a clock that moves only with Advance.
        _timingClock = Activator.CreateInstance(TimingClockType, nonPublic: true)!;
        SwitchTimeManagerClock(_timingClock);

        // Manipulations and inertia (100 ns units).
        _manipulationTicks = (long)ManipulationLogic.GetMethod("GetCurrentTimestamp", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        ManipulationClock.SetValue(null, new Func<long>(() => _manipulationTicks));

        // The headless media backend's players.
        _media = ModernTest.Platform?.Media as HeadlessMedia;
        if (_media is not null)
        {
            _mediaWasManual = _media.ManualClock;
            _media.ManualClock = true;
        }
    }

    /// <summary>The time advanced since <see cref="Start"/>.</summary>
    public TimeSpan Elapsed { get; private set; }

    /// <summary>The clock in effect, or null.</summary>
    public static TestClock Current => s_current;

    /// <summary>Takes over the clocks (dispose to give them back). One at a time.</summary>
    public static TestClock Start()
    {
        if (s_current is not null)
        {
            throw new InvalidOperationException("A TestClock is already in effect.");
        }

        return s_current = new TestClock();
    }

    /// <summary>
    /// Moves time forward by <paramref name="milliseconds"/> in one step, then renders: animations tick at the new time
    /// (events such as <c>Completed</c> are raised), media players reach their new position, and the frame is presented
    /// (<see cref="ModernTest.DoEvents"/>).
    /// </summary>
    /// <remarks>
    /// <c>Advance(0)</c> renders a frame without moving time. WPF begins an animation or a storyboard, and applies
    /// <c>Pause</c>, <c>Resume</c> and <c>Seek</c>, with the first frame after the call, at that frame's time: a test
    /// calls <c>Advance(0)</c> after starting something, then <c>Advance(100)</c> is 100 ms into it (without, the
    /// animation would begin at the frame 100 ms later, at its first value).
    /// </remarks>
    public void Advance(double milliseconds)
    {
        Move(milliseconds);

        // A frame at the new time, also when nothing else asks for one (a clock that begins later, a paused one).
        MediaContextType.GetMethod("PostRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_mediaContext, null);
        ModernTest.DoEvents();
    }

    /// <summary>
    /// Moves time forward by <paramref name="milliseconds"/> without rendering: the next frame, whoever asks for it, is
    /// at the new time (a test that injects input between the time's step and the frame, as a touch move sampled by
    /// the frame).
    /// </summary>
    public void Move(double milliseconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (milliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(milliseconds), "Time does not go back.");
        }

        TimeSpan step = TimeSpan.FromMilliseconds(milliseconds);
        Elapsed += step;
        _manipulationTicks += step.Ticks;
        TimingClockTime.SetValue(_timingClock, (TimeSpan)TimingClockTime.GetValue(_timingClock)! + step);
        _media?.Advance(step);
    }

    /// <summary>
    /// Moves time forward by <paramref name="milliseconds"/> in frames of <paramref name="frame"/> milliseconds (16: a
    /// 60 Hz display), each rendered: what depends on the frames in between (inertia steps, per-frame callbacks,
    /// animations begun by others' events) runs as on a display.
    /// </summary>
    public void Run(double milliseconds, double frame = 16)
    {
        for (double left = milliseconds; left > 0; left -= frame)
        {
            Advance(Math.Min(frame, left));
        }
    }

    /// <summary>Gives the clocks back to the machine.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        s_current = null;
        ManipulationClock.SetValue(null, null);
        if (_media is not null)
        {
            _media.ManualClock = _mediaWasManual;
        }

        SwitchTimeManagerClock(null);
    }

    /// <summary>Ends a clock a test left in effect (the runner, after every test).</summary>
    internal static void Reset() => s_current?.Dispose();

    /// <summary>
    /// Replaces the time manager's clock (null: the machine's) keeping its time continuous: paused on the old clock,
    /// resumed on the new one (<c>Resume</c> moves the start time by the difference).
    /// </summary>
    private void SwitchTimeManagerClock(object clock)
    {
        if (clock is not null)
        {
            // The new clock starts at the old one's time (any time would do; this keeps traces readable).
            object old = TimeManagerClock.GetValue(_timeManager)!;
            Type iclock = Core.GetType("System.Windows.Media.Animation.IClock", throwOnError: true)!;
            TimingClockTime.SetValue(clock, (TimeSpan)iclock.GetProperty("CurrentTime")!.GetValue(old)!);
        }

        TimeManagerType.GetMethod("Pause")!.Invoke(_timeManager, null);
        TimeManagerClock.SetValue(_timeManager, clock);
        TimeManagerType.GetMethod("Resume")!.Invoke(_timeManager, null);
    }
}
