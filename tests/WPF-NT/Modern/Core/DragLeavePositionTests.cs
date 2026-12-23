// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>Where the mouse is in <see cref="DragDrop.DragLeaveEvent"/>.</summary>
public sealed class DragLeavePositionTests : ModernTest
{
    [Test]
    public void DragLeave_TellsThePositionOfTheMouse()
    {
        var left = new Border { Width = 100, Height = 100, Background = Brushes.Red, AllowDrop = true };
        var right = new Border { Width = 100, Height = 100, Background = Brushes.Blue, AllowDrop = true };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { left, right } };
        HeadlessWindow window = Host(panel, 400, 300);
        var leaves = new List<string>();
        foreach (Border border in new[] { left, right })
        {
            border.DragLeave += (s, e) =>
            {
                Point own = e.GetPosition((IInputElement)s), other = e.GetPosition(panel);
                leaves.Add($"{(s == left ? "left" : "right")} {own.X:0},{own.Y:0} {other.X:0},{other.Y:0}");
            };
        }

        window.DragFilesEnter(50, 40);
        window.DragFilesOver(110, 45);
        Equal("left 110,45 110,45", string.Join(" | ", leaves));

        leaves.Clear();
        window.DragFilesOver(250, 60);
        Equal("right 150,60 250,60", string.Join(" | ", leaves));

        leaves.Clear();
        window.DragFilesOver(150, 70);
        window.DragFilesLeave();
        Equal("right 50,70 150,70", string.Join(" | ", leaves));
    }
}
