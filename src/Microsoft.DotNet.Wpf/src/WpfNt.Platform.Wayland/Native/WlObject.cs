// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Wayland.Native;

/// <summary>Receives the events of a <see cref="WlObject"/>.</summary>
internal unsafe delegate void WlEventHandler(uint opcode, WlArgument* args);

/// <summary>
/// A protocol object (a <c>wl_proxy</c>): requests go through <c>wl_proxy_marshal_array_flags</c>, and its events come
/// to <see cref="Events"/> through one dispatcher (<c>wl_proxy_add_dispatcher</c>) with the arguments as an array, so
/// no listener table per interface is needed. An exception thrown by a handler is kept and thrown again when the
/// dispatch returns (<see cref="ThrowPending"/>): it must not unwind through libwayland.
/// </summary>
internal sealed unsafe class WlObject
{
    [ThreadStatic]
    private static ExceptionDispatchInfo? s_pending;

    private GCHandle _self;

    private WlObject(IntPtr handle, string interfaceName)
    {
        Handle = handle;
        InterfaceName = interfaceName;
    }

    /// <summary>Gets the proxy (zero once destroyed).</summary>
    internal IntPtr Handle { get; private set; }

    /// <summary>Gets the name of the object's interface.</summary>
    internal string InterfaceName { get; }

    /// <summary>Gets the version the object was created with.</summary>
    internal uint Version => Handle == IntPtr.Zero ? 0 : Wl.wl_proxy_get_version(Handle);

    /// <summary>Gets or sets the handler of the object's events (null: they are ignored).</summary>
    internal WlEventHandler? Events { get; set; }

    /// <summary>Gets or sets what the object belongs to (a window, a data offer, ...).</summary>
    internal object? Tag { get; set; }

    /// <summary>Wraps a proxy and receives its events.</summary>
    internal static WlObject? Wrap(IntPtr handle, string interfaceName, WlEventHandler? events = null)
    {
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var o = new WlObject(handle, interfaceName) { Events = events };
        o._self = GCHandle.Alloc(o);
        IntPtr self = GCHandle.ToIntPtr(o._self);
        Wl.wl_proxy_add_dispatcher(handle, &Dispatch, self, self);
        return o;
    }

    /// <summary>Wraps a proxy whose events libwayland handles itself (<c>wl_display</c>), or someone else does.</summary>
    internal static WlObject Borrow(IntPtr handle, string interfaceName) => new(handle, interfaceName);

    /// <summary>Gets the object wrapping a proxy that came in an event (<c>o</c> argument), or null.</summary>
    internal static WlObject? FromProxy(IntPtr proxy)
    {
        if (proxy == IntPtr.Zero)
        {
            return null;
        }

        // The user data is the GCHandle given to wl_proxy_add_dispatcher (null for proxies not wrapped).
        IntPtr self = Wl.wl_proxy_get_user_data(proxy);
        return self == IntPtr.Zero ? null : GCHandle.FromIntPtr(self).Target as WlObject;
    }

    /// <summary>Sends a request.</summary>
    internal void Send(uint opcode, ReadOnlySpan<WlArgument> args = default)
    {
        if (Handle == IntPtr.Zero)
        {
            return;
        }

        fixed (WlArgument* a = args)
        {
            Wl.wl_proxy_marshal_array_flags(Handle, opcode, null, Wl.wl_proxy_get_version(Handle), 0, a);
        }
    }

    /// <summary>Sends a request that creates an object (its <c>new_id</c> argument is <see cref="WlArgument.NewId"/>).</summary>
    internal WlObject? Create(uint opcode, string interfaceName, ReadOnlySpan<WlArgument> args, WlEventHandler? events = null, uint version = 0)
    {
        if (Handle == IntPtr.Zero)
        {
            return null;
        }

        IntPtr proxy;
        fixed (WlArgument* a = args)
        {
            proxy = Wl.wl_proxy_marshal_array_flags(Handle, opcode, Protocols.Get(interfaceName), version == 0 ? Wl.wl_proxy_get_version(Handle) : version, 0, a);
        }

        return Wrap(proxy, interfaceName, events);
    }

    /// <summary>Sends the destructor request (or only destroys the proxy for interfaces without one: opcode null).</summary>
    internal void Destroy(uint? opcode, ReadOnlySpan<WlArgument> args = default)
    {
        IntPtr handle = Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        Handle = IntPtr.Zero;
        Events = null;
        if (opcode is { } destructor)
        {
            fixed (WlArgument* a = args)
            {
                Wl.wl_proxy_marshal_array_flags(handle, destructor, null, Wl.wl_proxy_get_version(handle), Wl.MarshalFlagDestroy, a);
            }
        }
        else
        {
            Wl.wl_proxy_destroy(handle);
        }

        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    /// <summary>Throws the exception a handler threw during the last dispatch, if any.</summary>
    internal static void ThrowPending()
    {
        ExceptionDispatchInfo? pending = s_pending;
        if (pending is not null)
        {
            s_pending = null;
            pending.Throw();
        }
    }

    [UnmanagedCallersOnly]
    private static int Dispatch(IntPtr implementation, IntPtr proxy, uint opcode, IntPtr message, WlArgument* args)
    {
        try
        {
            if (GCHandle.FromIntPtr(implementation).Target is WlObject o && o.Handle != IntPtr.Zero)
            {
                o.Events?.Invoke(opcode, args);
            }
        }
        catch (Exception e)
        {
            if (s_pending is null)
            {
                s_pending = ExceptionDispatchInfo.Capture(e);
            }
            else
            {
                WaylandPlatform.Log("an exception after another in the same dispatch: " + e);
            }
        }

        return 0;
    }
}
