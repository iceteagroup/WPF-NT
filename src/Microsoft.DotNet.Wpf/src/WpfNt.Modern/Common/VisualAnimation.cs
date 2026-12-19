// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Threading;

namespace System.Windows.Controls.Modern;

/// <summary>
/// A cheap value transition for the visual modern controls (meter fill, gauge sweep, chart fade): a
/// <see cref="DispatcherTimer"/> re-renders the owner until the duration has elapsed. <see cref="Progress"/> goes
/// from 0 to 1 with an ease curve.
/// </summary>
internal sealed class VisualAnimation
{
    private readonly UIElement _owner;
    private readonly int _duration;
    private DispatcherTimer _timer;
    private DateTime _start;

    /// <summary>Whether transitions run at all (SystemParameters.ClientAreaAnimation; tests turn it off).</summary>
    internal static bool Enabled { get; set; } = SafeClientAreaAnimation();

    internal VisualAnimation(UIElement owner, int durationMilliseconds)
    {
        _owner = owner;
        _duration = Math.Max(1, durationMilliseconds);
    }

    /// <summary>Whether a transition is running.</summary>
    internal bool IsRunning => _timer is not null;

    /// <summary>The eased progress of the running transition (1 when none runs).</summary>
    internal double Progress
    {
        get
        {
            if (_timer is null)
            {
                return 1;
            }

            double t = Math.Clamp((DateTime.UtcNow - _start).TotalMilliseconds / _duration, 0, 1);

            // CSS "ease" approximated by a smoothstep.
            return t * t * (3 - (2 * t));
        }
    }

    /// <summary>Interpolates from <paramref name="from"/> to <paramref name="to"/> with the current progress.</summary>
    internal double Interpolate(double from, double to) => from + ((to - from) * Progress);

    /// <summary>Starts (or restarts) a transition when animations are enabled and the owner is shown.</summary>
    internal void Start()
    {
        if (!Enabled || !_owner.IsVisible)
        {
            Stop();
            return;
        }

        _start = DateTime.UtcNow;
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render, _owner.Dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
            _timer.Tick += OnTick;
            _timer.Start();
        }

        _owner.InvalidateVisual();
    }

    internal void Stop()
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer = null;
            _owner.InvalidateVisual();
        }
    }

    private void OnTick(object sender, EventArgs e)
    {
        if ((DateTime.UtcNow - _start).TotalMilliseconds >= _duration || !_owner.IsVisible)
        {
            Stop();
            return;
        }

        _owner.InvalidateVisual();
    }

    private static bool SafeClientAreaAnimation()
    {
        try
        {
            return SystemParameters.ClientAreaAnimation;
        }
        catch (Exception)
        {
            return true;
        }
    }
}

/// <summary>A repeating render tick (pulsing dots): re-renders the owner while it is active.</summary>
internal sealed class VisualTicker
{
    private readonly UIElement _owner;
    private readonly int _interval;
    private DispatcherTimer _timer;

    internal VisualTicker(UIElement owner, int intervalMilliseconds)
    {
        _owner = owner;
        _interval = intervalMilliseconds;
    }

    /// <summary>Seconds since the ticker started (the animation phase).</summary>
    internal double Seconds => _timer is null ? 0 : (DateTime.UtcNow - StartTime).TotalSeconds;

    private DateTime StartTime { get; set; } = DateTime.UtcNow;

    /// <summary>Whether the ticker runs.</summary>
    internal bool IsRunning => _timer is not null;

    /// <summary>Starts or stops the ticker (it only runs while animations are enabled).</summary>
    internal void Update(bool active)
    {
        active &= VisualAnimation.Enabled;
        if (active && _timer is null)
        {
            StartTime = DateTime.UtcNow;
            _timer = new DispatcherTimer(DispatcherPriority.Render, _owner.Dispatcher) { Interval = TimeSpan.FromMilliseconds(_interval) };
            _timer.Tick += (_, _) =>
            {
                if (!_owner.IsVisible)
                {
                    Update(false);
                    return;
                }

                _owner.InvalidateVisual();
            };
            _timer.Start();
        }
        else if (!active && _timer is not null)
        {
            _timer.Stop();
            _timer = null;
        }
    }
}
