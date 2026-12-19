// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

public sealed class SegmentedButtonTests : VisualTest
{
    private static T CreateSegments<T>(T control, params string[] texts) where T : SegmentedButton
    {
        foreach (string text in texts)
        {
            control.Items.Add(new Segment { Text = text, Value = text });
        }

        return control;
    }

    [Test]
    public void SelectionApi()
    {
        SegmentedButton choices = CreateSegments(new SegmentedButton(), "1H", "24H", "7D");
        List<string> events = [];
        choices.SelectedIndexChanged += (_, _) => events.Add("index:" + choices.SelectedIndex);
        choices.SelectionChanged += (_, _) => events.Add("selection");
        Equal(-1, choices.SelectedIndex);
        choices.SelectedIndex = 1;
        Equal("24H", choices.SelectedItem.Text);
        Equal("index:1,selection", string.Join(",", events));
        choices.SelectedIndex = 1;
        Equal(2, events.Count);

        choices.SelectionMode = SegmentSelectionMode.Multiple;
        choices.SetSelected(2, true);
        Equal("1,2", string.Join(",", choices.SelectedIndices));
        choices.SelectionMode = SegmentSelectionMode.One;
        Equal("1", string.Join(",", choices.SelectedIndices));

        choices.Items.RemoveAt(1);
        Equal(-1, choices.SelectedIndex);
        Throws<ArgumentOutOfRangeException>(() => choices.SelectedIndex = 5);
        Throws<ArgumentException>(() => choices.SelectedItem = new Segment());
    }

    [Test]
    public void SelectedIndexBindsTwoWay()
    {
        SegmentedButton choices = CreateSegments(new SegmentedButton(), "Day", "Week", "Month");
        var source = new Holder { Index = 2 };
        choices.SetBinding(SegmentedButton.SelectedIndexProperty, new Binding(nameof(Holder.Index)) { Source = source });
        Equal(2, choices.SelectedIndex);
        choices.SelectedIndex = 0;
        Equal(0, source.Index);
    }

    [Test]
    public void ClickSelects_KeyboardNavigates()
    {
        SegmentedButton choices = CreateSegments(new SegmentedButton(), "Day", "Week", "Month", "Year");
        choices.Items[2].Enabled = false;
        var window = Host(new StackPanel { Children = { choices } }, 340, 70);
        SegmentEventArgs clicked = null;
        object commanded = null;
        choices.ItemClick += (_, e) => clicked = e;
        choices.Command = new Relay(p => commanded = p);

        var week = choices.GetOptionControl(choices.Items[1]);
        True(week.ActualWidth > 30);
        Point p = CenterOf(week);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, choices.SelectedIndex);
        Equal(1, clicked.Index);
        Equal<object>("Week", commanded);
        True(week.IsKeyboardFocused);

        // Clicking the selected option keeps it selected (AllowDeselect is false) but still raises ItemClick.
        clicked = null;
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, choices.SelectedIndex);
        True(clicked is not null);

        choices.AllowDeselect = true;
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(-1, choices.SelectedIndex);

        // Right skips the disabled option; it wraps; Enter activates.
        Press(window, Key.Right);
        True(choices.GetOptionControl(choices.Items[3]).IsKeyboardFocused);
        Press(window, Key.Right);
        True(choices.GetOptionControl(choices.Items[0]).IsKeyboardFocused);
        Press(window, Key.Enter);
        Equal(0, choices.SelectedIndex);
        Press(window, Key.End);
        True(choices.GetOptionControl(choices.Items[3]).IsKeyboardFocused);
        Equal(3, choices.NavigationIndex(0, Key.End, false));
    }

    [Test]
    public void Stretch_FillsWidth()
    {
        SegmentedButton choices = CreateSegments(new SegmentedButton { Stretch = true, Width = 300 }, "A", "B", "C");
        Host(new StackPanel { Children = { choices } }, 300, 60);
        Near(4, choices.RowBounds.X, 0.01);
        Near(292, choices.RowBounds.Width, 0.01);
        double[] widths = [.. choices.Items.Select(s => choices.GetOptionControl(s).ActualWidth)];
        True(widths.Max() - widths.Min() <= 1);
    }

    [Test]
    public void ChipGroup_CloseRemovesItem()
    {
        var filters = new ChipGroup { Closable = true, ShowCounts = true, SelectionMode = SegmentSelectionMode.Multiple, Width = 360 };
        filters.Items.Add(new Segment { Text = "Open", Count = 24 });
        filters.Items.Add(new Segment { Text = "Assigned", Count = 8 });
        filters.Items.Add(new Segment { Text = "Closed" });
        filters.SetSelected(0, true);
        var window = Host(new StackPanel { Children = { filters } }, 380, 140);

        var open = (ChipLabel)filters.GetOptionControl(filters.Items[0]);
        Equal("Open (24)", open.Text);
        True(open.Selected);
        Equal(ChipTone.Primary, open.Tone);

        SegmentEventArgs closed = null;
        int selections = 0;
        filters.ChipClosed += (_, e) => closed = e;
        filters.SelectionChanged += (_, _) => selections++;
        Rect close = open.CloseBounds;
        ClickAt(window, open, new Point(close.X + (close.Width / 2), close.Y + (close.Height / 2)));
        True(closed is not null);
        Equal(0, closed.Index);
        Equal("Open", closed.Item.Text);
        Equal(2, filters.Items.Count);
        Equal(1, selections);
        Equal(0, filters.SelectedIndices.Length);

        var assigned = (ChipLabel)filters.GetOptionControl(filters.Items[0]);
        ClickAt(window, assigned, new Point(12, assigned.ActualHeight / 2));
        Equal("0", string.Join(",", filters.SelectedIndices));
    }

    [Test]
    public void Snapshot()
    {
        Snap("SegmentedButton", 460, 330, () =>
        {
            var panel = new StackPanel();
            SegmentedButton pill = CreateSegments(new SegmentedButton { Appearance = SegmentAppearance.Pill }, "Day", "Week", "Month");
            pill.SelectedIndex = 1;
            panel.Children.Add(pill);
            foreach (SegmentAppearance appearance in Enum.GetValues<SegmentAppearance>())
            {
                SegmentedButton choices = CreateSegments(new SegmentedButton { Appearance = appearance, HorizontalAlignment = HorizontalAlignment.Left }, "1H", "24H", "7D", "30D");
                choices.SelectedIndex = 1;
                choices.Items[3].Enabled = false;
                panel.Children.Add(choices);
            }

            SegmentedButton stretch = CreateSegments(new SegmentedButton { Stretch = true, SegmentSize = SegmentSize.Small }, "Small", "Stretched", "Options");
            stretch.SelectedIndex = 0;
            panel.Children.Add(stretch);
            return panel;
        });
    }

    [Test]
    public void ChipGroup_Snapshot()
    {
        Snap("ChipGroup", 460, 200, () =>
        {
            var gallery = new ChipGroup { Closable = true, ShowCounts = true, SelectionMode = SegmentSelectionMode.Multiple, AllowDeselect = true, Appearance = SegmentAppearance.Pill };
            gallery.Items.Add(new Segment { Text = "Open", Count = 8 });
            gallery.Items.Add(new Segment { Text = "Pending", Count = 3 });
            gallery.Items.Add(new Segment { Text = "Closed", Count = 12 });
            gallery.SetSelected(0, true);

            var chips = new ChipGroup { ShowCounts = true, SelectionMode = SegmentSelectionMode.Multiple };
            string[] names = ["Open", "Assigned", "In review", "Blocked", "Done", "Archived"];
            for (int i = 0; i < names.Length; i++)
            {
                chips.Items.Add(new Segment { Text = names[i], Count = (i * 7) + 3, Enabled = i != 5 });
            }

            chips.SetSelected(0, true);
            chips.SetSelected(2, true);
            var outline = new ChipGroup { Appearance = SegmentAppearance.Outlined, Closable = true };
            outline.Items.Add(new Segment { Text = "Finance" });
            outline.Items.Add(new Segment { Text = "Logistics" });
            outline.SelectedIndex = 1;
            return Column(12, gallery, chips, outline);
        });
    }

    private sealed class Holder : System.ComponentModel.INotifyPropertyChanged
    {
        private int _index;

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        public int Index
        {
            get => _index;
            set
            {
                _index = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Index)));
            }
        }
    }
}
