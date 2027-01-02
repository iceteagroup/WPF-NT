// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>The keys of a <see cref="ComboBox"/>: closed with items that its ItemContainerStyle disables, and open.</summary>
public sealed class ComboBoxDisabledItemTests : ModernTest
{
    public sealed record Entry(string Name, bool Enabled);

    private static Style EnabledStyle() => new(typeof(ComboBoxItem)) { Setters = { new Setter(UIElement.IsEnabledProperty, new Binding(nameof(Entry.Enabled))) } };

    private static Entry[] Entries(string enabled) => enabled.Select((c, i) => new Entry("item " + i, c == '1')).ToArray();

    [Test]
    public void NeverOpened_TheKeysSkipDisabledItems()
    {
        Style trigger = new(typeof(ComboBoxItem)) { Triggers = { new DataTrigger { Binding = new Binding(nameof(Entry.Enabled)), Value = false, Setters = { new Setter(UIElement.IsEnabledProperty, false) } } } };
        foreach (Style style in new[] { EnabledStyle(), trigger })
        {
            var combo = new ComboBox { ItemsSource = Entries("0100110"), DisplayMemberPath = "Name", ItemContainerStyle = style };
            HeadlessWindow window = Host(combo, 200, 60);
            combo.Focus();
            Equal(1, Press(window, combo, Key.Down));
            Equal(4, Press(window, combo, Key.Down));
            Equal(5, Press(window, combo, Key.Down));
            Equal(5, Press(window, combo, Key.Down));
            Equal(4, Press(window, combo, Key.Up));
            Equal(1, Press(window, combo, Key.Up));
            Equal(1, Press(window, combo, Key.Up));
            Equal(5, Press(window, combo, Key.End));
            Equal(1, Press(window, combo, Key.Home));
            Equal(null, combo.ItemContainerGenerator.ContainerFromIndex(1));
        }
    }

    [Test]
    public void StyleSelector_AndTheSameItemsAfterOpening()
    {
        var combo = new ComboBox { ItemsSource = Entries("1001"), DisplayMemberPath = "Name", ItemContainerStyleSelector = new Selector(EnabledStyle()) };
        HeadlessWindow window = Host(combo, 200, 60);
        combo.Focus();
        Equal(0, Press(window, combo, Key.Down));
        Equal(3, Press(window, combo, Key.Down));
        combo.IsDropDownOpen = true;
        DoEvents();
        combo.IsDropDownOpen = false;
        DoEvents();
        Equal(3, combo.SelectedIndex);
        Equal(0, Press(window, combo, Key.Up));
        Equal(3, Press(window, combo, Key.Down));
    }

    [Test]
    public void ItemEnabledLater_IsSelected()
    {
        var items = new[] { new CheckBoxLike(), new CheckBoxLike { Enabled = false } };
        var combo = new ComboBox { ItemsSource = items, ItemContainerStyle = EnabledStyle() };
        HeadlessWindow window = Host(combo, 200, 60);
        combo.Focus();
        Equal(0, Press(window, combo, Key.Down));
        Equal(0, Press(window, combo, Key.Down));
        items[1].Enabled = true;
        Equal(1, Press(window, combo, Key.Down));
    }

    [Test]
    public void OpenList_TheKeysMoveTheFocusAndEnterSelects()
    {
        // As on Windows: the list opens with the focus on the selected item, the arrow keys move it without selecting, Enter
        // selects and Escape does not.
        var combo = new ComboBox { ItemsSource = new[] { "Red", "Green", "Blue" }, SelectedIndex = 1 };
        HeadlessWindow window = Host(combo, 200, 60);
        combo.Focus();
        combo.IsDropDownOpen = true;
        DoEvents();
        Equal(1, Focused());
        Equal(1, Press(window, combo, Key.Down));
        Equal(2, Focused());
        Equal(2, Press(window, combo, Key.Enter));
        True(!combo.IsDropDownOpen, "closed");
        True(combo.IsKeyboardFocused, "the closed combo box has the focus");

        combo.IsDropDownOpen = true;
        DoEvents();
        Equal(2, Press(window, combo, Key.Home));
        Equal(0, Focused());
        Equal(2, Press(window, combo, Key.Escape));
        True(!combo.IsDropDownOpen, "closed");

        int Focused() => Keyboard.FocusedElement is ComboBoxItem item ? combo.ItemContainerGenerator.IndexFromContainer(item) : -1;
    }

    public sealed class CheckBoxLike
    {
        public bool Enabled { get; set; } = true;
    }

    private sealed class Selector(Style style) : StyleSelector
    {
        public override Style SelectStyle(object item, DependencyObject container) => style;
    }

    private static int Press(HeadlessWindow window, ComboBox combo, Key key)
    {
        window.Key(KeyInterop.VirtualKeyFromKey(key));
        DoEvents();
        return combo.SelectedIndex;
    }
}
