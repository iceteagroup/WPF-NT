// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform.DBus;

namespace WpfNt.Platform.Desktop;

/// <summary>
/// The desktop's settings through the XDG desktop portal (<c>org.freedesktop.portal.Settings</c> on the session bus):
/// what Wayland sessions have instead of XSETTINGS. The appearance namespace every portal backend implements
/// (<c>org.freedesktop.appearance</c>: color scheme, accent color, contrast) and GNOME's interface, mouse and
/// accessibility settings that GNOME's and other portals pass on (fonts, cursor theme and size, caret blinking,
/// animations, double-click time). Read once with <c>ReadAll</c>, then kept current by <c>SettingChanged</c>; values
/// are keyed <c>namespace.key</c> (bool, int, uint, double, string, or a <see cref="Rgb"/> for the accent color).
/// </summary>
internal sealed class PortalSettings : IDisposable
{
    private const string PortalName = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string SettingsInterface = "org.freedesktop.portal.Settings";

    /// <summary>The namespaces read.</summary>
    internal static readonly string[] Namespaces =
    [
        "org.freedesktop.appearance",
        "org.gnome.desktop.interface",
        "org.gnome.desktop.peripherals.mouse",
        "org.gnome.desktop.a11y.interface",
    ];

    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    private DBusConnection? _bus;

    /// <summary>Raised when a setting changed (any thread).</summary>
    internal event Action? Changed;

    /// <summary>Gets a copy of the values read so far.</summary>
    internal Dictionary<string, object> Values
    {
        get
        {
            lock (_lock)
            {
                return new Dictionary<string, object>(_values, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>
    /// Connects to the session bus and reads the settings; returns false when there is no bus or no portal. Waits at
    /// most <paramref name="timeout"/> (the portal may be started by D-Bus activation).
    /// </summary>
    internal async Task<bool> StartAsync(TimeSpan timeout)
    {
        if (Dialogs.PortalDialogs.SessionBusAddress() is not { } address)
        {
            return false;
        }

        try
        {
            using var cancel = new CancellationTokenSource(timeout);
            DBusConnection bus = await DBusConnection.ConnectAsync(address, cancel.Token).ConfigureAwait(false);
            _bus = bus;
            bus.SignalReceived += OnSignal;
            await bus.CallBusAsync("AddMatch", "s", $"type='signal',interface='{SettingsInterface}',member='SettingChanged'").ConfigureAwait(false);
            DBusMessage reply = await bus.CallAsync(DBusMessage.MethodCall(PortalName, PortalPath, SettingsInterface, "ReadAll", "as", (object)Namespaces), cancel.Token).ConfigureAwait(false);
            if (reply.Values is [Dictionary<object, object?> namespaces, ..])
            {
                lock (_lock)
                {
                    foreach (KeyValuePair<object, object?> ns in namespaces)
                    {
                        if (ns.Key is string name && ns.Value is Dictionary<object, object?> keys)
                        {
                            foreach (KeyValuePair<object, object?> key in keys)
                            {
                                if (key.Key is string k && Unwrap(key.Value) is { } value)
                                {
                                    _values[name + "." + k] = value;
                                }
                            }
                        }
                    }
                }
            }

            return true;
        }
        catch (Exception e) when (e is DBusException or System.IO.IOException or System.Net.Sockets.SocketException or OperationCanceledException or InvalidCastException)
        {
            DBusConnection.Log(e);
            return false;
        }
    }

    private void OnSignal(DBusMessage message)
    {
        if (message.Interface != SettingsInterface || message.Member != "SettingChanged" || message.Values is not [string ns, string key, var raw, ..])
        {
            return;
        }

        if (Unwrap(raw) is not { } value)
        {
            return;
        }

        lock (_lock)
        {
            _values[ns + "." + key] = value;
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// A setting's value as the portal sends it (variants, possibly nested): bool, int, uint, double, string, or the
    /// accent color's <c>(ddd)</c> as a <see cref="Rgb"/> (pure logic). Null for other types.
    /// </summary>
    internal static object? Unwrap(object? value)
    {
        while (value is Variant variant)
        {
            value = variant.Value;
        }

        return value switch
        {
            bool or int or uint or double or string or long or ulong => value,
            byte b => (int)b,
            short s => (int)s,
            ushort us => (int)us,
            object?[] { Length: 3 } rgb when rgb[0] is double r && rgb[1] is double g && rgb[2] is double b => ToRgb(r, g, b),
            _ => null,
        };
    }

    private static object? ToRgb(double r, double g, double b) =>
        r is < 0 or > 1 || g is < 0 or > 1 || b is < 0 or > 1 ? null : new Rgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));

    public void Dispose()
    {
        _bus?.Dispose();
        _bus = null;
    }
}
