''' <summary>
''' Interaction logic for Application.xaml
''' </summary>
Class Application
#If (mcp <> "off")

    Public Sub New()
#If (mcp = "debug")
'-:cnd:noEmit
#If DEBUG Then
        ' MCP: an AI agent (wpf-nt mcp) can inspect and drive the running app.
        EnableMcp()
#End If
'+:cnd:noEmit
#Else
        ' MCP: an AI agent (wpf-nt mcp) can inspect and drive the running app.
        EnableMcp()
#End If
    End Sub
#End If
#If (markup)

    Protected Overrides Sub OnStartup(e As StartupEventArgs)
        MyBase.OnStartup(e)
        Call New MainWindow().Show()
    End Sub
#End If

End Class
