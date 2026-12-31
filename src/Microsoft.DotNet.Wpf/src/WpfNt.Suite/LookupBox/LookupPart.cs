// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>What a <see cref="LookupPart"/> is: the first ones are in the field, the others below the list.</summary>
internal enum LookupPartKind
{
    /// <summary>Opens the list.</summary>
    Button,

    /// <summary>Selects nothing.</summary>
    Clear,

    /// <summary>A selected item in a box of its own, with a cross that takes it away.</summary>
    Token,

    /// <summary>How many have no place.</summary>
    More,

    /// <summary>The texts or the number of all.</summary>
    Summary,

    /// <summary>Takes all that was found.</summary>
    All,

    /// <summary>Shows only what is selected.</summary>
    Selected,

    /// <summary>Makes an item of what was written.</summary>
    New,

    /// <summary>Changes the size of the list.</summary>
    Grip,
}

/// <summary>A small thing in a <see cref="LookupBox"/> or below its list that can be clicked.</summary>
internal sealed class LookupPart : FrameworkElement
{
    internal const double CloseWidth = 18;
    private const double Pad = 6;

    private readonly LookupBox _owner;
    private readonly CheckBox? _check;
    private string _text = string.Empty;
    private bool _hotClose;

    internal LookupPart(LookupBox owner, LookupPartKind kind)
    {
        (_owner, Kind) = (owner, kind);
        Focusable = false;
        ClipToBounds = true;
        IsHitTestVisible = kind != LookupPartKind.Summary;
        if (kind == LookupPartKind.All)
        {
            _check = new CheckBox { IsHitTestVisible = false, Focusable = false, IsTabStop = false, MinWidth = 0, MinHeight = 0, Padding = default, Margin = default };
            AddVisualChild(_check);
        }
    }

    internal LookupPartKind Kind { get; }

    internal LookupBox Owner => _owner;

    /// <summary>The place among the selected items, for a token.</summary>
    internal int Index { get; set; }

    /// <summary>Where it is, in its parent.</summary>
    internal Rect Place { get; set; }

    /// <summary>Whether it is there.</summary>
    internal bool IsShown => Visibility == Visibility.Visible && !Place.IsEmpty;

    internal string Text
    {
        get => _text;
        set
        {
            if (_text != value)
            {
                _text = value;
                InvalidateVisual();
            }
        }
    }

    internal bool? State
    {
        get => _check?.IsChecked;
        set
        {
            if (_check is not null)
            {
                _check.IsThreeState = value is null;
                _check.IsChecked = value;
            }
        }
    }

    /// <summary>The element with the font and the color.</summary>
    private Control Styled => Kind <= LookupPartKind.Summary ? _owner.Editor : _owner.List;

    private Brush Ink => Kind <= LookupPartKind.Summary ? _owner.Editor.Foreground : _owner.List.Palette.Text;

    private bool HasClose => Kind == LookupPartKind.Token && _owner.CanRemove;

    private double Lead => _check is null ? 0 : Math.Max(20, Math.Ceiling(_check.DesiredSize.Width) + 5);

    /// <summary>The width that shows all of a text.</summary>
    internal double WidthOf(string text) => Math.Ceiling(TextOf(text, Brushes.Black).WidthIncludingTrailingWhitespace) + (Kind == LookupPartKind.Summary ? 4 : Pad * 2) + Lead + (HasClose ? CloseWidth - Pad + 2 : 0);

    private FormattedText TextOf(string text, Brush brush)
    {
        Control styled = Styled;
        return new FormattedText(text.ReplaceLineEndings(" "), CultureInfo.CurrentUICulture, FlowDirection, new Typeface(styled.FontFamily, styled.FontStyle, styled.FontWeight, styled.FontStretch),
            styled.FontSize, brush, null, TextOptions.GetTextFormattingMode(this), VisualTreeHelper.GetDpi(_owner).PixelsPerDip);
    }

    // ---- Layout ----

    protected override int VisualChildrenCount => _check is null ? 0 : 1;

    protected override Visual GetVisualChild(int index) => _check is not null && index == 0 ? _check : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size availableSize)
    {
        _check?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _check?.Arrange(new Rect(new Point(Pad, Math.Round((finalSize.Height - _check.DesiredSize.Height) / 2)), _check.DesiredSize));
        return finalSize;
    }

    // ---- Drawing ----

    private static Brush Alpha(Brush brush, double part)
    {
        Color color = TreeDataGridPalette.Solid(brush) ?? Colors.Gray;
        return TreeDataGridPalette.Freeze(Color.FromArgb((byte)(color.A * part), color.R, color.G, color.B));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        Rect all = new(RenderSize);
        if (all.Width < 1 || all.Height < 1)
        {
            return;
        }

        Brush ink = Ink, accent = _owner.List.Palette.Accent;
        bool hot = IsMouseOver && IsEnabled;
        if (!IsEnabled)
        {
            ink = Alpha(ink, 0.5);
            accent = ink;
        }

        // (without a color it is still there for the mouse)
        Brush fill = Brushes.Transparent;
        Pen? line = null;
        switch (Kind)
        {
            case LookupPartKind.Token:
                bool current = _owner.IsCurrentToken(this);
                fill = Alpha(accent, current ? 0.45 : hot ? 0.3 : 0.2);
                line = current ? TreeDataGridPalette.Pen(accent, 1) : null;
                break;
            case LookupPartKind.More:
                fill = Alpha(ink, hot ? 0.18 : 0.09);
                break;
            case LookupPartKind.Selected when _owner.ShowsSelectedOnly:
                fill = Alpha(accent, 0.3);
                break;
            case LookupPartKind.Summary or LookupPartKind.Grip:
                break;
            default:
                fill = hot ? Alpha(ink, 0.09) : fill;
                break;
        }

        drawingContext.DrawRoundedRectangle(fill, line, line is null ? all : new Rect(0.5, 0.5, all.Width - 1, all.Height - 1), 4, 4);
        Point middle = new(Math.Round(all.Width / 2), Math.Round(all.Height / 2));
        switch (Kind)
        {
            case LookupPartKind.Button:
                double way = _owner.IsDropDownOpen ? -2 : 2;
                TreeDataGridCell.Chevron(drawingContext, TreeDataGridPalette.Pen(Alpha(ink, 0.75), 1.4, round: true), new Point(middle.X - 4, middle.Y - way), new Point(middle.X, middle.Y + way), new Point(middle.X + 4, middle.Y - way));
                return;
            case LookupPartKind.Clear:
                Cross(drawingContext, middle, Alpha(ink, hot ? 1 : 0.7));
                return;
            case LookupPartKind.Grip:
                for (int i = 1; i <= 3; i++)
                {
                    double from = i * 3 + 1;
                    drawingContext.DrawLine(TreeDataGridPalette.Pen(Alpha(ink, 0.45), 1.2), new Point(all.Width - from, all.Height - 2), new Point(all.Width - 2, all.Height - from));
                }

                return;
        }

        double close = HasClose ? CloseWidth : 0, before = (Kind == LookupPartKind.Summary ? 2 : Pad) + Lead;
        double room = all.Width - before - (close > 0 ? close : Kind == LookupPartKind.Summary ? 0 : Pad);
        if (close > 0)
        {
            Point cross = new(Math.Round(all.Width - close / 2), middle.Y);
            if (hot && _hotClose)
            {
                drawingContext.DrawRoundedRectangle(Alpha(ink, 0.18), null, new Rect(cross.X - 7, cross.Y - 7, 14, 14), 3, 3);
            }

            Cross(drawingContext, cross, Alpha(ink, hot && _hotClose ? 1 : 0.7));
        }

        if (room > 1 && _text.Length > 0)
        {
            FormattedText text = TextOf(_text, ink);
            text.MaxTextWidth = Math.Max(1, room + 1);
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
            Point place = new(before, Math.Round((all.Height - text.Height) / 2));
            _owner.List.Upright(drawingContext, place.X, text.MaxTextWidth, () => drawingContext.DrawText(text, place));
        }
    }

    private static void Cross(DrawingContext g, Point middle, Brush brush)
    {
        Pen pen = TreeDataGridPalette.Pen(brush, 1.2, round: true);
        g.DrawLine(pen, new Point(middle.X - 3, middle.Y - 3), new Point(middle.X + 3, middle.Y + 3));
        g.DrawLine(pen, new Point(middle.X - 3, middle.Y + 3), new Point(middle.X + 3, middle.Y - 3));
    }

    // ---- The mouse ----

    private bool IsOnClose(Point p) => HasClose && p.X >= RenderSize.Width - CloseWidth;

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hotClose = false;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool close = IsOnClose(e.GetPosition(this));
        if (close != _hotClose)
        {
            _hotClose = close;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!e.Handled && Kind != LookupPartKind.Grip)
        {
            e.Handled = true;
            _owner.OnPartPressed(this, IsOnClose(e.GetPosition(this)));
        }
    }

    // ---- Screen readers ----

    /// <summary>What it is called.</summary>
    internal string SpokenName => Kind switch
    {
        LookupPartKind.Button => SuiteText.Get(_owner.IsDropDownOpen ? "Lookup_Close" : "Lookup_Open"),
        LookupPartKind.Clear => SuiteText.Get("Lookup_Clear"),
        LookupPartKind.More => SuiteText.Format("Lookup_Selected", _owner.SelectedCount),
        _ => _text,
    };

    protected override AutomationPeer? OnCreateAutomationPeer() => Kind is LookupPartKind.Summary or LookupPartKind.Grip ? null : new Peer(this);

    private sealed class Peer(LookupPart part) : FrameworkElementAutomationPeer(part), IInvokeProvider, IToggleProvider
    {
        private LookupPart Part => (LookupPart)Owner;

        protected override string GetClassNameCore() => nameof(LookupPart);

        protected override AutomationControlType GetAutomationControlTypeCore() => Part.Kind switch
        {
            LookupPartKind.Token => AutomationControlType.ListItem,
            LookupPartKind.All => AutomationControlType.CheckBox,
            _ => AutomationControlType.Button,
        };

        protected override string GetNameCore() => Part.SpokenName;

        protected override string GetHelpTextCore() => Part.HasClose ? SuiteText.Get("Lookup_Remove") : string.Empty;

        protected override string GetAutomationIdCore() => Part.Kind.ToString();

        protected override List<AutomationPeer>? GetChildrenCore() => null;

        protected override bool HasKeyboardFocusCore() => Part.Kind == LookupPartKind.Token && Part._owner.IsCurrentToken(Part);

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.Toggle => Part.Kind == LookupPartKind.All ? this : null,
            PatternInterface.Invoke => Part.Kind == LookupPartKind.All || (Part.Kind == LookupPartKind.Token && !Part.HasClose) ? null : this,
            _ => base.GetPattern(patternInterface),
        };

        ToggleState IToggleProvider.ToggleState => Part.State switch { true => ToggleState.On, false => ToggleState.Off, _ => ToggleState.Indeterminate };

        void IToggleProvider.Toggle() => Press();

        void IInvokeProvider.Invoke() => Press();

        private void Press()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Part._owner.OnPartPressed(Part, onClose: true);
        }
    }
}
