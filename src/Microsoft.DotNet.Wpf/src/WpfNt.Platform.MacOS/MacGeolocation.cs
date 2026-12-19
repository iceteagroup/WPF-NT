// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// Location on macOS with Core Location's <c>CLLocationManager</c> (Wi-Fi positioning, or the GPS of a paired iPhone),
/// for <c>Device.Geolocation</c>. Without a delegate class: the manager runs on the main thread and its
/// <c>location</c> is read on the main queue (GCD) until a fresh one arrives. macOS asks the user the first time; an
/// application bundle needs <c>NSLocationUsageDescription</c> in its Info.plist (without it, or denied, the location is
/// <see langword="null"/>).
/// </summary>
internal sealed unsafe class MacGeolocation : IPlatformGeolocation
{
    // CLAuthorizationStatus.
    private const int Restricted = 1;
    private const int Denied = 2;

    private const double PollSeconds = 0.1;
    private const double ListenSeconds = 0.5;

    private static nint s_mainQueue;
    private static delegate* unmanaged<nint, nint, nint, delegate* unmanaged<nint, void>, void> s_dispatchAfter;
    private static delegate* unmanaged<ulong, long, ulong> s_dispatchTime;

    private readonly object _lock = new();
    private readonly List<Poll> _polls = [];
    private nint _manager;
    private Poll? _listening;

    [StructLayout(LayoutKind.Sequential)]
    private struct Coordinate
    {
        public double Latitude;
        public double Longitude;
    }

    /// <summary>Gets whether Core Location and GCD could be loaded.</summary>
    internal static bool IsAvailable { get; } = Load();

    private static bool Load()
    {
        try
        {
            if (ObjC.EnsureLoaded() is not null
                || !NativeLibrary.TryLoad("/System/Library/Frameworks/CoreLocation.framework/CoreLocation", out _)
                || !NativeLibrary.TryLoad("/usr/lib/libSystem.dylib", out nint system)
                || !NativeLibrary.TryGetExport(system, "_dispatch_main_q", out s_mainQueue)
                || !NativeLibrary.TryGetExport(system, "dispatch_after_f", out nint after)
                || !NativeLibrary.TryGetExport(system, "dispatch_time", out nint time))
            {
                return false;
            }

            s_dispatchAfter = (delegate* unmanaged<nint, nint, nint, delegate* unmanaged<nint, void>, void>)after;
            s_dispatchTime = (delegate* unmanaged<ulong, long, ulong>)time;
            return ObjC.Class("CLLocationManager") != 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    public Location? GetLastKnownLocation()
    {
        if (!MacPlatform.IsMainThread)
        {
            return null;
        }

        return Read(Manager, out _);
    }

    public Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken)
    {
        TaskCompletionSource<Location?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        double start = Now();
        double deadline = start + request.Timeout.TotalSeconds;
        Poll poll = new(this, PollSeconds, location =>
        {
            // A fresh fix (not the cached one of an earlier request).
            if (location is not null && location.Timestamp.ToUnixTimeMilliseconds() / 1000.0 >= start - 1)
            {
                completion.TrySetResult(location);
                return false;
            }

            if (Now() > deadline || cancellationToken.IsCancellationRequested || Authorization() is Denied or Restricted)
            {
                completion.TrySetResult(null);
                return false;
            }

            return true;
        });

        OnMainQueue(() =>
        {
            SetAccuracy(request.DesiredAccuracy);
            Begin(poll);
        });
        return completion.Task;
    }

    public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed)
    {
        StopListening();
        double last = 0;
        Poll poll = new(this, ListenSeconds, location =>
        {
            if (Authorization() is Denied or Restricted)
            {
                failed("The location is not allowed (System Settings, Privacy & Security, Location Services).");
                return false;
            }

            if (location is not null && location.Timestamp.ToUnixTimeMilliseconds() / 1000.0 > last)
            {
                last = location.Timestamp.ToUnixTimeMilliseconds() / 1000.0;
                changed(location);
            }

            return true;
        });
        lock (_lock)
        {
            _listening = poll;
        }

        OnMainQueue(() =>
        {
            SetAccuracy(request.DesiredAccuracy);
            Begin(poll);
        });
        return true;
    }

    public void StopListening()
    {
        Poll? poll;
        lock (_lock)
        {
            poll = _listening;
            _listening = null;
        }

        poll?.Cancel();
    }

    private nint Manager
    {
        get
        {
            if (_manager == 0)
            {
                _manager = ObjC.New("CLLocationManager");
            }

            return _manager;
        }
    }

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private int Authorization()
    {
        nint manager = Manager;
        return (int)(ObjC.SendBool(manager, "respondsToSelector:", ObjC.Sel("authorizationStatus"))
            ? ObjC.Send(manager, "authorizationStatus")
            : ObjC.Send(ObjC.Class("CLLocationManager"), "authorizationStatus"));
    }

    private void SetAccuracy(GeolocationAccuracy accuracy)
    {
        // kCLLocationAccuracy...: best -1, ten meters 10, hundred meters 100, kilometer 1000, three kilometers 3000.
        double meters = accuracy switch
        {
            GeolocationAccuracy.Best => -1,
            GeolocationAccuracy.High => 10,
            GeolocationAccuracy.Low => 1000,
            GeolocationAccuracy.Lowest => 3000,
            _ => 100,
        };
        ObjC.SendDouble(Manager, "setDesiredAccuracy:", meters);
    }

    // Main thread: asks once, starts the updates and the poll.
    private void Begin(Poll poll)
    {
        nint manager = Manager;
        if (Authorization() == 0 && ObjC.SendBool(manager, "respondsToSelector:", ObjC.Sel("requestWhenInUseAuthorization")))
        {
            ObjC.Send(manager, "requestWhenInUseAuthorization");
        }

        lock (_lock)
        {
            _polls.Add(poll);
        }

        ObjC.Send(manager, "startUpdatingLocation");
        poll.Schedule();
    }

    // Main thread: a poll ended; the updates stop with the last one.
    private void End(Poll poll)
    {
        bool none;
        lock (_lock)
        {
            _polls.Remove(poll);
            none = _polls.Count == 0;
        }

        if (none && _manager != 0)
        {
            ObjC.Send(_manager, "stopUpdatingLocation");
        }
    }

    private static Location? Read(nint manager, out double timestamp)
    {
        timestamp = 0;
        nint location = ObjC.Send(manager, "location");
        if (location == 0)
        {
            return null;
        }

        Coordinate coordinate = ((delegate* unmanaged<nint, nint, Coordinate>)ObjC.MsgSend)(location, ObjC.Sel("coordinate"));
        timestamp = ObjC.SendDouble(ObjC.Send(location, "timestamp"), "timeIntervalSince1970");
        double horizontal = ObjC.SendDouble(location, "horizontalAccuracy");
        double vertical = ObjC.SendDouble(location, "verticalAccuracy");
        double speed = ObjC.SendDouble(location, "speed");
        double course = ObjC.SendDouble(location, "course");
        return new Location(coordinate.Latitude, coordinate.Longitude, DateTimeOffset.FromUnixTimeMilliseconds((long)(timestamp * 1000)))
        {
            Altitude = vertical >= 0 ? ObjC.SendDouble(location, "altitude") : null,
            Accuracy = horizontal >= 0 ? horizontal : null,
            VerticalAccuracy = vertical >= 0 ? vertical : null,
            Speed = speed >= 0 ? speed : null,
            Course = course >= 0 ? course : null,
        };
    }

    private static void OnMainQueue(Action action) => After(0, action);

    private static void After(double seconds, Action action)
    {
        GCHandle handle = GCHandle.Alloc(action);
        ulong when = s_dispatchTime(0, (long)(seconds * 1e9));
        s_dispatchAfter((nint)when, s_mainQueue, GCHandle.ToIntPtr(handle), &Run);
    }

    [UnmanagedCallersOnly]
    private static void Run(nint context)
    {
        GCHandle handle = GCHandle.FromIntPtr(context);
        Action action = (Action)handle.Target!;
        handle.Free();
        try
        {
            action();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WPF NT (macOS) location: {ex}");
        }
    }

    /// <summary>Reads the location on the main queue every interval while <c>check</c> returns true.</summary>
    private sealed class Poll(MacGeolocation owner, double interval, Func<Location?, bool> check)
    {
        private volatile bool _cancelled;

        internal void Cancel() => _cancelled = true;

        internal void Schedule() => After(interval, Tick);

        private void Tick()
        {
            bool again = false;
            try
            {
                again = !_cancelled && check(Read(owner.Manager, out _));
            }
            finally
            {
                if (again)
                {
                    Schedule();
                }
                else
                {
                    owner.End(this);
                }
            }
        }
    }
}
