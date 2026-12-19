// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The navigation controls: <see cref="SplitView"/>, <see cref="NavigationShell"/> (modes, sections with their own
/// back histories, back handling, items, keyboard, automation), <see cref="NavigationBar"/>, <see cref="TabBar"/>,
/// <see cref="Navigator"/>, and their looks in Fluent, Aero2, Material 3 and iOS
/// (artifacts/snapshots/modern/Navigation/).
/// </summary>
public sealed class NavigationTests : ModernTest
{
    private static readonly Geometry Home = Geometry.Parse("M3,11 L12,3 L21,11 L21,21 L14,21 L14,15 L10,15 L10,21 L3,21 Z");
    private static readonly Geometry Mail = Geometry.Parse("M2,5 L22,5 L22,19 L2,19 Z M2,5 L12,13 L22,5");
    private static readonly Geometry People = Geometry.Parse("M12,12 A4,4 0 1 1 12.01,12 Z M4,21 C4,16 20,16 20,21 Z");

    /// <summary>A page that knows its section and number.</summary>
    public sealed class TestPage : Page
    {
        public TestPage() => Content = new TextBlock { Text = "Page" };

        public string Label { get; set; } = "first";
    }

    /// <summary>Another page.</summary>
    public sealed class OtherPage : Page
    {
        public OtherPage() => Content = new TextBlock { Text = "Other" };
    }

    private sealed class ViewModel : INavigationAware
    {
        public object Data { get; private set; }

        public void OnNavigatedTo(object data) => Data = data;
    }

    private (Window Window, HeadlessWindow Headless) Show(FrameworkElement content, double width, double height = 520, string theme = null)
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
        window.Close();
        CloseWindows();
    }

    private static T WithReducedMotion<T>(Func<T> body)
    {
        bool? before = Motion.ReducedMotionOverride;
        Motion.ReducedMotionOverride = true;
        try
        {
            return body();
        }
        finally
        {
            Motion.ReducedMotionOverride = before;
        }
    }

    private static void WithReducedMotion(Action body) => WithReducedMotion(() =>
    {
        body();
        return 0;
    });

    private static Rect Bounds(FrameworkElement element, Visual root) => new Rect(element.TranslatePoint(default, (UIElement)root), element.RenderSize);

    private static NavigationShell Shell(params NavigationShellItem[] items)
    {
        var shell = new NavigationShell();
        foreach (NavigationShellItem item in items)
        {
            shell.MenuItems.Add(item);
        }

        return shell;
    }

    // ---- SplitView -------------------------------------------------------------------------------------------------

    [Test]
    public void SplitView_ModesPlaceThePaneAndTheContent() => WithReducedMotion(() =>
    {
        var pane = new Border();
        var content = new Border();
        var view = new SplitView { Pane = pane, Content = content, OpenPaneLength = 300, CompactPaneLength = 50, DisplayMode = SplitViewDisplayMode.Inline };
        (Window window, _) = Show(view, 800, 400);
        try
        {
            Equal(0.0, Bounds(content, view).X); // closed inline: no pane
            Equal(0.0, pane.RenderSize.Width);
            view.IsPaneOpen = true;
            DoEvents();
            Equal(new Rect(300, 0, 500, 400), Bounds(content, view)); // open inline: pushed aside
            view.DisplayMode = SplitViewDisplayMode.Overlay;
            DoEvents();
            Equal(new Rect(0, 0, 800, 400), Bounds(content, view)); // open overlay: covered
            Near(300, pane.RenderSize.Width, 1); // inside the pane's 1 px border (Fluent)
            view.DisplayMode = SplitViewDisplayMode.CompactOverlay;
            DoEvents();
            Equal(50.0, Bounds(content, view).X);
            view.IsPaneOpen = false;
            DoEvents();
            Equal(50.0, Bounds(content, view).X); // closed compact: the strip
            Near(50, pane.RenderSize.Width, 1);
            view.DisplayMode = SplitViewDisplayMode.CompactInline;
            view.PanePlacement = SplitViewPanePlacement.Right;
            view.IsPaneOpen = true;
            DoEvents();
            Equal(new Rect(0, 0, 500, 400), Bounds(content, view)); // the pane on the right
            Near(500, Bounds(pane, view).X, 1);
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void SplitView_LightDismissEscapeAndCancelableClosing() => WithReducedMotion(() =>
    {
        var events = new List<string>();
        var view = new SplitView { Pane = new Border(), Content = new Button { Content = "x" }, DisplayMode = SplitViewDisplayMode.Overlay, OpenPaneLength = 200 };
        view.PaneOpening += (s, e) => events.Add("opening");
        view.PaneOpened += (s, e) => events.Add("opened");
        view.PaneClosed += (s, e) => events.Add("closed");
        bool cancel = true;
        view.PaneClosing += (s, e) =>
        {
            events.Add("closing");
            e.Cancel = cancel;
        };
        (Window window, HeadlessWindow headless) = Show(view, 600, 300);
        try
        {
            view.IsPaneOpen = true;
            DoEvents();
            Equal("opening,opened", string.Join(",", events));

            headless.Click(450, 150); // outside the pane: light dismiss, cancelled
            DoEvents();
            True(view.IsPaneOpen, "cancelled");
            cancel = false;
            headless.Click(450, 150);
            DoEvents();
            True(!view.IsPaneOpen, "dismissed");
            Equal("opening,opened,closing,closing,closed", string.Join(",", events));

            view.IsPaneOpen = true;
            DoEvents();
            ((Button)view.Content).Focus();
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Escape));
            DoEvents();
            True(!view.IsPaneOpen, "Escape");
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void SplitView_AnimatesThePaneWidth()
    {
        bool? before = Motion.ReducedMotionOverride;
        Motion.ReducedMotionOverride = false;
        var pane = new Border();
        var view = new SplitView { Pane = pane, Content = new Border(), DisplayMode = SplitViewDisplayMode.Inline, OpenPaneLength = 300 };
        (Window window, _) = Show(view, 800, 300);
        try
        {
            using TestClock time = TestClock.Start();
            view.IsPaneOpen = true;
            time.Advance(0);
            time.Advance(100);
            double during = view.PaneWidth;
            True(during > 10 && during < 290, $"part way: {during}");
            time.Run(400);
            Equal(300.0, view.PaneWidth);
        }
        finally
        {
            Motion.ReducedMotionOverride = before;
            Close(window);
        }
    }

    // ---- NavigationShell -------------------------------------------------------------------------------------------

    [Test]
    public void Shell_AutoModeFollowsTheWidth() => WithReducedMotion(() =>
    {
        var a = new NavigationShellItem { Content = "Home", Icon = Home };
        var b = new NavigationShellItem { Content = "Mail", Icon = Mail };
        NavigationShell shell = Shell(a, b);
        (Window window, _) = Show(shell, 1200);
        try
        {
            Equal(NavigationShellDisplayMode.Left, shell.ActualDisplayMode);
            True(shell.IsPaneOpen, "expanded pane open");
            Equal(NavigationItemPresentation.PaneExpanded, a.Presentation);
            True(a.IsSelected, "the first item is selected");

            window.Width = 800;
            DoEvents();
            Equal(NavigationShellDisplayMode.LeftCompact, shell.ActualDisplayMode);
            True(!shell.IsPaneOpen, "compact: closed");
            Equal(NavigationItemPresentation.PaneCompact, a.Presentation);

            window.Width = 500;
            DoEvents();
            Equal(NavigationShellDisplayMode.Bottom, shell.ActualDisplayMode);
            Equal(NavigationItemPresentation.BottomBar, b.Presentation);
            True(Bounds(b, shell).Y > 400, "in the bottom bar");
            True(a.IsSelected, "the selection is kept");
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void Shell_SizedToItsContent_AutoIsLeftAndSettles() => WithReducedMotion(() =>
    {
        // In a horizontal StackPanel the shell is given no width: its width follows the mode, which in Auto followed the
        // width (Bottom, Left, Bottom... without end). Auto is Left then, and the layout settles.
        var shell = new NavigationShell { PaneHeader = "Menu" };
        shell.MenuItems.Add(new NavigationShellItem { Content = "Home", Icon = Home });
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Children = { shell } };
        (Window window, _) = Show(panel, 900);
        try
        {
            int sizes = 0;
            shell.SizeChanged += (s, e) => sizes++;
            DoEvents(300);
            Equal(NavigationShellDisplayMode.Left, shell.ActualDisplayMode);
            Equal(0, sizes);
            True(shell.ActualWidth > 0, "the pane's width");
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void Shell_SectionsKeepTheirOwnBackHistories() => WithReducedMotion(() =>
    {
        var a = new NavigationShellItem { Content = "Home", Icon = Home, PageType = typeof(TestPage) };
        var b = new NavigationShellItem { Content = "Mail", Icon = Mail, PageType = typeof(TestPage) };
        NavigationShell shell = Shell(a, b);
        (Window window, _) = Show(shell, 1200);
        try
        {
            Frame frameA = a.Frame;
            True(frameA is not null && frameA.Content is TestPage, "section A's first page");
            True(!shell.CanGoBack, "nothing to go back to");
            frameA.Navigate(new OtherPage());
            DoEvents();
            True(shell.CanGoBack, "section A's history");

            shell.SelectedItem = b;
            DoEvents();
            True(b.Frame is not null && b.Frame != frameA && b.Frame.Content is TestPage, "section B has a frame of its own");
            shell.SelectedItem = a;
            DoEvents();
            True(frameA.Content is OtherPage, "section A kept its page");

            True(shell.GoBack(), "back in section A");
            DoEvents();
            True(frameA.Content is TestPage, "A's first page");
            Equal<object>(a, shell.SelectedItem);
            True(shell.GoBack(), "back to section B");
            Equal<object>(b, shell.SelectedItem);
            True(shell.GoBack(), "back to section A");
            Equal<object>(a, shell.SelectedItem);
            True(!shell.CanGoBack && !shell.GoBack(), "nothing left");
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void Shell_BackRequested_SystemBack_AndBrowseBack() => WithReducedMotion(() =>
    {
        var a = new NavigationShellItem { Content = "Home", Icon = Home };
        var b = new NavigationShellItem { Content = "Mail", Icon = Mail };
        NavigationShell shell = Shell(a, b);
        (Window window, _) = Show(shell, 1200);
        try
        {
            shell.SelectedItem = b;
            DoEvents();
            True(SystemBack.CanGoBack, "the system back goes to the shell");
            bool handle = true;
            int requested = 0;
            shell.BackRequested += (s, e) =>
            {
                requested++;
                e.Handled = handle;
            };
            True(shell.GoBack(), "handled by the application");
            Equal<object>(b, shell.SelectedItem);

            handle = false;
            True(SystemBack.Request(), "Android's Back");
            DoEvents();
            Equal<object>(a, shell.SelectedItem);
            Equal(2, requested);
            True(!SystemBack.CanGoBack && !SystemBack.Request(), "nothing left: the system's default");

            shell.SelectedItem = b;
            DoEvents();
            a.Focus();
            NavigationCommands.BrowseBack.Execute(null, a);
            DoEvents();
            Equal<object>(a, shell.SelectedItem);
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void Shell_DataItems_Settings_Footer_Keyboard_Automation() => WithReducedMotion(() =>
    {
        var shell = new NavigationShell { MenuItemsSource = new[] { "Inbox", "Sent", "Archive" }, IsSettingsVisible = true, Content = new TextBlock { Text = "content" } };
        var footer = new NavigationShellItem { Content = "Help" };
        shell.FooterItems.Add(footer);
        NavigationShellSelectionChangedEventArgs last = null;
        shell.SelectionChanged += (s, e) => last = e;
        (Window window, HeadlessWindow headless) = Show(shell, 1200);
        try
        {
            Equal<object>("Inbox", shell.SelectedItem);
            var first = (NavigationShellItem)VisualTreeWalk(shell).OfType<NavigationShellItem>().First(i => Equals(i.Content, "Inbox"));
            var second = (NavigationShellItem)VisualTreeWalk(shell).OfType<NavigationShellItem>().First(i => Equals(i.Content, "Sent"));

            // Keyboard: arrows move between the items, Enter selects.
            first.Focus();
            DoEvents();
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Down));
            DoEvents();
            True(second.IsKeyboardFocused, "Down moves to the next item");
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Enter));
            DoEvents();
            Equal<object>("Sent", shell.SelectedItem);
            Equal<object>("Sent", last.SelectedItem);

            // The settings item, a footer item: one selection across them.
            Point settings = shell.SettingsItem.TranslatePoint(new Point(20, 10), window);
            headless.Click(settings.X, settings.Y);
            DoEvents();
            True(last.IsSettingsSelected && shell.SettingsItem.IsSelected && !second.IsSelected, "settings");
            Point help = footer.TranslatePoint(new Point(20, 10), window);
            headless.Click(help.X, help.Y);
            DoEvents();
            True(footer.IsSelected && !shell.SettingsItem.IsSelected, "footer");

            // Automation: list items that can be selected.
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(first);
            Equal(AutomationControlType.ListItem, peer.GetAutomationControlType());
            Equal("Inbox", peer.GetName());
            ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)).Select();
            DoEvents();
            Equal<object>("Inbox", shell.SelectedItem);
            True(((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)).IsSelected, "selected");
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void Shell_ThemeChange_Recolors() => WithReducedMotion(() =>
    {
        NavigationShell shell = Shell(new NavigationShellItem { Content = "Home", Icon = Home }, new NavigationShellItem { Content = "Mail", Icon = Mail });
        (Window window, HeadlessWindow headless) = Show(shell, 1200, 520, "Light");
        try
        {
            Color fluentPane = PixelAt(headless, 150, 400);
            window.ThemeMode = ThemeMode.Dark; // Fluent dark: the modern controls' dark palette too
            DoEvents();
            Color dark = PixelAt(headless, 150, 400);
            True(dark.R < 0x40 && dark.G < 0x40 && dark.B < 0x40, $"dark pane: {dark}");
            window.ThemeMode = new ThemeMode("Android.Light");
            DoEvents();
            Color materialPane = PixelAt(headless, 150, 400);
            Equal(Color.FromRgb(0xF7, 0xF2, 0xFA), materialPane); // surface container low
            True(fluentPane != materialPane, $"{fluentPane} -> {materialPane}");
        }
        finally
        {
            Close(window);
        }
    });

    private static IEnumerable<DependencyObject> VisualTreeWalk(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            foreach (DependencyObject d in VisualTreeWalk(VisualTreeHelper.GetChild(root, i)))
            {
                yield return d;
            }
        }
    }

    // ---- NavigationBar, TabBar -------------------------------------------------------------------------------------

    [Test]
    public void NavigationBar_BackFollowsTheFrame_Overflow() => WithReducedMotion(() =>
    {
        var bar = new NavigationBar { Title = "Orders" };
        bar.SecondaryCommands.Add(new MenuItem { Header = "Export" });
        bar.SecondaryCommands.Add("Print");
        var second = new Page { Content = new DockPanel { Children = { bar } } };
        var frame = new Frame { NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Hidden };
        (Window window, HeadlessWindow headless) = Show(frame, 600, 300);
        try
        {
            frame.Navigate(new Page { Content = new TextBlock { Text = "first" } });
            DoEvents();
            frame.Navigate(second);
            DoEvents();
            var back = VisualTreeWalk(bar).OfType<ButtonBase>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Back");
            True(back.IsVisible, "the frame can go back");
            back.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            DoEvents();
            True(frame.Content is Page { Content: TextBlock }, "went back");

            frame.GoForward();
            DoEvents();
            var more = VisualTreeWalk(bar).OfType<ButtonBase>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "More options");
            True(more.IsVisible, "overflow button");
            more.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            DoEvents();
            ContextMenu menu = Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup) ? (ContextMenu)((MenuItem)bar.SecondaryCommands[0]).Parent : null;
            True(menu is { IsOpen: true } && menu.Items.Count == 2, "the overflow menu");
            menu.IsOpen = false;
        }
        finally
        {
            Close(window);
        }
    });

    [Test]
    public void TabBar_SelectsTheFirst_ClickAndKeyboard() => WithReducedMotion(() =>
    {
        var bar = new TabBar { Placement = TabBarPlacement.Bottom, VerticalAlignment = VerticalAlignment.Bottom };
        var one = new TabBarItem { Content = "Home", Icon = Home };
        var two = new TabBarItem { Content = "Mail", Icon = Mail, Badge = 5 };
        bar.Items.Add(one);
        bar.Items.Add(two);
        (Window window, HeadlessWindow headless) = Show(bar, 400, 200);
        try
        {
            Equal(0, bar.SelectedIndex);
            True(one.IsSelected, "first selected");
            Equal(NavigationItemPresentation.BottomBar, two.Presentation);
            Near(200, two.ActualWidth, 1); // equal cells
            Point p = two.TranslatePoint(new Point(100, 20), window);
            headless.Click(p.X, p.Y);
            DoEvents();
            Equal(1, bar.SelectedIndex);
            two.Focus();
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Left));
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Space));
            DoEvents();
            Equal(0, bar.SelectedIndex);
            Equal(AutomationControlType.Tab, UIElementAutomationPeer.CreatePeerForElement(bar).GetAutomationControlType());
            Equal("5", UIElementAutomationPeer.CreatePeerForElement(two).GetItemStatus());
        }
        finally
        {
            Close(window);
        }
    });

    // ---- Navigator ---------------------------------------------------------------------------------------------------

    [Test]
    public void Navigator_RoutesDataResultsAndDialogs()
    {
        var frame = new Frame { NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Hidden };
        (Window window, _) = Show(frame, 400, 300);
        try
        {
            var navigator = new Navigator(frame);
            navigator.Register("first", typeof(TestPage)).Register("other", typeof(OtherPage), typeof(ViewModel));
            navigator.NavigateAsync("first").Wait();
            DoEvents();
            True(frame.Content is TestPage, "route");

            Task<int> result = navigator.NavigateForResultAsync<int>("other", "order 7");
            DoEvents();
            var other = (OtherPage)frame.Content;
            Equal<object>("order 7", ((ViewModel)other.DataContext).Data);
            navigator.NavigateBackAsync(42).Wait();
            DoEvents();
            Equal(42, Pump(result));
            True(frame.Content is TestPage, "went back");

            Task<int> cancelled = navigator.NavigateForResultAsync<int>("other");
            DoEvents();
            frame.GoBack(); // the back button: no result
            DoEvents();
            Equal(0, Pump(cancelled));

            navigator.Register("dialog", typeof(Border), typeof(ViewModel));
            Task<string> dialog = navigator.ShowDialogAsync<string>("dialog", "in");
            DoEvents();
            Window shown = Application.Current.Windows.OfType<Window>().Last(w => w.Content is Border);
            Equal<object>("in", ((ViewModel)((Border)shown.Content).DataContext).Data);
            navigator.NavigateBackAsync("out").Wait();
            DoEvents();
            Equal("out", Pump(dialog));
        }
        finally
        {
            Close(window);
        }
    }

    private static T Pump<T>(Task<T> task)
    {
        for (int i = 0; i < 100 && !task.IsCompleted; i++)
        {
            DoEvents(10);
        }

        True(task.IsCompleted, "completed");
        return task.Result;
    }

    // ---- Looks -------------------------------------------------------------------------------------------------------

    [Test]
    public void Snapshots_InEveryTheme() => WithReducedMotion(() =>
    {
        foreach (string theme in new[] { "None", "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light" })
        {
            foreach (double width in new[] { 1100.0, 420.0 })
            {
                var shell = new NavigationShell { Header = "Inbox", IsSettingsVisible = true, FloatingActionButton = new Button { Content = "+", Width = 48, Height = 48 } };
                shell.MenuItems.Add(new NavigationShellItem { Content = "Inbox", Icon = Mail, Badge = 4 });
                shell.MenuItems.Add(new NavigationShellItem { Content = "Home", Icon = Home });
                shell.MenuItems.Add(new NavigationShellItem { Content = "People", Icon = People, Badge = true });
                var tabs = new TabBar { Items = { new TabBarItem { Content = "Recent" }, new TabBarItem { Content = "Starred" }, new TabBarItem { Content = "Shared" } } };
                var bar = new NavigationBar { Title = "Inbox", Size = NavigationBarSize.Large, BackButtonVisibility = NavigationBarBackButtonVisibility.Visible };
                bar.SecondaryCommands.Add("Settings");
                shell.Content = new DockPanel { Children = { bar, tabs, new Border() } };
                DockPanel.SetDock(bar, Dock.Top);
                DockPanel.SetDock(tabs, Dock.Top);
                (Window window, HeadlessWindow headless) = Show(shell, width, 560, theme);
                try
                {
                    Snapshot(headless, "Navigation", $"Shell.{theme}.{(width > 600 ? "wide" : "narrow")}");
                }
                finally
                {
                    Close(window);
                }
            }
        }
    });
}
