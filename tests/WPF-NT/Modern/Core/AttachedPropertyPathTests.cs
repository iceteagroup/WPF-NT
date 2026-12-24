// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace WpfNt.Modern.Tests
{
    /// <summary>Bindings to attached properties whose owners have the same name in different namespaces.</summary>
    public sealed class AttachedPropertyPathTests : ModernTest
    {
        [Test]
        public void ASamePrefixForAnotherNamespace_BindsToTheOtherProperty()
        {
            // Both paths read "(c:Marks.Value)".
            Equal("first", BoundText("WpfNt.Modern.Tests.PathsA", "first"));
            Equal("second", BoundText("WpfNt.Modern.Tests.PathsB", "second"));
            Equal("third", BoundText("WpfNt.Modern.Tests.PathsA", "third"));
        }

        private string BoundText(string ns, string value)
        {
            var panel = (StackPanel)XamlReader.Parse("<StackPanel xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                $"xmlns:c='clr-namespace:{ns};assembly={typeof(AttachedPropertyPathTests).Assembly.GetName().Name}' c:Marks.Value='{value}'>" +
                "<TextBlock Text='{Binding Path=(c:Marks.Value), RelativeSource={RelativeSource AncestorType=StackPanel}}'/></StackPanel>");
            Host(panel, 200, 50);
            return ((TextBlock)panel.Children[0]).Text;
        }
    }
}

namespace WpfNt.Modern.Tests.PathsA
{
    public static class Marks
    {
        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.RegisterAttached("Value", typeof(string), typeof(Marks), new PropertyMetadata("default of A"));

        public static string GetValue(DependencyObject d) => (string)d.GetValue(ValueProperty);

        public static void SetValue(DependencyObject d, string value) => d.SetValue(ValueProperty, value);
    }
}

namespace WpfNt.Modern.Tests.PathsB
{
    public static class Marks
    {
        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.RegisterAttached("Value", typeof(string), typeof(Marks), new PropertyMetadata("default of B"));

        public static string GetValue(DependencyObject d) => (string)d.GetValue(ValueProperty);

        public static void SetValue(DependencyObject d, string value) => d.SetValue(ValueProperty, value);
    }
}
