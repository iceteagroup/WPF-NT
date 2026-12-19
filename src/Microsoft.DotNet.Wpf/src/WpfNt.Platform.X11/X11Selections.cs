// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using WpfNt.Platform.Desktop;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>
/// The X selections WPF NT owns and reads: <c>CLIPBOARD</c> (<see cref="IPlatformClipboard"/>), <c>PRIMARY</c>
/// (<see cref="Primary"/>) and <c>XdndSelection</c> (the data of a drag out of a WPF NT window). A thread with its own
/// connection and hidden window serves other applications' requests (<c>TARGETS</c>, <c>TIMESTAMP</c>, the data
/// types, large data with <c>INCR</c>) and reads theirs, so a dispatcher thread waiting for data never blocks the
/// replies it may itself be asked for. Content is offered as UTF-8 text (<c>UTF8_STRING</c>,
/// <c>text/plain;charset=utf-8</c>, <c>text/plain</c>, <c>STRING</c>, <c>TEXT</c>), <c>text/html</c>,
/// <c>text/uri-list</c> and <c>x-special/gnome-copied-files</c> (files and links), <c>image/png</c>, and a private
/// token type that tells whether the clipboard still holds what WPF NT placed.
/// </summary>
internal sealed unsafe class X11Selections : IPlatformClipboard, IDisposable
{
    internal const string TokenType = MimeContent.TokenType;
    internal const string HtmlType = MimeContent.HtmlType;
    internal const string UriListType = MimeContent.UriListType;
    internal const string GnomeFilesType = MimeContent.GnomeFilesType;
    internal const string PngType = MimeContent.PngType;
    internal const string Utf8Type = MimeContent.Utf8Type;

    // The names of the custom formats WPF NT offers (one per line, UTF-8): each is a target of its own.
    internal const string FormatsType = MimeContent.FormatsType;

    private readonly IntPtr _display;
    private readonly IntPtr _window;
    private readonly X11Atoms _atoms;
    private readonly int _wakeFd;
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly Dictionary<IntPtr, Offer> _owned = new();
    private readonly List<IncrementalTransfer> _transfers = new();
    private readonly int _maxChunk;
    private readonly int _fixesEventBase = -1;
    private Action? _changed;
    private volatile bool _disposed;

    private X11Selections(IntPtr display)
    {
        _display = display;
        _atoms = new X11Atoms(display);
        IntPtr root = Xlib.XRootWindow(display, Xlib.XDefaultScreen(display));
        var attributes = new XSetWindowAttributes { EventMask = Xlib.PropertyChangeMask, OverrideRedirect = 1 };
        _window = Xlib.XCreateWindow(display, root, -10, -10, 1, 1, 0, 0, Xlib.InputOnly, IntPtr.Zero, Xlib.CWEventMask | Xlib.CWOverrideRedirect, &attributes);
        _wakeFd = LibC.eventfd(0, LibC.EFD_CLOEXEC | LibC.EFD_NONBLOCK);
        long max = (long)Xlib.XExtendedMaxRequestSize(display);
        if (max == 0)
        {
            max = (long)Xlib.XMaxRequestSize(display);
        }

        // Requests are counted in 4-byte units; data beyond a quarter of the limit goes INCR.
        _maxChunk = (int)Math.Clamp(max, 4096, 1 << 20);
        try
        {
            if (XFixes.XFixesQueryExtension(display, out int eventBase, out _) != 0)
            {
                _fixesEventBase = eventBase;
                XFixes.XFixesSelectSelectionInput(display, _window, _atoms["CLIPBOARD"], XFixes.XFixesSetSelectionOwnerNotifyMask);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            _fixesEventBase = -1;
        }

        Xlib.XFlush(display);
        Primary = new PrimarySelection(this);
        _thread = new Thread(Run) { IsBackground = true, Name = "WPF NT X11 selections" };
        _thread.Start();
    }

    /// <summary>Gets the PRIMARY selection.</summary>
    internal IPlatformPrimarySelection Primary { get; }

    /// <summary>Gets the window that owns WPF NT's selections.</summary>
    internal IntPtr Window => _window;

    /// <summary>Starts the selection thread with its own connection; null when the display cannot be opened.</summary>
    internal static X11Selections? Start()
    {
        IntPtr display = Xlib.XOpenDisplay(null);
        return display == IntPtr.Zero ? null : new X11Selections(display);
    }

    public event Action? Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }

    public string? GetText() => Invoke(() => ReadText(_atoms["CLIPBOARD"]));

    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    public PlatformClipboardContent? GetContent() => Invoke(() => ReadContent(_atoms["CLIPBOARD"], IntPtr.Zero));

    public void SetContent(PlatformClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Dictionary<string, byte[]>? data = content.IsEmpty && content.Token is null ? null : Encode(content);
        Invoke(() =>
        {
            Own(_atoms["CLIPBOARD"], data);
            return true;
        });
    }

    /// <summary>Offers drag data as <c>XdndSelection</c> (or gives it up with null); returns the types offered.</summary>
    internal IReadOnlyList<string> OfferDragData(PlatformClipboardContent? content)
    {
        Dictionary<string, byte[]>? data = content is null ? null : Encode(content);
        Invoke(() =>
        {
            Own(_atoms["XdndSelection"], data);
            return true;
        });
        return data is null ? [] : new List<string>(data.Keys);
    }

    /// <summary>Reads drag data from <c>XdndSelection</c> (the drop target), at the drag's server time.</summary>
    internal PlatformClipboardContent? ReadDragData(IReadOnlyCollection<string> types, IntPtr time) =>
        Invoke(() => ReadContent(_atoms["XdndSelection"], time, types));

    /// <summary>
    /// Encodes content in the offered types (pure logic): text in the UTF-8 types and Latin-1 <c>STRING</c>, HTML,
    /// files and links as a URI list (files also for file managers), PNG and the token.
    /// </summary>
    internal static Dictionary<string, byte[]> Encode(PlatformClipboardContent content) => MimeContent.Encode(content);

    /// <summary>Decodes text from another application: UTF-8, or UTF-16 with a byte order mark (pure logic).</summary>
    internal static string DecodeText(byte[] bytes) => MimeContent.DecodeText(bytes);

    /// <summary>Splits a URI list (or GNOME's copied files) into local files and other links (pure logic).</summary>
    internal static void SplitUris(string list, List<string> links, List<string> files) => MimeContent.SplitUris(list, links, files);

    // Runs a call on the selection thread and waits for it (the thread itself calls directly).
    private T? Invoke<T>(Func<T?> function)
    {
        if (_disposed)
        {
            return default;
        }

        if (Thread.CurrentThread == _thread)
        {
            return function();
        }

        T? result = default;
        Exception? error = null;
        using var done = new ManualResetEventSlim();
        _work.Enqueue(() =>
        {
            try
            {
                result = function();
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                done.Set();
            }
        });
        Wake();
        if (!done.Wait(TimeSpan.FromSeconds(5)))
        {
            return default;
        }

        if (error is not null)
        {
            throw new InvalidOperationException("WPF NT (X11): selection call failed.", error);
        }

        return result;
    }

    private void Wake()
    {
        ulong one = 1;
        LibC.write(_wakeFd, &one, 8);
    }

    private void Run()
    {
        PollFd* fds = stackalloc PollFd[2];
        int fd = Xlib.XConnectionNumber(_display);
        while (!_disposed)
        {
            while (_work.TryDequeue(out Action? action))
            {
                action();
            }

            ProcessEvents(null);
            Xlib.XFlush(_display);
            if (!_work.IsEmpty || Xlib.XEventsQueued(_display, 0) > 0)
            {
                continue;
            }

            fds[0] = new PollFd { Fd = fd, Events = LibC.POLLIN };
            fds[1] = new PollFd { Fd = _wakeFd, Events = LibC.POLLIN };
            LibC.poll(fds, 2, 1000);
            if ((fds[1].Revents & LibC.POLLIN) != 0)
            {
                ulong value;
                LibC.read(_wakeFd, &value, 8);
            }
        }
    }

    // Handles the waiting events; returns the first event matching the filter (not handled), if one is given.
    private bool ProcessEvents(Func<IntPtr, bool>? filter, XEvent* match = null)
    {
        XEvent e;
        while (Xlib.XPending(_display) > 0)
        {
            Xlib.XNextEvent(_display, &e);
            if (filter is not null && match is not null && filter((IntPtr)(&e)))
            {
                *match = e;
                return true;
            }

            Handle(&e);
        }

        return false;
    }

    private void Handle(XEvent* e)
    {
        switch (e->Type)
        {
            case Xlib.SelectionRequest:
                Serve(&e->SelectionRequest);
                break;

            case Xlib.SelectionClear:
                _owned.Remove(e->SelectionClear.Selection);
                break;

            case Xlib.PropertyNotify when e->Property.State == Xlib.PropertyDelete:
                ContinueTransfer(e->Property.Window, e->Property.Atom);
                break;

            default:
                // XFixesSelectionNotify: another application took the clipboard.
                if (_fixesEventBase >= 0 && e->Type == _fixesEventBase)
                {
                    IntPtr owner = *(IntPtr*)((byte*)e + 48);
                    if (owner != _window)
                    {
                        _changed?.Invoke();
                    }
                }

                break;
        }
    }

    private void Own(IntPtr selection, Dictionary<string, byte[]>? data)
    {
        if (data is null)
        {
            if (_owned.Remove(selection))
            {
                Xlib.XSetSelectionOwner(_display, selection, IntPtr.Zero, ServerTime());
            }

            return;
        }

        IntPtr time = ServerTime();
        _owned[selection] = new Offer(data, time);
        Xlib.XSetSelectionOwner(_display, selection, _window, time);
        Xlib.XFlush(_display);
    }

    // A server timestamp: append nothing to a property of the window and read the time of its PropertyNotify.
    private IntPtr ServerTime()
    {
        IntPtr property = _atoms["_WPFNT_TIMESTAMP"];
        byte dummy = 0;
        Xlib.XChangeProperty(_display, _window, property, Xlib.XA_STRING, 8, Xlib.PropModeAppend, &dummy, 0);
        XEvent match;
        if (WaitFor(e => ((XEvent*)e)->Type == Xlib.PropertyNotify && ((XEvent*)e)->Property.Window == _window && ((XEvent*)e)->Property.Atom == property, &match, 1000))
        {
            return match.Property.Time;
        }

        return IntPtr.Zero;
    }

    // Waits for an event matching the filter, handling the others (requests keep being served meanwhile).
    private bool WaitFor(Func<IntPtr, bool> filter, XEvent* match, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        int fd = Xlib.XConnectionNumber(_display);
        while (true)
        {
            Xlib.XFlush(_display);
            if (ProcessEvents(filter, match))
            {
                return true;
            }

            long left = deadline - Environment.TickCount64;
            if (left <= 0)
            {
                return false;
            }

            var pollFd = new PollFd { Fd = fd, Events = LibC.POLLIN };
            LibC.poll(&pollFd, 1, (int)Math.Min(left, 100));
        }
    }

    private void Serve(XSelectionRequestEvent* request)
    {
        IntPtr property = request->Property == IntPtr.Zero ? request->Target : request->Property;
        bool ok = false;
        if (_owned.TryGetValue(request->Selection, out Offer? offer))
        {
            string? target = _atoms.Name(request->Target);
            if (target == "TARGETS")
            {
                var atoms = new List<long> { (long)_atoms["TARGETS"], (long)_atoms["TIMESTAMP"] };
                foreach (string type in offer.Data.Keys)
                {
                    atoms.Add((long)_atoms[type]);
                }

                long[] values = atoms.ToArray();
                fixed (long* data = values)
                {
                    Xlib.XChangeProperty(_display, request->Requestor, property, Xlib.XA_ATOM, 32, Xlib.PropModeReplace, data, values.Length);
                }

                ok = true;
            }
            else if (target == "TIMESTAMP")
            {
                long time = (long)offer.Time;
                Xlib.XChangeProperty(_display, request->Requestor, property, Xlib.XA_CARDINAL, 32, Xlib.PropModeReplace, &time, 1);
                ok = true;
            }
            else if (target is not null && offer.Data.TryGetValue(target, out byte[]? bytes))
            {
                if (bytes.Length > _maxChunk)
                {
                    // INCR: the size first; the data follows in chunks as the requestor deletes the property.
                    Xlib.XSelectInput(_display, request->Requestor, Xlib.PropertyChangeMask);
                    long size = bytes.Length;
                    Xlib.XChangeProperty(_display, request->Requestor, property, _atoms["INCR"], 32, Xlib.PropModeReplace, &size, 1);
                    _transfers.Add(new IncrementalTransfer(request->Requestor, property, request->Target, bytes));
                }
                else
                {
                    fixed (byte* data = bytes)
                    {
                        Xlib.XChangeProperty(_display, request->Requestor, property, request->Target, 8, Xlib.PropModeReplace, data, bytes.Length);
                    }
                }

                ok = true;
            }
        }

        XEvent notify = default;
        notify.Selection.Type = Xlib.SelectionNotify;
        notify.Selection.Requestor = request->Requestor;
        notify.Selection.Selection = request->Selection;
        notify.Selection.Target = request->Target;
        notify.Selection.Property = ok ? property : IntPtr.Zero;
        notify.Selection.Time = request->Time;
        Xlib.XSendEvent(_display, request->Requestor, 0, 0, &notify);
        Xlib.XFlush(_display);
    }

    private void ContinueTransfer(IntPtr requestor, IntPtr property)
    {
        for (int i = 0; i < _transfers.Count; i++)
        {
            IncrementalTransfer transfer = _transfers[i];
            if (transfer.Requestor != requestor || transfer.Property != property)
            {
                continue;
            }

            int length = Math.Min(_maxChunk, transfer.Data.Length - transfer.Offset);
            fixed (byte* data = transfer.Data)
            {
                Xlib.XChangeProperty(_display, requestor, property, transfer.Type, 8, Xlib.PropModeReplace, data + transfer.Offset, length);
            }

            transfer.Offset += length;
            if (length == 0)
            {
                // The empty chunk ends the transfer.
                _transfers.RemoveAt(i);
            }

            Xlib.XFlush(_display);
            return;
        }
    }

    private string? ReadText(IntPtr selection)
    {
        foreach (string target in new[] { "UTF8_STRING", Utf8Type, "text/plain", "STRING" })
        {
            if (Convert(selection, target, IntPtr.Zero) is { } bytes)
            {
                string text = target == "STRING" ? Encoding.Latin1.GetString(bytes) : DecodeText(bytes);
                return text.Length > 0 ? text : null;
            }
        }

        return null;
    }

    private PlatformClipboardContent? ReadContent(IntPtr selection, IntPtr time, IReadOnlyCollection<string>? knownTypes = null)
    {
        var types = new HashSet<string>(StringComparer.Ordinal);
        if (knownTypes is not null)
        {
            types.UnionWith(knownTypes);
        }
        else if (Convert(selection, "TARGETS", time) is { Length: >= 4 } targets)
        {
            for (int i = 0; i + 8 <= targets.Length; i += 8)
            {
                if (_atoms.Name((IntPtr)BitConverter.ToInt64(targets, i)) is { } name)
                {
                    types.Add(name);
                }
            }
        }
        else
        {
            return null;
        }

        return MimeContent.Decode(types, target => Convert(selection, target, time));
    }

    // Converts a selection to a target; null when the owner refuses or does not answer.
    private byte[]? Convert(IntPtr selection, string target, IntPtr time)
    {
        // Another application may have taken the selection while its SelectionClear is still on its way.
        if (_owned.ContainsKey(selection) && Xlib.XGetSelectionOwner(_display, selection) != _window)
        {
            _owned.Remove(selection);
        }

        if (_owned.TryGetValue(selection, out Offer? offer))
        {
            // WPF NT's own selection (another thread of the application asks): no round trip.
            if (target == "TARGETS")
            {
                var bytes = new List<byte>();
                foreach (string offered in offer.Data.Keys)
                {
                    bytes.AddRange(BitConverter.GetBytes((long)_atoms[offered]));
                }

                return bytes.ToArray();
            }

            return offer.Data.TryGetValue(target, out byte[]? data) ? data : null;
        }

        if (Xlib.XGetSelectionOwner(_display, selection) == IntPtr.Zero)
        {
            return null;
        }

        IntPtr property = _atoms["_WPFNT_SELECTION"];
        IntPtr targetAtom = _atoms[target];
        Xlib.XDeleteProperty(_display, _window, property);
        Xlib.XConvertSelection(_display, selection, targetAtom, property, _window, time);
        XEvent notify;
        if (!WaitFor(e => ((XEvent*)e)->Type == Xlib.SelectionNotify && ((XEvent*)e)->Selection.Requestor == _window && ((XEvent*)e)->Selection.Selection == selection, &notify, 2000))
        {
            return null;
        }

        if (notify.Selection.Property == IntPtr.Zero)
        {
            return null;
        }

        byte[]? value = ReadProperty(property, out IntPtr type, out int format);
        if (type == _atoms["INCR"])
        {
            return ReadIncremental(property);
        }

        if (value is null)
        {
            return null;
        }

        // 32-bit items (TARGETS) come as longs: kept as 8 bytes each.
        return format is 8 or 32 ? value : null;
    }

    private byte[]? ReadProperty(IntPtr property, out IntPtr type, out int format)
    {
        type = IntPtr.Zero;
        format = 0;
        if (Xlib.XGetWindowProperty(_display, _window, property, 0, 1 << 28, 1, Xlib.AnyPropertyType, out type, out format, out ulong items, out _, out byte* data) != 0)
        {
            return null;
        }

        try
        {
            if (data == null || type == IntPtr.Zero)
            {
                return null;
            }

            int unit = format switch
            {
                32 => sizeof(long),
                16 => sizeof(short),
                _ => 1,
            };
            return new ReadOnlySpan<byte>(data, (int)items * unit).ToArray();
        }
        finally
        {
            if (data != null)
            {
                Xlib.XFree(data);
            }
        }
    }

    private byte[]? ReadIncremental(IntPtr property)
    {
        var result = new List<byte>();
        while (true)
        {
            XEvent e;
            if (!WaitFor(ev => ((XEvent*)ev)->Type == Xlib.PropertyNotify && ((XEvent*)ev)->Property.Window == _window && ((XEvent*)ev)->Property.Atom == property && ((XEvent*)ev)->Property.State == Xlib.PropertyNewValue, &e, 2000))
            {
                return null;
            }

            byte[]? chunk = ReadProperty(property, out _, out _);
            if (chunk is null || chunk.Length == 0)
            {
                return result.ToArray();
            }

            result.AddRange(chunk);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Wake();
    }

    private sealed class Offer(Dictionary<string, byte[]> data, IntPtr time)
    {
        internal Dictionary<string, byte[]> Data { get; } = data;

        internal IntPtr Time { get; } = time;
    }

    private sealed class IncrementalTransfer(IntPtr requestor, IntPtr property, IntPtr type, byte[] data)
    {
        internal IntPtr Requestor { get; } = requestor;

        internal IntPtr Property { get; } = property;

        internal IntPtr Type { get; } = type;

        internal byte[] Data { get; } = data;

        internal int Offset { get; set; }
    }

    private sealed class PrimarySelection(X11Selections owner) : IPlatformPrimarySelection
    {
        public string? GetText() => owner.Invoke(() => owner.ReadText(owner._atoms["PRIMARY"]));

        public void SetText(string? text)
        {
            Dictionary<string, byte[]>? data = string.IsNullOrEmpty(text) ? null : Encode(new PlatformClipboardContent { Text = text });
            owner.Invoke(() =>
            {
                owner.Own(owner._atoms["PRIMARY"], data);
                return true;
            });
        }
    }
}
