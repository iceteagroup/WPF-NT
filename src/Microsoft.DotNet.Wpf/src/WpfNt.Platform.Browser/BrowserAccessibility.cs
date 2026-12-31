// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Threading;
using WpfNt.Accessibility;

namespace WpfNt.Platform.Browser;

/// <summary>When assistive technologies (screen readers) are served in the page (<see cref="BrowserApplication.Accessibility"/>).</summary>
public enum BrowserAccessibilityMode
{
    /// <summary>
    /// When the user asks for it: a page cannot know whether a screen reader runs, so the first element of the page is a
    /// button, "Turn on accessibility", that only assistive technologies find. The browser remembers the choice.
    /// </summary>
    OnRequest,

    /// <summary>From the start.</summary>
    Always,

    /// <summary>Never: assistive technologies find nothing in the page.</summary>
    Never,
}

/// <summary>
/// The accessibility bridge of the page (docs/ACCESSIBILITY.md, "Browser"): WPF's automation peers as ARIA elements over
/// the canvas of each window (wpf-nt.js, "Accessibility"). The model is the other bridges' snapshot: when WPF changed, the
/// UI thread takes an <see cref="AccessibilitySnapshot"/> (at most every 100 ms) and sends the elements that changed
/// (<see cref="AriaDocument"/>), then the focus; what an assistive technology does with an element comes back as an event
/// of the page (<see cref="OnEvent"/>). Nothing runs until accessibility is turned on.
/// </summary>
internal sealed class BrowserAccessibility : IPlatformAutomationEvents
{
    private static BrowserAccessibility? s_instance;

    private readonly BrowserPlatform _platform;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly SnapshotBuilder _builder = new() { Hyperlinks = true };
    private readonly UIElement _layoutProbe = new();
    private readonly IPlatformAutomationEvents? _previousEvents = PlatformServices.AutomationEvents;
    private readonly Dictionary<int, Window> _windows = new();
    private readonly DispatcherTimer _timer;
    private AccessibilitySnapshot? _snapshot;
    private (int Window, int Node) _focus;
    private bool _dirty;

    private sealed class Window
    {
        public AriaDocument Document { get; } = new();

        public Dictionary<int, int> Elements { get; set; } = new();

        public bool Blocked { get; set; }
    }

    private BrowserAccessibility(BrowserPlatform platform)
    {
        _platform = platform;
        _layoutProbe.LayoutUpdated += (_, _) => OnChanged();
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => OnChanged()), true);
        PlatformServices.AutomationEvents = this;
        _timer = new DispatcherTimer(DispatcherPriority.Loaded, _dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            if (_dirty)
            {
                Rebuild();
            }
        };
    }

    /// <summary>Gets whether the page has the elements: the user, or the application, turned accessibility on.</summary>
    internal static bool Enabled { get; private set; }

    private static bool Allowed => Environment.GetEnvironmentVariable("WPFNT_ACCESSIBILITY") != "0"
        && !(AppContext.TryGetSwitch("WpfNt.Accessibility", out bool on) && !on);

    /// <summary>Tells the page when to serve assistive technologies (it answers with an event when it does).</summary>
    internal static void Start(BrowserAccessibilityMode mode) => BrowserInterop.AccessibilityStart((int)(Allowed ? mode : BrowserAccessibilityMode.Never));

    /// <summary>An A11Y event of the page: kind (0 turned on or off, 1 activate, 2 focus), then on or the window, the node.</summary>
    internal static void OnEvent(BrowserPlatform platform, int kind, int target, int node)
    {
        if (kind == 0)
        {
            Enabled = target != 0;
            global::WpfNt.Platform.Mobile.TextMirror.Always = Enabled;
            if (Enabled)
            {
                s_instance ??= new BrowserAccessibility(platform);
                s_instance._windows.Clear();
                s_instance._focus = default;
                s_instance.OnChanged();
            }
        }
        else if (Enabled)
        {
            s_instance?.Perform(kind, node);
        }
    }

    private void Perform(int kind, int id)
    {
        if (_snapshot?.Get(id) is not { Enabled: true } node)
        {
            return;
        }

        // The page has moved its focus already: it is told where the focus is whatever the action does.
        _focus = default;
        if (node.Focusable)
        {
            // As a press of the mouse does, and at once: the keys that follow are for this element.
            Guarded(node.Peer.SetFocus);
        }

        if (kind == 1)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                Guarded(() => Press(node.Peer));
                OnChanged();
            }));
        }

        OnChanged();
    }

    private static void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is ElementNotEnabledException or ElementNotAvailableException or InvalidOperationException)
        {
            // The element changed since the snapshot.
            SnapshotBuilder.Trace(e);
        }
    }

    /// <summary>What a click does: the first pattern the node has (as the other bridges).</summary>
    private static void Press(AutomationPeer peer)
    {
        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
        {
            invoke.Invoke();
        }
        else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
        {
            toggle.Toggle();
        }
        else if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider item)
        {
            item.Select();
        }
        else if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expand)
        {
            if (expand.ExpandCollapseState == ExpandCollapseState.Collapsed)
            {
                expand.Expand();
            }
            else
            {
                expand.Collapse();
            }
        }
    }

    /// <summary>WPF changed: a new snapshot is taken soon.</summary>
    private void OnChanged()
    {
        if (!Enabled || !_dispatcher.CheckAccess())
        {
            return;
        }

        _dirty = true;
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private void Rebuild()
    {
        _dirty = false;
        if (!Enabled)
        {
            return;
        }

        AccessibilitySnapshot snapshot = _builder.Build();
        _snapshot = snapshot;
        (int Window, int Node) focus = default;
        var seen = new HashSet<int>();
        foreach (int id in snapshot.Windows)
        {
            if (snapshot.Get(id) is not { } node || PresentationSource.FromVisual(node.Element) is not { } source
                || _platform.FindWindow(source) is not { } browser)
            {
                continue;
            }

            seen.Add(browser.Id);
            if (!_windows.TryGetValue(browser.Id, out Window? window))
            {
                _windows[browser.Id] = window = new Window();
            }

            AriaMapping mapping = AriaMapping.Build(snapshot, node, _platform.Scale);
            window.Elements = mapping.Elements;
            if (window.Document.Update(mapping.Root) is { } changes)
            {
                BrowserInterop.AccessibilityUpdate(browser.Id, changes);
            }

            if (window.Blocked == browser.IsEnabled)
            {
                window.Blocked = !browser.IsEnabled;
                BrowserInterop.AccessibilityBlocked(browser.Id, window.Blocked);
            }

            if (snapshot.Focused != 0 && mapping.Elements.TryGetValue(snapshot.Focused, out int element))
            {
                focus = (browser.Id, element);
            }
            else if (focus.Window == 0 && _platform.ActiveWindow == browser)
            {
                focus = (browser.Id, 0);
            }
        }

        foreach (int id in new List<int>(_windows.Keys))
        {
            if (!seen.Contains(id))
            {
                _windows.Remove(id);
                BrowserInterop.AccessibilityRemove(id);
            }
        }

        if (focus.Window != 0 && focus != _focus)
        {
            _focus = focus;
            BrowserInterop.AccessibilityFocus(focus.Window, focus.Node);
        }
    }

    // --- Automation events: announcements, and changes that move nothing on the screen ------------------------------

    bool IPlatformAutomationEvents.IsListening(int automationEvent) => Enabled || (_previousEvents?.IsListening(automationEvent) ?? false);

    void IPlatformAutomationEvents.OnAutomationEvent(object peer, int automationEvent, string? text)
    {
        _previousEvents?.OnAutomationEvent(peer, automationEvent, text);
        if (!Enabled || peer is not AutomationPeer automationPeer || !_dispatcher.CheckAccess())
        {
            return;
        }

        OnChanged();
        var kind = (AutomationEvents)automationEvent;
        if (kind is AutomationEvents.Notification or AutomationEvents.LiveRegionChanged
            && (kind == AutomationEvents.Notification ? text : automationPeer.GetName()) is { Length: > 0 } announcement)
        {
            BrowserInterop.AccessibilityAnnounce(announcement, automationPeer.GetLiveSetting() == AutomationLiveSetting.Assertive);
        }
    }

    void IPlatformAutomationEvents.OnPropertyChanged(object peer, int propertyId, object? oldValue, object? newValue)
    {
        _previousEvents?.OnPropertyChanged(peer, propertyId, oldValue, newValue);
        OnChanged();
    }
}
