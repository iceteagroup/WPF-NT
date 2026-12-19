''' <summary>
''' The main window, written in fluent markup: the layout, the bindings and the event handlers in one expression.
''' Build() runs again after a code change under hot reload (dotnet watch). Visual Basic picks a property over an
''' extension method of the same name, so the properties are set in With { } and the markup methods are chained after it.
''' </summary>
Public NotInheritable Class MainWindow
    Inherits Window
    Implements IMarkupView

    Private _clicks As Integer

    Public Sub New()
        Title = "Company.WpfApp1"
        Width = 640
        Height = 400
        WindowStartupLocation = WindowStartupLocation.CenterScreen
        Build()
    End Sub

    Public Sub Build() Implements IMarkupView.Build
        Dim status As New TextBlock With {.Text = "Not clicked yet", .Margin = New Thickness(12, 0, 0, 0), .VerticalAlignment = VerticalAlignment.Center}
        ' Panel.Children is a property, which Visual Basic picks over the markup method: PanelMarkup.Children adds them.
        Content = PanelMarkup.Children(
            New Grid With {.Margin = New Thickness(16)}.Rows(Auto, Auto, Star),
            New TextBlock With {.Text = "Hello, WPF NT", .FontSize = 24, .FontWeight = FontWeights.SemiBold},
            PanelMarkup.Children(
                New StackPanel With {.Orientation = Orientation.Horizontal, .Margin = New Thickness(0, 16, 0, 0)}.Cell(1, 0),
                New Button With {.Content = "Click me", .Padding = New Thickness(12, 4, 12, 4)} _
                    .OnClick(Sub(b)
                                 _clicks += 1
                                 status.Text = $"Clicked {_clicks} time{If(_clicks = 1, "", "s")}"
                             End Sub),
                status))
    End Sub

End Class
