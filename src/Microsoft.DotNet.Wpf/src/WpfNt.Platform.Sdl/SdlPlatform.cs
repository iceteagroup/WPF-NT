// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.Sdl.SdlPlatform))]

namespace WpfNt.Platform.Sdl;

/// <summary>
/// The SDL3 platform: windows, input and the UI thread's event loop through SDL3. SDL's video subsystem belongs to
/// the first thread that creates a dispatcher; other dispatcher threads get the managed loop.
/// </summary>
public sealed class SdlPlatform : IPlatform, IWindowingPlatform
{
    /// <summary>Initializes a new instance of the <see cref="SdlPlatform"/> class.</summary>
    /// <exception cref="PlatformNotSupportedException">
    /// The SDL3 library cannot be loaded: WPF NT then selects the next platform, or reports that none can start.
    /// </exception>
    public SdlPlatform()
        : this(checkLibrary: true)
    {
    }

    /// <summary>Tests: the platform's settings and screens without SDL3 itself (<paramref name="checkLibrary"/> false).</summary>
    internal SdlPlatform(bool checkLibrary)
    {
        if (checkLibrary && !Sdl.LibraryLoads())
        {
            throw new PlatformNotSupportedException("WPF NT: the SDL3 library is not installed (libSDL3 next to the application, the system's, or WPFNT_SDL3).");
        }
    }

    private readonly Dictionary<uint, SdlWindow> _windows = new();
    private readonly object _lock = new();
    private Thread? _uiThread;
    private uint _wakeEvent;
    private IScreens? _screens;
    private SdlClipboard? _clipboard;

    /// <inheritdoc/>
    public string Name => "SDL";

    /// <inheritdoc/>
    public ISystemSettings SystemSettings { get; } = new SdlSystemSettings();

    /// <inheritdoc/>
    public IScreens Screens
    {
        get
        {
            if (_screens is null)
            {
                EnsureInitialized();
                _screens = CreateScreens();
            }

            return _screens;
        }
    }

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <summary>
    /// Gets the system clipboard once SDL runs (the UI thread initialized it); before that WPF's clipboard stays in the
    /// process.
    /// </summary>
    public IPlatformClipboard? Clipboard => _initialized ? _clipboard ??= new SdlClipboard() : null;

    /// <summary>The clipboard changed (UI thread): another application placed content (not this one).</summary>
    internal void OnClipboardUpdate(bool owner)
    {
        if (!owner)
        {
            _clipboard?.RaiseChanged();
        }
    }

    internal uint WakeEventType => _wakeEvent;

    internal Thread? UiThread => _uiThread;

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client)
    {
        lock (_lock)
        {
            if (_uiThread is null)
            {
                _uiThread = Thread.CurrentThread;
                EnsureInitialized();
            }
        }

        return Thread.CurrentThread == _uiThread ? new SdlDispatcherLoop(this, client) : new ManagedDispatcherLoop(client);
    }

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        if (Thread.CurrentThread != _uiThread)
        {
            throw new InvalidOperationException("WPF NT (SDL): windows can only be created on the UI thread.");
        }

        // SDL has no accessibility of its own: WPF NT's desktop bridge (AT-SPI2 on Linux, UI Automation on Windows).
        PlatformAccessibility.EnsureDesktopBridge();
        var window = new SdlWindow(this, options, client);
        _windows[window.Id] = window;
        return window;
    }

    internal void Unregister(SdlWindow window) => _windows.Remove(window.Id);

    internal SdlWindow? FindWindow(uint id) => _windows.TryGetValue(id, out SdlWindow? window) ? window : null;

    internal IEnumerable<SdlWindow> Windows => _windows.Values;

    private bool _initialized;

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        Sdl.SetHint("SDL_VIDEO_X11_NET_WM_BYPASS_COMPOSITOR", "0");
        Sdl.SetHint("SDL_MOUSE_FOCUS_CLICKTHROUGH", "1");

        // WPF NT shows input method compositions in the text (SDL_EVENT_TEXT_EDITING); the input method shows its
        // candidate list at the text input area.
        Sdl.SetHint("SDL_IME_IMPLEMENTED_UI", "composition");
        if (!Sdl.Init(Sdl.InitVideo | Sdl.InitEvents))
        {
            throw new InvalidOperationException("WPF NT: SDL_Init failed: " + Sdl.GetError());
        }

        _wakeEvent = Sdl.RegisterEvents(1);
        _initialized = true;
    }

    private static FixedScreens CreateScreens()
    {
        uint display = Sdl.GetPrimaryDisplay();
        if (display != 0 && Sdl.GetDisplayBounds(display, out Sdl.Rect bounds))
        {
            if (!Sdl.GetDisplayUsableBounds(display, out Sdl.Rect usable))
            {
                usable = bounds;
            }

            float scale = Sdl.GetDisplayContentScale(display);
            return new FixedScreens(new Screen(
                new PixelRect(bounds.X, bounds.Y, bounds.W, bounds.H),
                new PixelRect(usable.X, usable.Y, usable.W, usable.H),
                scale > 0 ? scale : 1.0,
                IsPrimary: true));
        }

        return new FixedScreens(new Screen(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1.0, IsPrimary: true));
    }
}

/// <summary>
/// The settings on SDL3: Windows' defaults, and the user's reduced-motion setting read from the operating system
/// (SDL has no API for it: <see cref="Desktop.DesktopMotion"/>).
/// </summary>
internal sealed class SdlSystemSettings : SystemSettings
{
    /// <inheritdoc/>
    public override bool AnimationsEnabled => !Desktop.DesktopMotion.ReduceMotion;
}
