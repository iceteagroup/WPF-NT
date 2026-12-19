// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Dependency property fields are named as in WPF (TintProperty).

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using MS.Internal.WpfNt.Imaging;

namespace WpfNt.Imaging
{
    /// <summary>
    /// SVG images in WPF NT (docs/SVG.md) and tinting of images.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SVG works like PNG wherever WPF makes a bitmap from a file, stream or URI (<c>&lt;Image Source="/Assets/save.svg"/&gt;</c>,
    /// <c>BitmapImage</c>, <c>BitmapFrame.Create</c>, <c>BitmapDecoder.Create</c>, <c>ImageBrush</c>, <c>Window.Icon</c>):
    /// the format is recognized by content (an <c>svg</c> root element, or gzip-compressed SVG), never by extension. The
    /// bitmap's <c>PixelWidth</c> and <c>PixelHeight</c> are the document's intrinsic size at 96 dpi, and the APIs that
    /// read pixels get a raster of that size; the renderer draws the document at the device resolution of each draw, so
    /// the image stays sharp when it is larger, on high-DPI screens and under transforms.
    /// </para>
    /// <para>
    /// Tinting: <see cref="TintProperty"/> (a brush; a <see cref="SolidColorBrush"/>'s colour and opacity are used) or
    /// <see cref="TintColorProperty"/> on an <see cref="Image"/> draws its image in one colour: every painted pixel takes
    /// the colour, its alpha scaled by the colour's alpha. <see cref="TintWithForegroundProperty"/> tints with the
    /// inherited foreground (<see cref="TextElement.ForegroundProperty"/>), so an icon in a button follows the button's
    /// foreground and its disabled look. <see cref="Tinted"/> makes a tinted image for any other use (an
    /// <see cref="ImageBrush"/>, a window icon). An SVG image stays vector-backed when tinted; a raster image is tinted
    /// pixel by pixel.
    /// </para>
    /// <code language="xaml">
    /// xmlns:nt="clr-namespace:WpfNt.Imaging;assembly=PresentationFramework"
    /// &lt;Image Source="/Assets/save.svg" Width="16" Height="16" nt:Svg.TintWithForeground="True" /&gt;
    /// &lt;Image Source="/Assets/save.svg" nt:Svg.TintColor="#0078D4" /&gt;
    /// &lt;Image Source="/Assets/save.svg" nt:Svg.Tint="{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}" /&gt;
    /// </code>
    /// </remarks>
    public static class Svg
    {
        /// <summary>
        /// Identifies the <c>Tint</c> attached property: a brush whose colour (with the brush's opacity) an
        /// <see cref="Image"/> draws its image in. Only a <see cref="SolidColorBrush"/> tints; null (the default) does not.
        /// Takes precedence over <see cref="TintColorProperty"/>.
        /// </summary>
        public static readonly DependencyProperty TintProperty = DependencyProperty.RegisterAttached(
            "Tint", typeof(Brush), typeof(Svg), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Identifies the <c>TintColor</c> attached property: the colour an <see cref="Image"/> draws its image in
        /// (as SDM's <c>SvgImage.TintColor</c>). The default, transparent, does not tint.
        /// </summary>
        public static readonly DependencyProperty TintColorProperty = DependencyProperty.RegisterAttached(
            "TintColor", typeof(Color), typeof(Svg), new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Identifies the <c>TintWithForeground</c> attached property: true binds <see cref="TintProperty"/> to the
        /// element's inherited foreground (<see cref="TextElement.ForegroundProperty"/>), so an icon follows the
        /// foreground of the control it is in (including its disabled and hover looks). False removes that binding.
        /// </summary>
        public static readonly DependencyProperty TintWithForegroundProperty = DependencyProperty.RegisterAttached(
            "TintWithForeground", typeof(bool), typeof(Svg), new FrameworkPropertyMetadata(false, OnTintWithForegroundChanged));

        /// <summary>Gets the tint brush of an element.</summary>
        /// <param name="element">The element (an <see cref="Image"/>).</param>
        /// <returns>The brush, or null.</returns>
        public static Brush GetTint(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (Brush)element.GetValue(TintProperty);
        }

        /// <summary>Sets the tint brush of an element.</summary>
        /// <param name="element">The element (an <see cref="Image"/>).</param>
        /// <param name="value">The brush, or null for no tint.</param>
        public static void SetTint(DependencyObject element, Brush value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(TintProperty, value);
        }

        /// <summary>Gets the tint colour of an element.</summary>
        /// <param name="element">The element (an <see cref="Image"/>).</param>
        /// <returns>The colour (transparent for none).</returns>
        public static Color GetTintColor(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (Color)element.GetValue(TintColorProperty);
        }

        /// <summary>Sets the tint colour of an element.</summary>
        /// <param name="element">The element (an <see cref="Image"/>).</param>
        /// <param name="value">The colour (transparent for none).</param>
        public static void SetTintColor(DependencyObject element, Color value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(TintColorProperty, value);
        }

        /// <summary>Gets whether an element is tinted with its foreground.</summary>
        /// <param name="element">The element (an <see cref="Image"/>).</param>
        /// <returns>True when tinted with the foreground.</returns>
        public static bool GetTintWithForeground(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(TintWithForegroundProperty);
        }

        /// <summary>Sets whether an element is tinted with its foreground.</summary>
        /// <param name="element">The element (an <see cref="Image"/>).</param>
        /// <param name="value">True to tint with the inherited foreground.</param>
        public static void SetTintWithForeground(DependencyObject element, bool value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(TintWithForegroundProperty, value);
        }

        /// <summary>Returns whether an image source is an SVG image.</summary>
        /// <param name="source">The image source.</param>
        /// <returns>True for a bitmap source made from an SVG or SVGZ document.</returns>
        public static bool IsSvg(ImageSource source) => SvgImageSources.IsSvg(source);

        /// <summary>
        /// Returns an image source tinted with a colour: every painted pixel takes the colour, its alpha scaled by the
        /// colour's alpha. An SVG image stays vector-backed; another bitmap is tinted pixel by pixel; other sources
        /// (drawing images, bitmaps still downloading) are returned unchanged. The result is frozen and cached per
        /// source and colour.
        /// </summary>
        /// <param name="source">The image source.</param>
        /// <param name="color">The colour.</param>
        /// <returns>The tinted image source.</returns>
        public static ImageSource Tinted(ImageSource source, Color color)
        {
            ArgumentNullException.ThrowIfNull(source);
            return SvgImageSources.Tinted(source, color);
        }

        /// <summary>Returns the image an element draws: its source, tinted when the element has a tint (Image.OnRender).</summary>
        internal static ImageSource ForRender(DependencyObject element, ImageSource source)
        {
            if (source is null)
            {
                return null;
            }

            Color? tint = null;
            Brush brush = GetTint(element);
            if (brush is SolidColorBrush solid)
            {
                Color c = solid.Color;
                tint = Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(solid.Opacity, 0, 1)), c.R, c.G, c.B);
            }
            else if (brush is null && GetTintColor(element) is { A: > 0 } color)
            {
                tint = color;
            }

            return tint is { } value ? SvgImageSources.Tinted(source, value) : source;
        }

        private static void OnTintWithForegroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
            {
                BindingOperations.SetBinding(d, TintProperty, new Binding
                {
                    Path = new PropertyPath(TextElement.ForegroundProperty),
                    RelativeSource = RelativeSource.Self,
                });
            }
            else if (BindingOperations.GetBindingExpression(d, TintProperty) is not null)
            {
                BindingOperations.ClearBinding(d, TintProperty);
            }
        }
    }
}
