// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

public sealed class CommandPaletteTests : ModernTest
{
    private const int VK_K = 0x4B;
    private const int VK_ENTER = 0x0D;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_DOWN = 0x28;

    internal static CommandPalette Create()
    {
        var palette = new CommandPalette();
        palette.Commands.Add(new PaletteCommand { Text = "New project", Description = "Create an empty workspace", Category = "Projects", Shortcut = "Ctrl+N", Icon = "icon-new" });
        palette.Commands.Add(new PaletteCommand { Text = "Open recent", Description = "Reopen a recent project", Category = "Projects" });
        palette.Commands.Add(new PaletteCommand { Text = "Invite member", Description = "Send an invitation by email", Category = "Team", Keywords = "people user" });
        palette.Commands.Add(new PaletteCommand { Text = "Archive project", Category = "Projects", Enabled = false });
        palette.Commands.Add(new PaletteCommand { Text = "Toggle dark mode", Category = "Settings", Shortcut = "Ctrl+Shift+L" });
        return palette;
    }

    private (HeadlessWindow Window, TextBox Editor) PaletteHost(bool dark = false)
    {
        var editor = new TextBox { Width = 200, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10) };
        HeadlessWindow window = Host(new Grid { Children = { editor } }, 760, 520, dark);
        editor.Focus();
        DoEvents();
        return (window, editor);
    }

    private sealed class Counter : ICommand
    {
        public object Last;

        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter) => Last = parameter;
    }

    [Test]
    public void Defaults()
    {
        using var palette = new CommandPalette();
        Equal(Key.K, palette.Shortcut.Key);
        Equal(ModifierKeys.Control, palette.Shortcut.Modifiers);
        Equal(true, palette.ShowRecent);
        Equal(5, palette.MaxRecent);
        Equal(CommandFilterMode.Client, palette.FilterMode);
        Equal(0, palette.MinQueryLength);
        Equal(560, palette.Width);
        Equal(true, palette.Enabled);
        Equal(false, palette.IsOpen);
        Throws<ArgumentOutOfRangeException>(() => palette.Width = 100);
        Throws<ArgumentOutOfRangeException>(() => palette.MaxRecent = 101);
    }

    [Test]
    public void ShortcutOpensFiltersAndExecutesWithKeyboard()
    {
        (HeadlessWindow window, TextBox editor) = PaletteHost();
        using CommandPalette palette = Create();
        var command = new Counter();
        palette.Commands[2].Command = command;
        palette.Commands[2].CommandParameter = "invite";
        var events = new List<string>();
        palette.Opened += (s, e) => events.Add("opened");
        palette.Closed += (s, e) => events.Add("closed");
        palette.QueryChanged += (s, e) => events.Add("query:" + e.Query);
        palette.CommandExecuted += (s, e) => events.Add("executed:" + e.Command.Text + ":" + e.Query);

        window.Key(VK_K, KeyModifiers.Control);
        DoEvents();
        True(palette.IsOpen);
        True(palette.PopupControl is not null);
        True(palette.SearchBox.IsKeyboardFocused, "search focused");
        Equal("New project,Open recent,Archive project,Invite member,Toggle dark mode", string.Join(",", palette.VisibleRows.Select(r => r.Text)));
        Equal("PROJECTS,PROJECTS,PROJECTS,TEAM,SETTINGS", string.Join(",", palette.VisibleRows.Select(r => r.Group)));
        True(palette.VisibleRows[0].Selected);

        // Typing filters (every word must match text, description, category or keywords).
        window.Type("people");
        DoEvents();
        Equal("Invite member", string.Join(",", palette.VisibleRows.Select(r => r.Text)));
        True(events.Contains("query:people"));

        window.Key(VK_ENTER);
        DoEvents();
        True(!palette.IsOpen);
        True(palette.PopupControl is null);
        Equal("executed:Invite member:people", events[^1]);
        Equal("closed", events[^2]);
        Equal<object>("invite", command.Last);
        True(editor.IsKeyboardFocused, "focus restored");

        // Reopen: the executed command is listed under Recent; Down skips the disabled command.
        palette.Show();
        DoEvents();
        Equal(("RECENT", "Invite member", true), palette.VisibleRows[0]);
        window.Key(VK_DOWN);
        window.Key(VK_DOWN);
        window.Key(VK_DOWN);
        DoEvents();
        Equal("Toggle dark mode", palette.VisibleRows.Single(r => r.Selected).Text);

        // Escape closes.
        window.Key(VK_ESCAPE);
        DoEvents();
        True(!palette.IsOpen);
    }

    [Test]
    public void MouseExecuteAndServerFilter()
    {
        (HeadlessWindow window, _) = PaletteHost();
        using CommandPalette palette = Create();
        palette.FilterMode = CommandFilterMode.Server;
        palette.QueryChanged += (s, e) => e.Results = palette.Commands.Where(c => c.Text.StartsWith(e.Query, StringComparison.OrdinalIgnoreCase));
        PaletteCommand executed = null;
        palette.CommandExecuted += (s, e) => executed = e.Command;
        palette.Show("tog");
        DoEvents();
        Equal("Toggle dark mode", string.Join(",", palette.VisibleRows.Select(r => r.Text)));
        HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind != PlatformWindowKind.TopLevel && w.IsVisible);
        Rect row = palette.GetRowBounds(0);
        Point p = PointIn(palette.PopupControl, new Point(row.X + 30, row.Y + 10));
        popup.Click(p.X, p.Y);
        DoEvents();
        Equal("Toggle dark mode", executed?.Text);
        True(!palette.IsOpen);

        // A click outside closes the palette.
        palette.Show();
        DoEvents();
        True(palette.IsOpen);
        window.Click(700, 500);
        DoEvents();
        True(!palette.IsOpen);
    }

    /// <summary>
    /// Regression: the header (search icon, search box with typed text and caret, ESC button), the card border and
    /// the footer used to be clipped away with the scrolled list's viewport (a layout clip on the whole popup content).
    /// </summary>
    [Test]
    public void SearchRowDrawsTypedTextAndCaret()
    {
        foreach (bool dark in new[] { false, true })
        {
            (HeadlessWindow window, _) = PaletteHost(dark);
            using CommandPalette palette = Create();
            window.Key(VK_K, KeyModifiers.Control);
            DoEvents();

            // The typed text in the bundled font, not the system UI font (Segoe UI where installed), so its ink is the same
            // on every operating system.
            palette.SearchBox.FontFamily = TestFonts.DejaVuSans;
            HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind != PlatformWindowKind.TopLevel && w.IsVisible);
            int emptyInk = Ink(popup, palette.SearchBox, dark);
            window.Type("proj");
            DoEvents();
            Equal("proj", palette.SearchBox.Text);
            Equal(4, palette.SearchBox.CaretIndex);
            True(palette.SearchBox.IsKeyboardFocused, "search focused");

            // The search box's area shows the text (the placeholder is drawn by the palette only while it is empty).
            int typedInk = Ink(popup, palette.SearchBox, dark);
            True(typedInk > 40, $"typed text drawn ({typedInk} ink pixels)");
            True(emptyInk * 4 < typedInk, $"muted placeholder ({emptyInk}) replaced by the typed text ({typedInk})");

            // The header chrome around it: the ESC button's border and the search icon (left of the box).
            Point searchOrigin = PointIn(palette.SearchBox, new Point(0, 0));
            int icon = 0;
            for (int y = (int)searchOrigin.Y - 2; y < (int)searchOrigin.Y + 28; y++)
            {
                for (int x = 16; x < 34; x++)
                {
                    System.Windows.Media.Color c = PixelAt(popup, x, y);
                    icon += c.A > 200 && Math.Abs(((c.R + c.G + c.B) / 3) - (dark ? 0x26 : 0xFF)) > 40 ? 1 : 0;
                }
            }

            True(icon > 10, $"search icon drawn ({icon})");
            Snapshot(popup, "Workflow", "CommandPalette.typed." + (dark ? "dark" : "light"));
            palette.Hide();
            DoEvents();
            CloseWindows();
        }
    }

    /// <summary>Command icons accept SVG (data URI, markup, path data): drawn as vector geometry tinted with the icon color.</summary>
    [Test]
    public void SvgIconsAreDrawnAsVectors()
    {
        const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><rect x=\"2\" y=\"2\" width=\"20\" height=\"20\" fill=\"currentColor\"/></svg>";
        (HeadlessWindow window, _) = PaletteHost();
        using var palette = new CommandPalette();
        palette.Commands.Add(new PaletteCommand { Text = "Data URI", Icon = "data:image/svg+xml," + Uri.EscapeDataString(Svg) });
        palette.Commands.Add(new PaletteCommand { Text = "Markup", Icon = Svg.Replace("currentColor", "#E11D48", StringComparison.Ordinal) });
        palette.Commands.Add(new PaletteCommand { Text = "Path data", Icon = "M3 3h18v18H3z" });
        palette.Show();
        DoEvents();
        HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind != PlatformWindowKind.TopLevel && w.IsVisible);

        System.Windows.Media.Color IconCenter(int row)
        {
            Rect r = palette.GetRowBounds(row);
            Point p = PointIn(palette.PopupControl, new Point(r.X + 10 + 9, r.Y + (r.Height / 2)));
            return PixelAt(popup, (int)p.X, (int)p.Y);
        }

        // currentColor: the palette's icon color (CommandPalette.Icon, #3F4D66 in light) over the selected row.
        System.Windows.Media.Color tinted = IconCenter(0);
        True(Math.Abs(tinted.R - 0x3F) < 6 && Math.Abs(tinted.G - 0x4D) < 6 && Math.Abs(tinted.B - 0x66) < 6, $"tinted {tinted}");
        // An explicit fill keeps its color.
        System.Windows.Media.Color filled = IconCenter(1);
        True(Math.Abs(filled.R - 0xE1) < 6 && Math.Abs(filled.G - 0x1D) < 6 && Math.Abs(filled.B - 0x48) < 6, $"filled {filled}");
        // Path data is an outline icon: stroked, the inside stays the row background.
        System.Windows.Media.Color outline = IconCenter(2);
        True(outline.R > 0xF0 && outline.G > 0xF0, $"outline inside {outline}");
        palette.Hide();
        DoEvents();
        window.Dispose();
    }

    private static bool IsInk(System.Windows.Media.Color c, bool dark)
        => c.A > 200 && (dark ? (c.R + c.G + c.B) / 3 > 190 : (c.R + c.G + c.B) / 3 < 100);

    /// <summary>The number of text-colored pixels in an element's bounds on the window's last frame.</summary>
    private static int Ink(HeadlessWindow window, FrameworkElement element, bool dark)
    {
        DoEvents();
        Point origin = PointIn(element, new Point(0, 0));
        int count = 0;
        for (int y = (int)origin.Y; y < (int)(origin.Y + element.ActualHeight); y++)
        {
            for (int x = (int)origin.X; x < (int)(origin.X + element.ActualWidth); x++)
            {
                count += IsInk(PixelAt(window, x, y), dark) ? 1 : 0;
            }
        }

        return count;
    }

    [Test]
    public void Snapshot()
    {
        foreach (bool dark in new[] { false, true })
        {
            PaletteHost(dark);
            using CommandPalette palette = Create();
            palette.Show();
            DoEvents();
            HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind != PlatformWindowKind.TopLevel && w.IsVisible);
            Snapshot(popup, "Workflow", "CommandPalette." + (dark ? "dark" : "light"));
            palette.Hide();
            DoEvents();
            CloseWindows();
        }
    }
}
