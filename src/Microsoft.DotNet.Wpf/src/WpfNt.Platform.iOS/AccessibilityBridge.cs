// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using CoreGraphics;
using Foundation;
using UIKit;
using WpfNt.Accessibility;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// WPF's automation tree as UIAccessibility elements (as the Android backend's node provider): the host view is an
/// accessibility container (<c>accessibilityElements</c>) of one element per automation peer
/// (<c>UIElement.OnCreateAutomationPeer</c>) of the visible windows that VoiceOver can read or use: its label (the
/// peer's name), value (a text box's text, a toggle's state, a range's value), traits (button, link, static text,
/// image, header, selected, not enabled, adjustable), frame, and actions (activate through Invoke, Toggle,
/// SelectionItem or ExpandCollapse, or focus for a text box; increment and decrement through RangeValue; the
/// three-finger scroll through Scroll). Text boxes, rich text boxes and documents are read and edited by character, word
/// and line (<see cref="WpfAccessibilityTextElement"/>).
/// </summary>
/// <remarks>
/// The peers live on WPF's UI thread; UIKit asks on the main thread. The UI thread takes a snapshot of the tree (after
/// frames, at most every 300 ms, once VoiceOver or another client asked); the main thread answers from the latest
/// snapshot (it waits for the first one) and is told when a new one differs (<c>UIAccessibilityLayoutChangedNotification</c>).
/// Actions are queued to the UI thread. A dialog is modal: what is below it is left out.
/// <para>
/// WPF's automation events (<see cref="IPlatformAutomationEvents"/>): <c>RaiseNotificationEvent</c> and a live region's
/// text changing (<c>AutomationProperties.LiveSetting</c> polite or assertive, <c>LiveRegionChanged</c> or a new text
/// between snapshots) are announcements; focus changes move VoiceOver's cursor to the element; structure changes and
/// menus opening or closing are layout changes.
/// </para>
/// </remarks>
internal sealed class AccessibilityBridge : IPlatformAutomationEvents
{
    private const int HostId = -1;
    private const int MaxNodes = 3000;

    // Milliseconds after which a question about the tree asks for a new snapshot.
    private const int StaleAfter = 500;

    private readonly IosHostView _view;
    private readonly IosPlatform _platform;
    private readonly ConditionalWeakTable<object, StrongBox<int>> _ids = new();
    private readonly ManualResetEventSlim _built = new(false);
    private readonly Dictionary<int, WpfAccessibilityElement> _elements = new();
    private readonly List<(object Key, PendingKind Kind, string? Text)> _pendingEvents = new();
    private Snapshot? _snapshot;
    private int _nextId = 1;
    private int _scheduled;
    private long _builtAt;
    private volatile bool _used;
    private volatile bool _enabled;

    internal AccessibilityBridge(IosHostView view, IosPlatform platform)
    {
        _view = view;
        _platform = platform;
        PlatformServices.AutomationEvents = this;
        platform.RunOnMainThread(() =>
        {
            _enabled = UIAccessibility.IsVoiceOverRunning;
            UIView.Notifications.ObserveVoiceOverStatusDidChange((s, e) => _enabled = UIAccessibility.IsVoiceOverRunning);
        });
    }

    private enum PendingKind
    {
        Announce,
        Focus,
        Layout,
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
                    IosLog.Debug($"accessibility: announce '{text}'");
                    _platform.RunOnMainThread(() => UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(text)));
                }

                break;
            case AutomationEvents.LiveRegionChanged:
                Queue(automationPeer, PendingKind.Announce);
                break;
            case AutomationEvents.AutomationFocusChanged:
                Queue(automationPeer, PendingKind.Focus);
                break;
            case AutomationEvents.StructureChanged:
            case AutomationEvents.MenuOpened:
            case AutomationEvents.MenuClosed:
            case AutomationEvents.AsyncContentLoaded:
                Queue(automationPeer, PendingKind.Layout);
                break;
        }
    }

    void IPlatformAutomationEvents.OnPropertyChanged(object peer, int propertyId, object? oldValue, object? newValue)
    {
        // Values and states are read again from the next snapshot (VoiceOver reads the focused element's value).
        if (_enabled && peer is AutomationPeer automationPeer && propertyId == AutomationElementIdentifiers.IsOffscreenProperty.Id)
        {
            Queue(automationPeer, PendingKind.Layout);
        }
    }

    // Queues an event for a peer's element; it is sent after the next snapshot (soon), which has the peer's new state.
    private void Queue(AutomationPeer peer, PendingKind kind)
    {
        object key = peer is UIElementAutomationPeer { Owner: { } owner } ? owner : peer;
        lock (_pendingEvents)
        {
            _pendingEvents.Add((key, kind, null));
        }

        if (Interlocked.Exchange(ref _scheduled, 1) == 0)
        {
            _platform.PostDelayed(Rebuild, 50);
        }
    }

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
        Snapshot? previous;
        try
        {
            snapshot = BuildSnapshot();
            Volatile.Write(ref _builtAt, Environment.TickCount64);
            previous = Interlocked.Exchange(ref _snapshot, snapshot);
        }
        finally
        {
            // After the snapshot is stored: the main thread waits for it on the first read.
            _built.Set();
        }

        var announcements = new List<string>();
        bool changed = previous is not null && !previous.SameAs(snapshot);
        int focus = int.MinValue;
        bool layout = previous is not null && !previous.SameLayoutAs(snapshot);
        bool screen = previous is not null && previous.ModalWindow != snapshot.ModalWindow;
        lock (_pendingEvents)
        {
            foreach ((object key, PendingKind kind, _) in _pendingEvents)
            {
                if (!_ids.TryGetValue(key, out StrongBox<int>? box) || !snapshot.Nodes.TryGetValue(box.Value, out Node? node))
                {
                    continue;
                }

                switch (kind)
                {
                    case PendingKind.Announce when node.Label is { Length: > 0 } label && !announcements.Contains(label):
                        announcements.Add(node.Value is { Length: > 0 } value ? $"{label}, {value}" : label);
                        break;
                    case PendingKind.Focus:
                        focus = node.Id;
                        break;
                    case PendingKind.Layout:
                        layout = true;
                        break;
                }
            }

            _pendingEvents.Clear();
        }

        // A live region whose text changed is announced, raised or not (as Android's live regions are).
        if (previous is not null)
        {
            foreach (Node node in snapshot.Nodes.Values)
            {
                if (node.LiveRegion != 0 && previous.Nodes.TryGetValue(node.Id, out Node? before)
                    && (before.Label != node.Label || before.Value != node.Value) && node.Label is { Length: > 0 } text && !announcements.Contains(text))
                {
                    announcements.Add(text);
                }
            }
        }

        if (changed || layout || screen || focus != int.MinValue || announcements.Count > 0)
        {
            _platform.RunOnMainThread(() =>
            {
                // The elements VoiceOver holds have their new values and carets without being asked for again.
                foreach ((int id, WpfAccessibilityElement held) in _elements)
                {
                    if (snapshot.Nodes.TryGetValue(id, out Node? node) && node.IsElement)
                    {
                        Update(held, node);
                    }
                }

                if (screen)
                {
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.ScreenChanged, null);
                }
                else if (focus != int.MinValue && ElementFor(focus) is { } element)
                {
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, element);
                }
                else if (layout)
                {
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);
                }

                foreach (string text in announcements)
                {
                    IosLog.Debug($"accessibility: live region '{text}'");
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(text));
                }
            });
        }
    }

    private Snapshot BuildSnapshot()
    {
        var nodes = new Dictionary<int, Node>();
        var roots = new List<int>();
        IReadOnlyList<IosWindow> windows = _platform.VisibleWindows;

        // A dialog is modal: what is below it is not shown to VoiceOver.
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
            IosWindow window = windows[i];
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

        return new Snapshot(nodes, roots.ToArray(), first > 0 || (windows.Count > 0 && windows[first].IsOwned) ? windows[first].Handle : IntPtr.Zero);
    }

    private sealed record WalkContext(IosWindow Window, Visual Root, Dictionary<int, Node> Nodes);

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
            IosLog.Error(e);
        }

        if (node is { Bounds.IsEmpty: true })
        {
            return;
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
            IosLog.Error(e);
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
        if (name.Length == 0 && peer.IsControlElement() && type is AutomationControlType.Button or AutomationControlType.SplitButton or AutomationControlType.Hyperlink or AutomationControlType.MenuItem)
        {
            // Icon-only buttons: their tooltip (the peer's help text) is the best name a screen reader can announce.
            name = peer.GetHelpText() ?? string.Empty;
        }

        IInvokeProvider? invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
        IToggleProvider? toggle = peer.GetPattern(PatternInterface.Toggle) as IToggleProvider;
        ISelectionItemProvider? selection = peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider;
        IExpandCollapseProvider? expand = peer.GetPattern(PatternInterface.ExpandCollapse) as IExpandCollapseProvider;
        IValueProvider? value = peer.GetPattern(PatternInterface.Value) as IValueProvider;
        IRangeValueProvider? range = peer.GetPattern(PatternInterface.RangeValue) as IRangeValueProvider;

        bool enabled = peer.IsEnabled();
        bool clickable = invoke is not null || toggle is not null || selection is not null || expand is not null;
        bool password = peer.IsPassword();
        UIAccessibilityTrait traits = UIAccessibilityTrait.None;
        string? valueText = null;
        if (toggle is not null)
        {
            valueText = toggle.ToggleState switch
            {
                ToggleState.On => "on",
                ToggleState.Off => "off",
                _ => "mixed",
            };
        }
        else if (selection is { IsSelected: true })
        {
            traits |= UIAccessibilityTrait.Selected;
        }

        if (expand is not null)
        {
            node.Hint = expand.ExpandCollapseState == ExpandCollapseState.Collapsed ? "collapsed" : "expanded";
        }

        if (range is not null)
        {
            valueText = range.Value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
            if (!range.IsReadOnly && enabled)
            {
                traits |= UIAccessibilityTrait.Adjustable;
            }
        }

        bool editable = type == AutomationControlType.Edit && value is { IsReadOnly: false };
        if (type is AutomationControlType.Edit || (type == AutomationControlType.ComboBox && value is not null))
        {
            valueText = password ? new string('•', Math.Min(value?.Value?.Length ?? 0, 16)) : value?.Value ?? string.Empty;
        }

        traits |= type switch
        {
            AutomationControlType.Button or AutomationControlType.SplitButton or AutomationControlType.MenuItem or AutomationControlType.CheckBox
                or AutomationControlType.RadioButton or AutomationControlType.TabItem or AutomationControlType.ComboBox => UIAccessibilityTrait.Button,
            AutomationControlType.ListItem or AutomationControlType.TreeItem or AutomationControlType.DataItem when clickable => UIAccessibilityTrait.Button,
            AutomationControlType.Hyperlink => UIAccessibilityTrait.Link,
            AutomationControlType.Text => UIAccessibilityTrait.StaticText,
            AutomationControlType.Image => UIAccessibilityTrait.Image,
            AutomationControlType.Header or AutomationControlType.HeaderItem => UIAccessibilityTrait.Header,
            AutomationControlType.Edit when name.Contains("search", StringComparison.OrdinalIgnoreCase) => UIAccessibilityTrait.SearchField,
            _ => UIAccessibilityTrait.None,
        };
        if (!enabled)
        {
            traits |= UIAccessibilityTrait.NotEnabled;
        }

        // A document viewer's peer has the document's as its child: one of them is read.
        bool document = AccessibleText.IsDocument(peer, element)
            && !(peer is ContentElementAutomationPeer && context.Nodes.TryGetValue(parentId, out Node? viewer) && viewer.Text is not null);
        if (document)
        {
            var windowOrigin = new Point(context.Window.ScreenPosition.X, context.Window.ScreenPosition.Y);
            AccessibleText text = AccessibleText.Create(peer, element, valueText ?? string.Empty, windowOrigin, context.Window.Scale, screen)
                .Freeze(characters: peer.HasKeyboardFocus());
            node.Text = text;
            int firstVisible = text.VisibleRange().Start;
            node.TextPlace = string.Join(' ', text.Bounds(firstVisible, firstVisible));
            traits |= text.IsSelectable || text.IsPassword ? UIAccessibilityTrait.None : UIAccessibilityTrait.StaticText;
            editable |= text.IsEditable;
            valueText = text.IsPassword ? valueText : text.Text;
        }

        if (peer.GetPattern(PatternInterface.Scroll) is IScrollProvider scroll)
        {
            node.ScrollsHorizontally = scroll.HorizontallyScrollable;
            node.ScrollsVertically = scroll.VerticallyScrollable;
        }

        // What a sighted person sees around the element: its description, its place in a table.
        if (peer.GetHelpText() is { Length: > 0 } help && help != name)
        {
            node.Hint = node.Hint is null ? help : $"{help}, {node.Hint}";
        }

        if (peer.GetPattern(PatternInterface.GridItem) is IGridItemProvider cell)
        {
            string position = $"row {cell.Row + 1}, column {cell.Column + 1}";
            node.Hint = node.Hint is null ? position : $"{node.Hint}, {position}";
        }

        node.Label = name;
        node.Value = valueText;
        node.Traits = traits;
        node.Enabled = enabled;
        node.Clickable = clickable;
        node.Editable = editable;
        node.Role = type.ToString();
        node.AutomationId = peer.GetAutomationId() ?? string.Empty;
        node.Hint ??= editable ? "text field" : null;
        node.LiveRegion = peer.GetLiveSetting() switch
        {
            AutomationLiveSetting.Polite => 1,
            AutomationLiveSetting.Assertive => 2,
            _ => 0,
        };

        // VoiceOver visits what it can read or use: controls, texts, images and named items; unnamed containers
        // (panes, groups, lists, the window) only hold their children.
        node.IsElement = clickable || editable || document || range is not null
            || (name.Length > 0 && type is not (AutomationControlType.Window or AutomationControlType.Pane or AutomationControlType.Group
                or AutomationControlType.List or AutomationControlType.DataGrid or AutomationControlType.Tree or AutomationControlType.ScrollBar
                or AutomationControlType.Custom or AutomationControlType.ToolBar or AutomationControlType.Tab or AutomationControlType.Menu))
            || (valueText is { Length: > 0 });
        return node;
    }

    private static readonly System.Reflection.PropertyInfo? s_hwnd =
        typeof(AutomationPeer).GetProperty("Hwnd", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    private static void Connect(AutomationPeer root, IosWindow window)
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
            IosLog.Error(e);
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

    internal enum Action
    {
        Activate,
        Increment,
        Decrement,
    }

    private static void Perform(Node node, Action action)
    {
        AutomationPeer peer = node.Peer;
        switch (action)
        {
            case Action.Activate:
                if (node.Editable)
                {
                    // A text box takes the keyboard focus: the soft keyboard opens.
                    peer.SetFocus();
                }
                else if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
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
            case Action.Increment or Action.Decrement:
                if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider range && !range.IsReadOnly)
                {
                    double step = range.SmallChange > 0 ? range.SmallChange : (range.Maximum - range.Minimum) / 10;
                    range.SetValue(Math.Clamp(range.Value + (action == Action.Increment ? step : -step), range.Minimum, range.Maximum));
                }

                break;
        }
    }

    /// <summary>VoiceOver acted on an element (main thread): the action runs on the UI thread.</summary>
    internal bool OnAction(int id, Action action)
    {
        Snapshot? snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is null || !snapshot.Nodes.TryGetValue(id, out Node? node) || !node.Enabled)
        {
            return false;
        }

        IosLog.Debug($"accessibility: {action} {node.Role} '{node.Label}'");
        _platform.PostInput(() => IosLog.Guard(() => Perform(node, action)));
        return true;
    }

    /// <summary>VoiceOver selected text or moved the caret of an element (main thread).</summary>
    internal void SelectText(int id, int start, int end) => EditText(id, element => AccessibleText.Select(element, start, end));

    /// <summary>VoiceOver (dictation, the rotor's edit actions) replaced text of an element (main thread).</summary>
    internal void ReplaceText(int id, int start, int end, string text) => EditText(id, element => AccessibleText.Replace(element, start, end, text));

    private void EditText(int id, Func<UIElement, bool> edit)
    {
        if (NodeOf(id) is { Enabled: true } node)
        {
            _platform.PostInput(() => IosLog.Guard(() =>
            {
                edit(node.Element);
                Rebuild();
            }));
        }
    }

    /// <summary>
    /// VoiceOver's three-finger swipe (main thread): the nearest container around the element that scrolls that way
    /// moves by a page, and VoiceOver says how far it is.
    /// </summary>
    internal bool OnScroll(int id, UIAccessibilityScrollDirection direction)
    {
        // UIKit names the vertical directions after the scroll bar's movement, the horizontal ones after the fingers'.
        bool vertical = direction is UIAccessibilityScrollDirection.Up or UIAccessibilityScrollDirection.Down;
        bool forward = direction is UIAccessibilityScrollDirection.Down or UIAccessibilityScrollDirection.Left or UIAccessibilityScrollDirection.Next;
        bool either = direction is UIAccessibilityScrollDirection.Next or UIAccessibilityScrollDirection.Previous;
        for (Node? node = NodeOf(id); node is not null; node = NodeOf(node.ParentId))
        {
            bool down = node.ScrollsVertically && (vertical || either);
            if (!down && !(node.ScrollsHorizontally && !vertical))
            {
                continue;
            }

            AutomationPeer peer = node.Peer;
            _platform.PostInput(() => IosLog.Guard(() =>
            {
                if (peer.GetPattern(PatternInterface.Scroll) is not IScrollProvider scroll)
                {
                    return;
                }

                ScrollAmount amount = forward ? ScrollAmount.LargeIncrement : ScrollAmount.LargeDecrement;
                scroll.Scroll(down ? ScrollAmount.NoAmount : amount, down ? amount : ScrollAmount.NoAmount);
                node.Element.UpdateLayout();
                double percent = down ? scroll.VerticalScrollPercent : scroll.HorizontalScrollPercent;
                Rebuild();
                _platform.RunOnMainThread(() => UIAccessibility.PostNotification(
                    UIAccessibilityPostNotification.PageScrolled, new NSString($"{Math.Round(Math.Clamp(percent, 0, 100))}%")));
            }));
            return true;
        }

        return false;
    }

    // Main thread: UIKit's questions.

    private Node? NodeOf(int id) => Volatile.Read(ref _snapshot) is { } snapshot && snapshot.Nodes.TryGetValue(id, out Node? node) ? node : null;

    /// <summary>The text of an element in the latest snapshot.</summary>
    internal AccessibleText? TextOf(int id) => NodeOf(id)?.Text;

    /// <summary>Screen device pixels per point of the host view.</summary>
    internal double PixelsPerPoint => Math.Max(1.0, _platform.Density);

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
        else if (Environment.TickCount64 - Volatile.Read(ref _builtAt) > StaleAfter && Interlocked.Exchange(ref _scheduled, 1) == 0)
        {
            // Snapshots follow presented frames; a change that presents none (text in a clipped part of an element, a
            // state without visuals) reaches the next question: this one is answered at once, from the last snapshot.
            _platform.PostInput(Rebuild);
        }

        return snapshot;
    }

    private WpfAccessibilityElement? ElementFor(int id) => _elements.TryGetValue(id, out WpfAccessibilityElement? element) ? element : null;

    /// <summary>The accessibility elements, in tree order (main thread).</summary>
    internal NSArray Elements()
    {
        Snapshot? snapshot = Current();
        var list = new List<NSObject>();
        if (snapshot is null)
        {
            return NSArray.FromNSObjects(list.ToArray());
        }

        var live = new HashSet<int>();
        void Visit(int id)
        {
            if (!snapshot.Nodes.TryGetValue(id, out Node? node))
            {
                return;
            }

            if (node.IsElement)
            {
                if (!_elements.TryGetValue(id, out WpfAccessibilityElement? element))
                {
                    element = node.Text is { IsPassword: false } ? new WpfAccessibilityTextElement(_view, this, id) : new WpfAccessibilityElement(_view, this, id);
                    _elements[id] = element;
                }

                Update(element, node);
                list.Add(element);
                live.Add(id);
            }

            foreach (int child in node.Children)
            {
                Visit(child);
            }
        }

        foreach (int root in snapshot.Roots)
        {
            Visit(root);
        }

        // Elements of nodes gone from the tree are dropped.
        if (_elements.Count > live.Count)
        {
            var gone = new List<int>();
            foreach (int id in _elements.Keys)
            {
                if (!live.Contains(id))
                {
                    gone.Add(id);
                }
            }

            foreach (int id in gone)
            {
                _elements.Remove(id);
            }
        }

        return NSArray.FromNSObjects(list.ToArray());
    }

    private void Update(WpfAccessibilityElement element, Node node)
    {
        double scale = PixelsPerPoint;
        Rect b = node.Bounds;
        element.AccessibilityFrameInContainerSpace = new CGRect(b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale);
        element.AccessibilityLabel = node.Label;
        element.AccessibilityValue = node.Value;
        element.AccessibilityHint = node.Hint;
        element.AccessibilityTraits = (ulong)node.Traits;
        // The automation id (AutomationProperties.AutomationId) identifies the element for UI tests (XCUITest);
        // without one, the control type.
        element.AccessibilityIdentifier = node.AutomationId.Length > 0 ? node.AutomationId : node.Role;
        if (node.Text is { } text)
        {
            (element as WpfAccessibilityTextElement)?.Update(text);
        }
    }

    /// <summary>Writes the accessibility elements to the log (main thread): label, value, traits and frame (points).</summary>
    internal string Dump()
    {
        NSArray elements = Elements();
        var text = new StringBuilder();
        text.Append($"accessibility: {elements.Count} elements\n");
        for (nuint i = 0; i < elements.Count; i++)
        {
            if (elements.GetItem<NSObject>(i) is WpfAccessibilityElement e)
            {
                CGRect f = e.AccessibilityFrameInContainerSpace;
                text.Append($"  [{e.AccessibilityIdentifier}] '{e.AccessibilityLabel}' value='{e.AccessibilityValue}' traits={(UIAccessibilityTrait)e.AccessibilityTraits} frame={f.X:0},{f.Y:0} {f.Width:0}x{f.Height:0}\n");
            }
        }

        return text.ToString();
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

        /// <summary>Gets the bounds on the screen (device pixels of the host view).</summary>
        internal Rect Bounds { get; }

        internal AutomationPeer Peer { get; }

        internal UIElement Element { get; }

        internal List<int> Children { get; } = new();

        internal string Role { get; set; } = string.Empty;

        internal string AutomationId { get; set; } = string.Empty;

        internal string? Label { get; set; }

        internal string? Value { get; set; }

        internal string? Hint { get; set; }

        internal UIAccessibilityTrait Traits { get; set; }

        internal bool Enabled { get; set; }

        internal bool Clickable { get; set; }

        internal bool Editable { get; set; }

        internal bool IsElement { get; set; }

        /// <summary>Gets or sets the text of a text or password box, rich text box or document, measured.</summary>
        internal AccessibleText? Text { get; set; }

        /// <summary>Gets or sets where the first visible line of <see cref="Text"/> is (it scrolls).</summary>
        internal string? TextPlace { get; set; }

        internal bool ScrollsHorizontally { get; set; }

        internal bool ScrollsVertically { get; set; }

        /// <summary>Gets or sets the live setting: 0 off, 1 polite, 2 assertive.</summary>
        internal int LiveRegion { get; set; }

        internal string LayoutSignature => $"{Id}|{ParentId}|{Bounds}|{IsElement}|{string.Join(",", Children)}";

        internal string Signature => $"{LayoutSignature}|{Label}|{Value}|{Hint}|{Traits}|{Text?.SelectionStart}|{Text?.SelectionEnd}|{TextPlace}";
    }

    private sealed class Snapshot
    {
        internal Snapshot(Dictionary<int, Node> nodes, int[] roots, IntPtr modalWindow)
        {
            Nodes = nodes;
            Roots = roots;
            ModalWindow = modalWindow;
        }

        internal Dictionary<int, Node> Nodes { get; }

        internal int[] Roots { get; }

        /// <summary>Gets the handle of the dialog on top, or zero.</summary>
        internal IntPtr ModalWindow { get; }

        internal bool SameAs(Snapshot other) => Same(other, static node => node.Signature);

        /// <summary>Whether the elements and their places are the same (their values may differ).</summary>
        internal bool SameLayoutAs(Snapshot other) => Same(other, static node => node.LayoutSignature);

        private bool Same(Snapshot other, Func<Node, string> signature)
        {
            if (other.Nodes.Count != Nodes.Count || other.ModalWindow != ModalWindow)
            {
                return false;
            }

            foreach (Node node in Nodes.Values)
            {
                if (!other.Nodes.TryGetValue(node.Id, out Node? o) || signature(o) != signature(node))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

/// <summary>A UIAccessibility element of a WPF automation peer: VoiceOver's activate, increment and decrement act on it.</summary>
internal class WpfAccessibilityElement : UIAccessibilityElement
{
    internal WpfAccessibilityElement(NSObject container, AccessibilityBridge bridge, int id)
        : base(container)
    {
        Bridge = bridge;
        Id = id;
        IsAccessibilityElement = true;
    }

    private protected AccessibilityBridge Bridge { get; }

    private protected int Id { get; }

    /// <summary>VoiceOver's three-finger swipe.</summary>
    [Export("accessibilityScroll:")]
    public bool Scroll(UIAccessibilityScrollDirection direction) => Bridge.OnScroll(Id, direction);

    [Export("accessibilityActivate")]
    public bool Activate() => Bridge.OnAction(Id, AccessibilityBridge.Action.Activate);

    /// <inheritdoc/>
    public override void AccessibilityIncrement() => Bridge.OnAction(Id, AccessibilityBridge.Action.Increment);

    /// <inheritdoc/>
    public override void AccessibilityDecrement() => Bridge.OnAction(Id, AccessibilityBridge.Action.Decrement);
}
