// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using WpfNt.Platform;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Wayland;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The native Wayland backend (WpfNt.Platform.Wayland). Its pure logic runs on every OS: protocol tables, wheel
/// frames, buttons, resize edges, client-side decorations, output scales and screens, text-input compositions, drag
/// actions, cursor shapes and the portal's settings; with libxkbcommon, keys through real keymaps. With a compositor
/// (<c>WAYLAND_DISPLAY</c>; Weston's headless backend in CI: <c>weston --backend=headless --socket=wpfnt-test</c>) the
/// platform selection, windows, frames, popups, keys, scales and, where the compositor has a seat (Weston's X11
/// backend under Xvfb), the clipboard run against it; without one they are skipped. Under headless Sway (wlroots: a
/// virtual pointer, <c>grim</c> screenshots, <c>swaymsg</c> with <c>SWAYSOCK</c>) cursor files and the drag icon are
/// checked on screen and the idle inhibitor in Sway's tree; window icons and opacity check their protocols when the
/// compositor offers them, else that nothing happens.
/// </summary>
public sealed class WaylandPlatformTests : ModernTest
{
    [Test]
    public void Protocols_ArgumentsBecomeSignaturesAndTypes()
    {
        (string signature, string[] types) = WpfNt.Platform.Wayland.Native.Protocols.ParseArguments("n>xdg_popup,?o>xdg_surface,o>xdg_positioner");
        Equal("n?oo", signature);
        Equal("xdg_popup", types[0]);
        Equal("xdg_surface", types[1]);
        Equal(3, types.Length);
        (signature, types) = WpfNt.Platform.Wayland.Native.Protocols.ParseArguments("i,i,a");
        Equal("iia", signature);
        True(types.All(t => t is null), "no interfaces for plain arguments");
        Equal(0, WpfNt.Platform.Wayland.Native.Protocols.ParseArguments(string.Empty).Signature.Length);
        Equal(256, WpfNt.Platform.Wayland.Native.Wl.ToFixed(1.0));
        Equal(-2.5, WpfNt.Platform.Wayland.Native.Wl.FromFixed(-640));

        if (!LibraryLoads("libwayland-client.so.0"))
        {
            Console.WriteLine("  (no libwayland-client: the built tables are not checked)");
            return;
        }

        // The tables built in native memory, in the opcode order the backend sends.
        Equal("s", WpfNt.Platform.Wayland.Native.Protocols.Signature("xdg_toplevel", true, (int)WpfNt.Platform.Wayland.Native.Op.ToplevelSetTitle));
        Equal("n?oo", WpfNt.Platform.Wayland.Native.Protocols.Signature("xdg_surface", true, (int)WpfNt.Platform.Wayland.Native.Op.XdgSurfaceGetPopup));
        Equal("ou", WpfNt.Platform.Wayland.Native.Protocols.Signature("xdg_popup", true, (int)WpfNt.Platform.Wayland.Native.Op.PopupGrab));
        Equal("iiii", WpfNt.Platform.Wayland.Native.Protocols.Signature("zwp_text_input_v3", true, (int)WpfNt.Platform.Wayland.Native.Op.TextInputSetCursorRectangle));
        Equal("?sii", WpfNt.Platform.Wayland.Native.Protocols.Signature("zwp_text_input_v3", false, 2));
        Equal("uu", WpfNt.Platform.Wayland.Native.Protocols.Signature("wp_cursor_shape_device_v1", true, (int)WpfNt.Platform.Wayland.Native.Op.CursorShapeDeviceSetShape));
        Equal("sh", WpfNt.Platform.Wayland.Native.Protocols.Signature("zwp_primary_selection_offer_v1", true, (int)WpfNt.Platform.Wayland.Native.Op.PrimaryOfferReceive));
        Equal("iia", WpfNt.Platform.Wayland.Native.Protocols.Signature("xdg_toplevel", false, 0));

        // Core interfaces are libwayland-client's own tables.
        Equal("usun", WpfNt.Platform.Wayland.Native.Protocols.Signature("wl_registry", true, (int)WpfNt.Platform.Wayland.Native.Op.RegistryBind));
    }

    [Test]
    public void Pointer_ButtonsAndWheelFrames()
    {
        Equal(PointerButton.Left, WaylandSeat.ButtonOf(0x110));
        Equal(PointerButton.Right, WaylandSeat.ButtonOf(0x111));
        Equal(PointerButton.Middle, WaylandSeat.ButtonOf(0x112));
        Equal(PointerButton.XButton1, WaylandSeat.ButtonOf(0x113));
        Equal(PointerButton.XButton2, WaylandSeat.ButtonOf(0x114));
        Equal(PointerButton.XButton1, WaylandSeat.ButtonOf(0x116));
        Equal(PointerButton.None, WaylandSeat.ButtonOf(0x120));

        // A wheel's notch (value120 120 down) is -1 in Win32's direction; a high-resolution wheel's half notch is -0.5.
        Equal((0.0, -1.0), WaylandSeat.WheelNotches(discrete: true, 0, 120, 0, 15));
        Equal((0.0, 0.5), WaylandSeat.WheelNotches(discrete: true, 0, -60, 0, -7.5));
        Equal((1.0, 0.0), WaylandSeat.WheelNotches(discrete: true, 120, 0, 10, 0));

        // A touchpad's smooth scroll: 10 surface units a notch, as libinput reports a wheel's click.
        Equal((0.0, -2.5), WaylandSeat.WheelNotches(discrete: false, 0, 0, 0, 25));
        Equal((-0.4, 0.0), WaylandSeat.WheelNotches(discrete: false, 0, 0, -4, 0));
    }

    [Test]
    public void Windows_ResizeEdgesCursorShapesAndDragActions()
    {
        Equal(1u, WaylandWindow.ResizeEdge(PlatformHitTest.Top));
        Equal(10u, WaylandWindow.ResizeEdge(PlatformHitTest.BottomRight));
        Equal(4u, WaylandWindow.ResizeEdge(PlatformHitTest.Left));
        Equal(9u, WaylandWindow.ResizeEdge(PlatformHitTest.TopRight));
        Equal<uint?>(null, WaylandWindow.ResizeEdge(PlatformHitTest.Caption));
        Equal<uint?>(null, WaylandWindow.ResizeEdge(PlatformHitTest.Client));

        Equal(1u, WaylandCursors.Shape(PlatformCursor.Arrow));
        Equal(9u, WaylandCursors.Shape(PlatformCursor.IBeam));
        Equal(4u, WaylandCursors.Shape(PlatformCursor.Hand));
        Equal(29u, WaylandCursors.Shape(PlatformCursor.SizeNWSE));
        Equal(27u, WaylandCursors.Shape(PlatformCursor.SizeNS));
        Equal(15u, WaylandCursors.Shape(PlatformCursor.No));
        Equal("text", WaylandCursors.ThemeNames(PlatformCursor.IBeam)[0]);
        Equal("default", WaylandCursors.ThemeNames(PlatformCursor.Arrow)[0]);

        Equal(PlatformDragEffects.Copy | PlatformDragEffects.Move, WaylandSelections.EffectsOf(1 | 2));
        Equal(PlatformDragEffects.Copy, WaylandSelections.EffectsOf(4));
        Equal(2u, WaylandSelections.ActionOf(PlatformDragEffects.Move | PlatformDragEffects.Copy));
        Equal(1u, WaylandSelections.ActionOf(PlatformDragEffects.Link));
        Equal(0u, WaylandSelections.ActionOf(PlatformDragEffects.None));
    }

    [Test]
    public void Decorations_HitTestAndColors()
    {
        // A 400x300 content, a 32-unit title bar, a 6-unit border, three buttons of 40 units on the right.
        Equal(DecorationHit.Caption, WaylandDecorations.HitTest(100, -10, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Button0, WaylandDecorations.HitTest(390, -10, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Button1, WaylandDecorations.HitTest(350, -10, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Button2, WaylandDecorations.HitTest(300, -10, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Caption, WaylandDecorations.HitTest(270, -10, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Caption, WaylandDecorations.HitTest(300, -10, 400, 300, 32, 6, 1));
        Equal(DecorationHit.Left, WaylandDecorations.HitTest(-3, 150, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Right, WaylandDecorations.HitTest(402, 150, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Bottom, WaylandDecorations.HitTest(200, 303, 400, 300, 32, 6, 3));
        Equal(DecorationHit.Top, WaylandDecorations.HitTest(200, -35, 400, 300, 32, 6, 3));
        Equal(DecorationHit.TopLeft, WaylandDecorations.HitTest(-3, -35, 400, 300, 32, 6, 3));
        Equal(DecorationHit.BottomRight, WaylandDecorations.HitTest(403, 303, 400, 300, 32, 6, 3));
        Equal(DecorationHit.BottomLeft, WaylandDecorations.HitTest(2, 303, 400, 300, 32, 6, 3));
        Equal(DecorationHit.None, WaylandDecorations.HitTest(200, 150, 400, 300, 32, 6, 3));
        Equal(10u, WaylandDecorations.EdgeOf(DecorationHit.BottomRight));
        Equal(5u, WaylandDecorations.EdgeOf(DecorationHit.TopLeft));
        Equal(0u, WaylandDecorations.EdgeOf(DecorationHit.Caption));

        // Light and dark title bars; an inactive title is dimmer.
        (uint light, uint lightText, _, _) = WaylandDecorations.Colors(dark: false, active: true);
        (uint dark, uint darkText, _, _) = WaylandDecorations.Colors(dark: true, active: true);
        (_, uint inactiveText, _, _) = WaylandDecorations.Colors(dark: false, active: false);
        True((light & 0xFF) > 0xC0 && (dark & 0xFF) < 0x40, "light and dark backgrounds");
        True((lightText & 0xFF) < 0x40 && (darkText & 0xFF) > 0xC0, "contrasting titles");
        True((inactiveText & 0xFF) > (lightText & 0xFF), "inactive titles are dimmer");
    }

    [Test]
    public void Screens_OutputScalesAndBounds()
    {
        Equal(2.0, WaylandOutput.ScaleOf(new PixelSize(2560, 1600), new PixelSize(1280, 800), 2));
        Equal(1.25, WaylandOutput.ScaleOf(new PixelSize(1920, 1080), new PixelSize(1536, 864), 2));
        Equal(1.5, WaylandOutput.ScaleOf(new PixelSize(1080, 1920), new PixelSize(1280, 720), 2));
        Equal(3.0, WaylandOutput.ScaleOf(new PixelSize(3840, 2160), default, 3));
        Equal(1.0, WaylandOutput.ScaleOf(default, default, 0));

        IReadOnlyList<Screen> screens = WaylandScreens.Build([(new PixelRect(0, 0, 1280, 800), 2.0), (new PixelRect(1280, 0, 1920, 1080), 1.0)]);
        Equal(2, screens.Count);
        True(screens[0].IsPrimary && !screens[1].IsPrimary, "the first output is the primary screen");
        Equal(new PixelRect(0, 0, 2560, 1600), screens[0].Bounds);
        Equal(screens[0].Bounds, screens[0].WorkArea);
        Equal(new PixelRect(1280, 0, 1920, 1080), screens[1].Bounds);
        Equal(2.0, screens[0].Scale);
        Equal(1, WaylandScreens.Build([]).Count);
    }

    [Test]
    public void TextInput_PreeditBecomesCompositions()
    {
        List<CompositionEvent> started = WaylandTextInput.CompositionEvents(composing: false, "にほ", 2);
        Equal(2, started.Count);
        Equal(CompositionEventKind.Start, started[0].Kind);
        Equal(CompositionEventKind.Update, started[1].Kind);
        Equal("にほ", started[1].Text);
        Equal(2, started[1].Caret);
        Equal(CompositionEventKind.Update, WaylandTextInput.CompositionEvents(composing: true, "日本", -1).Single().Kind);
        Equal(CompositionEventKind.Cancel, WaylandTextInput.CompositionEvents(composing: true, string.Empty, 0).Single().Kind);
        Equal(0, WaylandTextInput.CompositionEvents(composing: false, string.Empty, 0).Count);

        // Cursor positions are byte offsets in UTF-8.
        byte[] text = System.Text.Encoding.UTF8.GetBytes("aé日\U0001F600b");
        Equal(1, WaylandTextInput.Utf16Index(text, 1));
        Equal(2, WaylandTextInput.Utf16Index(text, 3));
        Equal(3, WaylandTextInput.Utf16Index(text, 6));
        Equal(5, WaylandTextInput.Utf16Index(text, 10));
        Equal(6, WaylandTextInput.Utf16Index(text, 99));
    }

    [Test]
    public void Settings_PortalValuesAndXSettings()
    {
        Equal(true, WpfNt.Platform.Desktop.PortalSettings.Unwrap(new WpfNt.Platform.DBus.Variant("v", new WpfNt.Platform.DBus.Variant("b", true))));
        Equal(new Rgb(255, 128, 0), WpfNt.Platform.Desktop.PortalSettings.Unwrap(new WpfNt.Platform.DBus.Variant("(ddd)", new object[] { 1.0, 128 / 255.0, 0.0 })));
        Equal<object>(null, WpfNt.Platform.Desktop.PortalSettings.Unwrap(new WpfNt.Platform.DBus.Variant("(ddd)", new object[] { 2.0, 0.0, 0.0 })));
        Equal(7, WpfNt.Platform.Desktop.PortalSettings.Unwrap((byte)7));

        var settings = new WaylandSystemSettings();
        int changes = 0;
        settings.Changed += (_, _) => changes++;
        settings.Update(new Dictionary<string, object>
        {
            ["org.freedesktop.appearance.color-scheme"] = 1u,
            ["org.freedesktop.appearance.accent-color"] = new Rgb(53, 132, 228),
            ["org.gnome.desktop.interface.font-name"] = "Cantarell Bold 12",
            ["org.gnome.desktop.interface.cursor-blink-time"] = 1000,
            ["org.gnome.desktop.interface.enable-animations"] = false,
            ["org.gnome.desktop.interface.cursor-theme"] = "Adwaita",
            ["org.gnome.desktop.interface.cursor-size"] = 32,
            ["org.gnome.desktop.peripherals.mouse.double-click"] = 250,
        });
        Equal(1, changes);
        True(settings.PrefersDarkTheme, "color-scheme 1 prefers dark");
        Equal<Rgb?>(new Rgb(53, 132, 228), settings.AccentColor);
        Equal(new FontSetting("Cantarell", 12, 700), settings.MessageFont);
        Equal(500, settings.CaretBlinkTime);
        True(!settings.AnimationsEnabled, "animations off");
        Equal("Adwaita", settings.CursorTheme);
        Equal(32, settings.CursorSize);
        Equal(250, settings.DoubleClickTime);

        // Without the portal's values: XSETTINGS (XWayland), then the GTK theme name.
        settings.Update(new Dictionary<string, object> { ["org.freedesktop.appearance.color-scheme"] = 2u }, new Dictionary<string, object> { ["Net/ThemeName"] = "Adwaita-dark", ["Net/DoubleClickTime"] = 300, ["Net/CursorBlink"] = 0 });
        True(!settings.PrefersDarkTheme, "color-scheme 2 prefers light over the theme name");
        Equal(300, settings.DoubleClickTime);
        Equal(int.MaxValue, settings.CaretBlinkTime);
        settings.Update(new Dictionary<string, object>(), new Dictionary<string, object> { ["Net/ThemeName"] = "Adwaita-dark" });
        True(settings.PrefersDarkTheme, "a dark GTK theme without a color scheme");
        Equal(400, settings.DoubleClickTime);
    }

    [Test]
    public void Keys_ThroughXkbKeymaps()
    {
        if (!LibraryLoads("libxkbcommon.so.0") || !Directory.Exists("/usr/share/X11/xkb"))
        {
            Console.WriteLine("  (skipped: no libxkbcommon or keyboard data)");
            return;
        }

        using WaylandKeymap us = WaylandKeymap.FromNames("us");
        True(us is not null, "the US keymap");

        // evdev codes: KEY_A 30, KEY_1 2, KEY_ENTER 28, KEY_LEFTSHIFT 42, KEY_KP1 79, KEY_F5 63.
        Equal((0x41, 0x1E, "a"), us.Translate(30, down: true));
        Equal((0x31, 0x02, "1"), us.Translate(2, down: true));
        Equal((0x0D, 0x1C, (string)null), us.Translate(28, down: true));
        Equal((0x74, 0x3F, (string)null), us.Translate(63, down: true));
        Equal((0xA0, 0x2A, (string)null), us.Translate(42, down: true));
        True(us.Repeats(30) && !us.Repeats(42), "letters repeat, Shift does not");

        // Shift held (the first modifier of the keymap): text in capitals, the virtual key the same.
        us.UpdateMask(1, 0, 0, 0);
        Equal(KeyModifiers.Shift, us.Modifiers);
        Equal((0x41, 0x1E, "A"), us.Translate(30, down: true));
        Equal((0x31, 0x02, "!"), us.Translate(2, down: true));
        us.UpdateMask(0, 0, 0, 0);

        // A German layout: Z and Y swapped (the key's letter is its virtual key, as on Windows), ö on the US ';' key.
        using WaylandKeymap de = WaylandKeymap.FromNames("de");
        Equal(0x5A, de.Translate(21, down: true).VirtualKey);
        Equal("z", de.Translate(21, down: true).Text);
        Equal("ö", de.Translate(39, down: true).Text);

        // A Cyrillic layout: the key of US 'Q' is VK_Q, its text Cyrillic.
        using WaylandKeymap ru = WaylandKeymap.FromNames("ru");
        (int vk, _, string text) = ru.Translate(16, down: true);
        Equal(0x51, vk);
        Equal("й", text);
    }

    [Test]
    public void Selection_PicksWaylandOnWaylandSessions_AndFallsBack()
    {
        MethodInfo select = typeof(PlatformServices).GetMethod("SelectPlatform", BindingFlags.NonPublic | BindingFlags.Static);
        True(select is not null, "PlatformServices.SelectPlatform");
        string requested = Environment.GetEnvironmentVariable("WPFNT_PLATFORM"), display = Environment.GetEnvironmentVariable("DISPLAY"), wayland = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        try
        {
            Environment.SetEnvironmentVariable("WPFNT_PLATFORM", null);
            Environment.SetEnvironmentVariable("DISPLAY", null);
            if (CreatePlatform() is not null)
            {
                Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", wayland);
                var picked = (IPlatform)select.Invoke(null, null);
                Equal("Wayland", picked.Name);
            }

            // A compositor that is not there: the Wayland backend throws PlatformNotSupportedException and SDL (next to
            // the tests, a Wayland client too) is next. Without the SDL3 library the session has a display but no
            // backend that can start: selection fails and says what it tried, rather than running headless.
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "wpfnt-no-such-compositor");
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? Path.GetTempPath());
            try
            {
                var fallback = (IPlatform)select.Invoke(null, null);
                True(fallback.Name != "Wayland" && fallback.Name != "Headless", "another backend than Wayland: " + fallback.Name);
            }
            catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException none)
            {
                True(none.Message.Contains("Wayland: ", StringComparison.Ordinal) && none.Message.Contains("Sdl: ", StringComparison.Ordinal), none.Message);
            }
            True(Throws<PlatformNotSupportedException>(() => new WaylandPlatform()), "an unreachable compositor is not supported");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WPFNT_PLATFORM", requested);
            Environment.SetEnvironmentVariable("DISPLAY", display);
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", wayland);
        }
    }

    [Test]
    public void Compositor_WindowShowsPresentsResizesAndCloses()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        var client = new RecordingClient();
        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "WPF NT Wayland test é", Width = 120, Height = 80 }, client);
            window.Show();
            Pump(loop, () => client.Exposed > 0);
            True(client.Exposed > 0, "the window was configured and exposed");
            True(WaylandTestHooks.HasRole(window), "an xdg toplevel");
            Equal(new PixelSize((int)Math.Round(120 * window.Scale), (int)Math.Round(80 * window.Scale)), window.ClientSize);
            if (WaylandTestHooks.ClientDecorationHeight(window) > 0)
            {
                Equal(new PlatformFrameExtents(0, (int)Math.Round(32 * window.Scale), 0, 0), window.FrameExtents);
            }

            // A frame of solid color: the window commits it (what the compositor reads), at the window's pixel size.
            int w = window.ClientSize.Width, h = window.ClientSize.Height;
            window.Surface.Present(SolidFrame(w, h, 0x30, 0x80, 0xC0), w, h, w * 4);
            Pump(loop, () => WaylandTestHooks.CommittedSize(window) is not null, 1000);
            Equal<PixelSize?>(new PixelSize(w, h), WaylandTestHooks.CommittedSize(window));
            Equal<uint?>(0xFFC08030u, WaylandTestHooks.ReadCommittedPixel(window, 5, 5));

            // A partial frame: only the dirty rectangle changes in the next buffer.
            byte[] next = SolidFrame(w, h, 0x30, 0x80, 0xC0);
            next[((10 * w) + 10) * 4] = 0xFF;
            window.Surface.Present(next, w, h, w * 4, [new PixelRect(10, 10, 1, 1)]);
            Pump(loop, () => WaylandTestHooks.ReadCommittedPixel(window, 10, 10) == 0xFFC080FFu, 1000);
            Equal<uint?>(0xFFC080FFu, WaylandTestHooks.ReadCommittedPixel(window, 10, 10));
            Equal<uint?>(0xFFC08030u, WaylandTestHooks.ReadCommittedPixel(window, 11, 10));

            // Resizes from code are reported at once, as Win32's WM_SIZE.
            int resizes = client.Resizes;
            window.Resize(150, 90);
            Equal(resizes + 1, client.Resizes);
            Equal(new PixelSize((int)Math.Round(150 * window.Scale), (int)Math.Round(90 * window.Scale)), window.ClientSize);
            window.Title = "renamed";
            Equal("renamed", window.Title);
            Pump(loop, () => false, 200);

            window.Hide();
            True(!WaylandTestHooks.HasRole(window), "hidden: the role objects are gone");
            window.Show();
            Pump(loop, () => client.Exposed > 1);
            True(client.Exposed > 1, "shown again: configured again");

            window.Dispose();
            True(client.Closed, "closed");
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_WindowActivation_FocusesTheWindowAsked_AndTheOwnerAfterItsDialog()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        if (!WaylandTestHooks.HasActivation(platform))
        {
            Console.WriteLine("  (skipped: the compositor has no xdg-activation-v1, as Weston)");
            return;
        }

        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var firstClient = new RecordingClient();
            var secondClient = new RecordingClient();
            IPlatformWindow first = platform.CreateWindow(new PlatformWindowOptions { Title = "first", Width = 200, Height = 120 }, firstClient);
            Map(first, firstClient, loop);
            Pump(loop, () => WaylandTestHooks.IsActive(first));
            True(WaylandTestHooks.IsActive(first), "the first window has the focus");

            IPlatformWindow second = platform.CreateWindow(new PlatformWindowOptions { Title = "second", Width = 200, Height = 120 }, secondClient);
            Map(second, secondClient, loop);
            Pump(loop, () => WaylandTestHooks.IsActive(second) && !WaylandTestHooks.IsActive(first));
            True(WaylandTestHooks.IsActive(second) && !WaylandTestHooks.IsActive(first), "the second window took the focus");

            // Window.Activate on a shown window: the compositor activates it (an xdg-activation token, then activate).
            first.Show(activate: true);
            Pump(loop, () => WaylandTestHooks.IsActive(first));
            True(WaylandTestHooks.IsActive(first) && !WaylandTestHooks.IsActive(second), "Activate gave the focus back to the first window");

            // A dialog of the second window: when it closes, its owner gets the focus, not the window that had it before.
            second.Show(activate: true);
            Pump(loop, () => WaylandTestHooks.IsActive(second));
            var dialogClient = new RecordingClient();
            IPlatformWindow dialog = platform.CreateWindow(new PlatformWindowOptions { Title = "dialog", Width = 160, Height = 90, Owner = second }, dialogClient);
            Map(dialog, dialogClient, loop);
            Pump(loop, () => WaylandTestHooks.IsActive(dialog));
            True(WaylandTestHooks.IsActive(dialog), "the dialog has the focus");
            dialog.Dispose();
            Pump(loop, () => WaylandTestHooks.IsActive(second));
            True(WaylandTestHooks.IsActive(second) && !WaylandTestHooks.IsActive(first), "the dialog's owner has the focus again");

            second.Dispose();
            first.Dispose();
            loop.Dispose();
        });
    }

    // Shows a window and commits a first frame: compositors map (and focus) a surface once it has a buffer.
    private static void Map(IPlatformWindow window, RecordingClient client, IDispatcherLoop loop)
    {
        window.Show();
        Pump(loop, () => client.Exposed > 0);
        int w = window.ClientSize.Width, h = window.ClientSize.Height;
        window.Surface.Present(SolidFrame(w, h, 0x30, 0x80, 0xC0), w, h, w * 4);
        Pump(loop, () => WaylandTestHooks.CommittedSize(window) is not null, 1000);
    }

    [Test]
    public void Compositor_PopupsArePlacedOnTheirOwner()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "owner", Width = 300, Height = 200, Position = (100, 100) }, client);
            window.Show();
            Pump(loop, () => client.Exposed > 0);

            // A tooltip 30,40 into the owner's client area: no grab, placed where WPF asked.
            var popupClient = new RecordingClient();
            IPlatformWindow popup = platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.Popup, Owner = window, Width = 50, Height = 20, Position = (130, 140), Transparent = true }, popupClient);
            popup.SetRole(PlatformWindowRole.ToolTip);
            popup.Show(activate: false);
            Pump(loop, () => popupClient.Exposed > 0);
            True(popupClient.Exposed > 0, "the popup was configured");
            True(WaylandTestHooks.HasRole(popup) && !WaylandTestHooks.IsGrabbing(popup), "an xdg popup without a grab");
            Equal(new PixelPoint((int)Math.Round(130 * popup.Scale), (int)Math.Round(140 * popup.Scale)), popup.ScreenPosition);

            // Moved and resized while shown (xdg_popup.reposition).
            popup.Move(140, 150);
            popup.Resize(60, 25);
            Pump(loop, () => false, 200);
            Equal(new PixelPoint((int)Math.Round(140 * popup.Scale), (int)Math.Round(150 * popup.Scale)), popup.ScreenPosition);
            Equal(new PixelSize((int)Math.Round(60 * popup.Scale), (int)Math.Round(25 * popup.Scale)), popup.ClientSize);

            // A popup of a popup (a submenu), then the owner hidden: the popups go first.
            var childClient = new RecordingClient();
            IPlatformWindow child = platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.Popup, Owner = popup, Width = 40, Height = 20, Position = (200, 150) }, childClient);
            child.Show(activate: false);
            Pump(loop, () => childClient.Exposed > 0);
            True(WaylandTestHooks.HasRole(child), "a popup on a popup");
            window.Hide();
            True(!WaylandTestHooks.HasRole(child) && !WaylandTestHooks.HasRole(popup), "hiding the owner unmaps its popups");
            window.Dispose();
            True(popupClient.Closed && childClient.Closed, "closing the owner closes its popups");
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_KeysReachTheFocusedWindowAsKeysAndText()
    {
        if (CreatePlatform() is not { } platform || !LibraryLoads("libxkbcommon.so.0") || !Directory.Exists("/usr/share/X11/xkb"))
        {
            return;
        }

        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "keys", Width = 100, Height = 60 }, client);
            window.Show();
            Pump(loop, () => client.Exposed > 0);

            // The keys as the compositor's wl_keyboard sends them (evdev codes), through a keymap xkbcommon made.
            WaylandSeat seat = WaylandTestHooks.Seat(window);
            seat.SetKeymap(WaylandKeymap.FromNames("us"));
            WaylandTestHooks.FocusKeyboard(window);
            True(client.Activations.LastOrDefault(), "the keyboard focus activates the window");
            seat.Key(42, down: true, 0);
            seat.SetModifiers(1, 0, 0, 0);
            seat.Key(35, down: true, 0);
            seat.Key(35, down: false, 0);
            seat.Key(42, down: false, 0);
            seat.SetModifiers(0, 0, 0, 0);
            seat.Key(23, down: true, 0);
            seat.Key(23, down: false, 0);
            Equal("Hi", string.Concat(client.Text));
            KeyEvent h = client.Keys.First(k => k.VirtualKey == 0x48);
            True(h.IsDown && h.Modifiers == KeyModifiers.Shift && !h.IsRepeat, "H with Shift");
            Equal(0xA0, client.Keys[0].VirtualKey);
            Equal(6, client.Keys.Count);

            // A key held: repeats come from the loop's timer (repeat_info's delay and rate).
            seat.Key(30, down: true, 0);
            Pump(loop, () => client.Keys.Count(k => k.VirtualKey == 0x41 && k.IsRepeat) >= 2, 2000);
            seat.Key(30, down: false, 0);
            True(client.Keys.Count(k => k.VirtualKey == 0x41 && k.IsRepeat) >= 2, "repeated");
            True(client.Text.Count(t => t == "a") >= 3, "repeated text");
            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_ScaleFollowsTheOutput()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        double outputScale = platform.Screens.All[0].Scale;
        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "scale", Width = 100, Height = 50 }, client);
            window.Show();
            Pump(loop, () => client.Exposed > 0);
            Pump(loop, () => false, 100);

            // Without fractional-scale the integer scale of the output (Weston: --scale=2 gives 2).
            Equal(Math.Ceiling(outputScale), Math.Ceiling(window.Scale));
            Equal(new PixelSize((int)Math.Round(100 * window.Scale), (int)Math.Round(50 * window.Scale)), window.ClientSize);
            int w = window.ClientSize.Width, h = window.ClientSize.Height;
            window.Surface.Present(SolidFrame(w, h, 1, 2, 3), w, h, w * 4);
            Pump(loop, () => WaylandTestHooks.CommittedSize(window) is not null, 1000);
            Equal<PixelSize?>(new PixelSize(w, h), WaylandTestHooks.CommittedSize(window));
            Console.WriteLine($"  output scale {outputScale}, window scale {window.Scale}, {w}x{h} pixels");
            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_ClipboardRoundTripsThroughTheCompositor()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        if (platform.Clipboard is null)
        {
            Console.WriteLine("  (skipped: the compositor has no seat, so no clipboard: Weston's headless backend)");
            return;
        }

        // The first compositor test by name: its thread adopts the platform's desktop connection (the first dispatcher
        // loop does), which the read below goes through; compositors that offer the selection to the focused client
        // only (Sway) need that connection to be the one that owns the clipboard.
        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "clipboard", Width = 100, Height = 60 }, client);
            window.Show();
            Pump(loop, () => client.Exposed > 0);

            // Mapped (a buffer committed), the compositor gives it the keyboard focus.
            int w = window.ClientSize.Width, h = window.ClientSize.Height;
            window.Surface.Present(SolidFrame(w, h, 9, 9, 9), w, h, w * 4);
            Pump(loop, () => client.Activations.LastOrDefault(), 3000);
            if (!client.Activations.LastOrDefault())
            {
                Console.WriteLine("  (skipped: the window did not get the keyboard focus, which selections need)");
                window.Dispose();
                loop.Dispose();
                return;
            }

            IPlatformClipboard clipboard = platform.Clipboard;
            byte[] png = new byte[300_000];
            new Random(3).NextBytes(png);
            clipboard.SetContent(new PlatformClipboardContent { Text = "copied é €", Html = "<b>h</b>", Files = ["/tmp/a b.txt"], Png = png, Token = "tok", CustomFormats = new Dictionary<string, byte[]> { ["MyApp.Item"] = [7, 8] } });
            Pump(loop, () => false, 300);
            Equal("copied é €", clipboard.GetText());

            // As another application reads it: the compositor asks this connection, whose thread writes the data.
            PlatformClipboardContent read = WaylandTestHooks.ReadClipboardThroughCompositor(platform, () =>
            {
                loop.SetTimer(10);
                return loop.RunOnce();
            });
            Equal("copied é €", read?.Text);
            Equal("<b>h</b>", read?.Html);
            Equal("/tmp/a b.txt", read?.Files?.Single());
            Equal("tok", read?.Token);
            True(read?.CustomFormats?["MyApp.Item"] is [7, 8], "a named format crosses");
            True(read?.Png is { } bytes && bytes.AsSpan().SequenceEqual(png), "a 300 KB image crosses the pipe");

            if (platform.PrimarySelection is { } primary)
            {
                primary.SetText("primary text");
                Equal("primary text", primary.GetText());
            }

            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void CursorFiles_DecodeToPixels_AndLayOutAtEachScale()
    {
        // A 32x32 32-bit cursor (opaque magenta) with its hot spot.
        DecodedCursor cursor = CursorPixels.Decode(NativeWindowFeatureTests.CursorFileBytes(3, 5));
        True(cursor is { Animated: false } && cursor.Frames.Count == 1, "a static cursor");
        CursorBitmap image = cursor.Frames[0][0];
        Equal((32, 32, 3, 5), (image.Width, image.Height, image.HotspotX, image.HotspotY));
        Equal("FF00FFFF", Convert.ToHexString(image.Pixels, 0, 4));

        // A 1-bit cursor: the AND mask makes black transparent; a set mask over white is an inverted pixel (black).
        byte[] mono = MonoCursor();
        CursorBitmap m = CursorPixels.Decode(mono).Frames[0][0];
        Equal((8, 2), (m.Width, m.Height));
        Equal("FFFFFFFF", Convert.ToHexString(m.Pixels, 0, 4)); // white, mask clear
        Equal("000000FF", Convert.ToHexString(m.Pixels, 4, 4)); // black, mask clear
        Equal("00000000", Convert.ToHexString(m.Pixels, 8, 4)); // black under the mask: transparent
        Equal("000000FF", Convert.ToHexString(m.Pixels, 12, 4)); // white under the mask: inverted, shown black

        // A PNG image (Vista cursors), premultiplied.
        byte[] png = WpfNt.Platform.Windows.ClipboardFormats.EncodePng([0xFF, 0x00, 0x00, 0x80, 0x00, 0xFF, 0x00, 0xFF], 2, 1);
        CursorBitmap p = CursorPixels.Decode(IconFile(png, 2, 1, hotX: 1, hotY: 0)).Frames[0][0];
        Equal((2, 1, 1, 0), (p.Width, p.Height, p.HotspotX, p.HotspotY));
        Equal("000080" + "80", Convert.ToHexString(p.Pixels, 0, 4));

        // An animated cursor: its frames, and a step per frame of 6 jiffies (100 ms).
        DecodedCursor ani = CursorPixels.Decode(NativeWindowFeatureTests.AnimatedCursorBytes(3));
        True(ani.Animated, "animated");
        Equal(3, ani.Frames.Count);
        Equal("0,1,2", string.Join(",", ani.Sequence));
        Equal("100,100,100", string.Join(",", ani.DurationsMs));
        Equal(2, ani.Frames[2][0].HotspotX);
        True(CursorPixels.Decode("not a cursor"u8) is null, "refused");

        // At scale 2 with a buffer scale: 64x64 pixels shown at 32x32; at 1.5 with a viewport: 48x48 pixels.
        var layout = WaylandCursors.Layout(cursor, 2, viewport: false, scaleWithDpi: true, out CursorBitmap[] sources);
        Equal((32, 32, 3, 5, 64, 64, 2), layout[0]);
        Equal(32, sources[0].Width);
        layout = WaylandCursors.Layout(cursor, 1.5, viewport: true, scaleWithDpi: false, out _);
        Equal((32, 32, 3, 5, 48, 48, 1), layout[0]);
        byte[] scaled = BgraImage.Scale(image.Pixels, 32, 32, 64, 64);
        Equal(64 * 64 * 4, scaled.Length);
        Equal("FF00FFFF", Convert.ToHexString(scaled, scaled.Length - 4, 4));
    }

    [Test]
    public void Protocols_TabletIdleInhibitIconAndAlphaTables()
    {
        if (!LibraryLoads("libwayland-client.so.0"))
        {
            Console.WriteLine("  (no libwayland-client: the built tables are not checked)");
            return;
        }

        static string Sig(string i, bool request, uint op) => WpfNt.Platform.Wayland.Native.Protocols.Signature(i, request, (int)op);
        Equal("no", Sig("zwp_tablet_manager_v2", true, WpfNt.Platform.Wayland.Native.Op.TabletManagerGetTabletSeat));
        Equal("n", Sig("zwp_tablet_seat_v2", false, 1));
        Equal("uoo", Sig("zwp_tablet_tool_v2", false, 6));
        Equal("ff", Sig("zwp_tablet_tool_v2", false, 10));
        Equal("uuu", Sig("zwp_tablet_tool_v2", false, 17));
        Equal("u", Sig("zwp_tablet_tool_v2", false, 18));
        Equal("u?oii", Sig("zwp_tablet_tool_v2", true, WpfNt.Platform.Wayland.Native.Op.TabletToolSetCursor));
        Equal("n", Sig("zwp_tablet_pad_v2", false, 0));
        Equal("a", Sig("zwp_tablet_pad_group_v2", false, 0));
        Equal("no", Sig("wp_cursor_shape_manager_v1", true, WpfNt.Platform.Wayland.Native.Op.CursorShapeManagerGetTabletTool));
        Equal("no", Sig("zwp_idle_inhibit_manager_v1", true, WpfNt.Platform.Wayland.Native.Op.IdleInhibitManagerCreateInhibitor));
        Equal("n", Sig("xdg_toplevel_icon_manager_v1", true, WpfNt.Platform.Wayland.Native.Op.ToplevelIconManagerCreateIcon));
        Equal("o?o", Sig("xdg_toplevel_icon_manager_v1", true, WpfNt.Platform.Wayland.Native.Op.ToplevelIconManagerSetIcon));
        Equal("i", Sig("xdg_toplevel_icon_manager_v1", false, 0));
        Equal("oi", Sig("xdg_toplevel_icon_v1", true, WpfNt.Platform.Wayland.Native.Op.ToplevelIconAddBuffer));
        Equal("no", Sig("wp_alpha_modifier_v1", true, WpfNt.Platform.Wayland.Native.Op.AlphaModifierGetSurface));
        Equal("u", Sig("wp_alpha_modifier_surface_v1", true, WpfNt.Platform.Wayland.Native.Op.AlphaModifierSurfaceSetMultiplier));

        // wl_surface.offset (version 5) is libwayland-client's own table.
        Equal("5ii", Sig("wl_surface", true, WpfNt.Platform.Wayland.Native.Op.SurfaceOffset));
    }

    [Test]
    public void Icons_Opacity_AndDragImages_PureLogic()
    {
        // Icon buffers: the compositor's preferred sizes, else the image's own (at most 256).
        Equal("48,32", string.Join(",", WaylandWindow.IconSizes(64, [48, 32, 48, 0])));
        Equal("64", string.Join(",", WaylandWindow.IconSizes(64, [])));
        Equal("256", string.Join(",", WaylandWindow.IconSizes(512, [])));
        (byte[] square, int size) = BgraImage.Square([1, 2, 3, 4, 5, 6, 7, 8], 2, 1);
        Equal(2, size);
        Equal("01020304050607080000000000000000", Convert.ToHexString(square));

        // Opacity: the multiplier's full range.
        Equal(0u, WaylandWindow.AlphaMultiplier(0));
        Equal(uint.MaxValue, WaylandWindow.AlphaMultiplier(1));
        Equal(uint.MaxValue / 2 + 1, WaylandWindow.AlphaMultiplier(0.5));
        Equal(uint.MaxValue, WaylandWindow.AlphaMultiplier(double.NaN));

        // Drag images: a dragged PNG as a thumbnail of at most 128 units under the pointer's center, at the scale.
        byte[] rgba = new byte[300 * 150 * 4];
        Array.Fill<byte>(rgba, 0xFF);
        var thumbnail = WaylandDragIcon.Draw(new PlatformClipboardContent { Png = WpfNt.Platform.Windows.ClipboardFormats.EncodePng(rgba, 300, 150) }, 2);
        Equal((128, 64, 256, 128, -64, -32), (thumbnail.Width, thumbnail.Height, thumbnail.PixelWidth, thumbnail.PixelHeight, thumbnail.OffsetX, thumbnail.OffsetY));
        Equal(200, (int)thumbnail.Pixels[3]);

        // Else a page below and right of the pointer: opaque enough inside, transparent in its folded corner.
        var page = WaylandDragIcon.Draw(new PlatformClipboardContent { Text = "dragged" }, 1);
        Equal((30, 36, 10, 10), (page.Width, page.Height, page.OffsetX, page.OffsetY));
        True(page.Pixels[(((5 * 30) + 5) * 4) + 3] >= 0xE0, "inside the page");
        Equal(0, (int)page.Pixels[(((1 * 30) + 22) * 4) + 3]);
    }

    [Test]
    public void Compositor_WindowCursorFiles_ShowOnTheirOwnSurface_AndAnimate()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "cursor files", Width = 400, Height = 300 }, client);
            Map(window, client, loop);

            // Drawn for the window's scale into wl_shm buffers (what the cursor surface shows).
            var file = new PlatformCursorImage(NativeWindowFeatureTests.CursorFileBytes(3, 5), scaleWithDpi: true);
            RenderedCursor rendered = WaylandTestHooks.RenderCursor(window, file);
            True(rendered is not null, "the cursor file was drawn");
            int pixels = (int)Math.Round(32 * window.Scale);
            Equal((32, 32, 3, 5), (rendered.LogicalWidth, rendered.LogicalHeight, rendered.HotspotX, rendered.HotspotY));
            True(rendered.Buffers[0].Width >= pixels, "at the window's scale");

            // With a pointer over the window (a virtual pointer on wlroots compositors), set_cursor shows it.
            WaylandTestHooks.VirtualPointer pointer = WaylandTestHooks.CreateVirtualPointer(window);
            if (pointer is null)
            {
                Console.WriteLine("  (no virtual pointer, as Weston: set_cursor is not exercised)");
                window.SetCursor(file);
                window.Dispose();
                loop.Dispose();
                return;
            }

            Pump(loop, () => WaylandTestHooks.HasPointer(window), 2000);
            pointer.MoveTo(640, 400, 1280, 800);
            Pump(loop, () => WaylandTestHooks.PointerIsOver(window), 2000);
            True(WaylandTestHooks.PointerIsOver(window), "the pointer entered the window");
            window.SetCursor(file);
            Pump(loop, () => false, 150);
            True(WaylandTestHooks.CursorImageState(window).Shown, "the cursor file is shown (set_cursor)");
            if (Screenshot(withCursor: true) is { } shot)
            {
                // The image's pixels around the pointer, hot spot at the pointer: magenta.
                Equal(0xFF00FFu, shot.Pixel(640 + 10, 400 + 10));
            }

            // Back to a named cursor (cursor-shape where the compositor has it), then an animated file.
            window.SetCursor(PlatformCursor.IBeam);
            False(WaylandTestHooks.CursorImageState(window).Shown, "a shape again");
            window.SetCursor(new PlatformCursorImage(NativeWindowFeatureTests.AnimatedCursorBytes(3), scaleWithDpi: false));
            True(WaylandTestHooks.CursorImageState(window).Shown, "the animated file is shown");
            var steps = new HashSet<int>();
            Pump(loop, () =>
            {
                steps.Add(WaylandTestHooks.CursorImageState(window).Step);
                return steps.Count >= 3;
            }, 2000);
            Equal(3, steps.Count);

            window.SetCursor(PlatformCursor.Arrow);

            // The virtual pointer goes before the connection does.
            pointer.Dispose();
            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_WindowDragOut_ShowsADragIcon()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "drag source", Width = 400, Height = 300 }, client);
            Map(window, client, loop);
            WaylandTestHooks.VirtualPointer pointer = platform.Clipboard is null ? null : WaylandTestHooks.CreateVirtualPointer(window);
            if (pointer is null)
            {
                Console.WriteLine("  (skipped: no seat with a virtual pointer to press, as Weston's headless backend)");
                window.Dispose();
                loop.Dispose();
                return;
            }

            Pump(loop, () => WaylandTestHooks.HasPointer(window), 2000);
            pointer.MoveTo(600, 380, 1280, 800);
            Pump(loop, () => WaylandTestHooks.PointerIsOver(window), 2000);
            pointer.Button(down: true);
            Pump(loop, () => client.Pointer.Any(p => p.Kind == PointerEventKind.ButtonDown), 2000);

            // While the compositor's drag runs: the icon follows the pointer, then the button is released.
            Shot shot = null;
            var mover = new Thread(() =>
            {
                Thread.Sleep(400);
                pointer.MoveTo(640, 400, 1280, 800);
                Thread.Sleep(300);
                shot = Screenshot(withCursor: false);
                pointer.Button(down: false);
            });
            mover.Start();
            PlatformDragEffects? effect = window.DoDragDrop(new PlatformClipboardContent { Text = "dragged text" }, PlatformDragEffects.Copy, new DragSource());
            mover.Join();
            True(effect is not null, "the compositor ran the drag");
            Equal<PixelSize?>(new PixelSize((int)Math.Round(30 * window.Scale), (int)Math.Round(36 * window.Scale)), WaylandTestHooks.LastDragIconSize(window));
            if (shot is not null)
            {
                // The default page, 10 units right of and below the pointer, over the window's blue-ish frame.
                uint page = shot.Pixel(640 + 15, 400 + 16);
                True((page & 0xFF) > 180 && ((page >> 16) & 0xFF) > 180, $"the drag icon is drawn (0x{page:X6})");
            }

            pointer.Dispose();
            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_WindowIcon_AndOpacity_WhereTheCompositorHasThem()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        bool icons = WaylandTestHooks.HasGlobal(platform, "xdg_toplevel_icon_manager_v1");
        bool alpha = WaylandTestHooks.HasGlobal(platform, "wp_alpha_modifier_v1");
        Console.WriteLine($"  (xdg-toplevel-icon {(icons ? "offered" : "not offered")}, alpha-modifier {(alpha ? "offered" : "not offered")})");
        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "icon and opacity", Width = 200, Height = 120 }, client);

            // A 4x2 icon (straight BGRA): square buffers, premultiplied, before and after the window is shown.
            byte[] icon = new byte[4 * 2 * 4];
            for (int i = 0; i < icon.Length; i += 4)
            {
                (icon[i], icon[i + 1], icon[i + 2], icon[i + 3]) = (0xFF, 0x00, 0x00, 0x80);
            }

            window.SetIcon(icon, 4, 2);
            Map(window, client, loop);
            window.SetIcon(icon, 4, 2);
            (int[] sizes, uint pixel) = WaylandTestHooks.IconBuffers(window, 0, 1);
            if (icons)
            {
                True(sizes.Length > 0 && sizes.All(s => s > 0), "a buffer per size");
                Equal(0x80000080u, pixel);
            }
            else
            {
                Equal(0, sizes.Length);
            }

            // Opacity: applied by the compositor (true), else WPF draws it (false).
            Equal(alpha, window.SetOpacity(0.5));
            Equal(alpha, window.SetOpacity(1));
            Pump(loop, () => false, 200);
            True(WaylandTestHooks.HasRole(window), "the window is still mapped (no protocol error)");
            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_WindowPenTools_DeliverPenEvents()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "pen", Width = 200, Height = 120 }, client);
            Map(window, client, loop);
            (bool bound, int tools) = WaylandTestHooks.Tablets(window);
            bool offered = WaylandTestHooks.HasGlobal(platform, "zwp_tablet_manager_v2");
            Console.WriteLine($"  (tablet-v2 {(offered ? "offered" : "not offered")}: tablet seat {(bound ? "bound" : "none")}, {tools} tools)");
            if (offered && platform.Clipboard is not null)
            {
                True(bound, "the seat's tablets are followed");
            }

            // A pen's frames as the compositor sends them: proximity, tip down with pressure and tilt, motion, the
            // barrel button, up, out of range.
            WaylandTabletTool pen = WaylandTestHooks.TestTool(window, WaylandTabletTool.TypePen);
            IntPtr surface = WaylandTestHooks.SurfaceHandle(window);
            pen.ProximityIn(1, surface);
            pen.Motion(10, 20);
            pen.Frame();
            pen.Down(2);
            pen.Pressure(32768);
            pen.Tilt(15, -30);
            pen.Frame();
            pen.Motion(12, 22);
            pen.Button(0x14b, pressed: true);
            pen.Frame();
            pen.Up();
            pen.Frame();
            pen.ProximityOut();
            pen.Frame();
            Equal("Enter,Down,Move,Up,Leave", string.Join(",", client.Pens.Select(e => e.Kind)));
            PenEvent down = client.Pens[1];
            Equal((10 * window.Scale, 20 * window.Scale), (down.X, down.Y));
            True(Math.Abs(down.Pressure - 0.5) < 0.001 && down.TiltX == 15 && down.TiltY == -30 && !down.Eraser && !down.Barrel, "pressure and tilt");
            True(client.Pens[2].Barrel && client.Pens[2].X == 12 * window.Scale, "the barrel button");

            // The eraser end: WPF's inverted stylus; without pressure reports, 0.5.
            client.Pens.Clear();
            WaylandTabletTool eraser = WaylandTestHooks.TestTool(window, WaylandTabletTool.TypeEraser);
            eraser.ProximityIn(3, surface);
            eraser.Down(4);
            eraser.Frame();
            eraser.ProximityOut();
            eraser.Frame();
            Equal("Enter,Down,Up,Leave", string.Join(",", client.Pens.Select(e => e.Kind)));
            True(client.Pens.All(e => e.Eraser) && client.Pens[1].Pressure == 0.5, "the eraser");
            window.Dispose();
            loop.Dispose();
        });
    }

    [Test]
    public void Compositor_WindowVideoPlayback_KeepsTheDisplayAwake()
    {
        if (CreatePlatform() is not { } platform)
        {
            return;
        }

        bool offered = WaylandTestHooks.HasGlobal(platform, "zwp_idle_inhibit_manager_v1");
        RunOnOwnThread(() =>
        {
            IDispatcherLoop loop = platform.CreateDispatcherLoop(new NullLoopClient());
            var client = new RecordingClient();
            IPlatformWindow window = platform.CreateWindow(new PlatformWindowOptions { Title = "video", Width = 200, Height = 120 }, client);
            Map(window, client, loop);
            try
            {
                platform.SetKeepDisplayAwake(true);
                Pump(loop, () => WaylandTestHooks.InhibitsIdle(window), 1000);
                Equal(offered, WaylandTestHooks.InhibitsIdle(window));
                if (!offered)
                {
                    Console.WriteLine("  (the compositor has no idle-inhibit, as Weston's headless backend: nothing is inhibited)");
                }
                else if (SwayTree() is { } tree)
                {
                    // Sway reports the application's inhibitor on the window.
                    True(tree.Contains("\"application\": \"enabled\""), "Sway sees the idle inhibitor");
                }

                // Hidden, the inhibitor goes; shown again, it comes back.
                window.Hide();
                Pump(loop, () => false, 100);
                False(WaylandTestHooks.InhibitsIdle(window), "a hidden window inhibits nothing");
                Map(window, client, loop);
                Pump(loop, () => WaylandTestHooks.InhibitsIdle(window), 1000);
                Equal(offered, WaylandTestHooks.InhibitsIdle(window));
            }
            finally
            {
                platform.SetKeepDisplayAwake(false);
            }

            Pump(loop, () => !WaylandTestHooks.InhibitsIdle(window), 1000);
            False(WaylandTestHooks.InhibitsIdle(window), "playback stopped: the inhibitor is gone");
            if (offered && SwayTree() is { } after)
            {
                False(after.Contains("\"application\": \"enabled\""), "Sway sees no idle inhibitor");
            }

            window.Dispose();
            loop.Dispose();
        });
    }

    private static void False(bool condition, string message = "expected false") => True(!condition, message);

    // Sway's tree (swaymsg -t get_tree) when SWAYSOCK names a running Sway, else null.
    private static string SwayTree()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SWAYSOCK")))
        {
            return null;
        }

        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("swaymsg", "-t get_tree") { RedirectStandardOutput = true, UseShellExecute = false });
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return process.ExitCode == 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    // The compositor's output as grim (wlr-screencopy) captures it, with the cursor or not; null without grim.
    private static Shot Screenshot(bool withCursor)
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfnt-wayland-{Environment.ProcessId}-{Guid.NewGuid():N}.png");
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("grim", (withCursor ? "-c " : string.Empty) + path) { UseShellExecute = false, RedirectStandardError = true });
            process.WaitForExit(10000);
            if (process.ExitCode != 0 || !File.Exists(path) || PngImage.Decode(File.ReadAllBytes(path)) is not (byte[] rgba, int width, int height))
            {
                Console.WriteLine("  (no screenshot: grim failed or wrote an image the test cannot read)");
                return null;
            }

            // WPFNT_WAYLAND_TEST_SHOTS: a folder that keeps the screenshots.
            if (Environment.GetEnvironmentVariable("WPFNT_WAYLAND_TEST_SHOTS") is { Length: > 0 } keep)
            {
                File.Copy(path, Path.Combine(keep, (withCursor ? "cursor-" : "drag-") + Path.GetFileName(path)), overwrite: true);
            }

            return new Shot(rgba, width);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Console.WriteLine("  (no screenshot: grim is not installed)");
            return null;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class Shot(byte[] rgba, int width)
    {
        // 0xRRGGBB.
        public uint Pixel(int x, int y)
        {
            int o = ((y * width) + x) * 4;
            return (uint)((rgba[o] << 16) | (rgba[o + 1] << 8) | rgba[o + 2]);
        }
    }

    private sealed class DragSource : IPlatformDragSource
    {
        public PlatformDragContinuation QueryContinueDrag(bool escapePressed, KeyModifiers modifiers, bool leftButton, bool middleButton, bool rightButton) =>
            PlatformDragContinuation.Continue;

        public bool GiveFeedback(PlatformDragEffects effect) => false;
    }

    // A cursor file of one 8x2 1-bit DIB image: white, black, black, white pixels, the last two under the AND mask.
    private static byte[] MonoCursor()
    {
        const int dibSize = 40 + 8 + (2 * 4) + (2 * 4);
        byte[] data = new byte[6 + 16 + dibSize];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 2);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 1);
        data[6] = 8;
        data[7] = 2;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(14), dibSize);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(18), 22);
        Span<byte> dib = data.AsSpan(22);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dib, 40);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dib[4..], 8);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(dib[8..], 4);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(dib[12..], 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(dib[14..], 1);
        dib[40 + 4] = dib[40 + 5] = dib[40 + 6] = 0xFF; // palette: 0 black, 1 white
        for (int row = 0; row < 2; row++)
        {
            dib[48 + (row * 4)] = 0b1001_0000; // XOR: white, black, black, white
            dib[56 + (row * 4)] = 0b0011_0000; // AND: the third and fourth pixels
        }

        return data;
    }

    // An icon file (ICONDIR type 2) holding one PNG image.
    private static byte[] IconFile(byte[] png, int width, int height, int hotX, int hotY)
    {
        byte[] data = new byte[6 + 16 + png.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 2);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 1);
        data[6] = (byte)width;
        data[7] = (byte)height;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)hotX);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)hotY);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(14), png.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(18), 22);
        png.CopyTo(data, 22);
        return data;
    }

    private static byte[] SolidFrame(int w, int h, byte b, byte g, byte r)
    {
        byte[] frame = new byte[w * h * 4];
        for (int i = 0; i < frame.Length; i += 4)
        {
            frame[i] = b;
            frame[i + 1] = g;
            frame[i + 2] = r;
            frame[i + 3] = 0xFF;
        }

        return frame;
    }

    private static bool LibraryLoads(string name) => OperatingSystem.IsLinux() && System.Runtime.InteropServices.NativeLibrary.TryLoad(name, out _);

    private static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }

    private static WaylandPlatform s_platform;

    private static WaylandPlatform CreatePlatform()
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            Console.WriteLine("  (skipped: no Wayland compositor: WAYLAND_DISPLAY is not set)");
            return null;
        }

        try
        {
            return s_platform ??= new WaylandPlatform();
        }
        catch (PlatformNotSupportedException e)
        {
            Console.WriteLine("  (skipped: " + e.Message + ")");
            return null;
        }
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
            throw new InvalidOperationException("Wayland test failed: " + error.Message, error);
        }
    }

    private static void Pump(IDispatcherLoop loop, Func<bool> done, int milliseconds = 3000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds && !done())
        {
            loop.SetTimer(20);
            loop.RunOnce();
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
        public readonly List<bool> Activations = new();
        public readonly List<PointerEvent> Pointer = new();
        public readonly List<KeyEvent> Keys = new();
        public readonly List<string> Text = new();

        public void OnResized(PixelSize size, double scale) => Resizes++;

        public void OnMoved(PixelPoint position)
        {
        }

        public void OnExposed() => Exposed++;

        public void OnActivated(bool active) => Activations.Add(active);

        public bool OnCloseRequested() => true;

        public void OnClosed() => Closed = true;

        public void OnPointer(in PointerEvent e) => Pointer.Add(e);

        public void OnKey(in KeyEvent e) => Keys.Add(e);

        public void OnTextInput(string text) => Text.Add(text);

        public readonly List<PenEvent> Pens = new();

        public void OnPen(in PenEvent e) => Pens.Add(e);
    }
}
