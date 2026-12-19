// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

public sealed class ChipLabelTests : VisualTest
{
    [Test]
    public void Defaults()
    {
        var chip = new ChipLabel();
        Equal(ChipVariant.Soft, chip.Variant);
        Equal(ChipTone.Neutral, chip.Tone);
        Equal(ChipShape.Pill, chip.Shape);
        Equal(ChipSize.Medium, chip.ChipSize);
        Equal("", chip.Text);
        Equal("", chip.Icon);
        Equal<string>(null, chip.CloseText);
        chip.Text = null;
        Equal("", chip.Text);
        Throws<ArgumentException>(() => chip.Tone = (ChipTone)42);
        Throws<ArgumentException>(() => chip.ChipSize = (ChipSize)42);
    }

    [Test]
    public void SizesToContent()
    {
        var chip = new ChipLabel { Text = "Ready" };
        Host(new StackPanel { Children = { chip } }, 300, 100);
        double plain = chip.ActualWidth;
        True(plain > 30 && plain < 80, $"width {plain}");
        True(chip.ActualHeight >= 20 && chip.ActualHeight <= 26, $"height {chip.ActualHeight}");
        chip.ShowDot = true;
        chip.Closable = true;
        DoEvents();
        Near(plain + 7 + 18 + 12, chip.ActualWidth, 1);
        chip.ChipSize = ChipSize.Large;
        DoEvents();
        True(chip.ActualHeight >= 30, $"large height {chip.ActualHeight}");
    }

    [Test]
    public void ClickTogglesSelection_CloseIsIndependent()
    {
        var chip = new ChipLabel { Text = "Healthy", Selectable = true, Closable = true, Width = 120, Height = 28 };
        var window = Host(new StackPanel { Children = { chip } }, 200, 60);
        int clicks = 0, closes = 0, changes = 0;
        chip.Click += (_, _) => clicks++;
        chip.CloseClick += (_, _) => closes++;
        chip.SelectedChanged += (_, _) => changes++;

        ClickAt(window, chip, new Point(30, 14));
        True(chip.Selected);
        Equal((1, 0, 1), (clicks, closes, changes));
        True(chip.IsKeyboardFocused);

        Rect close = chip.CloseBounds;
        Point closeCenter = new(close.X + (close.Width / 2), close.Y + (close.Height / 2));
        MoveTo(window, chip, closeCenter);
        True(chip.IsCloseHot);
        Equal("Close Healthy", chip.ToolTip as string);
        ClickAt(window, chip, closeCenter);
        Equal((1, 1, 1), (clicks, closes, changes));
        True(chip.Selected);

        Press(window, Key.Space);
        False(chip.Selected);
        Equal(2, clicks);

        Press(window, Key.Delete);
        Equal(2, closes);

        chip.IsEnabled = false;
        chip.PerformClick();
        Equal(2, clicks);
    }

    [Test]
    public void NotSelectable_ClickDoesNotSelect_CommandRuns()
    {
        var chip = new ChipLabel { Text = "Info" };
        int executed = 0;
        chip.Command = new Relay(_ => executed++);
        var window = Host(new StackPanel { Children = { chip } }, 200, 60);
        int clicks = 0;
        chip.Click += (_, _) => clicks++;
        ClickAt(window, chip, new Point(10, 10));
        Equal(1, clicks);
        Equal(1, executed);
        False(chip.Selected);
        chip.Selected = true;
        True(chip.Selected);
    }

    [Test]
    public void Snapshot()
    {
        Snap("ChipLabel", 560, 220, () =>
        {
            var panel = new StackPanel();
            panel.Children.Add(Row(12,
                new ChipLabel { Text = "Ready", Tone = ChipTone.Success, ShowDot = true },
                new ChipLabel { Text = "In review", Tone = ChipTone.Warning, ShowDot = true },
                new ChipLabel { Text = "Blocked", Tone = ChipTone.Danger, ShowDot = true },
                new ChipLabel { Text = "Scheduled", Tone = ChipTone.Primary, ShowDot = true }));
            foreach (ChipVariant variant in new[] { ChipVariant.Filled, ChipVariant.Outline })
            {
                panel.Children.Add(Row(8, Enum.GetValues<ChipTone>().Select(t => (FrameworkElement)new ChipLabel { Text = t.ToString(), Tone = t, Variant = variant }).ToArray()));
            }

            panel.Children.Add(Row(8,
                new ChipLabel { Text = "Small", ChipSize = ChipSize.Small, Shape = ChipShape.Rounded },
                new ChipLabel { Text = "Large closable", ChipSize = ChipSize.Large, Closable = true, Tone = ChipTone.Primary },
                new ChipLabel { Text = "Selected", Selected = true },
                new ChipLabel { Text = "Disabled", IsEnabled = false, Tone = ChipTone.Danger }));
            return panel;
        });
    }
}
