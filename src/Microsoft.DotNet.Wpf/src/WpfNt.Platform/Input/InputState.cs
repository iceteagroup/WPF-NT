// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Threading;

namespace WpfNt.Platform.Input;

/// <summary>
/// The process-wide keyboard and pointer state outside Win32 (what <c>GetKeyState</c>, <c>GetAsyncKeyState</c> and
/// <c>GetCursorPos</c> report on Windows). Platform backends and WPF NT's input providers update it as input arrives.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class InputState
{
    private static readonly int[] s_keys = new int[256];
    private static long s_cursor;

    /// <summary>Records a key (or mouse button, as a Win32 virtual-key code) going down or up.</summary>
    public static void SetKey(int virtualKey, bool down)
    {
        if ((uint)virtualKey >= 256)
        {
            return;
        }

        int state = Volatile.Read(ref s_keys[virtualKey]);
        bool wasDown = (state & 1) != 0;
        int toggled = state & 2;
        if (down && !wasDown)
        {
            toggled ^= 2;
        }

        Volatile.Write(ref s_keys[virtualKey], (down ? 1 : 0) | toggled);

        // Left/right modifier keys also update the generic ones (VK_SHIFT, VK_CONTROL, VK_MENU).
        int generic = virtualKey switch
        {
            0xA0 or 0xA1 => 0x10,
            0xA2 or 0xA3 => 0x11,
            0xA4 or 0xA5 => 0x12,
            _ => 0,
        };
        if (generic != 0)
        {
            bool anyDown = IsDown(generic == 0x10 ? 0xA0 : generic == 0x11 ? 0xA2 : 0xA4) || IsDown(generic == 0x10 ? 0xA1 : generic == 0x11 ? 0xA3 : 0xA5);
            Volatile.Write(ref s_keys[generic], (anyDown ? 1 : 0) | (Volatile.Read(ref s_keys[generic]) & 2));
        }
    }

    /// <summary>Gets whether a key is down (or held by simulated input, <see cref="SetSimulatedKey"/>).</summary>
    public static bool IsDown(int virtualKey) => (uint)virtualKey < 256 && ((Volatile.Read(ref s_keys[virtualKey]) & 1) != 0 || Volatile.Read(ref s_simulated[virtualKey]));

    /// <summary>Returns the key state in <c>GetKeyState</c>'s form: high bit down, low bit toggled.</summary>
    public static short GetKeyState(int virtualKey)
    {
        if ((uint)virtualKey >= 256)
        {
            return 0;
        }

        int state = Volatile.Read(ref s_keys[virtualKey]);
        bool down = (state & 1) != 0 || Volatile.Read(ref s_simulated[virtualKey]);
        return (short)((down ? unchecked((short)0x8000) : 0) | ((state & 2) != 0 ? 1 : 0));
    }

    // Simulated input (the MCP agent, docs/MCP.md): input delivered through IPlatformWindowClient instead of by the
    // operating system. Native backends may report the system's state meanwhile; what simulated input holds wins.
    private static readonly bool[] s_simulated = new bool[256];
    private static long s_simulatedCursor;
    private static long s_simulatedCursorUntil;

    // How long a simulated pointer position wins over the platform's after the last simulated pointer event.
    private const long SimulatedCursorHoldMilliseconds = 2000;

    /// <summary>Holds (or releases) a key or mouse button for simulated input: <see cref="IsDown"/> and <see cref="GetKeyState"/> report it down.</summary>
    public static void SetSimulatedKey(int virtualKey, bool down)
    {
        if ((uint)virtualKey >= 256)
        {
            return;
        }

        Volatile.Write(ref s_simulated[virtualKey], down);
        int generic = virtualKey switch
        {
            0xA0 or 0xA1 => 0x10,
            0xA2 or 0xA3 => 0x11,
            0xA4 or 0xA5 => 0x12,
            _ => 0,
        };
        if (generic != 0)
        {
            int left = generic == 0x10 ? 0xA0 : generic == 0x11 ? 0xA2 : 0xA4;
            Volatile.Write(ref s_simulated[generic], Volatile.Read(ref s_simulated[left]) || Volatile.Read(ref s_simulated[left + 1]));
        }
    }

    /// <summary>Records the simulated pointer position (screen pixels): <see cref="CursorPosition"/> reports it for a while.</summary>
    public static void SetSimulatedCursor(int x, int y)
    {
        Interlocked.Exchange(ref s_simulatedCursor, ((long)y << 32) | (uint)x);
        Interlocked.Exchange(ref s_simulatedCursorUntil, System.Environment.TickCount64 + SimulatedCursorHoldMilliseconds);
        SetCursorPosition(x, y);
    }

    /// <summary>Gets whether simulated input holds a key, a button or the pointer position now.</summary>
    public static bool HasSimulatedInput
    {
        get
        {
            if (System.Environment.TickCount64 < Interlocked.Read(ref s_simulatedCursorUntil))
            {
                return true;
            }

            for (int i = 0; i < s_simulated.Length; i++)
            {
                if (Volatile.Read(ref s_simulated[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Forgets what simulated input holds (its client went away, tests).</summary>
    public static void ResetSimulated()
    {
        for (int i = 0; i < s_simulated.Length; i++)
        {
            Volatile.Write(ref s_simulated[i], false);
        }

        Interlocked.Exchange(ref s_simulatedCursorUntil, 0);
    }

    /// <summary>Gets or sets the window with pointer capture (a platform window handle), or zero.</summary>
    public static System.IntPtr CaptureWindow { get; set; }

    /// <summary>Gets or sets the window with keyboard focus (a platform window handle), or zero.</summary>
    public static System.IntPtr FocusWindow { get; set; }

    /// <summary>Gets or sets the window under the pointer (a platform window handle), or zero.</summary>
    public static System.IntPtr WindowUnderPointer { get; set; }

    /// <summary>Records the pointer position in screen pixels.</summary>
    public static void SetCursorPosition(int x, int y) => Interlocked.Exchange(ref s_cursor, ((long)y << 32) | (uint)x);

    /// <summary>Gets the pointer position in screen pixels (the simulated one while it holds, <see cref="SetSimulatedCursor"/>).</summary>
    public static (int X, int Y) CursorPosition
    {
        get
        {
            long value = System.Environment.TickCount64 < Interlocked.Read(ref s_simulatedCursorUntil) ? Interlocked.Read(ref s_simulatedCursor) : Interlocked.Read(ref s_cursor);
            return ((int)(value & 0xFFFFFFFF), (int)(value >> 32));
        }
    }
}
