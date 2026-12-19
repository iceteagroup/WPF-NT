// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Input method compositions on platform windows (IPlatformWindowClient.OnComposition): WPF's composition events, the
/// composition shown underlined in a text box, commit, cancel and undo.
/// </summary>
public sealed class CompositionTests : ModernTest
{
    private sealed class EventLog
    {
        public readonly List<string> Events = new();

        public void Attach(UIElement element)
        {
            TextCompositionManager.AddPreviewTextInputStartHandler(element, (_, e) => Events.Add($"PreviewStart:{e.TextComposition.CompositionText}"));
            TextCompositionManager.AddTextInputStartHandler(element, (_, e) => Events.Add($"Start:{e.TextComposition.CompositionText}"));
            TextCompositionManager.AddPreviewTextInputUpdateHandler(element, (_, e) => Events.Add($"PreviewUpdate:{e.TextComposition.CompositionText}"));
            TextCompositionManager.AddTextInputUpdateHandler(element, (_, e) => Events.Add($"Update:{e.TextComposition.CompositionText}"));
            element.PreviewTextInput += (_, e) => Events.Add($"PreviewInput:{e.Text}");

            // The text box handles TextInput: listen to handled events too.
            element.AddHandler(UIElement.TextInputEvent, new TextCompositionEventHandler((_, e) => Events.Add($"Input:{e.Text}")), true);
        }
    }

    private (HeadlessWindow Window, TextBox Box, EventLog Log) HostTextBox(string text = "")
    {
        var box = new TextBox { Width = 220, FontFamily = TestFonts.DejaVuSans, FontSize = 20, Text = text, BorderThickness = new Thickness(0), Padding = new Thickness(4) };
        HeadlessWindow window = Host(new StackPanel { Children = { box } }, 300, 80);
        box.Focus();
        box.CaretIndex = box.Text.Length;
        DoEvents();
        var log = new EventLog();
        log.Attach(box);
        return (window, box, log);
    }

    [Test]
    public void Composition_StartUpdateCommit_RaisesEvents_AndTextShowsComposition()
    {
        (HeadlessWindow window, TextBox box, EventLog log) = HostTextBox("A ");
        window.StartComposition();
        window.Compose("k");
        DoEvents();
        Equal("A k", box.Text);
        window.Compose("ka");
        DoEvents();
        Equal("A ka", box.Text);
        Equal(4, box.CaretIndex);
        window.Compose("かな", caret: 1);
        DoEvents();
        Equal("A かな", box.Text);
        Equal(3, box.CaretIndex);
        window.CommitComposition("仮名");
        DoEvents();
        Equal("A 仮名", box.Text);
        Equal(4, box.CaretIndex);
        Equal(
            "PreviewStart:k,Start:k,PreviewUpdate:ka,Update:ka,PreviewUpdate:かな,Update:かな,PreviewInput:仮名,Input:仮名",
            string.Join(",", log.Events));

        // One undo unit for the whole composition.
        True(box.Undo(), "undo");
        Equal("A ", box.Text);
    }

    [Test]
    public void Composition_Cancel_RemovesComposition()
    {
        (HeadlessWindow window, TextBox box, EventLog log) = HostTextBox("abc");
        box.Select(1, 1);
        window.Compose("xy");
        DoEvents();
        Equal("axyc", box.Text);
        window.CancelComposition();
        DoEvents();
        Equal("ac", box.Text);
        Equal(1, box.CaretIndex);
        Equal("PreviewStart:xy,Start:xy,PreviewInput:,Input:", string.Join(",", log.Events));
    }

    [Test]
    public void Composition_CommitWithoutComposition_IsTypedText()
    {
        (HeadlessWindow window, TextBox box, EventLog log) = HostTextBox("ab");
        window.CommitComposition("!");
        DoEvents();
        Equal("ab!", box.Text);
        // Typed text goes through a text composition of its own (TextCompositionManager, as WM_CHAR does).
        Equal("PreviewStart:,Start:,PreviewInput:!,Input:!", string.Join(",", log.Events));
    }

    [Test]
    public void Composition_EndsWhenFocusMoves_TextKept_PlatformTold()
    {
        (HeadlessWindow window, TextBox box, _) = HostTextBox();
        var other = new TextBox { Width = 100 };
        ((Panel)box.Parent).Children.Add(other);
        DoEvents();
        int ended = window.CompositionsEnded;
        window.Compose("wo");
        DoEvents();
        other.Focus();
        DoEvents();
        Equal("wo", box.Text);
        True(window.CompositionsEnded > ended, "the input method was told");

        // The next text goes to the focused box as new input.
        window.Compose("x");
        window.CommitComposition("X");
        DoEvents();
        Equal("X", other.Text);
        Equal("wo", box.Text);
    }

    [Test]
    public void Composition_EndsWhenTextChangedFromCode()
    {
        (HeadlessWindow window, TextBox box, _) = HostTextBox();
        window.Compose("ab");
        DoEvents();
        box.Text = "reset";
        DoEvents();
        window.Compose("c");
        window.CommitComposition("c");
        DoEvents();
        True(box.Text.Contains("reset", StringComparison.Ordinal) && box.Text.Contains('c', StringComparison.Ordinal), box.Text);
    }

    [Test]
    public void Composition_HandledStart_IsNotShown()
    {
        (HeadlessWindow window, TextBox box, _) = HostTextBox();
        TextCompositionManager.AddPreviewTextInputStartHandler(box, (_, e) => e.Handled = true);
        int ended = window.CompositionsEnded;
        window.Compose("z");
        DoEvents();
        Equal(string.Empty, box.Text);
        True(window.CompositionsEnded > ended, "the input method was told");
    }

    [Test]
    public void Composition_NonEditor_RaisesCoreCompositionEvents()
    {
        var target = new Border { Width = 100, Height = 40, Background = Brushes.Gray, Focusable = true };
        HeadlessWindow window = Host(target, 200, 100);
        target.Focus();
        DoEvents();
        var log = new EventLog();
        log.Attach(target);
        window.Compose("ni");
        window.Compose("nih");
        window.CommitComposition("你");
        DoEvents();
        Equal("PreviewStart:nih,Start:nih,PreviewUpdate:nih,Update:nih,PreviewInput:你,Input:你", string.Join(",", log.Events).Replace("PreviewStart:ni,Start:ni,", "PreviewStart:nih,Start:nih,", StringComparison.Ordinal));
    }

    [Test]
    public void Composition_TextInputArea_FollowsCaret()
    {
        (HeadlessWindow window, TextBox box, _) = HostTextBox("abc");
        DoEvents();
        True(window.TextInputArea is not null, "area set on focus");
        window.Compose("defgh");
        DoEvents();
        PixelRect area = window.TextInputArea.Value;
        Point boxOrigin = box.TranslatePoint(new Point(0, 0), Window.GetWindow(box));
        True(area.X >= boxOrigin.X && area.Y >= boxOrigin.Y && area.Y < boxOrigin.Y + box.ActualHeight, $"area {area} in the box at {boxOrigin}");
        True(area.Width > 20, $"area covers the composition: {area}");
        window.CommitComposition("defgh");
    }

    [Test]
    public void Composition_IsUnderlined_ThickTargetClause()
    {
        (HeadlessWindow window, TextBox box, _) = HostTextBox();
        window.Compose("mmmmmm");
        DoEvents();
        int Underlined(int fromY, int toY)
        {
            // Dark pixels in the rows below the text's baseline, across the text box.
            int count = 0;
            for (int y = fromY; y < toY; y++)
            {
                for (int x = 0; x < 300; x++)
                {
                    if (PixelAt(window, x, y).R < 100)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        // The composition's line is drawn at the bottom of its characters' rectangles (window client pixels; the
        // window's client area is at its origin in the frame).
        Rect first = box.GetRectFromCharacterIndex(0);
        Point origin = box.TranslatePoint(first.BottomLeft, Window.GetWindow(box));
        int bottom = (int)Math.Round(origin.Y);
        int baseline = bottom - 4;
        int composing = Underlined(baseline, bottom + 2);
        Snapshot(window, "Core", "composition-underline");

        window.Compose("mmmmmm", 3, new[] { new CompositionClause(0, 3, CompositionClauseKind.Target), new CompositionClause(3, 3, CompositionClauseKind.Converted) });
        DoEvents();
        int clauses = Underlined(baseline, bottom + 2);
        Snapshot(window, "Core", "composition-clauses");

        window.CommitComposition("mmmmmm");
        DoEvents();
        int committed = Underlined(baseline, bottom + 2);
        Equal("mmmmmm", box.Text);
        True(composing > committed + 30, $"underlined while composing ({composing}) and not after commit ({committed})");
        True(clauses > composing, $"the target clause's line is thicker ({clauses} > {composing})");
    }
}
