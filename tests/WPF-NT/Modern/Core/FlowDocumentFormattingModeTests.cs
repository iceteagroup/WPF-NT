// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="TextOptions.TextFormattingModeProperty"/> of documents.</summary>
public sealed class FlowDocumentFormattingModeTests : ModernTest
{
    [Test]
    public void ADocument_UsesItsOwnFormattingMode_AfterAnotherWasClosed()
    {
        // A closed document gives its text layout context back, which the next document takes.
        double ideal = LineWidth(TextFormattingMode.Ideal);
        double display = LineWidth(TextFormattingMode.Display);
        double idealAgain = LineWidth(TextFormattingMode.Ideal);

        Near(Math.Round(display), display, 0.001);
        True(Math.Abs(ideal - display) > 0.5, $"ideal {ideal}, display {display}");
        Near(ideal, idealAgain, 0.001);
    }

    private double LineWidth(TextFormattingMode mode)
    {
        double width = ShowDocument(mode);
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            DoEvents();
        }
        return width;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static double ShowDocument(TextFormattingMode mode)
    {
        var run = new Run("The quick brown fox jumps over the lazy dog, ill will fill it");
        var box = new RichTextBox(new FlowDocument(new Paragraph(run)) { PageWidth = 900 }) { FontSize = 13.3 };
        TextOptions.SetTextFormattingMode(box, mode);
        var window = new Window { Width = 1000, Height = 100, Content = box, WindowStyle = WindowStyle.None };
        window.Show();
        DoEvents();
        double width = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward).X - run.ContentStart.GetCharacterRect(LogicalDirection.Forward).X;
        window.Content = null;
        window.Close();
        DoEvents();
        return width;
    }
}
