// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Content shown over a window's content (an in-window dialog, a sheet, a busy layer): <see cref="OverlayHost.Show"/>
/// returns it; <see cref="Close"/> removes it.
/// </summary>
public sealed class Overlay
{
    private readonly OverlayHost.OverlayAdorner _adorner;
    private readonly AdornerLayer _layer;
    private readonly IInputElement _focusBefore;

    internal Overlay(OverlayHost.OverlayAdorner adorner, AdornerLayer layer, IInputElement focusBefore)
    {
        _adorner = adorner;
        _layer = layer;
        _focusBefore = focusBefore;
    }

    /// <summary>Gets the content shown.</summary>
    public UIElement Content => _adorner.Content;

    /// <summary>Gets whether it is shown.</summary>
    public bool IsOpen { get; private set; } = true;

    /// <summary>Raised after it was removed.</summary>
    public event EventHandler Closed;

    /// <summary>Removes it (and returns the keyboard focus to where it was before a modal overlay).</summary>
    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        _layer.Remove(_adorner);
        _adorner.Detach();
        if (_adorner.IsModal && _focusBefore is UIElement { IsVisible: true } previous)
        {
            previous.Focus();
        }

        Closed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Shows content over a window's content, in an adorner on its adorner layer (every <see cref="Window"/> has one):
/// modal (a scrim that takes the pointer, the keyboard focus kept inside) or not (only the content takes input).
/// Overlays stack in the order they are shown.
/// </summary>
public static class OverlayHost
{
    /// <summary>
    /// Shows <paramref name="content"/> over the content of the window <paramref name="anchor"/> is in.
    /// </summary>
    /// <param name="anchor">An element of the window (or the window).</param>
    /// <param name="content">The content: centered unless it sets its alignments; stretched to the window with <c>Stretch</c>.</param>
    /// <param name="modal">Whether the overlay is modal: a scrim (<paramref name="scrim"/>, transparent by default) takes the pointer, Tab cycles inside the content, and the focus moves into it and back when it closes.</param>
    /// <param name="scrim">The scrim's brush (modal overlays).</param>
    public static Overlay Show(DependencyObject anchor, UIElement content, bool modal = true, Brush scrim = null)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(content);
        UIElement root = Root(anchor) ?? throw new InvalidOperationException("The anchor is not in a window with content.");
        AdornerLayer layer = AdornerLayer.GetAdornerLayer(root) ?? throw new InvalidOperationException("The window has no adorner layer.");
        IInputElement focusBefore = Keyboard.FocusedElement;
        var adorner = new OverlayAdorner(root, content, modal, scrim);
        layer.Add(adorner);
        var overlay = new Overlay(adorner, layer, focusBefore);
        adorner.Overlay = overlay;
        if (modal)
        {
            adorner.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (overlay.IsOpen && !content.IsKeyboardFocusWithin)
                {
                    content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        return overlay;
    }

    /// <summary>The overlays shown over the content of the window <paramref name="anchor"/> is in, bottom to top.</summary>
    public static IReadOnlyList<Overlay> GetOverlays(DependencyObject anchor)
    {
        UIElement root = Root(anchor);
        Adorner[] adorners = root is null ? null : AdornerLayer.GetAdornerLayer(root)?.GetAdorners(root);
        return adorners?.OfType<OverlayAdorner>().Select(a => a.Overlay).Where(o => o is not null).ToList() ?? new List<Overlay>();
    }

    // The element covering the window's client area: the presenter of the window's content in the window's template
    // (the content's margin included), else the content, else the presentation root.
    internal static UIElement Root(DependencyObject anchor)
    {
        Window window = anchor as Window ?? Window.GetWindow(anchor);
        if (window?.Content is UIElement content)
        {
            return VisualTreeHelper.GetParent(content) is ContentPresenter presenter && AdornerLayer.GetAdornerLayer(presenter) is not null ? presenter : content;
        }

        return anchor is Visual visual ? PresentationSource.FromVisual(visual)?.RootVisual as UIElement : null;
    }

    /// <summary>The adorner of an overlay: a scrim (modal) and the content, over the adorned element's whole size.</summary>
    internal sealed class OverlayAdorner : Adorner
    {
        private readonly Grid _root = new();

        public OverlayAdorner(UIElement adorned, UIElement content, bool modal, Brush scrim)
            : base(adorned)
        {
            Content = content;
            IsModal = modal;
            if (modal)
            {
                _root.Children.Add(new Border { Background = scrim ?? Brushes.Transparent });
                KeyboardNavigation.SetTabNavigation(_root, KeyboardNavigationMode.Cycle);
                KeyboardNavigation.SetControlTabNavigation(_root, KeyboardNavigationMode.Cycle);
                KeyboardNavigation.SetDirectionalNavigation(_root, KeyboardNavigationMode.Contained);
            }

            if (content is FrameworkElement element
                && DependencyPropertyHelper.GetValueSource(element, HorizontalAlignmentProperty).BaseValueSource <= BaseValueSource.Inherited)
            {
                element.HorizontalAlignment = HorizontalAlignment.Center;
                if (DependencyPropertyHelper.GetValueSource(element, VerticalAlignmentProperty).BaseValueSource <= BaseValueSource.Inherited)
                {
                    element.VerticalAlignment = VerticalAlignment.Center;
                }
            }

            _root.Children.Add(content);
            AddVisualChild(_root);
            AddLogicalChild(_root);
            IsHitTestVisible = true;
        }

        public UIElement Content { get; }

        public bool IsModal { get; }

        public Overlay Overlay { get; set; }

        public void Detach()
        {
            _root.Children.Remove(Content);
            RemoveLogicalChild(_root);
            RemoveVisualChild(_root);
        }

        protected override int VisualChildrenCount => 1;

        protected override Visual GetVisualChild(int index) => index == 0 ? _root : throw new ArgumentOutOfRangeException(nameof(index));

        protected internal override System.Collections.IEnumerator LogicalChildren => new object[] { _root }.GetEnumerator();

        protected override Size MeasureOverride(Size constraint)
        {
            Size size = AdornedElement.RenderSize;
            _root.Measure(size);
            return size;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _root.Arrange(new Rect(AdornedElement.RenderSize));
            return AdornedElement.RenderSize;
        }
    }
}
