using System.Windows;

namespace Company.WpfApp1;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private int _clicks;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        _clicks++;
        StatusText.Text = $"Clicked {_clicks} time{(_clicks == 1 ? "" : "s")}";
    }
}
