// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using WpfNt.Platform.Windowing;
using WpfNt.Services;

namespace WpfNt.Modern.Tests;

/// <summary>Settings for <see cref="HelpersTests"/>.</summary>
public sealed class TestSettings
{
    public string Name { get; set; } = "default";

    public int Count { get; set; }
}

/// <summary>Source-generated JSON metadata (the AOT-safe path of <see cref="JsonWritableOptions{T}"/>).</summary>
[JsonSerializable(typeof(TestSettings))]
public sealed partial class TestSettingsContext : JsonSerializerContext
{
}

/// <summary>
/// Tier 5 of the compatibility helpers: style classes, <see cref="Visible"/>, resource aliases, converters,
/// <see cref="BindingProxy"/>, code templates, the view locator, and the app services (<see cref="ThemeService"/>,
/// <see cref="PackageFiles"/>, <see cref="JsonWritableOptions{T}"/>).
/// </summary>
public sealed class HelpersTests : ModernTest
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:m=\"urn:wpf-nt:modern\"";

    public sealed class OrdersViewModel
    {
        public string Title => "Orders";
    }

    public sealed class OrdersView : UserControl
    {
    }

    private sealed class Item : INotifyPropertyChanged
    {
        private bool _shown = true;

        public event PropertyChangedEventHandler PropertyChanged;

        public bool Shown
        {
            get => _shown;
            set { _shown = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shown))); }
        }

        public string Name { get; set; } = "proxied";
    }

    private Window Show(FrameworkElement content, object dataContext = null)
    {
        var window = new Window { Width = 400, Height = 300, WindowStyle = WindowStyle.None, Content = content, DataContext = dataContext };
        window.Show();
        DoEvents();
        return window;
    }

    private void Close(Window window)
    {
        window.Close();
        CloseWindows();
    }

    // ---- Title bars --------------------------------------------------------------------------------------------------

    [Test]
    public void TitleBar_ExtendsContentCaptionFromTheElementControlsInteractiveButtonsDrawn()
    {
        var back = new Button { Content = "Back", Width = 40 };
        var title = new TextBlock { Text = "Field Notes" };
        var search = new TextBox { Width = 120 };
        var titleBar = new StackPanel { Orientation = Orientation.Horizontal, Height = 48, Children = { back, title, search } };
        var root = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        root.Children.Add(titleBar);
        var window = new Window { Width = 600, Height = 400, Content = root };

        // WinUI's C#: window.ExtendsContentIntoTitleBar, SetTitleBar, AppWindow.
        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(titleBar);
        window.Show();
        DoEvents();
        try
        {
            System.Windows.Shell.WindowChrome chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(window);
            True(chrome is not null, "a WindowChrome");
            Equal(48.0, chrome.CaptionHeight + chrome.ResizeBorderThickness.Top);
            True(System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(back) && System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(search), "the title bar's controls get the pointer");
            True(!System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(title), "the title text is caption");

            // The caption buttons, over the top right corner.
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(root);
            System.Windows.Documents.Adorner[] adorners = layer?.GetAdorners(root);
            True(adorners is { Length: 1 }, "the caption buttons' adorner");
            var buttons = Descendants(adorners[0]).OfType<System.Windows.Controls.Primitives.ButtonBase>().ToArray();
            Equal(3, buttons.Length);
            Point closeAt = buttons[2].TranslatePoint(default, window);
            True(Math.Abs(closeAt.X + buttons[2].ActualWidth - window.ActualWidth) < 1 && closeAt.Y < 1, $"close at the top right: {closeAt}");

            // AppWindow: physical pixels; the title bar's room for the buttons.
            window.AppWindow.Resize(new SizeInt32(700, 500));
            DoEvents();
            Equal(700.0, window.Width);
            True(window.AppWindow.TitleBar.ExtendsContentIntoTitleBar && window.AppWindow.TitleBar.RightInset == 138, window.AppWindow.TitleBar.RightInset.ToString());
            True(back.XamlRoot is { RasterizationScale: 1.0 }, "XamlRoot");

            // InputNonClientPointerSource: passthrough rectangles make the elements under them interactive.
            var source = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
            Point titleAt = title.TranslatePoint(default, window);
            source.SetRegionRects(NonClientRegionKind.Passthrough, new[] { new RectInt32((int)titleAt.X, (int)titleAt.Y, (int)Math.Ceiling(title.ActualWidth), (int)Math.Ceiling(title.ActualHeight)) });
            True(System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(title), "a passthrough element gets the pointer");

            window.ExtendsContentIntoTitleBar = false;
            DoEvents();
            True(System.Windows.Shell.WindowChrome.GetWindowChrome(window) is null && layer.GetAdorners(root) is null, "back to the system title bar");
        }
        finally
        {
            Close(window);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject d in Descendants(child))
            {
                yield return d;
            }
        }
    }

    // ---- Styling ---------------------------------------------------------------------------------------------------

    [Test]
    public void Classes_MergeKeyedStylesOverTheImplicitOne()
    {
        const string xaml = """
            <StackPanel {0}>
              <StackPanel.Resources>
                <Style TargetType="TextBlock"><Setter Property="FontWeight" Value="Bold" /></Style>
                <Style x:Key="primary" TargetType="TextBlock"><Setter Property="Foreground" Value="Red" /></Style>
                <Style x:Key="TextBlock.large" TargetType="TextBlock"><Setter Property="FontSize" Value="30" /></Style>
                <Style x:Key="large" TargetType="Control"><Setter Property="FontSize" Value="20" /></Style>
              </StackPanel.Resources>
              <TextBlock x:Name="Styled" m:Classes.Names="primary large" Text="a" />
              <TextBlock x:Name="Plain" Text="b" />
              <Button x:Name="Button" m:Classes.Names="large primary" Content="c" />
            </StackPanel>
            """;
        var panel = (StackPanel)XamlReader.Parse(string.Format(xaml, Ns));
        Window window = Show(panel);
        try
        {
            var styled = (TextBlock)panel.FindName("Styled");
            var plain = (TextBlock)panel.FindName("Plain");
            var button = (Button)panel.FindName("Button");
            Equal(Colors.Red, ((SolidColorBrush)styled.Foreground).Color);
            Equal(30.0, styled.FontSize); // TextBlock.large before large
            Equal(FontWeights.Bold, styled.FontWeight); // over the implicit style
            Equal(FontWeights.Bold, plain.FontWeight);
            True(plain.Style is null or { } && DependencyPropertyHelper.GetValueSource(plain, FrameworkElement.StyleProperty).BaseValueSource != BaseValueSource.Local, "elements without classes keep their style");
            Equal(20.0, button.FontSize); // primary (a TextBlock style) skipped for a button

            Classes.SetNames(styled, "large");
            Equal(30.0, styled.FontSize);
            True(((SolidColorBrush)styled.Foreground).Color != Colors.Red, "primary removed");
            Classes.SetNames(styled, null);
            Equal(DependencyProperty.UnsetValue, styled.ReadLocalValue(FrameworkElement.StyleProperty)); // the implicit style again
            Equal(FontWeights.Bold, styled.FontWeight);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void Visible_IsTwoWayWithVisibility()
    {
        var item = new Item();
        var border = new Border();
        BindingOperations.SetBinding(border, Visible.IsVisibleProperty, new Binding(nameof(Item.Shown)) { Source = item });
        Equal(Visibility.Visible, border.Visibility);
        item.Shown = false;
        Equal(Visibility.Collapsed, border.Visibility);
        border.Visibility = Visibility.Visible;
        True(item.Shown, "Visibility back to the view model");
        border.Visibility = Visibility.Hidden;
        True(!Visible.GetIsVisible(border) && !item.Shown, "hidden is not visible");
    }

    [Test]
    public void ThemeDictionaries_FollowTheApplicationTheme()
    {
        const string xaml = """
            <ResourceDictionary {0}>
              <ResourceDictionary.MergedDictionaries>
                <m:ThemeDictionaries>
                  <m:ThemeDictionaries.Light>
                    <ResourceDictionary><Color x:Key="PageColor">White</Color><SolidColorBrush x:Key="PageBrush" Color="{{StaticResource PageColor}}" /></ResourceDictionary>
                  </m:ThemeDictionaries.Light>
                  <m:ThemeDictionaries.Dark>
                    <ResourceDictionary><Color x:Key="PageColor">Black</Color><SolidColorBrush x:Key="PageBrush" Color="{{StaticResource PageColor}}" /></ResourceDictionary>
                  </m:ThemeDictionaries.Dark>
                </m:ThemeDictionaries>
                <m:ResourceAliases>
                  <m:ResourceAlias x:Key="PageColor.Brush" Target="PageColor" AsBrush="True" Opacity="0.5" />
                </m:ResourceAliases>
              </ResourceDictionary.MergedDictionaries>
              <SolidColorBrush x:Key="Taken" Color="{{StaticResource PageColor}}" />
            </ResourceDictionary>
            """;
        Application app = Application.Current;
#pragma warning disable WPF0001
        ThemeMode before = app.ThemeMode;
        var resources = (ResourceDictionary)XamlReader.Parse(string.Format(xaml, Ns));
        app.Resources.MergedDictionaries.Add(resources);
        var page = new Border();
        page.SetResourceReference(Border.BackgroundProperty, "PageBrush");
        var alias = new Border();
        alias.SetResourceReference(Border.BackgroundProperty, "PageColor.Brush");
        Window window = Show(new StackPanel { Children = { page, alias } });
        try
        {
            app.ThemeMode = ThemeMode.Light;
            DoEvents();
            Equal(Colors.White, ((SolidColorBrush)page.Background).Color);
            Equal(Colors.White, ((SolidColorBrush)alias.Background).Color);
            Equal(0.5, alias.Background.Opacity);
            app.ThemeMode = ThemeMode.Dark;
            DoEvents();
            Equal(Colors.Black, ((SolidColorBrush)page.Background).Color);
            Equal(Colors.Black, ((SolidColorBrush)alias.Background).Color);

            // A dictionary read while the dark theme is on takes its values at once (StaticResource).
            var read = (ResourceDictionary)XamlReader.Parse(string.Format(xaml, Ns));
            Equal(Colors.Black, ((SolidColorBrush)read["Taken"]).Color);
        }
        finally
        {
            Close(window);
            app.ThemeMode = before;
            app.Resources.MergedDictionaries.Remove(resources);
        }
#pragma warning restore WPF0001
    }

    [Test]
    public void Notifications_MadeWithTheirConstructor()
    {
        Window window = Show(new Border());
        try
        {
            bool closed = false;
            var manager = new WindowNotificationManager(window) { Position = NotificationPosition.BottomRight };
            var saved = new Notification("Saved", "The file was saved.", NotificationType.Success, TimeSpan.Zero, onClose: () => closed = true);
            manager.Show(saved);
            NotificationHost host = NotificationHost.For(window);
            Equal(1, host.Shown.Count);
            Equal(InfoBarSeverity.Success, host.Shown[0].Severity);
            Equal(NotificationPosition.BottomRight, host.Position);
            saved.Close();
            True(closed && saved.IsClosed);
            Equal(0, host.Shown.Count);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void Notifications_MadeWithAnInitializer()
    {
        Window window = Show(new Border());
        try
        {
            var failed = new Notification { Title = "Failed", Message = "No space left.", Type = NotificationType.Error, Expiration = TimeSpan.Zero };
            new WindowNotificationManager(window).Show(failed);
            Equal(InfoBarSeverity.Error, NotificationHost.For(window).Shown.Single().Severity);
            Equal(NotificationType.Error, failed.Type);
            failed.Close();
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void PanelSpacing_AndBitmapsInCode()
    {
        var stack = new StackPanel { Spacing = 10, Children = { new Border { Height = 20 }, new Border { Height = 20 } } };
        var grid = new Grid { RowSpacing = 4, ColumnSpacing = 6 };
        Window window = Show(new StackPanel { Children = { stack, grid } });
        try
        {
            Equal(50.0, stack.ActualHeight);
            Equal(10.0, stack.Spacing);
            True(grid.RowSpacing == 4 && grid.ColumnSpacing == 6, "the grid's spacing");
        }
        finally
        {
            Close(window);
        }

        string file = Path.Combine(Path.GetTempPath(), "wpfnt-bitmap-" + Guid.NewGuid().ToString("N")[..8] + ".png");
        try
        {
            System.Windows.Media.Imaging.BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgra32, null, new byte[24], 12).Save(file);
            System.Windows.Media.Imaging.BitmapImage loaded = Bitmaps.Load(file);
            True(loaded.PixelWidth == 3 && loaded.PixelHeight == 2 && loaded.IsFrozen, "loaded and frozen");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public void ResourceAliases_TargetsInTheResourcesOfAnElement()
    {
        const string xaml = """
            <StackPanel {0}>
              <StackPanel.Resources>
                <ResourceDictionary>
                  <ResourceDictionary.MergedDictionaries>
                    <m:ResourceAliases><m:ResourceAlias x:Key="Ink.Brush" Target="Ink" AsBrush="True" /></m:ResourceAliases>
                  </ResourceDictionary.MergedDictionaries>
                  <Color x:Key="Ink">#FF102030</Color>
                </ResourceDictionary>
              </StackPanel.Resources>
              <Border Background="{{DynamicResource Ink.Brush}}" />
            </StackPanel>
            """;
        var panel = (StackPanel)XamlReader.Parse(string.Format(xaml, Ns));
        Window window = Show(panel);
        try
        {
            Equal(Color.FromRgb(0x10, 0x20, 0x30), ((SolidColorBrush)((Border)panel.Children[0]).Background).Color);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void ResourceAliases_FollowTheirTargets()
    {
        const string xaml = """
            <m:ResourceAliases {0}>
              <m:ResourceAlias x:Key="CardBackgroundBrush" Target="AliasSource" />
            </m:ResourceAliases>
            """;
        var aliases = (ResourceAliases)XamlReader.Parse(string.Format(xaml, Ns));
        aliases.Alias("SecondAlias", "CardBackgroundBrush"); // an alias of an alias
        Application app = Application.Current;
        var theme = new ResourceDictionary { ["AliasSource"] = new SolidColorBrush(Colors.Green) };
        app.Resources.MergedDictionaries.Add(theme);
        app.Resources.MergedDictionaries.Add(aliases);
        var card = new Border();
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundBrush");
        var second = new Border();
        second.SetResourceReference(Border.BackgroundProperty, "SecondAlias");
        Window window = Show(new StackPanel { Children = { card, second } });
        try
        {
            Equal(Colors.Green, ((SolidColorBrush)card.Background).Color);
            Equal(Colors.Green, ((SolidColorBrush)second.Background).Color);
            Equal(Colors.Green, ((SolidColorBrush)card.FindResource("CardBackgroundBrush")).Color); // StaticResource's lookup

            // A theme change: the theme's dictionary is replaced (as ThemeManager does).
            app.Resources.MergedDictionaries[app.Resources.MergedDictionaries.IndexOf(theme)] = new ResourceDictionary { ["AliasSource"] = new SolidColorBrush(Colors.Orange) };
            DoEvents();
            Equal(Colors.Orange, ((SolidColorBrush)card.Background).Color);
            Equal(Colors.Orange, ((SolidColorBrush)second.Background).Color);

            // A target's own value replaced: Refresh updates the aliases.
            app.Resources.MergedDictionaries.First(d => d.Contains("AliasSource"))["AliasSource"] = new SolidColorBrush(Colors.Blue);
            aliases.Refresh();
            DoEvents();
            Equal(Colors.Blue, ((SolidColorBrush)card.Background).Color);
            Equal(Colors.Blue, ((SolidColorBrush)second.Background).Color);
        }
        finally
        {
            Close(window);
            app.Resources.MergedDictionaries.Remove(aliases);
            foreach (ResourceDictionary d in app.Resources.MergedDictionaries.Where(d => d.Contains("AliasSource")).ToList())
            {
                app.Resources.MergedDictionaries.Remove(d);
            }
        }
    }

    // ---- Converters, proxy, templates ------------------------------------------------------------------------------

    private enum Status
    {
        Open,
        Shipped,
    }

    [Test]
    public void Converters_Convert()
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        Equal<object>(Visibility.Visible, Converters.BoolToVisibility.Convert(true, typeof(Visibility), null, c));
        Equal<object>(Visibility.Collapsed, Converters.BoolToVisibility.Convert(false, typeof(Visibility), null, c));
        Equal<object>(Visibility.Collapsed, Converters.BoolToVisibilityInverted.Convert(true, typeof(Visibility), null, c));
        Equal<object>(Visibility.Collapsed, Converters.NullToCollapsed.Convert(null, typeof(Visibility), null, c));
        Equal<object>(Visibility.Visible, Converters.NullToCollapsed.Convert("x", typeof(Visibility), null, c));
        Equal<object>(Visibility.Hidden, new BoolToVisibilityConverter { Hidden = true }.Convert(false, typeof(Visibility), null, c));
        Equal<object>(false, Converters.BoolToVisibility.ConvertBack(Visibility.Collapsed, typeof(bool), null, c));
        Equal<object>(true, Converters.IsNull.Convert(null, typeof(bool), null, c));
        Equal<object>(true, Converters.IsNotNull.Convert(1, typeof(bool), null, c));
        Equal<object>(false, Converters.Not.Convert(true, typeof(bool), null, c));
        Equal<object>(true, Converters.Not.ConvertBack(false, typeof(bool), null, c));
        Equal<object>(true, Converters.Not.Convert(0, typeof(bool), null, c));
        Equal<object>(false, Converters.Not.Convert(3, typeof(bool), null, c));
        Equal<object>(true, Converters.Not.Convert(null, typeof(bool), null, c));
        Equal<object>(false, Converters.Not.Convert("x", typeof(bool), null, c));
        Equal<object>(true, Converters.And.Convert(new object[] { true, true }, typeof(bool), null, c));
        Equal<object>(false, Converters.And.Convert(new object[] { true, false }, typeof(bool), null, c));
        Equal<object>(true, Converters.Or.Convert(new object[] { false, true }, typeof(bool), null, c));
        Equal<object>(true, Converters.EqualsParameter.Convert(Status.Shipped, typeof(bool), "Shipped", c)); // enum against text
        Equal<object>(Status.Shipped, Converters.EqualsParameter.ConvertBack(true, typeof(Status), "Shipped", c)); // a radio button
        Equal<object>(Binding.DoNothing, Converters.EqualsParameter.ConvertBack(false, typeof(Status), "Shipped", c));
        Equal<object>(true, Converters.NotEqualsParameter.Convert(Status.Open, typeof(bool), "Shipped", c));
        Equal<object>(true, Converters.StringIsNullOrEmpty.Convert(string.Empty, typeof(bool), null, c));
        Equal<object>(true, new StringIsNullOrEmptyConverter { WhiteSpace = true }.Convert("  ", typeof(bool), null, c));
        var count = new FuncValueConverter<int, string>(n => $"{n} items", s => int.Parse(s.Split(' ')[0], c));
        Equal<object>("3 items", count.Convert(3, typeof(string), null, c));
        Equal<object>(4, count.ConvertBack("4 items", typeof(int), null, c));
        Equal(new Uri("pack://application:,,,/Assets/logo.png"), AppPackageUriConverter.ToPackUri("ms-appx:///Assets/logo.png"));
        Equal<object>("pack://application:,,,/Assets/x.png", Converters.AppPackageUri.Convert("ms-appx:///Assets/x.png", typeof(string), null, c));
        Uri local = AppPackageUriConverter.ToPackUri("ms-appdata:///local/cache/x.png");
        True(local.IsFile && local.LocalPath.EndsWith(Path.Combine("cache", "x.png"), StringComparison.Ordinal)
            && local.LocalPath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StringComparison.OrdinalIgnoreCase), local.ToString());
    }

    [Test]
    public void BindingProxy_BindsOutsideTheTree()
    {
        var item = new Item();
        var proxy = new BindingProxy();
        var grid = new Grid { Resources = { ["Proxy"] = proxy } };
        BindingOperations.SetBinding(proxy, BindingProxy.DataProperty, new Binding());
        Window window = Show(grid, item);
        try
        {
            DoEvents();
            Equal<object>(item, ((BindingProxy)grid.FindResource("Proxy")).Data); // the resource got the data context
            var outside = new TextBlock(); // not in the tree
            outside.SetBinding(TextBlock.TextProperty, new Binding("Data.Name") { Source = proxy });
            Equal("proxied", outside.Text);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void Templates_CodeSelectorAndViewLocator()
    {
        var selector = new CodeDataTemplateSelector()
            .Add<int>(n => new Border { Tag = "number" + n })
            .Add(item => item is string s && s.StartsWith('!'), item => new Border { Tag = "alert" })
            .Default(item => new Border { Tag = "other" });
        var items = new ItemsControl { ItemsSource = new object[] { 7, "!x", "plain" }, ItemTemplateSelector = selector };
        var content = new ContentControl { Content = new OrdersViewModel(), ContentTemplateSelector = ViewLocator.Default };
        Window window = Show(new StackPanel { Children = { items, content } });
        try
        {
            string[] tags = Enumerable.Range(0, 3)
                .Select(i => (ContentPresenter)items.ItemContainerGenerator.ContainerFromIndex(i))
                .Select(p => (string)((Border)((Decorator)VisualTreeHelper.GetChild(p, 0)).Child).Tag).ToArray();
            Equal("number7,alert,other", string.Join(",", tags));

            Equal(typeof(OrdersView), ViewLocator.Default.ViewTypeOf(typeof(OrdersViewModel)));
            var presenter = (ContentPresenter)VisualTreeHelper.GetChild(content, 0);
            var view = (OrdersView)((Decorator)VisualTreeHelper.GetChild(presenter, 0)).Child;
            True(view.DataContext is OrdersViewModel, "the view model is the view's data context");
            True(ViewLocator.Default.CreateView(new OrdersViewModel()) is OrdersView { DataContext: OrdersViewModel }, "CreateView");
        }
        finally
        {
            Close(window);
        }
    }

    // ---- Services --------------------------------------------------------------------------------------------------

    [Test]
    public void ThemeService_SetsTheVariantOfTheFamily()
    {
        Application app = Application.Current;
        ThemeMode before = app.ThemeMode;
        var service = new ThemeService();
        int changes = 0;
        service.ThemeChanged += (s, e) => changes++;
        try
        {
            app.ThemeMode = ThemeMode.None;
            service.Theme = AppTheme.Dark;
            Equal("Dark", app.ThemeMode.Value); // Fluent for an application without a theme mode
            True(service.IsDark, "dark");
            service.Family = "Android";
            Equal("Android.Dark", app.ThemeMode.Value);
            service.Theme = AppTheme.System;
            Equal("Android", app.ThemeMode.Value);
            Equal(AppTheme.System, service.Theme);
            service.Theme = AppTheme.Light;
            Equal("Android.Light", app.ThemeMode.Value);
            True(!service.IsDark, "light");
            True(changes >= 3, $"ThemeChanged: {changes}");
            Equal("iOS.Dark", ThemeService.ModeFor("iOS", AppTheme.Dark));
            Equal("Native", ThemeService.ModeFor("Native", AppTheme.System));
            Equal("Light", ThemeService.ModeFor("Native", AppTheme.Light)); // Fluent on the desktops
        }
        finally
        {
            app.ThemeMode = before;
            DoEvents();
        }
    }

    [Test]
    public void PackageFiles_ReadFilesNextToTheApplication()
    {
        string relative = "wpfnt-package-" + Guid.NewGuid().ToString("N") + ".json";
        string file = Path.Combine(AppContext.BaseDirectory, relative);
        File.WriteAllText(file, "{\"ok\":true}");
        try
        {
            True(PackageFiles.Exists(relative), "exists");
            Equal("{\"ok\":true}", PackageFiles.ReadAllText(relative));
            Equal("{\"ok\":true}", PackageFiles.ReadAllText("ms-appx:///" + relative));
            Equal("{\"ok\":true}", PackageFiles.ReadAllTextAsync(relative).Result);
            True(!PackageFiles.Exists("missing-" + relative), "missing");
            True(Throws<FileNotFoundException>(() => PackageFiles.OpenRead("missing-" + relative)) is not null, "throws");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public void WritableOptions_PersistAndReload()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wpfnt-options-" + Guid.NewGuid().ToString("N"));
        var store = new FileOptionsStore(folder);
        try
        {
            var options = new JsonWritableOptions<TestSettings>("settings", TestSettingsContext.Default.TestSettings, store);
            Equal("default", options.Value.Name);
            int changed = 0;
            options.Changed += (s, e) => changed++;
            options.Update(s =>
            {
                s.Name = "saved";
                s.Count = 3;
            });
            Equal(1, changed);
            True(File.Exists(store.PathOf("settings")), "written");
            Equal("saved", new JsonWritableOptions<TestSettings>("settings", TestSettingsContext.Default.TestSettings, store).Value.Name);

            File.WriteAllText(store.PathOf("broken"), "{ not json");
            Equal("default", new JsonWritableOptions<TestSettings>("broken", TestSettingsContext.Default.TestSettings, store).Value.Name);

            File.WriteAllText(store.PathOf("strings"), "{\"Name\":\"n\",\"Count\":\"42\"}");
            Equal(42, new JsonWritableOptions<TestSettings>("strings", options: null, store).Value.Count); // numbers as strings (reflection)
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
