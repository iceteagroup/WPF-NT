// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>A page of a flow document shown inside a page of a fixed document.</summary>
public sealed class DocumentPageViewHitTests : ModernTest
{
    [Test]
    public void MouseOverAnImageOfANestedPage_DoesNotThrow()
    {
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new byte[] { 0, 0, 255, 0 }, 4);
        var inner = new Image { Width = 200, Height = 200, Stretch = Stretch.Fill, Source = bitmap };
        var flow = new FlowDocument(new BlockUIContainer(inner)) { PageWidth = 300, PageHeight = 300, PagePadding = new Thickness(0) };
        var view = new DocumentPageView { DocumentPaginator = ((IDocumentPaginatorSource)flow).DocumentPaginator, Width = 300, Height = 300 };

        var page = new FixedPage { Width = 400, Height = 400 };
        page.Children.Add(view);
        var content = new PageContent();
        ((System.Windows.Markup.IAddChild)content).AddChild(page);
        var document = new FixedDocument();
        document.Pages.Add(content);
        var viewer = new DocumentViewer { Document = document };

        HeadlessWindow window = Host(viewer, 700, 600);
        Wait(200);
        True(PresentationSource.FromVisual(inner) is not null, "the nested page is not shown");
        for (double d = 20; d < 200; d += 40)
        {
            Point p = PointIn(inner, new Point(d, d));
            window.MouseMove(p.X, p.Y);
            DoEvents();
        }

        True(inner.IsMouseOver, "the mouse is not over the element");
    }
}
