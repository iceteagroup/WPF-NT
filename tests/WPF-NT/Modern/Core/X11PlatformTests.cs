// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.Text;
using WpfNt.Platform;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The native X11 backend (WpfNt.Platform.X11). Its pure logic runs on every OS: keysyms, keycodes and modifiers,
/// wheel and smooth-scroll steps, text filtering, click counting, XSETTINGS and resource parsing, monitors and work
/// areas, selection encodings, XDND actions, input method styles and compositions, icons and window states. With an
/// X server (<c>DISPLAY</c>, Xvfb in CI) the window, frame, clipboard and drag tests run against it; without one they
/// are skipped. Real input and screenshots run in .github/workflows/wpfnt-ci.yml.
/// </summary>
public sealed class X11PlatformTests : ModernTest
{
    [Test]
    public void Keys_KeysymsBecomeVirtualKeys_LayoutsWithoutLatinLettersUseThePosition()
    {
        Equal(0x41, X11Input.ToVirtualKey('a', 'a', 38));
        Equal(0x41, X11Input.ToVirtualKey('a', 'A', 38));
        Equal(0x5A, X11Input.ToVirtualKey('z', 'z', 52));
        Equal(0x31, X11Input.ToVirtualKey('1', '!', 10));
        Equal(0x0D, X11Input.ToVirtualKey(0xff0d, 0xff0d, 36));
        Equal(0x1B, X11Input.ToVirtualKey(0xff1b, 0xff1b, 9));
        Equal(0x25, X11Input.ToVirtualKey(0xff51, 0xff51, 113));
        Equal(0x70, X11Input.ToVirtualKey(0xffbe, 0xffbe, 67));
        Equal(0x7B, X11Input.ToVirtualKey(0xffc9, 0xffc9, 96));
        Equal(0xA0, X11Input.ToVirtualKey(0xffe1, 0xffe1, 50));
        Equal(0xA3, X11Input.ToVirtualKey(0xffe4, 0xffe4, 105));
        Equal(0xA5, X11Input.ToVirtualKey(0xfe03, 0xfe03, 108));
        Equal(0x5B, X11Input.ToVirtualKey(0xffeb, 0xffeb, 133));
        Equal(0x09, X11Input.ToVirtualKey(0xff09, 0xfe20, 23));
        Equal(0xBE, X11Input.ToVirtualKey('.', '>', 60));
        Equal(0xBD, X11Input.ToVirtualKey('-', '_', 20));

        // The keypad follows NumLock (the effective keysym), as Windows does.
        Equal(0x67, X11Input.ToVirtualKey(0xff95, 0xffb7, 79));
        Equal(0x24, X11Input.ToVirtualKey(0xff95, 0xff95, 79));

        // Cyrillic: the key of US 'Q' (keycode 24) is VK_Q.
        Equal(0x51, X11Input.ToVirtualKey(0x6ca, 0x6ca, 24));
        Equal(0x10, X11Input.ScanCode(24));
        Equal(0x1D, X11Input.ScanCode(105));
        Equal(0x48, X11Input.ScanCode(111));
    }

    [Test]
    public void Native_StructuresHaveTheLayoutOfXlibOnLp64()
    {
        // Offsets from Xlib's and libXi's headers (gcc, x86_64 and aarch64 Linux).
        static int At<T>(string field) => (int)System.Runtime.InteropServices.Marshal.OffsetOf<T>(field);
        Equal(192, System.Runtime.InteropServices.Marshal.SizeOf<WpfNt.Platform.X11.Native.XEvent>());
        Equal(84, At<WpfNt.Platform.X11.Native.XKeyEvent>("Keycode"));
        Equal(88, At<WpfNt.Platform.X11.Native.XMotionEvent>("SameScreen"));
        Equal(96, At<WpfNt.Platform.X11.Native.XCrossingEvent>("State"));
        Equal(80, At<WpfNt.Platform.X11.Native.XConfigureEvent>("OverrideRedirect"));
        Equal(56, At<WpfNt.Platform.X11.Native.XClientMessageEvent>("Data"));
        Equal(72, At<WpfNt.Platform.X11.Native.XSelectionRequestEvent>("Time"));
        Equal(64, At<WpfNt.Platform.X11.Native.XSelectionEvent>("Time"));
        Equal(56, At<WpfNt.Platform.X11.Native.XPropertyEvent>("State"));
        Equal(48, At<WpfNt.Platform.X11.Native.XGenericEventCookie>("Data"));
        Equal(34, At<WpfNt.Platform.X11.Native.XErrorEvent>("MinorCode"));
        Equal(96, At<WpfNt.Platform.X11.Native.XSetWindowAttributes>("Colormap"));
        Equal(104, At<WpfNt.Platform.X11.Native.XSetWindowAttributes>("Cursor"));
        Equal(120, At<WpfNt.Platform.X11.Native.XWindowAttributes>("OverrideRedirect"));
        Equal(128, At<WpfNt.Platform.X11.Native.XWindowAttributes>("Screen"));
        Equal(72, At<WpfNt.Platform.X11.Native.XSizeHints>("WinGravity"));
        Equal(48, At<WpfNt.Platform.X11.Native.XWMHints>("WindowGroup"));
        Equal(60, At<WpfNt.Platform.X11.Native.XVisualInfo>("BitsPerRgb"));
        Equal(80, At<WpfNt.Platform.X11.Native.XImage>("ObData"));
        Equal(24, At<WpfNt.Platform.X11.Native.XShmSegmentInfo>("ReadOnly"));
        Equal(24, At<WpfNt.Platform.X11.Native.XIMText>("String"));
        Equal(16, At<WpfNt.Platform.X11.Native.XIMPreeditDrawCallbackStruct>("Text"));
        Equal(120, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("Flags"));
        Equal(128, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("ButtonsMaskLength"));
        Equal(136, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("ButtonsMask"));
        Equal(152, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("ValuatorsMask"));
        Equal(160, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("ValuatorValues"));
        Equal(180, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("ModsEffective"));
        Equal(196, At<WpfNt.Platform.X11.Native.XIDeviceEvent>("GroupEffective"));
        Equal(200, System.Runtime.InteropServices.Marshal.SizeOf<WpfNt.Platform.X11.Native.XIDeviceEvent>());
        Equal(136, At<WpfNt.Platform.X11.Native.XIEnterEvent>("ButtonsMaskLength"));
        Equal(144, At<WpfNt.Platform.X11.Native.XIEnterEvent>("ButtonsMask"));
        Equal(164, At<WpfNt.Platform.X11.Native.XIEnterEvent>("ModsEffective"));
        Equal(16, At<WpfNt.Platform.X11.Native.XIScrollClassInfo>("Increment"));
        Equal(24, At<WpfNt.Platform.X11.Native.XIScrollClassInfo>("Flags"));
        Equal(40, At<WpfNt.Platform.X11.Native.XIValuatorClassInfo>("Value"));
        Equal(32, At<WpfNt.Platform.X11.Native.XIDeviceInfo>("Classes"));
    }

    [Test]
    public void Modifiers_FromStateAndAfterModifierKeys()
    {
        Equal(KeyModifiers.Shift | KeyModifiers.Control, X11Input.Modifiers(1 | 4));
        Equal(KeyModifiers.Alt | KeyModifiers.Meta, X11Input.Modifiers(8 | 64));
        Equal(KeyModifiers.None, X11Input.Modifiers(2 | 16));
        Equal(KeyModifiers.Shift, X11Input.ModifiersAfter(KeyModifiers.None, 0xA0, down: true));
        Equal(KeyModifiers.None, X11Input.ModifiersAfter(KeyModifiers.Shift, 0xA1, down: false));
        Equal(KeyModifiers.Control | KeyModifiers.Alt, X11Input.ModifiersAfter(KeyModifiers.Control, 0xA4, down: true));
    }

    [Test]
    public void Pointer_ButtonsWheelStepsAndSmoothScrolling()
    {
        Equal(PointerButton.Left, X11Input.Button(1));
        Equal(PointerButton.Middle, X11Input.Button(2));
        Equal(PointerButton.Right, X11Input.Button(3));
        Equal(PointerButton.XButton1, X11Input.Button(8));
        Equal(PointerButton.XButton2, X11Input.Button(9));
        Equal(PointerButton.None, X11Input.Button(4));
        True(X11Input.WheelStep(4, out double x, out double y) && x == 0 && y == 1, "button 4 scrolls up");
        True(X11Input.WheelStep(5, out x, out y) && y == -1, "button 5 scrolls down");
        True(X11Input.WheelStep(6, out x, out y) && x == -1, "button 6 scrolls left");
        True(X11Input.WheelStep(7, out x, out y) && x == 1, "button 7 scrolls right");
        True(!X11Input.WheelStep(1, out _, out _), "button 1 is no wheel");

        // A vertical valuator grows downwards by its increment per notch.
        Equal(-1.0, X11Input.ScrollNotches(10, 25, 15, vertical: true));
        Equal(0.5, X11Input.ScrollNotches(30, 22.5, 15, vertical: true));
        Equal(2.0, X11Input.ScrollNotches(0, 30, 15, vertical: false));
        Equal(0.0, X11Input.ScrollNotches(double.NaN, 30, 15, vertical: true));
    }

    [Test]
    public void Text_KeysymsAndInputMethodText_DropControlCharactersAndAltCombinations()
    {
        Equal("a", X11Input.KeysymText('a', KeyModifiers.None));
        Equal("é", X11Input.KeysymText(0xe9, KeyModifiers.Shift));
        Equal("€", X11Input.KeysymText(0x10020ac, KeyModifiers.None));
        Equal("7", X11Input.KeysymText(0xffb7, KeyModifiers.None));
        Equal<string>(null, X11Input.KeysymText('a', KeyModifiers.Control));
        Equal<string>(null, X11Input.KeysymText(0xff0d, KeyModifiers.None));
        Equal("ab", X11Input.FilterText("a\bb", KeyModifiers.None));
        Equal<string>(null, X11Input.FilterText("\r", KeyModifiers.None));
        Equal<string>(null, X11Input.FilterText("x", KeyModifiers.Alt));
        Equal("\U0001F600", X11Input.FilterText("\U0001F600", KeyModifiers.None));
    }

    [Test]
    public void Clicks_CountWithinTimeAndDistance()
    {
        var clicks = new X11ClickCounter();
        Equal(1, clicks.Press(PointerButton.Left, 10, 10, 1000, 400, 5));
        Equal(2, clicks.Press(PointerButton.Left, 12, 11, 1300, 400, 5));
        Equal(3, clicks.Press(PointerButton.Left, 12, 11, 1600, 400, 5));
        Equal(1, clicks.Press(PointerButton.Left, 12, 11, 2100, 400, 5));
        Equal(1, clicks.Press(PointerButton.Left, 30, 11, 2200, 400, 5));
        Equal(1, clicks.Press(PointerButton.Right, 30, 11, 2300, 400, 5));
    }

    [Test]
    public void Settings_XSettingsAndResourcesAreParsed()
    {
        byte[] data = XSettings(("Net/DoubleClickTime", 250), ("Net/ThemeName", "Adwaita-dark"), ("Xft/DPI", 144 * 1024), ("Gtk/FontName", "Noto Sans Bold 11"), ("Net/CursorBlinkTime", 1000));
        Dictionary<string, object> values = X11SystemSettings.ParseXSettings(data);
        Equal(250, (int)values["Net/DoubleClickTime"]);
        Equal("Adwaita-dark", (string)values["Net/ThemeName"]);
        Equal(144 * 1024, (int)values["Xft/DPI"]);

        var settings = new X11SystemSettings();
        int changes = 0;
        settings.Changed += (_, _) => changes++;
        True(settings.Update(values, 0));
        True(!settings.Update(new Dictionary<string, object>(values), 0), "the same settings are no change");
        Equal(1, changes);
        Equal(250, settings.DoubleClickTime);
        Equal(500, settings.CaretBlinkTime);
        True(settings.PrefersDarkTheme);
        Equal(1.5, settings.Scale);
        Equal(new FontSetting("Noto Sans", 11, 700), settings.MessageFont);

        Equal(new FontSetting("Cantarell", 11), X11SystemSettings.ParseFontName("Cantarell 11"));
        Equal(new FontSetting("DejaVu Sans Mono", 10, 400, true), X11SystemSettings.ParseFontName("DejaVu Sans Mono Italic 10"));
        Equal(192.0, X11SystemSettings.ParseResourceDpi("Xft.antialias:\t1\nXft.dpi:\t192\n"));
        Equal(0.0, X11SystemSettings.ParseResourceDpi("Xcursor.size: 24"));
        Equal(2.0, X11SystemSettings.ScaleFromDpi(192));
        Equal(1.25, X11SystemSettings.ScaleFromDpi(120));
        Equal(1.0, X11SystemSettings.ScaleFromDpi(0));
        Equal(1.0, X11SystemSettings.ScaleFromDpi(72));
        True(X11SystemSettings.IsDarkThemeName("Breeze Dark") && !X11SystemSettings.IsDarkThemeName("Adwaita"));

        // Malformed data gives what was read before it.
        Equal(0, X11SystemSettings.ParseXSettings(data.AsSpan(0, 10)).Count);
        Equal(1, X11SystemSettings.ParseXSettings(data.AsSpan(0, 44)).Count);
    }

    [Test]
    public void Screens_WorkAreaIsCutToEachMonitor_PrimaryFirst()
    {
        var monitors = new List<(PixelRect, bool)>
        {
            (new PixelRect(0, 0, 1920, 1080), false),
            (new PixelRect(1920, 0, 2560, 1440), true),
        };
        IReadOnlyList<Screen> screens = X11Screens.Build(monitors, new PixelRect(0, 32, 4480, 1408), 1.25);
        Equal(2, screens.Count);
        True(screens[0].IsPrimary);
        Equal(new PixelRect(1920, 0, 2560, 1440), screens[0].Bounds);
        Equal(new PixelRect(1920, 32, 2560, 1408), screens[0].WorkArea);
        Equal(new PixelRect(0, 32, 1920, 1048), screens[1].WorkArea);
        Equal(1.25, screens[1].Scale);

        // Without a primary monitor the first one is; without a work area the monitor is.
        IReadOnlyList<Screen> single = X11Screens.Build([(new PixelRect(0, 0, 800, 600), false)], null, 1);
        True(single[0].IsPrimary);
        Equal(single[0].Bounds, single[0].WorkArea);
        Equal<PixelRect?>(null, X11Screens.Intersect(new PixelRect(0, 0, 10, 10), new PixelRect(10, 0, 10, 10)));
    }

    [Test]
    public void Screens_WorkAreasPerMonitorWin()
    {
        // _GTK_WORKAREAS_D0 (Mutter, KWin): a panel on the left monitor leaves the right one whole, which the single
        // _NET_WORKAREA cannot tell.
        var monitors = new List<(PixelRect, bool)> { (new PixelRect(0, 0, 1280, 1024), true), (new PixelRect(1280, 0, 1280, 1024), false) };
        IReadOnlyList<Screen> screens = X11Screens.Build(monitors, new PixelRect(0, 27, 2560, 997), [new PixelRect(0, 27, 1280, 997), new PixelRect(1280, 0, 1280, 1024)], 1);
        Equal(new PixelRect(0, 27, 1280, 997), screens[0].WorkArea);
        Equal(new PixelRect(1280, 0, 1280, 1024), screens[1].WorkArea);
        Equal(new PixelRect(1280, 27, 1280, 997), X11Screens.Build(monitors, new PixelRect(0, 27, 2560, 997), 1)[1].WorkArea);

        // Xinerama's heads when RandR describes fewer (Xephyr with two screens: RandR reports the first one).
        True(X11Screens.PreferHeads([(new PixelRect(0, 0, 1280, 1000), true)], [new PixelRect(0, 0, 1280, 1000), new PixelRect(1280, 0, 1280, 1000)]));
        True(!X11Screens.PreferHeads(monitors, [new PixelRect(0, 0, 1280, 1024), new PixelRect(1280, 0, 1280, 1024)]));
        True(!X11Screens.PreferHeads([], [new PixelRect(0, 0, 800, 600)]));
        Equal(12, System.Runtime.InteropServices.Marshal.SizeOf<WpfNt.Platform.X11.Native.XineramaScreenInfo>());
    }

    [Test]
    public void Selections_ContentIsEncodedAndDecoded()
    {
        string file = Path.Combine(Path.GetTempPath(), "wpfnt x11.txt");
        Dictionary<string, byte[]> data = X11Selections.Encode(new PlatformClipboardContent
        {
            Text = "héllo €",
            Html = "<b>x</b>",
            Files = [file],
            Uris = ["https://example.org/"],
            Png = [1, 2, 3],
            Token = "t1",
        });
        Equal("héllo €", Encoding.UTF8.GetString(data["UTF8_STRING"]));
        Equal("héllo ?", Encoding.Latin1.GetString(data["STRING"]));
        Equal("<b>x</b>", Encoding.UTF8.GetString(data["text/html"]));
        Equal(new Uri(Path.GetFullPath(file)).AbsoluteUri + "\r\nhttps://example.org/\r\n", Encoding.UTF8.GetString(data["text/uri-list"]));
        True(Encoding.UTF8.GetString(data["x-special/gnome-copied-files"]).StartsWith("copy\nfile://", StringComparison.Ordinal));
        Equal(3, data["image/png"].Length);
        Equal("t1", Encoding.UTF8.GetString(data["application/x-wpfnt-token"]));
        Dictionary<string, byte[]> custom = X11Selections.Encode(new PlatformClipboardContent
        {
            CustomFormats = new Dictionary<string, byte[]> { ["Rich Text Format"] = [1], ["MyApp.Item"] = [2], ["TARGETS"] = [3] },
        });
        Equal("Rich Text Format\nMyApp.Item", Encoding.UTF8.GetString(custom["application/x-wpfnt-formats"]));
        Equal(2, custom["MyApp.Item"][0]);
        True(!custom.ContainsKey("TARGETS"), "reserved targets are not custom formats");

        Equal("abc", X11Selections.DecodeText([0xFF, 0xFE, (byte)'a', 0, (byte)'b', 0, (byte)'c', 0]));
        Equal("é", X11Selections.DecodeText(Encoding.UTF8.GetBytes("é\0")));
        var links = new List<string>();
        var files = new List<string>();
        X11Selections.SplitUris("# comment\r\nfile:///tmp/a%20b.txt\r\nhttps://x.org/\r\n", links, files);
        Equal("/tmp/a b.txt", files.Single());
        Equal("https://x.org/", links.Single());
    }

    [Test]
    public void Dnd_ActionsPositionsAndTypes()
    {
        Equal(PlatformDragEffects.Move, X11Dnd.Proposed(PlatformDragEffects.Copy | PlatformDragEffects.Move, KeyModifiers.None));
        Equal(PlatformDragEffects.Copy, X11Dnd.Proposed(PlatformDragEffects.Copy | PlatformDragEffects.Move, KeyModifiers.Control));
        Equal(PlatformDragEffects.Copy, X11Dnd.Proposed(PlatformDragEffects.Copy, KeyModifiers.Shift));
        Equal(PlatformDragEffects.Link, X11Dnd.Proposed(PlatformDragEffects.Copy | PlatformDragEffects.Move | PlatformDragEffects.Link, KeyModifiers.Control | KeyModifiers.Shift));
        Equal("XdndActionMove", X11Dnd.ActionName(PlatformDragEffects.Move));
        Equal(PlatformDragEffects.Copy, X11Dnd.EffectOf("XdndActionAsk"));
        Equal(PlatformDragEffects.None, X11Dnd.EffectOf(null));
        Equal((1234, 567), X11Dnd.UnpackPosition(X11Dnd.PackPosition(1234, 567)));
        Equal((-5, 20), X11Dnd.UnpackPosition(X11Dnd.PackPosition(-5, 20)));
        Equal("image/png,text/uri-list,text/html,application/x-wpfnt-formats,UTF8_STRING", string.Join(",", X11Dnd.WantedTypes(["image/png", "text/uri-list", "text/html", "application/x-wpfnt-formats", "image/jpeg", "UTF8_STRING", "STRING"])));
    }

    [Test]
    public void InputMethod_StylesAndCompositions()
    {
        const long Callbacks = 0x0002, Position = 0x0004, Nothing = 0x0008, StatusNothing = 0x0400;
        var all = new HashSet<long> { Callbacks | StatusNothing, Position | StatusNothing, Nothing | StatusNothing };
        Equal(Callbacks | StatusNothing, X11InputMethod.PickStyle(all, null));
        Equal(Position | StatusNothing, X11InputMethod.PickStyle(all, "overthespot"));
        Equal(Nothing | StatusNothing, X11InputMethod.PickStyle(all, "root"));
        Equal(Nothing | StatusNothing, X11InputMethod.PickStyle(new HashSet<long> { Nothing | StatusNothing }, null));

        // "nihon" typed, then "日本" converted with the first clause selected (reverse).
        var text = new List<int>();
        var feedback = new List<ulong>();
        X11InputContext.ApplyDraw(text, feedback, 0, 0, Runes("nihon"), [2, 2, 2, 2, 2]);
        X11InputContext.ApplyDraw(text, feedback, 0, 5, Runes("日本"), [1, 2]);
        (string composition, List<CompositionClause> clauses) = X11InputContext.ToComposition(text, feedback);
        Equal("日本", composition);
        Equal(2, clauses.Count);
        Equal(new CompositionClause(0, 1, CompositionClauseKind.Target), clauses[0]);
        Equal(new CompositionClause(1, 1, CompositionClauseKind.Input), clauses[1]);

        // Characters beyond the BMP take two UTF-16 units.
        List<int> emoji = Runes("a\U0001F600b");
        Equal(3, X11InputContext.ToUtf16Index(emoji, 2));
        X11InputContext.ApplyDraw(emoji, feedback = [0, 0, 0], 1, 1, [], []);
        Equal("ab", X11InputContext.ToComposition(emoji, feedback).Text);
    }

    [Test]
    public void Windows_IconAndStateProperties()
    {
        byte[] bgra = [0x10, 0x20, 0x30, 0xFF, 0x00, 0x00, 0xFF, 0x80];
        long[] icon = X11Window.IconProperty(bgra, 2, 1);
        Equal(2L, icon[0]);
        Equal(1L, icon[1]);
        Equal(0xFF302010L, icon[2]);
        Equal(0x80FF0000L, icon[3]);

        IntPtr hidden = 1, vertical = 2, horizontal = 3, fullscreen = 4, above = 5;
        Equal(PlatformWindowState.Maximized, X11Window.StateFrom([2, 3, 5], hidden, vertical, horizontal, fullscreen));
        Equal(PlatformWindowState.Normal, X11Window.StateFrom([2, 5], hidden, vertical, horizontal, fullscreen));
        Equal(PlatformWindowState.Minimized, X11Window.StateFrom([2, 3, 1], hidden, vertical, horizontal, fullscreen));
        Equal(PlatformWindowState.Maximized, X11Window.StateFrom([4], hidden, vertical, horizontal, fullscreen));
        Equal(PlatformWindowState.Normal, X11Window.StateFrom([], hidden, vertical, horizontal, fullscreen));
        True(above != hidden);
    }

    [Test]
    public void Server_WindowPresentsFramesAndReportsInput()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        var client = new RecordingClient();
        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "WPF NT X11 test é", Width = 120, Height = 80, Position = (30, 40), Topmost = true }, client);
            window.Show();
            Pump(loop, () => client.Exposed > 0);
            True(client.Exposed > 0, "the window was exposed");
            Equal(new PixelSize((int)Math.Round(120 * window.Scale), (int)Math.Round(80 * window.Scale)), window.ClientSize);

            // A frame of solid color: the server shows it.
            int w = window.ClientSize.Width, h = window.ClientSize.Height;
            byte[] frame = new byte[w * h * 4];
            for (int i = 0; i < frame.Length; i += 4)
            {
                frame[i] = 0x30;
                frame[i + 1] = 0x80;
                frame[i + 2] = 0xC0;
                frame[i + 3] = 0xFF;
            }

            window.Surface.Present(frame, w, h, w * 4);
            Pump(loop, () => false, 200);
            uint pixel = X11TestHooks.ReadPixel(window, 5, 5);
            Equal(0xC08030u, pixel & 0xFFFFFF);

            // Resizes from code are reported at once (as Win32's WM_SIZE) and not again when the server confirms them.
            int resizes = client.Resizes;
            window.Resize(150, 90);
            Equal(resizes + 1, client.Resizes);
            Pump(loop, () => false, 200);
            Equal(resizes + 1, client.Resizes);
            Equal("_NET_WM_WINDOW_TYPE_NORMAL", X11TestHooks.WindowType(window));
            window.SetRole(PlatformWindowRole.Dialog);
            Equal("_NET_WM_WINDOW_TYPE_DIALOG", X11TestHooks.WindowType(window));
            Equal("WPF NT X11 test é", X11TestHooks.Title(window));

            // A popup is override-redirect at the position asked.
            var popupClient = new RecordingClient();
            IPlatformWindow popup = platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.Popup, Owner = window, Width = 50, Height = 20, Position = (200, 210) }, popupClient);
            popup.SetRole(PlatformWindowRole.ToolTip);
            popup.Show(activate: false);
            Pump(loop, () => popupClient.Exposed > 0);
            True(X11TestHooks.IsOverrideRedirect(popup), "popups are override-redirect");
            Equal(new PixelPoint((int)Math.Round(200 * popup.Scale), (int)Math.Round(210 * popup.Scale)), X11TestHooks.RootPosition(popup));
            Equal("_NET_WM_WINDOW_TYPE_TOOLTIP", X11TestHooks.WindowType(popup));
            popup.Dispose();
            True(popupClient.Closed);

            // With a compositing manager, a transparent window has a 32-bit ARGB visual and keeps the frame's alpha.
            if (platform.SupportsTransparency)
            {
                var alphaClient = new RecordingClient();
                IPlatformWindow alpha = platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.Popup, Width = 40, Height = 30, Position = (300, 300), Transparent = true }, alphaClient);
                alpha.Show(activate: false);
                Pump(loop, () => alphaClient.Exposed > 0);
                Equal(32, X11TestHooks.Depth(alpha));
                int aw = alpha.ClientSize.Width, ah = alpha.ClientSize.Height;
                byte[] translucent = new byte[aw * ah * 4];
                for (int i = 0; i < translucent.Length; i += 4)
                {
                    translucent[i + 2] = 0x40;
                    translucent[i + 3] = 0x80;
                }

                alpha.Surface.Present(translucent, aw, ah, aw * 4);
                Pump(loop, () => false, 200);
                Equal(0x80400000u, X11TestHooks.ReadPixel(alpha, 3, 3));
                alpha.Dispose();
            }
            else
            {
                Console.WriteLine("  (no compositing manager: the ARGB window part is skipped)");
            }

            window.Dispose();
            True(client.Closed);
            loop.Dispose();
        });
    }

    [Test]
    public void Server_ClipboardCrossesConnections()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        // Two selection owners on two connections are two applications.
        IPlatformClipboard first = platform.Clipboard;
        using X11Selections other = X11TestHooks.NewSelections();
        byte[] png = new byte[3 << 20];
        new Random(5).NextBytes(png);
        first.SetContent(new PlatformClipboardContent { Text = "copied €", Html = "<i>h</i>", Files = ["/tmp/a.txt"], Png = png, Token = "tok", CustomFormats = new Dictionary<string, byte[]> { ["MyApp.Item"] = [7, 8] } });
        PlatformClipboardContent read = other.GetContent();
        Equal("copied €", read?.Text);
        Equal("<i>h</i>", read?.Html);
        Equal("/tmp/a.txt", read?.Files?.Single());
        Equal("tok", read?.Token);
        True(read?.CustomFormats?["MyApp.Item"] is [7, 8], "a named format crosses");
        True(read?.Png is { } bytes && bytes.AsSpan().SequenceEqual(png), "a 3 MB image crosses with INCR");

        other.SetText("back");
        Equal("back", first.GetText());

        platform.PrimarySelection.SetText("primary text");
        Equal("primary text", other.Primary.GetText());
    }

    private static List<int> Runes(string text) => text.EnumerateRunes().Select(r => r.Value).ToList();

    private static X11Platform CreatePlatform()
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Console.WriteLine("  (skipped: no X display)");
            return null;
        }

        try
        {
            return s_platform ??= new X11Platform();
        }
        catch (PlatformNotSupportedException e)
        {
            Console.WriteLine("  (skipped: " + e.Message + ")");
            return null;
        }
    }

    private static X11Platform s_platform;

    [Test]
    public void Cursors_SizeFollowsTheDesktop()
    {
        Equal(48, X11Cursors.SizeFor(48, 1, 24));
        Equal(0, X11Cursors.SizeFor(0, 1, 21));
        Equal(48, X11Cursors.SizeFor(0, 2, 25));
        Equal(0, X11Cursors.SizeFor(0, 2, 48));
        Equal(36, X11Cursors.SizeFor(0, 1.5, 21));
    }

    [Test]
    public void Window_MotifHintsFollowTheResizeMode()
    {
        // CanResize: the window manager's defaults (no property).
        True(X11Window.MotifHints(decorated: true, resizable: true, minimizable: true, chrome: false) is null);

        // CanMinimize: minimize but no maximize or resize; NoResize: neither (as Win32 without WS_MINIMIZEBOX).
        long[] canMinimize = X11Window.MotifHints(decorated: true, resizable: false, minimizable: true, chrome: false)!;
        Equal(3L, canMinimize[0]);
        Equal(4L | 32 | 8, canMinimize[1]);
        Equal(2L | 8 | 16 | 32, canMinimize[2]);
        long[] noResize = X11Window.MotifHints(decorated: true, resizable: false, minimizable: false, chrome: false)!;
        Equal(4L | 32, noResize[1]);
        Equal(2L | 8 | 16, noResize[2]);

        // WindowStyle.None and custom chrome: no decorations, the functions stay.
        long[] none = X11Window.MotifHints(decorated: false, resizable: true, minimizable: true, chrome: false)!;
        Equal(0L, none[2]);
        Equal(4L | 32 | 8 | 2 | 16, none[1]);
        Equal(0L, X11Window.MotifHints(decorated: true, resizable: true, minimizable: true, chrome: true)![2]);
    }

    private static void RunOnOwnThread(Action action)
    {
        Exception error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new InvalidOperationException("X11 test failed: " + error.Message, error);
        }
    }

    private static void Pump(IDispatcherLoop loop, Func<bool> done, int milliseconds = 3000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        loop.SetTimer(20);
        while (watch.ElapsedMilliseconds < milliseconds && !done())
        {
            loop.SetTimer(20);
            loop.RunOnce();
        }
    }

    private static byte[] XSettings(params (string Name, object Value)[] settings)
    {
        var bytes = new List<byte> { 0, 0, 0, 0 };
        bytes.AddRange(BitConverter.GetBytes(7u));
        bytes.AddRange(BitConverter.GetBytes((uint)settings.Length));
        foreach ((string name, object value) in settings)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            bytes.Add(value is int ? (byte)0 : (byte)1);
            bytes.Add(0);
            bytes.AddRange(BitConverter.GetBytes((ushort)nameBytes.Length));
            bytes.AddRange(nameBytes);
            Pad(bytes);
            bytes.AddRange(BitConverter.GetBytes(0u));
            if (value is int number)
            {
                bytes.AddRange(BitConverter.GetBytes(number));
            }
            else
            {
                byte[] text = Encoding.UTF8.GetBytes((string)value);
                bytes.AddRange(BitConverter.GetBytes((uint)text.Length));
                bytes.AddRange(text);
                Pad(bytes);
            }
        }

        return bytes.ToArray();

        static void Pad(List<byte> list)
        {
            while (list.Count % 4 != 0)
            {
                list.Add(0);
            }
        }
    }

    private sealed class NullLoopClient : IDispatcherLoopClient
    {
        public void OnProcessQueue()
        {
        }

        public void OnBackgroundTimer()
        {
        }

        public void OnTimer()
        {
        }
    }

    private sealed class RecordingClient : IPlatformWindowClient
    {
        public int Exposed;
        public int Resizes;
        public bool Closed;
        public readonly List<PointerEvent> Pointer = new();
        public readonly List<KeyEvent> Keys = new();
        public readonly List<string> Text = new();

        public void OnResized(PixelSize size, double scale) => Resizes++;

        public void OnMoved(PixelPoint position)
        {
        }

        public void OnExposed() => Exposed++;

        public void OnActivated(bool active)
        {
        }

        public bool OnCloseRequested() => true;

        public void OnClosed() => Closed = true;

        public void OnPointer(in PointerEvent e) => Pointer.Add(e);

        public void OnKey(in KeyEvent e) => Keys.Add(e);

        public void OnTextInput(string text) => Text.Add(text);
    }
}
