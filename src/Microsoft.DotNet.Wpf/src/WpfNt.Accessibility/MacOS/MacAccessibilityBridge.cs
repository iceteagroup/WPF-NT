// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using WpfNt.Platform;
using WpfNt.Accessibility.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Accessibility.MacOS;

/// <summary>
/// The NSAccessibility bridge (macOS, docs/ACCESSIBILITY.md): VoiceOver and other assistive technologies see WPF's
/// automation peers as <c>NSAccessibilityElement</c>s under each window's content view (the macOS backend asks through
/// <see cref="PlatformAccessibility.MacOS"/>). The model is the other bridges' snapshot: the UI thread (AppKit's main
/// thread) takes <see cref="AccessibilitySnapshot"/>s when WPF changed and updates one element per node (role,
/// subrole, label, help, identifier, value, minimum and maximum, enabled, focused, selected, expanded, frame on the
/// screen, parent and children); elements keep their identity while their node lives, so VoiceOver's cursor stays.
/// Actions (press: invoke, toggle, select, expand or collapse; increment and decrement; setting the value; focusing)
/// are queued to WPF's dispatcher. Text is read through <see cref="AccessibleText"/> (MacAccessibilityBridge.Text.cs). Focus, value and layout changes are posted as notifications once an assistive
/// technology asked for the tree.
/// </summary>
internal sealed unsafe partial class MacAccessibilityBridge : IMacAccessibility, IPlatformAutomationEvents, IDisposable
{
    private const string ElementClassName = "WpfNtAccessibilityElement";

    private static MacAccessibilityBridge? s_instance;
    private static nint s_class;

    private readonly Dispatcher _dispatcher;
    private readonly SnapshotBuilder _builder = new();
    private readonly UIElement _layoutProbe;
    private readonly IPlatformAutomationEvents? _previousEvents;
    private readonly Dictionary<int, nint> _elements = new();
    private readonly Dictionary<nint, AccessibleNode> _nodes = new();
    private readonly Dictionary<int, nint> _views = new();
    private AccessibilitySnapshot? _snapshot;
    private DispatcherTimer? _timer;
    private bool _dirty = true;
    private bool _requested;
    private int _focused;
    private bool _disposed;

    private MacAccessibilityBridge()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _layoutProbe = new UIElement();
        _layoutProbe.LayoutUpdated += (_, _) => OnChanged();
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => s_instance?.OnChanged()), true);
        // The caret moves without a layout pass, and the peers report it only once a client asked for their text pattern.
        EventManager.RegisterClassHandler(typeof(TextBoxBase), TextBoxBase.SelectionChangedEvent, new RoutedEventHandler((_, _) => s_instance?.OnChanged()), true);
        _previousEvents = PlatformServices.AutomationEvents;
        PlatformServices.AutomationEvents = this;
    }

    /// <summary>Starts the bridge on the main thread (the macOS backend's UI thread).</summary>
    internal static IDisposable? Start()
    {
        if (s_instance is not null || ObjC.EnsureLoaded() is not null)
        {
            return s_instance;
        }

        s_class = ObjC.DefineClass(ElementClassName, "NSAccessibilityElement", cls =>
        {
            ObjC.AddMethod(cls, "accessibilityPerformPress", (delegate* unmanaged<nint, nint, byte>)&PerformPress, "B@:");
            ObjC.AddMethod(cls, "accessibilityPerformIncrement", (delegate* unmanaged<nint, nint, byte>)&PerformIncrement, "B@:");
            ObjC.AddMethod(cls, "accessibilityPerformDecrement", (delegate* unmanaged<nint, nint, byte>)&PerformDecrement, "B@:");
            ObjC.AddMethod(cls, "setAccessibilityValue:", (delegate* unmanaged<nint, nint, nint, void>)&SetValue, "v@:@");
            ObjC.AddMethod(cls, "setAccessibilityFocused:", (delegate* unmanaged<nint, nint, byte, void>)&SetFocused, "v@:B");
            ObjC.AddMethod(cls, "setAccessibilitySelected:", (delegate* unmanaged<nint, nint, byte, void>)&SetSelected, "v@:B");
            ObjC.AddMethod(cls, "isAccessibilitySelectorAllowed:", (delegate* unmanaged<nint, nint, nint, byte>)&SelectorAllowed, "B@::");
            AddTextMethods(cls);
        });

        s_instance = new MacAccessibilityBridge();
        PlatformAccessibility.MacOS = s_instance;
        return s_instance;
    }

    internal static void Trace(string message)
    {
        if (Environment.GetEnvironmentVariable("WPFNT_ACCESSIBILITY_TRACE") is { Length: > 0 })
        {
            Console.Error.WriteLine("WPF NT NSAccessibility: " + message);
        }
    }

    // --- IMacAccessibility (AppKit asks, main thread) ----------------------------------------------------------------

    public nint GetChildren(IPlatformWindowClient client, nint view)
    {
        _requested = true;
        AccessibilitySnapshot snapshot = Current();
        if (WindowNode(snapshot, client) is not { } window)
        {
            return ObjC.NSArray([]);
        }

        if (!_views.TryGetValue(window.Id, out nint known) || known != view)
        {
            _views[window.Id] = view;
            Sync(snapshot);
        }

        var children = new List<nint>(window.Children.Count);
        foreach (int id in window.Children)
        {
            if (_elements.TryGetValue(id, out nint element))
            {
                children.Add(element);
            }
        }

        Trace($"children of window {window.Id}: {children.Count}");
        return ObjC.NSArray(children.ToArray());
    }

    public nint HitTest(IPlatformWindowClient client, nint view, double x, double y)
    {
        _requested = true;
        AccessibilitySnapshot snapshot = Current();
        if (WindowNode(snapshot, client) is not { } window)
        {
            return view;
        }

        (double scale, double primaryHeight) = Metrics(view);
        var point = new Point(x * scale, (primaryHeight - y) * scale);
        AccessibleNode? hit = null;
        foreach (int id in window.Children)
        {
            hit = Deepest(snapshot, id, point) ?? hit;
        }

        return hit is not null && _elements.TryGetValue(hit.Id, out nint element) ? element : view;
    }

    public nint GetFocusedElement(IPlatformWindowClient client, nint view)
    {
        _requested = true;
        AccessibilitySnapshot snapshot = Current();
        if (snapshot.Get(snapshot.Focused) is { } focused && WindowNode(snapshot, client) is { } window && focused.WindowId == window.Id
            && focused.Id != window.Id && _elements.TryGetValue(focused.Id, out nint element))
        {
            return element;
        }

        return view;
    }

    private static AccessibleNode? WindowNode(AccessibilitySnapshot snapshot, IPlatformWindowClient client)
    {
        if (client is not PresentationSource { RootVisual: UIElement root })
        {
            return null;
        }

        foreach (int id in snapshot.Windows)
        {
            if (snapshot.Get(id) is { } node && ReferenceEquals(node.Element, root))
            {
                return node;
            }
        }

        return null;
    }

    private static AccessibleNode? Deepest(AccessibilitySnapshot snapshot, int id, Point point)
    {
        if (snapshot.Get(id) is not { } node || !node.Bounds.Contains(point))
        {
            return null;
        }

        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            if (Deepest(snapshot, node.Children[i], point) is { } child)
            {
                return child;
            }
        }

        return node;
    }

    // --- Snapshots ---------------------------------------------------------------------------------------------------

    private AccessibilitySnapshot Current()
    {
        if (_snapshot is null || _dirty)
        {
            Rebuild();
        }

        return _snapshot!;
    }

    private void Rebuild()
    {
        AccessibilitySnapshot snapshot = _builder.Build();
        AccessibilitySnapshot? previous = _snapshot;
        _snapshot = snapshot;
        _dirty = false;
        _texts.Clear();
        Sync(snapshot);
        if (previous is not null && _requested)
        {
            Notify(previous, snapshot);
        }
    }

    /// <summary>WPF changed: the snapshot is stale; once an assistive technology asked, a new one is taken soon.</summary>
    private void OnChanged()
    {
        _dirty = true;
        if (_disposed || !_requested || !_dispatcher.CheckAccess())
        {
            return;
        }

        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Loaded, _dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
            _timer.Tick += (_, _) =>
            {
                _timer!.Stop();
                if (_dirty)
                {
                    Rebuild();
                }
            };
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    // Brings the elements in line with a snapshot: new nodes get elements, gone ones lose theirs.
    private void Sync(AccessibilitySnapshot snapshot)
    {
        nint pool = ObjC.PoolPush();
        try
        {
            foreach (int id in new List<int>(_elements.Keys))
            {
                if (!snapshot.Nodes.ContainsKey(id))
                {
                    nint gone = _elements[id];
                    _elements.Remove(id);
                    _nodes.Remove(gone);
                    if (_requested)
                    {
                        ObjC.NSAccessibilityPostNotification(gone, ObjC.NSString("AXUIElementDestroyed"));
                    }

                    ObjC.Autorelease(gone);
                }
            }

            foreach (AccessibleNode node in snapshot.Nodes.Values)
            {
                if (node.ParentId == 0)
                {
                    continue;
                }

                if (!_elements.TryGetValue(node.Id, out nint element))
                {
                    element = ObjC.Send(ObjC.Send(s_class, "alloc"), "init");
                    _elements[node.Id] = element;
                }

                _nodes[element] = node;
            }

            foreach (AccessibleNode node in snapshot.Nodes.Values)
            {
                if (node.ParentId != 0)
                {
                    Update(snapshot, node, _elements[node.Id]);
                }
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    private void Update(AccessibilitySnapshot snapshot, AccessibleNode node, nint element)
    {
        nint view = _views.TryGetValue(node.WindowId, out nint v) ? v : 0;
        AccessibleNode? parent = snapshot.Get(node.ParentId);
        nint parentElement = parent is null || parent.ParentId == 0 ? view : _elements.TryGetValue(parent.Id, out nint p) ? p : view;
        (string role, string? subrole) = MacRoles.Role(node);
        ObjC.Send(element, "setAccessibilityRole:", ObjC.NSString(role));
        ObjC.Send(element, "setAccessibilitySubrole:", subrole is null ? 0 : ObjC.NSString(subrole));
        if (parentElement != 0)
        {
            ObjC.Send(element, "setAccessibilityParent:", parentElement);
            nint window = ObjC.Send(view, "window");
            ObjC.Send(element, "setAccessibilityWindow:", window);
            ObjC.Send(element, "setAccessibilityTopLevelUIElement:", window);
        }

        bool staticText = role == "AXStaticText";
        ObjC.Send(element, "setAccessibilityLabel:", staticText ? 0 : ObjC.NSString(node.Name));
        ObjC.Send(element, "setAccessibilityHelp:", node.HelpText.Length == 0 ? 0 : ObjC.NSString(node.HelpText));
        ObjC.Send(element, "setAccessibilityIdentifier:", node.AutomationId.Length == 0 ? 0 : ObjC.NSString(node.AutomationId));
        ObjC.SendSuperFlag(element, s_class, "setAccessibilityFocused:", node.Focused);
        ObjC.SendSuperFlag(element, s_class, "setAccessibilitySelected:", node.Selected);
        ObjC.SendFlag(element, "setAccessibilityEnabled:", node.Enabled);
        if (node.Expansion is { } expansion)
        {
            ObjC.SendFlag(element, "setAccessibilityExpanded:", expansion is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded);
        }

        ObjC.SendSuper(element, s_class, "setAccessibilityValue:", MacRoles.Value(node, staticText));
        if (node.Range is { } range)
        {
            ObjC.Send(element, "setAccessibilityMinValue:", ObjC.NSNumber(range.Minimum));
            ObjC.Send(element, "setAccessibilityMaxValue:", ObjC.NSNumber(range.Maximum));
        }

        if (view != 0)
        {
            (double scale, double primaryHeight) = Metrics(view);
            Rect b = node.Bounds;
            var frame = new NSRect(b.X / scale, primaryHeight - ((b.Y + b.Height) / scale), b.Width / scale, b.Height / scale);
            ObjC.Send(element, "setAccessibilityFrame:", frame);
        }

        var children = new List<nint>(node.Children.Count);
        foreach (int id in node.Children)
        {
            if (_elements.TryGetValue(id, out nint child))
            {
                children.Add(child);
            }
        }

        ObjC.Send(element, "setAccessibilityChildren:", children.Count == 0 ? 0 : ObjC.NSArray(children.ToArray()));
    }

    private static (double Scale, double PrimaryHeight) Metrics(nint view)
    {
        nint window = view == 0 ? 0 : ObjC.Send(view, "window");
        double scale = window == 0 ? 1 : ObjC.SendDouble(window, "backingScaleFactor");
        List<nint> screens = ObjC.ArrayItems(ObjC.Send(ObjC.Class("NSScreen"), "screens"));
        double primaryHeight = screens.Count > 0 ? ObjC.SendRect(screens[0], "frame").Height : 0;
        return (scale > 0 ? scale : 1, primaryHeight);
    }

    // Notifications of what changed between two snapshots.
    private void Notify(AccessibilitySnapshot previous, AccessibilitySnapshot snapshot)
    {
        nint pool = ObjC.PoolPush();
        try
        {
            bool layout = previous.Nodes.Count != snapshot.Nodes.Count;
            foreach (AccessibleNode node in snapshot.Nodes.Values)
            {
                if (node.ParentId == 0 || !_elements.TryGetValue(node.Id, out nint element))
                {
                    continue;
                }

                if (previous.Get(node.Id) is not { } old)
                {
                    layout = true;
                    ObjC.NSAccessibilityPostNotification(element, ObjC.NSString("AXCreated"));
                    continue;
                }

                if (old.Value != node.Value || old.Toggle != node.Toggle || old.Range?.Value != node.Range?.Value || old.Text != node.Text)
                {
                    ObjC.NSAccessibilityPostNotification(element, ObjC.NSString("AXValueChanged"));
                }

                if ((node.Caret >= 0 && old.Text != node.Text) || old.Caret != node.Caret || old.TextSelection != node.TextSelection)
                {
                    ObjC.NSAccessibilityPostNotification(element, ObjC.NSString("AXSelectedTextChanged"));
                }

                if (old.Name != node.Name)
                {
                    ObjC.NSAccessibilityPostNotification(element, ObjC.NSString("AXTitleChanged"));
                }

                if (old.Selected != node.Selected && _elements.TryGetValue(node.ParentId, out nint list))
                {
                    ObjC.NSAccessibilityPostNotification(list, ObjC.NSString("AXSelectedChildrenChanged"));
                }

                if (old.Children.Count != node.Children.Count)
                {
                    layout = true;
                }
            }

            if (snapshot.Focused != _focused)
            {
                _focused = snapshot.Focused;
                if (_elements.TryGetValue(_focused, out nint focused))
                {
                    ObjC.NSAccessibilityPostNotification(focused, ObjC.NSString("AXFocusedUIElementChanged"));
                }
            }

            if (layout)
            {
                foreach (nint view in _views.Values)
                {
                    nint window = ObjC.Send(view, "window");
                    if (window != 0)
                    {
                        ObjC.NSAccessibilityPostNotification(window, ObjC.NSString("AXLayoutChanged"));
                    }
                }
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    // --- Automation events -------------------------------------------------------------------------------------------

    bool IPlatformAutomationEvents.IsListening(int automationEvent) => _requested || (_previousEvents?.IsListening(automationEvent) ?? false);

    void IPlatformAutomationEvents.OnAutomationEvent(object peer, int automationEvent, string? text)
    {
        _previousEvents?.OnAutomationEvent(peer, automationEvent, text);
        if (!_requested || peer is not AutomationPeer automationPeer || !_dispatcher.CheckAccess())
        {
            return;
        }

        OnChanged();
        var kind = (AutomationEvents)automationEvent;
        if (kind is AutomationEvents.Notification or AutomationEvents.LiveRegionChanged)
        {
            // VoiceOver speaks announcements (NSAccessibilityAnnouncementRequestedNotification).
            string announcement = kind == AutomationEvents.Notification ? text ?? string.Empty : automationPeer.GetName() ?? string.Empty;
            if (announcement.Length > 0)
            {
                nint pool = ObjC.PoolPush();
                try
                {
                    nint app = ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication");
                    long priority = automationPeer.GetLiveSetting() == AutomationLiveSetting.Assertive ? 90 : 50;
                    nint keys = ObjC.NSArray([ObjC.NSString("AXAnnouncementKey"), ObjC.NSString("AXPriorityKey")]);
                    nint values = ObjC.NSArray([ObjC.NSString(announcement), ObjC.NSNumber(priority)]);
                    nint info = ObjC.Send(ObjC.Class("NSDictionary"), "dictionaryWithObjects:forKeys:", values, keys);
                    ObjC.NSAccessibilityPostNotificationWithUserInfo(app, ObjC.NSString("AXAnnouncementRequested"), info);
                }
                finally
                {
                    ObjC.PoolPop(pool);
                }
            }
        }
    }

    void IPlatformAutomationEvents.OnPropertyChanged(object peer, int propertyId, object? oldValue, object? newValue)
    {
        _previousEvents?.OnPropertyChanged(peer, propertyId, oldValue, newValue);
        if (_requested && _dispatcher.CheckAccess())
        {
            OnChanged();
        }
    }

    // --- Actions (AppKit calls them on the main thread; WPF runs them from its queue) ------------------------------

    private static AccessibleNode? NodeOf(nint element) =>
        s_instance is { } bridge && bridge._nodes.TryGetValue(element, out AccessibleNode? node) ? node : null;

    private static void Post(Action action)
    {
        if (s_instance is not { } bridge)
        {
            return;
        }

        bridge._dirty = true;
        bridge._dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try
            {
                action();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                SnapshotBuilder.Trace(e);
            }

            bridge.OnChanged();
        }));
    }

    /// <summary>The press of a node: invoke, toggle, select, expand or collapse (the first pattern it has).</summary>
    internal static void Press(AutomationPeer peer)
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

    [UnmanagedCallersOnly]
    private static byte PerformPress(nint self, nint sel)
    {
        if (NodeOf(self) is not { Enabled: true } node)
        {
            return 0;
        }

        Trace($"press {node.Name}");
        Post(() => Press(node.Peer));
        return 1;
    }

    [UnmanagedCallersOnly]
    private static byte PerformIncrement(nint self, nint sel) => Step(self, 1);

    [UnmanagedCallersOnly]
    private static byte PerformDecrement(nint self, nint sel) => Step(self, -1);

    private static byte Step(nint self, int direction)
    {
        if (NodeOf(self) is not { Enabled: true, Range: { } range } node)
        {
            return 0;
        }

        double step = range.SmallChange > 0 ? range.SmallChange : (range.Maximum - range.Minimum) / 10;
        Post(() =>
        {
            if (node.Peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider provider && !provider.IsReadOnly)
            {
                provider.SetValue(Math.Clamp(provider.Value + (direction * step), provider.Minimum, provider.Maximum));
            }
        });
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void SetValue(nint self, nint sel, nint value)
    {
        if (NodeOf(self) is not { Enabled: true } node || value == 0)
        {
            return;
        }

        if (ObjC.SendBool(value, "isKindOfClass:", ObjC.Class("NSString")))
        {
            string text = ObjC.ToManagedString(value) ?? string.Empty;
            Post(() => (node.Peer.GetPattern(PatternInterface.Value) as IValueProvider)?.SetValue(text));
        }
        else if (ObjC.SendBool(value, "isKindOfClass:", ObjC.Class("NSNumber")))
        {
            double number = ObjC.SendDouble(value, "doubleValue");
            Post(() => (node.Peer.GetPattern(PatternInterface.RangeValue) as IRangeValueProvider)?.SetValue(number));
        }
    }

    [UnmanagedCallersOnly]
    private static void SetFocused(nint self, nint sel, byte focused)
    {
        if (focused != 0 && NodeOf(self) is { Enabled: true } node)
        {
            Post(() => node.Peer.SetFocus());
        }
    }

    [UnmanagedCallersOnly]
    private static void SetSelected(nint self, nint sel, byte selected)
    {
        if (selected != 0 && NodeOf(self) is { Enabled: true } node)
        {
            Post(() => (node.Peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider)?.Select());
        }
    }

    [UnmanagedCallersOnly]
    private static byte SelectorAllowed(nint self, nint sel, nint selector)
    {
        if (NodeOf(self) is not { } node)
        {
            return 1;
        }

        string name = ObjC.SelectorName(selector);
        bool allowed = TextSelectorAllowed(node, name) ?? name switch
        {
            "accessibilityPerformPress" => (node.Features & (NodeFeatures.Invoke | NodeFeatures.Toggle | NodeFeatures.SelectionItem | NodeFeatures.ExpandCollapse)) != 0,
            "accessibilityPerformIncrement" or "accessibilityPerformDecrement" => node.Range is not null && !node.ReadOnly,
            "setAccessibilityValue:" => (node.Features & (NodeFeatures.Value | NodeFeatures.RangeValue)) != 0 && !node.ReadOnly,
            "setAccessibilityFocused:" => node.Focusable,
            "setAccessibilitySelected:" => (node.Features & NodeFeatures.SelectionItem) != 0,
            _ => true,
        };
        return allowed ? (byte)1 : (byte)0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer?.Stop();
        if (ReferenceEquals(PlatformAccessibility.MacOS, this))
        {
            PlatformAccessibility.MacOS = null;
        }

        if (ReferenceEquals(PlatformServices.AutomationEvents, this))
        {
            PlatformServices.AutomationEvents = _previousEvents;
        }

        foreach (nint element in _elements.Values)
        {
            ObjC.Release(element);
        }

        _elements.Clear();
        _nodes.Clear();
        s_instance = null;
    }
}
