// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  The list of Ctrl+Tab: the panes, the one used last first. It stays while Ctrl is held; the arrow keys and the mouse
///  work too, Escape goes back.
/// </summary>
internal sealed class DockNavigator : DockPart
{
    private const double RowHeight = 26;
    private const double ColumnWidth = 230;
    private const double HeaderHeight = 30;
    private const double Side = 8;

    private readonly DockWorkspace _workspace;
    private readonly DockPane? _before;
    private readonly List<DockPane>[] _columns;
    private readonly List<(TextBlock Text, Image Image)> _rows = [];
    private readonly TextBlock[] _headers = [NewText(), NewText()];
    private int _column;
    private int _row;
    private int _visibleRows = 1;
    private bool _ended;

    internal DockNavigator(DockWorkspace workspace)
    {
        _workspace = workspace;
        _before = workspace.ActivePane;
        Focusable = true;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        IReadOnlyList<DockPane> panes = workspace.RecentPanes;
        _columns = [[.. panes.Where(p => !IsDocument(p))], [.. panes.Where(IsDocument)]];
        _column = _before is { } active && !IsDocument(active) ? 0 : 1;
        if (_columns[_column].Count == 0)
        {
            _column = 1 - _column;
        }

        AutomationProperties.SetName(this, SuiteText.Get("Dock_Panes"));
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Assertive);
        _headers[0].Text = SuiteText.Get("Dock_Tools");
        _headers[1].Text = SuiteText.Get("Dock_Documents");
        Children.Add(_headers[0]);
        Children.Add(_headers[1]);
    }

    private static bool IsDocument(DockPane pane) => pane.Kind == DockPaneKind.Document || pane.Group is { IsDocuments: true };

    protected override bool FollowsDirection => true;

    internal DockPane? Selected => _row >= 0 && _row < _columns[_column].Count ? _columns[_column][_row] : null;

    internal void Step(bool forward)
    {
        // One list after the other, round and round.
        int count = _columns[0].Count + _columns[1].Count;
        List<DockPane> current = _columns[_column];
        _row += forward ? 1 : -1;
        if (_row < 0 || _row >= current.Count)
        {
            if (count > current.Count)
            {
                _column = 1 - _column;
            }

            _row = forward ? 0 : _columns[_column].Count - 1;
        }

        Changed();
    }

    private void Changed()
    {
        InvalidateMeasure();
        InvalidateVisual();
        if (Selected is { } pane)
        {
            AutomationProperties.SetName(this, pane.Text);
            UIElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Layout: the rows that can be seen
    // ------------------------------------------------------------------------------------------------------------

    private int First(int column) => column == _column ? Math.Max(0, _row - _visibleRows + 1) : 0;

    private IEnumerable<(int Column, int Row, DockPane Pane, Rect Bounds)> Rows()
    {
        double x = Side;
        for (int c = 0; c < 2; c++)
        {
            if (_columns[c].Count == 0)
            {
                continue;
            }

            int first = First(c);
            for (int i = first; i < _columns[c].Count && i < first + _visibleRows; i++)
            {
                yield return (c, i, _columns[c][i], new Rect(x, HeaderHeight + (i - first) * RowHeight, ColumnWidth - 4, RowHeight));
            }

            x += ColumnWidth;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int rows = Math.Max(1, Math.Max(_columns[0].Count, _columns[1].Count));
        double height = Math.Min(HeaderHeight + rows * RowHeight + 8, Math.Max(80, availableSize.Height));
        _visibleRows = Math.Max(1, (int)((height - HeaderHeight - 8) / RowHeight));
        height = HeaderHeight + Math.Min(rows, _visibleRows) * RowHeight + 8;
        int used = 0;
        foreach ((int column, int row, DockPane pane, _) in Rows())
        {
            if (used == _rows.Count)
            {
                _rows.Add((NewText(), NewImage()));
                Children.Add(_rows[used].Text);
                Children.Add(_rows[used].Image);
            }

            (TextBlock text, Image image) = _rows[used++];
            text.Text = pane.Text;
            text.Foreground = Brush(column == _column && row == _row ? Palette.AccentText : Palette.Text);
            text.Visibility = Visibility.Visible;
            image.Source = pane.Image;
            image.Visibility = pane.Image is null ? Visibility.Collapsed : Visibility.Visible;
        }

        for (int i = used; i < _rows.Count; i++)
        {
            _rows[i].Text.Visibility = _rows[i].Image.Visibility = Visibility.Collapsed;
        }

        foreach (TextBlock header in _headers)
        {
            header.Foreground = Brush(Palette.DimText);
        }

        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(ColumnWidth - 20, RowHeight));
        }

        return new Size(Math.Min(_columns.Count(c => c.Count > 0) * ColumnWidth + 2 * Side - 4, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = Side;
        for (int c = 0; c < 2; c++)
        {
            bool any = _columns[c].Count > 0;
            _headers[c].Arrange(any ? new Rect(x + 8, 4, ColumnWidth - 20, HeaderHeight - 4) : new Rect(0, 0, 0, 0));
            x += any ? ColumnWidth : 0;
        }

        int index = 0;
        foreach ((_, _, DockPane pane, Rect bounds) in Rows())
        {
            if (index == _rows.Count)
            {
                break;
            }

            (TextBlock text, Image image) = _rows[index++];
            double left = bounds.X + 8;
            if (pane.Image is not null)
            {
                image.Arrange(new Rect(left, bounds.Y + (RowHeight - IconSize) / 2, IconSize, IconSize));
                left += IconSize + 5;
            }

            text.Arrange(new Rect(left, bounds.Y, Math.Max(0, bounds.Right - 8 - left), RowHeight));
        }

        return finalSize;
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        g.DrawRectangle(Brush(Palette.Content), null, new Rect(RenderSize));
        foreach ((int column, int row, _, Rect bounds) in Rows())
        {
            if (column == _column && row == _row)
            {
                g.DrawRoundedRectangle(Brush(Palette.Accent), null, bounds, 3, 3);
            }
        }

        DrawBorder(g, Palette.Border, new Rect(RenderSize));
    }

    // ------------------------------------------------------------------------------------------------------------
    // Input
    // ------------------------------------------------------------------------------------------------------------

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Down:
                Step(forward: true);
                break;
            case Key.Up:
                Step(forward: false);
                break;
            case Key.Left or Key.Right when _columns[1 - _column].Count > 0:
                _column = 1 - _column;
                _row = Math.Min(_row, _columns[_column].Count - 1);
                Changed();
                break;
            case Key.Home:
                _row = 0;
                Changed();
                break;
            case Key.End:
                _row = _columns[_column].Count - 1;
                Changed();
                break;
            case Key.Enter or Key.Space:
                End(Selected);
                break;
            case Key.Escape:
                End(_before);
                break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            e.Handled = true;
            End(Selected);
        }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        End(null);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        e.Handled = true;
        Point p = e.GetPosition(this);
        if (Rows().FirstOrDefault(r => r.Bounds.Contains(p)).Pane is { } pane)
        {
            End(pane);
        }
    }

    private void End(DockPane? pane)
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        _workspace.CloseNavigator();
        if (pane is not null && pane.Workspace == _workspace)
        {
            _workspace.Activate(pane);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DockPartAutomationPeer(this, AutomationControlType.List, () => AutomationProperties.GetName(this));
}
