Imports System.Windows.Controls.Markup
Imports System.Windows.Controls.Markup.GridSize

''' <summary>
''' A window written in fluent markup. Build() runs again after a code change under hot reload (dotnet watch).
''' Visual Basic picks a property over an extension method of the same name, so the properties are set in With { }
''' and the markup methods (layout, cells, events) are chained after it.
''' </summary>
Public NotInheritable Class MarkupWindow1
    Inherits Window
    Implements IMarkupView

    Public Sub New()
        Title = "MarkupWindow1"
        Width = 640
        Height = 400
        WindowStartupLocation = WindowStartupLocation.CenterOwner
        Build()
    End Sub

    Public Sub Build() Implements IMarkupView.Build
        ' Panel.Children is a property, which Visual Basic picks over the markup method: PanelMarkup.Children adds them.
        Content = PanelMarkup.Children(
            New Grid With {.Margin = New Thickness(16)}.Columns(Auto, Star).Rows(Auto, Auto, Star),
            New TextBlock With {.Text = "Name", .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(0, 0, 12, 0)},
            New TextBox With {.Name = "NameBox"}.Cell(0, 1),
            New Button With {.Content = "OK", .Padding = New Thickness(12, 4, 12, 4), .Margin = New Thickness(0, 12, 0, 0), .HorizontalAlignment = HorizontalAlignment.Left}.Cell(1, 1) _
                .OnClick(Sub(b) Close()))
    End Sub

End Class
