// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Testing;

namespace WpfNt.Modern.Tests;

/// <summary>The public headless test API: what an application's own UI tests use.</summary>
public sealed class HeadlessAppTests : ModernTest
{
    private static Window GreetWindow()
    {
        var name = new TextBox { Name = "NameBox", Width = 200 };
        var status = new TextBlock { Name = "Status" };
        var ok = new Button { Name = "OkButton", Content = "OK", IsDefault = true, Width = 80 };
        ok.Click += (_, _) => status.Text = "Hello, " + name.Text;
        var fail = new Button { Name = "FailButton", Content = "Fail", Width = 80 };
        fail.Click += (_, _) => throw new InvalidOperationException("handler failed");
        return new Window
        {
            Width = 320,
            Height = 200,
            WindowStyle = WindowStyle.None,
            Content = new StackPanel { Children = { name, ok, fail, status } },
        };
    }

    [Test]
    public void TypesClicksFindsAndTakesScreenshots()
    {
        using HeadlessApp app = HeadlessApp.Start();
        Window window = app.Show(GreetWindow());
        app.Type("NameBox", "Linus");
        Equal("Linus", app.Find<TextBox>("NameBox").Text);
        app.Click("OkButton");
        Equal("Hello, Linus", app.Find<TextBlock>("Status").Text);

        app.Find<TextBlock>("Status").Text = "";
        app.Press("Enter");
        Equal("Hello, Linus", app.Find<TextBlock>("Status").Text);

        Throws<InvalidOperationException>(() => app.Find("Missing"));
        byte[] png = app.Screenshot(window);
        True(png.Length > 100 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', "a PNG");
    }

    [Test]
    public void HandlerExceptionsFailTheCallThatRanThem()
    {
        using HeadlessApp app = HeadlessApp.Start();
        app.Show(GreetWindow());
        InvalidOperationException e = Throws<InvalidOperationException>(() => app.Click("FailButton"));
        Equal("handler failed", e.Message);
        Throws<InvalidOperationException>(() => HeadlessApp.Start());
        bool ticked = false;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { ticked = true; timer.Stop(); };
        timer.Start();
        app.WaitUntil(() => ticked);
        Throws<TimeoutException>(() => app.WaitUntil(() => false, TimeSpan.FromMilliseconds(50)));
    }
}
