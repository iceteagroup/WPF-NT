// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <c>DragDrop.DoDragDrop</c> on a platform without a system drag (headless, as SDL, Android and iOS): the drag runs
/// between the application's own windows (OLE's modal loop: the pointer and keys go to the drag, the window under the
/// pointer gets DragEnter/DragOver/DragLeave/Drop with the original data object, the source gets QueryContinueDrag
/// and GiveFeedback), and returns the effect the target chose. Pointer and key events are queued on the dispatcher
/// before the drag starts, and the drag's nested loop delivers them.
/// </summary>
public sealed class DragSourceTests : ModernTest
{
    private static readonly Brush Fill = new SolidColorBrush(Color.FromRgb(0x3F, 0xA9, 0xF5));

    [Test]
    public void DragInsideAWindowDropsTheDataObject()
    {
        var source = new Border { Width = 120, Height = 80, Background = Fill };
        var target = new Border { Width = 120, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);
        var log = new List<string>();
        object dropped = null, custom = null;
        target.DragEnter += (_, e) => log.Add("enter " + e.AllowedEffects);
        target.DragOver += (_, e) =>
        {
            log.Add("over");
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        target.DragLeave += (_, _) => log.Add("leave");
        target.Drop += (_, e) =>
        {
            log.Add("drop");
            dropped = e.Data.GetData(DataFormats.UnicodeText);
            custom = e.Data.GetData("WpfNt.Test.Custom");
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };

        int queries = 0, feedback = 0;
        DragDropEffects lastFeedback = DragDropEffects.Scroll;
        source.QueryContinueDrag += (_, e) => queries++;
        source.GiveFeedback += (_, e) =>
        {
            feedback++;
            lastFeedback = e.Effects;
        };

        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, "dragged text");
        data.SetData("WpfNt.Test.Custom", new byte[] { 1, 2, 3 });
        DragDropEffects result = Drag(window, source, data, DragDropEffects.Copy | DragDropEffects.Move, CenterOf(source), CenterOf(target), w =>
        {
            Point t = CenterOf(target);
            w.MouseMove(t.X + 4, t.Y);
            w.MouseUp(t.X + 4, t.Y);
        });

        Equal(DragDropEffects.Copy, result);
        Equal("dragged text", dropped);
        True(custom is byte[] { Length: 3 }, "the custom format is the original object");
        Equal("enter Copy, Move", log[0]);
        Equal("drop", log[^1]);
        True(!log.Contains("leave"), "no leave before the drop");
        True(queries >= 3, $"QueryContinueDrag raised ({queries})");
        True(feedback >= 2, $"GiveFeedback raised ({feedback})");
        Equal(DragDropEffects.Copy, lastFeedback);

        // WPF's input works again: a click reaches the source.
        int clicks = 0;
        source.MouseLeftButtonUp += (_, _) => clicks++;
        Point s = CenterOf(source);
        window.Click(s.X, s.Y);
        DoEvents();
        Equal(1, clicks);
    }

    [Test]
    public void DragBetweenWindows()
    {
        var source = new Border { Width = 100, Height = 80, Background = Fill };
        HeadlessWindow first = Host(source, 200, 120);
        var target = new TextBox { Width = 200, Height = 40, AcceptsReturn = true };
        HeadlessWindow second = Host(new Grid { Children = { target } }, 300, 120);
        Window secondWindow = Window.GetWindow(target);
        secondWindow.Left = 400;
        DoEvents();
        Equal(400, second.ScreenPosition.X);

        // From the first window's source to the text box of the second: the pointer events go to the first window
        // (it has the capture), in its client coordinates.
        Point to = CenterOf(target);
        double dx = second.ScreenPosition.X - first.ScreenPosition.X, dy = second.ScreenPosition.Y - first.ScreenPosition.Y;
        var data = new DataObject(DataFormats.UnicodeText, "between windows");
        DragDropEffects result = Drag(first, source, data, DragDropEffects.Copy, CenterOf(source), new Point(to.X + dx, to.Y + dy), w =>
        {
            w.MouseMove(to.X + dx, to.Y + dy + 2);
            w.MouseUp(to.X + dx, to.Y + dy + 2);
        });

        Equal(DragDropEffects.Copy, result);
        DoEvents();
        Equal("between windows", target.Text);
        True(first.HasCapture == false, "the capture is released");
    }

    [Test]
    public void EscapeCancelsTheDrag()
    {
        var source = new Border { Width = 120, Height = 80, Background = Fill };
        var target = new Border { Width = 120, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);
        var log = new List<string>();
        target.DragEnter += (_, _) => log.Add("enter");
        target.DragLeave += (_, _) => log.Add("leave");
        target.Drop += (_, _) => log.Add("drop");
        bool escapeSeen = false;
        source.QueryContinueDrag += (_, e) => escapeSeen |= e.EscapePressed;

        DragDropEffects result = Drag(window, source, new DataObject("Text", "x"), DragDropEffects.Copy, CenterOf(source), CenterOf(target), w =>
        {
            w.Key(0x1B);
            Point t = CenterOf(target);
            w.MouseUp(t.X, t.Y);
        });

        Equal(DragDropEffects.None, result);
        True(escapeSeen, "QueryContinueDrag saw Escape");
        Equal("enter,leave", string.Join(",", log));
    }

    [Test]
    public void QueryContinueDragCancelsAndTargetsRefuse()
    {
        var source = new Border { Width = 120, Height = 80, Background = Fill };
        var target = new Border { Width = 120, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);
        var log = new List<string>();
        DragEventHandler refuse = (_, e) =>
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        };
        target.DragEnter += refuse;
        target.DragOver += refuse;
        target.DragLeave += (_, _) => log.Add("leave");
        target.Drop += (_, _) => log.Add("drop");

        // A target that refuses: the drop is a leave, the result None, the default cursor a no-drop one.
        DragDropEffects result = Drag(window, source, new DataObject("Text", "x"), DragDropEffects.Copy, CenterOf(source), CenterOf(target), w =>
        {
            Equal(PlatformCursor.No, w.Cursor);
            Point t = CenterOf(target);
            w.MouseUp(t.X, t.Y);
        });
        Equal(DragDropEffects.None, result);
        Equal("leave", string.Join(",", log));

        // The source cancels from QueryContinueDrag.
        log.Clear();
        int moves = 0;
        source.QueryContinueDrag += (_, e) =>
        {
            if (++moves > 2)
            {
                e.Action = DragAction.Cancel;
                e.Handled = true;
            }
        };
        result = Drag(window, source, new DataObject("Text", "x"), DragDropEffects.Copy, CenterOf(source), CenterOf(target), w =>
        {
            Point t = CenterOf(target);
            w.MouseMove(t.X + 2, t.Y);
            w.MouseMove(t.X + 4, t.Y);
        });
        Equal(DragDropEffects.None, result);
        Equal("leave", string.Join(",", log));

        // The button is still down after the cancel: its release goes to WPF.
        Point at = CenterOf(target);
        window.MouseUp(at.X + 4, at.Y);
        DoEvents();
        Equal(MouseButtonState.Released, Mouse.LeftButton);
    }

    [Test]
    public void EffectsFollowTheTargetAndTheAllowedOnes()
    {
        var source = new Border { Width = 120, Height = 80, Background = Fill };
        var target = new Border { Width = 120, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);

        // The target moves with Shift, else copies.
        DragDropKeyStates keysAtDrop = DragDropKeyStates.None;
        target.DragOver += (_, e) =>
        {
            e.Effects = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0 ? DragDropEffects.Move : DragDropEffects.Copy;
            e.Handled = true;
        };
        target.Drop += (_, e) =>
        {
            keysAtDrop = e.KeyStates;
            e.Effects = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0 ? DragDropEffects.Move : DragDropEffects.Copy;
            e.Handled = true;
        };
        var feedback = new List<DragDropEffects>();
        source.GiveFeedback += (_, e) => feedback.Add(e.Effects);

        DragDropEffects result = Drag(window, source, new DataObject("Text", "x"), DragDropEffects.Copy | DragDropEffects.Move, CenterOf(source), CenterOf(target), w =>
        {
            Point t = CenterOf(target);
            w.MouseMove(t.X + 2, t.Y);
            ShiftDown(w);
            w.MouseMove(t.X + 4, t.Y);
            w.MouseUp(t.X + 4, t.Y);
        });
        Equal(DragDropEffects.Move, result);
        True((keysAtDrop & DragDropKeyStates.ShiftKey) != 0, "Shift at the drop");
        True(feedback.Contains(DragDropEffects.Copy) && feedback[^1] == DragDropEffects.Move, string.Join(",", feedback));
        ShiftUp(window);

        // An effect the source does not allow is none.
        result = Drag(window, source, new DataObject("Text", "x"), DragDropEffects.Link, CenterOf(source), CenterOf(target), w =>
        {
            Point t = CenterOf(target);
            w.MouseUp(t.X, t.Y);
        });
        Equal(DragDropEffects.None, result);
    }

    [Test]
    public void TextDraggedBetweenTextBoxes()
    {
        var from = new TextBox { Text = "drag me", Width = 200, Height = 32, FontSize = 16 };
        var to = new TextBox { Text = string.Empty, Width = 200, Height = 32, FontSize = 16, Margin = new Thickness(0, 40, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Children = { from, to } }, 300, 160);
        from.Focus();
        from.SelectAll();
        DoEvents();

        // Press on the selection and move past the drag distance: TextBox starts DoDragDrop (TextEditorDragDrop).
        Point start = PointIn(from, new Point(20, 16));
        Point end = CenterOf(to);
        window.MouseMove(start.X, start.Y);
        window.MouseDown(start.X, start.Y);
        Queue(() => window.MouseMove(end.X, end.Y));
        Queue(() => window.MouseMove(end.X + 2, end.Y));
        Queue(() => window.MouseUp(end.X + 2, end.Y));
        for (int i = 1; i <= 4; i++)
        {
            window.MouseMove(start.X + (i * 5), start.Y + i);
        }

        DoEvents();
        Equal("drag me", to.Text);
        Equal(string.Empty, from.Text); // moved
    }

    [Test]
    public void SnapshotOfADragInProgress()
    {
        var source = new Border { Width = 120, Height = 80, Background = Fill, Child = new TextBlock { Text = "Drag me", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var label = new TextBlock { Text = "Drop here", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var target = new Border { Width = 160, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0), Child = label };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16), Children = { source, target } }, 400, 120);
        target.DragEnter += (_, e) =>
        {
            target.Background = Brushes.LightGreen;
            label.Text = "Copy: " + e.Data.GetData(DataFormats.UnicodeText);
        };
        target.DragLeave += (_, _) => target.Background = Brushes.LightGray;
        string path = null;
        DragDropEffects result = Drag(window, source, new DataObject(DataFormats.UnicodeText, "hello"), DragDropEffects.Copy, CenterOf(source), CenterOf(target), w =>
        {
            path = Snapshot(w, "dragdrop", "drag-in-progress");
            Point t = CenterOf(target);
            w.MouseUp(t.X, t.Y);
        });
        True(File.Exists(path), path);
        Equal(Colors.LightGreen, PixelAt(window, (int)CenterOf(target).X + 70, (int)CenterOf(target).Y + 30));
        Equal(DragDropEffects.Copy, result);
    }

    [Test]
    public void WindowsDataObjectFormats()
    {
        byte[] png = WpfNt.Platform.Windows.ClipboardFormats.EncodePng(new byte[] { 255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 255, 9, 9, 9, 0 }, 2, 2);
        var content = new PlatformClipboardContent
        {
            Text = "héllo",
            Html = "<b>bold</b>",
            Files = new[] { @"C:\temp\a.txt", @"C:\temp\b.txt" },
            Uris = new[] { "https://example.com/" },
            Png = png,
            CustomFormats = new Dictionary<string, byte[]> { ["WpfNt.Test.Custom"] = new byte[] { 1, 2, 3 }, ["Rich Text Format"] = "{\\rtf1 x}\0"u8.ToArray() },
        };

        var formats = WpfNt.Platform.Windows.WindowsDragSource.Formats(content);
        string names = string.Join(",", formats.Select(f => f.Name ?? f.Standard.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Equal("13,1,HTML Format,15,FileNameW,UniformResourceLocatorW,UniformResourceLocator,PNG,17,8,WpfNt.Test.Custom,Rich Text Format,WpfNt.DragSource", names);
        Equal("héllo\0", System.Text.Encoding.Unicode.GetString(formats[0].Data));
        byte[] dib = formats.First(f => f.Standard == 8).Data;
        Equal(40, BitConverter.ToInt32(dib, 0));
        Equal(40 + (2 * 2 * 4), dib.Length);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // On Windows: the COM data object read back as a drop target reads it.
        IntPtr dataObject = WpfNt.Platform.Windows.WindowsDragSource.CreateDataObject(content);
        try
        {
            PlatformClipboardContent read = WpfNt.Platform.Windows.WindowsDropTargets.ReadContent(dataObject, out bool fromWpfNt);
            True(fromWpfNt, "marked as dragged out of WPF NT");
            Equal("héllo", read.Text);
            Equal("<b>bold</b>", read.Html);
            Equal(@"C:\temp\a.txt|C:\temp\b.txt", string.Join("|", read.Files));
            Equal("https://example.com/", read.Uris[0]);
            Equal(Convert.ToHexString(png), Convert.ToHexString(read.Png));
            Equal("010203", Convert.ToHexString(read.CustomFormats["WpfNt.Test.Custom"]));
            True(read.CustomFormats.ContainsKey("Rich Text Format"), "RTF");
        }
        finally
        {
            WpfNt.Platform.Windows.WindowsDragSource.Release(dataObject);
        }
    }

    // Starts a drag from the source at 'from' (pressed, then moved: the source's MouseMove calls DoDragDrop), moves over
    // 'over', runs 'script' inside the drag, and returns DoDragDrop's result.
    // A list of texts to drag and a list that takes them, as many applications have it.
    private (HeadlessWindow Window, Border Source, ListBox Target, List<DragDropEffects> Results) DragAndDrop(bool async = false)
    {
        var source = new Border { Name = "dragSource", Width = 120, Height = 80, Background = Fill };
        var target = new ListBox { Name = "dropTarget", Width = 120, Height = 80, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        var results = new List<DragDropEffects>();
        source.MouseMove += async (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                results.Add(async ? await DragDrop.DoDragDropAsync(source, "dragged", DragDropEffects.Move) : DragDrop.DoDragDrop(source, "dragged", DragDropEffects.Move));
            }
        };
        target.Drop += (_, e) => target.Items.Add(e.Data.GetData(DataFormats.UnicodeText));
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);
        return (window, source, target, results);
    }

    /// <summary>A whole simulated drag (HeadlessWindow.Drag) that starts a drag-and-drop: it gets the moves and the release, and drops.</summary>
    [Test]
    public void SimulatedDrag_DropsWhatItDrags()
    {
        foreach (bool async in new[] { false, true })
        {
            (HeadlessWindow window, Border source, ListBox target, List<DragDropEffects> results) = DragAndDrop(async);
            Point from = CenterOf(source), to = CenterOf(target);
            window.Drag(from.X, from.Y, to.X, to.Y);
            DoEvents();
            Equal(1, target.Items.Count, $"async {async}");
            Equal("dragged", target.Items[0]);
            Equal(1, results.Count, $"one drag, async {async}");
            Equal(DragDropEffects.Move, results[0]);
            True(Mouse.LeftButton == MouseButtonState.Released && Mouse.Captured is null, "the button is up and the mouse free");

            // Where nothing takes it: no drop, and the next drag works.
            window.Drag(from.X, from.Y, from.X, from.Y + 20);
            window.Drag(from.X, from.Y, to.X, to.Y);
            DoEvents();
            Equal(2, target.Items.Count);
            Equal("None,Move", string.Join(",", results.Skip(1)));
            CloseWindows();
        }
    }

    /// <summary>A drag-and-drop that starts with the press, and one whose source goes on after the release: both end.</summary>
    [Test]
    public void SimulatedDrag_EndsWhateverTheSourceDoes()
    {
        var source = new Border { Width = 120, Height = 80, Background = Fill };
        var target = new Border { Width = 120, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);
        int drops = 0;
        var results = new List<DragDropEffects>();
        target.Drop += (_, _) => drops++;
        source.MouseLeftButtonDown += (_, _) => results.Add(DragDrop.DoDragDrop(source, "x", DragDropEffects.Copy));
        Point from = CenterOf(source), to = CenterOf(target);
        window.Drag(from.X, from.Y, to.X, to.Y);
        Equal(1, drops);

        source.QueryContinueDrag += (_, e) =>
        {
            e.Action = DragAction.Continue;
            e.Handled = true;
        };
        window.Drag(from.X, from.Y, to.X, to.Y);
        Equal(1, drops);
        Equal("Copy,None", string.Join(",", results));
    }

    /// <summary>Dragging selected text in a text box moves it: TextEditor starts the drag-and-drop.</summary>
    [Test]
    public void SimulatedDrag_MovesSelectedText()
    {
        var box = new TextBox { Text = "one two three", FontSize = 20, Width = 300, Height = 40, VerticalContentAlignment = VerticalAlignment.Center };
        HeadlessWindow window = Host(new Grid { Children = { box } }, 400, 100);
        box.Focus();
        box.Select(0, 4);
        DoEvents();
        Rect first = box.GetRectFromCharacterIndex(1), end = box.GetRectFromCharacterIndex(box.Text.Length);
        Point from = PointIn(box, new Point(first.X, first.Y + (first.Height / 2))), to = PointIn(box, new Point(end.X + 20, end.Y + (end.Height / 2)));
        window.Drag(from.X, from.Y, to.X, to.Y);
        DoEvents();
        Equal("two threeone ", box.Text);
    }

    /// <summary>A drop that opens a dialog: input in the dialog is its own, a second simulated drag there too.</summary>
    [Test]
    public void SimulatedDrag_DropThatOpensADialog()
    {
        (HeadlessWindow window, Border source, ListBox target, List<DragDropEffects> results) = DragAndDrop();
        string inside = null;
        target.Drop += (_, _) =>
        {
            var dialog = new Window { Width = 300, Height = 200 };
            var inner = new Border { Width = 100, Height = 60, Background = Fill };
            dialog.Content = inner;
            dialog.Loaded += (_, _) => Queue(() =>
            {
                inside = $"simulated {WpfNt.Platform.Input.SimulatedInput.IsActive}";
                dialog.Close();
            });
            dialog.ShowDialog();
        };
        Point from = CenterOf(source), to = CenterOf(target);
        window.Drag(from.X, from.Y, to.X, to.Y);
        Equal("simulated False", inside);
        Equal(1, target.Items.Count);
        Equal(DragDropEffects.Move, results.Single());
        True(!WpfNt.Platform.Input.SimulatedInput.IsActive, "over");
    }

    /// <summary>An agent's drag (the MCP mouse tool) drops, and the call answers with the drag over.</summary>
    [Test]
    public void SimulatedDrag_OfTheMcpMouseTool()
    {
        (_, Border source, ListBox target, List<DragDropEffects> results) = DragAndDrop();
        System.Text.Json.Nodes.JsonObject answer = McpTests.Call("mouse", new System.Text.Json.Nodes.JsonObject { ["action"] = "drag", ["target"] = "dragSource", ["to_target"] = "dropTarget" });
        Equal(1, target.Items.Count, answer.ToJsonString());
        Equal("drag", (string)answer["done"], answer.ToJsonString());
        Equal(DragDropEffects.Move, results.Single());
    }

    private static DragDropEffects Drag(HeadlessWindow window, UIElement source, DataObject data, DragDropEffects allowed, Point from, Point over, Action<HeadlessWindow> script)
    {
        DragDropEffects result = DragDropEffects.Scroll;
        bool started = false, armed = false;
        MouseEventHandler handler = (_, e) =>
        {
            if (armed && !started && e.LeftButton == MouseButtonState.Pressed)
            {
                started = true;
                result = DragDrop.DoDragDrop(source, data, allowed);
            }
        };
        source.MouseMove += handler;
        try
        {
            window.MouseMove(from.X, from.Y);
            window.MouseDown(from.X, from.Y);
            Queue(() => window.MouseMove(over.X, over.Y));
            Queue(() => script(window));
            armed = true;
            window.MouseMove(from.X + 1, from.Y);
            DoEvents();
        }
        finally
        {
            source.MouseMove -= handler;
        }

        True(started, "the drag started");
        return result;
    }

    private static void Queue(Action action) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, action);

    private static void ShiftDown(HeadlessWindow window) => window.KeyDown(0x10);

    private static void ShiftUp(HeadlessWindow window) => window.KeyUp(0x10);
}
