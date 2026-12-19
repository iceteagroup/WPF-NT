// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Tier 4 of the compatibility controls: icons, <see cref="ProgressRing"/>, <see cref="OverlayHost"/>,
/// <see cref="ContentDialog"/>, <see cref="InfoBar"/>, <see cref="NotificationHost"/>, <see cref="Snackbar"/>, flyouts,
/// and their looks (artifacts/snapshots/modern/Feedback/).
/// </summary>
public sealed class FeedbackTests : ModernTest
{
    private sealed class Model : INotifyPropertyChanged
    {
        private string _name = "Order 7";

        public event PropertyChangedEventHandler PropertyChanged;

        public string Name
        {
            get => _name;
            set { _name = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); }
        }

        public int Saved { get; private set; }

        public ICommand Save => new Relay(() => Saved++);

        private sealed class Relay : ICommand
        {
            private readonly Action _run;

            public Relay(Action run) => _run = run;

            public event EventHandler CanExecuteChanged { add { } remove { } }

            public bool CanExecute(object parameter) => true;

            public void Execute(object parameter) => _run();
        }
    }

    private (Window Window, HeadlessWindow Headless) Show(FrameworkElement content, double width = 600, double height = 420, string theme = null, object dataContext = null)
    {
        var window = new Window { Width = width, Height = height, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = content, DataContext = dataContext };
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
        System.Windows.Input.Mouse.Capture(null);
        window.Close();
        CloseWindows();
    }

    private static Point Center(FrameworkElement e, Window window) => e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), window);

    private static void Click(HeadlessWindow headless, FrameworkElement e, Window window)
    {
        Point p = Center(e, window);
        headless.Click(p.X, p.Y);
        DoEvents();
    }

    private static T Pump<T>(Task<T> task)
    {
        for (int i = 0; i < 200 && !task.IsCompleted; i++)
        {
            DoEvents(5);
        }

        True(task.IsCompleted, "completed");
        return task.Result;
    }

    private static int Ink(HeadlessWindow headless, Rect area, Func<Color, bool> match)
    {
        int count = 0;
        for (int x = (int)area.Left; x < (int)area.Right; x++)
        {
            for (int y = (int)area.Top; y < (int)area.Bottom; y++)
            {
                count += match(PixelAt(headless, x, y)) ? 1 : 0;
            }
        }

        return count;
    }

    private static bool Reddish(Color c) => c.R > 180 && c.G < 90 && c.B < 90;

    // ---- Icons -------------------------------------------------------------------------------------------------------

    [Test]
    public void Icons_DrawInTheirForeground()
    {
        var bitmap = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)0xFF, 64).ToArray(), 16); // opaque white
        var path = new PathIcon { Data = Geometry.Parse("M0,0 L10,0 L10,10 L0,10 Z"), Width = 40, Height = 40 };
        var symbol = new SymbolIcon(Symbol.Add) { Width = 40, Height = 40 };
        var font = new FontIcon { Glyph = "■", Width = 40, Height = 40 };
        var mono = new ImageIcon { Source = bitmap, ShowAsMonochrome = true, Width = 40, Height = 40 };
        var color = new ImageIcon { Source = bitmap, Width = 40, Height = 40 };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { path, symbol, font, mono, color } };
        System.Windows.Documents.TextElement.SetForeground(panel, Brushes.Red); // inherited, as text
        (Window window, HeadlessWindow headless) = Show(new Grid { Background = Brushes.White, Children = { panel } }, 400, 100);
        try
        {
            Equal(Colors.Red, PixelAt(headless, 20, 20)); // the path, filled and scaled
            Equal(Colors.Red, PixelAt(headless, 60, 20)); // the plus's crossing
            True(Ink(headless, new Rect(80, 0, 40, 40), Reddish) > 50, "the glyph");
            Equal(Colors.Red, PixelAt(headless, 140, 20)); // the image's alpha filled with red
            Equal(Colors.White, PixelAt(headless, 180, 20)); // its own colors
            foreach (Symbol s in Enum.GetValues<Symbol>().Where(s => s != Symbol.None))
            {
                True(SymbolIcon.GetGeometry(s) is { } g && !g.Bounds.IsEmpty && g.Bounds.Right <= 24.5 && g.Bounds.Bottom <= 24.5, $"{s}: a geometry in 24 x 24");
            }
        }
        finally
        {
            Close(window);
        }
    }

    // ---- ProgressRing ------------------------------------------------------------------------------------------------

    [Test]
    public void Symbols_EveryWinUINameHasAnOutline()
    {
        // WinUI's names without an outline of their own use a related symbol's (Audio as Volume), the others a square.
        Equal(SymbolIcon.GetGeometry(Symbol.Volume), SymbolIcon.GetGeometry(Symbol.Audio));
        Equal(SymbolIcon.GetGeometry(Symbol.Camera), SymbolIcon.GetGeometry(Symbol.Pictures));
        Equal(new Rect(6, 6, 12, 12), SymbolIcon.GetGeometry(Symbol.Bold).Bounds);
        Equal(197, Enum.GetValues<Symbol>().Count(s => s is not Symbol.None and not Symbol.Ringer)); // WinUI's names, and Ringer (WPF NT's own)
    }

    [Test]
    public void ProgressRing_DeterminateIndeterminateReducedMotionAutomation()
    {
        var ring = new ProgressRing { Width = 64, Height = 64, IsIndeterminate = false, Value = 25 };
        (Window window, HeadlessWindow headless) = Show(new Grid { Background = Brushes.White, Children = { ring } }, 200, 200);
        try
        {
            Point c = Center(ring, window);
            Color top = PixelAt(headless, (int)c.X + 3, (int)(c.Y - 29));
            Color bottom = PixelAt(headless, (int)c.X, (int)(c.Y + 29));
            True(top.B > 150 && top.R < 120, $"the arc starts at the top: {top}");
            True(bottom.B < 250 && Math.Abs(bottom.R - bottom.B) < 40, $"the track at the bottom (25 %): {bottom}");
            var peer = UIElementAutomationPeer.CreatePeerForElement(ring);
            Equal(AutomationControlType.ProgressBar, peer.GetAutomationControlType());
            Equal(25.0, ((IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)).Value);

            bool? before = Motion.ReducedMotionOverride;
            try
            {
                Motion.ReducedMotionOverride = false;
                ring.IsIndeterminate = true;
                ring.IsActive = false;
                ring.IsActive = true;
                DoEvents();
                True(peer.GetPattern(PatternInterface.RangeValue) is null, "no value when indeterminate");
                using TestClock time = TestClock.Start();
                time.Advance(0);
                time.Advance(300);
                True(Ink(headless, new Rect(c.X - 32, c.Y - 32, 64, 64), p => p.B > 150 && p.R < 120) > 20, "an arc");

                Motion.ReducedMotionOverride = true;
                ring.IsActive = false;
                ring.IsActive = true;
                DoEvents();
                True(!(bool)typeof(ProgressRing).GetProperty("IsAnimating", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ring), "still with reduced motion");
            }
            finally
            {
                Motion.ReducedMotionOverride = before;
            }

            ring.IsActive = false;
            DoEvents();
            Equal(0, Ink(headless, new Rect(c.X - 32, c.Y - 32, 64, 64), p => p != Colors.White));
        }
        finally
        {
            Close(window);
        }
    }

    // ---- Overlay, ContentDialog --------------------------------------------------------------------------------------

    [Test]
    public void Overlay_ModalBlocksAndTrapsFocus_NonModalLetsThrough()
    {
        int clicks = 0;
        var under = new Button { Content = "under", Width = 120, Height = 40, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        under.Click += (s, e) => clicks++;
        (Window window, HeadlessWindow headless) = Show(new Grid { Children = { under } });
        try
        {
            under.Focus();
            var a = new Button { Content = "a" };
            var b = new Button { Content = "b" };
            Overlay overlay = OverlayHost.Show(window, new StackPanel { Children = { a, b } }, modal: true, new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)));
            DoEvents();
            True(a.IsKeyboardFocused, "the focus moves into the overlay");
            Click(headless, under, window);
            Equal(0, clicks); // the scrim takes the pointer
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Tab));
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Tab));
            DoEvents();
            True(a.IsKeyboardFocused, "Tab cycles inside");
            Equal(1, OverlayHost.GetOverlays(window).Count);
            overlay.Close();
            DoEvents();
            True(under.IsKeyboardFocused, "the focus comes back");

            Overlay toast = OverlayHost.Show(window, new Border { Width = 50, Height = 50, Background = Brushes.Red, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom }, modal: false);
            DoEvents();
            Click(headless, under, window);
            Equal(1, clicks); // not modal: the empty area lets the click through
            toast.Close();
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void ContentDialog_ButtonsKeysCancelDeferralCommands()
    {
        var model = new Model();
        (Window window, HeadlessWindow headless) = Show(new Grid(), dataContext: model);
        try
        {
            var dialog = new ContentDialog { Title = "Delete?", Content = "It cannot be undone.", PrimaryButtonText = "Delete", SecondaryButtonText = "Archive", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary, PrimaryButtonCommand = model.Save };
            Task<ContentDialogResult> shown = dialog.ShowAsync(window);
            DoEvents();
            True(dialog.IsOpen, "open");
            Throws<InvalidOperationException>(() => new ContentDialog().ShowAsync(window));
            Button primary = Buttons(dialog).Single(b => Equals(b.Content, "Delete"));
            True(primary.IsKeyboardFocused, "the default button has the focus");

            // A cancelled click keeps it open; a deferred one waits.
            bool cancel = true;
            ContentDialogButtonClickDeferral deferral = null;
            dialog.PrimaryButtonClick += (s, e) =>
            {
                if (cancel)
                {
                    e.Cancel = true;
                    return;
                }

                deferral = e.GetDeferral();
            };
            Click(headless, primary, window);
            True(dialog.IsOpen && !shown.IsCompleted, "cancelled");
            cancel = false;
            Click(headless, primary, window);
            True(dialog.IsOpen && deferral is not null, "deferred");
            deferral.Complete();
            Equal(ContentDialogResult.Primary, Pump(shown));
            Equal(1, model.Saved); // the command ran
            True(!dialog.IsOpen, "closed");

            // Escape: None; Enter: the default button; Closing can cancel.
            var second = new ContentDialog { Title = "Again", PrimaryButtonText = "OK", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Primary };
            Task<ContentDialogResult> again = second.ShowAsync(window);
            DoEvents();
            bool keep = true;
            second.Closing += (s, e) => e.Cancel = keep;
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Escape));
            DoEvents();
            True(second.IsOpen, "Closing cancelled");
            keep = false;
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Escape));
            Equal(ContentDialogResult.None, Pump(again));
            Equal(AutomationControlType.Window, UIElementAutomationPeer.CreatePeerForElement(second).GetAutomationControlType());
        }
        finally
        {
            Close(window);
        }
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        if (root is Button b)
        {
            yield return b;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (Button inner in Buttons(VisualTreeHelper.GetChild(root, i)))
            {
                yield return inner;
            }
        }
    }

    // ---- InfoBar, notifications, snackbar ----------------------------------------------------------------------------

    [Test]
    public void InfoBar_OpenCloseReasons()
    {
        var bar = new InfoBar { Title = "Offline", Message = "Saved later.", Severity = InfoBarSeverity.Warning, VerticalAlignment = VerticalAlignment.Top };
        var reasons = new List<InfoBarCloseReason>();
        bar.Closing += (s, e) => reasons.Add(e.Reason);
        (Window window, HeadlessWindow headless) = Show(new Grid { Children = { bar } });
        try
        {
            Equal(Visibility.Collapsed, bar.Visibility); // closed by default
            bar.IsOpen = true;
            DoEvents();
            Equal(Visibility.Visible, bar.Visibility);
            ButtonBase close = Buttons(bar).Count() > 0 ? null : FindClose(bar);
            Click(headless, close, window);
            True(!bar.IsOpen && bar.Visibility == Visibility.Collapsed, "closed by its button");
            bar.IsOpen = true;
            bar.IsOpen = false;
            Equal("CloseButton,Programmatic", string.Join(",", reasons));
            var peer = UIElementAutomationPeer.CreatePeerForElement(bar);
            Equal(AutomationControlType.StatusBar, peer.GetAutomationControlType());
            Equal("Offline", peer.GetName());
        }
        finally
        {
            Close(window);
        }
    }

    private static ButtonBase FindClose(DependencyObject root)
    {
        if (root is ButtonBase b && System.Windows.Automation.AutomationProperties.GetName(b) == "Close")
        {
            return b;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindClose(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    [Test]
    public void Notifications_QueueExpireAndClick()
    {
        (Window window, HeadlessWindow headless) = Show(new Grid(), 700, 500);
        try
        {
            NotificationHost host = NotificationHost.For(window);
            host.MaxItems = 2;
            int clicked = 0, closed = 0;
            Notification first = host.Show("One", "first", InfoBarSeverity.Success, TimeSpan.Zero, onClick: () => clicked++, onClose: () => closed++);
            Notification second = host.Show("Two", "second", InfoBarSeverity.Error, TimeSpan.Zero);
            Notification third = host.Show("Three", "third", expiration: TimeSpan.FromMilliseconds(100));
            DoEvents();
            Equal(2, host.Shown.Count);
            Equal(1, host.QueuedCount);
            True(!third.IsShown, "queued");

            InfoBar card = (InfoBar)typeof(Notification).GetProperty("Card", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(first);
            Point p = card.TranslatePoint(new Point(40, 20), window);
            headless.Click(p.X, p.Y);
            DoEvents();
            Equal(1, clicked);
            Equal(1, closed);
            True(third.IsShown, "the queued one shows");
            Wait(400);
            DoEvents();
            True(third.IsClosed, "expired");
            second.Close();
            DoEvents();
            Equal(0, host.Shown.Count);
            Equal(0, OverlayHost.GetOverlays(window).Count);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void Snackbar_OneAtATime_Action()
    {
        (Window window, HeadlessWindow headless) = Show(new Grid(), 700, 400);
        try
        {
            int undone = 0;
            Snackbar a = Snackbar.Show(window, "Archived", "Undo", () => undone++);
            Snackbar b = Snackbar.Show(window, "Deleted");
            DoEvents();
            True(a.IsOpen && !b.IsOpen, "one at a time");
            Button action = Buttons(a).Single();
            Click(headless, action, window);
            Equal(1, undone);
            True(!a.IsOpen && b.IsOpen, "the next one shows");
            b.Hide();
            Equal(AutomationControlType.StatusBar, UIElementAutomationPeer.CreatePeerForElement(b).GetAutomationControlType());
        }
        finally
        {
            Close(window);
        }
    }

    // ---- Flyouts -----------------------------------------------------------------------------------------------------

    [Test]
    public void Flyouts_ButtonFlyoutContextMenuFlyoutBindings()
    {
        var model = new Model();
        var name = new TextBlock();
        name.SetBinding(TextBlock.TextProperty, "Name");
        var flyout = new Flyout { Content = name };
        var button = new Button { Content = "Open", Width = 100, Height = 32, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        Flyouts.SetFlyout(button, flyout);

        var save = new MenuFlyoutItem { Text = "Save", Icon = Symbol.Save };
        save.SetBinding(MenuFlyoutItem.CommandProperty, "Save");
        var byName = new RadioMenuFlyoutItem { Text = "By name", GroupName = "sort", IsChecked = true };
        var byDate = new RadioMenuFlyoutItem { Text = "By date", GroupName = "sort" };
        var wrap = new ToggleMenuFlyoutItem { Text = "Wrap" };
        var menu = new MenuFlyout { Items = { save, new MenuFlyoutSeparator(), byName, byDate, wrap } };
        var area = new Border { Background = Brushes.Transparent, Width = 200, Height = 100, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        Flyouts.SetContextFlyout(area, menu);
        (Window window, HeadlessWindow headless) = Show(new Grid { Children = { button, area } }, dataContext: model);
        try
        {
            Click(headless, button, window);
            True(flyout.IsOpen, "the button opens its flyout");
            Equal("Order 7", name.Text); // bound to the button's data context
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Escape));
            DoEvents();
            True(!flyout.IsOpen, "Escape closes it");

            Point inArea = area.TranslatePoint(new Point(20, 20), window);
            headless.Click(inArea.X, inArea.Y, PointerButton.Right); // WPF's context request
            DoEvents();
            True(menu.IsOpen, "a context request opens the menu flyout");
            Equal(5, menu.Menu.Items.Count);
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement((MenuItem)menu.Menu.Items[0]).GetPattern(PatternInterface.Invoke)).Invoke();
            DoEvents();
            Equal(1, model.Saved); // the item's command, bound to the target's data context
            ((MenuItem)menu.Menu.Items[3]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            True(byDate.IsChecked && !byName.IsChecked, "radio group");
            var wrapItem = (MenuItem)menu.Menu.Items[4];
            wrapItem.IsChecked = true;
            wrapItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            True(wrap.IsChecked, "toggle");
            menu.Hide();
            DoEvents();
        }
        finally
        {
            Close(window);
        }
    }

    // ---- Looks -------------------------------------------------------------------------------------------------------

    [Test]
    public void Snapshots_InEveryTheme()
    {
        bool? before = Motion.ReducedMotionOverride;
        Motion.ReducedMotionOverride = true;
        try
        {
            foreach (string theme in new[] { "None", "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light" })
            {
                var panel = new StackPanel { Margin = new Thickness(16) };
                foreach (InfoBarSeverity severity in Enum.GetValues<InfoBarSeverity>())
                {
                    panel.Children.Add(new InfoBar { IsOpen = true, Severity = severity, Title = severity.ToString(), Message = "A message about it.", Margin = new Thickness(0, 0, 0, 8), ActionButton = severity == InfoBarSeverity.Error ? new Button { Content = "Retry" } : null });
                }

                var rings = new StackPanel { Orientation = Orientation.Horizontal, Children = { new ProgressRing(), new ProgressRing { IsIndeterminate = false, Value = 65, Margin = new Thickness(16, 0, 0, 0) } } };
                var icons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
                foreach (Symbol s in new[] { Symbol.Home, Symbol.Mail, Symbol.Find, Symbol.Setting, Symbol.Calendar, Symbol.People, Symbol.Favorite, Symbol.Delete, Symbol.Share, Symbol.Download })
                {
                    icons.Children.Add(new SymbolIcon(s) { Margin = new Thickness(0, 0, 12, 0) });
                }

                panel.Children.Add(rings);
                panel.Children.Add(icons);
                (Window window, HeadlessWindow headless) = Show(panel, 760, 560, theme);
                try
                {
                    var dialog = new ContentDialog { Title = "Discard changes?", Content = "Your edits to this order will be lost.", PrimaryButtonText = "Discard", CloseButtonText = "Keep editing", DefaultButton = ContentDialogButton.Primary };
                    _ = dialog.ShowAsync(window);
                    NotificationHost.For(window).Show("Saved", "Order 7 was saved.", InfoBarSeverity.Success, TimeSpan.Zero);
                    DoEvents();
                    Snapshot(headless, "Feedback", theme);
                    dialog.Hide();
                }
                finally
                {
                    Close(window);
                }
            }
        }
        finally
        {
            Motion.ReducedMotionOverride = before;
        }
    }
}
