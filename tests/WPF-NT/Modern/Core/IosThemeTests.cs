// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The iOS theme (PresentationFramework.iOS, docs/themes/IOS.md): its two dictionaries load and define the styles,
/// brushes and modern palette names; standard controls get the iOS look (44-pt rows, switches, segmented controls,
/// inset-grouped lists); and galleries of every control in light and dark, tablet and phone sized, are snapshotted to
/// artifacts/snapshots/modern/iOS.
/// </summary>
public sealed class IosThemeTests : ModernTest
{
    private const string Light = "pack://application:,,,/PresentationFramework.iOS;component/Themes/iOS.Light.xaml";
    private const string Dark = "pack://application:,,,/PresentationFramework.iOS;component/Themes/iOS.Dark.xaml";

    /// <summary>A record shown by the gallery's data grid and grid view.</summary>
    public sealed class Contact
    {
        public string Name { get; set; }

        public string Role { get; set; }

        public string City { get; set; }

        public bool Favorite { get; set; }
    }

    private static ResourceDictionary Theme(bool dark) => new() { Source = new Uri(dark ? Dark : Light, UriKind.Absolute) };

    /// <summary>Shows <paramref name="content"/> in a window themed with the iOS dictionary (light or dark).</summary>
    private HeadlessWindow HostThemed(FrameworkElement content, double width, double height, bool dark)
    {
        HeadlessWindow headless = Host(content, width, height, dark);
        Window window = Window.GetWindow(content);
        ResourceDictionary theme = Theme(dark);
        window.Resources.MergedDictionaries.Add(theme);
        window.Background = (Brush)theme["iOS.SystemGroupedBackground"];
        window.Foreground = (Brush)theme["iOS.Label"];
        window.FontFamily = (FontFamily)theme["iOS.FontFamily"];
        window.FontSize = (double)theme["iOS.BodyFontSize"];
        DoEvents();
        return headless;
    }

    private static T Find<T>(DependencyObject root, string name) where T : DependencyObject => (T)LogicalTreeHelper.FindLogicalNode(root, name);

    private static List<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(Descendants<T>(child));
        }

        return found;
    }

    private static Color BrushColor(ResourceDictionary theme, string key) => ((SolidColorBrush)theme[key]).Color;

    // ------------------------------------------------------------------------------------------------ dictionaries

    /// <summary>Both dictionaries load by pack URI and define the same keys: styles, brushes, type scale.</summary>
    [Test]
    public void DictionariesLoad()
    {
        ResourceDictionary light = Theme(false), dark = Theme(true);
        var lightKeys = light.Keys.Cast<object>().Select(k => k.ToString()).ToHashSet();
        var darkKeys = dark.Keys.Cast<object>().Select(k => k.ToString()).ToHashSet();
        True(lightKeys.SetEquals(darkKeys), $"same keys (light only: {string.Join(", ", lightKeys.Except(darkKeys))}; dark only: {string.Join(", ", darkKeys.Except(lightKeys))})");
        foreach (string key in new[] { "Switch", "Segmented", "SegmentedItem", "PlainButton", "GrayButton", "TintedButton", "FilledButton", "CapsuleButton", "DestructiveButton", "InsetGroupedList", "NavigationList", "PlainList", "SidebarList", "SearchBox", "InsetGroup", "LargeTitle", "Body", "Footnote", "SectionHeader" })
        {
            True(light[key] is Style && dark[key] is Style, $"style {key}");
        }

        foreach (Type type in new[] { typeof(Button), typeof(ToggleButton), typeof(RepeatButton), typeof(CheckBox), typeof(RadioButton), typeof(TextBox), typeof(PasswordBox), typeof(RichTextBox), typeof(ComboBox), typeof(ComboBoxItem), typeof(ListBox), typeof(ListBoxItem), typeof(ListView), typeof(ListViewItem), typeof(GridViewColumnHeader), typeof(TreeView), typeof(TreeViewItem), typeof(TabControl), typeof(TabItem), typeof(Menu), typeof(MenuItem), typeof(ContextMenu), typeof(ToolTip), typeof(ScrollBar), typeof(ScrollViewer), typeof(Slider), typeof(ProgressBar), typeof(Expander), typeof(GroupBox), typeof(Calendar), typeof(DatePicker), typeof(DataGrid), typeof(DataGridRow), typeof(DataGridCell), typeof(DataGridColumnHeader), typeof(StatusBar), typeof(ToolBar), typeof(Separator), typeof(Window), typeof(System.Windows.Documents.Hyperlink), typeof(Label) })
        {
            True(light[type] is Style s && s.TargetType == type && dark[type] is Style, $"implicit style for {type.Name}");
        }

        Equal(Color.FromRgb(0x00, 0x7A, 0xFF), BrushColor(light, "iOS.Tint"));
        Equal(Color.FromRgb(0x0A, 0x84, 0xFF), BrushColor(dark, "iOS.Tint"));
        Equal(Color.FromRgb(0xF2, 0xF2, 0xF7), BrushColor(light, "iOS.SystemGroupedBackground"));
        Equal(Color.FromRgb(0x1C, 0x1C, 0x1E), BrushColor(dark, "iOS.SecondarySystemGroupedBackground"));
        Equal(Color.FromRgb(0x34, 0xC7, 0x59), BrushColor(light, "iOS.SwitchOn"));
        Equal(17d, (double)light["iOS.BodyFontSize"]);
        Equal(34d, (double)dark["iOS.LargeTitleFontSize"]);
        Equal(false, (bool)light["iOS.IsDark"]);
        Equal(true, (bool)dark["iOS.IsDark"]);
    }

    /// <summary>The dictionaries define the modern controls' palette names in iOS colors.</summary>
    [Test]
    public void ModernPaletteFollowsTheme()
    {
        ResourceDictionary light = Theme(false), dark = Theme(true);
        Equal(Color.FromRgb(0x00, 0x7A, 0xFF), (Color)light["ChipLabel.Primary"]);
        Equal(Color.FromRgb(0x34, 0xC7, 0x59), (Color)light["ChipLabel.Success"]);
        Equal(Color.FromRgb(0xFF, 0x45, 0x3A), (Color)dark["KpiPanel.Danger"]);
        Equal(Color.FromRgb(0x1C, 0x1C, 0x1E), (Color)dark["KpiPanel.Background"]);

        foreach (bool isDark in new[] { false, true })
        {
            var chip = new ChipLabel { Text = "Active", Tone = ChipTone.Primary };
            HostThemed(new StackPanel { Children = { chip } }, 200, 80, isDark);
            Equal(isDark ? Color.FromRgb(0x0A, 0x84, 0xFF) : Color.FromRgb(0x00, 0x7A, 0xFF), ModernTheme.Get(chip, "ChipLabel.Primary", "#000000", "#000000"));
            CloseWindows();
        }
    }

    // ------------------------------------------------------------------------------------------------ controls

    /// <summary>Buttons, fields and rows are at least 44 high; the filled and default buttons are tinted.</summary>
    [Test]
    public void TouchTargetsAndButtonLooks()
    {
        var plain = new Button { Content = "OK" };
        var filled = new Button { Content = "Go" };
        var deflt = new Button { Content = "Save", IsDefault = true };
        var text = new TextBox();
        var combo = new ComboBox { Items = { "One", "Two" }, SelectedIndex = 0 };
        var list = new ListBox { Items = { "Alpha", "Beta" }, SelectedIndex = 0 };
        var panel = new StackPanel { Children = { plain, filled, deflt, text, combo, list } };
        HostThemed(panel, 300, 600, dark: false);
        filled.Style = (Style)filled.FindResource("FilledButton");
        DoEvents();
        foreach (FrameworkElement e in new FrameworkElement[] { plain, filled, deflt, text, combo })
        {
            True(e.ActualHeight >= 44, $"{e.GetType().Name} height {e.ActualHeight}");
        }

        var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
        True(item.ActualHeight >= 44, $"row height {item.ActualHeight}");
        Equal(Color.FromRgb(0x00, 0x7A, 0xFF), ((SolidColorBrush)filled.Background).Color);
        Equal(Color.FromRgb(0x00, 0x7A, 0xFF), ((SolidColorBrush)deflt.Background).Color);
        Equal(Colors.White, ((SolidColorBrush)deflt.Foreground).Color);
        Equal(Color.FromRgb(0x00, 0x7A, 0xFF), ((SolidColorBrush)plain.Foreground).Color);
        Border fill = Descendants<Border>(plain).First();
        Equal(new CornerRadius(10), fill.CornerRadius);
    }

    /// <summary>The Switch style: 51 x 31 track, green when on, the thumb slides to the right edge.</summary>
    [Test]
    public void SwitchToggles()
    {
        var toggle = new CheckBox { Content = "Wi-Fi", IsChecked = false, HorizontalAlignment = HorizontalAlignment.Left };
        HeadlessWindow window = HostThemed(new StackPanel { Children = { toggle } }, 300, 100, dark: false);
        toggle.Style = (Style)toggle.FindResource("Switch");
        DoEvents();
        var track = Descendants<Grid>(toggle).First(g => g.Name == "Switch");
        Equal(51d, track.ActualWidth);
        Equal(31d, track.ActualHeight);
        Point center = PointIn(track, new Point(25, 15));
        Point trailing = PointIn(track, new Point(42, 15));
        Color off = PixelAt(window, (int)trailing.X, (int)trailing.Y);
        True(off.G < 0xF5 && Math.Abs(off.R - off.G) < 8, $"off track is gray: {off}");

        window.Click(trailing.X, trailing.Y);
        Wait(400);
        Equal(true, toggle.IsChecked);
        Point leading = PointIn(track, new Point(10, 15));
        Color on = PixelAt(window, (int)leading.X, (int)leading.Y);
        True(on.G > 0xB0 && on.R < 0x70, $"on track is green: {on}");
        Point thumb = PointIn(track, new Point(51 - 15, 15));
        Color knob = PixelAt(window, (int)thumb.X, (int)thumb.Y);
        True(knob.R > 0xF0 && knob.G > 0xF0 && knob.B > 0xF0, $"thumb at the right: {knob}");

        // The thumb slides with a transform animation (drawn by the composition engine), and back.
        Border thumbPart = Descendants<Border>(toggle).First(b => b.Name == "Thumb");
        Equal(20d, ((TranslateTransform)thumbPart.RenderTransform).X);
        window.Click(trailing.X, trailing.Y);
        Wait(400);
        Equal(false, toggle.IsChecked);
        Equal(0d, ((TranslateTransform)thumbPart.RenderTransform).X);
        knob = PixelAt(window, (int)leading.X + 4, (int)leading.Y);
        True(knob.R > 0xF0 && knob.G > 0xF0 && knob.B > 0xF0, $"thumb back at the left: {knob}");
        off = PixelAt(window, (int)trailing.X, (int)trailing.Y);
        True(off.G < 0xF5 && Math.Abs(off.R - off.G) < 8, $"off track is gray again: {off}");
    }

    /// <summary>The selected row of an inset-grouped list shows a tinted checkmark; segmented tabs raise the selected one.</summary>
    [Test]
    public void ListCheckmarkAndSegments()
    {
        var list = new ListBox { Items = { "Alpha", "Beta", "Gamma" }, SelectedIndex = 1, Width = 260 };
        var tabs = new TabControl { Items = { new TabItem { Header = "One", Content = "1" }, new TabItem { Header = "Two", Content = "2" } }, SelectedIndex = 0 };
        HostThemed(new StackPanel { Children = { list, tabs } }, 300, 300, dark: true);
        System.Windows.Shapes.Path Check(int index) => Descendants<System.Windows.Shapes.Path>((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index)).First(p => p.Name == "Check");
        Equal(Visibility.Collapsed, Check(0).Visibility);
        Equal(Visibility.Visible, Check(1).Visibility);
        Border Pill(int index) => Descendants<Border>((TabItem)tabs.Items[index]).First(b => b.Name == "Pill");
        Equal(Visibility.Visible, Pill(0).Visibility);
        Equal(Visibility.Hidden, Pill(1).Visibility);
        Equal(Color.FromRgb(0x63, 0x63, 0x66), ((SolidColorBrush)Pill(0).Background).Color);
    }

    // ------------------------------------------------------------------------------------------------ galleries

    private const string Xmlns = """xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" """;

    private static readonly string TabletXaml = $$"""
        <Grid {{Xmlns}}>
          <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
          </Grid.RowDefinitions>
          <!-- Navigation bar: toolbar with bar buttons, large title, menu. -->
          <StackPanel Background="{DynamicResource iOS.BarBackground}">
            <ToolBarTray Background="Transparent">
              <ToolBar Band="0">
                <Button Content="Edit" />
                <Separator />
                <ToggleButton Content="Bold" IsChecked="True" FontWeight="Bold" />
                <ToggleButton Content="Italic" FontStyle="Italic" />
                <Separator />
                <Button Content="Share" />
              </ToolBar>
            </ToolBarTray>
            <Grid Margin="20,0,20,8">
              <TextBlock Style="{DynamicResource LargeTitle}" Text="Gallery" />
              <Menu HorizontalAlignment="Right" VerticalAlignment="Center" Background="Transparent" BorderThickness="0">
                <MenuItem Header="File" />
                <MenuItem Header="View" />
                <MenuItem Header="Help" IsEnabled="False" />
              </Menu>
            </Grid>
            <Border Height="1" Background="{DynamicResource iOS.Separator}" />
          </StackPanel>

          <Grid Grid.Row="1" Margin="20,0,20,16">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="*" />
              <ColumnDefinition Width="24" />
              <ColumnDefinition Width="*" />
            </Grid.ColumnDefinitions>

            <StackPanel>
              <TextBlock Style="{DynamicResource SectionHeader}" Text="BUTTONS" />
              <Border Style="{DynamicResource InsetGroup}" Padding="16,14,16,14">
                <StackPanel>
                  <WrapPanel>
                    <Button Style="{DynamicResource FilledButton}" Content="Filled" Margin="0,0,10,10" />
                    <Button Style="{DynamicResource TintedButton}" Content="Tinted" Margin="0,0,10,10" />
                    <Button Style="{DynamicResource GrayButton}" Content="Gray" Margin="0,0,10,10" />
                    <Button Style="{DynamicResource PlainButton}" Content="Plain" Margin="0,0,10,10" />
                    <Button Style="{DynamicResource DestructiveButton}" Content="Delete" Margin="0,0,10,10" />
                  </WrapPanel>
                  <WrapPanel>
                    <Button Content="Default" IsDefault="True" Margin="0,0,10,10" />
                    <Button Content="Button" Margin="0,0,10,10" />
                    <Button Content="Disabled" IsEnabled="False" Margin="0,0,10,10" />
                    <ToggleButton Content="Toggle" IsChecked="True" Margin="0,0,10,10" />
                    <RepeatButton Content="Repeat" Margin="0,0,10,10" />
                  </WrapPanel>
                  <Button Style="{DynamicResource CapsuleButton}" Content="Continue" />
                </StackPanel>
              </Border>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="SETTINGS" />
              <Border Style="{DynamicResource InsetGroup}">
                <StackPanel>
                  <CheckBox Style="{DynamicResource Switch}" Content="Wi-Fi" IsChecked="True" Margin="16,0,16,0" />
                  <Border Height="1" Margin="16,0,0,0" Background="{DynamicResource iOS.Separator}" />
                  <CheckBox Style="{DynamicResource Switch}" Content="Bluetooth" Margin="16,0,16,0" />
                  <Border Height="1" Margin="16,0,0,0" Background="{DynamicResource iOS.Separator}" />
                  <ToggleButton Style="{DynamicResource Switch}" Content="Airplane Mode (disabled)" IsChecked="True" IsEnabled="False" Margin="16,0,16,0" />
                </StackPanel>
              </Border>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="CHECKBOXES AND CHOICES" />
              <Border Style="{DynamicResource InsetGroup}">
                <StackPanel>
                  <WrapPanel Margin="16,0,16,0">
                    <CheckBox Content="On" IsChecked="True" Margin="0,0,18,0" />
                    <CheckBox Content="Off" Margin="0,0,18,0" />
                    <CheckBox Content="Mixed" IsThreeState="True" IsChecked="{x:Null}" Margin="0,0,18,0" />
                    <CheckBox Content="Disabled" IsChecked="True" IsEnabled="False" />
                  </WrapPanel>
                  <Border Height="1" Margin="16,0,0,0" Background="{DynamicResource iOS.Separator}" />
                  <RadioButton Content="Automatic" IsChecked="True" BorderThickness="0,0,0,1" />
                  <RadioButton Content="Light" BorderThickness="0,0,0,1" />
                  <RadioButton Content="Dark (disabled)" IsEnabled="False" />
                </StackPanel>
              </Border>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="TEXT FIELDS" />
              <TextBox Style="{DynamicResource SearchBox}" Tag="Search" Margin="0,0,0,10" />
              <Grid>
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width="*" />
                  <ColumnDefinition Width="10" />
                  <ColumnDefinition Width="*" />
                </Grid.ColumnDefinitions>
                <Grid.RowDefinitions>
                  <RowDefinition Height="Auto" />
                  <RowDefinition Height="10" />
                  <RowDefinition Height="Auto" />
                  <RowDefinition Height="10" />
                  <RowDefinition Height="Auto" />
                </Grid.RowDefinitions>
                <TextBox Text="Jane Appleseed" />
                <TextBox Grid.Column="2" Tag="Email (placeholder)" />
                <PasswordBox Grid.Row="2" Password="secret" />
                <TextBox Grid.Row="2" Grid.Column="2" Text="Disabled" IsEnabled="False" />
                <ComboBox Grid.Row="4" SelectedIndex="1">
                  <ComboBoxItem Content="Small" />
                  <ComboBoxItem Content="Medium" />
                  <ComboBoxItem Content="Large" />
                </ComboBox>
                <DatePicker x:Name="Date" Grid.Row="4" Grid.Column="2" />
              </Grid>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="SLIDERS AND PROGRESS" />
              <Border Style="{DynamicResource InsetGroup}" Padding="16,6,16,16">
                <StackPanel>
                  <Slider Value="60" Maximum="100" />
                  <Slider Value="30" Maximum="100" IsEnabled="False" />
                  <ProgressBar Value="40" Margin="0,12,0,0" />
                  <TextBlock Style="{DynamicResource Footnote}" Foreground="{DynamicResource iOS.SecondaryLabel}" Text="Downloading 4 of 10" Margin="0,8,0,0" />
                </StackPanel>
              </Border>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="MODERN CONTROLS" />
              <StackPanel x:Name="Modern" />
            </StackPanel>

            <StackPanel Grid.Column="2">
              <TextBlock Style="{DynamicResource SectionHeader}" Text="SEGMENTED CONTROL AND TABS" />
              <ListBox Style="{DynamicResource Segmented}" SelectedIndex="1" HorizontalAlignment="Stretch">
                <ListBoxItem Content="Day" />
                <ListBoxItem Content="Week" />
                <ListBoxItem Content="Month" />
                <ListBoxItem Content="Year" />
              </ListBox>
              <TabControl Margin="0,12,0,0" SelectedIndex="0">
                <TabItem Header="Inbox">
                  <ListBox x:Name="Mail" SelectedIndex="0">
                    <ListBoxItem Content="Inset grouped list" />
                    <ListBoxItem Content="Selected row has a checkmark" />
                    <ListBoxItem Content="Disabled row" IsEnabled="False" />
                  </ListBox>
                </TabItem>
                <TabItem Header="Sent" />
                <TabItem Header="Drafts" />
              </TabControl>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="NAVIGATION LIST" />
              <ListBox Style="{DynamicResource NavigationList}" SelectedIndex="1">
                <ListBoxItem Content="General" />
                <ListBoxItem Content="Display &amp; Brightness" />
                <ListBoxItem Content="Privacy &amp; Security" />
              </ListBox>

              <Expander Header="Expander" IsExpanded="True" Margin="0,22,0,0">
                <TextBlock Style="{DynamicResource SecondaryText}" Text="Disclosure content; the chevron turns down." />
              </Expander>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="CALENDAR AND OUTLINE" />
              <Grid>
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width="Auto" />
                  <ColumnDefinition Width="12" />
                  <ColumnDefinition Width="*" />
                </Grid.ColumnDefinitions>
                <Calendar x:Name="Cal" HorizontalAlignment="Left" />
                <TreeView Grid.Column="2">
                  <TreeViewItem Header="Library" IsExpanded="True">
                    <TreeViewItem Header="Recents" IsSelected="True" />
                    <TreeViewItem Header="Shared" />
                  </TreeViewItem>
                  <TreeViewItem Header="Albums">
                    <TreeViewItem Header="Travel" />
                  </TreeViewItem>
                  <TreeViewItem Header="Trash" />
                </TreeView>
              </Grid>

              <TextBlock Style="{DynamicResource SectionHeader}" Text="DATA GRID" />
              <DataGrid x:Name="Grid" AutoGenerateColumns="False" IsReadOnly="True">
                <DataGrid.Columns>
                  <DataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*" />
                  <DataGridTextColumn Header="Role" Binding="{Binding Role}" Width="*" />
                  <DataGridTextColumn Header="City" Binding="{Binding City}" Width="*" SortDirection="Ascending" />
                </DataGrid.Columns>
              </DataGrid>

              <GroupBox Header="GROUP BOX" Margin="0,22,0,0">
                <TextBlock Style="{DynamicResource Body}" Text="Header above, content in an inset group." />
              </GroupBox>
            </StackPanel>
          </Grid>

          <StatusBar Grid.Row="2">
            <StatusBarItem Content="3 items" />
            <Separator />
            <StatusBarItem Content="Synced just now" />
          </StatusBar>
        </Grid>
        """;

    private static readonly string PhoneXaml = $$$"""
        <TabControl {{{Xmlns}}} TabStripPlacement="Bottom" SelectedIndex="0">
          <TabItem>
            <TabItem.Header>
              <StackPanel>
                <Path Data="M 4,6 L 20,6 M 4,11 L 20,11 M 4,16 L 20,16 M 1.5,6 L 1.6,6 M 1.5,11 L 1.6,11 M 1.5,16 L 1.6,16" Stroke="{Binding Foreground, RelativeSource={RelativeSource AncestorType=TabItem}}" StrokeThickness="1.8"
                      StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Width="24" Height="22" HorizontalAlignment="Center" Margin="0,4,0,2" />
                <TextBlock Text="Settings" HorizontalAlignment="Center" />
              </StackPanel>
            </TabItem.Header>
            <ScrollViewer VerticalScrollBarVisibility="Auto">
              <StackPanel Margin="16,8,16,24">
                <TextBlock Style="{DynamicResource LargeTitle}" Text="Settings" Margin="4,8,0,10" />
                <TextBox Style="{DynamicResource SearchBox}" Tag="Search" />
                <Border Style="{DynamicResource InsetGroup}" Margin="0,20,0,0">
                  <StackPanel>
                    <CheckBox Style="{DynamicResource Switch}" Content="Airplane Mode" Margin="16,0,16,0" />
                    <Border Height="1" Margin="16,0,0,0" Background="{DynamicResource iOS.Separator}" />
                    <CheckBox Style="{DynamicResource Switch}" Content="Wi-Fi" IsChecked="True" Margin="16,0,16,0" />
                    <Border Height="1" Margin="16,0,0,0" Background="{DynamicResource iOS.Separator}" />
                    <CheckBox Style="{DynamicResource Switch}" Content="Bluetooth" IsChecked="True" Margin="16,0,16,0" />
                  </StackPanel>
                </Border>
                <TextBlock Style="{DynamicResource SectionHeader}" Text="GENERAL" />
                <ListBox Style="{DynamicResource NavigationList}">
                  <ListBoxItem Content="General" />
                  <ListBoxItem Content="Display &amp; Brightness" />
                  <ListBoxItem Content="Notifications" />
                  <ListBoxItem Content="Privacy &amp; Security" />
                </ListBox>
                <TextBlock Style="{DynamicResource SectionHeader}" Text="APPEARANCE" />
                <ListBox Style="{DynamicResource Segmented}" SelectedIndex="0" HorizontalAlignment="Stretch">
                  <ListBoxItem Content="Light" />
                  <ListBoxItem Content="Dark" />
                  <ListBoxItem Content="Automatic" />
                </ListBox>
                <TextBlock Style="{DynamicResource SectionHeader}" Text="TEXT SIZE" />
                <Border Style="{DynamicResource InsetGroup}" Padding="16,0,16,0">
                  <Slider Value="45" Maximum="100" />
                </Border>
                <TextBlock Style="{DynamicResource SectionFooter}" Text="Apps that support Dynamic Type adjust to your preferred reading size." />
                <Button Style="{DynamicResource CapsuleButton}" Content="Continue" Margin="0,24,0,10" />
                <Button Style="{DynamicResource PlainButton}" Content="Not Now" HorizontalAlignment="Center" />
              </StackPanel>
            </ScrollViewer>
          </TabItem>
          <TabItem>
            <TabItem.Header>
              <StackPanel>
                <Path Data="M 10,2 A 7,7 0 1 1 9.99,2 Z M 15,15 L 21,21" Stroke="{Binding Foreground, RelativeSource={RelativeSource AncestorType=TabItem}}" StrokeThickness="1.8"
                      StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Width="24" Height="22" HorizontalAlignment="Center" Margin="0,4,0,2" />
                <TextBlock Text="Search" HorizontalAlignment="Center" />
              </StackPanel>
            </TabItem.Header>
          </TabItem>
          <TabItem>
            <TabItem.Header>
              <StackPanel>
                <Path Data="M 12,3 A 4.5,4.5 0 1 1 11.99,3 Z M 3,21 C 3,15 21,15 21,21" Stroke="{Binding Foreground, RelativeSource={RelativeSource AncestorType=TabItem}}" StrokeThickness="1.8"
                      StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Width="24" Height="22" HorizontalAlignment="Center" Margin="0,4,0,2" />
                <TextBlock Text="Profile" HorizontalAlignment="Center" />
              </StackPanel>
            </TabItem.Header>
          </TabItem>
        </TabControl>
        """;

    private static FrameworkElement Tablet()
    {
        var root = (FrameworkElement)XamlReader.Parse(TabletXaml);
        Find<DataGrid>(root, "Grid").ItemsSource = new[]
        {
            new Contact { Name = "Maya Chen", Role = "Account lead", City = "Austin" },
            new Contact { Name = "Leo Martin", Role = "Designer", City = "Berlin" },
            new Contact { Name = "Ana Silva", Role = "Engineer", City = "Lisbon" },
        };
        ((DataGrid)Find<DataGrid>(root, "Grid")).SelectedIndex = 1;
        var date = new DateTime(2026, 12, 9);
        Find<DatePicker>(root, "Date").SelectedDate = date;
        Calendar cal = Find<Calendar>(root, "Cal");
        cal.DisplayDate = date;
        cal.SelectedDate = date;

        var segments = new SegmentedButton { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        foreach (string text in new[] { "List", "Board", "Calendar" })
        {
            segments.Items.Add(new Segment { Text = text });
        }

        segments.SelectedIndex = 0;
        StackPanel modern = Find<StackPanel>(root, "Modern");
        modern.Children.Add(new WrapPanel
        {
            Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                segments,
                new ChipLabel { Text = "Active", Tone = ChipTone.Success, ShowDot = true, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                new ChipLabel { Text = "Primary", Tone = ChipTone.Primary, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                new ChipLabel { Text = "Overdue", Tone = ChipTone.Danger, VerticalAlignment = VerticalAlignment.Center },
            },
        });
        modern.Children.Add(new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = new GridLength(12) }, new ColumnDefinition() },
            Children =
            {
                new KpiPanel { Title = "REVENUE", Value = "$1.2M", Caption = "vs. last quarter", Trend = 12.5m, Height = 112 },
                SetColumn(new MeterBar { Label = "Storage", Value = 42, Maximum = 120, VerticalAlignment = VerticalAlignment.Center }, 2),
            },
        });
        return root;
    }

    private static UIElement SetColumn(UIElement element, int column)
    {
        Grid.SetColumn(element, column);
        return element;
    }

    /// <summary>
    /// Galleries of the standard controls (normal, checked, selected and disabled states) and a few modern controls,
    /// tablet (1000 x 1500) and phone (400 x 860) sized, light and dark: artifacts/snapshots/modern/iOS.
    /// </summary>
    [Test]
    public void Gallery()
    {
        foreach (bool dark in new[] { false, true })
        {
            string appearance = dark ? "dark" : "light";
            FrameworkElement tablet = Tablet();
            HeadlessWindow window = HostThemed(tablet, 1000, 1500, dark);
            Wait(300);
            True(tablet.ActualHeight > 1400, "laid out");
            Snapshot(window, "iOS", $"Gallery.tablet.{appearance}");
            CloseWindows();

            var phone = (FrameworkElement)XamlReader.Parse(PhoneXaml);
            window = HostThemed(phone, 400, 860, dark);
            Wait(300);
            Snapshot(window, "iOS", $"Gallery.phone.{appearance}");
            CloseWindows();
        }
    }

    /// <summary>A context menu (iOS menu: radius, checkmark, shortcut, submenu chevron, section gap) and an open combo box.</summary>
    [Test]
    public void MenuSnapshots()
    {
        foreach (bool dark in new[] { false, true })
        {
            var target = new Border { Width = 200, Height = 40, Background = Brushes.Transparent };
            HeadlessWindow window = HostThemed(new Grid { Children = { target } }, 360, 360, dark);
            var menu = new ContextMenu
            {
                Items =
                {
                    new MenuItem { Header = "Copy", InputGestureText = "Ctrl+C" },
                    new MenuItem { Header = "Show Sidebar", IsCheckable = true, IsChecked = true },
                    new MenuItem { Header = "Sort By", Items = { new MenuItem { Header = "Name" } } },
                    new Separator(),
                    new MenuItem { Header = "Rename", IsEnabled = false },
                    new MenuItem { Header = "Delete", Foreground = (Brush)target.FindResource("iOS.SystemRed") },
                },
                PlacementTarget = target,
                Placement = PlacementMode.Relative,
            };
            menu.IsOpen = true;
            Wait(300);
            HeadlessWindow popup = Windowing.Windows.LastOrDefault(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible);
            True(popup is not null, "menu popup shown");
            Snapshot(popup, "iOS", $"ContextMenu.{(dark ? "dark" : "light")}");
            menu.IsOpen = false;
            DoEvents();
            CloseWindows();
        }
    }
}
