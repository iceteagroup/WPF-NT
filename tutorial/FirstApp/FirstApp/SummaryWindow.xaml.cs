using System.Windows;

namespace FirstApp;

/// <summary>The summary screen.</summary>
public partial class SummaryWindow : Window
{
    public SummaryWindow(string summary)
    {
        InitializeComponent();
        SummaryText.Text = summary;
    }

    private void OnBack(object sender, RoutedEventArgs e) => DialogResult = true;
}
