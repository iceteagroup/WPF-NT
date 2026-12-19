// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Flow documents on WPF NT's managed PTS (docs/PLAN.md, section 5.3): FlowDocumentScrollViewer (bottomless page),
/// FlowDocumentPageViewer and FlowDocumentReader (finite pages, columns), lists, tables, figures and floaters.
/// </summary>
public sealed class FlowDocumentTests : ModernTest
{
    internal static FlowDocument Document(params Block[] blocks)
    {
        var doc = new FlowDocument { FontFamily = TestFonts.DejaVuSans, FontSize = 14, PagePadding = new Thickness(12) };
        doc.Blocks.AddRange(blocks);
        return doc;
    }

    internal static Paragraph Para(params Inline[] inlines)
    {
        var p = new Paragraph();
        p.Inlines.AddRange(inlines);
        return p;
    }

    internal const string Lorem = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.";

    [Test]
    public void ScrollViewer_Paragraphs()
    {
        FlowDocument doc = Document(
            Para(new Run("Hello flow document world. This is a paragraph of text that should wrap across several lines in a narrow viewer.")),
            Para(new Run("Second paragraph.")));
        var viewer = new FlowDocumentScrollViewer { Document = doc, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        HeadlessWindow window = Host(viewer, 320, 240);
        Snapshot(window, "FlowDocument", "scrollviewer-paragraphs");

        // Two paragraphs: the second starts below the first, after the collapsed paragraph margin.
        var first = (Paragraph)doc.Blocks.FirstBlock;
        var second = (Paragraph)doc.Blocks.LastBlock;
        Rect r1 = first.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Rect r2 = second.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        True(r1.Height > 10, $"first line {r1}");
        Near(12, r1.Top, 1);
        True(r2.Top > r1.Top + (3 * r1.Height), $"second paragraph below three lines: {r1} {r2}");
    }

    [Test]
    public void ScrollViewer_RichContent()
    {
        var list = new List { MarkerStyle = TextMarkerStyle.Disc };
        list.ListItems.Add(new ListItem(Para(new Run("First item"))));
        list.ListItems.Add(new ListItem(Para(new Run("Second item, long enough to wrap onto a second line in the viewer."))));
        var numbered = new List { MarkerStyle = TextMarkerStyle.Decimal };
        numbered.ListItems.Add(new ListItem(Para(new Run("One"))));
        numbered.ListItems.Add(new ListItem(Para(new Run("Two"))));
        var section = new Section(Para(new Run("A paragraph inside a section with a border and a background.")))
        {
            BorderBrush = Brushes.SteelBlue,
            BorderThickness = new Thickness(2),
            Background = Brushes.AliceBlue,
            Padding = new Thickness(6),
        };
        FlowDocument doc = Document(
            new Paragraph(new Run("Heading")) { FontSize = 22, FontWeight = FontWeights.Bold },
            Para(new Run("Plain, "), new Bold(new Run("bold, ")), new Italic(new Run("italic, ")), new Run("underlined") { TextDecorations = TextDecorations.Underline },
                new Run(" and "), new Run("colored") { Foreground = Brushes.Firebrick }, new LineBreak(), new Run("after a line break.")),
            list,
            numbered,
            section,
            new BlockUIContainer(new Rectangle { Width = 120, Height = 30, Fill = Brushes.Orange }),
            Para(new Run("Centered text.")) is Paragraph centered ? Center(centered) : null);
        var viewer = new FlowDocumentScrollViewer { Document = doc };
        HeadlessWindow window = Host(viewer, 360, 520);
        Snapshot(window, "FlowDocument", "scrollviewer-rich");

        // The list markers are drawn left of the item text, which is indented.
        Rect item = ((Paragraph)list.ListItems.FirstListItem.Blocks.FirstBlock).ContentStart.GetCharacterRect(LogicalDirection.Forward);
        True(item.Left > 30, $"list item indented: {item}");

        // The BlockUIContainer's child is laid out in the flow.
        var rectangle = (Rectangle)((BlockUIContainer)section.NextBlock).Child;
        True(rectangle.IsVisible && rectangle.ActualWidth == 120, "rectangle laid out");
        Point p = rectangle.TranslatePoint(new Point(0, 0), viewer);
        True(p.Y > item.Bottom, $"rectangle below the list: {p}");
    }

    [Test]
    public void ScrollViewer_ContentKinds()
    {
        var cases = new Dictionary<string, Func<Block>>
        {
            ["bold"] = () => Para(new Run("a "), new Bold(new Run("b"))),
            ["linebreak"] = () => Para(new Run("a"), new LineBreak(), new Run("b")),
            ["color"] = () => Para(new Run("a") { Foreground = Brushes.Red }),
            ["list"] = () => { var l = new List(); l.ListItems.Add(new ListItem(Para(new Run("x")))); return l; },
            ["numbered"] = () => { var l = new List { MarkerStyle = TextMarkerStyle.Decimal }; l.ListItems.Add(new ListItem(Para(new Run("x")))); return l; },
            ["section"] = () => new Section(Para(new Run("s"))) { BorderBrush = Brushes.Red, BorderThickness = new Thickness(2) },
            ["buic"] = () => new BlockUIContainer(new Rectangle { Width = 10, Height = 10, Fill = Brushes.Red }),
            ["center"] = () => new Paragraph(new Run("c")) { TextAlignment = TextAlignment.Center },
            ["heading"] = () => new Paragraph(new Run("Heading")) { FontSize = 22, FontWeight = FontWeights.Bold },
            ["italic"] = () => Para(new Italic(new Run("italic, "))),
            ["underline"] = () => Para(new Run("underlined") { TextDecorations = TextDecorations.Underline }),
            ["mixed"] = () => Para(new Run("Plain, "), new Bold(new Run("bold, ")), new Italic(new Run("italic, ")), new Run("underlined") { TextDecorations = TextDecorations.Underline },
                new Run(" and "), new Run("colored") { Foreground = Brushes.Firebrick }, new LineBreak(), new Run("after a line break.")),
            ["wraplist"] = () => { var l = new List(); l.ListItems.Add(new ListItem(Para(new Run("Second item, long enough to wrap onto a second line in the viewer.")))); return l; },
            ["bgsection"] = () => new Section(Para(new Run("A paragraph inside a section with a border and a background."))) { Background = Brushes.AliceBlue, Padding = new Thickness(6) },
        };
        var failures = new List<string>();
        foreach (var c in cases)
        {
            try
            {
                var viewer = new FlowDocumentScrollViewer { Document = Document(c.Value()) };
                Host(viewer, 200, 100);
                CloseWindows();
            }
            catch (Exception e)
            {
                failures.Add(c.Key + ": " + e.GetType().Name);
                CloseWindows();
            }
        }

        True(failures.Count == 0, string.Join("; ", failures));
    }

    private static Paragraph Center(Paragraph p)
    {
        p.TextAlignment = TextAlignment.Center;
        return p;
    }

    [Test]
    public void ScrollViewer_Scrolls()
    {
        var blocks = new List<Block>();
        for (int i = 0; i < 40; i++)
        {
            blocks.Add(Para(new Run($"Paragraph {i}. " + Lorem)));
        }

        FlowDocument doc = Document(blocks.ToArray());
        var viewer = new FlowDocumentScrollViewer { Document = doc, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        HeadlessWindow window = Host(viewer, 360, 300);
        ScrollViewer scroller = FindChild<ScrollViewer>(viewer);
        True(scroller != null, "scroll viewer");
        True(scroller.ExtentHeight > 2000, $"extent {scroller.ExtentHeight}");
        scroller.ScrollToVerticalOffset(1000);
        DoEvents();
        Near(1000, scroller.VerticalOffset, 1);
        Snapshot(window, "FlowDocument", "scrollviewer-scrolled");
    }

    private static FlowDocument LongDocument(int paragraphs)
    {
        var blocks = new List<Block> { new Paragraph(new Run("Chapter One")) { FontSize = 20, FontWeight = FontWeights.Bold } };
        for (int i = 0; i < paragraphs; i++)
        {
            blocks.Add(Para(new Run($"Paragraph {i + 1}. "), new Bold(new Run("Bold start, ")), new Run(Lorem + " " + Lorem)));
        }

        return Document(blocks.ToArray());
    }

    [Test]
    public void PageViewer_Pages()
    {
        FlowDocument doc = LongDocument(12);
        doc.ColumnWidth = double.PositiveInfinity; // one column
        var viewer = new FlowDocumentPageViewer { Document = doc };
        HeadlessWindow window = Host(viewer, 420, 420);
        DoEvents();
        True(viewer.PageCount > 2, $"pages: {viewer.PageCount}");
        Equal(1, viewer.MasterPageNumber);
        Snapshot(window, "FlowDocument", "pageviewer-page1");

        // The second page continues where the first stopped.
        viewer.NextPage();
        DoEvents();
        Equal(2, viewer.MasterPageNumber);
        Snapshot(window, "FlowDocument", "pageviewer-page2");
        viewer.LastPage();
        DoEvents();
        Equal(viewer.PageCount, viewer.MasterPageNumber);
    }

    [Test]
    public void Paginator_PageCount()
    {
        // The paginator formats finite pages one after the other until the content ends.
        FlowDocument doc = LongDocument(10);
        doc.ColumnWidth = double.PositiveInfinity;
        var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)doc).DocumentPaginator;
        paginator.PageSize = new Size(360, 300);
        int pages = 0;
        for (int i = 0; i < 100; i++)
        {
            DocumentPage page = paginator.GetPage(i);
            if (page == DocumentPage.Missing)
            {
                break;
            }

            pages++;
            True(page.Size == new Size(360, 300), $"page size {page.Size}");
        }

        True(pages > 3, $"pages {pages}");
        True(paginator.IsPageCountValid, "page count valid");
        Equal(pages, paginator.PageCount);
    }

    [Test]
    public void Reader_Columns()
    {
        FlowDocument doc = LongDocument(8);
        doc.ColumnWidth = 180;
        doc.ColumnGap = 20;
        doc.ColumnRuleWidth = 1;
        doc.ColumnRuleBrush = Brushes.Gray;
        var reader = new FlowDocumentReader { Document = doc, ViewingMode = FlowDocumentReaderViewingMode.Page };
        HeadlessWindow window = Host(reader, 520, 420);
        DoEvents();
        True(reader.PageCount >= 2, $"pages: {reader.PageCount}");
        Snapshot(window, "FlowDocument", "reader-columns");
    }

    internal static Table Grid(int rows, int columns, Func<int, int, string> text)
    {
        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1) };
        for (int c = 0; c < columns; c++)
        {
            table.Columns.Add(new TableColumn());
        }

        var group = new TableRowGroup();
        for (int r = 0; r < rows; r++)
        {
            var row = new TableRow();
            for (int c = 0; c < columns; c++)
            {
                row.Cells.Add(new TableCell(Para(new Run(text(r, c)))) { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Padding = new Thickness(4) });
            }

            group.Rows.Add(row);
        }

        table.RowGroups.Add(group);
        return table;
    }

    [Test]
    public void Table_Grid()
    {
        Table table = Grid(3, 3, (r, c) => r == 1 && c == 1 ? "A longer cell that wraps onto more lines" : $"R{r}C{c}");
        table.RowGroups[0].Rows[0].Background = Brushes.LightSteelBlue;
        table.RowGroups[0].Rows[0].FontWeight = FontWeights.Bold;

        // A cell spanning two rows and one spanning two columns.
        var spans = new TableRowGroup();
        var r1 = new TableRow();
        r1.Cells.Add(new TableCell(Para(new Run("Spans two rows"))) { RowSpan = 2, Background = Brushes.Honeydew, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Padding = new Thickness(4) });
        r1.Cells.Add(new TableCell(Para(new Run("Spans two columns"))) { ColumnSpan = 2, Background = Brushes.LavenderBlush, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Padding = new Thickness(4) });
        var r2 = new TableRow();
        r2.Cells.Add(new TableCell(Para(new Run("x"))) { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Padding = new Thickness(4) });
        r2.Cells.Add(new TableCell(Para(new Run("y"))) { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Padding = new Thickness(4) });
        spans.Rows.Add(r1);
        spans.Rows.Add(r2);
        table.RowGroups.Add(spans);

        FlowDocument doc = Document(Para(new Run("Before the table.")), table, Para(new Run("After the table.")));
        var viewer = new FlowDocumentScrollViewer { Document = doc, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        HeadlessWindow window = Host(viewer, 400, 340);
        Snapshot(window, "FlowDocument", "table-grid");

        // Cells of a row share a top; the row with the wrapped cell is taller; the paragraph after is below.
        Rect r0c0 = CellTextRect(table, 0, 0, 0);
        Rect r0c2 = CellTextRect(table, 0, 0, 2);
        Rect r1c0 = CellTextRect(table, 0, 1, 0);
        Rect r2c0 = CellTextRect(table, 0, 2, 0);
        Near(r0c0.Top, r0c2.Top, 0.5);
        True(r0c2.Left > r0c0.Left + 80, $"columns side by side: {r0c0} {r0c2}");
        True(r1c0.Top > r0c0.Bottom, $"rows stacked: {r0c0} {r1c0}");
        True(r2c0.Top - r1c0.Top > 2 * r1c0.Height, $"the wrapped cell makes row 1 taller: {r1c0} {r2c0}");
        Rect after = ((Paragraph)doc.Blocks.LastBlock).ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Rect spanned = CellTextRect(table, 1, 1, 0);
        True(after.Top > spanned.Bottom, $"after the table: {after} {spanned}");
    }

    private static Rect CellTextRect(Table table, int group, int row, int cell) =>
        ((Paragraph)table.RowGroups[group].Rows[row].Cells[cell].Blocks.FirstBlock).ContentStart.GetCharacterRect(LogicalDirection.Forward);

    [Test]
    public void Table_PagesBreakBetweenRows()
    {
        Table table = Grid(30, 2, (r, c) => $"Row {r} cell {c}");
        FlowDocument doc = Document(table);
        doc.ColumnWidth = double.PositiveInfinity;
        var viewer = new FlowDocumentPageViewer { Document = doc };
        HeadlessWindow window = Host(viewer, 360, 300);
        DoEvents();
        True(viewer.PageCount >= 3, $"pages: {viewer.PageCount}");
        viewer.NextPage();
        DoEvents();
        Snapshot(window, "FlowDocument", "table-page2");
    }

    [Test]
    public void Floaters_TextFlowsAround()
    {
        var left = new Floater(Para(new Run("A floater on the left."))) { Width = 110, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.LightYellow, Padding = new Thickness(4) };
        var right = new Floater(Para(new Run("Right floater."))) { Width = 100, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.LightCyan, Padding = new Thickness(4) };
        var first = Para(left, new Run(Lorem + " " + Lorem));
        var second = Para(right, new Run(Lorem + " " + Lorem));
        FlowDocument doc = Document(first, second);
        var viewer = new FlowDocumentScrollViewer { Document = doc, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        HeadlessWindow window = Host(viewer, 420, 420);
        Snapshot(window, "FlowDocument", "floaters");

        // The text beside the left floater starts right of it; below it, at the left edge.
        Rect floaterText = ((Paragraph)left.Blocks.FirstBlock).ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Rect textStart = left.ElementEnd.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
        Rect lastLine = first.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        True(floaterText.Left < 30, $"floater at the left: {floaterText}");
        True(textStart.Left > 110, $"text beside the floater: {textStart}");
        True(lastLine.Bottom > floaterText.Bottom, $"the paragraph continues below: {lastLine}");
    }

    [Test]
    public void Figures_OnPages()
    {
        var figure = new Figure(Para(new Run("A figure anchored at the top right of the page.")))
        {
            Width = new FigureLength(140),
            HorizontalAnchor = FigureHorizontalAnchor.PageRight,
            VerticalAnchor = FigureVerticalAnchor.PageTop,
            Background = Brushes.MistyRose,
            Padding = new Thickness(4),
        };
        FlowDocument doc = Document(Para(figure, new Run(Lorem + " " + Lorem + " " + Lorem)), Para(new Run(Lorem)));
        doc.ColumnWidth = double.PositiveInfinity;
        var viewer = new FlowDocumentPageViewer { Document = doc };
        HeadlessWindow window = Host(viewer, 420, 420);
        DoEvents();
        Snapshot(window, "FlowDocument", "figure");
        Rect figureText = ((Paragraph)figure.Blocks.FirstBlock).ContentStart.GetCharacterRect(LogicalDirection.Forward);
        True(figureText.Left > 200, $"figure at the right: {figureText}");
    }

    /// <summary>A sample document: heading, formatted text, lists, a table, a floater and a figure.</summary>
    internal static FlowDocument SampleDocument()
    {
        var bullets = new List { MarkerStyle = TextMarkerStyle.Disc };
        bullets.ListItems.Add(new ListItem(Para(new Run("Paragraphs, sections and lists"))));
        bullets.ListItems.Add(new ListItem(Para(new Run("Tables, figures and floaters"))));
        var steps = new List { MarkerStyle = TextMarkerStyle.Decimal };
        steps.ListItems.Add(new ListItem(Para(new Run("Format the page"))));
        steps.ListItems.Add(new ListItem(Para(new Run("Render it"))));
        Table table = Grid(3, 3, (r, c) => r == 0 ? $"Head {c + 1}" : $"R{r}C{c + 1}");
        table.RowGroups[0].Rows[0].FontWeight = FontWeights.Bold;
        table.RowGroups[0].Rows[0].Background = Brushes.Gainsboro;
        var floater = new Floater(Para(new Run("A floater beside the text."))) { Width = 110, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.LightCyan, Padding = new Thickness(4) };
        var figure = new Figure(Para(new Run("A figure at the top right of the page.")))
        {
            Width = new FigureLength(120),
            HorizontalAnchor = FigureHorizontalAnchor.PageRight,
            VerticalAnchor = FigureVerticalAnchor.PageTop,
            Background = Brushes.MistyRose,
            Padding = new Thickness(4),
        };
        FlowDocument doc = Document(
            new Paragraph(new Run("Flow documents")) { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brushes.SteelBlue },
            Para(figure, new Run("WPF NT lays out "), new Bold(new Run("flow documents")), new Run(" with a "), new Italic(new Run("managed")), new Run(" page and text engine. " + Lorem)),
            bullets,
            Para(floater, new Run(Lorem + " " + Lorem)),
            steps,
            table,
            new Section(Para(new Run("A section with a border. " + Lorem))) { BorderBrush = Brushes.SteelBlue, BorderThickness = new Thickness(1), Padding = new Thickness(6) },
            Para(new Run("The end.")));
        doc.ColumnWidth = double.PositiveInfinity;
        return doc;
    }

    [Test]
    public void SampleDocument_AllViewers()
    {
        var viewers = new (string Name, Func<FlowDocument, FrameworkElement> Create)[]
        {
            ("sample-scrollviewer", d => new FlowDocumentScrollViewer { Document = d }),
            ("sample-pageviewer", d => new FlowDocumentPageViewer { Document = d }),
            ("sample-reader-page", d => new FlowDocumentReader { Document = d, ViewingMode = FlowDocumentReaderViewingMode.Page }),
            ("sample-reader-twopage", d => new FlowDocumentReader { Document = d, ViewingMode = FlowDocumentReaderViewingMode.TwoPage }),
            ("sample-reader-scroll", d => new FlowDocumentReader { Document = d, ViewingMode = FlowDocumentReaderViewingMode.Scroll }),
        };
        foreach ((string name, Func<FlowDocument, FrameworkElement> create) in viewers)
        {
            FlowDocument doc = SampleDocument();
            HeadlessWindow window = Host(create(doc), name.Contains("twopage") ? 760 : 440, 560);
            DoEvents();
            Snapshot(window, "FlowDocument", name);

            // The heading is laid out at the top of the content.
            Rect heading = ((Paragraph)doc.Blocks.FirstBlock).ContentStart.GetCharacterRect(LogicalDirection.Forward);
            True(!heading.IsEmpty && heading.Height > 20, $"{name}: heading {heading}");
            CloseWindows();
        }
    }

    internal static T FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t)
            {
                return t;
            }

            T found = FindChild<T>(child);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }
}
