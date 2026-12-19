''' <summary>
''' A lookless control: its look is the style in Themes/Generic.xaml (key: its type). Use it in XAML as
''' &lt;local:CustomControl1 /&gt; with xmlns:local="clr-namespace:Company.ClassLibrary1;assembly=..." .
''' </summary>
Public Class CustomControl1
    Inherits Control

    Shared Sub New()
        DefaultStyleKeyProperty.OverrideMetadata(GetType(CustomControl1), New FrameworkPropertyMetadata(GetType(CustomControl1)))
    End Sub

End Class
