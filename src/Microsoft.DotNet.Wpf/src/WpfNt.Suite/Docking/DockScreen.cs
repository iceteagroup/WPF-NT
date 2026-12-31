// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using WpfNt.Platform;

namespace System.Windows.Controls.Suite;

/// <summary>Places on the screen, in the units of <see cref="Window.Left"/>.</summary>
internal static class DockScreen
{
    /// <summary>A point of an element on the screen.</summary>
    internal static Point ToScreen(Visual element, Point p)
    {
        Point device = element.PointToScreen(p);
        return PresentationSource.FromVisual(element)?.CompositionTarget?.TransformFromDevice.Transform(device) ?? device;
    }

    /// <summary>The bounds of an element on the screen, or null when it is on none.</summary>
    internal static Rect? BoundsOf(FrameworkElement element)
    {
        if (PresentationSource.FromVisual(element) is null || element.ActualWidth <= 0)
        {
            return null;
        }

        return new Rect(ToScreen(element, new Point(0, 0)), ToScreen(element, new Point(element.ActualWidth, element.ActualHeight)));
    }

    /// <summary>Bounds of a window that the user can reach: monitors go away between two runs.</summary>
    internal static Rect OnScreen(Rect bounds)
    {
        double width = Math.Max(120, bounds.Width), height = Math.Max(80, bounds.Height);
        bounds = new Rect(bounds.X, bounds.Y, width, height);
        Rect caption = new(bounds.X + 24, bounds.Y, Math.Max(1, bounds.Width - 48), 24);
        List<Rect> areas = WorkAreas();
        foreach (Rect area in areas)
        {
            Rect seen = Rect.Intersect(area, caption);
            if (!seen.IsEmpty && seen.Width >= Math.Min(60, caption.Width) && seen.Height >= 16)
            {
                return bounds;
            }
        }

        // The screen that is nearest.
        Point middle = new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        Rect nearest = areas.MinBy(a => (new Point(Math.Clamp(middle.X, a.X, a.Right), Math.Clamp(middle.Y, a.Y, a.Bottom)) - middle).LengthSquared);
        width = Math.Min(bounds.Width, nearest.Width);
        height = Math.Min(bounds.Height, nearest.Height);
        return new Rect(Math.Clamp(bounds.X, nearest.X, nearest.Right - width), Math.Clamp(bounds.Y, nearest.Y, nearest.Bottom - height), width, height);
    }

    /// <summary>What can be used of the screen that has the most of these bounds, or is nearest.</summary>
    internal static Rect AreaOf(Rect bounds)
    {
        List<Rect> areas = WorkAreas();
        Rect best = areas.MaxBy(a => Rect.Intersect(a, bounds) is { IsEmpty: false } seen ? seen.Width * seen.Height : 0);
        if (best.IntersectsWith(bounds))
        {
            return best;
        }

        Point middle = new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        return areas.MinBy(a => (new Point(Math.Clamp(middle.X, a.X, a.Right), Math.Clamp(middle.Y, a.Y, a.Bottom)) - middle).LengthSquared);
    }

    private static List<Rect> WorkAreas()
    {
        List<Rect> areas = [];
        foreach (Screen screen in PlatformServices.Current.Screens.All)
        {
            double scale = screen.Scale > 0 ? screen.Scale : 1;
            PixelRect area = screen.WorkArea;
            if (area.Width > 0 && area.Height > 0)
            {
                areas.Add(new Rect(area.X / scale, area.Y / scale, area.Width / scale, area.Height / scale));
            }
        }

        if (areas.Count == 0)
        {
            areas.Add(SystemParameters.WorkArea);
        }

        return areas;
    }
}
