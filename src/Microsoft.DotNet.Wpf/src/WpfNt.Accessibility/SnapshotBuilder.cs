// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;

namespace WpfNt.Accessibility;

/// <summary>
/// Builds <see cref="AccessibilitySnapshot"/>s on a UI thread: the automation peers of the thread's visible windows
/// (top-level windows first, then popups whose content is not already shown under a control, such as context menus
/// and tooltips). Node ids are stable while their element (or part peer) lives.
/// </summary>
internal sealed class SnapshotBuilder
{
    private const int MaxNodes = 5000;
    private const int MaxDepth = 64;

    private readonly ConditionalWeakTable<object, StrongBox<int>> _ids = new();
    private readonly Dictionary<PresentationSource, (Visual Root, Point Origin, double Scale)> _sources = new();
    private int _nextId = 1;

    /// <summary>
    /// Gets whether the hyperlinks of text blocks are nodes under their text (the page's bridge: a link is an element).
    /// Their peers report no bounds of their own except in a Win32 window.
    /// </summary>
    public bool Hyperlinks { get; init; }

    /// <summary>Gets the id of an element or peer (UI thread).</summary>
    public int IdOf(object key)
    {
        if (!_ids.TryGetValue(key, out StrongBox<int>? box))
        {
            box = new StrongBox<int>(_nextId++);
            _ids.AddOrUpdate(key, box);
        }

        return box.Value;
    }

    /// <summary>Gets the id of a peer's node (its owner element, or the peer itself for parts and items without one).</summary>
    public int IdOfPeer(AutomationPeer peer) => IdOf(KeyOf(peer));

    private static object KeyOf(AutomationPeer peer) => peer is UIElementAutomationPeer { Owner: { } owner } ? owner : peer;

    /// <summary>Builds a snapshot of the calling thread's windows.</summary>
    public AccessibilitySnapshot Build()
    {
        _sources.Clear();
        var nodes = new Dictionary<int, AccessibleNode>();
        var windows = new List<int>();
        var popups = new List<PresentationSource>();
        var tops = new List<PresentationSource>();
        foreach (object item in PresentationSource.CurrentSources)
        {
            if (item is PresentationSource { IsDisposed: false, RootVisual: UIElement { IsVisible: true } } source && source.CheckAccess())
            {
                (IsPopup(source.RootVisual) ? popups : tops).Add(source);
            }
        }

        foreach (PresentationSource source in tops)
        {
            AddWindow(source, nodes, windows, popup: false);
        }

        foreach (PresentationSource source in popups)
        {
            AddWindow(source, nodes, windows, popup: true);
        }

        int focused = 0;
        foreach (AccessibleNode node in nodes.Values)
        {
            if (node.Focused)
            {
                focused = node.Id;
            }
        }

        return new AccessibilitySnapshot(nodes, windows.ToArray(), focused);
    }

    private static bool IsPopup(Visual root) => root.GetType().Name == "PopupRoot";

    private void AddWindow(PresentationSource source, Dictionary<int, AccessibleNode> nodes, List<int> windows, bool popup)
    {
        var root = (UIElement)source.RootVisual;
        if (SourceInfo(source) is null)
        {
            return;
        }

        AutomationPeer? peer = UIElementAutomationPeer.CreatePeerForElement(root);
        if (peer is null && root is FrameworkElement element)
        {
            peer = new FrameworkElementAutomationPeer(element);
        }

        if (peer is null)
        {
            return;
        }

        Connect(peer, source);
        var context = new WalkContext(nodes, IdOf(root));
        var added = new List<int>();
        Add(peer, 0, root, context, added, 0);
        if (added.Count == 0 || !nodes.TryGetValue(added[0], out AccessibleNode? window))
        {
            return;
        }

        window.Popup = popup;
        if (popup && window.Children.Count == 0)
        {
            // Its content is shown under its control (a combo box's list, a menu item's submenu).
            nodes.Remove(window.Id);
            return;
        }

        if (root is Window w)
        {
            window.Active = w.IsActive;
            window.Modal = IsShowingAsDialog(w);
            if (!string.IsNullOrEmpty(w.Title) && string.IsNullOrEmpty(AutomationProperties.GetName(w)))
            {
                // Windows are named by their title (as UI Automation's window peers are for screen readers).
                window.Name = w.Title;
            }
        }

        windows.Add(window.Id);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "PresentationFramework is kept whole (eng/WPF-NT/WpfNt.Trimming.targets).")]
    private static bool IsShowingAsDialog(Window window)
    {
        try
        {
            return typeof(Window).GetField("_showingAsDialog", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(window) is true;
        }
        catch (Exception e) when (e is FieldAccessException or TargetException)
        {
            return false;
        }
    }

    // AutomationPeer.ForceEnsureChildren: peers cache their children until UI Automation's layout-time UpdateSubtree
    // (only for roots connected through WM_GETOBJECT) refreshes them; a snapshot asks each peer again.
    private static readonly Action<AutomationPeer>? s_forceChildren =
        typeof(AutomationPeer).GetMethod("ForceEnsureChildren", BindingFlags.NonPublic | BindingFlags.Instance) is { } method
            ? (Action<AutomationPeer>)Delegate.CreateDelegate(typeof(Action<AutomationPeer>), method)
            : null;

    private static readonly PropertyInfo? s_hwnd =
        typeof(AutomationPeer).GetProperty("Hwnd", BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>
    /// Connects a window's root peer to a window handle, as <c>WM_GETOBJECT</c> does on Win32: providers of peers
    /// (selections, grid items) exist only below a root peer with a handle.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "The WPF NT assemblies are kept whole (eng/WPF-NT/WpfNt.Trimming.targets).")]
    private static void Connect(AutomationPeer root, PresentationSource source)
    {
        try
        {
            if (s_hwnd is null || s_hwnd.GetValue(root) is not IntPtr current || current != IntPtr.Zero)
            {
                return;
            }

            IntPtr handle = source is HwndSource hwnd ? hwnd.Handle
                : source.GetType().GetProperty("Window", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(source) is WpfNt.Platform.Windowing.IPlatformWindow window ? window.Handle
                : IntPtr.Zero;
            if (handle != IntPtr.Zero)
            {
                s_hwnd.SetValue(root, handle);
            }
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or ArgumentException)
        {
        }
    }

    private (Visual Root, Point Origin, double Scale)? SourceInfo(PresentationSource source)
    {
        if (_sources.TryGetValue(source, out var info))
        {
            return info;
        }

        if (source.IsDisposed || source.RootVisual is not Visual root || source.CompositionTarget is null)
        {
            return null;
        }

        try
        {
            double scale = source.CompositionTarget.TransformToDevice.M11;
            Point origin = root.PointToScreen(new Point(0, 0));
            info = (root, origin, scale <= 0 ? 1 : scale);
            _sources[source] = info;
            return info;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record WalkContext(Dictionary<int, AccessibleNode> Nodes, int WindowId);

    private void Add(AutomationPeer peer, int parentId, UIElement owner, WalkContext context, List<int> siblings, int depth)
    {
        if (context.Nodes.Count >= MaxNodes || depth > MaxDepth)
        {
            return;
        }

        AccessibleNode? node = null;
        bool hidden = false;
        try
        {
            node = Describe(peer, parentId, owner, context, out hidden);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trace(e);
        }

        if (hidden)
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
            s_forceChildren?.Invoke(peer);
            peers = peer.GetChildren();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trace(e);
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

    internal static void Trace(Exception e)
    {
        if (Environment.GetEnvironmentVariable("WPFNT_ACCESSIBILITY_TRACE") is { Length: > 0 })
        {
            Console.Error.WriteLine("WPF NT accessibility: " + e);
        }
    }

    /// <summary>
    /// Describes a peer; null when it has no element or bounds of its own (its children go to its parent);
    /// <paramref name="hidden"/> when it is not shown (it and its children are left out).
    /// </summary>
    private AccessibleNode? Describe(AutomationPeer peer, int parentId, UIElement owner, WalkContext context, out bool hidden)
    {
        hidden = false;
        UIElement? element = ElementOf(peer);
        Rect screen;
        Point windowOrigin;
        if (element is null)
        {
            // A part a control draws (the modern controls' part peers), or an item without a container element: the
            // screen bounds it reports itself.
            screen = Hyperlinks && owner is TextBlock text && peer is HyperlinkAutomationPeer { Owner: Hyperlink link }
                ? ScreenBounds(text, link) : peer.GetBoundingRectangle();
            if (screen.IsEmpty || screen.Width < 0.5 || screen.Height < 0.5)
            {
                return null;
            }

            element = owner;
            windowOrigin = PresentationSource.FromVisual(owner) is { } ownerSource && SourceInfo(ownerSource) is { } ownerInfo ? ownerInfo.Origin : default;
        }
        else
        {
            if (!element.IsVisible || PresentationSource.FromVisual(element) is not { } source || SourceInfo(source) is not { } info)
            {
                hidden = true;
                return null;
            }

            Rect bounds = VisibleBounds(element, info.Root);
            if (bounds.IsEmpty || bounds.Width < 0.5 || bounds.Height < 0.5)
            {
                hidden = true;
                return null;
            }

            screen = new Rect(info.Origin.X + (bounds.X * info.Scale), info.Origin.Y + (bounds.Y * info.Scale), bounds.Width * info.Scale, bounds.Height * info.Scale);
            windowOrigin = info.Origin;
        }

        if (element is ComboBoxItem && peer is UIElementAutomationPeer
            && ItemsControl.ItemsControlFromItemContainer(element) is { } comboBox && context.Nodes.ContainsKey(IdOf(comboBox)))
        {
            // The containers in an open combo box's popup: the combo box has their items. Twice in the tree, the focus went to
            // the one in the popup, whose window is not the active one, and Orca ignored it.
            hidden = true;
            return null;
        }

        var node = new AccessibleNode(IdOf(peer is UIElementAutomationPeer ? element : peer), parentId, peer, element)
        {
            Bounds = screen,
            WindowOrigin = windowOrigin,
            WindowId = parentId == 0 ? 0 : context.WindowId,
        };
        if (parentId == 0)
        {
            node.WindowId = node.Id;
        }

        AutomationControlType type = peer.GetAutomationControlType();
        node.ControlType = type;
        if (type == AutomationControlType.Thumb && context.Nodes.TryGetValue(parentId, out AccessibleNode? header) && header.ControlType == AutomationControlType.HeaderItem)
        {
            // A header's resize gripper.
            hidden = true;
            return null;
        }

        string name = peer.GetName() ?? string.Empty;
        string help = peer.GetHelpText() ?? string.Empty;
        if (name.Length == 0 && peer.IsControlElement() && type is AutomationControlType.Button or AutomationControlType.SplitButton or AutomationControlType.Hyperlink or AutomationControlType.MenuItem)
        {
            // Icon-only buttons: their tooltip is the best name a screen reader can announce.
            name = help;
        }

        node.HelpText = help == name ? string.Empty : help;
        node.AutomationId = peer.GetAutomationId() ?? string.Empty;
        node.ClassName = peer.GetClassName() ?? string.Empty;
        node.ItemStatus = peer.GetItemStatus() ?? string.Empty;
        node.AcceleratorKey = peer.GetAcceleratorKey() ?? string.Empty;
        node.AccessKey = peer.GetAccessKey() ?? string.Empty;
        node.Enabled = peer.IsEnabled();
        node.Focusable = peer.IsKeyboardFocusable();
        node.Focused = peer.HasKeyboardFocus();
        node.Offscreen = peer.IsOffscreen();
        node.Password = peer.IsPassword();
        node.Required = peer.IsRequiredForForm();
        node.Orientation = peer.GetOrientation();
        node.LiveSetting = peer.GetLiveSetting();
        if (peer.GetLabeledBy() is { } label)
        {
            node.LabeledBy = IdOfPeer(label);
        }

        NodeFeatures features = NodeFeatures.None;
        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider)
        {
            features |= NodeFeatures.Invoke;
        }

        if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
        {
            features |= NodeFeatures.Toggle;
            node.Toggle = toggle.ToggleState;
        }

        if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selectionItem)
        {
            features |= NodeFeatures.SelectionItem;
            node.Selected = selectionItem.IsSelected;
        }

        if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expand)
        {
            features |= NodeFeatures.ExpandCollapse;
            node.Expansion = expand.ExpandCollapseState;
        }

        if (peer.GetPattern(PatternInterface.Value) is IValueProvider value)
        {
            features |= NodeFeatures.Value;
            node.Value = node.Password ? string.Empty : value.Value ?? string.Empty;
            node.ReadOnly = value.IsReadOnly;
        }

        if (peer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider range)
        {
            features |= NodeFeatures.RangeValue;
            node.Range = (range.Minimum, range.Maximum, range.Value, range.SmallChange);
            node.ReadOnly |= range.IsReadOnly;
        }

        if (peer.GetPattern(PatternInterface.Scroll) is IScrollProvider scroll && (scroll.HorizontallyScrollable || scroll.VerticallyScrollable))
        {
            features |= NodeFeatures.Scroll;
        }

        if (peer.GetPattern(PatternInterface.Selection) is ISelectionProvider selection)
        {
            features |= NodeFeatures.Selection;
            node.MultipleSelection = selection.CanSelectMultiple;
        }

        if (peer.GetPattern(PatternInterface.Grid) is IGridProvider grid)
        {
            features |= NodeFeatures.Grid;
            node.Grid = (grid.RowCount, grid.ColumnCount);
        }

        if (peer.GetPattern(PatternInterface.GridItem) is IGridItemProvider gridItem)
        {
            features |= NodeFeatures.GridItem;
            node.GridItem = (gridItem.Row, gridItem.Column, gridItem.RowSpan, gridItem.ColumnSpan);
        }

        // Text: edits, documents and labels.
        switch (element)
        {
            case TextBox textBox when peer is UIElementAutomationPeer:
                features |= NodeFeatures.Text | (textBox.IsReadOnly ? 0 : NodeFeatures.EditableText);
                node.Text = textBox.Text ?? string.Empty;
                node.Caret = Math.Min(textBox.CaretIndex, node.Text.Length);
                node.TextSelection = textBox.SelectionLength > 0 ? (textBox.SelectionStart, textBox.SelectionStart + textBox.SelectionLength) : null;
                node.MultiLine = textBox.AcceptsReturn;
                node.ReadOnly = textBox.IsReadOnly;
                break;
            case PasswordBox passwordBox when peer is UIElementAutomationPeer:
                features |= NodeFeatures.Text | NodeFeatures.EditableText;
                node.Text = new string('●', passwordBox.Password.Length);
                node.Caret = node.Text.Length;
                break;
            case RichTextBox richTextBox when peer is UIElementAutomationPeer:
                features |= NodeFeatures.Text | (richTextBox.IsReadOnly ? 0 : NodeFeatures.EditableText);
                node.Text = new TextRange(richTextBox.Document.ContentStart, richTextBox.Document.ContentEnd).Text;
                node.Caret = Math.Min(new TextRange(richTextBox.Document.ContentStart, richTextBox.CaretPosition).Text.Length, node.Text.Length);
                node.MultiLine = true;
                node.ReadOnly = richTextBox.IsReadOnly;
                break;
            default:
                if (type == AutomationControlType.Text)
                {
                    features |= NodeFeatures.Text;
                    node.Text = name;
                }
                else if (type == AutomationControlType.Document && peer.GetPattern(PatternInterface.Text) is ITextProvider text)
                {
                    features |= NodeFeatures.Text;
                    node.Text = text.DocumentRange.GetText(-1);
                    node.MultiLine = true;
                    node.ReadOnly = true;
                }

                break;
        }

        if (type == AutomationControlType.ComboBox)
        {
            string selected = node.Value is { Length: > 0 } ? node.Value : (element as ComboBox)?.Text ?? string.Empty;
            if (name.Length == 0)
            {
                // As GTK's combo boxes: unnamed, the combo box is named by its selection.
                name = selected;
            }

            if (element is ComboBox { IsEditable: false })
            {
                // Closed, its items are not in the tree, so the selection is its text (Orca reads it after the name).
                // No NodeFeatures.Text: it is not text to select or edit.
                node.Text = selected;
            }
        }

        node.Name = name;
        node.Features = features;
        node.IsDefault = element is Button { IsDefault: true } && peer is UIElementAutomationPeer;
        node.HasPopup = type is AutomationControlType.ComboBox or AutomationControlType.SplitButton
            || (type == AutomationControlType.MenuItem && element is MenuItem { HasItems: true } && peer is UIElementAutomationPeer);
        return node;
    }

    /// <summary>The bounds of a hyperlink from its first to its last character; the lines it covers when it wraps.</summary>
    private Rect ScreenBounds(TextBlock text, Hyperlink link)
    {
        if (!text.IsVisible || PresentationSource.FromVisual(text) is not { } source || SourceInfo(source) is not { } info)
        {
            return Rect.Empty;
        }

        Rect bounds = link.ContentStart.GetCharacterRect(LogicalDirection.Forward), end = link.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        if (bounds.IsEmpty || end.IsEmpty)
        {
            return Rect.Empty;
        }

        bounds = end.Top >= bounds.Bottom ? new Rect(new Point(0, bounds.Top), new Point(text.ActualWidth, end.Bottom)) : Rect.Union(bounds, end);
        bounds = text.TransformToAncestor(info.Root).TransformBounds(bounds);
        return new Rect(info.Origin.X + (bounds.X * info.Scale), info.Origin.Y + (bounds.Y * info.Scale), bounds.Width * info.Scale, bounds.Height * info.Scale);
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
            // A popup's opening animation clips the popup root's child: not a hidden part.
            if (d is Visual visual && VisualTreeHelper.GetClip(visual) is { } clip && !(IsPopup(root) && VisualTreeHelper.GetParent(visual) == root))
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
}
