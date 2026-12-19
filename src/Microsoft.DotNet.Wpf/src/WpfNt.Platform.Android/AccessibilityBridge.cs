// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using WpfNt.Platform.Windowing;
using AAction = Android.Views.Accessibility.Action;
using ARect = Android.Graphics.Rect;

namespace WpfNt.Platform.Android;

/// <summary>
/// WPF's automation tree as Android accessibility nodes: the host view's <see cref="AccessibilityNodeProvider"/> shows
/// every automation peer (<c>UIElement.OnCreateAutomationPeer</c>) of the visible windows as a virtual view with its
/// name, role (an Android widget class), bounds, state (enabled, focused, checked, selected, editable, password, range)
/// and actions (click through Invoke, Toggle, SelectionItem or ExpandCollapse; expand and collapse; scroll forward and
/// backward through Scroll or RangeValue; set text through Value; focus), so TalkBack reads and activates the
/// controls and <c>uiautomator</c> sees them.
/// </summary>
/// <remarks>
/// The peers live on WPF's UI thread; Android asks on the main thread. The UI thread takes a snapshot of the tree (after
/// frames, at most every 300 ms, once an accessibility service asked); the main thread answers from the latest
/// snapshot (it waits for the first one) and is told when a new one is ready (window content changed). Actions are
/// queued to the UI thread.
/// <para>
/// WPF's automation events (<see cref="IPlatformAutomationEvents"/>) become accessibility events: a peer's
/// <c>AutomationProperties.LiveSetting</c> is the node's live region (polite or assertive), and
/// <c>LiveRegionChanged</c> (or a live region's text changing between snapshots) sends a window content change of
/// type text for it, which TalkBack reads; <c>RaiseNotificationEvent</c> is an announcement; focus, invoke and
/// selection events and property changes (name, value, toggle, selection, expansion, range) are the matching view
/// events or content changes.
/// </para>
/// </remarks>
internal sealed class AccessibilityBridge : IPlatformAutomationEvents
{
    private const int HostId = -1;
    private const int MaxNodes = 3000;

    private static readonly bool Trace = global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug);

    private readonly AndroidHostView _view;
    private readonly AndroidPlatform _platform;
    private readonly ConditionalWeakTable<object, StrongBox<int>> _ids = new();
    private readonly ManualResetEventSlim _built = new(false);
    private Snapshot? _snapshot;
    private int _nextId = 1;
    private int _scheduled;
    private volatile bool _used;
    private int _accessibilityFocus = int.MinValue;
    private int _hovered = int.MinValue;
    private volatile bool _enabled;
    private readonly List<(object Key, EventTypes Type, ContentChangeTypes Change)> _pendingEvents = new();

    internal AccessibilityBridge(AndroidHostView view, AndroidPlatform platform)
    {
        _view = view;
        _platform = platform;
        Provider = new NodeProvider(this);
        PlatformServices.AutomationEvents = this;
        platform.RunOnMainThread(() =>
        {
            if ((AccessibilityManager?)_view.Context!.GetSystemService(global::Android.Content.Context.AccessibilityService) is { } manager)
            {
                _enabled = manager.IsEnabled;
                manager.AddAccessibilityStateChangeListener(new StateListener(this));
            }
        });
    }

    private sealed class StateListener : Java.Lang.Object, AccessibilityManager.IAccessibilityStateChangeListener
    {
        private readonly AccessibilityBridge _bridge;

        internal StateListener(AccessibilityBridge bridge) => _bridge = bridge;

        public void OnAccessibilityStateChanged(bool enabled) => _bridge._enabled = enabled;
    }

    // UI thread: WPF's automation events.

    bool IPlatformAutomationEvents.IsListening(int automationEvent) =>
        _enabled && (AutomationEvents)automationEvent is AutomationEvents.LiveRegionChanged or AutomationEvents.Notification;

    void IPlatformAutomationEvents.OnAutomationEvent(object peer, int automationEvent, string? text)
    {
        if (!_enabled || peer is not AutomationPeer automationPeer)
        {
            return;
        }

        switch ((AutomationEvents)automationEvent)
        {
            case AutomationEvents.Notification:
                if (!string.IsNullOrEmpty(text))
                {
                    if (Trace)
                    {
                        global::Android.Util.Log.Debug("WpfNt", $"accessibility: announce '{text}'");
                    }

                    _platform.RunOnMainThread(() => _view.AnnounceForAccessibility(text));
                }

                break;
            case AutomationEvents.LiveRegionChanged:
            case AutomationEvents.TextPatternOnTextChanged:
                Queue(automationPeer, EventTypes.WindowContentChanged, ContentChangeTypes.Text);
                break;
            case AutomationEvents.AutomationFocusChanged:
                Queue(automationPeer, EventTypes.ViewFocused, ContentChangeTypes.Undefined);
                break;
            case AutomationEvents.InvokePatternOnInvoked:
                Queue(automationPeer, EventTypes.ViewClicked, ContentChangeTypes.Undefined);
                break;
            case AutomationEvents.SelectionItemPatternOnElementSelected:
            case AutomationEvents.SelectionItemPatternOnElementAddedToSelection:
                Queue(automationPeer, EventTypes.ViewSelected, ContentChangeTypes.Undefined);
                break;
            case AutomationEvents.StructureChanged:
            case AutomationEvents.MenuOpened:
            case AutomationEvents.MenuClosed:
            case AutomationEvents.AsyncContentLoaded:
                Queue(automationPeer, EventTypes.WindowContentChanged, ContentChangeTypes.Subtree);
                break;
        }
    }

    void IPlatformAutomationEvents.OnPropertyChanged(object peer, int propertyId, object? oldValue, object? newValue)
    {
        if (!_enabled || peer is not AutomationPeer automationPeer)
        {
            return;
        }

        ContentChangeTypes change =
            propertyId == AutomationElementIdentifiers.NameProperty.Id || propertyId == ValuePatternIdentifiers.ValueProperty.Id
                ? ContentChangeTypes.Text
            : propertyId == TogglePatternIdentifiers.ToggleStateProperty.Id || propertyId == SelectionItemPatternIdentifiers.IsSelectedProperty.Id
                || propertyId == ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty.Id || propertyId == RangeValuePatternIdentifiers.ValueProperty.Id
                || propertyId == AutomationElementIdentifiers.IsEnabledProperty.Id
                ? ContentChangeTypes.Undefined
            : ContentChangeTypes.Subtree;
        Queue(automationPeer, EventTypes.WindowContentChanged, change);
    }

    // Queues an event for a peer's node; it is sent after the next snapshot (soon), which has the peer's new state.
    private void Queue(AutomationPeer peer, EventTypes type, ContentChangeTypes change)
    {
        object key = peer is UIElementAutomationPeer { Owner: { } owner } ? owner : peer;
        lock (_pendingEvents)
        {
            _pendingEvents.Add((key, type, change));
        }

        if (Interlocked.Exchange(ref _scheduled, 1) == 0)
        {
            _platform.PostDelayed(Rebuild, 50);
        }
    }

    internal AccessibilityNodeProvider Provider { get; }

    // UI thread: snapshots.

    /// <summary>A frame was presented (compositor thread): the tree may have changed.</summary>
    internal void OnFrame()
    {
        if (_used && Interlocked.Exchange(ref _scheduled, 1) == 0)
        {
            _platform.PostDelayed(Rebuild, 300);
        }
    }

    private void Rebuild()
    {
        Interlocked.Exchange(ref _scheduled, 0);
        Snapshot snapshot;
        try
        {
            snapshot = BuildSnapshot();
        }
        finally
        {
            _built.Set();
        }

        Snapshot? previous = Interlocked.Exchange(ref _snapshot, snapshot);
        var events = new List<(int Id, EventTypes Type, ContentChangeTypes Change)>();
        lock (_pendingEvents)
        {
            foreach ((object key, EventTypes type, ContentChangeTypes change) in _pendingEvents)
            {
                if (_ids.TryGetValue(key, out StrongBox<int>? box) && snapshot.Nodes.ContainsKey(box.Value) && !events.Contains((box.Value, type, change)))
                {
                    events.Add((box.Value, type, change));
                }
            }

            _pendingEvents.Clear();
        }

        // A live region whose text changed is announced (as an Android view's live region is), raised or not.
        if (previous is not null)
        {
            foreach (Node node in snapshot.Nodes.Values)
            {
                if (node.LiveRegion != 0 && previous.Nodes.TryGetValue(node.Id, out Node? before)
                    && (before.Text != node.Text || before.Description != node.Description)
                    && !events.Contains((node.Id, EventTypes.WindowContentChanged, ContentChangeTypes.Text)))
                {
                    events.Add((node.Id, EventTypes.WindowContentChanged, ContentChangeTypes.Text));
                }
            }
        }

        bool changed = previous is not null && !previous.SameAs(snapshot);
        if (changed || events.Count > 0)
        {
            _platform.RunOnMainThread(() =>
            {
                if (changed)
                {
                    Send(HostId, EventTypes.WindowContentChanged);
                }

                foreach ((int id, EventTypes type, ContentChangeTypes change) in events)
                {
                    Send(id, type, change);
                }
            });
        }
    }

    private Snapshot BuildSnapshot()
    {
        var nodes = new Dictionary<int, Node>();
        var roots = new List<int>();
        IReadOnlyList<AndroidWindow> windows = _platform.VisibleWindows;

        // A dialog is modal: what is below it is not shown to accessibility services.
        int first = 0;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            if (windows[i].IsOwned)
            {
                first = i;
                break;
            }
        }

        for (int i = first; i < windows.Count; i++)
        {
            AndroidWindow window = windows[i];
            if (window.ClientSize.Width <= 1 || window.Client is not PresentationSource { IsDisposed: false, RootVisual: UIElement root })
            {
                continue;
            }

            AutomationPeer? peer = UIElementAutomationPeer.CreatePeerForElement(root);
            if (peer is null)
            {
                continue;
            }

            // Connect the window's peer tree, as WM_GETOBJECT does on Win32: providers of peers (grid items,
            // selections) exist only below a root peer with a window handle.
            Connect(peer, window);
            var context = new WalkContext(window, root, nodes);
            Add(peer, HostId, root, context, roots, depth: 0);
        }

        return new Snapshot(nodes, roots.ToArray());
    }

    private sealed record WalkContext(AndroidWindow Window, Visual Root, Dictionary<int, Node> Nodes);

    // Adds a peer's node (or, when it has no bounds of its own, its children) under a parent.
    private void Add(AutomationPeer peer, int parentId, UIElement owner, WalkContext context, List<int> siblings, int depth)
    {
        if (context.Nodes.Count >= MaxNodes || depth > 64)
        {
            return;
        }

        Node? node = null;
        try
        {
            node = Describe(peer, parentId, owner, context);
        }
        catch (Exception e)
        {
            AndroidDispatcherLoop.Log(e);
        }

        if (node is { Bounds.IsEmpty: true })
        {
            if (Trace)
            {
                global::Android.Util.Log.Debug("WpfNt", $"accessibility: {peer.GetType().Name} ({node.Element.GetType().Name}) not shown: no visible bounds");
            }

            return;
        }

        if (node is null && Trace)
        {
            global::Android.Util.Log.Debug("WpfNt", $"accessibility: {peer.GetType().Name} has no element: its children go to its parent");
        }

        int id = parentId;
        List<int> children = siblings;
        if (node is not null)
        {
            if (context.Nodes.ContainsKey(node.Id))
            {
                return;
            }

            context.Nodes[node.Id] = node;
            siblings.Add(node.Id);
            id = node.Id;
            children = node.Children;
        }

        List<AutomationPeer>? peers = null;
        try
        {
            peers = peer.GetChildren();
        }
        catch (Exception e)
        {
            AndroidDispatcherLoop.Log(e);
        }

        if (peers is null)
        {
            return;
        }

        foreach (AutomationPeer child in peers)
        {
            Add(child, id, node?.Element ?? owner, context, children, depth + 1);
        }
    }

    /// <summary>Describes a peer; null when it has no element to place it (its children go to its parent).</summary>
    private Node? Describe(AutomationPeer peer, int parentId, UIElement owner, WalkContext context)
    {
        UIElement? element = ElementOf(peer);
        Rect screen;
        if (element is null)
        {
            // A part a control draws (the modern controls' part peers): the screen bounds it reports itself, in the
            // device pixels of the screen (the view).
            screen = peer.GetBoundingRectangle();
            if (screen.IsEmpty || screen.Width < 0.5 || screen.Height < 0.5)
            {
                return null;
            }

            element = owner;
        }
        else
        {
            Rect bounds = VisibleBounds(element, context.Root);
            if (bounds.IsEmpty || bounds.Width < 0.5 || bounds.Height < 0.5 || !element.IsVisible)
            {
                return new Node(0, parentId, Rect.Empty, peer, element);
            }

            double scale = context.Window.Scale;
            PixelPoint origin = context.Window.ScreenPosition;
            screen = new Rect(origin.X + (bounds.X * scale), origin.Y + (bounds.Y * scale), bounds.Width * scale, bounds.Height * scale);
        }

        var node = new Node(IdOf(peer is UIElementAutomationPeer ? element : peer), parentId, screen, peer, element);

        AutomationControlType type = peer.GetAutomationControlType();
        string name = peer.GetName() ?? string.Empty;
        if (name.Length == 0 && (peer.IsControlElement() && (type is AutomationControlType.Button or AutomationControlType.SplitButton or AutomationControlType.Hyperlink or AutomationControlType.MenuItem)))
        {
            // Icon-only buttons: their tooltip (the peer's help text) is the best name a screen reader can announce.
            name = peer.GetHelpText() ?? string.Empty;
        }
        node.Enabled = peer.IsEnabled();
        node.Focusable = peer.IsKeyboardFocusable();
        node.Focused = peer.HasKeyboardFocus();
        node.Password = peer.IsPassword();

        IInvokeProvider? invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
        IToggleProvider? toggle = peer.GetPattern(PatternInterface.Toggle) as IToggleProvider;
        ISelectionItemProvider? selection = peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider;
        IExpandCollapseProvider? expand = peer.GetPattern(PatternInterface.ExpandCollapse) as IExpandCollapseProvider;
        IValueProvider? value = peer.GetPattern(PatternInterface.Value) as IValueProvider;
        IRangeValueProvider? range = peer.GetPattern(PatternInterface.RangeValue) as IRangeValueProvider;
        IScrollProvider? scroll = peer.GetPattern(PatternInterface.Scroll) as IScrollProvider;

        node.Clickable = invoke is not null || toggle is not null || selection is not null || expand is not null;
        if (toggle is not null)
        {
            node.Checkable = true;
            node.Checked = toggle.ToggleState == ToggleState.On;
        }
        else if (selection is not null)
        {
            node.Selected = selection.IsSelected;
            if (type == AutomationControlType.RadioButton)
            {
                node.Checkable = true;
                node.Checked = selection.IsSelected;
            }
        }

        if (expand is not null)
        {
            node.Expansion = expand.ExpandCollapseState switch
            {
                ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded => 1,
                ExpandCollapseState.Collapsed => -1,
                _ => 0,
            };
        }

        if (scroll is not null && (scroll.VerticallyScrollable || scroll.HorizontallyScrollable))
        {
            bool vertical = scroll.VerticallyScrollable;
            double percent = vertical ? scroll.VerticalScrollPercent : scroll.HorizontalScrollPercent;
            node.ScrollBackward = percent > 0.01;
            node.ScrollForward = percent < 99.99;
        }

        if (range is not null)
        {
            node.Range = (range.Minimum, range.Maximum, range.Value);
            node.ScrollBackward = !range.IsReadOnly && range.Value > range.Minimum;
            node.ScrollForward = !range.IsReadOnly && range.Value < range.Maximum;
        }

        node.Editable = type == AutomationControlType.Edit && value is { IsReadOnly: false };
        node.AutomationId = peer.GetAutomationId() ?? string.Empty;
        string text = type == AutomationControlType.Edit || (type == AutomationControlType.ComboBox && value is not null)
            ? (node.Password ? string.Empty : value?.Value ?? string.Empty)
            : name;
        switch (type)
        {
            case AutomationControlType.Text or AutomationControlType.Button or AutomationControlType.CheckBox or AutomationControlType.RadioButton
                or AutomationControlType.Hyperlink or AutomationControlType.MenuItem or AutomationControlType.ListItem or AutomationControlType.TabItem
                or AutomationControlType.TreeItem or AutomationControlType.HeaderItem or AutomationControlType.SplitButton:
                node.Text = text;
                break;
            case AutomationControlType.Edit or AutomationControlType.ComboBox:
                node.Text = text;
                node.Hint = name;
                break;
            default:
                node.Description = name;
                break;
        }

        node.ClassName = type switch
        {
            AutomationControlType.Button when toggle is not null => "android.widget.ToggleButton",
            AutomationControlType.Button or AutomationControlType.SplitButton or AutomationControlType.Hyperlink or AutomationControlType.MenuItem => "android.widget.Button",
            AutomationControlType.CheckBox => "android.widget.CheckBox",
            AutomationControlType.RadioButton => "android.widget.RadioButton",
            AutomationControlType.Edit => "android.widget.EditText",
            AutomationControlType.Text => "android.widget.TextView",
            AutomationControlType.Image => "android.widget.ImageView",
            AutomationControlType.ComboBox => "android.widget.Spinner",
            AutomationControlType.List or AutomationControlType.DataGrid or AutomationControlType.Tree => "android.widget.ListView",
            AutomationControlType.Slider => "android.widget.SeekBar",
            AutomationControlType.ProgressBar => "android.widget.ProgressBar",
            AutomationControlType.Tab => "android.widget.TabWidget",
            _ when scroll is not null && (node.ScrollForward || node.ScrollBackward) => "android.widget.ScrollView",
            _ => "android.view.View",
        };
        node.Role = type.ToString();
        node.LiveRegion = peer.GetLiveSetting() switch
        {
            AutomationLiveSetting.Polite => 1,
            AutomationLiveSetting.Assertive => 2,
            _ => 0,
        };
        return node;
    }

    private static readonly System.Reflection.PropertyInfo? s_hwnd =
        typeof(AutomationPeer).GetProperty("Hwnd", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    private static void Connect(AutomationPeer root, AndroidWindow window)
    {
        try
        {
            if (s_hwnd is not null && s_hwnd.GetValue(root) is IntPtr hwnd && hwnd == IntPtr.Zero)
            {
                s_hwnd.SetValue(root, window.Handle);
            }
        }
        catch (Exception e)
        {
            AndroidDispatcherLoop.Log(e);
        }
    }

    private int IdOf(object key)
    {
        if (!_ids.TryGetValue(key, out StrongBox<int>? box))
        {
            box = new StrongBox<int>(_nextId++);
            _ids.AddOrUpdate(key, box);
        }

        return box.Value;
    }

    /// <summary>The element that shows a peer: its owner, or an item's container.</summary>
    private static UIElement? ElementOf(AutomationPeer peer) => peer switch
    {
        UIElementAutomationPeer owned => owned.Owner,
        ItemAutomationPeer item when item.ItemsControlAutomationPeer?.Owner is ItemsControl items =>
            items.ItemContainerGenerator.ContainerFromItem(item.Item) as UIElement,
        _ => null,
    };

    /// <summary>An element's bounds in its window (logical units), clipped by its ancestors (scroll viewers).</summary>
    private static Rect VisibleBounds(UIElement element, Visual root)
    {
        if (element != root && !root.IsAncestorOf(element))
        {
            return Rect.Empty;
        }

        Rect bounds = element == root ? new Rect(element.RenderSize) : element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        for (DependencyObject? d = element; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is Visual visual && VisualTreeHelper.GetClip(visual) is { } clip)
            {
                Rect clipBounds = visual == root ? clip.Bounds : visual.TransformToAncestor(root).TransformBounds(clip.Bounds);
                bounds.Intersect(clipBounds);
                if (bounds.IsEmpty)
                {
                    return bounds;
                }
            }

            if (d == root)
            {
                break;
            }
        }

        if (root is UIElement rootElement)
        {
            bounds.Intersect(new Rect(rootElement.RenderSize));
        }

        return bounds;
    }

    // UI thread: actions.

    private void Perform(Node node, AAction action, string? text)
    {
        AutomationPeer peer = node.Peer;
        switch (action)
        {
            case AAction.Click:
                if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
                {
                    invoke.Invoke();
                }
                else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
                {
                    toggle.Toggle();
                }
                else if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selection)
                {
                    selection.Select();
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
                else
                {
                    node.Element.Focus();
                }

                break;
            case AAction.Focus:
                peer.SetFocus();
                break;
            case AAction.Expand:
                (peer.GetPattern(PatternInterface.ExpandCollapse) as IExpandCollapseProvider)?.Expand();
                break;
            case AAction.Collapse:
                (peer.GetPattern(PatternInterface.ExpandCollapse) as IExpandCollapseProvider)?.Collapse();
                break;
            case AAction.ScrollForward or AAction.ScrollBackward:
                bool forward = action == AAction.ScrollForward;
                if (peer.GetPattern(PatternInterface.Scroll) is IScrollProvider scroll && (scroll.VerticallyScrollable || scroll.HorizontallyScrollable))
                {
                    ScrollAmount amount = forward ? ScrollAmount.LargeIncrement : ScrollAmount.LargeDecrement;
                    if (scroll.VerticallyScrollable)
                    {
                        scroll.Scroll(ScrollAmount.NoAmount, amount);
                    }
                    else
                    {
                        scroll.Scroll(amount, ScrollAmount.NoAmount);
                    }
                }
                else if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider range)
                {
                    double step = range.LargeChange > 0 ? range.LargeChange : (range.Maximum - range.Minimum) / 10;
                    range.SetValue(Math.Clamp(range.Value + (forward ? step : -step), range.Minimum, range.Maximum));
                }

                break;
            case AAction.SetText:
                (peer.GetPattern(PatternInterface.Value) as IValueProvider)?.SetValue(text ?? string.Empty);
                break;
        }
    }

    // Main thread: Android's questions.

    private Snapshot? Current()
    {
        _used = true;
        Snapshot? snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is null)
        {
            // The first question: wait for the UI thread's first snapshot.
            _built.Reset();
            _platform.PostInput(Rebuild);
            _built.Wait(3000);
            snapshot = Volatile.Read(ref _snapshot);
        }

        return snapshot;
    }

    private AccessibilityNodeInfo? CreateNode(int id)
    {
        Snapshot? snapshot = Current();
        int[] location = new int[2];
        _view.GetLocationOnScreen(location);
        if (id == HostId)
        {
            AccessibilityNodeInfo host = AccessibilityNodeInfo.Obtain(_view);
            _view.OnInitializeAccessibilityNodeInfo(host);
            if (snapshot is not null)
            {
                foreach (int child in snapshot.Roots)
                {
                    host.AddChild(_view, child);
                }
            }

            return host;
        }

        if (snapshot is null || !snapshot.Nodes.TryGetValue(id, out Node? node))
        {
            return null;
        }

        AccessibilityNodeInfo info = AccessibilityNodeInfo.Obtain(_view, id);
        info.PackageName = _view.Context!.PackageName;
        info.ClassName = node.ClassName;
        info.SetSource(_view, id);
        if (node.ParentId == HostId)
        {
            info.SetParent(_view);
        }
        else
        {
            info.SetParent(_view, node.ParentId);
        }

        foreach (int child in node.Children)
        {
            info.AddChild(_view, child);
        }

        Rect b = node.Bounds;
        var screen = new ARect(location[0] + (int)Math.Round(b.Left), location[1] + (int)Math.Round(b.Top), location[0] + (int)Math.Round(b.Right), location[1] + (int)Math.Round(b.Bottom));
        info.SetBoundsInScreen(screen);
        Rect parent = node.ParentId != HostId && snapshot.Nodes.TryGetValue(node.ParentId, out Node? p) ? p.Bounds : new Rect(0, 0, 0, 0);
#pragma warning disable CS0618, CA1422 // Bounds in the parent: still read by older services.
        info.SetBoundsInParent(new ARect((int)Math.Round(b.Left - parent.Left), (int)Math.Round(b.Top - parent.Top), (int)Math.Round(b.Right - parent.Left), (int)Math.Round(b.Bottom - parent.Top)));
#pragma warning restore CS0618, CA1422
        info.VisibleToUser = true;
        info.Enabled = node.Enabled;
        info.Focusable = node.Focusable;
        info.Focused = node.Focused;
        info.Clickable = node.Clickable && node.Enabled;
        info.Checkable = node.Checkable;
        info.Checked = node.Checked;
        info.Selected = node.Selected;
        info.Password = node.Password;
        info.Editable = node.Editable;
        info.Scrollable = node.ScrollForward || node.ScrollBackward;
        info.AccessibilityFocused = _accessibilityFocus == id;
        if (node.LiveRegion != 0)
        {
            // AccessibilityNodeInfo.setLiveRegion: ACCESSIBILITY_LIVE_REGION_POLITE (1) or _ASSERTIVE (2).
            info.LiveRegion = (AccessibilityLiveRegion)node.LiveRegion;
        }
        if (!string.IsNullOrEmpty(node.Text))
        {
            info.Text = node.Text;
        }

        if (!string.IsNullOrEmpty(node.Description))
        {
            info.ContentDescription = node.Description;
        }

        if (node.AutomationId.Length > 0)
        {
            // The automation id (AutomationProperties.AutomationId), as UI tests find views (uiautomator's resource-id).
            info.ViewIdResourceName = node.AutomationId;
        }

        if (!string.IsNullOrEmpty(node.Hint))
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                info.HintText = node.Hint;
            }
            else if (string.IsNullOrEmpty(node.Description))
            {
                info.ContentDescription = node.Hint;
            }
        }

        if (node.Range is { } range)
        {
            info.SetRangeInfo(AccessibilityNodeInfo.RangeInfo.Obtain(RangeType.Float, (float)range.Min, (float)range.Max, (float)range.Value));
        }

        info.AddAction(_accessibilityFocus == id ? AAction.ClearAccessibilityFocus : AAction.AccessibilityFocus);
        if (node.Enabled)
        {
            if (node.Clickable)
            {
                info.AddAction(AAction.Click);
            }

            if (node.Focusable && !node.Focused)
            {
                info.AddAction(AAction.Focus);
            }

            if (node.Expansion < 0)
            {
                info.AddAction(AAction.Expand);
            }
            else if (node.Expansion > 0)
            {
                info.AddAction(AAction.Collapse);
            }

            if (node.ScrollForward)
            {
                info.AddAction(AAction.ScrollForward);
            }

            if (node.ScrollBackward)
            {
                info.AddAction(AAction.ScrollBackward);
            }

            if (node.Editable)
            {
                info.AddAction(AAction.SetText);
            }
        }

        // The WPF role (automation control type), for tools that read the node's extras.
        info.Extras?.PutString("wpfnt.role", node.Role);
        return info;
    }

    private bool PerformAction(int id, AAction action, Bundle? arguments)
    {
        if (id == HostId)
        {
            return _view.PerformAccessibilityAction(action, arguments);
        }

        Snapshot? snapshot = Current();
        if (snapshot is null || !snapshot.Nodes.TryGetValue(id, out Node? node))
        {
            return false;
        }

        switch (action)
        {
            case AAction.AccessibilityFocus:
                if (_accessibilityFocus != id)
                {
                    int previous = _accessibilityFocus;
                    _accessibilityFocus = id;
                    if (previous != int.MinValue)
                    {
                        Send(previous, EventTypes.ViewAccessibilityFocusCleared);
                    }

                    _view.Invalidate();
                    Send(id, EventTypes.ViewAccessibilityFocused);
                }

                return true;
            case AAction.ClearAccessibilityFocus:
                if (_accessibilityFocus == id)
                {
                    _accessibilityFocus = int.MinValue;
                    _view.Invalidate();
                    Send(id, EventTypes.ViewAccessibilityFocusCleared);
                }

                return true;
            case AAction.Click or AAction.Focus or AAction.Expand or AAction.Collapse or AAction.ScrollForward or AAction.ScrollBackward or AAction.SetText:
                string? text = action == AAction.SetText ? arguments?.GetCharSequence(AccessibilityNodeInfo.ActionArgumentSetTextCharsequence) : null;
                _platform.PostInput(() =>
                {
                    Perform(node, action, text);
                    OnFrame();
                });
                if (action == AAction.Click)
                {
                    Send(id, EventTypes.ViewClicked);
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>Explore by touch: the node under the finger is announced (main thread).</summary>
    internal bool OnHover(MotionEvent e)
    {
        var manager = (AccessibilityManager?)_view.Context!.GetSystemService(global::Android.Content.Context.AccessibilityService);
        if (manager is null || !manager.IsEnabled || !manager.IsTouchExplorationEnabled || Current() is not { } snapshot)
        {
            return false;
        }

        int id = int.MinValue;
        if (e.Action is not MotionEventActions.HoverExit)
        {
            double best = double.MaxValue;
            foreach (Node node in snapshot.Nodes.Values)
            {
                Rect b = node.Bounds;
                if (b.Contains(e.GetX(), e.GetY()) && (node.Clickable || node.Focusable || !string.IsNullOrEmpty(node.Text) || !string.IsNullOrEmpty(node.Description)) && b.Width * b.Height < best)
                {
                    best = b.Width * b.Height;
                    id = node.Id;
                }
            }
        }

        if (id != _hovered)
        {
            if (_hovered != int.MinValue)
            {
                Send(_hovered, EventTypes.ViewHoverExit);
            }

            _hovered = id;
            if (id != int.MinValue)
            {
                Send(id, EventTypes.ViewHoverEnter);
            }
        }

        return true;
    }

    private void Send(int id, EventTypes type, ContentChangeTypes change = ContentChangeTypes.Undefined)
    {
        var manager = (AccessibilityManager?)_view.Context!.GetSystemService(global::Android.Content.Context.AccessibilityService);
        if (manager is null || !manager.IsEnabled || _view.Parent is not { } parent)
        {
            return;
        }

#pragma warning disable CS0618, CA1422 // AccessibilityEvent.Obtain: the API before Android 11.
        AccessibilityEvent? e = AccessibilityEvent.Obtain(type);
#pragma warning restore CS0618, CA1422
        if (e is null)
        {
            return;
        }

        e.PackageName = _view.Context.PackageName;
        if (id == HostId)
        {
            e.SetSource(_view);
            e.ClassName = _view.Class.Name;
            if (type == EventTypes.WindowContentChanged)
            {
                e.ContentChangeTypes = ContentChangeTypes.Subtree;
            }
        }
        else
        {
            e.SetSource(_view, id);
            if (type == EventTypes.WindowContentChanged)
            {
                e.ContentChangeTypes = change;
            }

            Snapshot? snapshot = Volatile.Read(ref _snapshot);
            if (snapshot is not null && snapshot.Nodes.TryGetValue(id, out Node? node))
            {
                e.ClassName = node.ClassName;
                if (!string.IsNullOrEmpty(node.Text))
                {
                    e.Text.Add(new Java.Lang.String(node.Text));
                }

                if (!string.IsNullOrEmpty(node.Description))
                {
                    e.ContentDescription = node.Description;
                }
            }
        }

        if (Trace && id != HostId)
        {
            global::Android.Util.Log.Debug("WpfNt", $"accessibility: event {type} ({change}) on node {id}: '{string.Join(" ", e.Text)}'");
        }

        parent.RequestSendAccessibilityEvent(_view, e);
    }

    private sealed class NodeProvider : AccessibilityNodeProvider
    {
        private readonly AccessibilityBridge _bridge;

        internal NodeProvider(AccessibilityBridge bridge) => _bridge = bridge;

        public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId) => _bridge.CreateNode(virtualViewId);

        public override bool PerformAction(int virtualViewId, [global::Android.Runtime.GeneratedEnum] AAction action, Bundle? arguments) =>
            _bridge.PerformAction(virtualViewId, action, arguments);
    }

    private sealed class Node
    {
        internal Node(int id, int parentId, Rect bounds, AutomationPeer peer, UIElement element)
        {
            Id = id;
            ParentId = parentId;
            Bounds = bounds;
            Peer = peer;
            Element = element;
        }

        internal int Id { get; }

        internal int ParentId { get; }

        /// <summary>Gets the bounds in the view (device pixels).</summary>
        internal Rect Bounds { get; }

        internal AutomationPeer Peer { get; }

        internal UIElement Element { get; }

        internal List<int> Children { get; } = new();

        internal string ClassName { get; set; } = "android.view.View";

        internal string AutomationId { get; set; } = string.Empty;

        internal string Role { get; set; } = string.Empty;

        internal string? Text { get; set; }

        internal string? Description { get; set; }

        internal string? Hint { get; set; }

        internal bool Enabled { get; set; }

        internal bool Focusable { get; set; }

        internal bool Focused { get; set; }

        internal bool Clickable { get; set; }

        internal bool Checkable { get; set; }

        internal bool Checked { get; set; }

        internal bool Selected { get; set; }

        internal bool Password { get; set; }

        internal bool Editable { get; set; }

        internal bool ScrollForward { get; set; }

        internal bool ScrollBackward { get; set; }

        /// <summary>Gets or sets 1 when expanded, -1 when collapsed, 0 when it does not expand.</summary>
        internal int Expansion { get; set; }

        internal (double Min, double Max, double Value)? Range { get; set; }

        // ACCESSIBILITY_LIVE_REGION_NONE (0), _POLITE (1), _ASSERTIVE (2).
        internal int LiveRegion { get; set; }

        internal string Signature => $"{Id}|{ParentId}|{Bounds}|{Text}|{Description}|{Enabled}|{Focused}|{Checked}|{Selected}|{Expansion}|{ScrollForward}|{ScrollBackward}|{Range}|{string.Join(",", Children)}";
    }

    private sealed class Snapshot
    {
        internal Snapshot(Dictionary<int, Node> nodes, int[] roots)
        {
            Nodes = nodes;
            Roots = roots;
        }

        internal Dictionary<int, Node> Nodes { get; }

        internal int[] Roots { get; }

        internal bool SameAs(Snapshot other)
        {
            if (other.Nodes.Count != Nodes.Count || !other.Roots.AsSpan().SequenceEqual(Roots))
            {
                return false;
            }

            foreach (Node node in Nodes.Values)
            {
                if (!other.Nodes.TryGetValue(node.Id, out Node? o) || o.Signature != node.Signature)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
