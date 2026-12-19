// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Text;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>The atoms of a display connection, interned on first use and cached.</summary>
internal sealed unsafe class X11Atoms
{
    private readonly IntPtr _display;
    private readonly ConcurrentDictionary<string, IntPtr> _atoms = new(StringComparer.Ordinal);

    internal X11Atoms(IntPtr display) => _display = display;

    /// <summary>Gets the atom of a name, interning it.</summary>
    internal IntPtr this[string name] => _atoms.GetOrAdd(name, Intern, _display);

    /// <summary>Gets the name of an atom.</summary>
    internal string? Name(IntPtr atom) => Xlib.AtomName(_display, atom);

    private static IntPtr Intern(string name, IntPtr display)
    {
        int length = Encoding.UTF8.GetByteCount(name);
        byte* bytes = stackalloc byte[length + 1];
        Encoding.UTF8.GetBytes(name, new Span<byte>(bytes, length));
        bytes[length] = 0;
        return Xlib.XInternAtom(display, bytes, 0);
    }
}
