using System.Windows;
using System.Windows.Controls;

namespace Company.ClassLibrary1;

/// <summary>
/// A lookless control: its look is the style in Themes/Generic.xaml (key: its type). Use it in XAML as
/// &lt;local:CustomControl1 /&gt; with xmlns:local="clr-namespace:Company.ClassLibrary1;assembly=..." .
/// </summary>
public class CustomControl1 : Control
{
    static CustomControl1()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CustomControl1), new FrameworkPropertyMetadata(typeof(CustomControl1)));
    }
}
