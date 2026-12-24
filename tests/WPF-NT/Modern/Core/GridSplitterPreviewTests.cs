// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="GridSplitter"/> with a preview in a window without an <see cref="AdornerDecorator"/>.</summary>
public sealed class GridSplitterPreviewTests : ModernTest
{
    [Test]
    public void PreviewWithoutAdornerLayer_ResizesOnRelease()
    {
        var splitter = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Right, ShowsPreview = true };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(100) }, new ColumnDefinition { Width = new GridLength(100) } }, Children = { splitter } };
        var window = new Window
        {
            Width = 300,
            Height = 100,
            Content = grid,
            Template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate TargetType='Window' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ContentPresenter/></ControlTemplate>"),
        };
        window.Show();
        try
        {
            DoEvents();
            splitter.RaiseEvent(new DragStartedEventArgs(0, 0));
            splitter.RaiseEvent(new DragDeltaEventArgs(20, 0));
            Near(100, grid.ColumnDefinitions[0].Width.Value);
            splitter.RaiseEvent(new DragCompletedEventArgs(20, 0, false));
            Near(120, grid.ColumnDefinitions[0].Width.Value);

            splitter.RaiseEvent(new DragStartedEventArgs(0, 0));
            splitter.RaiseEvent(new DragDeltaEventArgs(20, 0));
            splitter.CancelDrag();
            splitter.RaiseEvent(new DragCompletedEventArgs(20, 0, true));
            DoEvents();
        }
        finally
        {
            window.Close();
        }
    }
}
