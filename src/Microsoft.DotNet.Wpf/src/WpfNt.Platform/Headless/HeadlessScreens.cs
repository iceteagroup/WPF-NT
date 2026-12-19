// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfNt.Platform.Headless;

/// <summary>The headless platform's screens: fixed unless changed at run time (<see cref="HeadlessPlatform.SetScreens"/>).</summary>
internal sealed class HeadlessScreens : IScreens
{
    private Screen[] _screens;

    internal HeadlessScreens(Screen screen) => _screens = [screen];

    /// <inheritdoc/>
    public IReadOnlyList<Screen> All => System.Threading.Volatile.Read(ref _screens);

    /// <inheritdoc/>
    public event EventHandler? Changed;

    internal void Set(Screen[] screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (screens.Length == 0)
        {
            throw new ArgumentException("At least one screen is required.", nameof(screens));
        }

        // The primary first, as platforms report them; exactly one is primary.
        Screen[] ordered = [.. screens.OrderByDescending(s => s.IsPrimary)];
        if (!ordered[0].IsPrimary)
        {
            ordered[0] = ordered[0] with { IsPrimary = true };
        }

        System.Threading.Volatile.Write(ref _screens, ordered);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
