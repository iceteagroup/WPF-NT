using System.Windows;
using System.Windows.Controls;

namespace Company.Namespace;

/// <summary>
/// A lookless control: its look is the style in Themes/CustomControl1.xaml (key: its type),
/// merged into Themes/Generic.xaml: &lt;ResourceDictionary Source="/AssemblyName;component/Themes/CustomControl1.xaml" /&gt;. Use it in XAML as
/// &lt;local:CustomControl1 /&gt; with xmlns:local="clr-namespace:Company.Namespace;assembly=..." .
/// </summary>
public class CustomControl1 : Control
{
    static CustomControl1()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CustomControl1), new FrameworkPropertyMetadata(typeof(CustomControl1)));
    }
}
