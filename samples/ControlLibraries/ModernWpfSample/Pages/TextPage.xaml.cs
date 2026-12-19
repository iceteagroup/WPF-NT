// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Linq;
using System.Windows.Controls;
using ModernWpf.Controls;
namespace ModernWpfSample.Pages
{
    public partial class TextPage : System.Windows.Controls.Page
    {
        static readonly string[] Fruits = { "Apple", "Apricot", "Banana", "Blueberry", "Cherry", "Grape", "Mango", "Orange", "Peach", "Pear" };
        public TextPage() { InitializeComponent(); }
        void Suggest_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                sender.ItemsSource = Fruits.Where(f => f.StartsWith(sender.Text, System.StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }
}
