// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace BrowserApp;

/// <summary>The main window (MainWindow.xaml): in a page it is the page.</summary>
public partial class MainWindow : Window
{
    private int clicks;

    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow()
    {
        InitializeComponent();

        // What the packaging test (eng/WPF-NT/wasm/packaged.js) reads from the page's console.
        ContentRendered += (_, _) =>
        {
            Point button = CountButton.TranslatePoint(new Point(CountButton.ActualWidth / 2, CountButton.ActualHeight / 2), this);
            Console.WriteLine(FormattableString.Invariant($"BROWSERAPP rendered {ActualWidth:0}x{ActualHeight:0} button {button.X:0.#},{button.Y:0.#}"));
        };
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        CountText.Text = $"Clicked {++clicks} times";
        Console.WriteLine("BROWSERAPP " + CountText.Text);
    }
}
