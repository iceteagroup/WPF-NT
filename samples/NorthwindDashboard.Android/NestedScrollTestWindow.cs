// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NorthwindDashboard;

/// <summary>
/// A test page for nested scrolling (started with <c>--es test nested</c>, driven by eng/WPF-NT/android-input-test.sh):
/// a scrolling page with a 400 dp header, a list of its own (160 dp high, 8 rows of 44 dp: 192 dp to scroll) and 30
/// more rows. It writes <c>WPFNT-TEST</c> lines: <c>ready</c>, the list's screen bounds in device pixels
/// (<c>bounds Nested-list left top right bottom</c>), and the offsets in dp (<c>nested N</c>, <c>page N</c>) when they
/// change. On Android a drag that crosses the list's end goes on in the page in the same drag, and so does a fling
/// (AndroidX nested scrolling, docs/WASM.md "Scroll hand-over per platform").
/// </summary>
internal sealed class NestedScrollTestWindow : Window
{
    private readonly Action<string> _log;
    private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ScrollViewer _nested = new() { Height = 160, Margin = new Thickness(16, 0, 16, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(1) };
    private bool _boundsQueued;

    public NestedScrollTestWindow(Action<string> log)
    {
        _log = log;
        Title = "Nested scrolling test";
        Background = Brushes.White;
        AutomationProperties.SetName(_nested, "Nested list");
        AutomationProperties.SetAutomationId(_nested, "nested");
        AutomationProperties.SetName(_page, "Page");
        AutomationProperties.SetAutomationId(_page, "page");

        var inner = new StackPanel();
        for (int i = 1; i <= 8; i++)
        {
            inner.Children.Add(Row($"Nested row {i}", i % 2 == 0 ? Color.FromRgb(0xDB, 0xEA, 0xFE) : Color.FromRgb(0xEF, 0xF6, 0xFF)));
        }

        _nested.Content = new Border { BorderBrush = Brushes.SteelBlue, BorderThickness = new Thickness(2), Child = inner };

        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = "Nested scrolling: drag the blue list past its end; on Android the page goes on in the same drag.",
            FontSize = 18,
            Height = 400,
            Padding = new Thickness(16, 16, 16, 0),
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(_nested);
        for (int i = 1; i <= 30; i++)
        {
            content.Children.Add(Row($"Page row {i}", i % 2 == 0 ? Color.FromRgb(0xF8, 0xFA, 0xFC) : Colors.White));
        }

        _page.Content = content;
        Content = _page;

        _nested.ScrollChanged += (s, e) =>
        {
            if (e.VerticalChange != 0)
            {
                Log($"nested {_nested.VerticalOffset.ToString("0", CultureInfo.InvariantCulture)}");
            }
        };
        _page.ScrollChanged += (s, e) =>
        {
            if (e.VerticalChange != 0)
            {
                Log($"page {_page.VerticalOffset.ToString("0", CultureInfo.InvariantCulture)}");
                QueueBounds();
            }
        };
        SizeChanged += (s, e) => QueueBounds();
        ContentRendered += (s, e) =>
        {
            QueueBounds();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                Log(string.Create(CultureInfo.InvariantCulture, $"ready nested-max {_nested.ScrollableHeight:0} page-max {_page.ScrollableHeight:0}"))));
        };
    }

    private static TextBlock Row(string text, Color background) => new()
    {
        Text = text,
        FontSize = 16,
        Height = 44,
        Padding = new Thickness(12, 10, 12, 0),
        Background = new SolidColorBrush(background),
    };

    private void QueueBounds()
    {
        if (_boundsQueued)
        {
            return;
        }

        _boundsQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _boundsQueued = false;
            if (_nested.IsVisible && PresentationSource.FromVisual(_nested) is not null)
            {
                Point a = _nested.PointToScreen(new Point(0, 0));
                Point b = _nested.PointToScreen(new Point(_nested.ActualWidth, _nested.ActualHeight));
                Log(string.Create(CultureInfo.InvariantCulture, $"bounds Nested-list {a.X:0} {a.Y:0} {b.X:0} {b.Y:0}"));
            }
        }));
    }

    private void Log(string line) => _log("WPFNT-TEST " + line);
}
