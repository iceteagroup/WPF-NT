// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The clipboard outside Win32 with a system clipboard that shares HTML, links, files and images
/// (IPlatformClipboard.GetContent/SetContent), as Android's does.
/// </summary>
public sealed class RichClipboardTests : ModernTest
{
    private sealed class FakeClipboard : IPlatformClipboard
    {
        public PlatformClipboardContent Content;

        public event Action Changed;

        public string GetText() => Content?.Text;

        public void SetText(string text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

        public PlatformClipboardContent GetContent() => Content;

        public void SetContent(PlatformClipboardContent content)
        {
            Content = content.IsEmpty ? null : content;
            Changed?.Invoke();
        }

        // Another application copies.
        public void Place(PlatformClipboardContent content)
        {
            Content = content;
            Changed?.Invoke();
        }
    }

    private static BitmapSource Pixels(int width, int height, Color color)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = 255;
        }

        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    [Test]
    public void RichClipboard_HtmlImageFilesLinks_BothWays()
    {
        var fake = new FakeClipboard();
        IPlatformClipboard previous = Platform.Clipboard;
        Platform.Clipboard = fake;
        try
        {
            // WPF copies: text, HTML (CF_HTML) and an image reach the system clipboard; the data object stays whole.
            var data = new DataObject();
            data.SetText("Bold text");
            data.SetData(DataFormats.Html, MS_ToCfHtml("<b>Bold</b> text"));
            data.SetData(DataFormats.Rtf, @"{\rtf1 Bold text}");
            data.SetImage(Pixels(4, 3, Colors.Red));
            Clipboard.SetDataObject(data);
            Equal("Bold text", fake.Content.Text);
            Equal("<b>Bold</b> text", fake.Content.Html);
            True(fake.Content.Png is { Length: > 8 } png && png[1] == (byte)'P', "an image as PNG");
            True(fake.Content.Token is not null, "a token");
            True(Clipboard.ContainsData(DataFormats.Rtf), "the whole data object while it is current");

            // Another application copies HTML, a link, files and an image: WPF reads them in its formats.
            fake.Place(new PlatformClipboardContent
            {
                Html = "<p>Hello <i>web</i></p>",
                Uris = new[] { "https://example.org/a" },
                Files = new[] { "/tmp/a.txt", "/tmp/b.png" },
                Png = fake.Content.Png,
            });
            True(!Clipboard.ContainsData(DataFormats.Rtf), "replaced");
            Equal("https://example.org/a", Clipboard.GetText());
            string cfHtml = (string)Clipboard.GetData(DataFormats.Html);
            True(cfHtml.StartsWith("Version:0.9", StringComparison.Ordinal) && cfHtml.Contains("<p>Hello <i>web</i></p>", StringComparison.Ordinal), cfHtml);
            Equal("https://example.org/a", (string)Clipboard.GetData("UniformResourceLocatorW"));
            Equal("/tmp/a.txt|/tmp/b.png", string.Join("|", Clipboard.GetFileDropList().Cast<string>()));
            True(Clipboard.ContainsImage(), "an image");
            BitmapSource image = Clipboard.GetImage();
            Equal(4, image.PixelWidth);
            Equal(3, image.PixelHeight);

            // The CF_HTML fragment round-trips.
            Clipboard.SetData(DataFormats.Html, cfHtml);
            Equal("<p>Hello <i>web</i></p>", fake.Content.Html);
        }
        finally
        {
            Platform.Clipboard = previous;
            Clipboard.Clear();
        }
    }

    // A system clipboard that asks the user before another application's content is read (iOS): it peeks.
    private sealed class PeekingClipboard : IPlatformClipboard
    {
        public PlatformClipboardContent Content;
        public int Reads;

        public event Action Changed;

        public string GetText() => GetContent()?.Text;

        public void SetText(string text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

        public PlatformClipboardContent GetContent()
        {
            Reads++;
            return Content;
        }

        public PlatformClipboardContent PeekContent() => Content is null ? new PlatformClipboardContent() : new PlatformClipboardContent
        {
            Text = Content.Text is null ? null : string.Empty,
            Html = Content.Html is null ? null : string.Empty,
            Png = Content.Png is null ? null : Array.Empty<byte>(),
            Token = Content.Token,
        };

        public void SetContent(PlatformClipboardContent content)
        {
            Content = content.IsEmpty ? null : content;
            Changed?.Invoke();
        }

        public void Place(PlatformClipboardContent content)
        {
            Content = content;
            Changed?.Invoke();
        }
    }

    [Test]
    public void PeekingClipboard_ReadsOnlyWhenDataIsAskedFor()
    {
        var fake = new PeekingClipboard();
        IPlatformClipboard previous = Platform.Clipboard;
        Platform.Clipboard = fake;
        try
        {
            // Another application copied: whether text is there (a paste command's update) does not read it.
            fake.Place(new PlatformClipboardContent { Text = "from another app", Html = "<b>from</b> another app" });
            True(Clipboard.ContainsText(), "text present");
            True(Clipboard.ContainsData(DataFormats.Html), "HTML present");
            True(!Clipboard.ContainsImage(), "no image");
            Equal(0, fake.Reads);

            // A paste reads it.
            Equal("from another app", Clipboard.GetText());
            True(fake.Reads > 0, "read on paste");
            Equal("<b>from</b> another app", MS_HtmlOf((string)Clipboard.GetData(DataFormats.Html)));

            // What WPF placed is used whole while the clipboard holds it, without reading it back.
            var data = new DataObject();
            data.SetText("ours");
            data.SetData(DataFormats.Rtf, @"{\rtf1 ours}");
            Clipboard.SetDataObject(data);
            int reads = fake.Reads;
            True(Clipboard.ContainsData(DataFormats.Rtf), "our data object");
            Equal("ours", Clipboard.GetText());
            Equal(reads, fake.Reads);
        }
        finally
        {
            Platform.Clipboard = previous;
            Clipboard.Clear();
        }
    }

    // A system clipboard seen only on the paste key (the browser): a menu's Paste reads it first (RefreshThen).
    private sealed class RefreshingClipboard : IPlatformClipboard
    {
        public string Seen;
        public string System;
        public int Refreshes;
        private Action _pending;

        public event Action Changed;

        public string GetText() => Seen;

        public void SetText(string text)
        {
            Seen = text;
            Changed?.Invoke();
        }

        public PlatformClipboardContent PeekContent() => new() { Text = Seen ?? string.Empty };

        public void RefreshThen(Action then)
        {
            Refreshes++;
            _pending = then;
        }

        // The page's answer to the read.
        public void Answer()
        {
            Seen = System;
            Changed?.Invoke();
            Action then = _pending;
            _pending = null;
            then?.Invoke();
        }
    }

    [Test]
    public void TextBoxMenuPaste_ReadsTheSystemClipboardFirst()
    {
        var fake = new RefreshingClipboard { System = "from another app" };
        IPlatformClipboard previous = Platform.Clipboard;
        Platform.Clipboard = fake;
        try
        {
            var box = new TextBox { Width = 200, Text = "abc" };
            HeadlessWindow window = Host(new StackPanel { Children = { box } }, 300, 200);
            box.Focus();
            box.CaretIndex = 3;
            DoEvents();

            // Nothing seen yet, but another application may hold text: Paste is enabled.
            Point at = CenterOf(box);
            window.Click(at.X, at.Y, PointerButton.Right);
            DoEvents(100);
            MenuItem paste = PresentationSource.CurrentSources.OfType<PresentationSource>()
                .Select(s => s.RootVisual).OfType<FrameworkElement>()
                .SelectMany(Descendants).OfType<MenuItem>()
                .Single(m => m.Command == System.Windows.Input.ApplicationCommands.Paste);
            True(paste.IsEnabled, "Paste enabled");

            // The click reads the system clipboard; the paste waits for the answer.
            IntPtr handle = ((System.Windows.Interop.IWin32Window)PresentationSource.FromVisual(paste)).Handle;
            HeadlessWindow popup = Windowing.Windows.Last(w => w.Handle == handle);
            Point p = CenterOf(paste);
            popup.Click(p.X, p.Y);
            DoEvents(50);
            Equal(1, fake.Refreshes);
            Equal("abc", box.Text);
            fake.Answer();
            DoEvents(50);
            Equal("abcfrom another app", box.Text);

            // Closed while the fake clipboard is the platform's: a focused text box asks the clipboard whether it can paste.
            CloseWindows();
        }
        finally
        {
            Platform.Clipboard = previous;

            // Empty, not cleared: the closed menu's Paste item still asks its text box whether it can paste, and
            // without a platform clipboard a cleared clipboard has no data object at all.
            Clipboard.SetDataObject(new DataObject());
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (DependencyObject d in Descendants(VisualTreeHelper.GetChild(root, i)))
            {
                yield return d;
            }
        }
    }

    private static string MS_HtmlOf(string cfHtml)
    {
        int start = cfHtml.IndexOf("<!--StartFragment-->", StringComparison.Ordinal);
        int end = cfHtml.IndexOf("<!--EndFragment-->", StringComparison.Ordinal);
        return start >= 0 && end > start ? cfHtml[(start + "<!--StartFragment-->".Length)..end] : cfHtml;
    }

    // The CF_HTML header Windows applications write.
    private static string MS_ToCfHtml(string fragment)
    {
        const string Header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string Prefix = "<html><body><!--StartFragment-->";
        const string Suffix = "<!--EndFragment--></body></html>";
        int header = string.Format(System.Globalization.CultureInfo.InvariantCulture, Header, 0, 0, 0, 0).Length;
        int startFragment = header + Prefix.Length;
        int endFragment = startFragment + System.Text.Encoding.UTF8.GetByteCount(fragment);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, Header, header, endFragment + Suffix.Length, startFragment, endFragment) + Prefix + fragment + Suffix;
    }
}
