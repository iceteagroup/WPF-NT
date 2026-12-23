// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfNt.Modern.Tests;

/// <summary>A binding to a property that is called Item but is not an indexer.</summary>
public sealed class BindingToItemPropertyTests : ModernTest
{
    [Test]
    public void SettingTheTargetToNull_UpdatesAPropertyNamedItem()
    {
        _ = new System.Data.DataTable(); // the binding looks at the property's name only when System.Data is loaded
        var source = new Source { Item = "a" };
        var list = new ListBox { ItemsSource = new[] { "a", "b" } };
        list.SetBinding(ListBox.SelectedItemProperty, new Binding(nameof(Source.Item)) { Source = source, Mode = BindingMode.TwoWay });
        Equal("a", list.SelectedItem);
        list.SelectedItem = null;
        Equal(null, source.Item);
    }

    public sealed class Source : INotifyPropertyChanged
    {
        private object _item;

        public event PropertyChangedEventHandler PropertyChanged;

        public object Item
        {
            get => _item;
            set
            {
                _item = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Item)));
            }
        }
    }
}
