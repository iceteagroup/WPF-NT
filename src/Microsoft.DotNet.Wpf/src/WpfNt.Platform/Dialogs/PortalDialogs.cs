// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform.DBus;

namespace WpfNt.Platform.Dialogs;

/// <summary>
/// File dialogs through the XDG desktop portal (<c>org.freedesktop.portal.FileChooser</c> on the session bus): the
/// desktop's own file chooser (GNOME, KDE, the GTK backend elsewhere), also for sandboxed (Flatpak, Snap) applications.
/// Message boxes are not offered by the portal: WPF NT draws its own.
/// </summary>
/// <remarks>
/// The portal answers asynchronously (a <c>Response</c> signal on the request object), so the dispatcher keeps running
/// while the chooser is open. Without a session bus or a portal implementing the file chooser, the dialogs are
/// <see cref="PlatformDialogStatus.Unavailable"/> and WPF NT shows its own.
/// </remarks>
public sealed class PortalDialogs : IPlatformDialogs
{
    private const string PortalName = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string FileChooser = "org.freedesktop.portal.FileChooser";

    private static int s_token;

    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private DBusConnection? _bus;
    private uint? _version;
    private bool _unavailable;

    /// <summary>Gets the instance shared by the platforms that use the portal.</summary>
    public static PortalDialogs Shared { get; } = new();

    /// <summary>Gets or sets the session bus address, or null for <c>DBUS_SESSION_BUS_ADDRESS</c>.</summary>
    public string? BusAddress { get; set; }

    /// <summary>Gets or sets the portal's <c>parent_window</c> for an owner window (<c>x11:XID</c>), or null.</summary>
    public Func<Windowing.IPlatformWindow, string?>? ParentWindowIdentifier { get; set; }

    /// <inheritdoc/>
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request) => Task.FromResult(PlatformMessageBoxResult.Unavailable);

    /// <inheritdoc/>
    public async Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        DBusConnection? bus = await ConnectAsync().ConfigureAwait(false);
        if (bus is null || (request.Kind == PlatformFileDialogKind.Folder && _version < 3))
        {
            return PlatformFileDialogResult.Unavailable;
        }

        string token = "wpfnt" + Interlocked.Increment(ref s_token).ToString(CultureInfo.InvariantCulture);
        string sender = bus.UniqueName.TrimStart(':').Replace('.', '_');
        string requestPath = $"{PortalPath}/request/{sender}/{token}";
        var response = new TaskCompletionSource<DBusMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        string expectedPath = requestPath;
        void OnSignal(DBusMessage signal)
        {
            if (signal.Member == "Response" && signal.Interface == "org.freedesktop.portal.Request" && signal.Path == Volatile.Read(ref expectedPath))
            {
                response.TrySetResult(signal);
            }
        }

        void OnClosed(Exception? e) => response.TrySetException(new DBusException("org.freedesktop.DBus.Error.Disconnected", "The session bus closed."));

        bus.SignalReceived += OnSignal;
        bus.Closed += OnClosed;
        try
        {
            string match = $"type='signal',interface='org.freedesktop.portal.Request',member='Response',path='{requestPath}'";
            await bus.CallBusAsync("AddMatch", "s", match).ConfigureAwait(false);
            try
            {
                var options = BuildOptions(request, token);
                string parent = request.Owner is { } owner ? ParentWindowIdentifier?.Invoke(owner) ?? string.Empty : string.Empty;
                string method = request.Kind == PlatformFileDialogKind.Save ? "SaveFile" : "OpenFile";
                DBusMessage reply = await bus.CallAsync(DBusMessage.MethodCall(PortalName, PortalPath, FileChooser, method, "ssa{sv}", parent, request.Title ?? string.Empty, options)).ConfigureAwait(false);

                // Portals older than version 0.9 do not use the handle token: the request is the path returned.
                if (reply.Values.Length > 0 && reply.Values[0] is ObjectPath handle && handle.Value != requestPath)
                {
                    Volatile.Write(ref expectedPath, handle.Value);
                    await bus.CallBusAsync("AddMatch", "s", $"type='signal',interface='org.freedesktop.portal.Request',member='Response',path='{handle.Value}'").ConfigureAwait(false);
                }

                DBusMessage answer = await response.Task.ConfigureAwait(false);
                return ToResult(request, answer);
            }
            finally
            {
                bus.TrySend(DBusMessage.MethodCall("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "RemoveMatch", "s", match));
            }
        }
        catch (DBusException e)
        {
            DBusConnection.Log(e);

            // The portal failed (no file chooser backend for this desktop): WPF NT's own dialog.
            return PlatformFileDialogResult.Unavailable;
        }
        finally
        {
            bus.SignalReceived -= OnSignal;
            bus.Closed -= OnClosed;
        }
    }

    /// <summary>The portal's options of a request (<c>a{sv}</c>).</summary>
    internal static Dictionary<string, object?> BuildOptions(PlatformFileDialogRequest request, string token)
    {
        var options = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["handle_token"] = new Variant("s", token),
            ["modal"] = new Variant("b", true),
        };

        if (request.Kind != PlatformFileDialogKind.Save)
        {
            options["multiple"] = new Variant("b", request.Multiselect);
        }

        if (request.Kind == PlatformFileDialogKind.Folder)
        {
            options["directory"] = new Variant("b", true);
        }
        else if (request.Filters.Count > 0)
        {
            var filters = new List<object?>();
            foreach (PlatformFileFilter filter in request.Filters)
            {
                filters.Add(ToPortalFilter(filter));
            }

            options["filters"] = new Variant("a(sa(us))", filters);
            options["current_filter"] = new Variant("(sa(us))", ToPortalFilter(request.InitialFilter!));
        }

        string folder = request.StartDirectory;
        if (folder.Length > 0 && Directory.Exists(folder))
        {
            options["current_folder"] = new Variant("ay", NullTerminated(Path.GetFullPath(folder)));
        }

        if (request.Kind == PlatformFileDialogKind.Save)
        {
            string name = request.ProposedName;
            if (name.Length > 0)
            {
                options["current_name"] = new Variant("s", name);
            }

            if (Path.IsPathFullyQualified(request.FileName) && File.Exists(request.FileName))
            {
                options["current_file"] = new Variant("ay", NullTerminated(request.FileName));
            }
        }

        return options;
    }

    /// <summary>A filter as the portal's <c>(sa(us))</c>: glob patterns, made case-insensitive (<c>*.[tT][xX][tT]</c>).</summary>
    internal static object?[] ToPortalFilter(PlatformFileFilter filter)
    {
        var patterns = new List<object?>();
        foreach (string pattern in filter.Patterns)
        {
            patterns.Add(new object?[] { 0u, PlatformFileFilter.IsMatchAll(pattern) ? "*" : CaseInsensitiveGlob(pattern) });
        }

        if (patterns.Count == 0)
        {
            patterns.Add(new object?[] { 0u, "*" });
        }

        return [filter.Name, patterns];
    }

    /// <summary>Makes a glob pattern match letters of either case (GTK's patterns are case-sensitive).</summary>
    internal static string CaseInsensitiveGlob(string pattern)
    {
        var builder = new StringBuilder(pattern.Length * 4);
        foreach (char c in pattern)
        {
            char lower = char.ToLowerInvariant(c), upper = char.ToUpperInvariant(c);
            if (lower != upper)
            {
                builder.Append('[').Append(lower).Append(upper).Append(']');
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>Turns the portal's <c>Response</c> (<c>u response, a{sv} results</c>) into a result.</summary>
    internal static PlatformFileDialogResult ToResult(PlatformFileDialogRequest request, DBusMessage answer)
    {
        object?[] values = answer.Values;
        uint code = values.Length > 0 ? Convert.ToUInt32(values[0], CultureInfo.InvariantCulture) : 2;
        if (code != 0)
        {
            return PlatformFileDialogResult.Cancelled;
        }

        var paths = new List<string>();
        int filterIndex = 0;
        if (values.Length > 1 && values[1] is Dictionary<object, object?> results)
        {
            if (results.TryGetValue("uris", out object? uris) && uris is Variant { Value: List<object?> list })
            {
                foreach (object? item in list)
                {
                    if (item is string uri && Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.IsFile)
                    {
                        paths.Add(parsed.LocalPath);
                    }
                }
            }

            if (results.TryGetValue("current_filter", out object? current) && current is Variant { Value: object?[] { Length: > 0 } chosen } && chosen[0] is string name)
            {
                for (int i = 0; i < request.Filters.Count; i++)
                {
                    if (request.Filters[i].Name == name)
                    {
                        filterIndex = i + 1;
                        break;
                    }
                }
            }
        }

        if (paths.Count == 0)
        {
            return PlatformFileDialogResult.Cancelled;
        }

        // The portal's choosers ask before replacing a file (GTK, GNOME and KDE confirm overwrites themselves).
        return PlatformFileDialogResult.Accepted(paths, filterIndex, overwriteConfirmed: request.Kind == PlatformFileDialogKind.Save);
    }

    private static byte[] NullTerminated(string path)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(path) + 1];
        Encoding.UTF8.GetBytes(path, bytes);
        return bytes;
    }

    /// <summary>The session bus address: <c>DBUS_SESSION_BUS_ADDRESS</c>, or <c>$XDG_RUNTIME_DIR/bus</c>.</summary>
    internal static string? SessionBusAddress()
    {
        string? session = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        if (string.IsNullOrEmpty(session) && Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime
            && File.Exists(Path.Combine(runtime, "bus")))
        {
            session = "unix:path=" + Path.Combine(runtime, "bus");
        }

        return string.IsNullOrEmpty(session) ? null : session;
    }

    /// <summary>Connects to the session bus and checks that a portal offers the file chooser; null when not.</summary>
    private async Task<DBusConnection?> ConnectAsync()
    {
        await _connectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_bus is { IsConnected: true })
            {
                return _bus;
            }

            if (_unavailable || (BusAddress ?? SessionBusAddress()) is not { } address)
            {
                return null;
            }

            DBusConnection bus;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                bus = await DBusConnection.ConnectAsync(address, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is DBusException or IOException or System.Net.Sockets.SocketException or OperationCanceledException)
            {
                DBusConnection.Log(e);
                return null;
            }

            try
            {
                // The portal is started by D-Bus activation on the first call: give it time.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                DBusMessage version = await bus.CallAsync(
                    DBusMessage.MethodCall(PortalName, PortalPath, "org.freedesktop.DBus.Properties", "Get", "ss", FileChooser, "version"),
                    timeout.Token).ConfigureAwait(false);
                _version = version.Values.Length > 0 && version.Values[0] is Variant { Value: var v } ? Convert.ToUInt32(v, CultureInfo.InvariantCulture) : 1;
            }
            catch (Exception e) when (e is DBusException or OperationCanceledException)
            {
                // No portal, or none with a file chooser: remembered for the process.
                DBusConnection.Log(e);
                _unavailable = true;
                bus.Dispose();
                return null;
            }

            _bus = bus;
            return bus;
        }
        finally
        {
            _connectLock.Release();
        }
    }
}
