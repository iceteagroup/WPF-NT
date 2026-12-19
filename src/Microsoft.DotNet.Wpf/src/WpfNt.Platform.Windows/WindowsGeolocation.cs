// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform.Windows;

/// <summary>
/// Location on Windows with the location service of Windows 10 and later (<c>Windows.Devices.Geolocation.Geolocator</c>,
/// the Windows Runtime called through its vtables on a thread of the pool, as the rest of the backend calls COM), for
/// <c>Device.Geolocation</c>. The user allows it in Settings (Privacy &amp; security, Location, "Let desktop apps access
/// your location"); when it is off or there is no fix, the location is <see langword="null"/>. Listening reads a new
/// position every second.
/// </summary>
internal sealed unsafe partial class WindowsGeolocation : IPlatformGeolocation
{
    private const string GeolocatorClass = "Windows.Devices.Geolocation.Geolocator";
    private const int RO_INIT_MULTITHREADED = 1;

    // AsyncStatus.
    private const int Started = 0;
    private const int Completed = 1;

    private static readonly Guid s_activationFactory = new("00000035-0000-0000-C000-000000000046");
    private static readonly Guid s_geolocator = new("A9C3BF62-4524-4989-8AA9-DE019D2E551F");
    private static readonly Guid s_asyncInfo = new("00000036-0000-0000-C000-000000000046");

    private readonly object _lock = new();
    private Location? _last;
    private CancellationTokenSource? _listening;

    /// <summary>Gets whether the Windows Runtime has the geolocator (Windows 10 and later).</summary>
    internal static bool IsAvailable
    {
        get
        {
            try
            {
                return OperatingSystem.IsWindowsVersionAtLeast(10) && NativeLibrary.TryLoad("combase.dll", out _);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public Location? GetLastKnownLocation()
    {
        lock (_lock)
        {
            return _last;
        }
    }

    public Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken)
    {
        bool high = request.DesiredAccuracy is GeolocationAccuracy.High or GeolocationAccuracy.Best;
        TimeSpan timeout = request.Timeout;
        return Task.Factory.StartNew(
            () => Locate(high, TimeSpan.Zero, timeout, cancellationToken),
            cancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed)
    {
        StopListening();
        CancellationTokenSource listening = new();
        lock (_lock)
        {
            _listening = listening;
        }

        bool high = request.DesiredAccuracy is GeolocationAccuracy.High or GeolocationAccuracy.Best;
        Thread thread = new(() =>
        {
            DateTimeOffset last = default;
            int misses = 0;
            while (!listening.IsCancellationRequested)
            {
                Location? location = Locate(high, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), listening.Token);
                if (location is not null && location.Timestamp > last)
                {
                    last = location.Timestamp;
                    misses = 0;
                    changed(location);
                }
                else if (location is null && !listening.IsCancellationRequested && ++misses == 3)
                {
                    failed("No location: the location service is off or not allowed for desktop apps (Settings, Privacy & security, Location).");
                    return;
                }

                listening.Token.WaitHandle.WaitOne(1000);
            }
        })
        {
            IsBackground = true,
            Name = "WPF NT location",
        };
        thread.Start();
        return true;
    }

    public void StopListening()
    {
        lock (_lock)
        {
            _listening?.Cancel();
            _listening = null;
        }
    }

    // A thread of its own (the multithreaded apartment): one position, or null.
    private Location? Locate(bool high, TimeSpan maximumAge, TimeSpan timeout, CancellationToken cancellationToken)
    {
        RoInitialize(RO_INIT_MULTITHREADED);
        nint factory = 0, inspectable = 0, geolocator = 0, operation = 0, info = 0, position = 0, coordinate = 0;
        try
        {
            if (!Succeeded(ActivationFactory(out factory))
                || !Succeeded(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(factory, 6))(factory, &inspectable))
                || !Succeeded(QueryInterface(inspectable, s_geolocator, out geolocator)))
            {
                return null;
            }

            // DesiredAccuracy: High (GPS where there is one) or Default (Wi-Fi).
            ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(geolocator, 7))(geolocator, high ? 1 : 0);

            // GetGeopositionAsync(maximumAge, timeout): TimeSpans in 100 ns units.
            if (!Succeeded(((delegate* unmanaged[Stdcall]<nint, long, long, nint*, int>)Slot(geolocator, 14))(geolocator, maximumAge.Ticks, timeout.Ticks, &operation))
                || !Succeeded(QueryInterface(operation, s_asyncInfo, out info)))
            {
                return null;
            }

            int status = Started;
            DateTime deadline = DateTime.UtcNow + timeout + TimeSpan.FromSeconds(1);
            while (true)
            {
                ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(info, 7))(info, &status);
                if (status != Started)
                {
                    break;
                }

                if (cancellationToken.IsCancellationRequested || DateTime.UtcNow > deadline)
                {
                    ((delegate* unmanaged[Stdcall]<nint, int>)Slot(info, 9))(info);   // Cancel
                    return null;
                }

                Thread.Sleep(50);
            }

            // GetResults (IAsyncOperation<Geoposition>), Coordinate (IGeoposition).
            if (status != Completed
                || !Succeeded(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(operation, 8))(operation, &position))
                || !Succeeded(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(position, 6))(position, &coordinate)))
            {
                return null;
            }

            Location location = Read(coordinate);
            lock (_lock)
            {
                _last = location;
            }

            return location;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            Release(coordinate);
            Release(position);
            Release(info);
            Release(operation);
            Release(geolocator);
            Release(inspectable);
            Release(factory);
        }
    }

    // IGeocoordinate: Latitude 6, Longitude 7, Altitude 8, Accuracy 9, AltitudeAccuracy 10, Heading 11, Speed 12, Timestamp 13.
    private static Location Read(nint coordinate)
    {
        double latitude, longitude, accuracy;
        long timestamp;
        ((delegate* unmanaged[Stdcall]<nint, double*, int>)Slot(coordinate, 6))(coordinate, &latitude);
        ((delegate* unmanaged[Stdcall]<nint, double*, int>)Slot(coordinate, 7))(coordinate, &longitude);
        ((delegate* unmanaged[Stdcall]<nint, double*, int>)Slot(coordinate, 9))(coordinate, &accuracy);
        ((delegate* unmanaged[Stdcall]<nint, long*, int>)Slot(coordinate, 13))(coordinate, &timestamp);
        return new Location(latitude, longitude, timestamp > 0 ? DateTimeOffset.FromFileTime(timestamp) : DateTimeOffset.UtcNow)
        {
            Accuracy = accuracy,
            Altitude = Reference(coordinate, 8),
            VerticalAccuracy = Reference(coordinate, 10),
            Course = Reference(coordinate, 11),
            Speed = Reference(coordinate, 12),
        };
    }

    // An IReference<double> property: null when absent.
    private static double? Reference(nint obj, int slot)
    {
        nint reference = 0;
        try
        {
            if (!Succeeded(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(obj, slot))(obj, &reference)) || reference == 0)
            {
                return null;
            }

            double value;
            return Succeeded(((delegate* unmanaged[Stdcall]<nint, double*, int>)Slot(reference, 6))(reference, &value)) && !double.IsNaN(value) ? value : null;
        }
        finally
        {
            Release(reference);
        }
    }

    private static int ActivationFactory(out nint factory)
    {
        factory = 0;
        nint name = 0;
        try
        {
            fixed (char* chars = GeolocatorClass)
            {
                int hr = WindowsCreateString(chars, GeolocatorClass.Length, &name);
                if (!Succeeded(hr))
                {
                    return hr;
                }
            }

            Guid iid = s_activationFactory;
            nint result;
            int created = RoGetActivationFactory(name, &iid, &result);
            factory = Succeeded(created) ? result : 0;
            return created;
        }
        finally
        {
            if (name != 0)
            {
                WindowsDeleteString(name);
            }
        }
    }

    private static int QueryInterface(nint obj, Guid iid, out nint result)
    {
        nint value;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(obj, 0))(obj, &iid, &value);
        result = Succeeded(hr) ? value : 0;
        return hr;
    }

    private static void Release(nint obj)
    {
        if (obj != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(obj, 2))(obj);
        }
    }

    private static nint Slot(nint obj, int index) => (*(nint**)obj)[index];

    private static bool Succeeded(int hr) => hr >= 0;

    [LibraryImport("combase.dll")]
    private static partial int RoInitialize(int initType);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint activatableClassId, Guid* iid, nint* factory);

    [LibraryImport("combase.dll")]
    private static partial int WindowsCreateString(char* sourceString, int length, nint* hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint hstring);
}
