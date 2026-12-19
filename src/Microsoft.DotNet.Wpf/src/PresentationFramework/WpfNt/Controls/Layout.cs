// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfNt.Windows.Controls
{
    /// <summary>
    /// Opt-in layout additions for WPF's own panels: spacing between children, padding inside a panel, the rows and
    /// columns of a <see cref="Grid"/> as one string, and clipping a <see cref="Border"/>'s content to its rounded
    /// corners. Mapped to <c>urn:wpf-nt:modern</c> (prefix <c>m</c>) with the modern controls.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>&lt;StackPanel m:Layout.Spacing="8" m:Layout.Padding="16"&gt;</c>,
    /// <c>&lt;Grid m:Layout.Rows="Auto,*,48" m:Layout.Columns="*,2*" m:Layout.RowSpacing="8" m:Layout.ColumnSpacing="12"&gt;</c>,
    /// <c>&lt;Border CornerRadius="12" m:Layout.ClipToCornerRadius="True"&gt;</c>.
    /// </para>
    /// <para>
    /// Unset, every panel lays out exactly as in WPF: the panels read these values only to add spacing and padding,
    /// which are zero by default (the layout results are compared with the unchanged panels by
    /// <c>tests/WPF-NT/Modern/Core/LayoutTests.cs</c>). Collapsed children take no space and no spacing.
    /// </para>
    /// <list type="table">
    /// <listheader><term>Property</term><description>Panels</description></listheader>
    /// <item><term><see cref="SpacingProperty"/></term><description><see cref="StackPanel"/> (between children), <see cref="WrapPanel"/> (between items of a line), <see cref="DockPanel"/> (between each docked child and the rest), <see cref="UniformGrid"/> (between cells, both ways)</description></item>
    /// <item><term><see cref="LineSpacingProperty"/></term><description><see cref="WrapPanel"/> (between lines)</description></item>
    /// <item><term><see cref="RowSpacingProperty"/>, <see cref="ColumnSpacingProperty"/></term><description><see cref="Grid"/> (between rows, between columns; spanning cells include the gaps they span)</description></item>
    /// <item><term><see cref="PaddingProperty"/></term><description><see cref="StackPanel"/>, <see cref="WrapPanel"/>, <see cref="DockPanel"/>, <see cref="UniformGrid"/>, <see cref="Grid"/> (the background still fills the whole panel)</description></item>
    /// <item><term><see cref="RowsProperty"/>, <see cref="ColumnsProperty"/></term><description><see cref="Grid"/>: replace its row and column definitions</description></item>
    /// <item><term><see cref="ClipToCornerRadiusProperty"/></term><description><see cref="Border"/>: clips it (its child included) to its rounded outline</description></item>
    /// </list>
    /// </remarks>
    public static class Layout
    {
        /// <summary>The gap between children (see the remarks for each panel).</summary>
        public static readonly DependencyProperty SpacingProperty = DependencyProperty.RegisterAttached(
            "Spacing", typeof(double), typeof(Layout),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure), IsValidSpacing);

        /// <summary>The gap between the lines of a <see cref="WrapPanel"/>.</summary>
        public static readonly DependencyProperty LineSpacingProperty = DependencyProperty.RegisterAttached(
            "LineSpacing", typeof(double), typeof(Layout),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure), IsValidSpacing);

        /// <summary>The gap between the rows of a <see cref="Grid"/>.</summary>
        public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.RegisterAttached(
            "RowSpacing", typeof(double), typeof(Layout),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure), IsValidSpacing);

        /// <summary>The gap between the columns of a <see cref="Grid"/>.</summary>
        public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.RegisterAttached(
            "ColumnSpacing", typeof(double), typeof(Layout),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure), IsValidSpacing);

        /// <summary>The space between a panel's edges and its children.</summary>
        public static readonly DependencyProperty PaddingProperty = DependencyProperty.RegisterAttached(
            "Padding", typeof(Thickness), typeof(Layout),
            new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure), IsValidPadding);

        /// <summary>A <see cref="Grid"/>'s row heights as one string: <c>"Auto,*,48"</c> (the <see cref="GridLength"/> syntax, comma separated).</summary>
        public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached(
            "Rows", typeof(string), typeof(Layout), new FrameworkPropertyMetadata(null, OnRowsChanged));

        /// <summary>A <see cref="Grid"/>'s column widths as one string: <c>"*,2*,Auto"</c>.</summary>
        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.RegisterAttached(
            "Columns", typeof(string), typeof(Layout), new FrameworkPropertyMetadata(null, OnColumnsChanged));

        /// <summary>Whether a <see cref="Border"/> clips itself and its child to its rounded outline (<see cref="Border.CornerRadius"/>).</summary>
        public static readonly DependencyProperty ClipToCornerRadiusProperty = DependencyProperty.RegisterAttached(
            "ClipToCornerRadius", typeof(bool), typeof(Layout),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Gets <see cref="SpacingProperty"/>.</summary>
        public static double GetSpacing(DependencyObject element) => (double)Checked(element).GetValue(SpacingProperty);

        /// <summary>Sets <see cref="SpacingProperty"/>.</summary>
        public static void SetSpacing(DependencyObject element, double value) => Checked(element).SetValue(SpacingProperty, value);

        /// <summary>Gets <see cref="LineSpacingProperty"/>.</summary>
        public static double GetLineSpacing(DependencyObject element) => (double)Checked(element).GetValue(LineSpacingProperty);

        /// <summary>Sets <see cref="LineSpacingProperty"/>.</summary>
        public static void SetLineSpacing(DependencyObject element, double value) => Checked(element).SetValue(LineSpacingProperty, value);

        /// <summary>Gets <see cref="RowSpacingProperty"/>.</summary>
        public static double GetRowSpacing(DependencyObject element) => (double)Checked(element).GetValue(RowSpacingProperty);

        /// <summary>Sets <see cref="RowSpacingProperty"/>.</summary>
        public static void SetRowSpacing(DependencyObject element, double value) => Checked(element).SetValue(RowSpacingProperty, value);

        /// <summary>Gets <see cref="ColumnSpacingProperty"/>.</summary>
        public static double GetColumnSpacing(DependencyObject element) => (double)Checked(element).GetValue(ColumnSpacingProperty);

        /// <summary>Sets <see cref="ColumnSpacingProperty"/>.</summary>
        public static void SetColumnSpacing(DependencyObject element, double value) => Checked(element).SetValue(ColumnSpacingProperty, value);

        /// <summary>Gets <see cref="PaddingProperty"/>.</summary>
        public static Thickness GetPadding(DependencyObject element) => (Thickness)Checked(element).GetValue(PaddingProperty);

        /// <summary>Sets <see cref="PaddingProperty"/>.</summary>
        public static void SetPadding(DependencyObject element, Thickness value) => Checked(element).SetValue(PaddingProperty, value);

        /// <summary>Gets <see cref="RowsProperty"/>.</summary>
        public static string GetRows(DependencyObject element) => (string)Checked(element).GetValue(RowsProperty);

        /// <summary>Sets <see cref="RowsProperty"/>.</summary>
        public static void SetRows(DependencyObject element, string value) => Checked(element).SetValue(RowsProperty, value);

        /// <summary>Gets <see cref="ColumnsProperty"/>.</summary>
        public static string GetColumns(DependencyObject element) => (string)Checked(element).GetValue(ColumnsProperty);

        /// <summary>Sets <see cref="ColumnsProperty"/>.</summary>
        public static void SetColumns(DependencyObject element, string value) => Checked(element).SetValue(ColumnsProperty, value);

        /// <summary>Gets <see cref="ClipToCornerRadiusProperty"/>.</summary>
        public static bool GetClipToCornerRadius(DependencyObject element) => (bool)Checked(element).GetValue(ClipToCornerRadiusProperty);

        /// <summary>Sets <see cref="ClipToCornerRadiusProperty"/>.</summary>
        public static void SetClipToCornerRadius(DependencyObject element, bool value) => Checked(element).SetValue(ClipToCornerRadiusProperty, value);

        /// <summary>
        /// Parses a comma-separated list of <see cref="GridLength"/>s (<c>"Auto,*,2*,48"</c>), invariant culture.
        /// </summary>
        public static GridLength[] ParseLengths(string lengths)
        {
            if (string.IsNullOrWhiteSpace(lengths))
            {
                return Array.Empty<GridLength>();
            }

            var converter = new GridLengthConverter();
            string[] parts = lengths.Split(',');
            var result = new GridLength[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                result[i] = (GridLength)converter.ConvertFromString(null, CultureInfo.InvariantCulture, part);
            }

            return result;
        }

        private static DependencyObject Checked(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return element;
        }

        private static bool IsValidSpacing(object value) => value is double d && !double.IsNaN(d) && !double.IsInfinity(d) && d >= 0;

        private static bool IsValidPadding(object value) =>
            value is Thickness t && IsValidSpacing(t.Left) && IsValidSpacing(t.Top) && IsValidSpacing(t.Right) && IsValidSpacing(t.Bottom);

        private static void OnRowsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Grid grid)
            {
                grid.RowDefinitions.Clear();
                foreach (GridLength length in ParseLengths((string)e.NewValue))
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = length });
                }
            }
        }

        private static void OnColumnsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Grid grid)
            {
                grid.ColumnDefinitions.Clear();
                foreach (GridLength length in ParseLengths((string)e.NewValue))
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length });
                }
            }
        }

        // ---- For the panels (internal) -------------------------------------------------------------------------------

        /// <summary>A size less the padding (never negative; infinity stays infinity).</summary>
        internal static Size Deflate(Size size, Thickness padding) => new Size(
            Math.Max(0.0, size.Width - padding.Left - padding.Right),
            Math.Max(0.0, size.Height - padding.Top - padding.Bottom));

        /// <summary>A desired size plus the padding.</summary>
        internal static Size Inflate(Size size, Thickness padding) => new Size(
            size.Width + padding.Left + padding.Right,
            size.Height + padding.Top + padding.Bottom);

        /// <summary>A child's rectangle moved by the padding's top-left corner.</summary>
        internal static Rect Offset(Rect rect, Thickness padding)
        {
            rect.X += padding.Left;
            rect.Y += padding.Top;
            return rect;
        }

        /// <summary>The rounded outline a <see cref="Border"/> with <see cref="ClipToCornerRadiusProperty"/> clips to.</summary>
        internal static Geometry CornerClip(Size size, CornerRadius radius)
        {
            var rect = new Rect(size);
            if (radius.TopLeft == radius.TopRight && radius.TopLeft == radius.BottomRight && radius.TopLeft == radius.BottomLeft)
            {
                double r = Math.Min(radius.TopLeft, Math.Min(size.Width, size.Height) / 2);
                var uniform = new RectangleGeometry(rect, r, r);
                uniform.Freeze();
                return uniform;
            }

            double max = Math.Min(size.Width, size.Height) / 2;
            double tl = Math.Min(radius.TopLeft, max), tr = Math.Min(radius.TopRight, max);
            double br = Math.Min(radius.BottomRight, max), bl = Math.Min(radius.BottomLeft, max);
            var geometry = new StreamGeometry();
            using (StreamGeometryContext c = geometry.Open())
            {
                c.BeginFigure(new Point(tl, 0), true, true);
                c.LineTo(new Point(size.Width - tr, 0), false, false);
                c.ArcTo(new Point(size.Width, tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(new Point(size.Width, size.Height - br), false, false);
                c.ArcTo(new Point(size.Width - br, size.Height), new Size(br, br), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(new Point(bl, size.Height), false, false);
                c.ArcTo(new Point(0, size.Height - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(new Point(0, tl), false, false);
                c.ArcTo(new Point(tl, 0), new Size(tl, tl), 0, false, SweepDirection.Clockwise, false, false);
            }

            geometry.Freeze();
            return geometry;
        }
    }
}
