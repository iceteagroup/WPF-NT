// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WpfNt.Platform.Desktop;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The clipboard (<c>wl_data_device</c>), the primary selection (<c>zwp_primary_selection_device_v1</c>) and drops from
/// other applications. Content travels in the types freedesktop applications share (<see cref="MimeContent"/>, as the
/// X11 backend's selections): text, HTML, URI lists and GNOME's copied files, PNG, WPF NT's token and named formats.
/// Another application's data is read through a pipe the compositor hands it (<c>receive</c>); WPF NT's own data is
/// written to the pipe of a <c>send</c> request in the background, and read back without the compositor while WPF NT
/// owns the selection.
/// </summary>
internal sealed unsafe class WaylandSelections : IPlatformClipboard, IDisposable
{
    private const int ReadTimeout = 3000;

    private readonly WaylandConnection _connection;
    private readonly WaylandSeat _seat;
    private readonly Dictionary<IntPtr, Offer> _offers = new();
    private WlObject? _device;
    private Offer? _selection;
    private WlObject? _source;
    private Dictionary<string, byte[]>? _owned;
    private Action? _changed;

    // The drag over a window of the connection (drops from other applications).
    private Offer? _drag;
    private WaylandWindow? _dragWindow;
    private uint _dragSerial;
    private double _dragX;
    private double _dragY;
    private PlatformClipboardContent? _dragContent;

    // The data of WPF NT's own drag out of one of its windows, while it runs.
    private Dictionary<string, byte[]>? _outgoing;

    internal WaylandSelections(WaylandConnection connection, WaylandSeat seat)
    {
        _connection = connection;
        _seat = seat;
        _device = connection.DataDeviceManager!.Create(Op.DataDeviceManagerGetDevice, "wl_data_device", [WlArgument.NewId, WlArgument.Object(seat.Proxy)], OnDeviceEvent);
        if (connection.PrimarySelectionManager is { } manager)
        {
            Primary = new WaylandPrimarySelection(this, connection, manager, seat);
        }
    }

    /// <summary>Gets the primary selection, or null when the compositor has none.</summary>
    internal WaylandPrimarySelection? Primary { get; }

    internal WaylandConnection Connection => _connection;

    internal WaylandSeat Seat => _seat;

    public event Action? Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }

    /// <summary>Gets the types the clipboard's content is offered in (for tests), or none.</summary>
    internal IReadOnlyList<string> SelectionTypes => _owned is not null ? new List<string>(_owned.Keys) : _selection?.Types ?? (IReadOnlyList<string>)Array.Empty<string>();

    public string? GetText()
    {
        if (_owned is { } owned)
        {
            return MimeContent.ReadText(owned.Keys, type => owned.TryGetValue(type, out byte[]? bytes) ? bytes : null);
        }

        return _selection is { } offer ? MimeContent.ReadText(offer.Types, type => Receive(offer.Proxy, Op.DataOfferReceive, type)) : null;
    }

    /// <summary>Reads the clipboard's offer through the compositor even while WPF NT owns it (tests: another application's view).</summary>
    internal PlatformClipboardContent? ReadOfferThroughCompositor() =>
        _selection is { } offer ? MimeContent.Decode(offer.Types, type => Receive(offer.Proxy, Op.DataOfferReceive, type)) : null;

    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    public PlatformClipboardContent? GetContent()
    {
        if (_owned is { } owned)
        {
            return MimeContent.Decode(owned.Keys, type => owned.TryGetValue(type, out byte[]? bytes) ? bytes : null);
        }

        return _selection is { } offer ? MimeContent.Decode(offer.Types, type => Receive(offer.Proxy, Op.DataOfferReceive, type)) : null;
    }

    public void SetContent(PlatformClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (_device is null || _connection.DataDeviceManager is not { } manager)
        {
            return;
        }

        Dictionary<string, byte[]>? data = content.IsEmpty && content.Token is null ? null : MimeContent.Encode(content);
        _source?.Destroy(Op.DataSourceDestroy);
        _source = null;
        _owned = data;
        if (data is null)
        {
            _device.Send(Op.DataDeviceSetSelection, [WlArgument.Ptr(IntPtr.Zero), WlArgument.Uint(_seat.LastSerial)]);
        }
        else
        {
            WlObject? source = manager.Create(Op.DataDeviceManagerCreateSource, "wl_data_source", [WlArgument.NewId]);
            if (source is not null)
            {
                source.Events = (opcode, args) => OnSourceEvent(source, data, opcode, args);
                OfferTypes(source, Op.DataSourceOffer, data.Keys);
                _source = source;
                _device.Send(Op.DataDeviceSetSelection, [WlArgument.Object(source), WlArgument.Uint(_seat.LastSerial)]);
            }
        }

        _connection.Flush();
    }

    /// <summary>Offers each type on a source.</summary>
    internal static void OfferTypes(WlObject source, uint opcode, IEnumerable<string> types)
    {
        foreach (string type in types)
        {
            fixed (byte* name = System.Text.Encoding.UTF8.GetBytes(type + "\0"))
            {
                source.Send(opcode, [WlArgument.Ptr((IntPtr)name)]);
            }
        }
    }

    private void OnSourceEvent(WlObject source, Dictionary<string, byte[]> data, uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 1: // send(mime_type, fd)
                Send(data, args[0].String, args[1].I);
                break;
            case 2: // cancelled: another application took the clipboard
                if (_source == source)
                {
                    _source = null;
                    _owned = null;
                }

                source.Destroy(Op.DataSourceDestroy);
                break;
        }
    }

    /// <summary>Writes a type's data to the pipe the compositor gave (in the background), then closes it.</summary>
    internal static void Send(Dictionary<string, byte[]> data, string? type, int fd)
    {
        if (type is null || !data.TryGetValue(type, out byte[]? bytes))
        {
            LibC.close(fd);
            return;
        }

        Task.Run(() => WriteAll(fd, bytes));
    }

    private static void WriteAll(int fd, byte[] bytes)
    {
        try
        {
            // The reader may be slow: block on the pipe (it was given to the compositor non-blocking or not).
            LibC.fcntl(fd, LibC.F_SETFL, LibC.fcntl(fd, LibC.F_GETFL, 0) & ~LibC.O_NONBLOCK);
            fixed (byte* data = bytes)
            {
                int offset = 0;
                while (offset < bytes.Length)
                {
                    nint written = LibC.write(fd, data + offset, (nuint)(bytes.Length - offset));
                    if (written <= 0)
                    {
                        if (written < 0 && System.Runtime.InteropServices.Marshal.GetLastPInvokeError() == LibC.EINTR)
                        {
                            continue;
                        }

                        break;
                    }

                    offset += (int)written;
                }
            }
        }
        finally
        {
            LibC.close(fd);
        }
    }

    /// <summary>
    /// Reads a type of an offer (another application's data): a pipe for the compositor to pass to the owner, read until
    /// the owner closes it (null when it does not answer in time).
    /// </summary>
    internal byte[]? Receive(WlObject? offer, uint receiveOpcode, string type)
    {
        if (offer?.Handle is not { } handle || handle == IntPtr.Zero)
        {
            return null;
        }

        int* fds = stackalloc int[2];
        if (LibC.pipe2(fds, LibC.O_CLOEXEC) != 0)
        {
            return null;
        }

        fixed (byte* name = System.Text.Encoding.UTF8.GetBytes(type + "\0"))
        {
            // libwayland duplicates the descriptor it sends: the write end is closed here at once.
            offer.Send(receiveOpcode, [WlArgument.Ptr((IntPtr)name), WlArgument.Int(fds[1])]);
        }

        LibC.close(fds[1]);
        _connection.Flush();
        return ReadPipe(fds[0]);
    }

    private static byte[]? ReadPipe(int fd)
    {
        try
        {
            var result = new System.IO.MemoryStream();
            byte* buffer = stackalloc byte[65536];
            while (true)
            {
                PollFd poll = new() { Fd = fd, Events = LibC.POLLIN };
                int ready = LibC.poll(&poll, 1, ReadTimeout);
                if (ready <= 0)
                {
                    return null;
                }

                nint read = LibC.read(fd, buffer, 65536);
                if (read == 0)
                {
                    return result.ToArray();
                }

                if (read < 0)
                {
                    if (System.Runtime.InteropServices.Marshal.GetLastPInvokeError() is LibC.EINTR or LibC.EAGAIN)
                    {
                        continue;
                    }

                    return null;
                }

                result.Write(new ReadOnlySpan<byte>(buffer, (int)read));
            }
        }
        finally
        {
            LibC.close(fd);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // wl_data_device
    // ---------------------------------------------------------------------------------------------------------------

    private void OnDeviceEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // data_offer(id): its types follow, then a selection or enter names it
            {
                var offer = new Offer();
                offer.Proxy = WlObject.Wrap(args[0].P, "wl_data_offer", (op, a) => OnOfferEvent(offer, op, a));
                _offers[args[0].P] = offer;
                break;
            }

            case 1: // enter(serial, surface, x, y, offer)
                DragEnter(args[0].U, args[1].P, Wl.FromFixed(args[2].I), Wl.FromFixed(args[3].I), args[4].P);
                break;

            case 2: // leave
                DragLeave();
                break;

            case 3: // motion(time, x, y)
                DragMotion(Wl.FromFixed(args[1].I), Wl.FromFixed(args[2].I));
                break;

            case 4: // drop
                Drop();
                break;

            case 5: // selection(offer)
            {
                Offer? previous = _selection;
                _selection = args[0].P == IntPtr.Zero ? null : _offers.GetValueOrDefault(args[0].P);
                if (previous is not null && previous != _selection && previous != _drag)
                {
                    Forget(previous);
                }

                if (_source is null)
                {
                    _owned = null;
                    _changed?.Invoke();
                }

                break;
            }
        }
    }

    private static void OnOfferEvent(Offer offer, uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // offer(mime_type)
                if (args[0].String is { } type)
                {
                    offer.Types.Add(type);
                }

                break;
            case 1: // source_actions(actions)
                offer.SourceActions = args[0].U;
                break;
        }
    }

    private void Forget(Offer offer)
    {
        if (offer.Proxy?.Handle is { } handle)
        {
            _offers.Remove(handle);
        }

        offer.Proxy?.Destroy(Op.DataOfferDestroy);
        offer.Proxy = null;
    }

    /// <summary>The drag-and-drop effects of Wayland's actions (copy 1, move 2, ask 4; pure logic).</summary>
    internal static PlatformDragEffects EffectsOf(uint actions) =>
        ((actions & 1) != 0 ? PlatformDragEffects.Copy : 0) | ((actions & 2) != 0 ? PlatformDragEffects.Move : 0) | ((actions & 4) != 0 ? PlatformDragEffects.Copy : 0);

    /// <summary>The Wayland action of a drop effect (pure logic): copy 1, move 2, none 0 (a link is a copy).</summary>
    internal static uint ActionOf(PlatformDragEffects effect) =>
        (effect & PlatformDragEffects.Move) != 0 ? 2u : (effect & (PlatformDragEffects.Copy | PlatformDragEffects.Link)) != 0 ? 1u : 0u;

    private void DragEnter(uint serial, IntPtr surface, double x, double y, IntPtr offerProxy)
    {
        DragLeave();
        _drag = offerProxy == IntPtr.Zero ? null : _offers.GetValueOrDefault(offerProxy);
        _dragWindow = _connection.FindWindow(surface);
        _dragSerial = serial;
        if (_drag is null || _dragWindow is null)
        {
            return;
        }

        (_dragX, _dragY) = _dragWindow.ToDevice(surface, x, y);

        // The files and text are read at once (the drop target needs them to decide), the rest at the drop.
        _dragContent = new PlatformClipboardContent();
        var links = new List<string>();
        var files = new List<string>();
        if (_drag.Types.Contains(MimeContent.UriListType) && ReadDrag(_drag, MimeContent.UriListType) is { Length: > 0 } list)
        {
            MimeContent.SplitUris(MimeContent.DecodeText(list), links, files);
        }

        _dragContent.Files = files.Count > 0 ? files : null;
        _dragContent.Uris = links.Count > 0 ? links : null;
        if (files.Count == 0)
        {
            _dragContent.Text = MimeContent.ReadText(_drag.Types, type => ReadDrag(_drag, type));
        }

        DragEvent(FileDropEventKind.Enter);
    }

    // A type of the dragged data: WPF NT's own while it drags out of one of its windows (the compositor would ask this
    // very thread to write it, which waits for it), else read from the drag source.
    private byte[]? ReadDrag(Offer offer, string type) =>
        _outgoing is { } own ? (own.TryGetValue(type, out byte[]? bytes) ? bytes : null) : Receive(offer.Proxy, Op.DataOfferReceive, type);

    /// <summary>
    /// Drags content out of a window (<c>DragDrop.DoDragDrop</c>): a data source with the content's types and the allowed
    /// actions, <c>wl_data_device.start_drag</c> with the serial of the press, then the connection's events until the
    /// drop is finished or cancelled. The compositor runs the drag (the pointer, Escape); the source hears the target's
    /// type and action (<c>GiveFeedback</c>). Returns the action the target performed, None when cancelled, or null when
    /// the compositor did not start a drag.
    /// </summary>
    /// <summary>Gets the size of the icon buffer of the drag that runs or ran last (for tests), or null.</summary>
    internal PixelSize? LastDragIconSize { get; private set; }

    internal PlatformDragEffects? StartDrag(WaylandWindow window, PlatformClipboardContent content, PlatformDragEffects allowed, IPlatformDragSource dragSource)
    {
        if (_device is null || _connection.DataDeviceManager is not { } manager || window.SurfaceObject is not { } origin || _seat.LastPressSerial == 0)
        {
            return null;
        }

        Dictionary<string, byte[]> data = MimeContent.Encode(content);
        WlObject? source = manager.Create(Op.DataDeviceManagerCreateSource, "wl_data_source", [WlArgument.NewId]);
        if (source is null)
        {
            return null;
        }

        bool done = false, dropped = false, accepted = false;
        uint action = 0;
        source.Events = (opcode, args) =>
        {
            switch (opcode)
            {
                case 0: // target(mime_type): the target under the pointer accepts a type, or none
                    accepted = args[0].P != IntPtr.Zero;
                    dragSource.GiveFeedback(accepted ? EffectsOf(action == 0 ? 1u : action) : PlatformDragEffects.None);
                    break;
                case 1: // send(mime_type, fd)
                    Send(data, args[0].String, args[1].I);
                    break;
                case 2: // cancelled
                    done = true;
                    break;
                case 3: // dnd_drop_performed
                    dropped = true;
                    break;
                case 4: // dnd_finished
                    done = true;
                    break;
                case 5: // action(dnd_action)
                    action = args[0].U;
                    dragSource.GiveFeedback(accepted ? EffectsOf(action) : PlatformDragEffects.None);
                    break;
            }
        };
        OfferTypes(source, Op.DataSourceOffer, data.Keys);
        if (source.Version >= 3)
        {
            uint actions = ((allowed & PlatformDragEffects.Copy) != 0 || (allowed & PlatformDragEffects.Link) != 0 ? 1u : 0u) | ((allowed & PlatformDragEffects.Move) != 0 ? 2u : 0u);
            source.Send(Op.DataSourceSetActions, [WlArgument.Uint(actions == 0 ? 1u : actions)]);
        }

        int releases = _seat.ButtonReleases;
        _outgoing = data;
        using WaylandDragIcon? icon = WaylandDragIcon.Create(_connection, content, window.Scale);
        LastDragIconSize = icon?.Buffer is { } iconBuffer ? new PixelSize(iconBuffer.Width, iconBuffer.Height) : null;
        try
        {
            _device.Send(Op.DataDeviceStartDrag, [WlArgument.Object(source), WlArgument.Object(origin), WlArgument.Object(icon?.Surface), WlArgument.Uint(_seat.LastPressSerial)]);
            icon?.Show();
            _connection.Flush();

            // The drag's own loop. A button released over the window means the compositor did not take the pointer:
            // no drag runs.
            while (!done && !_connection.IsFailed)
            {
                _connection.Wait(100);
                _connection.DispatchEvents();
                if (_seat.ButtonReleases != releases && !dropped)
                {
                    break;
                }
            }
        }
        finally
        {
            _outgoing = null;
            source.Destroy(Op.DataSourceDestroy);
            _connection.Flush();
        }

        if (!done)
        {
            return _seat.ButtonReleases != releases ? null : PlatformDragEffects.None;
        }

        return dropped && accepted ? (action == 2 ? PlatformDragEffects.Move : PlatformDragEffects.Copy) : PlatformDragEffects.None;
    }

    private void DragMotion(double x, double y)
    {
        if (_drag is null || _dragWindow is null)
        {
            return;
        }

        (_dragX, _dragY) = _dragWindow.ToDevice(_dragWindow.SurfaceObject?.Handle ?? IntPtr.Zero, x, y);
        DragEvent(FileDropEventKind.Over);
    }

    private void DragEvent(FileDropEventKind kind)
    {
        if (_drag?.Proxy is not { } proxy || _dragWindow is not { IsClosed: false } window || _dragContent is not { } content)
        {
            return;
        }

        PlatformDragEffects allowed = EffectsOf(_drag.SourceActions);
        var e = new FileDropEvent(kind, _dragX, _dragY, content.Files ?? (IReadOnlyList<string>)Array.Empty<string>(), _seat.Modifiers, content.Text, allowed, kind == FileDropEventKind.Drop ? content : null);
        PlatformDragEffects effect = window.Client.OnDragDrop(e);
        if (kind == FileDropEventKind.Leave)
        {
            return;
        }

        uint action = ActionOf(effect);
        string? accepted = action == 0 ? null : _drag.Types.Count > 0 ? _drag.Types[0] : null;
        fixed (byte* type = accepted is null ? null : System.Text.Encoding.UTF8.GetBytes(accepted + "\0"))
        {
            proxy.Send(Op.DataOfferAccept, [WlArgument.Uint(_dragSerial), WlArgument.Ptr((IntPtr)type)]);
        }

        if (proxy.Version >= 3)
        {
            uint actions = _drag.SourceActions == 0 ? 1u | 2u : _drag.SourceActions & 3u;
            proxy.Send(Op.DataOfferSetActions, [WlArgument.Uint(actions == 0 ? 1u : actions), WlArgument.Uint(action == 0 ? (actions & 1u) != 0 ? 1u : 2u : action)]);
        }

        _drag.Accepted = action != 0;
        _connection.Flush();
    }

    private void Drop()
    {
        if (_drag is not { Proxy: { } proxy } offer || _dragWindow is null)
        {
            DragLeave();
            return;
        }

        // Everything the drag holds, read now (HTML, images, named formats), with the files and text read at enter.
        PlatformClipboardContent? whole = MimeContent.Decode(offer.Types, type => ReadDrag(offer, type));
        if (whole is not null)
        {
            whole.Files ??= _dragContent?.Files;
            _dragContent = whole;
        }

        DragEvent(FileDropEventKind.Drop);
        if (offer.Accepted && proxy.Version >= 3)
        {
            proxy.Send(Op.DataOfferFinish);
        }

        _dragWindow = null;
        Forget(offer);
        _drag = null;
        _dragContent = null;
        _connection.Flush();
    }

    private void DragLeave()
    {
        if (_drag is null)
        {
            return;
        }

        if (_dragWindow is not null && _dragContent is not null)
        {
            DragEvent(FileDropEventKind.Leave);
        }

        if (_drag != _selection)
        {
            Forget(_drag);
        }

        _drag = null;
        _dragWindow = null;
        _dragContent = null;
    }

    public void Dispose()
    {
        Primary?.Dispose();
        _source?.Destroy(Op.DataSourceDestroy);
        _source = null;
        foreach (Offer offer in new List<Offer>(_offers.Values))
        {
            Forget(offer);
        }

        if (_device is { Version: >= 2 })
        {
            _device.Destroy(Op.DataDeviceRelease);
        }
        else
        {
            _device?.Destroy(null);
        }

        _device = null;
    }

    /// <summary>An offer of another application's data (a selection or a drag): its types and the source's actions.</summary>
    internal sealed class Offer
    {
        internal WlObject? Proxy { get; set; }

        internal List<string> Types { get; } = new();

        internal uint SourceActions { get; set; }

        internal bool Accepted { get; set; }
    }
}

/// <summary>
/// The primary selection (<c>zwp_primary_selection_device_v1</c>): text selected in a text box, pasted with the middle
/// button, as the X11 PRIMARY selection (and through XWayland, between X11 and Wayland applications).
/// </summary>
internal sealed unsafe class WaylandPrimarySelection : IPlatformPrimarySelection, IDisposable
{
    private readonly WaylandSelections _selections;
    private readonly WaylandConnection _connection;
    private readonly WaylandSeat _seat;
    private readonly WlObject _manager;
    private readonly Dictionary<IntPtr, WaylandSelections.Offer> _offers = new();
    private WlObject? _device;
    private WaylandSelections.Offer? _selection;
    private WlObject? _source;
    private Dictionary<string, byte[]>? _owned;

    internal WaylandPrimarySelection(WaylandSelections selections, WaylandConnection connection, WlObject manager, WaylandSeat seat)
    {
        _selections = selections;
        _connection = connection;
        _seat = seat;
        _manager = manager;
        _device = manager.Create(Op.PrimaryManagerGetDevice, "zwp_primary_selection_device_v1", [WlArgument.NewId, WlArgument.Object(seat.Proxy)], OnDeviceEvent);
    }

    public string? GetText()
    {
        if (_owned is { } owned)
        {
            return MimeContent.ReadText(owned.Keys, type => owned.TryGetValue(type, out byte[]? bytes) ? bytes : null);
        }

        return _selection is { } offer ? MimeContent.ReadText(offer.Types, type => _selections.Receive(offer.Proxy, Op.PrimaryOfferReceive, type)) : null;
    }

    public void SetText(string? text)
    {
        if (_device is null)
        {
            return;
        }

        _source?.Destroy(Op.PrimarySourceDestroy);
        _source = null;
        _owned = string.IsNullOrEmpty(text) ? null : MimeContent.Encode(new PlatformClipboardContent { Text = text });
        if (_owned is not { } data)
        {
            _device.Send(Op.PrimaryDeviceSetSelection, [WlArgument.Ptr(IntPtr.Zero), WlArgument.Uint(_seat.LastSerial)]);
        }
        else
        {
            WlObject? source = _manager.Create(Op.PrimaryManagerCreateSource, "zwp_primary_selection_source_v1", [WlArgument.NewId]);
            if (source is not null)
            {
                source.Events = (opcode, args) =>
                {
                    if (opcode == 0)
                    {
                        WaylandSelections.Send(data, args[0].String, args[1].I);
                    }
                    else if (opcode == 1)
                    {
                        if (_source == source)
                        {
                            _source = null;
                            _owned = null;
                        }

                        source.Destroy(Op.PrimarySourceDestroy);
                    }
                };
                WaylandSelections.OfferTypes(source, Op.PrimarySourceOffer, data.Keys);
                _source = source;
                _device.Send(Op.PrimaryDeviceSetSelection, [WlArgument.Object(source), WlArgument.Uint(_seat.LastSerial)]);
            }
        }

        _connection.Flush();
    }

    private void OnDeviceEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // data_offer(id)
            {
                var offer = new WaylandSelections.Offer();
                offer.Proxy = WlObject.Wrap(args[0].P, "zwp_primary_selection_offer_v1", (op, a) =>
                {
                    if (op == 0 && a[0].String is { } type)
                    {
                        offer.Types.Add(type);
                    }
                });
                _offers[args[0].P] = offer;
                break;
            }

            case 1: // selection(offer)
            {
                WaylandSelections.Offer? previous = _selection;
                _selection = args[0].P == IntPtr.Zero ? null : _offers.GetValueOrDefault(args[0].P);
                if (previous is not null && previous != _selection)
                {
                    if (previous.Proxy?.Handle is { } handle)
                    {
                        _offers.Remove(handle);
                    }

                    previous.Proxy?.Destroy(Op.PrimaryOfferDestroy);
                    previous.Proxy = null;
                }

                if (_source is null)
                {
                    _owned = null;
                }

                break;
            }
        }
    }

    public void Dispose()
    {
        _source?.Destroy(Op.PrimarySourceDestroy);
        _source = null;
        foreach (WaylandSelections.Offer offer in _offers.Values)
        {
            offer.Proxy?.Destroy(Op.PrimaryOfferDestroy);
        }

        _offers.Clear();
        _device?.Destroy(1);
        _device = null;
    }
}
