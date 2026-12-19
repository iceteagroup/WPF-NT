// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>Helpers of the Grid group tests.</summary>
public abstract class GridTest : ModernTest
{
    /// <summary>
    /// Hosts <paramref name="content"/> and waits for its first frame: the first frame of a window with a DataGrid can
    /// take longer than the harness' DoEvents settles (it stops when the frame count is stable, even at 0).
    /// </summary>
    protected HeadlessWindow HostGrid(FrameworkElement content, double width, double height, bool dark = false, Thickness? padding = null)
    {
        HeadlessWindow window = Host(content, width, height, dark, padding);
        WaitForFrame(window, 0);

        // The column widths of a new DataGrid may be fixed up after the first frame (GridLayoutFix).
        DoEvents(100);
        return window;
    }

    /// <summary>Processes work until the window presented a frame after <paramref name="frames"/> (or a timeout).</summary>
    protected static void WaitForFrame(HeadlessWindow window, int frames)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        DoEvents();
        while (window.FrameCount <= frames && watch.ElapsedMilliseconds < 3000)
        {
            Thread.Sleep(5);
            DoEvents();
        }
    }

    /// <summary>Waits for the next frame after a visual change.</summary>
    protected static void NextFrame(HeadlessWindow window) => WaitForFrame(window, window.FrameCount);

    /// <summary>The first element of a type (matching a condition) in the visual tree below <paramref name="root"/>.</summary>
    internal static T Find<T>(DependencyObject root, Func<T, bool> match = null) where T : DependencyObject
    {
        if (root is T t && (match is null || match(t)))
        {
            return t;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            T found = Find(VisualTreeHelper.GetChild(root, i), match);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>All the elements of a type in the visual tree below <paramref name="root"/>.</summary>
    internal static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new List<T>();
        Collect(root, list);
        return list;

        static void Collect(DependencyObject node, List<T> list)
        {
            if (node is T t)
            {
                list.Add(t);
            }

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                Collect(VisualTreeHelper.GetChild(node, i), list);
            }
        }
    }

    /// <summary>Counts the pixels of an area of the last frame close to a color.</summary>
    protected static int CountNear(HeadlessWindow window, Rect area, Color color, int tolerance = 24)
    {
        (byte[] p, int w, int h) = window.GetFrame().Value;
        int count = 0;
        for (int y = Math.Max(0, (int)area.Top); y < Math.Min(h, (int)area.Bottom); y++)
        {
            for (int x = Math.Max(0, (int)area.Left); x < Math.Min(w, (int)area.Right); x++)
            {
                int i = ((y * w) + x) * 4;
                int a = p[i + 3];
                if (a == 0)
                {
                    continue;
                }

                int r = p[i + 2] * 255 / a, g = p[i + 1] * 255 / a, b = p[i] * 255 / a;
                if (Math.Abs(r - color.R) <= tolerance && Math.Abs(g - color.G) <= tolerance && Math.Abs(b - color.B) <= tolerance)
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>The bounds of an element in the client coordinates of its window.</summary>
    protected static Rect BoundsOf(FrameworkElement element) => new(PointIn(element, default), new Size(element.ActualWidth, element.ActualHeight));

    protected static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
