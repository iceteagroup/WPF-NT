// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The exit of an element removed from its parent by other code (<see cref="Motion.ExitOnRemoveProperty"/>): WPF
/// removes it at once (layout moves on), so a snapshot of it plays the exit in its place, in the adorner layer above
/// its former parent, and is removed when the exit ends.
/// </summary>
internal sealed class MotionGhost : Adorner
{
    private readonly Image _image;
    private readonly Rect _bounds;

    private MotionGhost(UIElement parent, ImageSource snapshot, Rect bounds, double opacity)
        : base(parent)
    {
        _bounds = bounds;
        IsHitTestVisible = false;
        _image = new Image { Source = snapshot, Width = bounds.Width, Height = bounds.Height, Stretch = Stretch.Fill, Opacity = opacity, IsHitTestVisible = false };
        AddVisualChild(_image);
    }

    /// <summary>The ghosts playing (tests).</summary>
    internal static int Playing { get; private set; }

    /// <summary>The image that plays the exit.</summary>
    internal Image Image => _image;

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => index == 0 ? _image : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size constraint)
    {
        _image.Measure(_bounds.Size);
        return AdornedElement.RenderSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _image.Arrange(_bounds);
        return finalSize;
    }

    /// <summary>
    /// Plays <paramref name="exit"/> on a snapshot of <paramref name="element"/>, which was just removed from the tree:
    /// <paramref name="ancestors"/> are its visual ancestors when it was loaded (itself first), used to find the parent
    /// it was removed from and where it was. False when there is no such parent in a window (the window closed, an
    /// ancestor was removed further up) or no adorner layer above it.
    /// </summary>
    internal static bool TryPlay(FrameworkElement element, MotionAnimation exit, IReadOnlyList<DependencyObject> ancestors)
    {
        // The root of the tree the element is still part of: the child that was removed (the element or an ancestor).
        DependencyObject top = element;
        for (DependencyObject p = VisualTreeHelper.GetParent(element); p is not null; p = VisualTreeHelper.GetParent(p))
        {
            top = p;
        }

        int index = -1;
        for (int i = 0; i < ancestors.Count; i++)
        {
            if (ancestors[i] == top)
            {
                index = i;
                break;
            }
        }

        if (index < 0 || index + 1 >= ancestors.Count || top is not Visual removed || ancestors[index + 1] is not Visual formerParent ||
            PresentationSource.FromVisual(formerParent) is null)
        {
            return false;
        }

        // The adorned element: the former parent, or its nearest UIElement ancestor.
        Visual adornedVisual = formerParent;
        while (adornedVisual is not UIElement && VisualTreeHelper.GetParent(adornedVisual) is Visual up)
        {
            adornedVisual = up;
        }

        if (adornedVisual is not UIElement adorned || AdornerLayer.GetAdornerLayer(adorned) is not { } layer)
        {
            return false;
        }

        // What the element draws (its descendants' bounds), in its own space, then where that was in the adorned element.
        Rect content = VisualTreeHelper.GetDescendantBounds(element);
        content.Union(new Rect(element.RenderSize));
        if (content.IsEmpty || content.Width <= 0 || content.Height <= 0 || content.Width * content.Height > 4096 * 4096)
        {
            return false;
        }

        Matrix toParent = Matrix.Identity;
        if (element != removed)
        {
            if (element.TransformToAncestor(removed) is not MatrixTransform toTop)
            {
                return false;
            }

            toParent = toTop.Matrix;
        }

        // The removed child's own transform and offset in the former parent (WPF keeps them after the removal), then the
        // former parent's place in the adorned element.
        Matrix own = VisualTreeHelper.GetTransform(removed)?.Value ?? Matrix.Identity;
        Vector offset = VisualTreeHelper.GetOffset(removed);
        own.Translate(offset.X, offset.Y);
        toParent *= own;
        if (formerParent != adornedVisual)
        {
            if (formerParent.TransformToAncestor(adornedVisual) is not MatrixTransform up)
            {
                return false;
            }

            toParent *= up.Matrix;
        }

        Rect bounds = Rect.Transform(content, toParent);
        DpiScale dpi = VisualTreeHelper.GetDpi(adorned);
        int width = (int)Math.Ceiling(content.Width * dpi.DpiScaleX), height = (int)Math.Ceiling(content.Height * dpi.DpiScaleY);
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        // The element's content without its own opacity and transform (a visual brush of it).
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            var brush = new VisualBrush(element)
            {
                Viewbox = content,
                ViewboxUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.Fill,
            };
            dc.DrawRectangle(brush, null, new Rect(0, 0, content.Width, content.Height));
        }

        var snapshot = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        snapshot.Render(visual);
        snapshot.Freeze();

        var ghost = new MotionGhost(adorned, snapshot, bounds, element.Opacity);
        Image image = ghost._image;
        Motion.SetExitOnRemove(image, false);
        Motion.SetTransformOrigin(image, Motion.GetTransformOrigin(element));
        Motion.SetRespectReducedMotion(image, Motion.GetRespectReducedMotion(element));
        Motion.SetUseBitmapCache(image, Motion.GetUseBitmapCache(element));
        Motion.SetExit(image, exit);
        layer.Add(ghost);
        Playing++;
        MotionController.For(image).ExitAsync().ContinueWith(_ => layer.Dispatcher.BeginInvoke(new Action(() =>
        {
            layer.Remove(ghost);
            Playing--;
        })), System.Threading.Tasks.TaskScheduler.Default);
        return true;
    }
}
