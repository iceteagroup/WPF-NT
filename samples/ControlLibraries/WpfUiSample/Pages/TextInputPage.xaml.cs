// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
namespace WpfUiSample.Pages;
public partial class TextInputPage : Page
{
    public TextInputPage() { InitializeComponent(); Suggest.OriginalItemsSource = new[] { "Apple", "Apricot", "Banana", "Blueberry", "Cherry", "Grape", "Mango", "Orange" }; }
}
