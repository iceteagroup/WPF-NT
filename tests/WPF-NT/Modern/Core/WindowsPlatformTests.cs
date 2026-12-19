// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows;
using WpfNt.Windows;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The native Windows backend's pure logic (WpfNt.Platform.Windows, runs anywhere): key, click, wheel, composition and
/// pen translation, the clipboard formats (CF_HTML, CF_HDROP, DIB and PNG), monitor scales, settings conversions,
/// drop effects, and the platform-window options and calls WPF NT makes (decorations, modal disabling). What needs
/// Windows itself runs in .github/workflows/wpfnt-windows.yml.
/// </summary>
public sealed class WindowsPlatformTests : ModernTest
{
    [Test]
    public void Keys_ModifiersBecomeLeftOrRight_ScanCodeAndRepeatFromLParam()
    {
        // lParam: repeat count 1, scan code in bits 16-23, extended bit 24, previous state bit 30.
        static long LParam(int scan, bool extended = false, bool repeat = false) => 1 | ((long)scan << 16) | (extended ? 1L << 24 : 0) | (repeat ? 1L << 30 : 0);

        KeyEvent shift = WindowsInput.TranslateKey(true, 0x10, LParam(0x2A), KeyModifiers.Shift, 10);
        Equal(0xA0, shift.VirtualKey);
        Equal(0x2A, shift.ScanCode);
        Equal(0xA1, WindowsInput.TranslateKey(true, 0x10, LParam(0x36), KeyModifiers.Shift, 10).VirtualKey);
        Equal(0xA2, WindowsInput.TranslateKey(true, 0x11, LParam(0x1D), KeyModifiers.Control, 10).VirtualKey);
        Equal(0xA3, WindowsInput.TranslateKey(true, 0x11, LParam(0x1D, extended: true), KeyModifiers.Control, 10).VirtualKey);
        Equal(0xA4, WindowsInput.TranslateKey(true, 0x12, LParam(0x38), KeyModifiers.Alt, 10).VirtualKey);
        Equal(0xA5, WindowsInput.TranslateKey(false, 0x12, LParam(0x38, extended: true), KeyModifiers.None, 10).VirtualKey);

        KeyEvent a = WindowsInput.TranslateKey(true, 0x41, LParam(0x1E, repeat: true), KeyModifiers.None, 42);
        Equal(0x41, a.VirtualKey);
        True(a.IsDown && a.IsRepeat);
        Equal(42, a.Timestamp);
        True(!WindowsInput.TranslateKey(false, 0x41, LParam(0x1E, repeat: true), KeyModifiers.None, 42).IsRepeat, "a key up is no repeat");

        var down = new HashSet<int> { 0x10, 0x12, 0x5C };
        Equal(KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta, WindowsInput.Modifiers(vk => down.Contains(vk) ? unchecked((short)0x8000) : (short)1));
        True(WindowsInput.PassSystemKeyToWindows(0x73) && WindowsInput.PassSystemKeyToWindows(0x20), "Alt+F4 and Alt+Space reach Windows");
        True(!WindowsInput.PassSystemKeyToWindows(0x46) && !WindowsInput.PassSystemKeyToWindows(0x12), "Alt+F and Alt stay WPF's");
    }

    [Test]
    public void Chars_JoinSurrogates_DropControlCharacters()
    {
        char pending = '\0';
        Equal("a", WindowsInput.CharText('a', ref pending));
        Equal<string>(null, WindowsInput.CharText('\b', ref pending));
        Equal<string>(null, WindowsInput.CharText('\r', ref pending));
        Equal<string>(null, WindowsInput.CharText('\u0001', ref pending));
        string emoji = "\U0001F600";
        Equal<string>(null, WindowsInput.CharText(emoji[0], ref pending));
        Equal(emoji, WindowsInput.CharText(emoji[1], ref pending));
        Equal<string>(null, WindowsInput.CharText(emoji[1], ref pending));
        Equal("\u00E9", WindowsInput.CharText('\u00E9', ref pending));
    }

    [Test]
    public void Clicks_CountWithinTimeAndRectangle_PerButton()
    {
        var counter = new ClickCounter();
        Equal(1, counter.Press(PointerButton.Left, 10, 10, 1000, 500, 4, 4));
        Equal(2, counter.Press(PointerButton.Left, 11, 9, 1300, 500, 4, 4));
        Equal(3, counter.Press(PointerButton.Left, 11, 9, 1600, 500, 4, 4));
        Equal(1, counter.Press(PointerButton.Left, 11, 9, 2200, 500, 4, 4));
        Equal(1, counter.Press(PointerButton.Left, 20, 9, 2300, 500, 4, 4));
        Equal(1, counter.Press(PointerButton.Right, 20, 9, 2400, 500, 4, 4));
        Equal(2, counter.Press(PointerButton.Right, 20, 9, 2500, 500, 4, 4));
        counter.Reset();
        Equal(1, counter.Press(PointerButton.Right, 20, 9, 2600, 500, 4, 4));

        // The tick count wraps around.
        Equal(1, counter.Press(PointerButton.Left, 0, 0, int.MaxValue - 10, 500, 4, 4));
        Equal(2, counter.Press(PointerButton.Left, 0, 0, int.MinValue + 100, 500, 4, 4));
    }

    [Test]
    public void Wheel_DeltaInNotches()
    {
        Equal(1.0, WindowsInput.WheelNotches((IntPtr)(120 << 16)));
        Equal(-2.0, WindowsInput.WheelNotches((IntPtr)((-240 << 16) | 0x0008)));
        Equal(0.25, WindowsInput.WheelNotches((IntPtr)(30 << 16)));
    }

    /// <summary>Hidden and minimized windows are not rendered into (their next frame is drawn whole).</summary>
    [Test]
    public void Rendering_StopsWhileHiddenOrMinimized()
    {
        True(WindowsInput.IsRendered(shown: true, minimized: false));
        True(!WindowsInput.IsRendered(shown: true, minimized: true));
        True(!WindowsInput.IsRendered(shown: false, minimized: false));
        True(!WindowsInput.IsRendered(shown: false, minimized: true));
    }

    [Test]
    public void Composition_ClausesFromImeAttributes()
    {
        // ATTR_INPUT x2, ATTR_TARGET_CONVERTED x3, ATTR_CONVERTED x1.
        IReadOnlyList<CompositionClause> clauses = WindowsInput.Clauses(new byte[] { 0, 0, 1, 1, 1, 2 }, 6);
        Equal(3, clauses.Count);
        Equal(new CompositionClause(0, 2, CompositionClauseKind.Input), clauses[0]);
        Equal(new CompositionClause(2, 3, CompositionClauseKind.Target), clauses[1]);
        Equal(new CompositionClause(5, 1, CompositionClauseKind.Converted), clauses[2]);

        // Fewer attributes than characters: the rest is input; no attributes: none.
        IReadOnlyList<CompositionClause> partial = WindowsInput.Clauses(new byte[] { 3 }, 3);
        Equal(new CompositionClause(0, 1, CompositionClauseKind.Target), partial[0]);
        Equal(new CompositionClause(1, 2, CompositionClauseKind.Input), partial[1]);
        Equal<IReadOnlyList<CompositionClause>>(null, WindowsInput.Clauses(ReadOnlySpan<byte>.Empty, 3));
        Equal(0.5, WindowsInput.PenPressure(700, hasPressure: false));
        Near(0.5, WindowsInput.PenPressure(512, hasPressure: true), 0.001);
        Equal(1.0, WindowsInput.PenPressure(4096, hasPressure: true));
    }

    [Test]
    public void ClipboardHtml_RoundTrips_AndReadsOtherApplicationsFragments()
    {
        string html = "<b>Gr\u00FC\u00DFe</b> \u65E5\u672C";
        byte[] encoded = ClipboardFormats.EncodeHtml(html);
        Equal(0, encoded[^1]);
        string text = Encoding.UTF8.GetString(encoded, 0, encoded.Length - 1);
        True(text.StartsWith("Version:0.9\r\nStartHTML:", StringComparison.Ordinal), text);
        Equal(html, ClipboardFormats.DecodeHtml(encoded));

        // Offsets are bytes of UTF-8: what a browser writes.
        string fragment = "<i>\u00E9t\u00E9</i>";
        string body = "<html><body><!--StartFragment-->" + fragment + "<!--EndFragment--></body></html>";
        string header = "Version:0.9\r\nStartHTML:{0:D8}\r\nEndHTML:{1:D8}\r\nStartFragment:{2:D8}\r\nEndFragment:{3:D8}\r\n";
        int headerLength = string.Format(System.Globalization.CultureInfo.InvariantCulture, header, 0, 0, 0, 0).Length;
        int startFragment = headerLength + Encoding.UTF8.GetByteCount("<html><body><!--StartFragment-->");
        int endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        string cfHtml = string.Format(System.Globalization.CultureInfo.InvariantCulture, header, headerLength, headerLength + Encoding.UTF8.GetByteCount(body), startFragment, endFragment) + body;
        Equal(fragment, ClipboardFormats.DecodeHtml(Encoding.UTF8.GetBytes(cfHtml)));
        Equal("<p>x</p>", ClipboardFormats.DecodeHtml(Encoding.UTF8.GetBytes("<p>x</p>\0garbage")));
    }

    [Test]
    public void ClipboardFiles_DropFilesRoundTrip()
    {
        string[] files = [@"C:\Users\me\Documents\report.pdf", "D:\\Fotos\\\u00E9t\u00E9.jpg"];
        byte[] data = ClipboardFormats.EncodeFileDrop(files);
        Equal(20, BitConverter.ToInt32(data, 0));
        Equal(1, BitConverter.ToInt32(data, 16));
        Equal(0, data[^1]);
        Equal(0, data[^3]);
        Equal(string.Join("|", files), string.Join("|", ClipboardFormats.DecodeFileDrop(data)));
        Equal(0, ClipboardFormats.DecodeFileDrop(new byte[4]).Count);
    }

    [Test]
    public void ClipboardImages_PngAndDib()
    {
        // 3x2 RGBA with a translucent pixel.
        byte[] rgba =
        [
            255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255,
            10, 20, 30, 128, 255, 255, 255, 255, 0, 0, 0, 0,
        ];
        byte[] png = ClipboardFormats.EncodePng(rgba, 3, 2);
        (byte[] decoded, int w, int h) = ClipboardFormats.DecodePng(png).Value;
        Equal(3, w);
        Equal(2, h);
        Equal(Convert.ToHexString(rgba), Convert.ToHexString(decoded));

        // PNG -> CF_DIBV5 (bottom-up BGRA) -> PNG keeps the pixels and the alpha.
        byte[] dib = ClipboardFormats.PngToDibV5(png);
        Equal(124, BitConverter.ToInt32(dib, 0));
        Equal(2, BitConverter.ToInt32(dib, 8));
        Equal(30u + (20u << 8) + (10u << 16) + (128u << 24), BitConverter.ToUInt32(dib, 124));
        Equal(Convert.ToHexString(rgba), Convert.ToHexString(ClipboardFormats.DecodePng(ClipboardFormats.DibToPng(dib)).Value.Rgba));

        // A 24-bit CF_DIB (bottom-up, rows padded to 4 bytes) is opaque.
        byte[] dib24 = new byte[40 + (8 * 2)];
        BitConverter.GetBytes(40).CopyTo(dib24, 0);
        BitConverter.GetBytes(2).CopyTo(dib24, 4);
        BitConverter.GetBytes(2).CopyTo(dib24, 8);
        BitConverter.GetBytes((short)1).CopyTo(dib24, 12);
        BitConverter.GetBytes((short)24).CopyTo(dib24, 14);
        byte[] bottom = [255, 0, 0, 0, 255, 0, 0, 0];   // blue, green
        byte[] top = [0, 0, 255, 255, 255, 255, 0, 0];  // red, white
        bottom.CopyTo(dib24, 40);
        top.CopyTo(dib24, 48);
        byte[] fromDib = ClipboardFormats.DecodePng(ClipboardFormats.DibToPng(dib24)).Value.Rgba;
        Equal("FF0000FFFFFFFFFF0000FFFF00FF00FF", Convert.ToHexString(fromDib));

        // A 32-bit CF_DIB whose alpha is zero everywhere is opaque.
        byte[] dib32 = new byte[40 + 4];
        BitConverter.GetBytes(40).CopyTo(dib32, 0);
        BitConverter.GetBytes(1).CopyTo(dib32, 4);
        BitConverter.GetBytes(1).CopyTo(dib32, 8);
        BitConverter.GetBytes((short)1).CopyTo(dib32, 12);
        BitConverter.GetBytes((short)32).CopyTo(dib32, 14);
        new byte[] { 0x10, 0x20, 0x30, 0 }.CopyTo(dib32, 40);
        Equal("302010FF", Convert.ToHexString(ClipboardFormats.DecodePng(ClipboardFormats.DibToPng(dib32)).Value.Rgba));
        Equal<byte[]>(null, ClipboardFormats.DibToPng(new byte[10]));
    }

    [Test]
    public void Screens_ScaleOfTheMonitorUnderALogicalPoint()
    {
        // A 4K monitor at 150% (primary) and a 1080p monitor at 100% to its right.
        var screens = new[]
        {
            new Screen(new PixelRect(0, 0, 3840, 2160), new PixelRect(0, 0, 3840, 2100), 1.5, true),
            new Screen(new PixelRect(3840, 0, 1920, 1080), new PixelRect(3840, 0, 1920, 1040), 1.0, false),
        };
        Equal(1.5, WindowsScreens.ScaleAt(screens, (100, 100)));
        Equal(1.0, WindowsScreens.ScaleAt(screens, (4000, 100)));
        Equal(1.5, WindowsScreens.ScaleAt(screens, null));
        Equal(1.5, WindowsScreens.ScaleAt(screens, (-5000, -5000)));
        Screen s = WindowsScreens.ToScreen(new WpfNt.Platform.Windows.Native.Win32.RECT { Left = -1920, Top = 0, Right = 0, Bottom = 1200 }, new WpfNt.Platform.Windows.Native.Win32.RECT { Left = -1920, Top = 0, Right = 0, Bottom = 1150 }, 120, false);
        Equal(new PixelRect(-1920, 0, 1920, 1200), s.Bounds);
        Equal(1150, s.WorkArea.Height);
        Equal(1.25, s.Scale);
    }

    [Test]
    public void Settings_ColorsFontsAndCaret()
    {
        Equal(new Rgb(0x11, 0x22, 0x33), WindowsSystemSettings.FromColorRef(0x00332211));
        Equal(new Rgb(0x00, 0x78, 0xD7), WindowsSystemSettings.FromAbgr(0xFFD77800));
        FontSetting font = WindowsSystemSettings.ToFontSetting("Segoe UI", -12, 400, false);
        Equal("Segoe UI", font.Family);
        Equal(9.0, font.SizeInPoints);
        Equal(700, WindowsSystemSettings.ToFontSetting("Arial", -16, 700, true).Weight);
        Equal(12.0, WindowsSystemSettings.ToFontSetting("Arial", -16, 700, true).SizeInPoints);
        Equal("Segoe UI", WindowsSystemSettings.ToFontSetting(string.Empty, -12, 0, false).Family);
        Equal(int.MaxValue, WindowsSystemSettings.CaretBlink(uint.MaxValue));
        Equal(530, WindowsSystemSettings.CaretBlink(530));
    }

    [Test]
    public void Drops_EffectsAndModifiers()
    {
        const uint Copy = 1, Move = 2, Link = 4;
        Equal(Copy, WindowsDropTargets.Effect(true, Copy | Move | Link, 0));
        Equal(Move, WindowsDropTargets.Effect(true, Copy | Move | Link, 0x4));
        Equal(Link, WindowsDropTargets.Effect(true, Copy | Move | Link, 0xC));
        Equal(Move, WindowsDropTargets.Effect(true, Move, 0));
        Equal(0u, WindowsDropTargets.Effect(false, Copy, 0));

        // A Windows Forms source (DoDragDrop with Copy only) gets Copy, with or without Shift; Explorer's Copy and Link
        // gives Copy, Link with Control and Shift.
        Equal(Copy, WindowsDropTargets.Effect(true, Copy, 0));
        Equal(Copy, WindowsDropTargets.Effect(true, Copy, 0x4));
        Equal(Copy, WindowsDropTargets.Effect(true, Copy | Link, 0x1));
        Equal(Link, WindowsDropTargets.Effect(true, Copy | Link, 0xC));
        Equal(0u, WindowsDropTargets.Effect(true, 0, 0));
        Equal(KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt, WindowsDropTargets.Modifiers(0x2C));
    }

    [Test]
    public void WindowStyles_DecoratedResizableAndBorderless()
    {
        const uint ThickFrame = 0x00040000, MaximizeBox = 0x00010000, Caption = 0x00C00000, Popup = 0x80000000;
        uint resizable = WindowsWindow.Styles(decorated: true, resizable: true);
        True((resizable & ThickFrame) != 0 && (resizable & MaximizeBox) != 0 && (resizable & Caption) == Caption);
        uint fixedSize = WindowsWindow.Styles(decorated: true, resizable: false);
        True((fixedSize & ThickFrame) == 0 && (fixedSize & MaximizeBox) == 0 && (fixedSize & Caption) == Caption);
        uint none = WindowsWindow.Styles(decorated: false, resizable: true);
        True((none & Popup) != 0 && (none & Caption) == 0);
    }

    [Test]
    public void Platform_IsWindowsOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        bool threw = false;
        try
        {
            _ = new WindowsPlatform();
        }
        catch (PlatformNotSupportedException)
        {
            threw = true;
        }

        True(threw, "the Windows platform refuses to start elsewhere");
    }

    [Test]
    public void PlatformWindows_GetDecorations_AndModalDialogsDisableTheOthers()
    {
        HeadlessWindow host = Host(new Border(), 300, 200);
        True(!host.Decorated, "WindowStyle.None has no decorations");
        var mainWindow = new Window { Width = 200, Height = 100, Content = new Border() };
        mainWindow.Show();
        DoEvents();
        HeadlessWindow main = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(main.Decorated, "a normal window is decorated");
        var dialog = new Window { Width = 120, Height = 80, WindowStyle = WindowStyle.None, Topmost = true, Content = new Border() };
        Task<bool?> task = dialog.ShowDialogAsync();
        DoEvents();
        HeadlessWindow dialogWindow = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(dialogWindow.Topmost, "Topmost reaches the platform window");
        True(!main.IsEnabled && !host.IsEnabled, "the other windows are disabled while the dialog is open");
        True(dialogWindow.IsEnabled, "the dialog is enabled");
        dialog.Close();
        DoEvents();
        True(task.IsCompleted);
        True(main.IsEnabled && host.IsEnabled, "enabled again");
        mainWindow.Close();
    }

    [Test]
    public void PlatformWindows_ActivationFocusesTheWindow_AndRestoresTheFocusedElement()
    {
        // As HwndKeyboardInputProvider's WM_SETFOCUS: an activated window without a focused element focuses its root, so
        // Enter reaches the default button before anything was clicked; the element focused when the window was
        // deactivated gets the focus back when it is activated again.
        bool clicked = false;
        var box = new TextBox();
        var ok = new Button { Content = "OK", IsDefault = true };
        ok.Click += (_, _) => clicked = true;
        var window = new Window { Width = 200, Height = 120, ResizeMode = ResizeMode.NoResize, Content = new StackPanel { Children = { box, ok } } };
        window.Show();
        DoEvents();
        HeadlessWindow platformWindow = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(!platformWindow.Minimizable, "NoResize: no minimize button");
        True(Keyboard.FocusedElement is DependencyObject focused && Window.GetWindow(focused) == window, "the activated window has the keyboard focus");
        platformWindow.Key(0x0D);
        DoEvents();
        True(clicked, "Enter clicks the default button");

        box.Focus();
        var other = new Window { Width = 100, Height = 80, Content = new Border() };
        other.Show();
        DoEvents();
        platformWindow.Activate(false);
        HeadlessWindow otherWindow = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        otherWindow.Activate(true);
        DoEvents();
        True(Keyboard.FocusedElement is DependencyObject inOther && Window.GetWindow(inOther) == other, "the other window has the focus");
        otherWindow.Activate(false);
        platformWindow.Activate(true);
        DoEvents();
        True(Keyboard.FocusedElement == box, "the text box has the focus again");
        other.Close();
        window.Close();
    }
}
