// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Markup;

namespace WpfNt.Modern.Tests;

/// <summary>Binding errors of a Ribbon outside a RibbonWindow.</summary>
public sealed class RibbonBindingErrorTests : ModernTest
{
    [Test]
    public void ARibbonInAPlainWindow_ReportsNoBindingErrors()
    {
        // The Windows build of the tests has no Ribbon reference (Windows ships its own).
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = System.Reflection.Assembly.Load("System.Windows.Controls.Ribbon");
        var errors = new Errors();
        PresentationTraceSources.Refresh();
        TraceSource source = PresentationTraceSources.DataBindingSource;
        SourceLevels level = source.Switch.Level;
        source.Switch.Level = SourceLevels.Error;
        source.Listeners.Add(errors);
        try
        {
            var ribbon = (FrameworkElement)XamlReader.Parse(
                "<Ribbon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><RibbonTab Header='Home'/></Ribbon>");
            Host(ribbon, 500, 200);
            Equal("", string.Join(Environment.NewLine, errors.Messages.Where(m => m.Contains("RibbonWindow"))));
        }
        finally
        {
            source.Listeners.Remove(errors);
            source.Switch.Level = level;
        }
    }

    private sealed class Errors : TraceListener
    {
        public List<string> Messages { get; } = new();

        public override void Write(string message)
        {
        }

        public override void WriteLine(string message) => Messages.Add(message);
    }
}
