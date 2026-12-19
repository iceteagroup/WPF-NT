using System.Windows;

namespace Company.Namespace;

/// <summary>A window with the PDF viewer: <c>new PdfViewerWindow1("document.pdf").Show();</c></summary>
public partial class PdfViewerWindow1 : Window
{
    public PdfViewerWindow1(string? path = null)
    {
        InitializeComponent();
        if (path is not null)
            Loaded += (_, _) => Viewer.Open(path);     // asks for the password of encrypted files
    }
}
