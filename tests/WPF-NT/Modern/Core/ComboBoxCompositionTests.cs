// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>Typing with an input method in an editable <see cref="ComboBox"/> that completes the text from its items.</summary>
public sealed class ComboBoxCompositionTests : ModernTest
{
    [Test]
    public void Composition_KeepsWhatWasTyped()
    {
        var combo = new ComboBox { IsEditable = true, Width = 100, Items = { "고양이" } };
        HeadlessWindow window = Host(combo, 200, 60);
        TextBox box = Focus(combo);
        window.StartComposition();
        window.Compose("고");
        Equal("고", box.Text);
        window.CommitComposition("고");
        DoEvents();
        Equal("고양이", box.Text);
        Equal("양이", box.SelectedText);
        Equal(0, combo.SelectedIndex);

        window.StartComposition();
        window.Compose("야");
        Equal("고야", box.Text);
        window.Compose("양");
        window.CommitComposition("양");
        DoEvents();
        Equal("고양이", box.Text);
        Equal("이", box.SelectedText);

        window.StartComposition();
        window.Compose("ㅇ");
        Equal("고양ㅇ", box.Text);
        window.Compose("이");
        window.CommitComposition("이");
        DoEvents();
        Equal("고양이", box.Text);
        Equal(string.Empty, box.SelectedText);
        Equal("고양이", combo.Text);
        Equal(0, combo.SelectedIndex);
    }

    [Test]
    public void CompositionThatEndsWithoutItsResult_StillUpdatesTheComboBox()
    {
        var combo = new ComboBox { IsEditable = true, Width = 100, Items = { "고양이" } };
        var other = new Button();
        HeadlessWindow window = Host(new StackPanel { Children = { combo, other } }, 200, 100);
        TextBox box = Focus(combo);
        window.StartComposition();
        window.Compose("새");
        other.Focus();
        DoEvents();
        Equal("새", box.Text);
        Equal("새", combo.Text);
    }

    private static TextBox Focus(ComboBox combo)
    {
        combo.Focus();
        DoEvents();
        return (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
    }
}
