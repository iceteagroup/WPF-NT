// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
namespace WpfNt.Platform.Mobile;

/// <summary>The commands of the system's text edit menu.</summary>
internal enum TextEditCommand
{
    Cut,
    Copy,
    Paste,
    SelectAll,
}

/// <summary>
/// The system's floating edit menu of text over a WPF window (Android's text toolbar, iOS's edit menu), for
/// <see cref="TextSelectionUi"/>. Called on the UI thread.
/// </summary>
internal interface ITextEditMenu
{
    /// <summary>Gets the color of the selection handles (the system's accent).</summary>
    Color Accent { get; }

    /// <summary>
    /// Shows (or moves) the menu next to <paramref name="bounds"/> (logical units of the window whose client is
    /// <paramref name="source"/>) with the commands that apply; <paramref name="execute"/> runs a command chosen, on the
    /// UI thread.
    /// </summary>
    void Show(PresentationSource source, Rect bounds, (bool Cut, bool Copy, bool Paste, bool SelectAll) items, Action<TextEditCommand> execute);

    /// <summary>Removes the menu.</summary>
    void Hide();

    /// <summary>Hides the menu for a while (a handle is dragged) or shows it again.</summary>
    void SetDragging(bool dragging);

    /// <summary>Writes a diagnostic line (the platform's log).</summary>
    void Trace(string message);
}

/// <summary>
/// The system's text selection for WPF text editors on Android and iOS (instead of WPF's context menu on a long press):
/// in a <see cref="TextBox"/> or a <see cref="RichTextBox"/> a long press selects the word under the finger (or places
/// the caret in empty text) and shows selection handles, drawn in the system's accent color and dragged with the finger
/// (a WPF adorner over the editor), and the system's edit menu (<see cref="ITextEditMenu"/>: Cut, Copy, Paste, Select
/// all, as the platform draws them), which acts through WPF's commands. In a <see cref="PasswordBox"/> (whose text WPF
/// does not expose) the long press shows the menu with Paste and Select all, and Select all selects the password,
/// without handles, Cut or Copy (as the system's password fields). The selection UI goes away when the selection
/// collapses, the editor loses the focus, or the menu acted. <see cref="NativeUI.TextSelection"/> set to
/// <see cref="NativeUIMode.Nt"/> turns it off (WPF's context menu opens instead).
/// </summary>
internal sealed class TextSelectionUi
{
    private readonly ITextEditMenu _menu;
    private readonly Color _accent;
    private Editor? _editor;
    private HandleAdorner? _adorner;
    private bool _dragging;
    private bool _updating;

    internal TextSelectionUi(ITextEditMenu menu)
    {
        _menu = menu;
        _accent = menu.Accent;
    }

    /// <summary>Gets whether a selection UI is shown.</summary>
    internal bool IsShown => _editor is not null;

    /// <summary>A long press at a point of a window (logical units, UI thread): true when it was over a text editor.</summary>
    internal bool OnLongPress(object? windowClient, double x, double y)
    {
        if (windowClient is not PresentationSource { RootVisual: Visual root } || FindEditor(root, new Point(x, y)) is not { } editor)
        {
            return false;
        }

        editor.Control.Focus();
        if (!editor.HasHandles)
        {
            // A password box: the toolbar alone (Paste, Select all).
            Show(editor, -1, -1);
            return true;
        }

        Point local = root.TransformToDescendant(editor.Control)?.Transform(new Point(x, y)) ?? new Point(x, y);
        int index = editor.IndexFromPoint(local);
        if (index < 0)
        {
            index = editor.End(document: true);
        }

        // The word under the finger, else the caret there (Android's insertion toolbar).
        (int start, int end) = editor.WordAt(index);
        Show(editor, start, end);
        return true;
    }

    private static Editor? FindEditor(Visual root, Point point)
    {
        // What the mouse would hit (a collapsed overlay that was shown once is skipped).
        for (DependencyObject? d = TouchHitTest.HitTest(root, point); d is not null; d = TouchHitTest.Parent(d))
        {
            switch (d)
            {
                case TextBox box:
                    return box.IsEnabled ? new TextBoxEditor(box) : null;
                case RichTextBox rich:
                    return rich.IsEnabled ? new RichTextBoxEditor(rich) : null;
                case PasswordBox password:
                    return password.IsEnabled ? new PasswordEditor(password) : null;
            }
        }

        return null;
    }

    private void Show(Editor editor, int start, int end)
    {
        Hide();
        _editor = editor;
        if (editor.HasHandles)
        {
            _updating = true;
            try
            {
                editor.Select(start, end);
            }
            finally
            {
                _updating = false;
            }

            if (OutermostLayer(editor.Control) is { } layer)
            {
                _adorner = new HandleAdorner(this, editor, _accent);
                layer.Add(_adorner);
            }
        }

        editor.Attach(OnSelectionChanged);
        editor.Control.LostKeyboardFocus += OnLostFocus;
        editor.Control.LayoutUpdated += OnLayoutUpdated;
        UpdateToolbar();
    }

    // The window's adorner layer (the handles reach below the editor, over its neighbors), not one in a template.
    private static AdornerLayer? OutermostLayer(Visual element)
    {
        AdornerLayer? outermost = null;
        for (Visual? v = element; v is not null; v = VisualTreeHelper.GetParent(v) as Visual)
        {
            if (AdornerLayer.GetAdornerLayer(v) is { } layer)
            {
                outermost = layer;
            }
        }

        return outermost;
    }

    /// <summary>Removes the handles and the toolbar (UI thread).</summary>
    internal void Hide()
    {
        if (_editor is { } editor)
        {
            editor.Detach();
            editor.Control.LostKeyboardFocus -= OnLostFocus;
            editor.Control.LayoutUpdated -= OnLayoutUpdated;
            if (_adorner is not null)
            {
                (VisualTreeHelper.GetParent(_adorner) as AdornerLayer)?.Remove(_adorner);
            }
        }

        _editor = null;
        _adorner = null;
        _menu.Hide();
    }

    private void OnSelectionChanged()
    {
        if (_updating || _editor is not { } editor)
        {
            return;
        }

        // A tap (the selection collapsed), typing: the selection UI goes.
        if (editor.HasHandles && editor.Start() == editor.End() && !_dragging)
        {
            Hide();
            return;
        }

        if (!editor.HasHandles)
        {
            // Typing in a password box ends it; Select all (the toolbar's) changes nothing visible here.
            if (!editor.SelectingAll)
            {
                Hide();
            }

            return;
        }

        _adorner?.InvalidateVisual();
        if (!_dragging)
        {
            UpdateToolbar();
        }
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Hide();

    private Rect _lastBounds;

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        // Scrolled or moved: the handles and the toolbar follow.
        if (_editor is not null && SelectionBounds() is { } bounds && bounds != _lastBounds)
        {
            _adorner?.InvalidateVisual();
            if (!_dragging)
            {
                UpdateToolbar();
            }
        }
    }

    /// <summary>The selection's (or caret's) bounds in the editor, or null when it is scrolled out of view.</summary>
    internal (Rect Start, Rect End)? Edges()
    {
        if (_editor is not { HasHandles: true } editor)
        {
            return null;
        }

        Rect a = editor.RectAt(editor.Start());
        Rect b = editor.RectAt(editor.End());
        if (a.IsEmpty || b.IsEmpty)
        {
            return null;
        }

        return (a, b);
    }

    private Rect? SelectionBounds()
    {
        if (_editor is { HasHandles: false } editor)
        {
            // A password box: the toolbar over the box.
            return new Rect(0, 0, editor.Control.ActualWidth, editor.Control.ActualHeight);
        }

        if (Edges() is not { } edges)
        {
            return null;
        }

        return Rect.Union(edges.Start, edges.End);
    }

    // The edit menu next to the selection, with the commands that apply.
    private void UpdateToolbar()
    {
        if (_editor is not { } editor || SelectionBounds() is not { } bounds
            || PresentationSource.FromVisual(editor.Control) is not { RootVisual: Visual root } source)
        {
            return;
        }

        _lastBounds = bounds;

        // The handles are part of the content (as the system's text views): a menu below the selection does not cover them.
        if (editor.HasHandles)
        {
            bounds.Height += HandleAdorner.Height;
        }

        Rect inRoot = editor.Control.TransformToAncestor(root).TransformBounds(bounds);
        bool hasSelection = editor.HasHandles && editor.Start() != editor.End();
        bool editable = !editor.IsReadOnly;
        bool canPaste = editable && Clipboard.ContainsText();
        var items = (Cut: hasSelection && editable, Copy: hasSelection, Paste: canPaste, SelectAll: editor.CanSelectAll);
        _menu.Show(source, inRoot, items, Execute);
    }

    // UI thread: a menu command, through WPF's commands.
    private void Execute(TextEditCommand id)
    {
        if (_editor is not { } editor)
        {
            return;
        }

        IInputElement target = editor.Control;
        RoutedUICommand? command = id switch
        {
            TextEditCommand.Cut => ApplicationCommands.Cut,
            TextEditCommand.Copy => ApplicationCommands.Copy,
            TextEditCommand.Paste => ApplicationCommands.Paste,
            TextEditCommand.SelectAll => ApplicationCommands.SelectAll,
            _ => null,
        };
        if (command is null || !command.CanExecute(null, target))
        {
            return;
        }

        if (command == ApplicationCommands.SelectAll)
        {
            editor.SelectAll();
            if (editor.HasHandles)
            {
                return;
            }

            // A password box keeps the toolbar (Paste replaces the password); nothing else to show.
            UpdateToolbar();
            return;
        }

        command.Execute(null, target);
        if (command == ApplicationCommands.Copy)
        {
            // As Android: the selection collapses at its end after a copy.
            editor.Select(editor.End(), editor.End());
        }

        Hide();
    }

    /// <summary>A text editor the selection UI works on: offsets, positions and the selection (UI thread).</summary>
    private abstract class Editor
    {
        protected Editor(Control control) => Control = control;

        /// <summary>Gets the editor.</summary>
        internal Control Control { get; }

        /// <summary>Gets whether the selection has handles (the editor exposes text positions).</summary>
        internal virtual bool HasHandles => true;

        /// <summary>Gets whether the editor is read-only.</summary>
        internal abstract bool IsReadOnly { get; }

        /// <summary>Gets whether Select all would select more than is selected.</summary>
        internal abstract bool CanSelectAll { get; }

        /// <summary>Gets whether <see cref="SelectAll"/> is running.</summary>
        internal bool SelectingAll { get; private set; }

        private RoutedEventHandler? _changed;

        /// <summary>Calls <paramref name="changed"/> when the selection changes (until <see cref="Detach"/>).</summary>
        internal void Attach(Action changed)
        {
            Detach();
            _changed = (s, e) => changed();
            Subscribe(_changed, true);
        }

        internal void Detach()
        {
            if (_changed is not null)
            {
                Subscribe(_changed, false);
                _changed = null;
            }
        }

        protected abstract void Subscribe(RoutedEventHandler handler, bool add);

        /// <summary>The selection's start offset.</summary>
        internal abstract int Start();

        /// <summary>The selection's end offset (with <paramref name="document"/>: the end of the text).</summary>
        internal abstract int End(bool document = false);

        /// <summary>Selects from one offset to another.</summary>
        internal abstract void Select(int start, int end);

        /// <summary>The offset at a point of the editor (snapped to the text), or -1.</summary>
        internal abstract int IndexFromPoint(Point point);

        /// <summary>The caret rectangle at an offset, in the editor's coordinates (empty when out of view).</summary>
        internal abstract Rect RectAt(int index);

        /// <summary>The word around an offset (letters and digits), or the offset itself.</summary>
        internal abstract (int Start, int End) WordAt(int index);

        internal void SelectAll()
        {
            SelectingAll = true;
            try
            {
                SelectAllCore();
            }
            finally
            {
                SelectingAll = false;
            }
        }

        protected abstract void SelectAllCore();

        protected static (int Start, int End) Word(string text, int index)
        {
            index = Math.Clamp(index, 0, text.Length);
            int start = index, end = index;
            while (start > 0 && char.IsLetterOrDigit(text[start - 1]))
            {
                start--;
            }

            while (end < text.Length && char.IsLetterOrDigit(text[end]))
            {
                end++;
            }

            if (end == start && index < text.Length && char.IsLetterOrDigit(text[index]))
            {
                end = index + 1;
            }

            return (start, end);
        }
    }

    // A TextBox: character offsets.
    private sealed class TextBoxEditor(TextBox box) : Editor(box)
    {
        internal override bool IsReadOnly => box.IsReadOnly;

        internal override bool CanSelectAll => (box.Text ?? string.Empty).Length > 0 && box.SelectionLength < box.Text!.Length;

        protected override void Subscribe(RoutedEventHandler handler, bool add)
        {
            if (add)
            {
                box.SelectionChanged += handler;
            }
            else
            {
                box.SelectionChanged -= handler;
            }
        }

        internal override int Start() => box.SelectionStart;

        internal override int End(bool document = false) => document ? (box.Text ?? string.Empty).Length : box.SelectionStart + box.SelectionLength;

        internal override void Select(int start, int end)
        {
            int length = (box.Text ?? string.Empty).Length;
            start = Math.Clamp(start, 0, length);
            end = Math.Clamp(end, start, length);
            box.Select(start, end - start);
        }

        internal override int IndexFromPoint(Point point) => box.GetCharacterIndexFromPoint(point, snapToText: true);

        internal override Rect RectAt(int index) => box.GetRectFromCharacterIndex(index);

        internal override (int Start, int End) WordAt(int index) => Word(box.Text ?? string.Empty, index);

        protected override void SelectAllCore() => box.SelectAll();
    }

    // A RichTextBox: symbol offsets from the document's start (TextPointer.GetOffsetToPosition).
    private sealed class RichTextBoxEditor(RichTextBox box) : Editor(box)
    {
        private TextPointer Origin => box.Document.ContentStart;

        internal override bool IsReadOnly => box.IsReadOnly;

        internal override bool CanSelectAll =>
            !new TextRange(box.Document.ContentStart, box.Document.ContentEnd).IsEmpty
            && (box.Selection.Start.CompareTo(box.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward)) > 0
                || box.Selection.End.CompareTo(box.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)) < 0);

        protected override void Subscribe(RoutedEventHandler handler, bool add)
        {
            if (add)
            {
                box.SelectionChanged += handler;
            }
            else
            {
                box.SelectionChanged -= handler;
            }
        }

        internal override int Start() => Origin.GetOffsetToPosition(box.Selection.Start);

        internal override int End(bool document = false) => Origin.GetOffsetToPosition(document ? box.Document.ContentEnd : box.Selection.End);

        private TextPointer At(int offset) =>
            (Origin.GetPositionAtOffset(Math.Max(0, offset)) ?? box.Document.ContentEnd).GetInsertionPosition(LogicalDirection.Forward);

        internal override void Select(int start, int end) => box.Selection.Select(At(start), At(Math.Max(start, end)));

        internal override int IndexFromPoint(Point point) =>
            box.GetPositionFromPoint(point, snapToText: true) is { } position ? Origin.GetOffsetToPosition(position) : -1;

        internal override Rect RectAt(int index) => At(index).GetCharacterRect(LogicalDirection.Forward);

        internal override (int Start, int End) WordAt(int index)
        {
            // The word inside the run of text at the offset.
            TextPointer position = At(index);
            string before = position.GetTextInRun(LogicalDirection.Backward);
            string after = position.GetTextInRun(LogicalDirection.Forward);
            (int start, int end) = Word(before + after, before.Length);
            return (index - (before.Length - start), index + (end - before.Length));
        }

        protected override void SelectAllCore() => box.SelectAll();
    }

    // A PasswordBox: no text positions; the toolbar's Paste and Select all.
    private sealed class PasswordEditor(PasswordBox box) : Editor(box)
    {
        internal override bool HasHandles => false;

        internal override bool IsReadOnly => false;

        internal override bool CanSelectAll => box.Password.Length > 0;

        protected override void Subscribe(RoutedEventHandler handler, bool add)
        {
            if (add)
            {
                box.PasswordChanged += handler;
            }
            else
            {
                box.PasswordChanged -= handler;
            }
        }

        internal override int Start() => 0;

        internal override int End(bool document = false) => 0;

        internal override void Select(int start, int end)
        {
        }

        internal override int IndexFromPoint(Point point) => -1;

        internal override Rect RectAt(int index) => Rect.Empty;

        internal override (int Start, int End) WordAt(int index) => (0, 0);

        protected override void SelectAllCore() => box.SelectAll();
    }

    /// <summary>The selection handles over the editor: teardrops, dragged with a finger.</summary>
    private sealed class HandleAdorner : Adorner
    {
        private const double Radius = 11;

        /// <summary>The height of a handle below its anchor.</summary>
        internal const double Height = Radius * 2.6;

        private readonly TextSelectionUi _ui;
        private readonly Editor _editor;
        private readonly Control _box;
        private readonly Brush _brush;
        private int _dragged;
        private double _grabOffsetY;

        internal HandleAdorner(TextSelectionUi ui, Editor editor, Color accent)
            : base(editor.Control)
        {
            _ui = ui;
            _editor = editor;
            _box = editor.Control;
            _brush = new SolidColorBrush(accent);
            _brush.Freeze();
            IsClipEnabled = false;
        }

        private (Point Start, Point End, bool Insertion)? Anchors()
        {
            if (_ui.Edges() is not { } edges)
            {
                return null;
            }

            return (edges.Start.BottomLeft, edges.End.BottomLeft, _editor.Start() == _editor.End());
        }

        private bool Visible(Point anchor) =>
            anchor.X >= -1 && anchor.X <= _box.ActualWidth + 1 && anchor.Y >= 0 && anchor.Y <= _box.ActualHeight + 1;

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (Anchors() is not { } anchors)
            {
                return;
            }

            if (anchors.Insertion)
            {
                if (Visible(anchors.Start))
                {
                    drawingContext.DrawGeometry(_brush, null, Handle(anchors.Start, 0));
                }

                return;
            }

            if (Visible(anchors.Start))
            {
                drawingContext.DrawGeometry(_brush, null, Handle(anchors.Start, -1));
            }

            if (Visible(anchors.End))
            {
                drawingContext.DrawGeometry(_brush, null, Handle(anchors.End, 1));
            }
        }

        // A teardrop below the anchor: its point at the anchor (left handle: up-right; right: up-left; caret: up).
        private static Geometry Handle(Point anchor, int side)
        {
            double r = Radius;
            Point center = side switch
            {
                < 0 => new Point(anchor.X - r, anchor.Y + r),
                > 0 => new Point(anchor.X + r, anchor.Y + r),
                _ => new Point(anchor.X, anchor.Y + (r * 1.41)),
            };
            Geometry circle = new EllipseGeometry(center, r, r);
            Geometry corner = side switch
            {
                < 0 => new RectangleGeometry(new Rect(anchor.X - r, anchor.Y, r, r)),
                > 0 => new RectangleGeometry(new Rect(anchor.X, anchor.Y, r, r)),
                _ => new RectangleGeometry(new Rect(anchor.X - (r * 0.7), anchor.Y + (r * 0.7), r * 1.4, r * 1.4), 0, 0, new RotateTransform(45, anchor.X, anchor.Y + (r * 1.41))),
            };
            Geometry handle = Geometry.Combine(circle, corner, GeometryCombineMode.Union, null);
            handle.Freeze();
            return handle;
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
            Which(hitTestParameters.HitPoint) != 0 ? new PointHitTestResult(this, hitTestParameters.HitPoint) : null;

        // The handle under a point: -1 start, 1 end, 2 the caret's, 0 none (a generous touch target around each).
        private int Which(Point point)
        {
            if (Anchors() is not { } anchors)
            {
                return 0;
            }

            double reach = Radius * 2.4;
            static double Distance(Point a, Point b) => (a - b).Length;
            if (anchors.Insertion)
            {
                return Distance(point, new Point(anchors.Start.X, anchors.Start.Y + Radius * 1.4)) < reach ? 2 : 0;
            }

            double toStart = Distance(point, new Point(anchors.Start.X - Radius, anchors.Start.Y + Radius));
            double toEnd = Distance(point, new Point(anchors.End.X + Radius, anchors.End.Y + Radius));
            if (Math.Min(toStart, toEnd) > reach)
            {
                return 0;
            }

            return toStart <= toEnd ? -1 : 1;
        }

        protected override void OnTouchDown(TouchEventArgs e)
        {
            Point p = e.GetTouchPoint(_box).Position;
            _dragged = Which(p);
            if (_dragged == 0 || Anchors() is not { } anchors)
            {
                return;
            }

            Point anchor = _dragged == 1 ? anchors.End : anchors.Start;
            Rect line = _editor.RectAt(_dragged == 1 ? _editor.End() : _editor.Start());
            _grabOffsetY = p.Y - (anchor.Y - (line.Height / 2));
            _ui._dragging = true;
            CaptureTouch(e.TouchDevice);
            _ui._menu.SetDragging(true);
            e.Handled = true;
        }

        protected override void OnTouchMove(TouchEventArgs e)
        {
            if (_dragged == 0 || e.TouchDevice.Captured != this)
            {
                return;
            }

            // The moves queued while the selection is updated collapse into one update to the latest point (a slow
            // device keeps up with the finger).
            _pending = e.GetTouchPoint(_box).Position;
            if (!_moveScheduled)
            {
                _moveScheduled = true;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(MoveTo));
            }

            e.Handled = true;
        }

        private Point _pending;
        private bool _moveScheduled;

        private void MoveTo()
        {
            _moveScheduled = false;
            if (_dragged == 0)
            {
                return;
            }

            Point p = _pending;
            int index = _editor.IndexFromPoint(new Point(p.X, p.Y - _grabOffsetY));
            _ui._menu.Trace($"selection handle {_dragged} at {p.X:0},{p.Y:0}: index {index}");

            if (index < 0)
            {
                return;
            }

            int start = _editor.Start();
            int end = _editor.End();
            if (_dragged == 2)
            {
                start = end = index;
            }
            else if (_dragged < 0)
            {
                start = Math.Min(index, end - 1);
            }
            else
            {
                end = Math.Max(index, start + 1);
            }

            int last = _editor.End(document: true);
            start = Math.Clamp(start, 0, last);
            end = Math.Clamp(end, start, last);
            if (start != _editor.Start() || end != _editor.End())
            {
                _editor.Select(start, end);
                InvalidateVisual();
            }
        }

        protected override void OnTouchUp(TouchEventArgs e)
        {
            if (_dragged == 0)
            {
                return;
            }

            MoveTo();
            _dragged = 0;
            _ui._dragging = false;
            ReleaseTouchCapture(e.TouchDevice);
            InvalidateVisual();
            _ui.UpdateToolbar();
            _ui._menu.SetDragging(false);
            e.Handled = true;
        }
    }
}
