// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace ThemeBuilder;

/// <summary>The pictures of docs/themes/THEME-BUILDER.md, rendered with the headless platform (<c>--shots dir</c>).</summary>
internal static class Shots
{
    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var window = new MainWindow { Width = 1600, Height = 960, Left = 0, Top = 0 };
        window.Show();
        HeadlessWindow main = Program.Headless.HeadlessWindows.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        main.Resize(1600, 960);
        Settle(600);
        BuilderModel model = window.Model;

        // A new theme: the quick page, the preview in light.
        Save(main, Path.Combine(directory, "new-theme.png"));

        // A violet accent with rounder corners and a larger font.
        model.Edit(d => d.Name = "Violet");
        QuickEdits.ApplyAccent(model, ColorMath.Parse("#7C3AED"), null);
        QuickEdits.SetCornerRadius(model, 12, null);
        QuickEdits.SetFontSize(model, 15, null);
        window.Preview.Regenerate();
        Settle(400);
        Save(main, Path.Combine(directory, "violet-quick.png"));

        // The tokens, the preview in dark on lists and data.
        window.Editors.SelectedIndex = 2;
        window.Preview.SetDark(true);
        window.Preview.Gallery.SelectedIndex = 1;
        Settle(400);
        Save(main, Path.Combine(directory, "violet-tokens-dark.png"));

        // A teal theme based on Breeze: its palette (the KDE roles), menus and a context menu.
        model.New("Breeze");
        model.Edit(d => d.Name = "Teal");
        QuickEdits.ApplyAccent(model, ColorMath.Parse("#0F766E"), null);
        window.Editors.SelectedIndex = 1;
        window.Preview.SetDark(false);
        window.Preview.Gallery.SelectedIndex = 2;
        window.Preview.Regenerate();
        Settle(400);
        window.Preview.ContextMenu.PlacementTarget = window.Preview.ContextTarget;
        window.Preview.ContextMenu.Placement = PlacementMode.Relative;
        window.Preview.ContextMenu.HorizontalOffset = 20;
        window.Preview.ContextMenu.VerticalOffset = 40;
        window.Preview.ContextMenu.IsOpen = true;
        Settle(700);
        SaveWithPopups(main, Path.Combine(directory, "teal-breeze-palette.png"));
        window.Preview.ContextMenu.IsOpen = false;

        // The metrics and the type ramp, compared with the base theme.
        window.Editors.SelectedIndex = 3;
        window.Preview.Gallery.SelectedIndex = 3;
        QuickEdits.SetControlHeight(model, 36, null);
        model.Edit(d => d.Metrics["FontFamily"] = MetricValue.Of("DejaVu Serif, Georgia"));
        window.Preview.Regenerate();
        Settle(400);
        Save(main, Path.Combine(directory, "teal-metrics.png"));

        // The JSON page.
        window.Editors.SelectedIndex = 5;
        window.Preview.Gallery.SelectedIndex = 0;
        window.Preview.SetDark(true);
        Settle(400);
        Save(main, Path.Combine(directory, "teal-json-dark.png"));
        window.Close();
        return 0;
    }

    private static void Settle(int minimumMilliseconds, int quietMilliseconds = 300)
    {
        var watch = Stopwatch.StartNew();
        int last = -1;
        long changed = 0;
        while (watch.ElapsedMilliseconds < minimumMilliseconds || watch.ElapsedMilliseconds - changed < quietMilliseconds)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            int frames = Program.Headless.HeadlessWindows.Windows.Sum(w => w.FrameCount);
            if (frames != last)
            {
                last = frames;
                changed = watch.ElapsedMilliseconds;
            }

            if (watch.ElapsedMilliseconds > 10000)
            {
                break;
            }

            Thread.Sleep(15);
        }
    }

    private static void SavePng(string path, byte[] premultipliedBgra, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, premultipliedBgra, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
        Console.WriteLine(path);
    }

    private static void Save(HeadlessWindow window, string path)
    {
        (byte[] pixels, int width, int height) = window.GetFrame() ?? throw new InvalidOperationException("The window has not presented a frame.");
        SavePng(path, pixels, width, height);
    }

    private static void SaveWithPopups(HeadlessWindow main, string path)
    {
        (byte[] back, int width, int height) = main.GetFrame().Value;
        byte[] result = (byte[])back.Clone();
        foreach (HeadlessWindow popup in Program.Headless.HeadlessWindows.Windows.Where(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible))
        {
            if (popup.GetFrame() is not (byte[] top, int dw, int dh))
            {
                continue;
            }

            int ox = popup.ScreenPosition.X - main.ScreenPosition.X, oy = popup.ScreenPosition.Y - main.ScreenPosition.Y;
            for (int y = 0; y < dh; y++)
            {
                for (int x = 0; x < dw; x++)
                {
                    int tx = ox + x, ty = oy + y;
                    if (tx < 0 || ty < 0 || tx >= width || ty >= height)
                    {
                        continue;
                    }

                    int si = ((y * dw) + x) * 4, di = ((ty * width) + tx) * 4;
                    double a = top[si + 3] / 255.0;
                    for (int k = 0; k < 4; k++)
                    {
                        result[di + k] = (byte)Math.Min(255, top[si + k] + (result[di + k] * (1 - a)));
                    }
                }
            }
        }

        SavePng(path, result, width, height);
    }
}
