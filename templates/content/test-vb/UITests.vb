' The headless platform is one per process: run the UI tests one at a time.
<Assembly: CollectionBehavior(DisableTestParallelization:=True)>

Public Class UITests
    <Fact>
    Public Sub ClickUpdatesTheText()
        Using app = HeadlessApp.Start()             ' before the first WPF object of the process

            ' A window of the app under test goes here (New MainWindow()); this one is built in place.
            Dim status As New TextBlock With {.Name = "Status", .Text = "Waiting"}
            Dim button As New Button With {.Name = "OkButton", .Content = "OK"}
            AddHandler button.Click, Sub(sender, e) status.Text = "Clicked"
            Dim panel As New StackPanel()
            panel.Children.Add(button)
            panel.Children.Add(status)
            Dim window As New Window With {.Title = "Under test", .Width = 320, .Height = 160, .Content = panel}

            app.Show(window)
            app.Click("OkButton")                   ' by x:Name or AutomationId

            Assert.Equal("Clicked", app.Find(Of TextBlock)("Status").Text)
            File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "ui-test.png"), app.Screenshot(window))
        End Using
    End Sub
End Class
