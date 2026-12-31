// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls.Suite;

// The mouse, touch and the keyboard.
public partial class TreeDataGrid
{
    private sealed class Press
    {
        internal required TreeDataGridHitTestInfo Hit;
        internal required Point Origin;
        internal required TreeDataGridModifiers Keys;
        internal int Clicks = 1;
        internal bool WasSelected;
        internal bool SelectsLater;
        internal bool SelectsCells;
        internal bool IsTouch;
        internal double Width;
        internal bool IsPassive;
    }

    private Press? _press;
    private List<TreeDataGridRow>? _dragged;
    private TreeDataGridRowDropEventArgs? _drop;
    private TreeDataGridRow? _hoveredRow;
    private long _hoveredSince;
    private DispatcherTimer? _dragTimer;
    private bool _usesColumns;

    /// <summary>The row under the mouse.</summary>
    internal TreeDataGridRow? HotRow { get; private set; }

    /// <summary>The row whose arrow is under the mouse.</summary>
    internal TreeDataGridRow? HotExpander { get; private set; }

    /// <summary>Whether the frame of the keyboard is drawn: not for someone who uses the mouse.</summary>
    internal bool ShowsFocus => IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice;

    /// <summary>Whether the header of the column shows that the keyboard is on it.</summary>
    internal bool ShowsColumn => _usesColumns && IsKeyboardFocused;

    private static TreeDataGridModifiers Modifiers
    {
        get
        {
            ModifierKeys keys = Keyboard.Modifiers;
            return new(keys.HasFlag(ModifierKeys.Shift), keys.HasFlag(ModifierKeys.Control) || (OperatingSystem.IsMacOS() && keys.HasFlag(ModifierKeys.Windows)), keys.HasFlag(ModifierKeys.Alt));
        }
    }

    private bool CanDrag => CanUserReorderRows || RowDragStarting is not null;

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Handled || (_editorCell is { } editing && e.OriginalSource is Visual inside && editing.Editor is { } editor && (inside == editor || editor.IsAncestorOf(inside))))
        {
            return;
        }

        if (_dragged is not null)
        {
            CancelPress();
            e.Handled = true;
            return;
        }

        if (!_controller.EndEdit(cancel: false))
        {
            // The text can't become a value: that comes first.
            _editorCell?.Editor?.Focus();
            e.Handled = true;
            return;
        }

        Point at = e.GetPosition(this);
        TreeDataGridHitTestInfo hit = HitTest(at);
        if (hit.Area == TreeDataGridHitTestArea.None && !BodyBounds.Contains(at) && !(HeadersVisible && HeaderBounds.Contains(at)))
        {
            // A scroll bar, or the border.
            return;
        }

        if (!IsKeyboardFocused)
        {
            Focus();
        }

        _usesColumns = false;
        TreeDataGridModifiers keys = Modifiers;
        if (e.ChangedButton == MouseButton.Right)
        {
            // A menu is for what is selected: that changes only with a click elsewhere.
            if (hit.Row is { } under && !(hit.Column is null ? under.IsSelected : _source.IsCellSelected(under, hit.Column.Definition)))
            {
                _source.UserSelect(under, hit.Column?.Definition, toggle: false, extend: false);
            }

            Redraw();
            return;
        }

        if (e.ChangedButton != MouseButton.Left || hit.Area == TreeDataGridHitTestArea.None)
        {
            return;
        }

        e.Handled = true;
        switch (hit.Area)
        {
            case TreeDataGridHitTestArea.ColumnResizeGrip when e.ClickCount == 2:
                // As wide as what is in view.
                hit.Column!.Definition.Width = TreeDataGridLength.Auto;
                ForgetSizes(hit.Column);
                return;
            case TreeDataGridHitTestArea.Expander:
                _controller.Toggle(hit.Row!);
                return;
        }

        _press = new Press
        {
            Hit = hit,
            Origin = at,
            Keys = keys,
            Clicks = e.ClickCount >= 2 ? 2 : 1,
            Width = hit.Column is ITreeDataGridViewColumn pressed ? pressed.ActualWidth : 0,
            IsTouch = e.StylusDevice is not null,
            IsPassive = IgnoresActivation(e.OriginalSource as DependencyObject),
        };
        CaptureMouse();
        if (hit.Row is not { } row || _press is null)
        {
            return;
        }

        TreeDataGridColumnDefinition? column = hit.Column?.Definition;
        bool whole = column is null or { Kind: TreeDataGridColumnKind.RowHeader };
        _press.WasSelected = column is null ? row.IsSelected : _source.IsCellSelected(row, column);
        if (_press.IsTouch || (_press.WasSelected && keys == default && SelectionMode == TreeDataGridSelectionMode.Multiple && _source.SelectedRows.Count > 1 && CanDrag))
        {
            // The finger may scroll; all selected rows may be dragged. A tap or click selects when it ends.
            _press.SelectsLater = true;
            return;
        }

        Select(row, column, keys, whole);
        if (_press is not null)
        {
            _press.SelectsCells = !whole && SelectionUnit == TreeDataGridSelectionUnit.Cell && SelectionMode == TreeDataGridSelectionMode.Multiple && !CanDrag;
        }
    }

    private bool IgnoresActivation(DependencyObject? element)
    {
        for (DependencyObject? up = element; up is not null and not TreeDataGridCell && up != this; up = up is Visual ? VisualTreeHelper.GetParent(up) : LogicalTreeHelper.GetParent(up))
        {
            if (GetIgnoreRowActivation(up))
            {
                return true;
            }
        }

        return false;
    }

    private void Select(TreeDataGridRow row, TreeDataGridColumnDefinition? column, TreeDataGridModifiers keys, bool whole)
    {
        _source.UserSelect(row, column, toggle: keys.Command, extend: keys.Shift && SelectionMode == TreeDataGridSelectionMode.Multiple, wholeRow: whole);
        if (row.Index is >= 0 and int index && index < _body.Heights.Count && (_body.PlaceOf(index).Top < 0 || _body.PlaceOf(index).Bottom > _body.ViewportSize.Height))
        {
            ScrollTo(row, null);
        }

        NotifyFocus();
        Redraw();
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point at = e.GetPosition(this);
        if (_dragged is not null)
        {
            DragTo(at);
            return;
        }

        if (_press is not { } press)
        {
            Hover(IsMouseCaptureWithin ? default : HitTest(at));
            return;
        }

        if (press.Hit.Area == TreeDataGridHitTestArea.ColumnResizeGrip)
        {
            _controller.Resize(press.Hit.Column!, press.Width + at.X - press.Origin.X);
            return;
        }

        if (press.Hit.Row is null || (Math.Abs(at.X - press.Origin.X) <= SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y - press.Origin.Y) <= SystemParameters.MinimumVerticalDragDistance))
        {
            return;
        }

        if (press.SelectsCells)
        {
            StartTimer();
            SelectTo(at);
        }
        else if (CanDrag && !press.IsTouch && press.Keys == default && press.Clicks == 1)
        {
            StartDrag(press, at);
        }
    }

    private void SelectTo(Point p)
    {
        if (_body.Heights.Count == 0 || VisibleColumns.Count == 0)
        {
            return;
        }

        Rect body = BodyBounds;
        int index = _body.Heights.RowAt(Math.Clamp(p.Y, body.Y, Math.Max(body.Y, body.Bottom - 1)) - body.Y + _body.VerticalOffset);
        TreeDataGridColumn column = ColumnAt(Math.Clamp(p.X, body.X, Math.Max(body.X, body.Right - 1))) ?? VisibleColumns[^1];
        if (_controller.Current != _source.Rows[index] || _controller.CurrentColumn != column.Definition)
        {
            _source.UserSelect(_source.Rows[index], column.Definition, toggle: false, extend: true);
            Redraw();
        }
    }

    private void Hover(TreeDataGridHitTestInfo hit)
    {
        TreeDataGridRow? expander = hit.Area == TreeDataGridHitTestArea.Expander ? hit.Row : null;
        if (HotRow == hit.Row && HotExpander == expander)
        {
            return;
        }

        TreeDataGridRow? before = HotRow;
        (HotRow, HotExpander) = (hit.Row, expander);
        foreach (TreeDataGridRow? row in new[] { before, hit.Row })
        {
            if (row is not null)
            {
                _body.ElementOf(row)?.Refresh();
            }
        }
    }

    private void OnQueryCursorOver(QueryCursorEventArgs e)
    {
        Cursor? cursor = _dragged is not null ? _drop is { Position: TreeDataGridDropPosition.None } ? Cursors.No : Cursors.Hand
            : _press is { Hit.Area: TreeDataGridHitTestArea.ColumnResizeGrip } || (_press is null && HeadersVisible && HitTest(e.GetPosition(this)).Area == TreeDataGridHitTestArea.ColumnResizeGrip) ? Cursors.SizeWE : null;
        if (cursor is not null)
        {
            e.Cursor = cursor;
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Left || _press is not { } press)
        {
            return;
        }

        e.Handled = true;
        _press = null;
        StopTimer();
        if (_dragged is { } rows)
        {
            TreeDataGridRowDropEventArgs? drop = _drop;
            EndDrag();
            ReleaseMouseCapture();
            if (drop is not null)
            {
                _controller.Drop(rows, drop.TargetRow, drop.Position);
            }

            return;
        }

        ReleaseMouseCapture();
        TreeDataGridHitTestInfo hit = HitTest(e.GetPosition(this));
        if (press.Hit.Area == TreeDataGridHitTestArea.Header)
        {
            if (hit.Area == TreeDataGridHitTestArea.Header && hit.Column == press.Hit.Column && hit.Column is not null)
            {
                _controller.ClickHeader(hit.Column.Definition, press.Keys);
            }

            return;
        }

        if (press.Hit.Row is not { IsInSource: true } row || hit.Row != row || hit.Column != press.Hit.Column)
        {
            return;
        }

        if (press.SelectsLater)
        {
            Select(row, press.Hit.Column?.Definition, press.Keys, press.Hit.Column is null or TreeDataGridRowHeaderColumn);
        }

        if (!press.IsPassive)
        {
            _controller.Click(row, press.Hit.Column?.Definition, press.Keys, press.Clicks, press.WasSelected, press.Hit.Area == TreeDataGridHitTestArea.CheckBox && hit.Area == TreeDataGridHitTestArea.CheckBox);
        }
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_press is not null && Mouse.Captured != this)
        {
            // Something else took the mouse, or the finger scrolls: nothing happens.
            _press = null;
            EndDrag();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_press is null)
        {
            Hover(default);
        }
    }

    /// <summary>Shift and the wheel scroll sideways.</summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.Shift && _body.ExtentWidth > _body.ViewportWidth)
        {
            _body.SetHorizontalOffset(_body.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    // ---- Dragging rows ----

    private void StartDrag(Press press, Point p)
    {
        List<TreeDataGridRow> rows = _controller.RowsToDrag(press.Hit.Row!);
        TreeDataGridRowDragStartingEventArgs e = new(rows);
        RowDragStarting?.Invoke(this, e);
        if (e.Cancel || (e.Data is null && !CanUserReorderRows))
        {
            // (not asked again while the button is down)
            CancelPress();
            return;
        }

        if (e.Data is { } data)
        {
            CancelPress();
            DragDrop.DoDragDrop(this, data, DragDropEffects.All);
            return;
        }

        _dragged = rows;
        StartTimer();
        DragTo(p);
    }

    private void DragTo(Point p)
    {
        TreeDataGridRow? target = null;
        double part = 0;
        Rect body = BodyBounds;
        if (_body.Heights.Count > 0 && p.Y - body.Y + _body.VerticalOffset < _body.Heights.Total)
        {
            double y = Math.Clamp(p.Y, body.Y, Math.Max(body.Y, body.Bottom - 1)) - body.Y + _body.VerticalOffset;
            int index = _body.Heights.RowAt(y);
            target = _source.Rows[index];
            part = (y - _body.Heights.TopOf(index)) / _body.Heights.HeightOf(index);
        }

        TreeDataGridRowDropEventArgs drop = Rect.Inflate(new Rect(RenderSize), 40, 40).Contains(p)
            ? _controller.PlaceAt(_dragged!, target, part) : new(_dragged!, null, TreeDataGridDropPosition.None);
        if (_hoveredRow != target || drop.Position != TreeDataGridDropPosition.Inside)
        {
            (_hoveredRow, _hoveredSince) = (target, Environment.TickCount64);
        }

        if (_drop is null || _drop.TargetRow != drop.TargetRow || _drop.Position != drop.Position)
        {
            _drop = drop;
            _overlay.InvalidateVisual();
            Mouse.UpdateCursor();
        }
    }

    private void StartTimer()
    {
        if (_dragTimer is null)
        {
            _dragTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
            _dragTimer.Tick += (_, _) => DragTick(Mouse.GetPosition(this));
        }

        _dragTimer.Start();
    }

    private void StopTimer() => _dragTimer?.Stop();

    /// <summary>Near the edges it scrolls, and a closed row opens when the mouse stays on it.</summary>
    internal void DragTick(Point p)
    {
        if (_dragged is null && _press is not { SelectsCells: true })
        {
            StopTimer();
            return;
        }

        const double Edge = 24;
        Rect body = BodyBounds;
        double step = p.Y < body.Y + Edge ? p.Y - body.Y - Edge : p.Y > body.Bottom - Edge ? p.Y - body.Bottom + Edge : 0;
        if (step != 0)
        {
            _body.SetVerticalOffset(_body.VerticalOffset + Math.Clamp(step, -60, 60));
        }

        if (_dragged is null)
        {
            SelectTo(p);
            return;
        }

        if (_hoveredRow is { HasChildren: true, ShowsChildren: false } closed && Environment.TickCount64 - _hoveredSince >= 700)
        {
            _controller.Toggle(closed);
        }

        EnsureLayout();
        if (_dragged is not null)
        {
            DragTo(p);
        }
    }

    private void EndDrag()
    {
        _dragged = null;
        _drop = null;
        _hoveredRow = null;
        StopTimer();
        _overlay.InvalidateVisual();
        Mouse.UpdateCursor();
    }

    private void CancelPress()
    {
        _press = null;
        EndDrag();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    // ---- The keyboard ----

    private TreeDataGridKey KeyOf(Key key, bool command) => key switch
    {
        Key.Up => TreeDataGridKey.Up,
        Key.Down => TreeDataGridKey.Down,
        Key.Left => FlowDirection == FlowDirection.RightToLeft ? TreeDataGridKey.Forward : TreeDataGridKey.Backward,
        Key.Right => FlowDirection == FlowDirection.RightToLeft ? TreeDataGridKey.Backward : TreeDataGridKey.Forward,
        Key.PageUp => TreeDataGridKey.PageUp,
        Key.PageDown => TreeDataGridKey.PageDown,
        Key.Home => TreeDataGridKey.Home,
        Key.End => TreeDataGridKey.End,
        Key.Enter => TreeDataGridKey.Enter,
        Key.Escape => TreeDataGridKey.Escape,
        Key.Space => TreeDataGridKey.Space,
        Key.F2 => TreeDataGridKey.F2,
        Key.F3 => TreeDataGridKey.F3,
        Key.Tab => TreeDataGridKey.Tab,
        Key.Add => TreeDataGridKey.Plus,
        Key.Subtract => TreeDataGridKey.Minus,
        Key.OemPlus when command => TreeDataGridKey.Plus,
        Key.OemMinus when command => TreeDataGridKey.Minus,
        Key.Multiply => TreeDataGridKey.Multiply,
        Key.A => TreeDataGridKey.A,
        Key.C or Key.Insert when command => TreeDataGridKey.C,
        _ => TreeDataGridKey.None,
    };

    /// <summary>Enter, Escape and Tab belong to the editor, before a button of the window gets them.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        if (!e.Handled && _editorCell?.Editor is { IsKeyboardFocusWithin: true } editor)
        {
            Key key = e.Key == Key.ImeProcessed ? Key.None : e.Key;
            bool ownEnter = key == Key.Enter && editor is TextBox { AcceptsReturn: true } && Keyboard.Modifiers == ModifierKeys.Shift;
            if (!ownEnter && _controller.EditorKey(KeyOf(key, command: false), Modifiers))
            {
                e.Handled = true;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || !IsKeyboardFocused)
        {
            // (a control in a cell has its own keys)
            return;
        }

        if (e.Key == Key.Escape && _press is not null)
        {
            // Nothing has moved yet.
            if (_press.Hit is { Area: TreeDataGridHitTestArea.ColumnResizeGrip, Column: { } resized })
            {
                resized.Definition.Width = Math.Round(_press.Width);
            }

            CancelPress();
            e.Handled = true;
            return;
        }

        TreeDataGridModifiers keys = Modifiers;
        TreeDataGridKey key = KeyOf(e.Key == Key.System ? e.SystemKey : e.Key, keys.Command);
        if (key == TreeDataGridKey.None)
        {
            return;
        }

        _usesColumns = (keys.Command && key is TreeDataGridKey.Forward or TreeDataGridKey.Backward or TreeDataGridKey.Plus or TreeDataGridKey.Minus) || key == TreeDataGridKey.F3
            || (_usesColumns && key is TreeDataGridKey.Up or TreeDataGridKey.Down);
        if (_controller.KeyDown(key, keys))
        {
            e.Handled = true;
            Redraw();
            NotifyFocus();
        }
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnTextInput(e);
        if (!e.Handled && IsKeyboardFocused && _controller.Type(e.Text))
        {
            e.Handled = true;
            NotifyFocus();
        }
    }

    /// <inheritdoc/>
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        Redraw();
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnGotKeyboardFocus(e);
        Redraw();
        if (e.NewFocus == this)
        {
            NotifyFocus();
            return;
        }

        // With the focus in a cell its row is selected.
        for (DependencyObject? up = e.NewFocus as DependencyObject; up is not null && up != this; up = up is Visual ? VisualTreeHelper.GetParent(up) : LogicalTreeHelper.GetParent(up))
        {
            if (up is TreeDataGridCell { Row: { } row, Column: { } column, IsEditing: false })
            {
                if (!_source.IsCellSelected(row, column.Definition))
                {
                    _source.UserSelect(row, column.Definition, toggle: false, extend: false);
                }

                break;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Redraw();
    }
}
