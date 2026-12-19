''' <summary>
''' Interaction logic for MainWindow.xaml
''' </summary>
Class MainWindow

    Private _clicks As Integer

    Private Sub OnClick(sender As Object, e As RoutedEventArgs)
        _clicks += 1
        StatusText.Text = $"Clicked {_clicks} time{If(_clicks = 1, "", "s")}"
    End Sub

End Class
