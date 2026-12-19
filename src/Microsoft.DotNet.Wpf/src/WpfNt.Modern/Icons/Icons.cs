// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The base of the icons: an element of a fixed size (20 by default) drawn in <see cref="Foreground"/>, which it inherits
/// from the text around it (a button's foreground, a menu item's).
/// </summary>
public abstract class IconElement : FrameworkElement
{
    /// <summary>The icon's color (inherited, as text's).</summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(IconElement), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The default size of an icon without a width or height.</summary>
    public const double DefaultSize = 20;

    static IconElement()
    {
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(IconElement), new FrameworkPropertyMetadata(true));
    }

    /// <summary>Gets or sets the icon's color.</summary>
    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>The square the icon is drawn in (its size, centered).</summary>
    protected Rect IconBox
    {
        get
        {
            double size = Math.Min(RenderSize.Width, RenderSize.Height);
            return new Rect((RenderSize.Width - size) / 2, (RenderSize.Height - size) / 2, size, size);
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsNaN(Width) ? DefaultSize : Width;
        double h = double.IsNaN(Height) ? DefaultSize : Height;
        return new Size(Math.Min(w, availableSize.Width), Math.Min(h, availableSize.Height));
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Image);
}

/// <summary>An icon from a <see cref="Geometry"/>, scaled to the icon's size (aspect kept) and filled with <see cref="IconElement.Foreground"/>.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class PathIcon : IconElement
{
    /// <summary>The geometry.</summary>
    public static readonly DependencyProperty DataProperty = Shapes.Path.DataProperty.AddOwner(
        typeof(PathIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Gets or sets the geometry.</summary>
    public Geometry Data
    {
        get => (Geometry)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (Data is not { } geometry || geometry.Bounds.IsEmpty)
        {
            return;
        }

        Rect bounds = geometry.Bounds, box = IconBox;
        double scale = Math.Min(box.Width / Math.Max(bounds.Width, 1e-6), box.Height / Math.Max(bounds.Height, 1e-6));
        dc.PushTransform(new TranslateTransform(box.X + ((box.Width - (bounds.Width * scale)) / 2) - (bounds.X * scale), box.Y + ((box.Height - (bounds.Height * scale)) / 2) - (bounds.Y * scale)));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Foreground, null, geometry);
        dc.Pop();
        dc.Pop();
    }
}

/// <summary>An icon from a glyph of a font.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class FontIcon : IconElement
{
    /// <summary>The glyph (one or more characters).</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(FontIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The font (inherited, as text's).</summary>
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(FontIcon), new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The font size (NaN: the icon's size).</summary>
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(
        nameof(FontSize), typeof(double), typeof(FontIcon), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Gets or sets the glyph.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Gets or sets the font.</summary>
    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    /// <summary>Gets or sets the font size (NaN: the icon's size).</summary>
    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Glyph))
        {
            return;
        }

        Rect box = IconBox;
        var text = new FormattedText(Glyph, CultureInfo.CurrentUICulture, FlowDirection, new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            double.IsNaN(FontSize) ? box.Height : FontSize, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(box.X + ((box.Width - text.Width) / 2), box.Y + ((box.Height - text.Height) / 2)));
    }
}

/// <summary>
/// An icon from an image file: monochrome by default (its alpha is a mask filled with <see cref="IconElement.Foreground"/>,
/// so it follows the theme), or in its own colors (<see cref="ShowAsMonochrome"/> false).
/// </summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class BitmapIcon : IconElement
{
    /// <summary>The image's URI.</summary>
    public static readonly DependencyProperty UriSourceProperty = DependencyProperty.Register(
        nameof(UriSource), typeof(Uri), typeof(BitmapIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((BitmapIcon)d)._image = null));

    /// <summary>Whether the image is a mask filled with the foreground.</summary>
    public static readonly DependencyProperty ShowAsMonochromeProperty = DependencyProperty.Register(
        nameof(ShowAsMonochrome), typeof(bool), typeof(BitmapIcon), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    private ImageSource _image;

    /// <summary>Gets or sets the image's URI.</summary>
    public Uri UriSource
    {
        get => (Uri)GetValue(UriSourceProperty);
        set => SetValue(UriSourceProperty, value);
    }

    /// <summary>Gets or sets whether the image is a mask filled with the foreground.</summary>
    public bool ShowAsMonochrome
    {
        get => (bool)GetValue(ShowAsMonochromeProperty);
        set => SetValue(ShowAsMonochromeProperty, value);
    }

    /// <summary>The image (also for <see cref="ImageIcon"/>).</summary>
    protected virtual ImageSource Image => _image ??= UriSource is null ? null : new BitmapImage(UriSource);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc) => Draw(dc, Image, ShowAsMonochrome, Foreground, IconBox);

    internal static void Draw(DrawingContext dc, ImageSource image, bool monochrome, Brush foreground, Rect box)
    {
        if (image is null || image.Width <= 0 || image.Height <= 0)
        {
            return;
        }

        double scale = Math.Min(box.Width / image.Width, box.Height / image.Height);
        var rect = new Rect(box.X + ((box.Width - (image.Width * scale)) / 2), box.Y + ((box.Height - (image.Height * scale)) / 2), image.Width * scale, image.Height * scale);
        if (!monochrome)
        {
            dc.DrawImage(image, rect);
            return;
        }

        var mask = new ImageBrush(image) { Stretch = Stretch.Fill, Viewport = rect, ViewportUnits = BrushMappingMode.Absolute };
        mask.Freeze();
        dc.PushOpacityMask(mask);
        dc.DrawRectangle(foreground, null, rect);
        dc.Pop();
    }
}

/// <summary>An icon from an <see cref="ImageSource"/> (a bitmap, an SVG drawing), in its own colors unless <see cref="BitmapIcon.ShowAsMonochrome"/>.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class ImageIcon : BitmapIcon
{
    /// <summary>The image.</summary>
    public static readonly DependencyProperty SourceProperty = System.Windows.Controls.Image.SourceProperty.AddOwner(
        typeof(ImageIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    static ImageIcon()
    {
        ShowAsMonochromeProperty.OverrideMetadata(typeof(ImageIcon), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    }

    /// <summary>Gets or sets the image.</summary>
    public ImageSource Source
    {
        get => (ImageSource)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <inheritdoc />
    protected override ImageSource Image => Source ?? base.Image;
}

/// <summary>
/// An icon of the <see cref="Symbol"/> set: outline paths drawn in <see cref="IconElement.Foreground"/> (no icon font: the
/// same on every operating system).
/// </summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class SymbolIcon : IconElement
{
    /// <summary>The symbol.</summary>
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(
        nameof(Symbol), typeof(Symbol), typeof(SymbolIcon), new FrameworkPropertyMetadata(Symbol.None, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Initializes a new instance of the <see cref="SymbolIcon"/> class.</summary>
    public SymbolIcon()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SymbolIcon"/> class with a symbol.</summary>
    public SymbolIcon(Symbol symbol) => Symbol = symbol;

    /// <summary>Gets or sets the symbol.</summary>
    public Symbol Symbol
    {
        get => (Symbol)GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    /// <summary>The geometry of a symbol in a 24 by 24 box (stroked, 1.75 wide; null for <see cref="Symbol.None"/>).</summary>
    public static Geometry GetGeometry(Symbol symbol) => Symbols.Geometry(symbol);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (Symbols.Geometry(Symbol) is not { } geometry)
        {
            return;
        }

        Rect box = IconBox;
        double scale = box.Width / 24;
        var pen = new Pen(Foreground, 1.75) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new TranslateTransform(box.X, box.Y));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Symbols.IsFilled(Symbol) ? Foreground : null, pen, geometry);
        dc.Pop();
        dc.Pop();
    }
}
