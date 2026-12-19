''' <summary>A window with the PDF viewer: <c>Call New PdfViewerWindow1("document.pdf").Show()</c></summary>
Public Class PdfViewerWindow1

    Public Sub New(Optional path As String = Nothing)
        InitializeComponent()
        If path IsNot Nothing Then
            AddHandler Loaded, Sub(sender, e) Viewer.Open(path)     ' asks for the password of encrypted files
        End If
    End Sub

End Class
