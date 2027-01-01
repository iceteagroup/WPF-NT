// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

public sealed class MarkdownViewTests : ModernTest
{
    internal const string Sample = """
        # Cold storage check

        Door 3 was **open** for *12 minutes*. See the [cooling log](https://example.com "Log of door 3").

        1. Check the seal
        2. Reset the alarm

        - [x] Seal replaced
        - [ ] Alarm reset

        > Keep the door closed until 14:00.

        | Room | Target | Now |
        |------|-------:|----:|
        | A    |   4 °C | 4 °C |
        | B    |   4 °C | 7 °C |

        ```csharp
        alarm.Reset(door: 3);
        log.Write("closed");
        ```
        """;

    internal static MarkdownView Create(string text = Sample) => new() { Text = text, FontFamily = TestFonts.LiberationSans, Padding = new Thickness(16) };

    private const int VkLeft = 0x25, VkRight = 0x27, VkDown = 0x28, VkEnd = 0x23, VkTab = 0x09, VkEnter = 0x0D, VkA = 0x41, VkC = 0x43;

    // The middle of the first place where a text is shown, in the window.
    private static Point PointOf(MarkupView view, string text, double at = 0.5)
    {
        Rect bounds = view.Content.BoundsOf(view.PlainText.IndexOf(text, StringComparison.Ordinal), text.Length)[0];
        return PointIn(view, new Point(view.Padding.Left + bounds.X + (bounds.Width * at), view.Padding.Top + bounds.Y + (bounds.Height / 2) - view.ScrollValue));
    }

    [Test]
    public void ShowsTheTextWithoutMarkup()
    {
        MarkdownView view = Create();
        Host(view, 460, 600);
        True(view.PlainText.StartsWith("Cold storage check\nDoor 3 was open for 12 minutes. See the cooling log.", StringComparison.Ordinal), view.PlainText);
        True(view.PlainText.Contains("alarm.Reset(door: 3);\nlog.Write(\"closed\");"), view.PlainText);
        Equal(string.Empty, new MarkdownView().Text);
        view.Text = null;
        Equal(string.Empty, view.Text);
        Equal(string.Empty, view.PlainText);
        DoEvents();
    }

    [Test]
    public void ItIsAsHighAsItsText()
    {
        var short1 = new MarkdownView { Text = "One line.", FontFamily = TestFonts.LiberationSans };
        var long1 = new MarkdownView { Text = Sample, FontFamily = TestFonts.LiberationSans };
        Host(new StackPanel { Children = { short1, long1 } }, 400, 800);
        Near(21, short1.ActualHeight, 1);
        True(long1.ActualHeight > 300 && !long1.ScrollBarVisible, "no scroll bar");
        short1.Text = "One line.\n\nAnother one.";
        DoEvents();
        True(short1.ActualHeight > 45, "grows");
    }

    [Test]
    public void LinksAndCopyButtons()
    {
        MarkdownView view = Create();
        HeadlessWindow window = Host(view, 460, 600);
        MarkupLinkEventArgs clicked = null;
        view.LinkClick += (s, e) => clicked = e;
        Point link = PointOf(view, "cooling log");
        window.MouseMove(link.X, link.Y);
        DoEvents();
        Equal(Cursors.Hand, view.Cursor);
        Equal<object>("Log of door 3", view.ToolTip);
        window.Click(link.X, link.Y);
        DoEvents();
        Equal("https://example.com", clicked?.Url);
        Equal("cooling log", clicked.Text);
        Equal("Log of door 3", clicked.Title);
        Point word = PointOf(view, "minutes");
        window.MouseMove(word.X, word.Y);
        DoEvents();
        Equal(Cursors.IBeam, view.Cursor);

        MarkupText.CodeArea code = view.Content.CodeBlocks.Single();
        Equal("alarm.Reset(door: 3);\nlog.Write(\"closed\");", code.Code);
        Point button = PointIn(view, new Point(view.Padding.Left + code.Button.X + 13, view.Padding.Top + code.Button.Y + 13));
        window.Click(button.X, button.Y);
        DoEvents();
        Equal(code.Code, Clipboard.GetText());
        view.ShowCopyButton = false;
        DoEvents();
        True(view.Parts.All(p => p.Bounds != code.Button), "no copy button");
    }

    [Test]
    public void KeyboardReachesLinks()
    {
        MarkdownView view = Create("See [one](a) and [two](b).");
        HeadlessWindow window = Host(view, 400, 200);
        var urls = new List<string>();
        view.LinkClick += (s, e) => urls.Add(e.Url);
        view.Focus();
        DoEvents();
        window.Key(VkEnter);
        window.Key(VkTab);
        window.Key(VkEnter);
        DoEvents();
        Equal("a,b", string.Join(",", urls));
    }

    [Test]
    public void SelectsWithTheMouse()
    {
        MarkdownView view = Create();
        HeadlessWindow window = Host(view, 460, 600);
        int changes = 0;
        view.SelectionChanged += (s, e) => changes++;
        Point from = PointOf(view, "Door", 0.02), to = PointOf(view, "open", 0.98);
        window.Drag(from.X, from.Y, to.X, to.Y);
        DoEvents();
        Equal("Door 3 was open", view.SelectedText);
        True(changes > 0, "SelectionChanged");

        // Over a list and a table: the text between, one line per row.
        from = PointOf(view, "Check", 0.02);
        to = PointOf(view, "alarm", 0.98);
        window.Drag(from.X, from.Y, to.X, to.Y);
        DoEvents();
        Equal("Check the seal\nReset the alarm", view.SelectedText);

        Point word = PointOf(view, "minutes");
        window.DoubleClick(word.X, word.Y);
        DoEvents();
        Equal("minutes", view.SelectedText);
        window.MouseDown(word.X, word.Y, clickCount: 3);
        window.MouseUp(word.X, word.Y);
        DoEvents();
        Equal("Door 3 was open for 12 minutes. See the cooling log.", view.SelectedText);
        window.Key(VkC, KeyModifiers.Control);
        DoEvents();
        Equal("Door 3 was open for 12 minutes. See the cooling log.", Clipboard.GetText());
        from = PointOf(view, "Check");
        window.Click(from.X, from.Y);
        DoEvents();
        Equal(string.Empty, view.SelectedText);

        view.IsTextSelectionEnabled = false;
        window.DoubleClick(word.X, word.Y);
        DoEvents();
        Equal(string.Empty, view.SelectedText);
    }

    [Test]
    public void SelectsWithTheKeyboard()
    {
        MarkdownView view = Create("One two three\n\nfour");
        HeadlessWindow window = Host(view, 400, 200);
        view.Focus();
        view.Select(4, 0);
        window.Key(VkRight, KeyModifiers.Shift);
        Equal("t", view.SelectedText);
        window.Key(VkRight, KeyModifiers.Shift | KeyModifiers.Control);
        Equal("two ", view.SelectedText);
        window.Key(VkLeft, KeyModifiers.Shift);
        Equal("two", view.SelectedText);
        window.Key(VkEnd, KeyModifiers.Shift);
        Equal("two three", view.SelectedText);
        window.Key(VkDown, KeyModifiers.Shift);
        Equal("two three\nfour", view.SelectedText);
        window.Key(VkA, KeyModifiers.Control);
        Equal("One two three\nfour", view.SelectedText);
        Throws<ArgumentOutOfRangeException>(() => view.Select(-1, 2));
    }

    [Test]
    public void SelectionIsDrawnAndScrolls()
    {
        MarkdownView view = Create(string.Join("\n\n", Enumerable.Range(1, 60).Select(i => "Paragraph " + i)));
        HeadlessWindow window = Host(view, 400, 300);
        True(view.ScrollBarVisible, "scrolls");
        Point from = PointOf(view, "Paragraph 2", 0.02);
        Color before = PixelAt(window, (int)from.X + 3, (int)from.Y - 7);
        window.MouseDown(from.X, from.Y);
        window.MouseMove(from.X + 40, 340);
        DoEvents(400);
        True(view.ScrollValue > 50, "scrolls while the pointer is below the view");
        window.MouseUp(from.X + 40, 340);
        True(view.SelectedText.StartsWith("Paragraph 2\nParagraph 3", StringComparison.Ordinal) && view.SelectedText.Length > 150, view.SelectedText);
        view.SetScroll(0);
        DoEvents();
        True(before != PixelAt(window, (int)from.X + 3, (int)from.Y - 7), "the selection is drawn");
    }

    [Test]
    public void TextThatArrivesInParts()
    {
        var pieces = new List<string>();
        for (int i = 0; i < Sample.Length; i += 7)
        {
            pieces.Add(Sample.Substring(i, Math.Min(7, Sample.Length - i)));
        }

        MarkdownView whole = Create(), parts = Create(string.Empty);
        Host(new StackPanel { Children = { whole, parts } }, 460, 1200);
        foreach (string piece in pieces)
        {
            parts.AppendText(piece);
            parts.UpdateLayout();
        }

        Equal(Sample, parts.Text);
        Equal(whole.PlainText, parts.PlainText);
        Equal(whole.ActualHeight, parts.ActualHeight);

        // From another thread, in order.
        parts.Text = string.Empty;
        Task writer = Task.Run(() =>
        {
            foreach (string piece in pieces)
            {
                parts.AppendText(piece);
            }
        });
        while (!writer.IsCompleted)
        {
            DoEvents();
        }

        DoEvents();
        Equal(Sample, parts.Text);
        Equal(whole.PlainText, parts.PlainText);
    }

    [Test]
    public void ControlsInTheText()
    {
        const string text = "Before\n\n```chart sales\n1,2\n```\n\nAfter\n\n```other\ncode\n```";
        MarkdownView view = Create(text);
        var made = new List<MarkupBlock>();
        view.BlockTemplates["Chart"] = block =>
        {
            made.Add(block);
            return new Button { Content = block.Text, Height = 80 };
        };
        HeadlessWindow window = Host(view, 400, 400);
        Equal(1, made.Count);
        Equal("sales", made[0].Info);
        Equal("1,2", made[0].Text.Trim());
        var button = (Button)view.Hosted.Single();
        Near(368, button.ActualWidth, 1);
        Near(80, button.ActualHeight, 0.1);
        int clicks = 0;
        button.Click += (s, e) => clicks++;
        Point center = CenterOf(button);
        window.Click(center.X, center.Y);
        DoEvents();
        Equal(1, clicks);
        True(center.Y > PointOf(view, "Before").Y && center.Y < PointOf(view, "After").Y, "between the paragraphs");
        Equal(1, view.Content.CodeBlocks.Count);

        // The control stays when text is added, and moves when text above it changes.
        view.AppendText("\n\nMore");
        DoEvents();
        True(ReferenceEquals(button, view.Hosted.Single()), "kept");
        view.Text = "First\n\n" + view.Text;
        DoEvents();
        True(ReferenceEquals(button, view.Hosted.Single()), "kept");
        Equal(1, made.Count);

        // A block that still arrives has no control yet.
        view.Text = "x";
        DoEvents();
        Equal(0, view.Hosted.Count);
        view.AppendText("\n\n```chart\n1,");
        DoEvents();
        Equal(0, view.Hosted.Count);
        view.AppendText("2\n```\n");
        DoEvents();
        Equal(1, view.Hosted.Count);
        Equal("1,2", made[^1].Text.Trim());

        // A DataTemplate, and none.
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(MarkupBlock.Text)));
        view.BlockTemplates.Add("chart", new DataTemplate { VisualTree = factory });
        DoEvents();
        Equal(1, view.Hosted.Count);
        Equal("1,2", ((TextBlock)VisualTreeHelper.GetChild(view.Hosted[0], 0)).Text.Trim());
        view.BlockTemplates["chart"] = null;
        DoEvents();
        Equal(0, view.Hosted.Count);
        Equal(1, view.Content.CodeBlocks.Count);
    }

    [Test]
    public void CodeColorsAndTagsOfTheApplication()
    {
        const string text = "Hi <mention id=\"5\">Ann</mention>, <pick id=\"7\"/> now\n\n```cs\n██████ x\n```\n\nend <b>x</b>";
        MarkdownView view = Create(text);
        HeadlessWindow window = Host(view, 400, 300);
        string plain = view.PlainText;
        True(plain.Contains("<mention id=\"5\">Ann</mention>"), plain);
        var made = new List<MarkupBlock>();
        view.CodeHighlighter = (language, code) => language == "cs" ? [new MarkupHighlight(0, 6, Colors.Red) { IsUnderlined = true }] : null;
        view.TagHandlers["Mention"] = tag => MarkupTagContent.FromText("@" + tag.Text + tag.Attributes["id"], "color: blue");
        view.TagHandlers["pick"] = tag => MarkupTagContent.FromObject(tag.Attributes["id"]);
        view.BlockTemplates["pick"] = block =>
        {
            made.Add(block);
            return new Button { Content = block.Data, Width = 50, Height = 24, HorizontalAlignment = HorizontalAlignment.Left };
        };
        DoEvents();
        Equal("Hi @Ann5,  now\n██████ x\nend <b>x</b>", view.PlainText.TrimEnd().Replace("\n\n", "\n"));
        Point at = PointOf(view, "██████");
        Equal(Colors.Red, PixelAt(window, (int)at.X, (int)at.Y));
        var button = (Button)view.Hosted.Single();
        Equal("7", button.Content);
        Near(50, button.ActualWidth, 0.1);
        Equal(1, made.Count);

        // The button of the code copies all of it, also after a control, which has a position in the text.
        Equal("██████ x", view.Content.CodeBlocks.Single().Code);
        Equal(view.Content.Length, view.Content.CaretText.Length);

        // The same control while the text grows, and another one for other data.
        view.AppendText(" more");
        DoEvents();
        True(ReferenceEquals(button, view.Hosted.Single()), "kept");
        view.Text = text.Replace("7", "8");
        DoEvents();
        Equal("8", ((Button)view.Hosted.Single()).Content);

        view.TagHandlers.Clear();
        view.CodeHighlighter = null;
        view.Text = text;
        DoEvents();
        Equal(0, view.Hosted.Count);
        Equal(plain, view.PlainText);

        var chat = new ChatBox { CodeHighlighter = (_, _) => null };
        True(chat.CodeHighlighter is not null, "set");
        Equal(0, chat.TagHandlers.Count);
    }

    [Test]
    public void Images()
    {
        MarkdownView view = Create("![The logo](logo.png)\n\n![Later](later.png)");
        var asked = new List<string>();
        BitmapSource red = BitmapSource.Create(40, 30, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat(new byte[] { 0, 0, 255, 255 }, 1200).SelectMany(b => b).ToArray(), 160);
        view.ImageLoading += (s, e) =>
        {
            asked.Add(e.Source);
            e.Image = e.Source == "logo.png" ? red : null;
        };
        HeadlessWindow window = Host(view, 300, 200);
        Equal("logo.png,later.png", string.Join(",", asked));
        Equal(Colors.Red, PixelAt(window, 20, 20));
        double height = view.ContentHeight;
        view.SetImage("later.png", red);
        DoEvents();
        True(view.ContentHeight > height, "room for the image");
        Equal(Colors.Red, PixelAt(window, 20, 80));
        view.AppendText(" more");
        DoEvents();
        Equal(2, asked.Count);
    }

    [Test]
    public void ColorsOfTheThemeAndTheApplication()
    {
        MarkdownView view = Create("██████");
        HeadlessWindow window = Host(view, 300, 100);
        Point at = PointOf(view, "██");
        Color Pixel() => PixelAt(window, (int)at.X, (int)at.Y);
        Equal(ModernTheme.Parse("#13213B"), Pixel());
        ModernTheme.SetIsDark(Window.GetWindow(view), true);
        DoEvents();
        Equal(ModernTheme.Parse("#E5E9F2"), Pixel());
        view.Resources["Markdown.Text"] = Colors.Green;
        ModernTheme.Refresh(view);
        DoEvents();
        Equal(Colors.Green, Pixel());
        view.Foreground = Brushes.Blue;
        DoEvents();
        Equal(Colors.Blue, Pixel());
        view.StyleSheet = "p { color: #ff0000 }";
        DoEvents();
        Equal(Colors.Red, Pixel());
    }

    [Test]
    public void DrawsWithTheFontOfWpf()
    {
        // The system fonts, by the name WPF resolves them to: the same text is as wide as a TextBlock's.
        foreach (string family in new[] { "Segoe UI", "Consolas, Courier New", "Arial" })
        {
            foreach (FontWeight weight in new[] { FontWeights.Normal, FontWeights.Bold })
            {
                var text = new TextBlock { Text = "Outback Lager is still short", FontFamily = new FontFamily(family), FontSize = 14, FontWeight = weight };
                var view = new MarkdownView { Text = text.Text, FontFamily = text.FontFamily, FontSize = 14, FontWeight = weight };
                Host(new StackPanel { Children = { text, view }, Width = 380 }, 400, 100);
                text.Measure(new Size(1000, 100));
                Rect bounds = view.Content.BoundsOf(0, text.Text.Length)[0];
                Near(new FormattedText(text.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(text.FontFamily, text.FontStyle, weight, text.FontStretch), 14, Brushes.Black, 1).Width, bounds.Width, 2, family + " " + weight);
                CloseWindows();
            }
        }
    }

    [Test]
    public void SharpAtEveryScale()
    {
        var view = new HtmlView { Html = "<div style='background:#000;width:100px;height:300px'></div>", Padding = new Thickness(6), Margin = new Thickness(10.3, 7.4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        HeadlessWindow window = Host(view, 300, 400);
        window.ChangeScale(1.5);
        DoEvents();
        (byte[] pixels, int width, int height) = window.GetFrame().Value;
        True(width >= 440, "the window has the scale");

        // The view clips at its own edges, which are between two pixels here, so the picture is away from them.
        // From left to right and from top to bottom, over more than one bitmap: no blurred edge, no seam.
        int Soft(int count, Func<int, int> at) => Enumerable.Range(0, count).Count(i => pixels[(at(i) * 4) + 2] is > 0x10 and < 0xF0);
        int Black(int count, Func<int, int> at) => Enumerable.Range(0, count).Count(i => pixels[(at(i) * 4) + 2] <= 0x10);
        Equal(0, Soft(width, x => (100 * width) + x));
        Equal(0, Soft(height, y => (y * width) + 60));
        Equal(150, Black(width, x => (100 * width) + x));
        Equal(450, Black(height, y => (y * width) + 60));
    }

    [Test]
    public void RightToLeft()
    {
        MarkdownView view = Create("שלום עולם [קישור](a)");
        view.FlowDirection = FlowDirection.RightToLeft;
        view.FontFamily = TestFonts.DejaVuSans;
        HeadlessWindow window = Host(view, 400, 120);
        string url = null;
        view.LinkClick += (s, e) => url = e.Url;
        Point link = PointOf(view, "קישור"), first = PointOf(view, "שלום");
        True(first.X > link.X && first.X > 300, "from the right edge");
        window.Click(link.X, link.Y);
        window.DoubleClick(first.X, first.Y);
        DoEvents();
        Equal("a", url);
        Equal("שלום", view.SelectedText);
        Snapshot(window, "Chat", "MarkdownView.rtl");
    }

    [Test]
    public void AutomationPartsAndActions()
    {
        MarkdownView view = Create();
        Host(view, 460, 600);
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(view);
        Equal(System.Windows.Automation.Peers.AutomationControlType.Document, peer.GetAutomationControlType());
        string[] names = peer.GetChildren().Select(c => c.GetAutomationControlType() + ":" + c.GetName()).ToArray();
        True(names[0] == "Text:Cold storage check", names[0]);
        True(names[2] == "Hyperlink:cooling log", string.Join("|", names));
        True(names.Contains("Button:Copy code"), "copy button");
        True(names.Contains("Text:A 4 °C 4 °C"), string.Join("|", names));
        var actions = (IAutomationActions)view;
        string url = null;
        view.LinkClick += (s, e) => url = e.Url;
        actions.Invoke("click_link", new Dictionary<string, object> { ["link"] = "cooling log" });
        DoEvents();
        Equal("https://example.com", url);
        actions.Invoke("select_text", new Dictionary<string, object> { ["text"] = "until 14:00" });
        Equal("until 14:00", view.SelectedText);
        Equal<object>("Cold storage check", ((IAutomationData)view).GetData(0, 3).Rows[0][0]);
    }

    [Test]
    public void HtmlViewShowsHtml()
    {
        var view = new HtmlView { Html = "<style>.big { font-size: 24px }</style><p class=big>Invoice <b>2041</b></p><p><a href='x'>Open</a></p><object name=pay title=now></object>", FontFamily = TestFonts.LiberationSans, Padding = new Thickness(16) };
        MarkupBlock block = null;
        view.BlockTemplates["pay"] = b =>
        {
            block = b;
            return new Button { Content = "Pay", Width = 90, Height = 30, HorizontalAlignment = HorizontalAlignment.Left };
        };
        HeadlessWindow window = Host(view, 400, 300);
        Equal("now", block?.Info);
        Near(90, ((FrameworkElement)view.Hosted[0]).ActualWidth, 0.5);
        True(view.PlainText.StartsWith("Invoice 2041\nOpen", StringComparison.Ordinal), view.PlainText);
        string url = null;
        view.LinkClick += (s, e) => url = e.Url;
        Point link = PointOf(view, "Open");
        window.Click(link.X, link.Y);
        DoEvents();
        Equal("x", url);
        Equal(0, view.Content.CodeBlocks.Count);
    }

    [Test]
    public void Snapshot() => SnapshotThemes("Chat", "MarkdownView", 460, 560, () => Create());

    [Test]
    public void SnapshotHtml() => SnapshotThemes("Chat", "HtmlView", 460, 320, () => new HtmlView
    {
        FontFamily = TestFonts.LiberationSans,
        Padding = new Thickness(16),
        Html = "<h2>Invoice 2041</h2><p>Pavlova, Ltd.<br><small>Due on <b>15 January</b></small></p>"
            + "<table style='border-collapse:collapse;width:100%'><tr><th align=left>Product</th><th align=right>Quantity</th><th align=right>Total</th></tr>"
            + "<tr><td>Outback Lager</td><td align=right>24</td><td align=right>$360.00</td></tr></table>"
            + "<p style='background:#dcfce7;color:#166534;padding:8px 12px;border-radius:6px'>Approved</p><p><a href='https://example.com'>Open the order</a></p>",
    });
}
