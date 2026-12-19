// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net.WebSockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Remote;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The server's side of the soft keyboard on a tap (docs/REMOTE.md, "Input"): where a window's elements that take text
/// are, as the page is told (setTextAreas), and the touch ups the keyboard calls carry.
/// </summary>
public sealed class RemoteKeyboardTests : ModernTest
{
    /// <summary>
    /// The text areas: the visible, enabled text boxes that are not read-only and the password boxes, with their keyboard,
    /// clipped by the scroll viewer around them; not a read-only, disabled or collapsed box, nor a button.
    /// </summary>
    [Test]
    public void TextAreas_TheBoxesThatTakeText()
    {
        var number = new TextBox { Height = 30 };
        InputMethod.SetInputScope(number, new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } });
        var rows = new StackPanel();
        rows.Children.Add(new TextBox { Height = 30 });
        rows.Children.Add(new TextBox { Height = 30, IsReadOnly = true });
        rows.Children.Add(new TextBox { Height = 30, IsEnabled = false });
        rows.Children.Add(new TextBox { Height = 30, Visibility = Visibility.Collapsed });
        rows.Children.Add(new Button { Height = 30, Content = "OK" });
        rows.Children.Add(new PasswordBox { Height = 30 });
        rows.Children.Add(new TextBox { Height = 60, AcceptsReturn = true });
        rows.Children.Add(new Border { Height = 100 });
        rows.Children.Add(number);
        var page = new ScrollViewer { Content = rows, Height = 200, VerticalAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        Host(page, 300, 300);
        var root = (Visual)PresentationSource.FromVisual(page).RootVisual;

        RemoteTextInput.TextAreas areas = RemoteTextInput.Collect(root, 1, 300, 300);
        Equal("0,0,300,30 | 0,120,300,30 | 0,150,300,50", Describe(areas));
        Equal("text done | text done | text enter", Modes(areas));

        // Scrolled by 140: the first box is out of view, the password box partly, the number box comes in at the bottom.
        page.ScrollToVerticalOffset(140);
        DoEvents();
        areas = RemoteTextInput.Collect(root, 1, 300, 300);
        Equal("0,0,300,10 | 0,10,300,60 | 0,170,300,30", Describe(areas));
        Equal("text done | text enter | numeric done", Modes(areas));

        // In CSS pixels: logical units times the factor.
        Equal("0,0,600,20 | 0,20,600,120 | 0,340,600,60", Describe(RemoteTextInput.Collect(root, 2, 300, 300)));
        True(areas.SameAs(RemoteTextInput.Collect(root, 1, 300, 300)), "the same list");
        True(!areas.SameAs(RemoteTextInput.TextAreas.None), "not none");
    }

    /// <summary>Every touch up or cancel the platform applies is counted (setKeyboard carries the count), also far from any window.</summary>
    [Test]
    public void Platform_CountsTheTouchUps()
    {
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Off, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = RemoteScrollingTests.Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        RemoteScrollingTests.Send(page, """{"t":"hello","v":1,"screen":[400,300,2,0,0,1]}""");
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the page connected");
        RemoteHost previous = RemoteInterop.Remote;
        try
        {
            var platform = new RemotePlatform(host);
            int before = RemoteTouchInput.TouchUps;

            // A finger down and up, another down and cancelled, a second finger down and up while the first is down: four ups.
            RemoteScrollingTests.Send(page, """{"t":"input","e":[14,1,350,250,1,1,10,1, 14,2,350,250,1,1,20,2, 14,1,350,250,2,1,30,3, 14,3,350,250,2,1,40,4, 14,1,350,250,3,1,50,5, 14,1,360,250,4,0,60,6, 14,2,360,250,4,0,70,7, 14,2,350,250,3,1,80,8],"x":[]}""");
            Thread.Sleep(200);
            platform.ProcessEvents();
            Equal(before + 4, RemoteTouchInput.TouchUps);

            // Moves are not ups.
            RemoteScrollingTests.Send(page, """{"t":"input","e":[14,0,350,250,5,1,90,9],"x":[]}""");
            Thread.Sleep(200);
            platform.ProcessEvents();
            Equal(before + 4, RemoteTouchInput.TouchUps);
        }
        finally
        {
            RemoteInterop.Remote = previous;
            page.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).GetAwaiter().GetResult();
            True(serving.Wait(TimeSpan.FromSeconds(5)), "the host ended the connection");
        }
    }

    private static string Describe(RemoteTextInput.TextAreas areas) =>
        string.Join(" | ", areas.Rects.Chunk(4).Select(r => string.Join(",", r)));

    private static string Modes(RemoteTextInput.TextAreas areas) =>
        string.Join(" | ", areas.Modes.Chunk(2).Select(m => string.Join(" ", m)));
}
