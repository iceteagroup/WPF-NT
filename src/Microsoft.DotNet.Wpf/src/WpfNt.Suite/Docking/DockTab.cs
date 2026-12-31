// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>The tab of a pane in a <see cref="DockGroupView"/>, which handles the mouse.</summary>
internal sealed class DockTab : DockPart
{
    private const double Side = 8;
    private const double MaximumText = 220;
    private const double ImageGap = 5;
    private const double CloseSize = 16;

    private readonly DockGroupView _view;
    private readonly TextBlock _text = NewText();
    private readonly Image _image = NewImage();
    private readonly DockButton _close = new(DockGlyph.Close, "Close", CloseSize);
    private double _textWidth;

    internal DockTab(DockGroupView view, DockPane pane)
    {
        _view = view;
        Pane = pane;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        Children.Add(_image);
        Children.Add(_text);
        Children.Add(_close);
        _close.Click += (_, e) =>
        {
            e.Handled = true;
            view.Workspace.Close(pane);
        };
        ToolTipOpening += (_, e) => e.Handled = Tip is null;
        Sync();
    }

    internal DockPane Pane { get; }

    internal DockButton CloseButton => _close;

    /// <summary>What the tooltip says: the one of the pane, or the title when it is cut off.</summary>
    internal string? Tip => Pane.ToolTipText.Length > 0 ? Pane.ToolTipText : _text.ActualWidth + 0.5 < _textWidth ? Pane.Text : null;

    internal bool IsSelected => _view.Node.Selected == Pane;

    /// <summary>Takes over what the pane says about itself, and how it is shown.</summary>
    internal void Sync()
    {
        _text.Text = Pane.Text;
        _image.Source = Pane.Image;
        _image.Visibility = Pane.Image is null ? Visibility.Collapsed : Visibility.Visible;
        _close.Visibility = _view.Node.IsDocuments && Pane.CanClose ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = Pane.ToolTipText.Length > 0 ? Pane.ToolTipText : Pane.Text;
        OnPaletteChanged();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnPaletteChanged() => _text.Foreground = Brush(IsSelected ? Palette.Text : Palette.DimText);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty)
        {
            InvalidateVisual();
            UpdateClose();
        }
    }

    /// <summary>The button of a tab in the background is there when the mouse is over the tab; its room is always kept.</summary>
    private void UpdateClose() => _close.Opacity = IsSelected || IsMouseOver ? 1 : 0;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = Side * 2 + 2;
        if (_image.Visibility == Visibility.Visible)
        {
            _image.Measure(new Size(IconSize, IconSize));
            width += IconSize + ImageGap;
        }

        if (_close.Visibility == Visibility.Visible)
        {
            _close.Measure(new Size(CloseSize, CloseSize));
            width += CloseSize;
        }

        // Without a limit it says what it wants; then the group gives it the width that it gets, for the ellipsis.
        bool wants = double.IsInfinity(availableSize.Width);
        _text.Measure(new Size(wants ? double.PositiveInfinity : Math.Max(0, availableSize.Width - width + 2), double.PositiveInfinity));
        if (wants)
        {
            _textWidth = _text.DesiredSize.Width;
        }

        width += Math.Min(MaximumText, _text.DesiredSize.Width);
        return new Size(Math.Ceiling(width), Math.Ceiling(Math.Max(IconSize, _text.DesiredSize.Height)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double left = Side, right = finalSize.Width - Side;
        if (_image.Visibility == Visibility.Visible)
        {
            _image.Arrange(new Rect(left, (finalSize.Height - IconSize) / 2, IconSize, IconSize));
            left += IconSize + ImageGap;
        }

        if (_close.Visibility == Visibility.Visible)
        {
            right += 3;
            _close.Arrange(new Rect(right - CloseSize, (finalSize.Height - CloseSize) / 2, CloseSize, CloseSize));
            right -= CloseSize + 3;
        }

        double room = Math.Max(0, right - left);
        _text.Arrange(new Rect(left, 0, room, finalSize.Height));
        UpdateClose();
        return finalSize;
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        DockPalette palette = Palette;
        Rect all = new(RenderSize);
        if (IsSelected)
        {
            g.DrawRectangle(Brush(palette.Content), null, all);
            Brush line = Brush(palette.Border);
            g.DrawRectangle(line, null, new Rect(0, 0, 1, all.Height));
            g.DrawRectangle(line, null, new Rect(Math.Max(0, all.Width - 1), 0, 1, all.Height));
            Brush mark = Brush(_view.IsActive ? palette.Accent : palette.DimText);
            g.DrawRectangle(mark, null, _view.Node.IsDocuments ? new Rect(0, 0, all.Width, 2) : new Rect(0, Math.Max(0, all.Height - 2), all.Width, 2));
        }
        else if (IsMouseOver)
        {
            g.DrawRectangle(Brush(palette.Hot), null, all);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DockTabAutomationPeer(this);
}
