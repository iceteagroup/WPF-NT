// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ThemeBuilder.Controls;

/// <summary>
/// A text box whose text is taken when the user is done with it: Enter or leaving it reports
/// <see cref="Committed"/> (if the text changed), Escape restores the text it was given.
/// </summary>
public sealed class CommitBox : TextBox
{
    private string _given = "";

    public CommitBox()
    {
        VerticalContentAlignment = VerticalAlignment.Center;
    }

    /// <summary>Raised with the text when the user is done changing it.</summary>
    public event EventHandler<string> Committed;

    /// <summary>Shows a value (unless the user is typing in the box).</summary>
    public void Show(string value)
    {
        value ??= "";
        if (IsKeyboardFocusWithin && Text != _given)
        {
            return;
        }

        _given = value;
        if (Text != value)
        {
            Text = value;
        }
    }

    /// <summary>Takes the text as if the user pressed Enter (the self-test types into boxes).</summary>
    public void Commit()
    {
        if (Text != _given)
        {
            _given = Text;
            Committed?.Invoke(this, Text);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !AcceptsReturn)
        {
            Commit();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && Text != _given)
        {
            Text = _given;
            SelectAll();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Commit();
    }
}

/// <summary>Small layout helpers of the editors.</summary>
public static class Ui
{
    public static readonly FontFamily Mono = new("Cascadia Mono, DejaVu Sans Mono, Consolas, Liberation Mono, monospace");

    public static TextBlock Heading(string text, double top = 14) => new()
    {
        Text = text,
        FontSize = 17,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, top, 0, 8),
    };

    public static TextBlock Note(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.7,
        Margin = new Thickness(0, 4, 0, 6),
    };

    /// <summary>A label and an editor in a row (the label column 150 wide).</summary>
    public static Grid Field(string label, UIElement editor, double labelWidth = 150)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(labelWidth) }, new ColumnDefinition() } };
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }

    /// <summary>A horizontal row of elements with a gap.</summary>
    public static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (UIElement child in children)
        {
            if (child is FrameworkElement fe && fe.Margin == default)
            {
                fe.Margin = new Thickness(0, 0, 6, 0);
            }

            row.Children.Add(child);
        }

        return row;
    }

    /// <summary>A grid row of cells with fixed column widths (null: the rest).</summary>
    public static Grid Cells(double?[] widths, params UIElement[] cells)
    {
        var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        foreach (double? w in widths)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w is double d ? new GridLength(d) : new GridLength(1, GridUnitType.Star) });
        }

        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] is null)
            {
                continue;
            }

            Grid.SetColumn(cells[i], i);
            if (cells[i] is FrameworkElement fe && fe.Margin == default)
            {
                fe.Margin = new Thickness(0, 0, 6, 0);
            }

            fe_VerticalCenter(cells[i]);
            grid.Children.Add(cells[i]);
        }

        return grid;
    }

    private static void fe_VerticalCenter(UIElement element)
    {
        if (element is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
    }

    /// <summary>A small text button (reset, remove).</summary>
    public static Button SmallButton(string text, string tip) => new()
    {
        Content = text,
        ToolTip = tip,
        Padding = new Thickness(6, 1, 6, 1),
        MinWidth = 0,
    };

    /// <summary>A text block for a base value, dimmed.</summary>
    public static TextBlock Dim(string text = "") => new()
    {
        Text = text,
        Opacity = 0.6,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A scrolling page with a padded stack.</summary>
    public static (ScrollViewer Page, StackPanel Stack) Page()
    {
        var stack = new StackPanel { Margin = new Thickness(16, 6, 16, 16) };
        return (new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, stack);
    }
}
