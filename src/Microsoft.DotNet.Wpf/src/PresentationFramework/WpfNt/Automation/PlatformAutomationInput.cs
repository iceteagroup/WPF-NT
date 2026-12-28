// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using MS.Internal.WpfNt.Hosting;
using InputState = global::WpfNt.Platform.Input.InputState;
using IPlatformWindowClient = global::WpfNt.Platform.Windowing.IPlatformWindowClient;
using KeyEvent = global::WpfNt.Platform.Windowing.KeyEvent;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;
using PointerEvent = global::WpfNt.Platform.Windowing.PointerEvent;
using PointerEventKind = global::WpfNt.Platform.Windowing.PointerEventKind;
using SimulatedInput = global::WpfNt.Platform.Input.SimulatedInput;

namespace MS.Internal.WpfNt.Automation
{
    /// <summary>
    /// Real input for automation (the controls' click and type actions, the MCP agent, scripts): mouse and keyboard input delivered through <see cref="IPlatformWindowClient"/>: the path real input takes from
    /// every backend (Windows, X11, macOS, SDL, Android, iOS, the browser, headless), so it behaves the same everywhere,
    /// needs no focus and no visible screen. What it holds (keys, buttons, the pointer) is also kept in
    /// <see cref="InputState"/>'s simulated overlay, which <c>Keyboard.Modifiers</c> and <c>Mouse</c> report while it
    /// holds. On the UI thread.
    /// </summary>
    internal static class PlatformAutomationInput
    {
        /// <summary>A point on a window: the window and the location in its client area (logical units).</summary>
        internal readonly record struct WindowPoint(PlatformPresentationSource Source, Point Location)
        {
            /// <summary>The point in device pixels of the client area: what the window's client takes.</summary>
            public Point Device => new(Location.X * PlatformAutomation.ScaleOf(Source), Location.Y * PlatformAutomation.ScaleOf(Source));

            /// <summary>The point on the screen, device pixels.</summary>
            public (int X, int Y) ScreenDevice => ((int)Math.Round(Source.ScreenOrigin.X + Device.X), (int)Math.Round(Source.ScreenOrigin.Y + Device.Y));

            /// <summary>The point on the screen, logical units of the window's scale.</summary>
            public Point Screen => new((Source.ScreenOrigin.X / PlatformAutomation.ScaleOf(Source)) + Location.X, (Source.ScreenOrigin.Y / PlatformAutomation.ScaleOf(Source)) + Location.Y);
        }

        private static readonly HashSet<int> s_heldKeys = [];
        private static readonly HashSet<PointerButton> s_heldButtons = [];
        private static WindowPoint? s_lastPoint;

        /// <summary>
        /// Where on its window a point of a target is: coordinates of the element (logical units; a negative value
        /// counts from the right or bottom edge; none: the middle).
        /// </summary>
        internal static WindowPoint At(DependencyObject target, double? x = null, double? y = null)
        {
            if (target is UIElement { IsVisible: false })
            {
                throw new AutomationException($"{target.GetType().Name} '{(target as FrameworkElement)?.Name}' is not visible");
            }

            if (PlatformAutomation.ClientBounds(target, out PlatformPresentationSource? source) is not Rect area || source is null)
            {
                throw new AutomationException($"{target.GetType().Name} is not in a window that is shown");
            }

            double px = x is null ? area.X + (area.Width / 2) : x >= 0 ? area.X + x.Value : area.Right + x.Value;
            double py = y is null ? area.Y + (area.Height / 2) : y >= 0 ? area.Y + y.Value : area.Bottom + y.Value;
            return new WindowPoint(source, new Point(px, py));
        }

        /// <summary>A point of the screen (logical units): the window that is there (popups and dialogs first).</summary>
        internal static WindowPoint AtScreen(Point screen)
        {
            List<PlatformPresentationSource> sources = PlatformAutomation.Sources();
            foreach (bool popups in new[] { true, false })
            {
                for (int i = sources.Count - 1; i >= 0; i--)
                {
                    PlatformPresentationSource source = sources[i];
                    if (source.IsPopup != popups || (source.RootVisual is { } root && PlatformAutomation.WindowKind(root) == "tooltip"))
                    {
                        continue;
                    }

                    double scale = PlatformAutomation.ScaleOf(source);
                    var location = new Point(screen.X - (source.ScreenOrigin.X / scale), screen.Y - (source.ScreenOrigin.Y / scale));
                    Size size = source.ClientSize;
                    if (location.X >= 0 && location.Y >= 0 && location.X < size.Width && location.Y < size.Height)
                    {
                        return new WindowPoint(source, location);
                    }
                }
            }

            throw new AutomationException($"no window is at {screen.X}, {screen.Y}");
        }

        /// <summary>A point of the active window's client area.</summary>
        internal static WindowPoint AtActiveWindow(double x, double y) => new(ActiveSource(), new Point(x, y));

        /// <summary>The window keyboard input goes to: the active one, else the modal one, else the one shown last.</summary>
        internal static PlatformPresentationSource ActiveSource()
        {
            List<PlatformPresentationSource> sources = [.. PlatformAutomation.Sources().Where(s => !s.IsPopup)];
            return sources.LastOrDefault(s => s.RootVisual is Window { IsActive: true } && s.IsInputEnabled)
                ?? (PlatformAutomation.ModalWindow() is { } modal ? PlatformAutomation.SourceOf(modal) : null)
                ?? sources.LastOrDefault(s => s.IsInputEnabled)
                ?? sources.LastOrDefault()
                ?? throw new AutomationException("no window is shown");
        }

        private static int Now => Environment.TickCount;

        // ---------------------------------------------------------------------------------------------------------
        // Mouse
        // ---------------------------------------------------------------------------------------------------------

        private static KeyModifiers Modifiers()
            => (InputState.IsDown(0x12) ? KeyModifiers.Alt : KeyModifiers.None)
                | (InputState.IsDown(0x11) ? KeyModifiers.Control : KeyModifiers.None)
                | (InputState.IsDown(0x10) ? KeyModifiers.Shift : KeyModifiers.None);

        private static void Pointer(WindowPoint point, PointerEventKind kind, PointerButton button, int clicks, double wheelX = 0, double wheelY = 0)
        {
            if (point.Source.IsDisposed)
            {
                return;
            }

            (int sx, int sy) = point.ScreenDevice;
            InputState.SetSimulatedCursor(sx, sy);
            Point device = point.Device;
            ((IPlatformWindowClient)point.Source).OnPointer(new PointerEvent(kind, device.X, device.Y, button, clicks, wheelX, wheelY, Modifiers(), Now));
        }

        internal static void Move(WindowPoint point)
        {
            // Leaving the window the pointer was over, as the platform reports it.
            if (s_lastPoint is { } last && last.Source != point.Source && !last.Source.IsDisposed && s_heldButtons.Count == 0)
            {
                Point device = last.Device;
                ((IPlatformWindowClient)last.Source).OnPointer(new PointerEvent(PointerEventKind.Leave, device.X, device.Y, PointerButton.None, 0, 0, 0, Modifiers(), Now));
            }

            s_lastPoint = point;
            Pointer(point, PointerEventKind.Move, PointerButton.None, 0);
        }

        internal static void Down(WindowPoint point, PointerButton button, int clicks = 1)
        {
            Move(point);
            s_heldButtons.Add(button);
            InputState.SetSimulatedKey(VirtualKey(button), true);
            Pointer(point, PointerEventKind.ButtonDown, button, clicks);
        }

        internal static void Up(WindowPoint point, PointerButton button)
        {
            if (!point.Source.IsDisposed)
            {
                Move(point);
            }

            s_heldButtons.Remove(button);
            InputState.SetSimulatedKey(VirtualKey(button), false);
            Pointer(point, PointerEventKind.ButtonUp, button, 1);
        }

        internal static void Click(WindowPoint point, PointerButton button = PointerButton.Left)
        {
            Down(point, button);
            Up(point, button);
        }

        internal static void DoubleClick(WindowPoint point, PointerButton button = PointerButton.Left)
        {
            Click(point, button);
            if (point.Source.IsDisposed)
            {
                return;
            }

            Down(point, button, 2);
            Up(point, button);
        }

        /// <summary>The wheel: 120 is one notch (up), as Win32's WHEEL_DELTA.</summary>
        internal static void Wheel(WindowPoint point, int deltaY, int deltaX)
        {
            Move(point);
            Pointer(point, PointerEventKind.Wheel, PointerButton.None, 0, deltaX / 120.0, deltaY / 120.0);
        }

        /// <summary>
        /// A drag: a press, moves on the way, a release (in the window where it started, as with a capture). A
        /// <c>DragDrop.DoDragDrop</c> that it starts gets the rest of it and has ended when this returns.
        /// </summary>
        internal static void Drag(WindowPoint from, Point toScreen, PointerButton button, int steps)
        {
            steps = Math.Clamp(steps, 1, 200);
            SimulatedInput.Send(Events());

            IEnumerable<Action> Events()
            {
                yield return () => Down(from, button);
                Point start = from.Screen;
                double scale = PlatformAutomation.ScaleOf(from.Source);
                for (int i = 1; i <= steps; i++)
                {
                    var screen = new Point(start.X + ((toScreen.X - start.X) * i / steps), start.Y + ((toScreen.Y - start.Y) * i / steps));
                    yield return () => Move(new WindowPoint(from.Source, new Point(screen.X - (from.Source.ScreenOrigin.X / scale), screen.Y - (from.Source.ScreenOrigin.Y / scale))));
                }

                yield return () => Up(new WindowPoint(from.Source, new Point(toScreen.X - (from.Source.ScreenOrigin.X / scale), toScreen.Y - (from.Source.ScreenOrigin.Y / scale))), button);
            }
        }

        internal static PointerButton Button(string? name) => (name ?? "left").ToLowerInvariant() switch
        {
            "left" => PointerButton.Left,
            "right" => PointerButton.Right,
            "middle" => PointerButton.Middle,
            "x1" => PointerButton.XButton1,
            "x2" => PointerButton.XButton2,
            _ => throw new AutomationException($"unknown button '{name}' (left, right, middle, x1, x2)"),
        };

        private static int VirtualKey(PointerButton button) => button switch
        {
            PointerButton.Left => 0x01,
            PointerButton.Right => 0x02,
            PointerButton.Middle => 0x04,
            PointerButton.XButton1 => 0x05,
            PointerButton.XButton2 => 0x06,
            _ => 0,
        };

        /// <summary>Holds modifier keys while <paramref name="action"/> runs (a Control+click), as simulated input.</summary>
        internal static void WithModifiers(ModifierKeys modifiers, Action action)
        {
            int[] keys = [.. ModifierKeysOf(modifiers).Where(k => !InputState.IsDown(k))];
            foreach (int key in keys)
            {
                InputState.SetSimulatedKey(key, true);
            }

            try
            {
                action();
            }
            finally
            {
                foreach (int key in keys)
                {
                    InputState.SetSimulatedKey(key, false);
                }
            }
        }

        private static IEnumerable<int> ModifierKeysOf(ModifierKeys modifiers)
        {
            if ((modifiers & ModifierKeys.Control) != 0)
            {
                yield return 0xA2;
            }

            if ((modifiers & ModifierKeys.Shift) != 0)
            {
                yield return 0xA0;
            }

            if ((modifiers & ModifierKeys.Alt) != 0)
            {
                yield return 0xA4;
            }

            if ((modifiers & ModifierKeys.Windows) != 0)
            {
                yield return 0x5B;
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Keyboard
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>A key stroke: the key and the modifiers held with it.</summary>
        internal readonly record struct Stroke(Key Key, ModifierKeys Modifiers)
        {
            public override string ToString()
                => (Modifiers == ModifierKeys.None ? "" : string.Join("+", ModifierNames(Modifiers)) + "+") + Key;

            private static IEnumerable<string> ModifierNames(ModifierKeys modifiers)
            {
                foreach (ModifierKeys one in new[] { ModifierKeys.Control, ModifierKeys.Shift, ModifierKeys.Alt, ModifierKeys.Windows })
                {
                    if ((modifiers & one) != 0)
                    {
                        yield return one.ToString();
                    }
                }
            }
        }

        /// <summary>
        /// Keys by the names of <see cref="Key"/>, with modifiers joined by '+': "Control+S", "Enter", "a", "1", "F4",
        /// "Ctrl+Shift+Tab". A modifier alone is its key (Shift: LeftShift).
        /// </summary>
        internal static Stroke ParseKeys(string text)
        {
            ModifierKeys modifiers = ModifierKeys.None;
            Key key = Key.None;
            foreach (string raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                switch (raw.ToLowerInvariant())
                {
                    case "control" or "ctrl":
                        modifiers |= ModifierKeys.Control;
                        break;
                    case "shift":
                        modifiers |= ModifierKeys.Shift;
                        break;
                    case "alt" or "menu":
                        modifiers |= ModifierKeys.Alt;
                        break;
                    case "win" or "windows" or "meta" or "super":
                        modifiers |= ModifierKeys.Windows;
                        break;
                    default:
                        if (key != Key.None)
                        {
                            throw new AutomationException($"'{text}' names more than one key besides the modifiers");
                        }

                        key = KeyByName(raw);
                        break;
                }
            }

            if (key == Key.None)
            {
                // A modifier alone.
                key = (modifiers & ModifierKeys.Control) != 0 ? Key.LeftCtrl : (modifiers & ModifierKeys.Shift) != 0 ? Key.LeftShift
                    : (modifiers & ModifierKeys.Alt) != 0 ? Key.LeftAlt : (modifiers & ModifierKeys.Windows) != 0 ? Key.LWin : Key.None;
            }

            return key == Key.None ? throw new AutomationException($"no key in '{text}'") : new Stroke(key, modifiers);
        }

        private static Key KeyByName(string name)
        {
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if (char.IsAsciiLetter(c))
                {
                    return Key.A + (c - 'A');
                }

                if (char.IsAsciiDigit(c))
                {
                    return Key.D0 + (c - '0');
                }
            }

            string normalized = name.ToLowerInvariant() switch
            {
                "esc" => "Escape",
                "del" => "Delete",
                "ins" => "Insert",
                "pgup" => "PageUp",
                "pgdn" => "PageDown",
                "return" => "Enter",
                "backspace" => "Back",
                "win" => "LWin",
                _ => name,
            };
            return Enum.TryParse(normalized, ignoreCase: true, out Key key) && !int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                ? key
                : throw new AutomationException($"unknown key '{name}' (the names of System.Windows.Input.Key: Enter, Tab, F4, A, D1, Escape...)");
        }

        private static void SendKey(PlatformPresentationSource source, int virtualKey, bool down)
        {
            if (virtualKey == 0)
            {
                return;
            }

            InputState.SetSimulatedKey(virtualKey, down);
            if (down)
            {
                s_heldKeys.Add(virtualKey);
            }
            else
            {
                s_heldKeys.Remove(virtualKey);
            }

            if (!source.IsDisposed)
            {
                ((IPlatformWindowClient)source).OnKey(new KeyEvent(down, virtualKey, 0, false, Modifiers(), Now));
            }
        }

        /// <summary>A key down with its modifiers (and its text, for a character key without Control or Alt).</summary>
        internal static void KeyDown(PlatformPresentationSource source, Stroke stroke, string? text = null)
        {
            foreach (int modifier in ModifierKeysOf(stroke.Modifiers))
            {
                if (!InputState.IsDown(modifier))
                {
                    SendKey(source, modifier, true);
                }
            }

            SendKey(source, KeyInterop.VirtualKeyFromKey(stroke.Key), true);
            text ??= TextOf(stroke);
            if (text is not null && !source.IsDisposed)
            {
                ((IPlatformWindowClient)source).OnTextInput(text);
            }
        }

        internal static void KeyUp(PlatformPresentationSource source, Stroke stroke)
        {
            SendKey(source, KeyInterop.VirtualKeyFromKey(stroke.Key), false);
            foreach (int modifier in ModifierKeysOf(stroke.Modifiers).Reverse())
            {
                if (s_heldKeys.Contains(modifier))
                {
                    SendKey(source, modifier, false);
                }
            }
        }

        internal static void Press(PlatformPresentationSource source, Stroke stroke, string? text = null)
        {
            KeyDown(source, stroke, text);

            // A key that closed the window (Escape on a dialog, Alt+F4): its release goes to the window that has the keyboard now.
            KeyUp(source.IsDisposed ? ActiveSourceOrNull() ?? source : source, stroke);
        }

        private static PlatformPresentationSource? ActiveSourceOrNull()
        {
            try
            {
                return ActiveSource();
            }
            catch (AutomationException)
            {
                return null;
            }
        }

        /// <summary>Types text: a key down, the character and a key up for each character.</summary>
        internal static void Type(PlatformPresentationSource source, string text)
        {
            foreach (char c in text)
            {
                if (source.IsDisposed)
                {
                    return;
                }

                switch (c)
                {
                    case '\r':
                        continue;
                    case '\n':
                        Press(source, new Stroke(Key.Enter, ModifierKeys.None));
                        continue;
                    case '\t':
                        Press(source, new Stroke(Key.Tab, ModifierKeys.None));
                        continue;
                }

                Key key = char.IsAsciiLetter(c) ? Key.A + (char.ToUpperInvariant(c) - 'A') : char.IsAsciiDigit(c) ? Key.D0 + (c - '0') : c == ' ' ? Key.Space : Key.None;
                if (key == Key.None)
                {
                    // A character without a key of its own (punctuation, other scripts): its text alone, as an input method gives it.
                    ((IPlatformWindowClient)source).OnTextInput(c.ToString());
                    continue;
                }

                Press(source, new Stroke(key, char.IsAsciiLetterUpper(c) ? ModifierKeys.Shift : ModifierKeys.None), c.ToString());
            }
        }

        /// <summary>The text a key types, as a US keyboard layout gives it (letters, digits, space), or none.</summary>
        private static string? TextOf(Stroke stroke)
        {
            if ((stroke.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            {
                return null;
            }

            bool shift = (stroke.Modifiers & ModifierKeys.Shift) != 0;
            return stroke.Key switch
            {
                >= Key.A and <= Key.Z => ((char)((shift ? 'A' : 'a') + (stroke.Key - Key.A))).ToString(),
                >= Key.D0 and <= Key.D9 when !shift => ((char)('0' + (stroke.Key - Key.D0))).ToString(),
                >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (stroke.Key - Key.NumPad0))).ToString(),
                Key.Space => " ",
                _ => null,
            };
        }

        /// <summary>Releases the keys and buttons simulated input still holds (its client went away).</summary>
        internal static void ReleaseHeld()
        {
            if ((Application.Current?.Dispatcher ?? System.Windows.Threading.Dispatcher.FromThread(System.Threading.Thread.CurrentThread)) is not { } dispatcher)
            {
                InputState.ResetSimulated();
                return;
            }

            dispatcher.BeginInvoke(new Action(() =>
            {
                PlatformPresentationSource? source = ActiveSourceOrNull();
                foreach (int key in s_heldKeys.ToArray())
                {
                    if (source is not null)
                    {
                        SendKey(source, key, false);
                    }
                }

                foreach (PointerButton button in s_heldButtons.ToArray())
                {
                    if (s_lastPoint is { } point && !point.Source.IsDisposed)
                    {
                        Up(point, button);
                    }
                }

                s_heldKeys.Clear();
                s_heldButtons.Clear();
                InputState.ResetSimulated();
            }));
        }
    }
}
