// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Tier 6 of the compatibility controls: <see cref="ToggleSwitch"/>, <see cref="NumericUpDown"/>,
/// <see cref="ColorPicker"/> and <see cref="ColorPickerButton"/>, <see cref="TransitioningContentControl"/>,
/// <see cref="PersonPicture"/>, <see cref="RatingControl"/>, and their looks (artifacts/snapshots/modern/Inputs/).
/// </summary>
public sealed class InputsTests : ModernTest
{
    private (Window Window, HeadlessWindow Headless) Show(FrameworkElement content, double width = 600, double height = 420, string theme = null)
    {
        var window = new Window { Width = width, Height = height, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = content };
        if (theme is not null && theme != "None")
        {
            window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
        }

        window.Show();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents();
        return (window, headless);
    }

    private void Close(Window window)
    {
        Mouse.Capture(null);
        window.Close();
        CloseWindows();
    }

    private static Point At(FrameworkElement e, Window window, double fx = 0.5, double fy = 0.5) =>
        e.TranslatePoint(new Point(e.ActualWidth * fx, e.ActualHeight * fy), window);

    private static void Click(HeadlessWindow headless, Point p)
    {
        headless.Click(p.X, p.Y);
        DoEvents();
    }

    private static void Press(HeadlessWindow headless, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        headless.Key(KeyInterop.VirtualKeyFromKey(key), modifiers);
        DoEvents();
    }

    private static AutomationPeer PeerOf(UIElement element) => UIElementAutomationPeer.CreatePeerForElement(element);

    private static T WithCulture<T>(string name, Func<T> run)
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(name);
        try
        {
            return run();
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static void WithReducedMotion(bool reduced, Action run)
    {
        bool? before = Motion.ReducedMotionOverride;
        Motion.ReducedMotionOverride = reduced;
        try
        {
            run();
        }
        finally
        {
            Motion.ReducedMotionOverride = before;
        }
    }

    // ---- ToggleSwitch ---------------------------------------------------------------------------------------------------

    [Test]
    public void ToggleSwitch_ClickKeysDragAndAutomation() => WithReducedMotion(true, () =>
    {
        var toggle = new ToggleSwitch { Header = "Wi-Fi", Margin = new Thickness(20) };
        int toggled = 0;
        toggle.Toggled += (s, e) => toggled++;
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { toggle } });
        try
        {
            Equal("Off", toggle.OffContent);
            Click(headless, At(toggle.Track, window));
            True(toggle.IsOn && toggled == 1, "a click turns it on");
            Near(1, (double)toggle.GetValue(ToggleSwitch.PhaseProperty), 0.01);

            // On: the track is filled with the accent (no white at the track's center).
            Point center = At(toggle.Track, window, 0.3, 0.5);
            Color c = PixelAt(headless, (int)center.X, (int)center.Y);
            True(c.B > c.R + 40, c.ToString());

            Press(headless, Key.Space);
            True(!toggle.IsOn && toggled == 2, "Space toggles");
            Press(headless, Key.Enter);
            True(toggle.IsOn, "Enter toggles");

            // A drag of the thumb to the off side turns it off; a short drag back keeps it where it lands.
            Point on = At(toggle.Track, window, 0.75, 0.5), off = At(toggle.Track, window, 0.1, 0.5);
            headless.Drag(on.X, on.Y, off.X - 10, off.Y);
            DoEvents();
            True(!toggle.IsOn, "dragged off");
            headless.Drag(off.X, off.Y, off.X + 4, off.Y);
            DoEvents();
            True(!toggle.IsOn, "a short drag stays off");

            // UI Automation: a button with the toggle pattern, named by the header.
            AutomationPeer peer = PeerOf(toggle);
            Equal(AutomationControlType.Button, peer.GetAutomationControlType());
            Equal("Wi-Fi", peer.GetName());
            var provider = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle);
            Equal(ToggleState.Off, provider.ToggleState);
            provider.Toggle();
            True(toggle.IsOn, "toggled by UI Automation");

            toggle.IsEnabled = false;
            DoEvents();
            Click(headless, At(toggle.Track, window));
            True(toggle.IsOn, "disabled: no change");
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void ToggleSwitch_ThumbSlides()
    {
        var toggle = new ToggleSwitch { Margin = new Thickness(20) };
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { toggle } });
        try
        {
            WithReducedMotion(false, () =>
            {
                toggle.IsOn = true;
                double right = (double)toggle.GetValue(ToggleSwitch.PhaseProperty);
                True(toggle.HasAnimatedProperties, "animated");
                for (int i = 0; i < 100 && toggle.HasAnimatedProperties; i++)
                {
                    DoEvents(10);
                }

                Near(1, (double)toggle.GetValue(ToggleSwitch.PhaseProperty), 0.001);
            });
        }
        finally
        {
            Close(window);
        }
    }

    // ---- NumericUpDown --------------------------------------------------------------------------------------------------

    [Test]
    public void NumericUpDown_StepsClampsParsesAndFormats() => WithCulture("en-US", () =>
    {
        var box = new NumericUpDown { Value = 5, Minimum = 0, Maximum = 10, Width = 200, Margin = new Thickness(20), Header = "Quantity" };
        var other = new TextBox { Width = 100 };
        var changes = new List<double>();
        box.ValueChanged += (s, e) => changes.Add(e.NewValue);
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { box, other } });
        try
        {
            Equal("5", box.TextBox.Text);
            Click(headless, At(box.SpinButtons.Up, window));
            Equal(6.0, box.Value);
            Click(headless, At(box.SpinButtons.Down, window));
            Click(headless, At(box.SpinButtons.Down, window));
            Equal(4.0, box.Value);

            box.TextBox.Focus();
            DoEvents();
            Press(headless, Key.Up);
            Equal(5.0, box.Value);
            Press(headless, Key.PageUp);
            Equal(10.0, box.Value);
            True(!box.SpinButtons.Up.IsEnabled && box.SpinButtons.Down.IsEnabled, "up disabled at the maximum");
            Press(headless, Key.PageDown);
            Press(headless, Key.PageDown);
            Equal(0.0, box.Value);

            Point p = At(box.TextBox, window);
            headless.Wheel(p.X, p.Y, 1);
            DoEvents();
            Equal(1.0, box.Value);

            // Typed text: taken on Enter, clamped; not a number: restored; Escape restores.
            box.TextBox.SelectAll();
            headless.Type("7.5");
            Press(headless, Key.Enter);
            Equal(7.5, box.Value);
            box.TextBox.SelectAll();
            headless.Type("42");
            Press(headless, Key.Enter);
            Equal(10.0, box.Value);
            Equal("10", box.TextBox.Text);
            box.TextBox.SelectAll();
            headless.Type("abc");
            Press(headless, Key.Enter);
            Equal(10.0, box.Value);
            Equal("10", box.TextBox.Text);
            box.TextBox.SelectAll();
            headless.Type("3");
            Press(headless, Key.Escape);
            Equal("10", box.TextBox.Text);
            box.TextBox.SelectAll();
            headless.Type("2");
            other.Focus(); // the focus leaves: the text is taken
            DoEvents();
            Equal(2.0, box.Value);

            // Empty: no value (NaN); a step starts from the range.
            box.TextBox.Focus();
            box.TextBox.SelectAll();
            Press(headless, Key.Delete);
            Press(headless, Key.Enter);
            True(double.IsNaN(box.Value), "empty is NaN");
            Press(headless, Key.Up);
            Equal(0.0, box.Value);

            // Formats.
            box.FormatString = "{0:N1} kg";
            box.Value = 3;
            Equal("3.0 kg", box.TextBox.Text);
            Equal(6.5, box.Parse("6.5 kg"));
            box.FormatString = "C";
            Equal(1234.5, box.Parse("$1,234.50"));
            box.FormatString = "P0";
            Equal(0.25, box.Parse("25%"));
            Equal(null, box.Parse("kg"));
            True(changes.Count > 8, changes.Count.ToString(CultureInfo.InvariantCulture));

            // UI Automation: a spinner with the range value pattern.
            AutomationPeer peer = PeerOf(box);
            Equal(AutomationControlType.Spinner, peer.GetAutomationControlType());
            Equal("Quantity", peer.GetName());
            var range = (IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue);
            Equal(10.0, range.Maximum);
            range.SetValue(8);
            Equal(8.0, box.Value);
            Throws<ArgumentOutOfRangeException>(() => range.SetValue(11));

            box.IsReadOnly = true;
            DoEvents();
            box.Step(1);
            Equal(8.0, box.Value);
            True(!box.SpinButtons.Up.IsEnabled, "read-only: no spin buttons");
            return 0;
        }
        finally
        {
            Close(window);
        }
    });

    /// <summary>A format that a double doesn't have ("D2", half-typed braces) shows the plain number, also while stepping and typing.</summary>
    [Test]
    public void NumericUpDown_FormatThatIsNone_ShowsThePlainNumber() => WithCulture("en-US", () =>
    {
        var box = new NumericUpDown { Value = 5, Maximum = 100, Width = 200, Margin = new Thickness(20) };
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { box } });
        try
        {
            foreach (string format in new[] { "D2", "{0:", "{1}", "{0:D2} pcs" })
            {
                box.FormatString = "N1";
                box.Value = 5;
                Equal("5.0", box.TextBox.Text);
                box.FormatString = format;
                Equal("5", box.TextBox.Text);

                box.TextBox.Focus();
                DoEvents();
                Press(headless, Key.Up);
                Equal(6.0, box.Value);
                Equal("6", box.TextBox.Text);
                box.TextBox.SelectAll();
                headless.Type("7.5");
                Press(headless, Key.Enter);
                Equal(7.5, box.Value);
                Equal("7.5", box.TextBox.Text);
            }

            box.FormatString = "{0:N1} pcs";
            Equal("7.5 pcs", box.TextBox.Text);
            return 0;
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void NumericUpDown_Placements()
    {
        foreach (string theme in new[] { "None", "iOS.Light" })
        {
            var inline = new NumericUpDown { Value = 1, Width = 220 };
            var compact = new NumericUpDown { Value = 1, Width = 220, SpinButtonPlacement = SpinButtonPlacement.Compact };
            var hidden = new NumericUpDown { Value = 1, Width = 220, SpinButtonPlacement = SpinButtonPlacement.Hidden };
            (Window window, HeadlessWindow _) = Show(new StackPanel { Margin = new Thickness(20), Children = { inline, compact, hidden } }, theme: theme);
            try
            {
                Point up = inline.SpinButtons.Up.TranslatePoint(default, inline), down = inline.SpinButtons.Down.TranslatePoint(default, inline);
                True(Math.Abs(up.Y - down.Y) < 1 && up.X != down.X, "inline: side by side");
                Point cu = compact.SpinButtons.Up.TranslatePoint(default, compact), cd = compact.SpinButtons.Down.TranslatePoint(default, compact);
                True(Math.Abs(cu.X - cd.X) < 1 && cd.Y > cu.Y, "compact: stacked");
                True(!hidden.SpinButtons.Up.IsVisible, "hidden");
                if (theme == "iOS.Light")
                {
                    True(down.X < up.X, "the iOS stepper: minus, then plus");
                }
            }
            finally
            {
                Close(window);
            }
        }
    }

    // ---- RatingControl --------------------------------------------------------------------------------------------------

    [Test]
    public void RatingControl_ClickClearKeysPlaceholderAutomation()
    {
        var rating = new RatingControl { Margin = new Thickness(20), PlaceholderValue = 2.5, Caption = "(12)" };
        var changes = new List<double>();
        rating.ValueChanged += (s, e) => changes.Add(e.NewValue);
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { rating } });
        try
        {
            Equal(-1.0, rating.Value);

            // The placeholder: two and a half stars filled (dimmed): ink in the first star's center, none in the fourth's.
            Point first = rating.TranslatePoint(rating.StarBounds(1).TopLeft + new Vector(10, 11), window);
            Point fourth = rating.TranslatePoint(rating.StarBounds(4).TopLeft + new Vector(10, 11), window);
            Color filled = PixelAt(headless, (int)first.X, (int)first.Y);
            Color empty = PixelAt(headless, (int)fourth.X, (int)fourth.Y);
            True(filled.R < 200 && empty.R > 240, filled + " " + empty);

            Point third = rating.TranslatePoint(rating.StarBounds(3).TopLeft + new Vector(10, 10), window);
            Click(headless, third);
            Equal(3.0, rating.Value);
            Click(headless, third);
            Equal(-1.0, rating.Value);
            Click(headless, third);

            Press(headless, Key.Right);
            Equal(4.0, rating.Value);
            Press(headless, Key.End);
            Equal(5.0, rating.Value);
            Press(headless, Key.Right);
            Equal(5.0, rating.Value);
            Press(headless, Key.Home);
            Equal(1.0, rating.Value);
            Press(headless, Key.Left);
            Equal(-1.0, rating.Value);
            Press(headless, Key.Up);
            Equal(1.0, rating.Value);
            Press(headless, Key.Delete);
            Equal(-1.0, rating.Value);

            rating.IsClearEnabled = false;
            rating.Value = 2;
            Click(headless, rating.TranslatePoint(rating.StarBounds(2).TopLeft + new Vector(10, 10), window));
            Equal(2.0, rating.Value);

            // Values above the maximum are clamped; negative ones are no value.
            rating.Value = 9;
            Equal(5.0, rating.Value);
            rating.Value = -3;
            Equal(-1.0, rating.Value);

            rating.IsReadOnly = true;
            rating.Value = 3.5;
            Click(headless, rating.TranslatePoint(rating.StarBounds(5).TopLeft + new Vector(10, 10), window));
            Equal(3.5, rating.Value);
            True(!rating.Focusable, "read-only: not a tab stop");

            AutomationPeer peer = PeerOf(rating);
            Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
            var range = (IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue);
            Equal(3.5, range.Value);
            Equal(5.0, range.Maximum);
            True(range.IsReadOnly, "read-only");
            rating.IsReadOnly = false;
            range.SetValue(4);
            Equal(4.0, rating.Value);
            Equal("4 of 5", peer.GetItemStatus());
            True(changes.Count >= 10, changes.Count.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            Close(window);
        }
    }

    // ---- PersonPicture --------------------------------------------------------------------------------------------------

    [Test]
    public void PersonPicture_InitialsPictureBadgeAutomation()
    {
        Equal("AL", PersonPicture.InitialsOf("Ada Lovelace"));
        Equal("GH", PersonPicture.InitialsOf("Grace (Admiral) Hopper"));
        Equal("GH", PersonPicture.InitialsOf("Grace Brewster Murray Hopper"));
        Equal("C", PersonPicture.InitialsOf("cher"));
        Equal(null, PersonPicture.InitialsOf("  "));

        var initials = new PersonPicture { DisplayName = "Ada Lovelace", BadgeNumber = 120, Width = 64, Height = 64 };
        var glyph = new PersonPicture { Width = 64, Height = 64, Margin = new Thickness(8, 0, 0, 0) };
        var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255 }, 8);
        var picture = new PersonPicture { ProfilePicture = bitmap, Width = 64, Height = 64, Margin = new Thickness(8, 0, 0, 0), DisplayName = "Red" };
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20), Children = { initials, glyph, picture } });
        try
        {
            Equal("99+", initials.Badge);
            Equal("AL", initials.DisplayedInitials);
            initials.Initials = "x";
            Equal("x", initials.DisplayedInitials);

            // The picture fills the circle (red in the middle, nothing outside it at the corner).
            Point mid = At(picture, window), corner = At(picture, window, 0.04, 0.96);
            Color inside = PixelAt(headless, (int)mid.X, (int)mid.Y), outside = PixelAt(headless, (int)corner.X, (int)corner.Y);
            True(inside.R > 200 && inside.G < 60, inside.ToString());
            True(outside.R > 240 && outside.G > 240, outside.ToString());

            // The glyph: ink inside the circle's background.
            int ink = 0;
            for (int x = 0; x < 64; x++)
            {
                Point p = glyph.TranslatePoint(new Point(x, 30), window);
                Color c = PixelAt(headless, (int)p.X, (int)p.Y);
                ink += c.R < 120 ? 1 : 0;
            }

            True(ink > 2, ink.ToString(CultureInfo.InvariantCulture));

            AutomationPeer peer = PeerOf(initials);
            Equal(AutomationControlType.Image, peer.GetAutomationControlType());
            Equal("Ada Lovelace", peer.GetName());
            Equal("99+", peer.GetItemStatus());
            Equal("Person", PeerOf(glyph).GetName());
        }
        finally
        {
            Close(window);
        }
    }

    // ---- ColorPicker ----------------------------------------------------------------------------------------------------

    [Test]
    public void ColorPicker_ConversionsAndHex()
    {
        Equal(Color.FromRgb(255, 0, 0), ColorPicker.FromHsv(0, 1, 1));
        Equal(Color.FromRgb(0, 255, 255), ColorPicker.FromHsv(180, 1, 1));
        Equal(Color.FromRgb(128, 128, 128), ColorPicker.FromHsv(77, 0, 0.5));
        foreach (Color c in new[] { Colors.Orange, Colors.SteelBlue, Colors.Black, Colors.White, Color.FromRgb(12, 200, 90) })
        {
            (double h, double s, double v) = ColorPicker.ToHsv(c);
            Equal(c, ColorPicker.FromHsv(h, s, v));
        }

        Equal(Color.FromRgb(0xFF, 0x80, 0x00), ColorPicker.ParseHex("#FF8000"));
        Equal(Color.FromArgb(0x80, 0x11, 0x22, 0x33), ColorPicker.ParseHex("80112233"));
        Equal(Color.FromRgb(0xAA, 0xBB, 0xCC), ColorPicker.ParseHex("#abc"));
        Equal(null, ColorPicker.ParseHex("#12345"));
        Equal("#FF8000", ColorPicker.ToHex(Color.FromRgb(0xFF, 0x80, 0), false));
        Equal("#80FF8000", ColorPicker.ToHex(Color.FromArgb(0x80, 0xFF, 0x80, 0), true));
    }

    [Test]
    public void ColorPicker_SpectrumSlidersInputsAndAutomation()
    {
        var picker = new ColorPicker { Color = Colors.Red, Width = 320, Margin = new Thickness(16) };
        var changes = new List<ColorChangedEventArgs>();
        picker.ColorChanged += (s, e) => changes.Add(e);
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { picker } }, 400, 560);
        try
        {
            Equal("#FFFF0000", picker.HexBox.Text);
            Equal(255.0, picker.ChannelBoxes[0].Value);

            // The spectrum: the bottom is black, the left edge white; the hue stays.
            Click(headless, At(picker.Spectrum, window, 0.5, 0.97));
            Near(0.03, picker.Value, 0.02);
            Near(0, picker.Hue, 0.01);
            Click(headless, At(picker.Spectrum, window, 0.98, 0.02));
            True(picker.Color.R > 240 && picker.Color.G < 16 && picker.Color.B < 16, picker.Color.ToString());

            // The hue slider: the middle is cyan.
            Click(headless, At(picker.HueSlider, window, 0.5, 0.5));
            Near(180, picker.Hue, 3);
            True(picker.Color.R < 20 && picker.Color.G > 230 && picker.Color.B > 230, picker.Color.ToString());

            // Keys.
            picker.HueSlider.Focus();
            Press(headless, Key.Home);
            Near(0, picker.Hue, 0.001);
            Press(headless, Key.Right, KeyModifiers.Shift);
            Near(10, picker.Hue, 0.01);
            picker.Spectrum.Focus();
            double brightness = picker.Value;
            Press(headless, Key.Down);
            Near(brightness - 0.01, picker.Value, 0.001);

            // Opacity.
            Click(headless, At(picker.AlphaSlider, window, 0.5, 0.5));
            True(Math.Abs(picker.Color.A - 128) < 8, picker.Color.A.ToString(CultureInfo.InvariantCulture));
            Near(50, picker.ChannelBoxes[3].Value, 3);

            // The hex box.
            picker.HexBox.Focus();
            picker.HexBox.SelectAll();
            headless.Type("#3366CC");
            Press(headless, Key.Enter);
            Equal(Color.FromRgb(0x33, 0x66, 0xCC), picker.Color);
            picker.HexBox.SelectAll();
            headless.Type("nonsense");
            Press(headless, Key.Enter);
            Equal("#FF3366CC", picker.HexBox.Text);

            // Channel boxes: RGB, then HSV.
            picker.ChannelBoxes[0].Value = 0x99;
            Equal(Color.FromRgb(0x99, 0x66, 0xCC), picker.Color);
            picker.ColorRepresentation = ColorRepresentation.Hsv;
            DoEvents();
            Equal("Hue", picker.ChannelBoxes[0].Header);
            picker.ChannelBoxes[0].Value = 120;
            picker.ChannelBoxes[1].Value = 100;
            picker.ChannelBoxes[2].Value = 100;
            Equal(Color.FromRgb(0, 255, 0), picker.Color);

            // A gray keeps the hue.
            picker.Color = Color.FromRgb(90, 90, 90);
            Near(120, picker.Hue, 0.01);

            // Without alpha: opaque, no opacity slider or box.
            picker.Color = Color.FromArgb(0x40, 1, 2, 3);
            picker.IsAlphaEnabled = false;
            DoEvents();
            Equal((byte)255, picker.Color.A);
            True(!picker.AlphaSlider.IsVisible && !picker.ChannelBoxes[3].IsVisible, "no opacity");
            Equal("#010203", picker.HexBox.Text);
            True(changes.Count > 8 && changes[^1].NewColor == picker.Color, changes.Count.ToString(CultureInfo.InvariantCulture));

            // UI Automation: a group with a hex value; the sliders are sliders.
            AutomationPeer peer = PeerOf(picker);
            Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            var value = (IValueProvider)peer.GetPattern(PatternInterface.Value);
            Equal("#010203", value.Value);
            value.SetValue("#FFFFFF");
            Equal(Colors.White, picker.Color);
            AutomationPeer hue = PeerOf(picker.HueSlider);
            Equal(AutomationControlType.Slider, hue.GetAutomationControlType());
            Equal("Hue", hue.GetName());
            ((IRangeValueProvider)hue.GetPattern(PatternInterface.RangeValue)).SetValue(240);
            Near(240, picker.Hue, 0.01);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void ColorPickerButton_OpensItsPickerInAFlyout()
    {
        // Each button's flyout opens once: reopening a popup fails on the Windows test host (WpfNtCoreTests.Popup_Reopens).
        var button = new ColorPickerButton { Color = Colors.Orange, Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left };
        var second = new ColorPickerButton { Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left };
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { button, second } }, 600, 640);
        try
        {
            Click(headless, At(button, window));
            True(button.Flyout.IsOpen && button.Picker.IsLoaded, "open");
            Equal(Colors.Orange, button.Picker.Color);
            button.Picker.Color = Colors.Teal;
            Equal(Colors.Teal, button.Color);
            button.Flyout.Hide();
            DoEvents();

            AutomationPeer peer = PeerOf(button);
            Equal(AutomationControlType.Button, peer.GetAutomationControlType());
            Equal("#008080", ((IValueProvider)peer.GetPattern(PatternInterface.Value)).Value);
            ((IInvokeProvider)PeerOf(second).GetPattern(PatternInterface.Invoke)).Invoke();
            DoEvents();
            True(second.Flyout.IsOpen, "opened by UI Automation");
            second.Flyout.Hide();
        }
        finally
        {
            Close(window);
        }
    }

    // ---- TransitioningContentControl ------------------------------------------------------------------------------------

    [Test]
    public void TransitioningContentControl_AnimatesChanges()
    {
        var host = new TransitioningContentControl { Content = "First", Width = 300, Height = 120 };
        int completed = 0;
        host.TransitionCompleted += (s, e) => completed++;
        (Window window, HeadlessWindow _) = Show(new StackPanel { Margin = new Thickness(20), Children = { host } });
        try
        {
            WithReducedMotion(false, () =>
            {
                foreach (ContentTransition transition in new[] { ContentTransition.CrossFade, ContentTransition.SlideLeft, ContentTransition.Fade })
                {
                    host.Transition = transition;
                    int before = completed;
                    host.Content = new Border { Background = Brushes.SteelBlue, Child = new TextBlock { Text = transition.ToString() } };
                    True(host.IsTransitioning, transition + ": transitioning");
                    True(host.PreviousPresenter.Visibility == Visibility.Visible && host.PreviousPresenter.Content is not null, transition + ": the old content stays");
                    if (transition == ContentTransition.SlideLeft)
                    {
                        True(host.ClipToBounds, "clipped while sliding");
                    }

                    for (int i = 0; i < 200 && completed == before; i++)
                    {
                        DoEvents(10);
                    }

                    Equal(before + 1, completed);
                    True(!host.IsTransitioning && host.PreviousPresenter.Content is null && host.PreviousPresenter.Visibility == Visibility.Collapsed, transition + ": done");
                    Near(1, host.CurrentPresenter.Opacity, 0.001);
                    True(!host.ClipToBounds, "not clipped after");
                }

                // A change during a transition: the last content wins, one completion for it.
                host.Transition = ContentTransition.CrossFade;
                int start = completed;
                host.Content = "A";
                host.Content = "B";
                for (int i = 0; i < 200 && host.IsTransitioning; i++)
                {
                    DoEvents(10);
                }

                Equal("B", host.CurrentPresenter.Content);
                Equal(start + 1, completed);
            });

            WithReducedMotion(true, () =>
            {
                int before = completed;
                host.Content = "Reduced";
                True(!host.IsTransitioning && completed == before + 1, "reduced motion: at once");
            });

            host.Transition = ContentTransition.None;
            host.Content = "None";
            True(!host.IsTransitioning, "no transition");
            Equal(AutomationControlType.Pane, PeerOf(host).GetAutomationControlType());
        }
        finally
        {
            Close(window);
        }
    }

    // ---- Looks ----------------------------------------------------------------------------------------------------------

    [Test]
    public void Snapshots_InEveryTheme() => WithReducedMotion(true, () =>
    {
        foreach (string theme in new[] { "None", "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark" })
        {
            var left = new StackPanel { Width = 300 };
            left.Children.Add(new ToggleSwitch { Header = "Notifications", IsOn = true, Margin = new Thickness(0, 0, 0, 12) });
            left.Children.Add(new ToggleSwitch { Header = "Location", Margin = new Thickness(0, 0, 0, 12) });
            left.Children.Add(new NumericUpDown { Header = "Quantity", Value = 3, Minimum = 0, Maximum = 10, Margin = new Thickness(0, 0, 0, 12) });
            left.Children.Add(new NumericUpDown { Header = "Price", Value = 12.5, FormatString = "C", Increment = 0.5, SpinButtonPlacement = SpinButtonPlacement.Compact, Margin = new Thickness(0, 0, 0, 12) });
            left.Children.Add(new RatingControl { Value = 4, Margin = new Thickness(0, 0, 0, 8) });
            left.Children.Add(new RatingControl { PlaceholderValue = 3.5, Caption = "(128)", Margin = new Thickness(0, 0, 0, 12) });
            var people = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            people.Children.Add(new PersonPicture { DisplayName = "Ada Lovelace", Width = 56, Height = 56, BadgeNumber = 3 });
            people.Children.Add(new PersonPicture { Width = 56, Height = 56, Margin = new Thickness(12, 0, 0, 0) });
            people.Children.Add(new PersonPicture { IsGroup = true, Width = 56, Height = 56, Margin = new Thickness(12, 0, 0, 0) });
            left.Children.Add(people);
            left.Children.Add(new ColorPickerButton { Color = Colors.SteelBlue, HorizontalAlignment = HorizontalAlignment.Left });
            var picker = new ColorPicker { Color = Color.FromRgb(0x2E, 0x86, 0xC1), Width = 320, Margin = new Thickness(24, 0, 0, 0) };
            var root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16), Children = { left, picker } };
            (Window window, HeadlessWindow headless) = Show(root, 720, 560, theme);
            try
            {
                Snapshot(headless, "Inputs", theme);
            }
            finally
            {
                Close(window);
            }
        }
    });
}
