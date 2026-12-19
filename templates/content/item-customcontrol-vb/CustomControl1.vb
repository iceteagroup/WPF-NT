''' <summary>
''' A lookless control: its look is the style in Themes/CustomControl1.xaml (key: its type),
''' merged into Themes/Generic.xaml: &lt;ResourceDictionary Source="/AssemblyName;component/Themes/CustomControl1.xaml" /&gt;. Use it in XAML as
''' &lt;local:CustomControl1 /&gt; with xmlns:local="clr-namespace:Company.Namespace;assembly=..." .
''' </summary>
Public Class CustomControl1
    Inherits Control

    Shared Sub New()
        DefaultStyleKeyProperty.OverrideMetadata(GetType(CustomControl1), New FrameworkPropertyMetadata(GetType(CustomControl1)))
    End Sub

End Class
