// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfNt.Apps.HelloWindow;

/// <summary>
/// DragDrop.xaml: <c>DragSource</c> drags a data object out with <see cref="DragDrop.DoDragDrop"/> (text, HTML, a file in
/// the temporary folder, a 48x32 image and the custom format <c>WpfNt.Probe.Custom</c>; copy allowed, or what
/// <c>HELLO_DRAG_EFFECTS</c> names) and prints <c>DRAG RESULT effect queries=n feedback=n</c>; <c>DropTarget</c>
/// accepts drops with a copy and prints <c>DROP formats=... text=... files=... custom=... image=WxH</c>.
/// </summary>
internal static class DragDropProbe
{
    internal const string CustomFormat = "WpfNt.Probe.Custom";

    internal static void Attach(Window window)
    {
        if (window.FindName("DragSource") is Border source)
        {
            AttachSource(source, window.FindName("Status") as TextBlock);
        }

        if (window.FindName("DropTarget") is Border target)
        {
            AttachTarget(target, window.FindName("DropLabel") as TextBlock);
        }

        // The text box's own drag and drop: what it selects, drags and receives.
        if (window.FindName("Input") is TextBox input)
        {
            input.SelectionChanged += (_, _) => Console.WriteLine($"SELECTED {input.SelectionLength}");
            bool querying = false;
            input.AddHandler(DragDrop.QueryContinueDragEvent, new QueryContinueDragEventHandler((_, e) =>
            {
                if (!querying)
                {
                    querying = true;
                    Console.WriteLine("INPUT DRAG STARTED");
                }

                if (e.Action != DragAction.Continue)
                {
                    querying = false;
                    Console.WriteLine($"INPUT DRAG {e.Action}");
                }
            }), handledEventsToo: true);
            input.AddHandler(DragDrop.DragEnterEvent, new DragEventHandler((_, e) => Console.WriteLine($"INPUT DRAGENTER allowed={e.AllowedEffects} effects={e.Effects} text={e.Data.GetDataPresent(DataFormats.UnicodeText)}")), handledEventsToo: true);
            input.AddHandler(DragDrop.DropEvent, new DragEventHandler((_, e) => Console.WriteLine($"INPUT DROP effects={e.Effects} handled={e.Handled}")), handledEventsToo: true);
        }
    }

    private static void AttachSource(Border source, TextBlock? status)
    {
        Point? pressed = null;
        source.MouseLeftButtonDown += (_, e) => pressed = e.GetPosition(source);
        source.MouseLeftButtonUp += (_, _) => pressed = null;
        source.MouseMove += (_, e) =>
        {
            if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            Vector moved = e.GetPosition(source) - start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            pressed = null;
            DataObject data = CreateData();
            int queries = 0, feedback = 0;
            var effects = new List<DragDropEffects>();
            QueryContinueDragEventHandler onQuery = (_, _) => queries++;
            GiveFeedbackEventHandler onFeedback = (_, f) =>
            {
                feedback++;
                if (effects.Count == 0 || effects[^1] != f.Effects)
                {
                    effects.Add(f.Effects);
                }
            };
            source.QueryContinueDrag += onQuery;
            source.GiveFeedback += onFeedback;
            Console.WriteLine("DRAG START");
            DragDropEffects allowed = Enum.TryParse(Environment.GetEnvironmentVariable("HELLO_DRAG_EFFECTS"), out DragDropEffects parsed) ? parsed : DragDropEffects.Copy;
            DragDropEffects result = DragDrop.DoDragDrop(source, data, allowed);
            source.QueryContinueDrag -= onQuery;
            source.GiveFeedback -= onFeedback;
            string line = $"DRAG RESULT {result} queries={queries} feedback={feedback} effects={string.Join("/", effects)}";
            Console.WriteLine(line);
            status?.Text = line;
        };
    }

    private static DataObject CreateData()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wpfnt-dnd");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "wpfnt-dragged.txt");
        File.WriteAllText(file, "A file dragged out of a WPF NT window.\r\n");

        var data = new DataObject();
        data.SetText("Hello from a WPF NT drag");
        data.SetData(DataFormats.Html, "<b>WPF NT</b> html");
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { file });
        data.SetImage(CreateImage());
        data.SetData(CustomFormat, new byte[] { 0x57, 0x50, 0x46, 0x4E, 0x54 });
        return data;
    }

    private static BitmapSource CreateImage()
    {
        const int Width = 48, Height = 32;
        byte[] pixels = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int i = ((y * Width) + x) * 4;
                pixels[i] = (byte)(x * 5);
                pixels[i + 1] = (byte)(y * 7);
                pixels[i + 2] = 0xC0;
                pixels[i + 3] = 0xFF;
            }
        }

        BitmapSource image = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, pixels, Width * 4);
        image.Freeze();
        return image;
    }

    private static void AttachTarget(Border target, TextBlock? label)
    {
        Brush idle = target.Background;
        DragEventHandler accept = (_, e) =>
        {
            e.Effects = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Move;
            e.Handled = true;
        };
        target.DragEnter += (s, e) =>
        {
            target.Background = Brushes.LightGreen;
            accept(s, e);
        };
        target.DragOver += accept;
        target.DragLeave += (_, _) => target.Background = idle;
        target.Drop += (_, e) =>
        {
            target.Background = idle;
            accept(target, e);
            IDataObject data = e.Data;
            string formats = string.Join(",", data.GetFormats(false));
            string? text = data.GetData(DataFormats.UnicodeText) as string;
            string files = data.GetData(DataFormats.FileDrop) is string[] paths ? string.Join("|", paths) : string.Empty;
            string custom = data.GetData(CustomFormat) switch
            {
                byte[] bytes => Convert.ToHexString(bytes),
                MemoryStream stream => Convert.ToHexString(stream.ToArray()),
                _ => string.Empty,
            };
            bool html = data.GetDataPresent(DataFormats.Html);
            string image = data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap ? $"{bitmap.PixelWidth}x{bitmap.PixelHeight}" : "none";
            string line = $"DROP formats={formats} text={text} files={files} custom={custom} html={html} image={image} allowed={e.AllowedEffects}";
            Console.WriteLine(line);
            label?.Text = $"Dropped: {text}\n{Path.GetFileName(files)} image {image} custom {custom}";
        };
    }
}
