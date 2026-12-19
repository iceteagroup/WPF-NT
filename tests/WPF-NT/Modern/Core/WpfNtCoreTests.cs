// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using MS.Internal.WpfNt.Text;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Tests of WPF NT core fixes (windows, popups, capture, layout, text, harness, data objects) found while porting the
/// modern controls.
/// </summary>
public sealed class WpfNtCoreTests : ModernTest
{
    // 1. Layout of a closed window.

    [Test]
    public void ClosedWindow_PendingMeasure_DoesNotFail()
    {
        var b = new Border { Width = 10, Height = 10 };
        Host(b, 100, 100);
        b.Width = 20;
        CloseWindows();
        DoEvents();
        Equal(20d, b.Width);
    }

    [Test]
    public void ClosedWindow_Layout_DoesNotFail()
    {
        var window = new Window { Width = 100, Height = 100, WindowStyle = WindowStyle.None, Content = new Border() };
        window.Show();
        DoEvents();
        window.Close();
        window.InvalidateMeasure();
        window.UpdateLayout();
        window.Measure(new Size(50, 50));
        window.Arrange(new Rect(0, 0, 50, 50));
        DoEvents();
    }

    // 2. Popups.

    [Test]
    public void Popup_Reopens()
    {
        var popup = new Popup
        {
            Placement = PlacementMode.Absolute,
            HorizontalOffset = 200,
            VerticalOffset = 200,
            Child = new Border { Width = 50, Height = 30, Background = Brushes.Red },
        };
        for (int i = 0; i < 3; i++)
        {
            popup.IsOpen = true;
            DoEvents();
            True(Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible), $"popup shown ({i})");
            popup.IsOpen = false;
            DoEvents();
            True(!Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup), $"popup closed ({i})");
        }
    }

    [Test]
    public void Popup_InWindow_Reopens_AndChangesClosedContent()
    {
        var target = new Button { Content = "Target", Width = 80, Height = 24 };
        var text = new TextBox { Width = 100 };
        var popup = new Popup { PlacementTarget = target, Child = new Border { Background = Brushes.White, Child = text } };
        var panel = new StackPanel { Children = { target, popup } };
        Host(panel, 300, 200);
        popup.IsOpen = true;
        DoEvents();
        text.Focus();
        popup.IsOpen = false;
        DoEvents();
        popup.IsOpen = true;
        DoEvents();
        True(Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible), "popup reopened");
        popup.IsOpen = false;
        DoEvents();

        // Changes in a closed popup's content lay out without a window.
        target.Focus();
        ((Border)popup.Child).Child = null;
        popup.Child = null;
        popup.Child = new TextBlock { Text = "Again" };
        DoEvents();
        popup.IsOpen = true;
        DoEvents();
        True(Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible), "popup with new child");
    }

    // 3. Mouse capture.

    [Test]
    public void Capture_ReleasedFromCode()
    {
        var b = new Border { Width = 50, Height = 50, Background = Brushes.Gray };
        Host(b, 100, 100);
        True(b.CaptureMouse(), "captured");
        Equal<IInputElement>(b, Mouse.Captured);
        b.ReleaseMouseCapture();
        Equal<IInputElement>(null, Mouse.Captured);
        True(b.CaptureMouse(), "captured again");
        Mouse.Capture(null);
        Equal<IInputElement>(null, Mouse.Captured);
    }

    [Test]
    public void Capture_ReleasedWhenStaysOpenFalsePopupClosedFromCode()
    {
        int clicks = 0;
        var button = new Button { Content = "Click", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        var popup = new Popup { PlacementTarget = button, StaysOpen = false, Child = new Border { Width = 60, Height = 40, Background = Brushes.Red } };
        HeadlessWindow window = Host(new StackPanel { Children = { button } }, 300, 200);
        popup.IsOpen = true;
        DoEvents();
        True(Mouse.Captured is not null, "popup captures");
        popup.IsOpen = false;
        DoEvents();
        Equal<IInputElement>(null, Mouse.Captured);
        Point p = CenterOf(button);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
    }

    [Test]
    public void Capture_ReleasedWhenContextMenuClosedFromCode()
    {
        int clicks = 0;
        var button = new Button { Content = "Click", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        HeadlessWindow window = Host(new StackPanel { Children = { button } }, 300, 200);
        var menu = new ContextMenu { PlacementTarget = button, Items = { new MenuItem { Header = "Item" } } };
        menu.IsOpen = true;
        DoEvents();
        menu.IsOpen = false;
        DoEvents();
        Equal<IInputElement>(null, Mouse.Captured);
        Point p = CenterOf(button);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
    }

    // 4. Owned windows and dialogs.

    [Test]
    public void Owner_CenterOwner_ShowDialog()
    {
        int clicks = 0;
        var button = new Button { Content = "Main", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        HeadlessWindow main = Host(new StackPanel { Children = { button } }, 400, 300);
        Window mainWindow = Window.GetWindow(button);

        var owned = new Window { Owner = mainWindow, Width = 200, Height = 100, WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        owned.Show();
        DoEvents();
        HeadlessWindow ownedHeadless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(ownedHeadless.Owner == main, "platform owner");
        Equal(new PixelPoint(40 + 100, 40 + 100), ownedHeadless.ScreenPosition);
        Near(140, owned.Left);
        Near(140, owned.Top);
        True(mainWindow.OwnedWindows.Cast<Window>().Contains(owned), "owned windows");
        owned.Close();
        DoEvents();

        var dialog = new Window { Owner = mainWindow, Width = 100, Height = 80, WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new Border() };
        bool mainClickedDuringDialog = false;
        bool ranInDialog = false;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            // Runs in the dialog's modal loop: the owner is disabled while the dialog is open.
            ranInDialog = dialog.IsVisible;
            Point p = CenterOf(button);
            main.Click(p.X, p.Y);
            DoEvents();
            mainClickedDuringDialog = clicks > 0;
            dialog.DialogResult = true;
        }));
        bool? result = dialog.ShowDialog();
        Equal<bool?>(true, result);
        True(ranInDialog, "ran in the modal loop");
        True(!mainClickedDuringDialog, "owner disabled during the dialog");
        DoEvents();
        Point q = CenterOf(button);
        main.Click(q.X, q.Y);
        DoEvents();
        Equal(1, clicks);
    }

    // 5. Window size and position after Show.

    [Test]
    public void WindowBounds_FollowProperties_AndUserResizes()
    {
        var content = new Border { Background = Brushes.Blue };
        HeadlessWindow headless = Host(content, 200, 100);
        Window window = Window.GetWindow(content);
        window.Width = 300;
        window.Height = 150;
        DoEvents();
        Equal(new PixelSize(300, 150), headless.ClientSize);
        Near(300, window.ActualWidth);
        Near(300, content.ActualWidth);
        window.Left = 70;
        window.Top = 80;
        Equal(new PixelPoint(70, 80), headless.ScreenPosition);

        // The user resizes and moves the window.
        headless.UserResize(250, 120);
        DoEvents();
        Near(250, window.Width);
        Near(120, window.Height);
        Near(250, window.ActualWidth);
        Near(120, content.ActualHeight);
        headless.UserMove(10, 20);
        DoEvents();
        Near(10, window.Left);
        Near(20, window.Top);

        // Maximize to the screen's work area, restore.
        WpfNt.Platform.PixelRect work = WpfNt.Platform.PlatformServices.Current.Screens.All[0].WorkArea;
        window.WindowState = WindowState.Maximized;
        DoEvents();
        Equal(new PixelSize(work.Width, work.Height), headless.ClientSize);
        Equal(new PixelPoint(work.X, work.Y), headless.ScreenPosition);
        window.WindowState = WindowState.Normal;
        DoEvents();
        Equal(new PixelSize(250, 120), headless.ClientSize);
        Equal(new PixelPoint(10, 20), headless.ScreenPosition);

        // Size to content.
        content.Width = 90;
        content.Height = 60;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        DoEvents();
        Equal(new PixelSize(90, 60), headless.ClientSize);
    }

    // Window.RestoreBounds: applications save it when they close and restore the window with it (ILSpy).
    [Test]
    public void RestoreBounds_AreTheNormalBounds_AlsoWhileMaximized()
    {
        var content = new Border { Background = Brushes.Blue };
        HeadlessWindow headless = Host(content, 200, 100);
        Window window = Window.GetWindow(content);
        window.Left = 70;
        window.Top = 80;
        DoEvents();
        Equal(new Rect(70, 80, 200, 100), window.RestoreBounds);

        // Maximized by the application.
        window.WindowState = WindowState.Maximized;
        DoEvents();
        Equal(new Rect(70, 80, 200, 100), window.RestoreBounds);
        window.WindowState = WindowState.Normal;
        DoEvents();
        headless.UserResize(250, 120);
        headless.UserMove(10, 20);
        DoEvents();
        Equal(new Rect(10, 20, 250, 120), window.RestoreBounds);

        // Maximized by the window manager, which resizes the window before it reports the state.
        WpfNt.Platform.PixelRect work = WpfNt.Platform.PlatformServices.Current.Screens.All[0].WorkArea;
        headless.UserSetState(WpfNt.Platform.Windowing.PlatformWindowState.Maximized, work);
        Equal(WindowState.Maximized, window.WindowState);
        Equal(new Rect(10, 20, 250, 120), window.RestoreBounds);
        DoEvents();
        Equal(new Rect(10, 20, 250, 120), window.RestoreBounds);
        headless.UserSetState(WpfNt.Platform.Windowing.PlatformWindowState.Normal, new WpfNt.Platform.PixelRect(10, 20, 250, 120));
        DoEvents();
        Equal(WindowState.Normal, window.WindowState);
        headless.UserMove(30, 40);
        Equal(new Rect(30, 40, 250, 120), window.RestoreBounds);

        // Minimized: the bounds to come back to.
        window.WindowState = WindowState.Minimized;
        DoEvents();
        Equal(new Rect(30, 40, 250, 120), window.RestoreBounds);
        window.WindowState = WindowState.Normal;
        DoEvents();
        window.Close();
        Equal(Rect.Empty, window.RestoreBounds);
    }

    // 6. DataGrid column widths.

    [Test]
    public void DataGrid_ColumnsKeepWidths_WhenFirstMeasuredNarrow()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = Enumerable.Range(0, 5).Select(i => new { Id = i, Name = "N" + i }).ToList(), HeadersVisibility = DataGridHeadersVisibility.Column };
        grid.Columns.Add(new DataGridTextColumn { Header = "A", Binding = new Binding("Id"), Width = 130 });
        grid.Columns.Add(new DataGridTextColumn { Header = "B", Binding = new Binding("Name"), Width = 130 });
        grid.Columns.Add(new DataGridTextColumn { Header = "C", Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var host = new Border { Width = 30, Child = grid, HorizontalAlignment = HorizontalAlignment.Left };
        Host(host, 600, 300);
        Wait(50);

        // As WPF: with star columns, the pixel columns shrink (to their minimum width) when the grid is too narrow ...
        Console.WriteLine($"  narrow: {grid.Columns[0].ActualWidth} {grid.Columns[1].ActualWidth} {grid.Columns[2].ActualWidth}");
        host.Width = 100;
        Wait(50);
        Console.WriteLine($"  100: {grid.Columns[0].ActualWidth} {grid.Columns[1].ActualWidth} {grid.Columns[2].ActualWidth}");

        // ... and get their widths back when it grows; the star column takes the rest.
        host.Width = 500;
        Wait(50);
        Equal(130d, grid.Columns[0].ActualWidth);
        Equal(130d, grid.Columns[1].ActualWidth);
        True(grid.Columns[2].ActualWidth > 150, $"star column takes the free space: {grid.Columns[2].ActualWidth}");
    }

    [Test]
    public void DataGrid_ColumnWidths_InNewWindow()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = Enumerable.Range(0, 5).Select(i => new { Id = i, Name = "N" + i }).ToList(), HeadersVisibility = DataGridHeadersVisibility.Column };
        grid.Columns.Add(new DataGridTextColumn { Header = "A", Binding = new Binding("Id"), Width = 130 });
        grid.Columns.Add(new DataGridTextColumn { Header = "B", Binding = new Binding("Name"), Width = 130 });
        grid.Columns.Add(new DataGridTextColumn { Header = "C", Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var window = new Window { Content = grid, WindowStyle = WindowStyle.None };
        window.Show();
        DoEvents();
        try
        {
            Equal(130d, grid.Columns[0].ActualWidth);
            Equal(130d, grid.Columns[1].ActualWidth);
            True(grid.Columns[2].ActualWidth > 300, $"star column: {grid.Columns[2].ActualWidth}");
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void DataGrid_ColumnWidths_AddedOrShownLater()
    {
        static DataGrid Create()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = Enumerable.Range(0, 5).Select(i => new { Id = i, Name = "N" + i }).ToList(), HeadersVisibility = DataGridHeadersVisibility.Column };
            grid.Columns.Add(new DataGridTextColumn { Header = "A", Binding = new Binding("Id"), Width = 130 });
            grid.Columns.Add(new DataGridTextColumn { Header = "B", Binding = new Binding("Name"), Width = 130 });
            grid.Columns.Add(new DataGridTextColumn { Header = "C", Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            return grid;
        }

        // Added to a shown window.
        var panel = new Grid();
        Host(panel, 600, 300);
        DataGrid added = Create();
        panel.Children.Add(added);
        Wait(50);
        Equal(130d, added.Columns[0].ActualWidth);
        True(added.Columns[2].ActualWidth > 250, $"star column: {added.Columns[2].ActualWidth}");

        // Collapsed first, then shown.
        DataGrid later = Create();
        var holder = new Border { Child = later, Visibility = Visibility.Collapsed };
        panel.Children.Clear();
        panel.Children.Add(holder);
        Wait(50);
        holder.Visibility = Visibility.Visible;
        Wait(50);
        Equal(130d, later.Columns[0].ActualWidth);
        True(later.Columns[2].ActualWidth > 250, $"star column: {later.Columns[2].ActualWidth}");
    }

    // 7. Font fallback.

    [Test]
    public void FontFallback_DrawsMissingGlyphsFromAnotherFont()
    {
        int Ink(string text)
        {
            var block = new TextBlock { Text = text, FontFamily = TestFonts.LiberationSans, FontSize = 40, Foreground = Brushes.Black };
            HeadlessWindow window = Host(block, 120, 60);
            (byte[] p, _, _) = window.GetFrame().Value;
            int ink = 0;
            for (int i = 0; i < p.Length; i += 4)
            {
                ink += p[i] < 128 ? 1 : 0;
            }

            CloseWindows();
            return ink;
        }

        int notdef = Ink("");
        int arrow = Ink("↻");
        Console.WriteLine($"  ink: notdef {notdef}, U+21BB {arrow}");
        True(arrow > 0 && arrow != notdef, "U+21BB is not drawn as .notdef");

        // The font "Liberation Sans" resolves to (itself on Linux, a substitute elsewhere) has no U+21BB.
        True(new Typeface("Liberation Sans").TryGetGlyphTypeface(out GlyphTypeface glyphs), "Liberation Sans resolves");
        True(!glyphs.CharacterToGlyphMap.ContainsKey(0x21BB), $"{glyphs.FamilyNames.Values.FirstOrDefault()} has no U+21BB");
    }

    [Test]
    public void VariableFont_NamedInstancesAreFacesDrawnAtTheirCoordinates()
    {
        // WpfNtVariableTest.ttf (Assets/Fonts): a wght axis 100-900 (default 400) whose gvar deltas widen the glyphs
        // towards 900, and the named instances Light (300), Regular (400) and Bold (700). SDM lists the instances as faces:
        // Bold is the Bold instance (not a simulated bold of the default one), drawn and measured with its deltas.
        var family = new FontFamily(new Uri("pack://application:,,,/WpfNt.Modern.Tests;component/Assets/Fonts/"), "./#WpfNt Variable Test");
        double Width(FontWeight weight, out StyleSimulations simulations)
        {
            var typeface = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
            True(typeface.TryGetGlyphTypeface(out GlyphTypeface glyphs), "the family resolves");
            simulations = glyphs.StyleSimulations;
            return new FormattedText("ABCabc", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 48, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
        }

        double regular = Width(FontWeights.Normal, out StyleSimulations regularSimulations);
        double bold = Width(FontWeights.Bold, out StyleSimulations boldSimulations);
        Equal(StyleSimulations.None, regularSimulations);
        Equal(StyleSimulations.None, boldSimulations);

        // At wght 700 the deltas are 0.6 of the 20 % at 900: about 12 % wider.
        True(bold > regular * 1.08 && bold < regular * 1.16, $"Bold instance {bold:0.0} against Regular {regular:0.0}");
    }

    [Test]
    public void FontFallback_SkipsFacesWithoutOutlines()
    {
        // A bitmap-only face (Noto Color Emoji: CBDT, no glyf/CFF; Apple Color Emoji: sbix) is listed, but WPF NT draws
        // glyphs from outlines: it must cover no characters, so emoji come from an outline font instead of empty advances.
        GlyphTypeface GlyphsOf(FontFamily family) =>
            new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface();
        bool HasOutlines(GlyphTypeface g) => FontHasOutlineTables(g);

        FontFamily bitmap = Fonts.SystemFontFamilies.FirstOrDefault(f => GlyphsOf(f) is { } g && !HasOutlines(g));
        if (bitmap is null)
        {
            Console.WriteLine("  (skipped: no bitmap-only font installed)");
            return;
        }

        GlyphTypeface bitmapGlyphs = GlyphsOf(bitmap);
        int[] emoji = [0x1F600, 0x2764, 0x263A, 0x2705, 0x1F44D, 0x1F680];
        int[] mapped = emoji.Where(cp => bitmapGlyphs.CharacterToGlyphMap.TryGetValue(cp, out ushort glyph) && glyph != 0).ToArray();
        True(mapped.Length > 0, $"{bitmap.Source} maps an emoji in its cmap");
        foreach (int cp in mapped)
        {
            True(!bitmapGlyphs.CharacterToGlyphMap.ContainsKey(cp), $"{bitmap.Source} covers no characters (U+{cp:X})");
            string text = char.ConvertFromUtf32(cp);
            FontFallback.MapUnresolved(new CharacterBufferRange(text, 0, text.Length), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal, out FontFamily fallback);
            Console.WriteLine($"  U+{cp:X}: fallback {fallback?.Source ?? "(none)"}");
            True(fallback is null || HasOutlines(GlyphsOf(fallback)), $"U+{cp:X} falls back to {fallback?.Source}, which has outlines");
        }

        // Drawn: an emoji an outline font has, through fallback from Liberation Sans and with the bitmap family asked for.
        int drawable = mapped.FirstOrDefault(cp => Fonts.SystemFontFamilies.Any(f => GlyphsOf(f) is { } g && HasOutlines(g) && g.CharacterToGlyphMap.ContainsKey(cp)));
        if (drawable == 0)
        {
            Console.WriteLine("  (drawing skipped: no outline font has these emoji)");
            return;
        }

        foreach (FontFamily family in new[] { TestFonts.LiberationSans, bitmap })
        {
            var block = new TextBlock { Text = char.ConvertFromUtf32(drawable), FontFamily = family, FontSize = 40, Foreground = Brushes.Black };
            HeadlessWindow window = Host(block, 120, 60);
            Snapshot(window, "Core", "FontFallback.Emoji." + (family == bitmap ? "Explicit" : "Fallback"));
            (byte[] p, _, _) = window.GetFrame().Value;
            int ink = 0;
            for (int i = 0; i < p.Length; i += 4)
            {
                ink += p[i] < 128 ? 1 : 0;
            }

            CloseWindows();
            Console.WriteLine($"  U+{drawable:X} in {family.Source}: ink {ink}");
            True(ink > 0, $"U+{drawable:X} set in {family.Source} is drawn");
        }
    }

    /// <summary>Whether a face's table directory lists glyf, CFF or CFF2 (read from the font file, not through WPF NT).</summary>
    private static bool FontHasOutlineTables(GlyphTypeface glyphs)
    {
        // From the file (GlyphTypeface.GetFontStream opens it through Win32 CreateFile, which WPF NT does not have off Windows).
        using Stream stream = File.OpenRead(glyphs.FontUri.LocalPath);
        var reader = new BinaryReader(stream);
        uint ReadUInt32() => (uint)((reader.ReadByte() << 24) | (reader.ReadByte() << 16) | (reader.ReadByte() << 8) | reader.ReadByte());
        ushort ReadUInt16() => (ushort)((reader.ReadByte() << 8) | reader.ReadByte());
        if (ReadUInt32() == 0x74746366) // 'ttcf'
        {
            ReadUInt32();
            uint count = ReadUInt32();
            int index = (int)Math.Min((uint)glyphs.FontDWrite.GetFontFace().Index, count - 1);
            stream.Position = 12 + (4 * index);
            stream.Position = ReadUInt32() + 4;
        }

        ushort tables = ReadUInt16();
        stream.Position += 6;
        for (int i = 0; i < tables; i++)
        {
            uint tag = ReadUInt32();
            stream.Position += 12;
            if (tag is 0x676C7966 or 0x43464620 or 0x43464632) // glyf, "CFF ", CFF2
            {
                return true;
            }
        }

        return false;
    }

    // 8. Harness.

    [Test]
    public void DoEvents_WaitsForTheFrameOfTheLatestChange()
    {
        var border = new Border { Background = Brushes.Red };
        var heavy = new WrapPanel();
        for (int i = 0; i < 2000; i++)
        {
            heavy.Children.Add(new TextBlock { Text = "Item " + i, Margin = new Thickness(2) });
        }

        HeadlessWindow window = Host(new Grid { Children = { heavy, border } }, 1600, 1000);
        Equal(Colors.Red, PixelAt(window, 5, 5));
        foreach (Color c in new[] { Colors.Blue, Colors.Lime, Colors.Yellow })
        {
            border.Background = new SolidColorBrush(c);
            heavy.Children.Add(new TextBlock { Text = "More" });
            DoEvents();
            Equal(c, PixelAt(window, 5, 5));
        }
    }

    // 9. Data objects.

    [Test]
    public void DataObject_FileDrop_InProcess()
    {
        string[] files = { "/tmp/a.txt", "/tmp/b.png" };
        var data = new DataObject(DataFormats.FileDrop, files);
        True(data.GetDataPresent(DataFormats.FileDrop), "present");
        Equal(string.Join("|", files), string.Join("|", (string[])data.GetData(DataFormats.FileDrop)));
        True(data.ContainsFileDropList(), "file drop list");
        Equal(2, data.GetFileDropList().Count);
        var text = new DataObject();
        text.SetText("hello");
        Equal("hello", text.GetText());
        True(text.GetFormats().Contains(DataFormats.UnicodeText), "formats");
    }

    // 10. Waits on a dispatcher thread.

    [Test]
    public void DispatcherSynchronizationContext_WaitsUnderLockContention()
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var context = new DispatcherSynchronizationContext(dispatcher);
        SynchronizationContext previous = SynchronizationContext.Current;
        object gate = new();
        using var held = new ManualResetEventSlim();
        var owner = new Thread(() =>
        {
            lock (gate)
            {
                held.Set();
                Thread.Sleep(200);
            }
        });
        owner.Start();
        held.Wait();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            // As the renderer's locks while the dispatcher has processing disabled (layout, render).
            using (dispatcher.DisableProcessing())
            {
                lock (gate)
                {
                }

                using var signaled = new ManualResetEvent(true);
                Equal(0, context.Wait(new[] { signaled.SafeWaitHandle.DangerousGetHandle() }, false, 100));
            }

            lock (gate)
            {
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            owner.Join();
        }
    }
}
