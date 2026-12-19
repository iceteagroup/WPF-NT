// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using WpfNt.Platform;
using WpfNt.Platform.MacOS;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The native macOS backend (WpfNt.Platform.MacOS) and its NSAccessibility roles. Their pure logic runs on every OS:
/// hardware key codes, layouts and modifiers, mouse buttons, scroll deltas, drag operations, text filtering, marked-text
/// clauses, Cocoa and WPF NT screen coordinates, screens, settings conversions, pasteboard types, cursors, roles and
/// WindowChrome (style masks, caption presses, the double-click setting, the traffic lights' layout).
/// On macOS the platform starts (NSApplication), its screens and settings are read and WindowChrome is applied to real
/// NSWindows; shown windows, input, the pasteboard, drags, VoiceOver's tree and media run in
/// .github/workflows/wpfnt-macos.yml.
/// </summary>
public sealed class MacOSPlatformTests : ModernTest
{
    [Test]
    public void Keys_HardwareCodesBecomeVirtualKeys_LayoutLettersWin()
    {
        Equal('A', MacInput.ToVirtualKey(0x00, "a"));
        Equal('Q', MacInput.ToVirtualKey(0x00, "q")); // French layout: the A key types Q.
        Equal('A', MacInput.ToVirtualKey(0x00, "ф")); // Cyrillic: the US position.
        Equal('1', MacInput.ToVirtualKey(0x12, "&"));
        Equal(0x0D, MacInput.ToVirtualKey(0x24, "\r"));
        Equal(0x08, MacInput.ToVirtualKey(0x33, "\u007f"));
        Equal(0x2E, MacInput.ToVirtualKey(0x75, ""));
        Equal(0x25, MacInput.ToVirtualKey(0x7B, ""));
        Equal(0x26, MacInput.ToVirtualKey(0x7E, ""));
        Equal(0x70, MacInput.ToVirtualKey(0x7A, ""));
        Equal(0x7B, MacInput.ToVirtualKey(0x6F, ""));
        Equal(0x1B, MacInput.ToVirtualKey(0x35, "\u001b"));
        Equal(0x09, MacInput.ToVirtualKey(0x30, "\t"));
        Equal(0x20, MacInput.ToVirtualKey(0x31, " "));
        Equal(0xBE, MacInput.ToVirtualKey(0x2F, "."));

        // The keypad keeps its keys whatever it types.
        Equal(0x67, MacInput.ToVirtualKey(0x59, "7"));
        Equal(0x60, MacInput.ToVirtualKey(0x52, "0"));
        Equal(0x6B, MacInput.ToVirtualKey(0x45, "+"));
        True(MacInput.IsKeypad(0x4C) && !MacInput.IsKeypad(0x24), "keypad Enter is on the keypad");

        // Command is Control (Command+C copies); Option is Alt.
        Equal(MacInput.VK_LCONTROL, MacInput.ToVirtualKey(0x37, null));
        Equal(MacInput.VK_RCONTROL, MacInput.ToVirtualKey(0x36, null));
        Equal(MacInput.VK_LMENU, MacInput.ToVirtualKey(0x3A, null));
        Equal(0x1E, MacInput.ScanCode(0x00));
        Equal(0x1C, MacInput.ScanCode(0x24));
        Equal(0x48, MacInput.ScanCode(0x7E));
    }

    [Test]
    public void Modifiers_CommandAndControlAreControl_FlagsChangedTellsTheSide()
    {
        Equal(KeyModifiers.Control, MacInput.Modifiers(AppKit.NSEventModifierFlagCommand));
        Equal(KeyModifiers.Control, MacInput.Modifiers(AppKit.NSEventModifierFlagControl));
        Equal(KeyModifiers.Shift | KeyModifiers.Alt, MacInput.Modifiers(AppKit.NSEventModifierFlagShift | AppKit.NSEventModifierFlagOption));
        Equal(KeyModifiers.None, MacInput.Modifiers(AppKit.NSEventModifierFlagCapsLock | AppKit.NSEventModifierFlagFunction));
        True(MacInput.EntersText(AppKit.NSEventModifierFlagShift | AppKit.NSEventModifierFlagOption), "Option types text");
        True(!MacInput.EntersText(AppKit.NSEventModifierFlagCommand), "Command types no text");

        Equal((MacInput.VK_LSHIFT, true), MacInput.ModifierKey(0x38, AppKit.NSEventModifierFlagShift | AppKit.NX_DEVICELSHIFTKEYMASK));
        Equal((MacInput.VK_LSHIFT, false), MacInput.ModifierKey(0x38, AppKit.NSEventModifierFlagShift | AppKit.NX_DEVICERSHIFTKEYMASK));
        Equal((MacInput.VK_RCONTROL, true), MacInput.ModifierKey(0x36, AppKit.NSEventModifierFlagCommand | AppKit.NX_DEVICERCMDKEYMASK));
        Equal((MacInput.VK_LMENU, false), MacInput.ModifierKey(0x3A, 0));
        Equal((0x14, true), MacInput.ModifierKey(0x39, AppKit.NSEventModifierFlagCapsLock));
        Equal(null, MacInput.ModifierKey(0x00, 0));
        Equal((MacInput.VK_LCONTROL, true), MacInput.ModifierKey(0x37, AppKit.NSEventModifierFlagCommand)); // posted without device bits
        Equal((MacInput.VK_LCONTROL, false), MacInput.ModifierKey(0x37, 0));
    }

    [Test]
    public void Pointer_ButtonsWheelAndDragOperations()
    {
        Equal(PointerButton.Left, MacInput.Button(0));
        Equal(PointerButton.Right, MacInput.Button(1));
        Equal(PointerButton.Middle, MacInput.Button(2));
        Equal(PointerButton.XButton1, MacInput.Button(3));
        Equal(PointerButton.XButton2, MacInput.Button(4));
        Equal(PointerButton.None, MacInput.Button(9));
        Equal(0x02, MacInput.ButtonVirtualKey(PointerButton.Right));

        // A wheel notch is one line; precise deltas are points (48 per notch); AppKit's x grows to the left.
        Equal((0.0, 1.0), MacInput.WheelNotches(0, 1, precise: false));
        Equal((-1.0, 0.0), MacInput.WheelNotches(1, 0, precise: false));
        Equal((0.0, -0.5), MacInput.WheelNotches(0, -24, precise: true));

        Equal(PlatformDragEffects.Copy | PlatformDragEffects.Move, MacInput.Effects(AppKit.NSDragOperationCopy | AppKit.NSDragOperationGeneric));
        Equal(PlatformDragEffects.Link, MacInput.Effects(AppKit.NSDragOperationLink));
        Equal(AppKit.NSDragOperationCopy | AppKit.NSDragOperationMove | AppKit.NSDragOperationGeneric, MacInput.Operations(PlatformDragEffects.Copy | PlatformDragEffects.Move));
        Equal(AppKit.NSDragOperationCopy, MacInput.Operation(PlatformDragEffects.Copy, AppKit.NSDragOperationCopy | AppKit.NSDragOperationMove));
        Equal(AppKit.NSDragOperationGeneric, MacInput.Operation(PlatformDragEffects.Move, AppKit.NSDragOperationGeneric | AppKit.NSDragOperationCopy));
        Equal(AppKit.NSDragOperationNone, MacInput.Operation(PlatformDragEffects.Move, AppKit.NSDragOperationCopy));
        Equal(AppKit.NSDragOperationNone, MacInput.Operation(PlatformDragEffects.None, AppKit.NSDragOperationCopy));
    }

    [Test]
    public void Text_ControlAndFunctionKeyCharactersAreDropped_CompositionClauses()
    {
        Equal("a", MacInput.FilterText("a"));
        Equal("é", MacInput.FilterText("é"));
        Equal("日本", MacInput.FilterText("日本"));
        Equal<string>(null, MacInput.FilterText("\r"));
        Equal<string>(null, MacInput.FilterText(""));
        Equal("ab", MacInput.FilterText("a\tb"));
        Equal("\U0001F600", MacInput.FilterText("\U0001F600"));

        Equal(null, MacTextInput.ClausesFromUnderlines([(0, 3, 1)]));
        var clauses = MacTextInput.ClausesFromUnderlines([(0, 2, 2), (2, 3, 1)]);
        Equal(2, clauses.Count);
        Equal(new CompositionClause(0, 2, CompositionClauseKind.Target), clauses[0]);
        Equal(new CompositionClause(2, 3, CompositionClauseKind.Converted), clauses[1]);
    }

    [Test]
    public void Screens_CocoaCoordinatesBecomeTopLeftPixels()
    {
        // Primary 1440x900 points at scale 2 with the menu bar (25 points) and the Dock (60 points) out of its work
        // area; a 1920x1080 screen at scale 1 to the right, its top 100 points below the primary's.
        var frames = new List<(NSRect, NSRect, double)>
        {
            (new NSRect(0, 0, 1440, 900), new NSRect(0, 60, 1440, 815), 2.0),
            (new NSRect(1440, -280, 1920, 1080), new NSRect(1440, -280, 1920, 1055), 1.0),
        };
        IReadOnlyList<Screen> screens = MacScreens.Build(frames, out double primaryHeight);
        Equal(900.0, primaryHeight);
        Equal(new PixelRect(0, 0, 2880, 1800), screens[0].Bounds);
        Equal(new PixelRect(0, 50, 2880, 1630), screens[0].WorkArea);
        True(screens[0].IsPrimary && !screens[1].IsPrimary);
        Equal(new PixelRect(1440, 100, 1920, 1080), screens[1].Bounds);
        Equal(new PixelRect(1440, 125, 1920, 1055), screens[1].WorkArea);
        Equal(1.0, screens[1].Scale);

        NSRect rect = MacInput.FromTopLeft(120, 80, 560, 520, 900);
        Equal(120.0, rect.X);
        Equal(300.0, rect.Y);
        Equal(new PixelRect(240, 160, 1120, 1040), MacInput.ToPixels(rect, 900, 2));

        IReadOnlyList<Screen> none = MacScreens.Build([], out _);
        Equal(1, none.Count);
    }

    [Test]
    public void Settings_ConversionsFromAppKit()
    {
        Equal(9.75, MacSystemSettings.ToWpfPoints(13));
        Equal(8.25, MacSystemSettings.ToWpfPoints(11));
        Equal(0, MacSystemSettings.KeyboardDelayIndex(0.15));
        Equal(1, MacSystemSettings.KeyboardDelayIndex(0.5));
        Equal(3, MacSystemSettings.KeyboardDelayIndex(2));
        Equal(31, MacSystemSettings.KeyboardSpeedIndex(1.0 / 30));
        Equal(0, MacSystemSettings.KeyboardSpeedIndex(2));
        Equal(31, MacSystemSettings.KeyboardSpeedIndex(0));
    }

    [Test]
    public void Pasteboard_NamedFormatsHaveTypesOfTheirOwn_Cursors()
    {
        Equal("public.rtf", MacPasteboard.FormatType("Rich Text Format"));
        Equal("Rich Text Format", MacPasteboard.FormatName("public.rtf"));
        Equal("WpfNt.Probe.Custom", MacPasteboard.FormatType("WpfNt.Probe.Custom"));
        Equal("WpfNt.Probe.Custom", MacPasteboard.FormatName("WpfNt.Probe.Custom", ["WpfNt.Probe.Custom"]));
        string xaml = MacPasteboard.FormatType("Xaml");
        True(xaml.StartsWith(MacPasteboard.FormatPrefix, StringComparison.Ordinal), xaml);
        Equal("Xaml", MacPasteboard.FormatName(xaml));
        Equal("My format, v2", MacPasteboard.FormatName(MacPasteboard.FormatType("My format, v2")));
        True(MacPasteboard.FormatType("public.png").StartsWith(MacPasteboard.FormatPrefix, StringComparison.Ordinal), "a system type name is no named format's type");
        Equal<string>(null, MacPasteboard.FormatName("public.html"));
        True(MacPasteboard.IsApplicationType("com.example.Item"));
        True(!MacPasteboard.IsApplicationType("com.apple.traditional-mac-plain-text") && !MacPasteboard.IsApplicationType("dyn.ah62d4rv4gu8y"));
        True(!MacPasteboard.IsApplicationType("NeXT plain ascii pasteboard type"));

        Equal("IBeamCursor", MacCursors.Selectors(PlatformCursor.IBeam)[0]);
        Equal("pointingHandCursor", MacCursors.Selectors(PlatformCursor.Hand)[0]);
        Equal("crosshairCursor", MacCursors.Selectors(PlatformCursor.SizeNWSE)[^1]);
        Equal("arrowCursor", MacCursors.Selectors(PlatformCursor.Wait)[0]);
    }

    [Test]
    public void Accessibility_RolesOfControls()
    {
        static (string, string) Role(AutomationControlType type, NodeFeaturesHelper.Configure configure = null)
        {
            var node = new WpfNt.Accessibility.AccessibleNode(1, 0, new System.Windows.Automation.Peers.ButtonAutomationPeer(new Button()), new Button()) { ControlType = type };
            configure?.Invoke(node);
            return WpfNt.Accessibility.MacOS.MacRoles.Role(node);
        }

        Equal(("AXButton", (string)null), Role(AutomationControlType.Button));
        Equal(("AXCheckBox", (string)null), Role(AutomationControlType.CheckBox));
        Equal(("AXTextField", (string)null), Role(AutomationControlType.Edit));
        Equal(("AXTextArea", (string)null), Role(AutomationControlType.Edit, n => n.MultiLine = true));
        Equal(("AXTextField", "AXSecureTextField"), Role(AutomationControlType.Edit, n => n.Password = true));
        Equal(("AXStaticText", (string)null), Role(AutomationControlType.Text));
        Equal(("AXPopUpButton", (string)null), Role(AutomationControlType.ComboBox));
        Equal(("AXRadioButton", "AXTabButton"), Role(AutomationControlType.TabItem));
        Equal(("AXSlider", (string)null), Role(AutomationControlType.Slider));
        Equal(("AXMenuItem", (string)null), Role(AutomationControlType.MenuItem));
        Equal(("AXGroup", (string)null), Role(AutomationControlType.Pane));
    }

    [Test]
    public void WindowChrome_StyleMaskHitTestsAndDoubleClick()
    {
        const nuint Titled = AppKit.NSWindowStyleMaskTitled, Closable = AppKit.NSWindowStyleMaskClosable, Mini = AppKit.NSWindowStyleMaskMiniaturizable;
        const nuint Resizable = AppKit.NSWindowStyleMaskResizable, FullSize = MacWindowChrome.NSWindowStyleMaskFullSizeContentView;

        // Without chrome: the system's title bar (as before); popups are non-activating borderless panels.
        Equal(new MacWindowStyle(Titled | Closable | Mini | Resizable, false, false), MacWindowChrome.Style(false, true, false, true, false, false, true));
        Equal(new MacWindowStyle(Titled | Closable | Mini, false, false), MacWindowChrome.Style(false, true, false, false, false, false, true));
        Equal(new MacWindowStyle(Mini, false, false), MacWindowChrome.Style(false, false, false, true, false, false, true));
        Equal(new MacWindowStyle(AppKit.NSWindowStyleMaskNonactivatingPanel, false, false), MacWindowChrome.Style(true, false, false, false, false, true, true));

        // WindowChrome: a full-size content view under a transparent title bar; the traffic lights stay by default.
        MacWindowStyle chrome = MacWindowChrome.Style(false, true, false, true, false, true, true);
        Equal(new MacWindowStyle(Titled | Closable | Mini | Resizable | FullSize, true, false), chrome);
        True(chrome.Titled, "a chrome window keeps a (transparent) title bar: zoom, rounded corners and shadow are AppKit's");
        Equal(Titled | Closable | Mini | Resizable | AppKit.NSWindowStyleMaskUtilityWindow | FullSize, MacWindowChrome.Style(false, true, false, true, true, true, true).Mask);

        // ... hidden when the chrome does not use the system's caption buttons, or the window has no system frame.
        True(MacWindowChrome.Style(false, true, false, true, false, true, false).HideButtons, "UseAeroCaptionButtons=False hides them");
        MacWindowStyle none = MacWindowChrome.Style(false, false, false, true, false, true, true);
        True(none.Titled && none.HideButtons && none.TransparentTitlebar, "WindowStyle=None with WindowChrome: titled (resizable from the edges), buttons hidden");

        // A transparent window (AllowsTransparency) stays borderless: WPF's caption is dragged all the same.
        MacWindowStyle transparent = MacWindowChrome.Style(false, false, true, true, false, true, true);
        True(!transparent.Titled && !transparent.TransparentTitlebar, "a transparent window with chrome stays borderless");

        // The caption (and the top resize border, part of the title bar) drags; a double click follows the setting.
        Equal(MacChromePress.Drag, MacWindowChrome.Press(PlatformHitTest.Caption, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Drag, MacWindowChrome.Press(PlatformHitTest.Top, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Drag, MacWindowChrome.Press(PlatformHitTest.TopRight, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Zoom, MacWindowChrome.Press(PlatformHitTest.Caption, 2, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Ignore, MacWindowChrome.Press(PlatformHitTest.Caption, 2, MacCaptionDoubleClick.Zoom, false, true));
        Equal(MacChromePress.Minimize, MacWindowChrome.Press(PlatformHitTest.Caption, 2, MacCaptionDoubleClick.Minimize, true, true));
        Equal(MacChromePress.Ignore, MacWindowChrome.Press(PlatformHitTest.Caption, 2, MacCaptionDoubleClick.Minimize, true, false));
        Equal(MacChromePress.Ignore, MacWindowChrome.Press(PlatformHitTest.Caption, 2, MacCaptionDoubleClick.None, true, true));

        // WPF's own: client area, buttons in the caption, and the side and bottom resize borders (AppKit resizes from
        // the window's edge before WPF sees the press).
        Equal(MacChromePress.Wpf, MacWindowChrome.Press(PlatformHitTest.Client, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Wpf, MacWindowChrome.Press(PlatformHitTest.Client, 2, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Wpf, MacWindowChrome.Press(PlatformHitTest.MaximizeButton, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Wpf, MacWindowChrome.Press(PlatformHitTest.Left, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Wpf, MacWindowChrome.Press(PlatformHitTest.BottomRight, 1, MacCaptionDoubleClick.Zoom, true, true));
        Equal(MacChromePress.Wpf, MacWindowChrome.Press(PlatformHitTest.Nowhere, 1, MacCaptionDoubleClick.Zoom, true, true));

        // System Settings, Desktop & Dock: "Double-click a window's title bar to".
        Equal(MacCaptionDoubleClick.Zoom, MacWindowChrome.DoubleClickAction(null, null));
        Equal(MacCaptionDoubleClick.Zoom, MacWindowChrome.DoubleClickAction("Maximize", null));
        Equal(MacCaptionDoubleClick.Zoom, MacWindowChrome.DoubleClickAction("Fill", null));
        Equal(MacCaptionDoubleClick.Minimize, MacWindowChrome.DoubleClickAction("Minimize", null));
        Equal(MacCaptionDoubleClick.None, MacWindowChrome.DoubleClickAction("None", true));
        Equal(MacCaptionDoubleClick.Minimize, MacWindowChrome.DoubleClickAction(null, true));
        Equal(MacCaptionDoubleClick.Minimize, MacWindowChrome.DoubleClickAction("", true));
        Equal(MacCaptionDoubleClick.Zoom, MacWindowChrome.DoubleClickAction(null, false));

        // The traffic lights centered in a caption taller than the title bar; AppKit's place otherwise.
        Equal(new MacWindowButtonLayout(40, 13, 6), MacWindowChrome.ButtonLayout(28, 40, 14));
        Equal(new MacWindowButtonLayout(80, 33, 14), MacWindowChrome.ButtonLayout(28, 80, 14));
        Equal<MacWindowButtonLayout?>(null, MacWindowChrome.ButtonLayout(28, 28, 14));
        Equal<MacWindowButtonLayout?>(null, MacWindowChrome.ButtonLayout(28, 20, 14));
        Equal<MacWindowButtonLayout?>(null, MacWindowChrome.ButtonLayout(0, 40, 14));
    }

    [Test]
    public void WindowChrome_CaptionDragFollowsThePointerBelowTheMenuBar()
    {
        // Cocoa coordinates (bottom-left origin): a 460-point window at 40,268 on a 768-point screen, the menu bar's
        // bottom at 737. The window moves by exactly as much as the pointer, on both axes (run 44643712108 moved it
        // 80,0 for a drag of 80,-60 through the window server's drag).
        var start = new NSPoint(40, 268);
        var press = new NSPoint(290, 710);
        Equal(new NSPoint(120, 208), MacWindowChrome.DragOrigin(start, press, new NSPoint(370, 650), 460, 737));
        Equal(new NSPoint(150, 198), MacWindowChrome.DragOrigin(new NSPoint(60, 268), new NSPoint(210, 708), new NSPoint(300, 638), 460, 737));
        Equal(start, MacWindowChrome.DragOrigin(start, press, press, 460, 737));
        Equal(new NSPoint(-200, -100), MacWindowChrome.DragOrigin(start, press, new NSPoint(50, 342), 460, 737));

        // Dragged up: the top stops at the menu bar (737 - 460 = 277) but follows the pointer sideways.
        Equal(new NSPoint(90, 277), MacWindowChrome.DragOrigin(start, press, new NSPoint(340, 760), 460, 737));

        // A window placed higher than the menu bar does not jump down; off every screen, nothing limits it.
        Equal(new NSPoint(40, 300), MacWindowChrome.DragOrigin(new NSPoint(40, 300), press, new NSPoint(290, 760), 460, 737));
        Equal(new NSPoint(40, 318), MacWindowChrome.DragOrigin(start, press, new NSPoint(290, 760), 460, double.NaN));
    }

    [Test]
    [OnlyWhenSelected] // real NSWindows: hung after the headless tests in one process (CI run 44816650785); wpfnt-macos.yml runs it by name
    public void Platform_StartsOnMacOSOnly()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Throws<PlatformNotSupportedException>(() => new MacPlatform());
            return;
        }

        var platform = new MacPlatform();
        Equal("MacOS", platform.Name);
        IReadOnlyList<Screen> screens = platform.Screens.All;
        True(screens.Count > 0 && screens[0].IsPrimary && screens[0].Bounds.Width > 0, $"{screens.Count} screens");
        Console.WriteLine($"  screens: {string.Join("; ", screens)}");
        Console.WriteLine($"  settings: dark={platform.SystemSettings.PrefersDarkTheme} accent={platform.SystemSettings.AccentColor} double-click={platform.SystemSettings.DoubleClickTime} font={platform.SystemSettings.MessageFont}");
        True(platform.SystemSettings.DoubleClickTime is >= 100 and <= 5000);
        Console.WriteLine($"  title bar double click: {MacSystemSettings.CaptionDoubleClickAction()}");
        if (MacPlatform.IsMainThread)
        {
            ChromeWindows(platform);
        }
    }

    // WindowChrome on real NSWindows (not shown): full-size content view, transparent title bar, the traffic lights in
    // the caption or hidden, the client area kept, and the system's title bar back without chrome.
    private void ChromeWindows(MacPlatform platform)
    {
        static NSRect Frame(MacWindow w) => ObjC.SendRect(w.NSWindow, "frame");
        static nuint Mask(MacWindow w) => (nuint)ObjC.Send(w.NSWindow, "styleMask");
        static nint Button(MacWindow w, int kind) => ObjC.Send(w.NSWindow, "standardWindowButton:", (nint)kind);

        var client = new ChromeClient();
        var window = (MacWindow)platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.TopLevel, Title = "chrome", Width = 400, Height = 300, Position = (120, 120) }, client);
        PixelSize before = window.ClientSize;
        True(Frame(window).Height > 300, $"a title bar above the client area ({Frame(window)})");
        True(window.SetChrome(new PlatformWindowChrome { CaptionHeight = 40 }), "SetChrome");
        True((Mask(window) & MacWindowChrome.NSWindowStyleMaskFullSizeContentView) != 0, $"full-size content view (0x{Mask(window):X})");
        True(ObjC.SendBool(window.NSWindow, "titlebarAppearsTransparent"), "transparent title bar");
        Equal(1L, (long)ObjC.Send(window.NSWindow, "titleVisibility"));
        Equal(before, window.ClientSize);
        NSRect frame = Frame(window);
        True(Math.Abs(frame.Width - 400) < 0.5 && Math.Abs(frame.Height - 300) < 0.5, $"the client area is the whole window ({frame})");
        nint close = Button(window, 0);
        True(close != 0 && !ObjC.SendBool(close, "isHidden"), "the close button stays");
        NSRect inWindow = ObjC.SendRect(close, "convertRect:toView:", ObjC.SendRect(close, "bounds"), 0);
        double centerFromTop = frame.Height - (inWindow.Y + (inWindow.Height / 2));
        Console.WriteLine($"  chrome: close button {inWindow} in a {frame} window, center {centerFromTop:0.#} points from the top");
        True(centerFromTop > 17 && centerFromTop < 23, $"the close button is centered in the 40-point caption ({centerFromTop:0.#})");

        True(window.SetChrome(new PlatformWindowChrome { CaptionHeight = 40, UseSystemCaptionButtons = false }), "SetChrome without the system's buttons");
        True(ObjC.SendBool(Button(window, 0), "isHidden") && ObjC.SendBool(Button(window, 2), "isHidden"), "close and zoom hidden");

        True(window.SetChrome(null), "SetChrome(null)");
        True((Mask(window) & MacWindowChrome.NSWindowStyleMaskFullSizeContentView) == 0 && !ObjC.SendBool(window.NSWindow, "titlebarAppearsTransparent"), "the system's title bar is back");
        Equal(before, window.ClientSize);
        True(!ObjC.SendBool(Button(window, 0), "isHidden"), "the close button is shown again");
        window.Dispose();

        // WindowStyle=None: titled for the chrome, the traffic lights hidden; AllowsTransparency: stays borderless.
        var borderless = (MacWindow)platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.TopLevel, Title = "none", Width = 300, Height = 200, Decorated = false }, client);
        True((Mask(borderless) & AppKit.NSWindowStyleMaskTitled) == 0, "WindowStyle=None is borderless");
        borderless.SetChrome(new PlatformWindowChrome { CaptionHeight = 32 });
        True((Mask(borderless) & AppKit.NSWindowStyleMaskTitled) != 0 && ObjC.SendBool(Button(borderless, 0), "isHidden"), "titled, buttons hidden");
        Equal(new PixelSize((int)Math.Round(300 * borderless.Scale), (int)Math.Round(200 * borderless.Scale)), borderless.ClientSize);
        borderless.Dispose();

        var transparent = (MacWindow)platform.CreateWindow(new PlatformWindowOptions { Kind = PlatformWindowKind.TopLevel, Title = "transparent", Width = 300, Height = 200, Decorated = false, Transparent = true }, client);
        transparent.SetChrome(new PlatformWindowChrome { CaptionHeight = 32 });
        True((Mask(transparent) & AppKit.NSWindowStyleMaskTitled) == 0, "a transparent window stays borderless");
        transparent.Dispose();
    }

    private sealed class ChromeClient : IPlatformWindowClient
    {
        public void OnResized(PixelSize size, double scale)
        {
        }

        public void OnMoved(PixelPoint position)
        {
        }

        public void OnExposed()
        {
        }

        public void OnActivated(bool active)
        {
        }

        public bool OnCloseRequested() => true;

        public void OnClosed()
        {
        }

        public void OnPointer(in PointerEvent e)
        {
        }

        public void OnKey(in KeyEvent e)
        {
        }

        public void OnTextInput(string text)
        {
        }
    }
}

/// <summary>Configures an accessible node in role tests.</summary>
internal static class NodeFeaturesHelper
{
    internal delegate void Configure(WpfNt.Accessibility.AccessibleNode node);
}
