// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Threading;

namespace WpfNt.Platform.Headless;

/// <summary>
/// The platform without a display: used by tests, CI and server-side rendering, and as the fallback when no other
/// platform is available.
/// </summary>
public sealed class HeadlessPlatform : IPlatform, IPlatformScreenCoordinates
{
    /// <inheritdoc/>
    public string Name => "Headless";

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client) => DispatcherLoopFactory?.Invoke(client) ?? new ManagedDispatcherLoop(client);

    /// <summary>
    /// Gets or sets what creates the dispatcher loops, or null for <see cref="ManagedDispatcherLoop"/> (which waits on
    /// a monitor): a host whose threads cannot wait that way gives its own, such as a web page, where the headless
    /// tests run on a loop that suspends through JavaScript Promise Integration (docs/WASM.md).
    /// </summary>
    public System.Func<IDispatcherLoopClient, IDispatcherLoop>? DispatcherLoopFactory { get; set; }

    /// <summary>
    /// Gets or sets the "no nested loops" mode (false by default): blocking calls are refused as in a web page whose
    /// browser has no JavaScript Promise Integration (docs/WASM.md). <c>Dispatcher.PushFrame</c> inside a running frame,
    /// <c>Window.ShowDialog</c>, <c>MessageBox.Show</c>, <c>DragDrop.DoDragDrop</c> and the common dialogs'
    /// <c>ShowDialog</c> throw <see cref="System.PlatformNotSupportedException"/>; the outermost frame still runs, so a
    /// test pumps the dispatcher itself. Proves on any machine that code runs without nested message loops.
    /// </summary>
    public bool NoNestedLoops { get; set; }

    /// <inheritdoc/>
    public bool BlockingCallsSupported => !NoNestedLoops;

    /// <inheritdoc/>
    public bool OutermostFrameSupported => true;

    /// <summary>
    /// Gets or sets the device features (null by default, as on a desktop): tests set a <see cref="HeadlessDevice"/> or
    /// their own <see cref="IPlatformDevice"/> to drive <c>WpfNt.Devices.Device</c>.
    /// </summary>
    public IPlatformDevice? Device { get; set; }

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => HeadlessSettings;

    /// <summary>Gets the settings, Windows' defaults; tests change the ones they test (reduced motion).</summary>
    public HeadlessSystemSettings HeadlessSettings { get; } = new();

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <summary>
    /// Gets or sets the monitors that map WPF NT's screen coordinates to System.Drawing's (tests of
    /// <see cref="PlatformScreenCoordinates"/>); null (the default): they are the same.
    /// </summary>
    internal System.Collections.Generic.IReadOnlyList<Screen>? ScreenCoordinates { get; set; }

    System.Collections.Generic.IReadOnlyList<Screen>? IPlatformScreenCoordinates.ScreenCoordinates => ScreenCoordinates;

    private readonly HeadlessScreens _screens = new(CreateScreen(HeadlessWindowing.DefaultScale()));

    /// <summary>
    /// Replaces the screens at run time (virtual displays: the MCP agent's <c>display</c> tool, docs/MCP.md), the primary
    /// first; <see cref="IScreens.Changed"/> is raised.
    /// </summary>
    public void SetScreens(params Screen[] screens) => _screens.Set(screens);

    /// <summary>
    /// The size of the virtual screen in logical units: 1920x1080 unless the <c>WPFNT_HEADLESS_SCREEN</c> environment
    /// variable says another, <c>WIDTHxHEIGHT</c> (<c>1280x800</c>).
    /// </summary>
    internal static (int Width, int Height) DefaultScreenSize()
    {
        string? text = System.Environment.GetEnvironmentVariable("WPFNT_HEADLESS_SCREEN");
        if (text is not null)
        {
            string[] parts = text.ToLowerInvariant().Split('x');
            if (parts.Length == 2
                && int.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int width)
                && int.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int height)
                && width is >= 100 and <= 16384 && height is >= 100 and <= 16384)
            {
                return (width, height);
            }
        }

        return (1920, 1080);
    }

    // The screen (logical units, WPFNT_HEADLESS_SCREEN) at the windows' scale; the work area leaves 40 units for a task bar.
    private static Screen CreateScreen(double scale)
    {
        (int width, int height) = DefaultScreenSize();
        int Px(double v) => (int)System.Math.Round(v * scale);
        return new Screen(new PixelRect(0, 0, Px(width), Px(height)), new PixelRect(0, 0, Px(width), Px(height - 40)), scale, IsPrimary: true);
    }

    /// <summary>Gets the headless windows (tests inject input into them and read their frames).</summary>
    public HeadlessWindowing HeadlessWindows { get; } = new();

    /// <inheritdoc/>
    public Windowing.IWindowingPlatform Windowing => HeadlessWindows;

    /// <summary>Gets or sets the system clipboard tests provide (null: WPF NT keeps the clipboard in the process).</summary>
    public IPlatformClipboard? Clipboard { get; set; }

    /// <summary>
    /// Gets or sets the media backend: by default a deterministic fake player with synthetic frames and timeline
    /// (<see cref="Media.HeadlessMedia"/>); null uses the operating system's (<see cref="Media.PlatformMedia.SystemDefault"/>).
    /// </summary>
    public global::WpfNt.Platform.Media.IPlatformMedia? Media { get; set; } = new global::WpfNt.Platform.Media.HeadlessMedia();

    /// <summary>
    /// Gets or sets the web engine of WebView2: by default a deterministic fake without scripts or network
    /// (<see cref="Web.HeadlessWebEngine"/>); null uses the operating system's (<see cref="Web.PlatformWeb.SystemDefault"/>).
    /// </summary>
    public global::WpfNt.Platform.Web.IPlatformWebEngine? Web { get; set; } = new global::WpfNt.Platform.Web.HeadlessWebEngine();

    /// <summary>Gets the dialogs: answers scripted by tests (<see cref="global::WpfNt.Platform.Dialogs.HeadlessDialogs"/>).</summary>
    public global::WpfNt.Platform.Dialogs.HeadlessDialogs HeadlessDialogs { get; } = new();

    /// <inheritdoc/>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs Dialogs => HeadlessDialogs;

    private readonly System.Collections.Generic.List<PlatformSystemSound> _sounds = new();

    /// <summary>Records the sound (<see cref="SoundsPlayed"/>) and returns true: tests see what would have been heard.</summary>
    public bool PlaySystemSound(PlatformSystemSound sound)
    {
        lock (_sounds)
        {
            _sounds.Add(sound);
        }

        SoundPlayed?.Invoke(sound);
        return true;
    }

    /// <summary>Gets the system sounds played so far (<see cref="PlaySystemSound"/>), oldest first: a copy.</summary>
    public System.Collections.Generic.IReadOnlyList<PlatformSystemSound> SoundsPlayed
    {
        get
        {
            lock (_sounds)
            {
                return _sounds.ToArray();
            }
        }
    }

    /// <summary>Forgets the sounds played so far.</summary>
    public void ClearSounds()
    {
        lock (_sounds)
        {
            _sounds.Clear();
        }
    }

    /// <summary>Raised when a system sound is played, on the thread that played it.</summary>
    public event System.Action<PlatformSystemSound>? SoundPlayed;
}

/// <summary>Windows' default settings, with the ones tests change.</summary>
public sealed class HeadlessSystemSettings : SystemSettings
{
    private bool _reduceMotion;

    /// <summary>Gets or sets whether the user asked for reduced motion (false); setting it raises <see cref="ISystemSettings.Changed"/>.</summary>
    public override bool ReduceMotion => _reduceMotion;

    /// <inheritdoc/>
    public override bool AnimationsEnabled => !_reduceMotion;

    private bool _reduceTransparency;

    /// <summary>Gets whether the user asked for solid surfaces (false).</summary>
    public override bool ReduceTransparency => _reduceTransparency;

    /// <summary>Sets <see cref="ReduceTransparency"/>.</summary>
    public void SetReduceTransparency(bool value)
    {
        if (_reduceTransparency != value)
        {
            _reduceTransparency = value;
            OnChanged();
        }
    }

    /// <summary>Sets <see cref="ReduceMotion"/>.</summary>
    public void SetReduceMotion(bool value)
    {
        if (_reduceMotion != value)
        {
            _reduceMotion = value;
            OnChanged();
        }
    }

    private bool? _externalPower = true;
    private Rgb? _accentColor;
    private TouchScrollChainingPolicy _touchScrollChaining = TouchScrollChainingPolicy.Latch;

    /// <summary>Gets how a touch pan chains: latched (as the browsers) unless a test sets another policy.</summary>
    public override TouchScrollChainingPolicy TouchScrollChaining => _touchScrollChaining;

    /// <summary>Sets <see cref="TouchScrollChaining"/>.</summary>
    public void SetTouchScrollChaining(TouchScrollChainingPolicy value)
    {
        if (_touchScrollChaining != value)
        {
            _touchScrollChaining = value;
            OnChanged();
        }
    }

    /// <summary>Gets whether the computer runs on external power: true (as a desktop) unless a test sets it.</summary>
    public override bool? IsOnExternalPower => _externalPower;

    /// <summary>Gets the accent color: none (WPF's default palette) unless a test sets one.</summary>
    public override Rgb? AccentColor => _accentColor;

    /// <summary>Sets <see cref="IsOnExternalPower"/>.</summary>
    public void SetExternalPower(bool? value)
    {
        if (_externalPower != value)
        {
            _externalPower = value;
            OnChanged();
        }
    }

    /// <summary>Sets <see cref="AccentColor"/>.</summary>
    public void SetAccentColor(Rgb? value)
    {
        if (_accentColor != value)
        {
            _accentColor = value;
            OnChanged();
        }
    }
}
