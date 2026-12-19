// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The system sounds (docs/FEATURES.md, "System sounds"): <see cref="PlatformSounds"/> maps Win32's MessageBeep types and
/// asks the platform (<see cref="IPlatform.PlaySystemSound"/>), which the headless platform records.
/// </summary>
public sealed class SystemSoundsTests : ModernTest
{
    [Test]
    public void MessageBeepTypes_MapToSounds()
    {
        Equal(PlatformSystemSound.Beep, PlatformSounds.FromMessageBeepType(0));
        Equal(PlatformSystemSound.Beep, PlatformSounds.FromMessageBeepType(0xFFFFFFFF)); // the simple beep
        Equal(PlatformSystemSound.Hand, PlatformSounds.FromMessageBeepType(0x10));
        Equal(PlatformSystemSound.Question, PlatformSounds.FromMessageBeepType(0x20));
        Equal(PlatformSystemSound.Exclamation, PlatformSounds.FromMessageBeepType(0x30));
        Equal(PlatformSystemSound.Asterisk, PlatformSounds.FromMessageBeepType(0x40));
        // Only the icon bits count (MB_ICONMASK): a message box type with buttons plays its icon's sound.
        Equal(PlatformSystemSound.Exclamation, PlatformSounds.FromMessageBeepType(0x30 | 0x4)); // MB_YESNO | MB_ICONWARNING
        Equal(PlatformSystemSound.Beep, PlatformSounds.FromMessageBeepType(0x1)); // MB_OKCANCEL
        Equal(PlatformSystemSound.Beep, PlatformSounds.FromMessageBeepType(0x50)); // no such icon: the default sound

        // Each sound is the MB_ type that plays it on Windows.
        foreach (PlatformSystemSound sound in Enum.GetValues<PlatformSystemSound>())
        {
            Equal(sound, PlatformSounds.FromMessageBeepType((uint)sound));
        }
    }

    [Test]
    public void Play_ReachesThePlatform()
    {
        Platform.ClearSounds();
        var raised = new List<PlatformSystemSound>();
        void OnPlayed(PlatformSystemSound sound) => raised.Add(sound);
        Platform.SoundPlayed += OnPlayed;
        try
        {
            True(PlatformSounds.Play(PlatformSystemSound.Hand));
            True(PlatformSounds.MessageBeep(0x40));
            True(PlatformSounds.MessageBeep(0));
            True(PlatformSounds.MessageBeep(0xFFFFFFFF));
            PlatformSystemSound[] expected = [PlatformSystemSound.Hand, PlatformSystemSound.Asterisk, PlatformSystemSound.Beep, PlatformSystemSound.Beep];
            True(expected.SequenceEqual(Platform.SoundsPlayed), string.Join(", ", Platform.SoundsPlayed));
            True(expected.SequenceEqual(raised), string.Join(", ", raised));
        }
        finally
        {
            Platform.SoundPlayed -= OnPlayed;
            Platform.ClearSounds();
        }

        Equal(0, Platform.SoundsPlayed.Count);
    }

    [Test]
    public void Play_AnyThread()
    {
        if (OperatingSystem.IsBrowser())
        {
            return; // a web page has one thread
        }

        Platform.ClearSounds();
        Task.Run(() => PlatformSounds.Play(PlatformSystemSound.Question)).Wait();
        True(Platform.SoundsPlayed.SequenceEqual([PlatformSystemSound.Question]), string.Join(", ", Platform.SoundsPlayed));
        Platform.ClearSounds();
    }
}
