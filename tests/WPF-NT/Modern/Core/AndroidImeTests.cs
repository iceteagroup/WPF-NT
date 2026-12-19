// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using WpfNt.Platform.Android;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The Android backend's input method text handling (WpfNt.Platform.Android/AndroidIme.cs, compiled into the
/// tests): the edits an input connection sends to WPF's UI thread, applied to a text box in a headless window, in the
/// orders Android's input methods produce them. The main thread's copy of the text is not part of it; the tests send
/// what the copy would have sent.
/// </summary>
public sealed class AndroidImeTests : ModernTest
{
    private sealed class FakeHost : IAndroidImeHost
    {
        public IPlatformWindowClient ActiveClient { get; set; }

        public List<EditorState> States { get; } = new();

        public void SendEditorState(EditorState state) => States.Add(state);
    }

    private (HeadlessWindow Window, TextBox Box, AndroidIme Ime, FakeHost Host) HostTextBox(string text)
    {
        var box = new TextBox { Width = 300, FontFamily = TestFonts.DejaVuSans, FontSize = 16, Text = text };
        HeadlessWindow window = Host(new StackPanel { Children = { box } }, 340, 80);
        box.Focus();
        box.CaretIndex = box.Text.Length;
        DoEvents();
        var host = new FakeHost { ActiveClient = window.Client };
        var ime = new AndroidIme(host);
        ime.Attach(box);
        DoEvents();
        return (window, box, ime, host);
    }

    // A letter typed as a key event (adb shell input text, a hardware keyboard): AndroidHostView.OnKey ends the
    // composition, then the window gets the text.
    private static void Key(AndroidIme ime, HeadlessWindow window, char letter)
    {
        ime.EndComposition();
        window.Client.OnTextInput(letter.ToString());
    }

    [Test]
    public void StaleComposingRegion_AfterTypedLetters_KeepsTheLettersInOrder()
    {
        // Gboard on Android 14 recomposes the word before the caret when the editor reports a typed letter
        // (setComposingRegion over "h" after "h"); with the keys coming faster than its answer, the region arrives
        // when "e" is already typed. Composing the region there moved the caret back: "hello" became "hlloe".
        (HeadlessWindow window, TextBox box, AndroidIme ime, FakeHost host) = HostTextBox("alpha beta gammatest ");
        int start = box.Text.Length;
        Key(ime, window, 'h');
        Key(ime, window, 'e');
        DoEvents();
        ime.ComposeRegion(start, start + 1, "h");
        ime.Applied(1);
        DoEvents();
        Equal(start + 2, box.CaretIndex);
        Equal(0, box.SelectionLength);
        foreach (char c in "llo")
        {
            Key(ime, window, c);
        }

        DoEvents();
        Equal("alpha beta gammatest hello", box.Text);
        Equal(box.Text.Length, box.CaretIndex);
        True(!ime.IsComposing, "composing");
    }

    [Test]
    public void StaleComposingRegion_SecondWord_World()
    {
        // The second box of the emulator test: "world" came out as "wrldo".
        (HeadlessWindow window, TextBox box, AndroidIme ime, _) = HostTextBox(string.Empty);
        Key(ime, window, 'w');
        DoEvents();
        Key(ime, window, 'o');
        ime.ComposeRegion(0, 1, "w");
        ime.Applied(1);
        foreach (char c in "rld")
        {
            Key(ime, window, c);
            DoEvents();
        }

        Equal("world", box.Text);
    }

    [Test]
    public void StaleComposingRegion_EditorStateTellsNothingIsComposed()
    {
        (HeadlessWindow window, TextBox box, AndroidIme ime, FakeHost host) = HostTextBox(string.Empty);
        Key(ime, window, 'w');
        Key(ime, window, 'o');
        DoEvents();

        // The region's text no longer matches WPF's (the copy saw "w" where WPF has "wo" from 0): ignored.
        ime.ComposeRegion(0, 2, "w");
        ime.Applied(1);
        DoEvents();
        True(!ime.IsComposing, "composing");
        True(ime.PendingRegion is null, "no pending region");
        EditorState state = host.States[^1];
        Equal(1, state.Seq);
        Equal("wo", state.Text);
        Equal(2, state.SelectionStart);
        True(!state.Composing, "state composing");
    }

    [Test]
    public void ComposingRegion_AroundTheCaret_RecomposesTheWord()
    {
        // A backspace into a word: Gboard makes the word before the caret the composition again and changes it.
        (HeadlessWindow window, TextBox box, AndroidIme ime, FakeHost host) = HostTextBox("say hello");
        ime.ComposeRegion(4, 9, "hello");
        ime.Applied(1);
        DoEvents();
        True(ime.IsComposing, "composing");
        Equal("say hello", box.Text);
        True(host.States[^1].Composing, "state composing");
        ime.Compose("help");
        DoEvents();
        Equal("say help", box.Text);
        ime.Commit("help ");
        DoEvents();
        Equal("say help ", box.Text);
        Equal(box.Text.Length, box.CaretIndex);
    }

    [Test]
    public void ComposingRegion_InsideTheWord_KeepsTheCaret()
    {
        (HeadlessWindow window, TextBox box, AndroidIme ime, _) = HostTextBox("hello");
        box.CaretIndex = 2;
        DoEvents();
        ime.ComposeRegion(0, 5, "hello");
        DoEvents();
        True(ime.IsComposing, "composing");
        Equal(2, box.CaretIndex);
        ime.EndComposition();
        DoEvents();
        Equal("hello", box.Text);
    }

    [Test]
    public void ComposingRegion_AwayFromTheCaret_CaretStays_ComposingTextReplacesIt()
    {
        // As in Android's editors, marking a region does not move the caret; the next composing text replaces it.
        (HeadlessWindow window, TextBox box, AndroidIme ime, FakeHost host) = HostTextBox("hello ");
        ime.ComposeRegion(0, 5, "hello");
        ime.Applied(1);
        DoEvents();
        True(!ime.IsComposing, "composing");
        Equal((0, 5), ime.PendingRegion.Value);
        Equal(6, box.CaretIndex);
        True(host.States[^1].Composing, "the region is kept for the input method");
        ime.Compose("hellp");
        DoEvents();
        Equal("hellp ", box.Text);
        Equal(5, box.CaretIndex);
        ime.Commit("help");
        DoEvents();
        Equal("help ", box.Text);
        Equal(4, box.CaretIndex);
    }

    [Test]
    public void ComposingRegion_AwayFromTheCaret_CommittedTextReplacesIt()
    {
        (HeadlessWindow window, TextBox box, AndroidIme ime, _) = HostTextBox("teh cat");
        ime.ComposeRegion(0, 3, "teh");
        ime.Commit("the");
        DoEvents();
        Equal("the cat", box.Text);
        Equal(3, box.CaretIndex);
    }

    [Test]
    public void ComposingRegion_AwayFromTheCaret_ForgottenByAKey()
    {
        (HeadlessWindow window, TextBox box, AndroidIme ime, _) = HostTextBox("hello ");
        ime.ComposeRegion(0, 5, "hello");
        Key(ime, window, 'x');
        DoEvents();
        True(ime.PendingRegion is null, "no pending region");
        ime.Commit("y");
        DoEvents();
        Equal("hello xy", box.Text);
    }

    [Test]
    public void ComposingText_ThenCommit_TypesTheWord()
    {
        // The usual sequence of a composing input method: setComposingText per letter, commitText at the space.
        (HeadlessWindow window, TextBox box, AndroidIme ime, _) = HostTextBox("a ");
        foreach (string text in new[] { "t", "te", "tes", "test" })
        {
            ime.Compose(text);
            DoEvents();
        }

        Equal("a test", box.Text);
        True(ime.IsComposing, "composing");
        ime.Commit("test ");
        DoEvents();
        Equal("a test ", box.Text);
        True(!ime.IsComposing, "composing");
    }

    [Test]
    public void DeleteSurrounding_DeletesAroundTheCaret()
    {
        (HeadlessWindow window, TextBox box, AndroidIme ime, _) = HostTextBox("abcdef");
        box.CaretIndex = 3;
        DoEvents();
        ime.DeleteSurrounding(2, 1);
        DoEvents();
        Equal("aef", box.Text);
        Equal(1, box.CaretIndex);
    }
}
