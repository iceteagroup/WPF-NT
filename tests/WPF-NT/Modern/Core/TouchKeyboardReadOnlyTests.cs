// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>Which elements ask Windows for the touch keyboard when they get the focus. Showing it needs Windows.</summary>
public sealed class TouchKeyboardReadOnlyTests : ModernTest
{
    [Test]
    public void ReadOnlyText_DoesNotAskForTheKeyboard()
    {
        MethodInfo shouldShow = typeof(Visual).Assembly.GetType("MS.Internal.Interop.TipTsfHelper").GetMethod("ShouldShow", BindingFlags.NonPublic | BindingFlags.Static);
        foreach (bool empty in new[] { false, true })
        {
            foreach (bool readOnly in new[] { false, true })
            {
                var text = new TextBox { IsReadOnly = readOnly };
                var rich = new RichTextBox { IsReadOnly = readOnly };
                if (!empty)
                {
                    text.Text = "text";
                    rich.Document = new FlowDocument(new Paragraph(new Run("text")));
                }

                var panel = new StackPanel { Children = { text, rich } };
                Host(panel, 200, 200);

                // Windows asks for the peers. Without them the keyboard isn't requested at all.
                UIElementAutomationPeer.CreatePeerForElement(text);
                UIElementAutomationPeer.CreatePeerForElement(rich);
                Equal(!readOnly, (bool)shouldShow.Invoke(null, new object[] { text }));
                Equal(!readOnly, (bool)shouldShow.Invoke(null, new object[] { rich }));
                CloseWindows();
            }
        }

        Equal(false, (bool)shouldShow.Invoke(null, new object[] { new Button() }));
    }
}
