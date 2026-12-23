// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Markup;

namespace WpfNt.Modern.Tests;

/// <summary>XAML templates whose content is not an object.</summary>
public sealed class TemplateContentTests : ModernTest
{
    private const string Xmlns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";

    /// <summary>Parses on a thread of its own: the parser used to go on without end, and take all the memory.</summary>
    private static Exception ParseFailure(string xaml)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                XamlReader.Parse(xaml);
            }
            catch (Exception e)
            {
                failure = e;
            }
        })
        { IsBackground = true };
        thread.Start();
        if (!thread.Join(20000))
        {
            // The thread cannot be stopped, and would use up the machine's memory.
            Environment.FailFast("XamlReader.Parse did not end: " + xaml);
        }

        return failure;
    }

    [Test]
    public void TextInATemplate_IsAParseError()
    {
        Exception failure = ParseFailure($"<DataTemplate {Xmlns}>Invalid Markup</DataTemplate>");
        True(failure is XamlParseException, failure?.ToString() ?? "no exception");
        True(failure.Message.Contains("Template", StringComparison.Ordinal), failure.Message);
        Equal(1, ((XamlParseException)failure).LineNumber);

        failure = ParseFailure($"<StackPanel {Xmlns}><Button><Button.ContentTemplate><DataTemplate>text</DataTemplate></Button.ContentTemplate></Button></StackPanel>");
        True(failure is XamlParseException, failure?.ToString() ?? "no exception");
    }

    [Test]
    public void BrokenMarkupAfterTextInATemplate_IsAParseError()
    {
        Exception failure = ParseFailure($"<DataTemplate {Xmlns}>text<</DataTemplate>");
        True(failure is XamlParseException, failure?.ToString() ?? "no exception");
    }

    [Test]
    public void TemplateWithAnObject_StillLoads()
    {
        var template = (System.Windows.DataTemplate)XamlReader.Parse($"<DataTemplate {Xmlns}>\n  <TextBlock>text</TextBlock>\n</DataTemplate>");
        Equal("text", ((System.Windows.Controls.TextBlock)template.LoadContent()).Text);
    }
}
