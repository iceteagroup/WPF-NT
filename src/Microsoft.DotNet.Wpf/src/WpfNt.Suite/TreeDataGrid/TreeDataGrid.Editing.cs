// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls.Suite;

// The editor in a cell, and what is drawn above the rows.
public partial class TreeDataGrid
{
    private static readonly ControlTemplate s_editorTemplate = MakeEditorTemplate();

    private TreeDataGridCell? _editorCell;

    /// <summary>What is wrong with the text in the editor.</summary>
    internal string? EditorError { get; private set; }

    /// <summary>Only the text: the cell draws the frame.</summary>
    private static ControlTemplate MakeEditorTemplate()
    {
        ControlTemplate template = new(typeof(TextBox)) { VisualTree = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost") };
        template.VisualTree.SetValue(FocusableProperty, false);
        template.VisualTree.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        template.VisualTree.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        template.Seal();
        return template;
    }

    bool ITreeDataGridView.OpenEditor(TreeDataGridCellInfo cell, string? text)
    {
        EnsureLayout();
        if (_controller.ViewColumn(cell.Column) is not TreeDataGridColumn column || _body.ElementOf(cell.Row)?.GetOrMake(column) is not TreeDataGridCell shown)
        {
            return false;
        }

        EditorError = null;
        FrameworkElement editor;
        if (column is TreeDataGridTemplateColumn templated)
        {
            if (templated.EditingTemplate is not { } template)
            {
                return false;
            }

            editor = new ContentPresenter { ContentTemplate = template, Content = cell.Row.Item };
        }
        else
        {
            bool wraps = cell.Column.WrapsText;
            editor = new TextBox
            {
                Style = null,
                Template = s_editorTemplate,
                Text = text ?? cell.Column.GetEditText(cell.Row),
                FontFamily = shown.FontFamily,
                FontSize = shown.FontSize,
                FontStyle = shown.FontStyle,
                FontWeight = shown.FontWeight,
                Foreground = Palette.Text,
                CaretBrush = Palette.Text,
                SelectionBrush = Palette.Accent,
                Background = Brushes.Transparent,
                BorderThickness = default,
                MinHeight = 0,
                Padding = new Thickness(Math.Max(0, shown.Padding.Left - 4), wraps ? 3 : 0, Math.Max(0, shown.Padding.Right - 4), 0),
                VerticalContentAlignment = wraps ? VerticalAlignment.Top : VerticalAlignment.Center,
                AcceptsReturn = wraps,
                TextWrapping = wraps ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextAlignment = TreeDataGridCell.AlignmentOf(column.TextAlignment),
                Language = Language,
            };
        }

        AutomationProperties.SetName(editor, cell.Column.HeaderText);
        _editorCell = shown;
        shown.Edit(editor);
        EnsureLayout();
        FocusEditor(editor);
        if (editor is TextBox box)
        {
            if (text is null)
            {
                box.SelectAll();
            }
            else
            {
                box.CaretIndex = text.Length;
            }
        }

        editor.LostKeyboardFocus += OnEditorLostFocus;
        return true;
    }

    private void FocusEditor(FrameworkElement editor)
    {
        if (!IsVisible)
        {
            return;
        }

        if (!editor.Focusable || !editor.Focus())
        {
            editor.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            if (editor.IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox inner)
            {
                inner.SelectAll();
            }
        }
    }

    private void OnEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Within the editor, to its menu or its list, or to another window it goes on.
        if (sender is FrameworkElement editor && editor == _editorCell?.Editor && e.NewFocus is DependencyObject now && !IsWithin(now, editor))
        {
            _controller.EndEdit(cancel: false);
        }
    }

    private static bool IsWithin(DependencyObject? element, DependencyObject parent)
    {
        for (int i = 0; element is not null && i < 200; i++)
        {
            if (element == parent || (element is ContextMenu { PlacementTarget: { } target } && IsWithin(target, parent)))
            {
                return true;
            }

            element = (element is Visual or Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element) ?? (element as FrameworkElement)?.TemplatedParent;
        }

        return false;
    }

    object? ITreeDataGridView.EditorValue => (_editorCell?.Editor as TextBox)?.Text;

    void ITreeDataGridView.CloseEditor()
    {
        if (_editorCell is not { } cell)
        {
            return;
        }

        FrameworkElement? editor = cell.Editor;
        bool focused = editor?.IsKeyboardFocusWithin == true;
        if (editor is not null)
        {
            editor.LostKeyboardFocus -= OnEditorLostFocus;
        }

        _editorCell = null;
        EditorError = null;
        if (focused)
        {
            Focus();
        }

        cell.EndEdit();
        if (cell.Row is { } row)
        {
            _body.OnRowChanged(row);
        }

        _overlay.InvalidateVisual();
    }

    void ITreeDataGridView.ShowEditorError(string message)
    {
        EditorError = message;
        if (_editorCell is { Editor: { } editor } cell)
        {
            AutomationProperties.SetHelpText(editor, message);
            cell.InvalidateVisual();
        }

        _overlay.InvalidateVisual();
    }

    // ---- Above the rows ----

    internal void PaintOverlay(DrawingContext g, Vector origin)
    {
        Rect body = BodyBounds;
        if (body.Width <= 0 || body.Height <= 0)
        {
            return;
        }

        g.PushTransform(new TranslateTransform(-origin.X, -origin.Y));
        g.PushClip(new RectangleGeometry(body));
        TreeDataGridPalette colors = Palette;
        if (_body.Heights.Count == 0 && EmptyText is { Length: > 0 } empty)
        {
            FormattedText text = TextOf(empty, this, colors.Dim);
            text.MaxTextWidth = Math.Max(1, body.Width - 24);
            text.TextAlignment = TextAlignment.Center;
            DrawText(g, text, new Point(body.X + 12, body.Y + Math.Max(4, (body.Height - text.Height) / 2)));
        }

        if (_body.HorizontalOffset > 0 && _body.FrozenWidth > 0)
        {
            g.DrawRectangle(TreeDataGridPalette.Mix(colors.Text, colors.Back, 0.3), null, new Rect(body.X + _body.FrozenWidth - 1, body.Y, 1, body.Height));
        }

        PaintDrop(g, colors, body);
        PaintError(g, colors, body);
        g.Pop();
        g.Pop();
    }

    private void PaintDrop(DrawingContext g, TreeDataGridPalette colors, Rect body)
    {
        if (_drop is not { Position: not TreeDataGridDropPosition.None } drop)
        {
            return;
        }

        if (drop.Position == TreeDataGridDropPosition.Inside && drop.TargetRow is { Index: >= 0 } into)
        {
            (double top, double bottom) = _body.PlaceOf(into.Index);
            Rect row = new(body.X + 1, body.Y + top + 0.5, Math.Max(0, body.Width - 2), Math.Max(0, bottom - top - 2));
            g.PushOpacity(0.16);
            g.DrawRectangle(colors.Accent, null, row);
            g.Pop();
            g.DrawRoundedRectangle(null, TreeDataGridPalette.Pen(colors.Accent, 2), row, 3, 3);
            return;
        }

        // The line begins at the level at which the rows will be.
        int level = 0;
        double y = Math.Min(body.Height - 2, _body.Heights.Total - _body.VerticalOffset - 1);
        if (drop.TargetRow is { Index: >= 0 } target)
        {
            int after = target.Index;
            while (drop.Position == TreeDataGridDropPosition.After && after + 1 < _source.Rows.Count && _source.Rows[after + 1].IsDescendantOf(target))
            {
                after++;
            }

            (level, y) = (target.Level, drop.Position == TreeDataGridDropPosition.Before ? _body.PlaceOf(target.Index).Top : _body.PlaceOf(after).Bottom);
        }

        ITreeDataGridViewColumn? column = _source.IsHierarchical ? _controller.ViewColumn(_controller.ExpanderColumn) : null;
        double from = column is null ? 0 : _body.PlaceOf(column).From + level * Indent + 4;
        y = Snap(Math.Clamp(y, 1, Math.Max(1, body.Height - 2)));
        g.DrawRectangle(colors.Accent, null, new Rect(body.X + from, body.Y + y - 1, Math.Max(0, body.Width - from), 2));
        g.DrawEllipse(colors.Back, TreeDataGridPalette.Pen(colors.Accent, 2), new Point(body.X + from, body.Y + y), 3, 3);
    }

    /// <summary>What is wrong with the text in the editor, below it.</summary>
    private void PaintError(DrawingContext g, TreeDataGridPalette colors, Rect body)
    {
        if (EditorError is not { } error || _editorCell is not { Row: { Index: >= 0 } row, Column: { } column })
        {
            return;
        }

        FormattedText text = TextOf(error, this, colors.Error);
        text.MaxTextWidth = Math.Max(60, Math.Min(320, body.Width - 20));
        double width = Math.Ceiling(text.WidthIncludingTrailingWhitespace) + 1;
        text.MaxTextWidth = width;
        (double top, double bottom) = _body.PlaceOf(row.Index);
        double x = Math.Clamp(_body.PlaceOf(column).From, 0, Math.Max(0, body.Width - width - 14));
        double height = text.Height + 8;
        double y = bottom + 1 + height > body.Height && top - height - 1 >= 0 ? top - height - 1 : bottom + 1;
        Rect bubble = new(body.X + x + 0.5, body.Y + y + 0.5, width + 13, height - 1);
        g.DrawRoundedRectangle(TreeDataGridPalette.Mix(colors.Error, colors.Back, 0.15), TreeDataGridPalette.Pen(colors.Error, 1), bubble, 3, 3);
        DrawText(g, text, new Point(bubble.X + 6.5, bubble.Y + 3.5));
    }
}
