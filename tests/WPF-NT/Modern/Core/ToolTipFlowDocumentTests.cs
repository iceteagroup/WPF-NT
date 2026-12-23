// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace WpfNt.Modern.Tests;

/// <summary>A document inside the tooltip of a text box.</summary>
public sealed class ToolTipFlowDocumentTests : ModernTest
{
    [Test]
    public void ADocumentInTheToolTipOfATextBox_CanBeReplaced()
    {
        var viewer = new FlowDocumentScrollViewer { Document = new FlowDocument(new Paragraph(new Run("one"))) };
        var tip = new ToolTip { Content = viewer };
        var box = new TextBox { Text = "Entry", ToolTip = tip };
        Host(box, 200, 40);
        tip.PlacementTarget = box;
        tip.IsOpen = true;
        DoEvents();
        viewer.Document = new FlowDocument(new Paragraph(new Run("two")));
        DoEvents();
        tip.IsOpen = false;

        // The text box can still undo.
        box.Text = "Changed";
        True(box.CanUndo);
        True(box.Undo());
        Equal("Entry", box.Text);
    }
}
