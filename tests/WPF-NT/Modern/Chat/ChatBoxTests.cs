// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

public sealed class ChatBoxTests : ModernTest
{
    private const string Answer = """
        Three beverages are below their reorder level. After the units already on order arrive, only **Outback Lager** is still short.

        | Product | Stock | On order | Reorder at |
        |---|--:|--:|--:|
        | Chang | 17 | 40 | 25 |
        | Ipoh Coffee | 17 | 10 | 25 |
        | **Outback Lager** | 15 | 10 | 30 |

        ```chart
        Chang 57
        Ipoh Coffee 27
        Outback Lager 25
        ```
        """;

    private const string Copy = "<svg viewBox='0 0 24 24' fill='none' stroke='currentColor' stroke-width='1.8'><path d='M9 9h11v11H9zM5 15H4V4h11v1'/></svg>";

    internal static ChatBox Create(bool fill = true)
    {
        var me = new ChatBoxUser("You", "me");
        var anna = new ChatBoxUser("Anna Weber");
        var paul = new ChatBoxUser("Paul Novak");
        var chat = new ChatBox { User = me, Title = "Warehouse", Subtitle = "Anna, Paul and you", CanAttach = true, FontFamily = TestFonts.LiberationSans, TimeFormat = "HH:mm" };
        chat.Tools.Add(new ChatBoxTool("New conversation") { Icon = "<svg viewBox='0 0 24 24' fill='none' stroke='currentColor' stroke-width='1.8'><path d='M4 20h4L19 9l-4-4L4 16zM13 7l4 4'/></svg>", Placement = ChatBoxToolPlacement.Header });
        chat.Tools.Add(new ChatBoxTool("Urgent") { Kind = ChatBoxToolKind.Toggle });
        chat.Tools.Add(new ChatBoxTool("Copy") { Icon = Copy, Placement = ChatBoxToolPlacement.Message });
        chat.Tools.Add(new ChatBoxTool("Pin") { Kind = ChatBoxToolKind.Toggle, Placement = ChatBoxToolPlacement.Message });
        chat.BlockTemplates["chart"] = block =>
        {
            var series = new ChartSeries { Name = "Units after the orders", ChartType = ChartType.Column, ValueMember = "Units", CategoryMember = "Product" };
            return new ChartView
            {
                Title = "Units after the orders", Height = 170, Animated = false, Series = { series }, FontFamily = TestFonts.LiberationSans,
                DataSource = block.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(line => new { Product = line[..line.LastIndexOf(' ')], Units = double.Parse(line[line.LastIndexOf(' ')..], System.Globalization.CultureInfo.InvariantCulture) }).ToArray(),
            };
        };
        chat.PartTemplates["approval"] = part => new ActionCard
        {
            Title = "Order " + part.Data, Description = "24 x Outback Lager, $360.00", FontFamily = TestFonts.LiberationSans, HorizontalAlignment = HorizontalAlignment.Left, Width = 350, Height = 76,
            Actions = { new CardAction { Text = "Approve" }, new CardAction { Text = "Decline" } },
        };
        if (fill)
        {
            DateTime day = new(2026, 12, 21, 9, 12, 0);
            chat.Messages.Add(new ChatBoxMessage(me, "Which beverages are running low?", ChatBoxTextFormat.PlainText) { Time = day, Status = ChatBoxMessageStatus.Read });
            chat.Messages.Add(new ChatBoxMessage(anna, Answer) { Time = day.AddMinutes(2) });
            chat.Messages.Add(new ChatBoxMessage(me, "Paul, please order 24 Outback Lager.") { Time = day.AddMinutes(6), Status = ChatBoxMessageStatus.Failed });
            var last = new ChatBoxMessage(paul, "Done. See [the order](https://example.com/2041).") { Time = day.AddMinutes(7) };
            last.Parts.Add(new ChatBoxPart("approval", "2041"));
            last.Parts.Add(new ChatBoxAttachmentPart("order-2041.pdf") { Length = 48213 });
            chat.Messages.Add(last);
            chat.TypingUsers.Add(anna);
            chat.Suggestions.Add("Thanks!");
            chat.Suggestions.Add("When will it arrive?");
            chat.Attachments.Add(new ChatBoxAttachmentPart("shelf-12.jpg") { Length = 1_843_200, Image = Shelf() });
            chat.Attachments.Add(new ChatBoxAttachmentPart("delivery-note.pdf") { Length = 96_310 });
            chat.Attachments.Add(new ChatBoxAttachmentPart("cold-storage.mp4") { Length = 48_000_000, Progress = 0.6 });
        }

        return chat;
    }

    // A picture of a shelf with bottles.
    private static System.Windows.Media.Imaging.BitmapSource Shelf()
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xE3, 0xC8)), null, new Rect(0, 0, 120, 90));
            for (int i = 0; i < 6; i++)
            {
                var brush = new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(0x2F, 0x7D, 0x5B) : Color.FromRgb(0xB4, 0x53, 0x1F));
                dc.DrawRoundedRectangle(brush, null, new Rect(8 + (i * 18), 30, 13, 44), 3, 3);
                dc.DrawRectangle(brush, null, new Rect(12 + (i * 18), 16, 5, 16));
            }

            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x7A, 0x4B, 0x23)), null, new Rect(0, 74, 120, 8));
        }

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(120, 90, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] Encode(System.Windows.Media.Imaging.BitmapEncoder encoder, System.Windows.Media.Imaging.BitmapSource image)
    {
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static string TempFile(string name, byte[] content)
    {
        string folder = Directory.CreateTempSubdirectory("wpfnt-chat").FullName;
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static void WaitFor(Func<bool> condition, string what)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            True(watch.ElapsedMilliseconds < Budget(10000), what);
            DoEvents(10);
        }

        DoEvents();
    }

    private static ChatBoxAttachmentChip Chip(ChatBox chat, int index) => (ChatBoxAttachmentChip)Part<Panel>(chat, "PART_Attachments").Children[index];

    [Test]
    public void AddButtonOpensTheFileDialog()
    {
        var dialogs = ((HeadlessPlatform)WpfNt.Platform.PlatformServices.Current).HeadlessDialogs;
        dialogs.Reset();
        ChatBox chat = CreateEmpty();
        HeadlessWindow window = Host(chat, 480, 400);
        var button = Part<Button>(chat, "PART_Attach");
        True(!button.IsVisible && !chat.AllowDrop, "off by default");
        chat.CanAttach = true;
        chat.AllowedExtensions = ["pdf", ".PNG"];
        DoEvents();
        True(button.IsVisible, "add button");
        Equal("Attach files", AutomationProperties.GetName(button));
        string pdf = TempFile("order.pdf", new byte[2048]), png = TempFile("shelf.png", Encode(new System.Windows.Media.Imaging.PngBitmapEncoder(), Shelf()));
        dialogs.EnqueueFileDialog(WpfNt.Platform.Dialogs.PlatformFileDialogResult.Accepted([pdf, png], 1));
        var added = new List<string>();
        chat.AttachmentAdding += (s, e) => added.Add(e.Source + " " + e.Attachment.Name + " " + e.Cancel + " " + chat.Attachments.Count);
        ClickOn(window, button);
        WaitFor(() => chat.Attachments.Count == 2 && chat.Attachments[1].Image is not null, "attached");
        var request = dialogs.FileDialogs.Single();
        True(request.Multiselect, "several files");
        Equal("pdf,PNG", string.Join(",", request.Filters.Single().Extensions));
        Equal("Picker order.pdf False 0|Picker shelf.png False 1", string.Join("|", added));
        Equal(2048L, chat.Attachments[0].Length.Value);
        Equal(pdf, chat.Attachments[0].Source);
        using (Stream content = chat.Attachments[0].OpenRead())
        {
            Equal(2048L, content.Length);
        }

        Equal(120, ((System.Windows.Media.Imaging.BitmapSource)chat.Attachments[1].Image).PixelWidth);
        True(!Chip(chat, 0).ShowsPicture && Chip(chat, 1).ShowsPicture, "thumbnail");
        True(Part<TextBox>(chat, "PART_Input").IsKeyboardFocused, "the input has the keyboard");

        dialogs.EnqueueFileDialog(WpfNt.Platform.Dialogs.PlatformFileDialogResult.Cancelled);
        ClickOn(window, button);
        Equal(2, chat.Attachments.Count);
        chat.IsReadOnly = true;
        DoEvents();
        True(!button.IsVisible, "read only");
    }

    [Test]
    public void DroppedFilesAreAttached()
    {
        ChatBox chat = CreateEmpty();
        chat.AllowedExtensions = [".pdf"];
        HeadlessWindow window = Host(chat, 480, 400);
        string pdf = TempFile("a.pdf", new byte[10]), exe = TempFile("b.exe", new byte[10]);
        Point input = CenterOf(Part<TextBox>(chat, "PART_Input")), list = CenterOf(chat.List);
        True(!window.DropFiles(list.X, list.Y, pdf), "off by default");
        chat.CanAttach = true;
        var refused = new List<string>();
        chat.AttachmentAdding += (s, e) =>
        {
            Equal(ChatBoxAttachmentSource.Drop, e.Source);
            if (e.Cancel)
            {
                refused.Add(e.Attachment.Name);
            }
        };
        FrameworkElement hint = Part<FrameworkElement>(chat, "PART_DropHint");
        True(window.DragFilesEnter(list.X, list.Y), "accepted over the messages");
        True(window.DragFilesOver(input.X, input.Y), "accepted over the input");
        DoEvents();
        True(hint.IsVisible, "hint");
        Snapshot(window, "Chat", "ChatBox.drop");
        window.DragFilesLeave();
        DoEvents();
        True(!hint.IsVisible, "no hint after leaving");
        True(window.DropFiles(input.X, input.Y, pdf, exe, Path.GetDirectoryName(pdf)), "dropped on the input");
        DoEvents();
        True(!hint.IsVisible, "no hint after the drop");
        Equal("a.pdf", chat.Attachments.Single().Name);
        Equal("b.exe", string.Join(",", refused));
        Equal(string.Empty, chat.InputText);
        True(window.DropFiles(list.X, list.Y, pdf), "dropped on the messages");
        DoEvents();
        Equal(2, chat.Attachments.Count);
    }

    [Test]
    public void PastedPicturesAndFilesAreAttached()
    {
        const int vkV = 0x56;
        ChatBox chat = CreateEmpty();
        HeadlessWindow window = Host(chat, 480, 400);
        chat.FocusInput();
        Clipboard.SetImage(Shelf());
        window.Key(vkV, KeyModifiers.Control);
        DoEvents();
        Equal(0, chat.Attachments.Count);
        chat.CanAttach = true;
        window.Key(vkV, KeyModifiers.Control);
        WaitFor(() => chat.Attachments.Count == 1 && chat.Attachments[0].Image is not null, "a pasted picture");
        ChatBoxAttachmentPart picture = chat.Attachments[0];
        Equal("Pasted image.png", picture.Name);
        using (Stream content = picture.OpenRead())
        {
            Equal(0x89, content.ReadByte());
        }

        Clipboard.SetFileDropList([TempFile("a.pdf", new byte[10])]);
        window.Key(vkV, KeyModifiers.Control);
        DoEvents();
        Equal("a.pdf", chat.Attachments[1].Name);

        // Text with a picture of it, as a spreadsheet copies: the text.
        var both = new DataObject();
        both.SetText("A1");
        both.SetImage(Shelf());
        Clipboard.SetDataObject(both);
        window.Key(vkV, KeyModifiers.Control);
        DoEvents();
        Equal(2, chat.Attachments.Count);
        Equal("A1", chat.InputText);
        Clipboard.Clear();
    }

    [Test]
    public void ProgressAndErrorsOfAttachments()
    {
        ChatBox chat = CreateEmpty();
        chat.CanAttach = true;
        chat.InputText = "See the file";
        HeadlessWindow window = Host(chat, 480, 400);
        var file = ChatBoxAttachmentPart.FromBytes("a.pdf", new byte[3000]);
        file.Progress = 0;
        chat.Attachments.Add(file);
        DoEvents();
        var send = Part<Button>(chat, "PART_Send");
        ChatBoxAttachmentChip chip = Chip(chat, 0);
        True(!send.IsEnabled, "not while it loads");
        Equal(null, chat.Send());
        Equal(1, chat.Attachments.Count);
        System.Threading.Tasks.Task.Run(() =>
        {
            for (int i = 1; i <= 10; i++)
            {
                file.Progress = i / 10.0;
            }
        }).Wait();
        DoEvents();
        True(ReferenceEquals(chip, Chip(chat, 0)), "the chip stays");
        True(send.IsEnabled, "ready");
        file.Error = "Too large";
        DoEvents();
        Equal("Too large", chip.Detail);
        True(!send.IsEnabled, "not with an error");
        file.Error = null;
        DoEvents();
        Equal(ChatBoxMessageList.SizeText(3000), chip.Detail);
        Equal(1, chat.Send().Parts.OfType<ChatBoxAttachmentPart>().Count());
        Equal(0, chat.Attachments.Count);
        file.Error = "Refused by the server";
        DoEvents();
        Throws<InvalidOperationException>(() => new ChatBoxAttachmentPart("x").OpenRead());
        file.Progress = 7;
        Equal(1.0, file.Progress.Value);
    }

    [Test]
    public void PicturesOfCamerasAreUpright()
    {
        byte[] jpeg = Encode(new System.Windows.Media.Imaging.JpegBitmapEncoder(), Shelf());
        // An EXIF segment with one entry: orientation 6, big-endian.
        byte[] exif = [0xFF, 0xE1, 0, 34, .. "Exif\0\0MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0];
        byte[] turned = [.. jpeg[..2], .. exif, .. jpeg[2..]];
        var plain = (System.Windows.Media.Imaging.BitmapSource)ChatBoxThumbnail.Load(ChatBoxAttachmentPart.FromBytes("a.jpg", jpeg));
        var upright = (System.Windows.Media.Imaging.BitmapSource)ChatBoxThumbnail.Load(ChatBoxAttachmentPart.FromBytes("a.jpg", turned));
        Equal("120x90", plain.PixelWidth + "x" + plain.PixelHeight);
        Equal("90x120", upright.PixelWidth + "x" + upright.PixelHeight);
        Equal(null, ChatBoxThumbnail.Load(ChatBoxAttachmentPart.FromBytes("a.jpg", [1, 2, 3])));
        for (int i = 0; i < turned.Length && i < 60; i++)
        {
            ChatBoxThumbnail.JpegRotation(turned.AsSpan(0, i));
        }
    }

    [Test]
    public void Snapshot() => SnapshotThemes("Chat", "ChatBox", 520, 1215, () => Create(), new Thickness(8));

    private const int VkEnter = 0x0D, VkTab = 0x09, VkHome = 0x24;

    private static readonly ChatBoxUser Me = new("You", "me");
    private static readonly ChatBoxUser Anna = new("Anna Weber");

    private static ChatBox CreateEmpty() => new() { User = Me, FontFamily = TestFonts.LiberationSans, TimeFormat = "HH:mm" };

    private static T Part<T>(ChatBox chat, string name) where T : FrameworkElement => (T)chat.Template.FindName(name, chat);

    private static void ClickOn(HeadlessWindow window, FrameworkElement element)
    {
        Point point = CenterOf(element);
        window.MouseMove(point.X, point.Y);
        window.Click(point.X, point.Y);
        DoEvents();
    }

    private static void ClickOn(HeadlessWindow window, ChatBox chat, ChatBoxMessage message, string kind, object item)
    {
        ChatBoxMessageList list = chat.List;
        Rect bounds = list.FindPart(new ChatBoxMessageList.RowPart(message, kind, item))?.Bounds ?? throw new Exception("not shown: " + kind);
        Point point = PointIn(list, new Point(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2) - list.ScrollValue));
        window.MouseMove(point.X, point.Y);
        window.Click(point.X, point.Y);
        DoEvents();
    }

    private static void Fill(ChatBox chat, int count)
    {
        for (int i = 0; i < count; i++)
        {
            chat.Messages.Add(new ChatBoxMessage(i % 3 == 0 ? Me : Anna, $"Message {i}\n\nwith a **second** paragraph.") { Id = "m" + i, Time = new DateTime(2026, 12, 21, 9, 0, 0).AddMinutes(i) });
        }
    }

    [Test]
    public void EnterSendsAndShiftEnterStartsALine()
    {
        ChatBox chat = CreateEmpty();
        HeadlessWindow window = Host(chat, 480, 400);
        var log = new List<string>();
        chat.MessageSending += (s, e) => log.Add("sending " + e.Message.Text + " " + chat.Messages.Count);
        chat.MessageSent += (s, e) => log.Add("sent " + e.Message.Text + " " + chat.Messages.Count);
        True(!Part<ButtonBase>(chat, "PART_Send").IsEnabled, "nothing to send");
        True(chat.FocusInput(), "focus");
        window.Type("Hello");
        window.Key(VkEnter, KeyModifiers.Shift);
        window.Type("*there*");
        DoEvents();
        Equal("Hello\n*there*", chat.InputText.ReplaceLineEndings("\n"));
        True(Part<ButtonBase>(chat, "PART_Send").IsEnabled, "can be sent");
        window.Key(VkEnter);
        DoEvents();
        Equal(1, chat.Messages.Count);
        Equal(string.Empty, chat.InputText);
        Equal(string.Empty, Part<TextBox>(chat, "PART_Input").Text);
        Equal("me", chat.Messages[0].Sender.Id);
        // What the user writes is plain text: the stars stay.
        Equal("Hello\n*there*", chat.GetPlainText(chat.Messages[0]).ReplaceLineEndings("\n"));
        Equal(2, log.Count);
        True(log[0].EndsWith(" 0") && log[1].EndsWith(" 1"), string.Join("|", log));
        window.Key(VkEnter);
        window.Type("   ");
        window.Key(VkEnter);
        DoEvents();
        Equal(1, chat.Messages.Count);

        chat.InputText = string.Empty;
        chat.SendOnEnter = false;
        window.Type("a");
        window.Key(VkEnter);
        window.Type("b");
        DoEvents();
        Equal("a\nb", chat.InputText.ReplaceLineEndings("\n"));
        window.Key(VkEnter, KeyModifiers.Control);
        DoEvents();
        Equal(2, chat.Messages.Count);
    }

    [Test]
    public void SendingCanBeChangedOrCanceled()
    {
        ChatBox chat = CreateEmpty();
        chat.InputFormat = ChatBoxTextFormat.Markdown;
        HeadlessWindow window = Host(chat, 480, 400);
        bool cancel = true;
        chat.MessageSending += (s, e) =>
        {
            e.Cancel = cancel;
            e.Message.Id = "42";
            e.Message.Status = ChatBoxMessageStatus.Sending;
        };
        chat.InputText = "Order **24**";
        DoEvents();
        ClickOn(window, Part<Button>(chat, "PART_Send"));
        Equal(0, chat.Messages.Count);
        Equal("Order **24**", chat.InputText);
        cancel = false;
        ClickOn(window, Part<Button>(chat, "PART_Send"));
        Equal("42", chat.Messages.Single().Id);
        Equal("Order 24", chat.GetPlainText(chat.Messages[0]));
        Equal(ChatBoxMessageStatus.Sending, chat.Messages[0].Status);
        True(Part<TextBox>(chat, "PART_Input").IsKeyboardFocused, "the input has the keyboard again");
    }

    [Test]
    public void BusyShowsAStopButton()
    {
        ChatBox chat = CreateEmpty();
        chat.IsBusy = true;
        HeadlessWindow window = Host(chat, 480, 400);
        int stops = 0;
        chat.StopClick += (s, e) => { stops++; chat.IsBusy = false; };
        chat.InputText = "Next";
        Equal(null, chat.Send());
        chat.FocusInput();
        window.Key(VkEnter);
        DoEvents();
        Equal(0, chat.Messages.Count);
        Equal("Next", chat.InputText);
        Button button = Part<Button>(chat, "PART_Send");
        Equal("Stop", AutomationProperties.GetName(button));
        ClickOn(window, button);
        Equal(1, stops);
        Equal("Send", AutomationProperties.GetName(button));
        Equal(0, chat.Messages.Count);
        True(chat.Send() is not null, "sent");
    }

    [Test]
    public void ToolsInTheHeaderAndTheInput()
    {
        ChatBox chat = Create();
        var more = new ChatBoxTool("More") { Kind = ChatBoxToolKind.Menu, Placement = ChatBoxToolPlacement.Header, Items = { new ChatBoxTool("Export_all"), new ChatBoxTool("Mute") { Kind = ChatBoxToolKind.Toggle } } };
        chat.Tools.Add(more);
        chat.Tools.Insert(1, new ChatBoxTool("Scan a barcode") { Icon = Copy });
        HeadlessWindow window = Host(chat, 520, 700);
        var clicks = new List<string>();
        chat.ToolClick += (s, e) => clicks.Add(e.Tool.Name + (e.Message is null ? string.Empty : "!"));
        Panel header = Part<Panel>(chat, "PART_HeaderTools"), input = Part<Panel>(chat, "PART_InputTools");
        Equal(2, header.Children.Count);
        Equal(2, input.Children.Count);
        ClickOn(window, (FrameworkElement)header.Children[0]);
        ClickOn(window, (FrameworkElement)input.Children[0]);
        ClickOn(window, (FrameworkElement)input.Children[1]);
        Equal("New conversation,Scan a barcode,Urgent", string.Join(",", clicks));
        True(chat.Tools["Urgent"].IsChecked, "toggled");

        // A button stays while its tool changes.
        UIElement scan = input.Children[0];
        chat.Tools["Scan a barcode"].IsEnabled = false;
        chat.Tools["Urgent"].IsChecked = false;
        DoEvents();
        True(ReferenceEquals(scan, input.Children[0]) && !scan.IsEnabled, "disabled");
        Equal(false, ((ToggleButton)input.Children[1]).IsChecked);
        chat.Tools["Urgent"].IsVisible = false;
        DoEvents();
        Equal(1, input.Children.Count);

        clicks.Clear();
        ContextMenu menu = null;
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, e) => menu = (ContextMenu)s));
        ClickOn(window, (FrameworkElement)header.Children[1]);
        True(menu is { IsOpen: true }, "menu");
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Equal("Export_all", ((TextBlock)items[0].Header).Text);
        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, items[0]));
        items[1].IsChecked = true;
        items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, items[1]));
        menu.IsOpen = false;
        DoEvents();
        Equal("Export_all,Mute", string.Join(",", clicks));
        True(more.Items[1].IsChecked, "the item is checked");
    }

    [Test]
    public void ToolsUnderMessages()
    {
        ChatBox chat = Create();
        chat.Tools.Add(new ChatBoxTool("Order") { Kind = ChatBoxToolKind.Menu, Placement = ChatBoxToolPlacement.Message, Items = { new ChatBoxTool("Again"), new ChatBoxTool("Watch") { Kind = ChatBoxToolKind.Toggle } } });
        HeadlessWindow window = Host(chat, 520, 900);
        var clicks = new List<(ChatBoxTool Tool, ChatBoxMessage Message)>();
        chat.ToolClick += (s, e) => clicks.Add((e.Tool, e.Message));
        ChatBoxMessage last = chat.Messages[3];
        ClickOn(window, chat, last, "tool", chat.Tools["Copy"]);
        ClickOn(window, chat, last, "tool", chat.Tools["Pin"]);
        Equal(2, clicks.Count);
        True(clicks.All(c => c.Message == last), "the message");
        Equal("Pin", last.CheckedTools.Single());
        Equal(0, chat.Messages[1].CheckedTools.Count);
        True(!chat.Tools["Pin"].IsChecked, "the state is the message's");
        ClickOn(window, chat, last, "tool", chat.Tools["Pin"]);
        Equal(0, last.CheckedTools.Count);

        // The user's own messages have none.
        True(chat.List.FindPart(new ChatBoxMessageList.RowPart(chat.Messages[2], "tool", chat.Tools["Copy"])) is null, "own message");

        ContextMenu menu = chat.CreateMenu(chat.Tools["Order"], last);
        var watch = (MenuItem)menu.Items[1];
        watch.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, watch));
        Equal("Watch", last.CheckedTools.Single());
        True(((MenuItem)chat.CreateMenu(chat.Tools["Order"], last).Items[1]).IsChecked, "checked for this message");
        True(!((MenuItem)chat.CreateMenu(chat.Tools["Order"], chat.Messages[1]).Items[1]).IsChecked, "not for others");
    }

    [Test]
    public void SuggestionsAndAttachments()
    {
        ChatBox chat = CreateEmpty();
        chat.Suggestions.Add("Yes_please");
        chat.Suggestions.Add("No");
        chat.InputText = "draft";
        HeadlessWindow window = Host(chat, 480, 400);
        ClickOn(window, (FrameworkElement)Part<Panel>(chat, "PART_Suggestions").Children[0]);
        Equal("Yes_please", chat.Messages.Single().Text);
        Equal("draft", chat.InputText);
        chat.Suggestions.Clear();
        DoEvents();
        Equal(Visibility.Collapsed, Part<Panel>(chat, "PART_Suggestions").Visibility);

        chat.InputText = string.Empty;
        var a = new ChatBoxAttachmentPart("a.pdf") { Length = 2048 };
        chat.Attachments.Add(a);
        chat.Attachments.Add(new ChatBoxAttachmentPart("b.pdf"));
        DoEvents();
        Panel panel = Part<Panel>(chat, "PART_Attachments");
        Equal(2, panel.Children.Count);
        ClickOn(window, Chip(chat, 1).RemoveButton);
        Equal("a.pdf", chat.Attachments.Single().Name);
        ClickOn(window, Part<Button>(chat, "PART_Send"));
        Equal(2, chat.Messages.Count);
        Equal(0, chat.Attachments.Count);
        ChatBoxMessage sent = chat.Messages[1];
        True(ReferenceEquals(a, sent.Parts.Single()), "the file");
        ChatBoxAttachmentEventArgs clicked = null;
        chat.AttachmentClick += (s, e) => clicked = e;
        ClickOn(window, chat, sent, "attachment", a);
        True(clicked?.Attachment == a && clicked.Message == sent, "click");
    }

    [Test]
    public void TextArrivesFromOtherThreadsAndTheEndIsFollowed()
    {
        ChatBox chat = CreateEmpty();
        Fill(chat, 20);
        HeadlessWindow window = Host(chat, 480, 420);
        ChatBoxMessageList list = chat.List;
        True(list.MaxScroll > 300, "it scrolls");
        Near(list.MaxScroll, list.ScrollValue);
        ChatBoxMessage message = chat.Messages.Add(Anna);
        double before = list.MaxScroll;
        System.Threading.Tasks.Task Write(int count) => System.Threading.Tasks.Task.Run(() => System.Threading.Tasks.Parallel.For(0, count, i => message.AppendText("- **line** of text\n")));
        System.Threading.Tasks.Task writing = Write(40);
        while (!writing.IsCompleted)
        {
            DoEvents();
        }

        DoEvents();
        Equal(40, message.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Equal(1, message.Parts.Count);
        True(list.MaxScroll > before + 200, "it grew");
        Near(list.MaxScroll, list.ScrollValue);

        // Someone who reads further up is left there.
        Point at = CenterOf(list);
        window.Wheel(at.X, at.Y, 3);
        DoEvents();
        double reading = list.ScrollValue;
        True(reading < list.MaxScroll - 20, "scrolled up");
        Write(20).Wait();
        DoEvents();
        Near(reading, list.ScrollValue);
        chat.Messages.Add(Anna, "New");
        DoEvents();
        Near(reading, list.ScrollValue);

        // What the user sends is always shown.
        chat.Send("Mine");
        DoEvents();
        Near(list.MaxScroll, list.ScrollValue);
        chat.ScrollIntoView(chat.Messages[0]);
        DoEvents();
        True(list.ScrollValue < 40, "first message");
        chat.ScrollToEnd();
        DoEvents();
        Near(list.MaxScroll, list.ScrollValue);
    }

    [Test]
    public void OlderMessagesKeepThePlace()
    {
        ChatBox chat = CreateEmpty();
        Fill(chat, 20);
        HeadlessWindow window = Host(chat, 480, 420);
        ChatBoxMessageList list = chat.List;
        int asked = 0;
        double topBefore = 0;
        ChatBoxMessage first = chat.Messages[0];
        double TopOf(ChatBoxMessage m) => list.GetAutomationParts(null).Single(p => ReferenceEquals(p.Key, m)).Bounds.Top;
        chat.LoadOlder += (s, e) =>
        {
            asked++;
            topBefore = TopOf(first);
            chat.Messages.InsertOlder(Enumerable.Range(0, 10).Select(i => new ChatBoxMessage(Anna, "Older " + i) { Time = first.Time.AddMinutes(i - 10) }));
        };
        Equal(0, asked);
        Point at = CenterOf(list);
        for (int i = 0; i < 60 && asked == 0; i++)
        {
            window.Wheel(at.X, at.Y, 5);
            DoEvents();
        }

        DoEvents();
        Equal(1, asked);
        Equal(30, chat.Messages.Count);
        Equal("Older 0", chat.Messages[0].Text);

        // The heading of the day goes to the oldest message.
        Near(topBefore, TopOf(first), 41);
        True(list.ScrollValue > 200, "the older ones are above");
    }

    [Test]
    public void ControlsOfTheApplication()
    {
        ChatBox chat = CreateEmpty();
        int approved = 0;
        chat.PartTemplates["approval"] = part =>
        {
            var button = new Button { Content = "Approve " + part.Data, Width = 120, Height = 32, HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (s, e) => approved++;
            return button;
        };
        chat.BlockTemplates["chart"] = block => new Border { Height = 50, Tag = block.Text };
        var message = new ChatBoxMessage(Anna, "Please check:\n\n```chart\n1 2 3\n```");
        var approval = new ChatBoxPart("approval", 2041);
        message.Parts.Add(approval);
        message.Parts.Add(new ChatBoxPart("unknown"));
        chat.Messages.Add(message);
        HeadlessWindow window = Host(chat, 480, 420);
        ChatBoxMessageList list = chat.List;
        Equal(2, list.Hosted.Count);
        Button approve = list.Hosted.OfType<Button>().Single();
        Border chart = list.Hosted.OfType<Border>().Single();
        Equal("1 2 3", ((string)chart.Tag).Trim());
        ClickOn(window, approve);
        Equal(1, approved);

        // They stay while the message changes, and go with it.
        message.AppendText(string.Empty);
        message.Parts.Add(new ChatBoxTextPart("Thanks"));
        DoEvents();
        True(list.Hosted.Contains(approve) && list.Hosted.Contains(chart), "kept");
        message.Parts.Remove(approval);
        DoEvents();
        True(!list.Hosted.Contains(approve), "the part is gone");
        chat.Messages.Clear();
        DoEvents();
        Equal(0, list.Hosted.Count);
        Equal(Visibility.Visible, Part<FrameworkElement>(chat, "PART_EmptyDefault").Visibility);
    }

    [Test]
    public void HeaderInputAndEmptyViewCanBeReplaced()
    {
        ChatBox chat = CreateEmpty();
        chat.Header = new TextBlock { Text = "Own header" };
        chat.EmptyView = new TextBlock { Text = "Ask us" };
        chat.InputArea = new Button { Content = "Record" };
        Host(chat, 480, 400);
        True(((TextBlock)chat.Header).IsVisible && ((TextBlock)chat.EmptyView).IsVisible && ((Button)chat.InputArea).IsVisible, "shown");
        True(!Part<FrameworkElement>(chat, "PART_InputDefault").IsVisible, "no input");
        chat.Send("From the application");
        DoEvents();
        True(!((TextBlock)chat.EmptyView).IsVisible, "not empty");
        chat.Header = null;
        chat.InputArea = null;
        chat.Title = "Warehouse";
        DoEvents();
        True(Part<TextBlock>(chat, "PART_Title").IsVisible && Part<FrameworkElement>(chat, "PART_InputDefault").IsVisible, "the usual ones again");
        chat.IsReadOnly = true;
        DoEvents();
        True(!Part<FrameworkElement>(chat, "PART_InputDefault").IsVisible, "read only");
        True(!Part<FrameworkElement>(chat, "PART_Footer").IsVisible, "no footer");
    }

    [Test]
    public void SavesAndLoadsJson()
    {
        ChatBox chat = Create();
        chat.Messages[1].Id = "a1";
        chat.Messages[3].CheckedTools.Add("Pin");
        chat.Messages[3].Parts.Add(new ChatBoxPart("order", new Dictionary<string, int> { ["amount"] = 24 }));
        chat.Messages.Add(new ChatBoxMessage(null, "<b>System</b>", ChatBoxTextFormat.Html));
        string json = chat.Messages.ToJson();
        var loaded = new ChatBoxMessageCollection();
        loaded.LoadJson(json);
        Equal(json, loaded.ToJson());
        Equal(5, loaded.Count);
        Equal("a1", loaded[1].Id);
        Equal("Anna Weber", loaded[1].Sender.Name);
        Equal(chat.Messages[1].Time, loaded[1].Time);
        Equal(ChatBoxMessageStatus.Failed, loaded[2].Status);
        Equal("Pin", loaded[3].CheckedTools.Single());
        Equal(48213L, loaded[3].Parts.OfType<ChatBoxAttachmentPart>().Single().Length.Value);
        Equal(24, loaded[3].Parts.Last().GetData<Dictionary<string, int>>()["amount"]);
        Equal(null, loaded[4].Sender);
        Equal(ChatBoxTextFormat.Html, ((ChatBoxTextPart)loaded[4].Parts[0]).Format);
        chat.Messages = loaded;
        Host(chat, 520, 700);
        Equal("System", chat.GetPlainText(loaded[4]));
        Throws<JsonException>(() => loaded.LoadJson("{}"));
        Throws<JsonException>(() => loaded.LoadJson("not json"));
        Equal(5, loaded.Count);
    }

    [Test]
    public void LinksImagesAndTheKeyboard()
    {
        ChatBox chat = Create();
        chat.Messages[3].AppendText(string.Empty);
        var sources = new List<string>();
        chat.ImageLoading += (s, e) => sources.Add(e.Source);
        chat.Messages.Add(Anna, "![Door](door.png) and [the log](https://example.com/log)");
        HeadlessWindow window = Host(chat, 520, 900);
        Equal("door.png", string.Join(",", sources));
        string url = null;
        chat.LinkClick += (s, e) => url = e.Url;
        chat.List.Focus();
        window.Key(VkTab, KeyModifiers.Shift);
        window.Key(VkTab);
        DoEvents();
        True(chat.List.IsKeyboardFocused, "Tab reaches the messages");
        for (int i = 0; i < 30 && url is null; i++)
        {
            window.Key(VkEnter);
            window.Key(VkTab);
            DoEvents();
        }

        True(url is not null, "a link by the keyboard");
        window.Key(VkHome, KeyModifiers.Control);
        DoEvents();
    }

    [Test]
    public void ColorsOfTheThemeAndTheApplication()
    {
        ChatBox chat = CreateEmpty();
        chat.Messages.Add(Me, "Hi");
        HeadlessWindow window = Host(chat, 400, 300);
        int Count(Color color)
        {
            (byte[] pixels, int width, int height) = window.GetFrame().Value;
            return Enumerable.Range(0, width * height).Count(i => pixels[(i * 4) + 2] == color.R && pixels[(i * 4) + 1] == color.G && pixels[i * 4] == color.B);
        }

        True(Count(Color.FromRgb(0xE9, 0xEA, 0xFF)) > 200, "bubble");
        chat.InputText = "Hi";
        DoEvents();
        Color accent = Color.FromRgb(0x49, 0x46, 0xEE);
        True(Count(accent) > 400, "send button");
        Equal(Colors.White, ((SolidColorBrush)((ChatBoxIcon)Part<Button>(chat, "PART_Send").Content).GetValue(ChatBoxIcon.ForegroundProperty)).Color);
        ModernTheme.SetIsDark(Window.GetWindow(chat), true);
        DoEvents();
        True(Count(Color.FromRgb(0x3A, 0x3D, 0x73)) > 200, "dark bubble");
        True(Count(Color.FromRgb(0x23, 0x25, 0x2B)) > 20000, "dark background");
        chat.Resources["ChatBox.OwnBubble"] = Colors.Teal;
        chat.Resources["ChatBox.Background"] = Colors.Maroon;
        chat.InvalidateMeasure();
        chat.List.InvalidateVisual();
        DoEvents();
        True(Count(Colors.Teal) > 200, "own bubble of the application");
        True(Count(Colors.Maroon) > 20000, "background of the application");
    }

    [Test]
    public void AutomationSeesAndDrivesTheChat()
    {
        ChatBox chat = Create();
        Host(chat, 520, 700);
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(chat);
        Equal("Warehouse", peer.GetName());
        AutomationPeer list = UIElementAutomationPeer.CreatePeerForElement(chat.List);
        Equal(AutomationControlType.List, list.GetAutomationControlType());
        AutomationPeer[] items = list.GetChildren().Where(c => c.GetAutomationControlType() == AutomationControlType.ListItem).ToArray();
        Equal(4, items.Length);
        True(items[0].GetName().StartsWith("You, 09:12", StringComparison.Ordinal) && items[0].GetName().EndsWith("running low?", StringComparison.Ordinal), items[0].GetName());
        True(items[3].GetChildren().Any(c => c.GetName() == "order-2041.pdf"), "attachment");

        var actions = (IAutomationActions)chat;
        object Do(string name, params (string, object)[] arguments)
        {
            object result = actions.Invoke(name, arguments.ToDictionary(a => a.Item1, a => a.Item2));
            DoEvents();
            return result;
        }

        var log = new List<string>();
        chat.ToolClick += (s, e) => log.Add(e.Tool.Name);
        chat.LinkClick += (s, e) => log.Add(e.Url);
        chat.AttachmentClick += (s, e) => log.Add(e.Attachment.Name);
        chat.StopClick += (s, e) => log.Add("stop");
        Do("click_attachment", ("attachment", "order-2041.pdf"));
        Do("click_link", ("link", "the order"), ("message", "Done."));
        Do("click_tool", ("tool", "Pin"), ("message", 1));
        Do("click_tool", ("tool", "Urgent"));
        Equal("order-2041.pdf,https://example.com/2041,Pin,Urgent", string.Join(",", log));
        Equal("Pin", chat.Messages[1].CheckedTools.Single());
        Throws<MS.Internal.WpfNt.Automation.AutomationException>(() => Do("send", ("text", "Not ready")));
        Do("remove_attachment", ("attachment", "cold-storage.mp4"));
        Do("attach_files", ("paths", new[] { TempFile("list.csv", [65]) }));
        Equal("shelf-12.jpg,delivery-note.pdf,list.csv", string.Join(",", chat.Attachments.Select(a => a.Name)));
        Do("send", ("text", "From a tool"));
        Equal("From a tool", chat.Messages[^1].Text);
        Do("click_suggestion", ("suggestion", "Thanks!"));
        Equal("Thanks!", chat.Messages[^1].Text);
        Do("scroll_to_message", ("message", 0));
        True(chat.List.ScrollValue < 40, "scrolled");
        chat.IsBusy = true;
        Do("stop");
        Equal("stop", log[^1]);
        AutomationDataPage data = ((IAutomationData)chat).GetData(0, 2);
        Equal(2, data.Rows.Count);
        Equal<object>("You", data.Rows[0][0]);
        Equal<object>("Which beverages are running low?", data.Rows[0][2]);
    }

    [Test]
    public void ManyMessagesStayFast()
    {
        ChatBox chat = CreateEmpty();
        Fill(chat, 1000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Host(chat, 480, 420);
        long show = watch.ElapsedMilliseconds;
        ChatBoxMessage message = chat.Messages.Add(Anna);
        DoEvents();
        watch.Restart();
        for (int i = 0; i < 50; i++)
        {
            message.AppendText("word ");
            chat.UpdateLayout();
            DoEvents();
        }

        long each = watch.ElapsedMilliseconds / 50;
        Console.WriteLine($"  1000 messages: shown in {show} ms, {each} ms for each piece of text");
        True(show < Budget(6000), $"shown in {show} ms");
        True(each < Budget(100), $"{each} ms for each piece of text");
    }

    [Test]
    public void SnapshotRightToLeft() => SnapshotThemes("Chat", "ChatBox.rtl", 460, 420, () =>
    {
        ChatBox chat = CreateEmpty();
        chat.FlowDirection = FlowDirection.RightToLeft;
        chat.Title = "\u05de\u05d7\u05e1\u05df";
        chat.Messages.Add(new ChatBoxMessage(Me, "\u05e9\u05dc\u05d5\u05dd") { Time = new DateTime(2026, 12, 21, 9, 0, 0) });
        chat.Messages.Add(new ChatBoxMessage(Anna, "\u05e9\u05dc\u05d5\u05dd **\u05e2\u05d5\u05dc\u05dd**") { Time = new DateTime(2026, 12, 21, 9, 1, 0) });
        return chat;
    }, new Thickness(8));

    [Test]
    public void BubblesAreAsNarrowAsTheirText()
    {
        foreach ((FlowDirection direction, string text) in new[]
        {
            (FlowDirection.LeftToRight, "Hello"), (FlowDirection.RightToLeft, "\u05e9\u05dc\u05d5\u05dd"), (FlowDirection.RightToLeft, "Hello"),
        })
        {
            ChatBox chat = CreateEmpty();
            chat.FlowDirection = direction;
            chat.Messages.Add(Me, text);
            Host(chat, 480, 300);
            True(chat.List.Texts.Single().Text.Size.Width < 60, direction + " " + text + " " + chat.List.Texts.Single().Text.Size);
            CloseWindows();
        }
    }

    [Test]
    public void SnapshotEmpty() => SnapshotThemes("Chat", "ChatBox.empty", 460, 320, () =>
    {
        ChatBox chat = Create(fill: false);
        chat.Attachments.Add(new ChatBoxAttachmentPart("order-2041.pdf") { Length = 48213, Error = "Larger than 25 MB" });
        chat.IsBusy = true;
        return chat;
    }, new Thickness(8));
}
