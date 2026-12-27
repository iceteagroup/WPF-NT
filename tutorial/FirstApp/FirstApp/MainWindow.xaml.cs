using System.Windows;

namespace FirstApp;

/// <summary>The order screen.</summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        NameTextBox.Focus();
    }

    private async void OnPlaceOrder(object sender, RoutedEventArgs e)
    {
        string name = NameTextBox.Text.Trim();
        if (name.Length == 0)
        {
            await MessageBox.ShowAsync("Please enter your name.", "Coffee order");
            NameTextBox.Focus();
            return;
        }

        string size = SmallRadioButton.IsChecked == true ? "small" : LargeRadioButton.IsChecked == true ? "large" : "medium";
        string milk = MilkCheckBox.IsChecked == true ? "with milk" : "without milk";

        // ShowDialogAsync works on every target. ShowDialog does not work in the browsers of the iPhone.
        SummaryWindow summary = new($"{name}, your {size} {DrinkComboBox.Text} {milk} is on its way.") { Owner = this };
        await summary.ShowDialogAsync();
    }
}
