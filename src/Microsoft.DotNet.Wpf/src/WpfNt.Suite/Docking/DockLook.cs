// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  The colors of the docking controls: made from the text color, the background and the accent of the theme in use, with a
///  resource key each ("Dock.Back"...) so that a theme or an application can set them.
/// </summary>
internal sealed record DockPalette(Color Back, Color Content, Color Text, Color DimText, Color Border, Color Caption, Color ActiveCaption, Color Hot, Color Preview, Color Accent, Color AccentText)
{
    internal static readonly string[] Keys = ["Dock.Back", "Dock.Content", "Dock.Text", "Dock.DimText", "Dock.Border", "Dock.Caption", "Dock.ActiveCaption", "Dock.Hot", "Dock.Preview", "Dock.Accent"];

    internal static readonly DockPalette Default = Make(null, Colors.White, Colors.Black, Color.FromRgb(0x00, 0x78, 0xD4), highContrast: false);

    /// <summary>The palette in use, inherited from the workspace, also into its floating windows.</summary>
    internal static readonly DependencyProperty CurrentProperty = DependencyProperty.RegisterAttached("Current", typeof(DockPalette), typeof(DockPalette),
        new FrameworkPropertyMetadata(Default, FrameworkPropertyMetadataOptions.Inherits));

    internal static DockPalette Of(DependencyObject element) => (DockPalette)element.GetValue(CurrentProperty);

    /// <param name="own">The color that is set for a key, or null.</param>
    /// <param name="back">The background of the window.</param>
    /// <param name="text">Its text.</param>
    /// <param name="accent">The accent of the theme.</param>
    /// <param name="highContrast">Whether the system asks for few, clear colors.</param>
    internal static DockPalette Make(Func<string, Color?>? own, Color back, Color text, Color accent, bool highContrast)
    {
        Color Get(string name, Color fallback) => own?.Invoke("Dock." + name) ?? fallback;
        back = Get("Back", back);
        text = Get("Text", Over(text, back));
        accent = Get("Accent", Over(accent, back));
        bool dark = IsLight(text);
        Color content = Get("Content", highContrast ? back : Mix(Colors.White, back, dark ? 0.05 : 0.65));
        return new DockPalette(back, content, text,
            Get("DimText", highContrast ? text : Mix(text, back, 0.78)),
            Get("Border", highContrast ? text : Mix(text, back, dark ? 0.22 : 0.18)),
            Get("Caption", highContrast ? back : Mix(text, back, 0.06)),
            Get("ActiveCaption", highContrast ? back : Mix(accent, back, dark ? 0.32 : 0.18)),
            Get("Hot", Mix(text, back, 0.14)),
            Get("Preview", Color.FromArgb((byte)(dark ? 110 : 80), accent.R, accent.G, accent.B)),
            accent, Luminance(accent) > 0.45 ? Colors.Black : Colors.White);
    }

    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

    internal static bool IsLight(Color c) => Luminance(c) > 0.5;

    private static Color Mix(Color a, Color b, double part)
        => Color.FromRgb((byte)Math.Round(a.R * part + b.R * (1 - part)), (byte)Math.Round(a.G * part + b.G * (1 - part)), (byte)Math.Round(a.B * part + b.B * (1 - part)));

    /// <summary>A color with transparency as it looks on another one.</summary>
    private static Color Over(Color color, Color back) => color.A == 255 ? color : Mix(Color.FromRgb(color.R, color.G, color.B), back, color.A / 255.0);
}

/// <summary>What the parts of the docking controls share.</summary>
internal abstract class DockPart : Panel
{
    protected DockPart()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Focusable = false;
        // An application's implicit style for a base type is not for these.
        Style = null;
    }

    internal DockPalette Palette => DockPalette.Of(this);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == DockPalette.CurrentProperty)
        {
            OnPaletteChanged();
            InvalidateVisual();
        }
        else if (e.Property == DirectionProperty)
        {
            OnDirectionChanged((FlowDirection)e.NewValue);
        }
    }

    protected virtual void OnPaletteChanged()
    {
    }

    internal static SolidColorBrush Brush(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }

    internal static Pen Pen(Color color, double width = 1)
    {
        Pen pen = new(Brush(color), width);
        pen.Freeze();
        return pen;
    }

    /// <summary>A text of the parts: one line, with an ellipsis when it is cut off, without the styles of the application.</summary>
    internal static TextBlock NewText() => new()
    {
        Style = null,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
        Focusable = false,
    };

    internal static Image NewImage() => new() { Style = null, Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform, IsHitTestVisible = false };

    internal const double IconSize = 16;

    /// <summary>A line of 1 along the inside of a rectangle.</summary>
    protected static void DrawBorder(DrawingContext g, Color color, Rect r)
    {
        if (r.Width >= 1 && r.Height >= 1)
        {
            g.DrawRectangle(null, Pen(color), new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1, r.Height - 1));
        }
    }

    /// <summary>
    ///  The reading direction of the workspace, as a part inherits it. FlowDirection itself is no help: the surfaces around are
    ///  always from left to right, as the edges are physical, and an element loses a binding of it when it gets a parent.
    /// </summary>
    internal static readonly DependencyProperty DirectionProperty = DependencyProperty.RegisterAttached("Direction", typeof(FlowDirection), typeof(DockPart),
        new FrameworkPropertyMetadata(FlowDirection.LeftToRight, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>Whether the part follows the reading direction of the workspace.</summary>
    protected virtual bool FollowsDirection => false;

    /// <summary>The reading direction of the workspace has changed.</summary>
    protected virtual void OnDirectionChanged(FlowDirection direction)
    {
        if (FollowsDirection)
        {
            FlowDirection = direction;
        }
    }
}

/// <summary>Holds a pane as its visual child. The pane's logical parent stays the workspace, wherever the pane is.</summary>
internal sealed class DockPaneHost : FrameworkElement
{
    private readonly DockPane _pane;

    internal DockPaneHost(DockPane pane)
    {
        // Out of where it was first.
        pane.Host?.Release();
        _pane = pane;
        Focusable = false;
        pane.Host = this;
        AddVisualChild(pane);
    }

    internal bool IsReleased => _pane.Host != this;

    /// <summary>Lets the pane go, and leaves its own parent.</summary>
    internal void Release()
    {
        if (_pane.Host == this)
        {
            _pane.Host = null;
            RemoveVisualChild(_pane);
            (VisualTreeHelper.GetParent(this) as Panel)?.Children.Remove(this);
        }
    }

    protected override int VisualChildrenCount => IsReleased ? 0 : 1;

    protected override Visual GetVisualChild(int index) => index == 0 && !IsReleased ? _pane : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size availableSize)
    {
        if (!IsReleased)
        {
            _pane.Measure(availableSize);
        }

        // The place says how large a pane is, not its content.
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!IsReleased)
        {
            _pane.Arrange(new Rect(finalSize));
        }

        return finalSize;
    }
}

internal enum DockGlyph
{
    Close,
    Menu,
    Pin,
    Unpin,
    Overflow,
}

/// <summary>A small button in a caption or on a tab. It takes no focus: the menu of the pane has everything for the keyboard.</summary>
internal sealed class DockButton : Button
{
    internal const double Extent = 20;
    private readonly DockGlyph _glyph;
    private readonly double _size;

    internal DockButton(DockGlyph glyph, string text, double size = Extent)
    {
        _glyph = glyph;
        _size = size;
        Style = null;
        OverridesDefaultStyle = true;
        Focusable = false;
        IsTabStop = false;
        Name = "Dock" + glyph;
        SnapsToDevicePixels = true;
        ToolTip = SuiteText.Get("Dock_" + text);
        System.Windows.Automation.AutomationProperties.SetName(this, SuiteText.Get("Dock_" + text));
    }

    protected override Size MeasureOverride(Size constraint) => new(_size, _size);

    protected override Size ArrangeOverride(Size arrangeBounds) => arrangeBounds;

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == DockPalette.CurrentProperty || e.Property == IsMouseOverProperty || e.Property == IsPressedProperty)
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext g)
    {
        DockPalette palette = DockPalette.Of(this);
        Rect all = new(RenderSize);
        g.DrawRoundedRectangle(IsMouseOver ? DockPart.Brush(palette.Hot) : Brushes.Transparent, IsPressed ? DockPart.Pen(palette.Border) : null, all, 3, 3);
        Pen pen = new(DockPart.Brush(palette.Text), 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        g.PushTransform(new TranslateTransform(all.Width / 2, all.Height / 2));
        switch (_glyph)
        {
            case DockGlyph.Close:
                double r = _size < Extent ? 3.5 : 4.5;
                g.DrawLine(pen, new Point(-r, -r), new Point(r, r));
                g.DrawLine(pen, new Point(r, -r), new Point(-r, r));
                break;
            case DockGlyph.Menu or DockGlyph.Overflow:
                g.DrawLine(pen, new Point(-4, -2), new Point(0, 2));
                g.DrawLine(pen, new Point(0, 2), new Point(4, -2));
                if (_glyph == DockGlyph.Overflow)
                {
                    g.DrawLine(pen, new Point(-4, -5), new Point(4, -5));
                }

                break;
            case DockGlyph.Pin or DockGlyph.Unpin:
                // A pin that stands, or lies while the pane hides by itself.
                if (_glyph == DockGlyph.Pin)
                {
                    g.PushTransform(new RotateTransform(90));
                }

                g.DrawRectangle(null, pen, new Rect(-2.5, -5, 5, 6));
                g.DrawLine(pen, new Point(1, -5), new Point(1, 1));
                g.DrawLine(pen, new Point(-4.5, 1), new Point(4.5, 1));
                g.DrawLine(pen, new Point(0, 1), new Point(0, 5.5));
                if (_glyph == DockGlyph.Pin)
                {
                    g.Pop();
                }

                break;
        }

        g.Pop();
    }
}
