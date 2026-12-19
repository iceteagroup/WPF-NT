// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform;

/// <summary>
/// The system sounds (Win32's <c>MessageBeep</c> types, <c>System.Media.SystemSounds</c>): each value is the
/// <c>MB_*</c> type that plays it on Windows.
/// </summary>
public enum PlatformSystemSound
{
    /// <summary>The default sound (<c>MB_OK</c>, 0; also the simple beep, <c>0xFFFFFFFF</c>): <c>SystemSounds.Beep</c>.</summary>
    Beep = 0,

    /// <summary>The error sound (<c>MB_ICONHAND</c>, <c>MB_ICONERROR</c>, <c>MB_ICONSTOP</c>, 0x10): <c>SystemSounds.Hand</c>.</summary>
    Hand = 0x10,

    /// <summary>The question sound (<c>MB_ICONQUESTION</c>, 0x20): <c>SystemSounds.Question</c>.</summary>
    Question = 0x20,

    /// <summary>The warning sound (<c>MB_ICONEXCLAMATION</c>, <c>MB_ICONWARNING</c>, 0x30): <c>SystemSounds.Exclamation</c>.</summary>
    Exclamation = 0x30,

    /// <summary>The information sound (<c>MB_ICONASTERISK</c>, <c>MB_ICONINFORMATION</c>, 0x40): <c>SystemSounds.Asterisk</c>.</summary>
    Asterisk = 0x40,
}

/// <summary>
/// Plays the system sounds (docs/FEATURES.md, "System sounds"): what WPF's beeps (an unhandled key in menu mode, a
/// Ribbon key tip without a match), Windows Forms in WPF and the Win32 compatibility layer's <c>MessageBeep</c>
/// (<c>System.Media.SystemSounds</c> in applications built for Windows) call.
/// </summary>
/// <remarks>
/// The platform plays it (<see cref="IPlatform.PlaySystemSound"/>); when it has no sounds, user32's <c>MessageBeep</c>
/// on Windows (a backend on Windows that does not play them itself), silence elsewhere.
/// </remarks>
public static partial class PlatformSounds
{
    /// <summary>
    /// Plays a system sound; any thread. Returns whether a sound was played (false: the platform has none, or it
    /// failed). A failing platform never throws here: a beep is of very low importance.
    /// </summary>
    public static bool Play(PlatformSystemSound sound)
    {
        try
        {
            if (PlatformServices.Current.PlaySystemSound(sound))
            {
                return true;
            }

            return OperatingSystem.IsWindows() && Win32MessageBeep((uint)sound);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// Plays the sound of a Win32 <c>MessageBeep</c> type (<see cref="FromMessageBeepType"/>); any thread. Returns
    /// whether a sound was played.
    /// </summary>
    public static bool MessageBeep(uint type) => Play(FromMessageBeepType(type));

    /// <summary>
    /// The system sound of a Win32 <c>MessageBeep</c> type: its icon bits (<c>MB_ICONMASK</c>, 0xF0) name
    /// <see cref="PlatformSystemSound.Hand"/>, <see cref="PlatformSystemSound.Question"/>,
    /// <see cref="PlatformSystemSound.Exclamation"/> or <see cref="PlatformSystemSound.Asterisk"/>; anything else
    /// (<c>MB_OK</c>, the simple beep <c>0xFFFFFFFF</c>, unknown values) is <see cref="PlatformSystemSound.Beep"/>, as
    /// Windows plays the default sound for them.
    /// </summary>
    public static PlatformSystemSound FromMessageBeepType(uint type) => type == uint.MaxValue ? PlatformSystemSound.Beep : (type & 0xF0) switch
    {
        0x10 => PlatformSystemSound.Hand,
        0x20 => PlatformSystemSound.Question,
        0x30 => PlatformSystemSound.Exclamation,
        0x40 => PlatformSystemSound.Asterisk,
        _ => PlatformSystemSound.Beep,
    };

    private static bool Win32MessageBeep(uint type) => OperatingSystem.IsWindows() && NativeMessageBeep(type) != 0;

    [LibraryImport("user32.dll", EntryPoint = "MessageBeep")]
    private static partial int NativeMessageBeep(uint type);
}
