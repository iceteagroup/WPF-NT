using System.Windows;
using System.Windows.Controls;
[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]
namespace Spike;
public class Badge : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Badge));
    static Badge() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Badge), new FrameworkPropertyMetadata(typeof(Badge)));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
}
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();
    private void OnClick(object sender, RoutedEventArgs e) => TheBadge.Text = "Clicked";
    [STAThread]
    public static void Main()
    {
        if (!OperatingSystem.IsWindows()) WpfNt.Platform.PlatformServices.Use(new WpfNt.Platform.Headless.HeadlessPlatform());
        var w = new MainWindow();
        var size = new Size(300, 200);
        var root = (FrameworkElement)w.Content; w.Content = null;
        root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
        var badge = w.TheBadge;
        var t = badge.Template; 
        Console.WriteLine($"template={(t != null)} badge={badge.ActualWidth}x{badge.ActualHeight} visualChildren={System.Windows.Media.VisualTreeHelper.GetChildrenCount(badge)}");
    }
}
