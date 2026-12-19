// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace System.Windows.Controls.Modern;

/// <summary>Values of the bound item and conversions (GridVisualData of Wisej).</summary>
internal static class GridVisualData
{
    private static readonly ConcurrentDictionary<(Type, string), PropertyDescriptor> s_properties = new();

    /// <summary>The value of a property path ("Customer.City") of an item (properties, ICustomTypeDescriptor, dictionaries).</summary>
    internal static object Member(object item, string path)
    {
        if (item is null || string.IsNullOrEmpty(path))
        {
            return null;
        }

        object value = item;
        foreach (string part in path.Split('.'))
        {
            if (value is null || value == DBNull.Value)
            {
                return null;
            }

            if (value is IDictionary dictionary)
            {
                value = dictionary.Contains(part) ? dictionary[part] : null;
                continue;
            }

            PropertyDescriptor property = value is ICustomTypeDescriptor
                ? System.Windows.Controls.Modern.DataMembers.Of(value).Find(part, true)
                : s_properties.GetOrAdd((value.GetType(), part), static key => DataMembers.OfType(key.Item1).Find(key.Item2, true));
            value = property?.GetValue(value);
        }

        return value == DBNull.Value ? null : value;
    }

    internal static string Text(object value) => value is null ? "" : Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";

    internal static double Number(object value, double fallback = 0)
    {
        try
        {
            double n = value is null || value == DBNull.Value ? fallback : Convert.ToDouble(value, CultureInfo.CurrentCulture);
            return double.IsFinite(n) ? n : fallback;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return fallback;
        }
    }

    /// <summary>A tone enum from a value of that enum, of another tone enum (by name) or a name.</summary>
    internal static T Tone<T>(object value, T fallback) where T : struct, Enum
    {
        if (value is T typed && Enum.IsDefined(typed))
        {
            return typed;
        }

        return value is not null && Enum.TryParse(Text(value), true, out T parsed) && Enum.IsDefined(parsed) ? parsed : fallback;
    }

    internal static void ValidateEnum<T>(T value) where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new InvalidEnumArgumentException(nameof(value), Convert.ToInt32(value, CultureInfo.InvariantCulture), typeof(T));
        }
    }

    /// <summary>The display text of a cell value: the binding's StringFormat (if any) or the current culture.</summary>
    internal static string Format(object value, string format)
    {
        if (value is null || value == DBNull.Value || (value is IEnumerable && value is not string))
        {
            return "";
        }

        if (!string.IsNullOrEmpty(format))
        {
            try
            {
                return format.Contains('{', StringComparison.Ordinal)
                    ? string.Format(CultureInfo.CurrentCulture, format, value)
                    : value is IFormattable f ? f.ToString(format, CultureInfo.CurrentCulture) : Text(value);
            }
            catch (FormatException)
            {
            }
        }

        return Text(value);
    }
}

/// <summary>Colors, fonts and primitives of the visual cells (DataGridViewVisualCell.mixin.theme).</summary>
internal static class GridVisualPaint
{
    private static FontFamily s_mono;

    internal static Color Neutral(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Neutral", "#8390A8", "#9AA4B5");

    internal static Color Primary(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Primary", "#4F46E5", "#8B85FF");

    internal static Color Success(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Success", "#00AD62", "#34C98A");

    internal static Color Warning(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Warning", "#F48B22", "#F7A55A");

    internal static Color Danger(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Danger", "#EF3340", "#FF6B76");

    internal static Color Border(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Border", "#DFE4EF", "#3A3F4E");

    internal static Color Track(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Track", "#E3E7EF", "#3A3F4E");

    internal static Color TextColor(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.Text", "#14213A", "#E6E9F0");

    internal static Color ActionBack(DependencyObject e) => ModernTheme.Get(e, "DataGridViewVisualCell.ActionBack", "#FFFFFF", "#252935");

    /// <summary>The color of a tone name (Neutral, Primary, Success, Warning, Danger).</summary>
    internal static Color Tone(DependencyObject e, string tone) => tone switch
    {
        "Primary" => Primary(e),
        "Success" => Success(e),
        "Warning" => Warning(e),
        "Danger" => Danger(e),
        _ => Neutral(e),
    };

    /// <summary>The soft background of a tone (chips).</summary>
    internal static Color Soft(DependencyObject e, string tone) => tone switch
    {
        "Primary" => ModernTheme.Get(e, "DataGridViewVisualCell.SoftPrimary", "#EEEDFF", "#2D2A5A"),
        "Success" => ModernTheme.Get(e, "DataGridViewVisualCell.SoftSuccess", "#E0F5EB", "#163D2D"),
        "Warning" => ModernTheme.Get(e, "DataGridViewVisualCell.SoftWarning", "#FFF1DF", "#45301A"),
        "Danger" => ModernTheme.Get(e, "DataGridViewVisualCell.SoftDanger", "#FFE6EA", "#4A1F26"),
        _ => ModernTheme.Get(e, "DataGridViewVisualCell.SoftNeutral", "#EEF0F5", "#2E3340"),
    };

    private static readonly (string Back, string Fore, string DarkBack, string DarkFore)[] s_avatarColors =
    [
        ("#DCE3FF", "#4F46E5", "#2D2A5A", "#B5B1FF"),
        ("#D6F3EF", "#007D82", "#163B3A", "#5FD3CB"),
        ("#FFF0D9", "#AF6000", "#45301A", "#F7B76A"),
        ("#F6DEF1", "#A13182", "#40213A", "#E68CCB"),
        ("#E8ECF4", "#5D697D", "#2E3340", "#B3BCCB"),
    ];

    /// <summary>The background and text colors of an avatar color index (0-4).</summary>
    internal static (Color Back, Color Fore) Avatar(DependencyObject e, int index)
    {
        index = Math.Clamp(index, 0, s_avatarColors.Length - 1);
        var c = s_avatarColors[index];
        return (ModernTheme.Get(e, "DataGridViewVisualCell.Avatar" + index + "Back", c.Back, c.DarkBack),
            ModernTheme.Get(e, "DataGridViewVisualCell.Avatar" + index + "Fore", c.Fore, c.DarkFore));
    }

    /// <summary>The monospace family of the captions ("Consolas, monospace" in the mixin).</summary>
    internal static FontFamily Mono => s_mono ??= new FontFamily("Consolas, Liberation Mono, DejaVu Sans Mono, Courier New");

    /// <summary>
    /// The second-line font ("newcontrols-grid-detail"): the resources "DataGridViewVisualCell.DetailFontFamily"
    /// (a FontFamily) and "DataGridViewVisualCell.DetailFontSize" (a double), or 11 px monospace.
    /// </summary>
    internal static (Typeface Typeface, double Size) Detail(FrameworkElement e) =>
        (new Typeface(e.TryFindResource("DataGridViewVisualCell.DetailFontFamily") as FontFamily ?? Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
         e.TryFindResource("DataGridViewVisualCell.DetailFontSize") is double size && size > 0 ? size : 11);

    /// <summary>
    /// The chip font ("newcontrols-grid-chip"): the resources "DataGridViewVisualCell.ChipFontFamily" and
    /// "DataGridViewVisualCell.ChipFontSize", or the cell font at 12 px.
    /// </summary>
    internal static (Typeface Typeface, double Size) Chip(Control e) =>
        (new Typeface(e.TryFindResource("DataGridViewVisualCell.ChipFontFamily") as FontFamily ?? e.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
         e.TryFindResource("DataGridViewVisualCell.ChipFontSize") is double size && size > 0 ? size : 12);

    /// <summary>The height of a line of text.</summary>
    internal static double LineHeight(Visual visual, Typeface typeface, double size) => ModernDraw.Measure(visual, "Ag", typeface, size).Height;

    /// <summary>The width of a line of text.</summary>
    internal static double Width(Visual visual, string text, Typeface typeface, double size) =>
        string.IsNullOrEmpty(text) ? 0 : ModernDraw.Measure(visual, text, typeface, size).Width;

    /// <summary>Draws one line of text (ellipsized) vertically centered in <paramref name="bounds"/>.</summary>
    internal static void Text(DrawingContext dc, Visual visual, string text, Typeface typeface, double size, Color color, Rect bounds, bool center = false)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0)
        {
            return;
        }

        ModernDraw.TextLine(dc, visual, text, typeface, size, ModernTheme.Brush(color), bounds, center ? TextAlignment.Center : TextAlignment.Left);
    }

    /// <summary>A text line with a detail line below it ("stack": gap 3), vertically centered in <paramref name="bounds"/>.</summary>
    internal static void Stack(DrawingContext dc, Visual visual, Rect bounds, string text, Typeface typeface, double size, Color color, string detail, Typeface detailTypeface, double detailSize, Color detailColor)
    {
        double h1 = LineHeight(visual, typeface, size);
        double h2 = string.IsNullOrEmpty(detail) ? 0 : LineHeight(visual, detailTypeface, detailSize);
        double total = h1 + (h2 > 0 ? 3 + h2 : 0);
        double y = Math.Round(bounds.Y + ((bounds.Height - total) / 2));
        Text(dc, visual, text, typeface, size, color, new Rect(bounds.X, y, Math.Max(0, bounds.Width), h1));
        if (h2 > 0)
        {
            Text(dc, visual, detail, detailTypeface, detailSize, detailColor, new Rect(bounds.X, y + h1 + 3, Math.Max(0, bounds.Width), h2));
        }
    }

    /// <summary>The size of a stack (text + detail).</summary>
    internal static Size StackSize(Visual visual, string text, Typeface typeface, double size, string detail, Typeface detailTypeface, double detailSize)
    {
        double h1 = LineHeight(visual, typeface, size);
        double h2 = string.IsNullOrEmpty(detail) ? 0 : LineHeight(visual, detailTypeface, detailSize);
        return new Size(
            Math.Max(Width(visual, text, typeface, size), Width(visual, detail, detailTypeface, detailSize)),
            h1 + (h2 > 0 ? 3 + h2 : 0));
    }

    private static readonly ConcurrentDictionary<string, object> s_icons = new(StringComparer.Ordinal);

    /// <summary>
    /// Resolves an icon: path data in a 24x24 box ("M14 3h7v7…", stroked with the text color like the gallery's
    /// SVG icons) as a <see cref="Geometry"/>, an SVG document (<c>data:image/svg+xml</c>, <c>.svg</c> file or markup)
    /// as a <see cref="VisualSvgIcon"/> (<c>currentColor</c> is the text color), an image URI or file as an
    /// <see cref="ImageSource"/>, else null.
    /// </summary>
    internal static object Icon(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        return s_icons.GetOrAdd(source, static s =>
        {
            string text = s.Trim();
            if (text.Length > 1 && (text[0] is 'M' or 'm') && (char.IsDigit(text[1]) || text[1] is ' ' or '-' or '.'))
            {
                try
                {
                    Geometry g = Geometry.Parse(text);
                    g.Freeze();
                    return g;
                }
                catch (FormatException)
                {
                }
            }

            if (VisualSvgIcon.IsSvg(text) && VisualSvgIcon.Resolve(text) is { } svg)
            {
                return svg;
            }

            try
            {
                if (Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out Uri uri) && (!uri.IsAbsoluteUri || uri.Scheme is "pack" or "file" or "http" or "https" || File.Exists(text)))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.UriSource = File.Exists(text) ? new Uri(Path.GetFullPath(text)) : uri;
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
            }

            return s_none;
        }) is var icon && icon == s_none ? null : icon;
    }

    private static readonly object s_none = new();

    /// <summary>Draws an icon from <see cref="Icon"/> in <paramref name="bounds"/>.</summary>
    internal static void DrawIcon(DrawingContext dc, object icon, Rect bounds, Color color, Visual visual = null)
    {
        // Icons are not mirrored in right-to-left cells.
        bool unmirrored = ModernDraw.PushUnmirror(dc, visual, bounds);
        DrawIconCore(dc, icon, bounds, color);
        if (unmirrored)
        {
            dc.Pop();
        }
    }

    private static void DrawIconCore(DrawingContext dc, object icon, Rect bounds, Color color)
    {
        if (icon is Geometry geometry)
        {
            double scale = Math.Min(bounds.Width, bounds.Height) / 24;
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, bounds.X, bounds.Y));
            dc.DrawGeometry(null, ModernDraw.Pen(ModernTheme.Brush(color), 1.8 / 1, PenLineCap.Round), geometry);
            dc.Pop();
        }
        else if (icon is VisualSvgIcon svg)
        {
            svg.Draw(dc, bounds, color);
        }
        else if (icon is ImageSource image)
        {
            dc.DrawImage(image, bounds);
        }
    }

    /// <summary>An icon from <see cref="Icon"/> as an image (menus): bitmaps as they are, SVG and path data as vector drawings.</summary>
    internal static ImageSource IconImage(object icon, Color color)
    {
        switch (icon)
        {
            case ImageSource image:
                return image;
            case VisualSvgIcon svg:
                return svg.ToImageSource(color);
            case Geometry geometry:
            {
                var group = new DrawingGroup();
                group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
                group.Children.Add(new GeometryDrawing(null, ModernDraw.Pen(ModernTheme.Brush(color), 1.8, PenLineCap.Round), geometry));
                var drawing = new DrawingImage(group);
                drawing.Freeze();
                return drawing;
            }

            default:
                return null;
        }
    }

    /// <summary>The image of an avatar: an ImageSource, or a URI/path string.</summary>
    internal static ImageSource Image(object source) => source as ImageSource ?? (source is string s ? Icon(s) as ImageSource : null);
}

/// <summary>
/// Safety net for a former WPF NT layout ordering difference: the platform presentation source laid out a new window
/// with a direct Measure/Arrange (no UpdateLayout), so ScrollViewer.ViewportWidth was still 0 when the DataGrid computed
/// its column widths, and the star columns of a DataGrid shown in a new window kept their minimum widths. The source now
/// completes the layout pass (PlatformPresentationSource.UpdateLayout), so this normally finds nothing to fix; if the
/// star columns did not get the free space, the widths are reassigned (which recomputes them against the real
/// viewport). Applied to the grids that host the modern columns.
/// </summary>
internal static class GridLayoutFix
{
    private static readonly ConditionalWeakTable<DataGrid, object> s_grids = new();

    internal static void Ensure(DataGrid grid)
    {
        if (grid is null || s_grids.TryGetValue(grid, out _))
        {
            return;
        }

        s_grids.Add(grid, null);
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Fix(grid)));
    }

    /// <summary>Recomputes the column widths when the star columns did not get the free space.</summary>
    internal static bool Fix(DataGrid grid)
    {
        var columns = grid.Columns.Where(c => c.Visibility == Visibility.Visible).ToList();
        if (!columns.Any(c => c.Width.IsStar))
        {
            return false;
        }

        ScrollViewer viewer = FindScrollViewer(grid);
        if (viewer is null || viewer.ViewportWidth <= 0)
        {
            return false;
        }

        double used = columns.Sum(c => c.ActualWidth);
        if (used >= viewer.ViewportWidth - grid.RowHeaderActualWidth - 2)
        {
            return false;
        }

        foreach (DataGridColumn column in columns.Where(c => !c.Width.IsStar).Concat(columns.Where(c => c.Width.IsStar)))
        {
            DataGridLength w = column.Width;
            column.Width = new DataGridLength(w.Value, w.UnitType);
        }

        return true;
    }

    private static ScrollViewer FindScrollViewer(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }

            if (FindScrollViewer(child) is ScrollViewer found)
            {
                return found;
            }
        }

        return null;
    }
}
