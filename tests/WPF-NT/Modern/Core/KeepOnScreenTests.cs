// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Windows kept on the screen (IWindowingPlatform.KeepsWindowsOnScreen, docs/REMOTE.md and docs/WASM.md, "Dialogs and
/// other windows"), on the headless platform's <see cref="HeadlessWindowing.KeepsWindowsOnScreen"/>: a dialog wider
/// than a phone's page opens no larger than it, centered, its content laid out at the narrower width; it grows back
/// when the screen grows; the minimum size wins over the screen with the caption on screen; a window placed by the
/// application stays where it is when it fits; without the capability nothing changes.
/// </summary>
public sealed class KeepOnScreenTests : ModernTest
{
    private static readonly Screen Desktop = Platform.Screens.All[0];

    // With a static constructor, the field above is read before the first test changes the screens. Without one the runtime
    // may read it at its first use, which is when the first test puts the screen back: then the phone's stayed for the
    // tests that follow.
    static KeepOnScreenTests()
    {
    }

    private static Screen Phone(int width = 390, int height = 844) => new(new PixelRect(0, 0, width, height), new PixelRect(0, 0, width, height), 1, true);

    private static void OnScreen(Screen screen, Action<List<Window>> test, bool keeps = true)
    {
        var opened = new List<Window>();
        Windowing.KeepsWindowsOnScreen = keeps;
        Platform.SetScreens(screen);
        try
        {
            test(opened);
        }
        finally
        {
            foreach (Window window in opened)
            {
                window.Close();
            }

            DoEvents();
            Windowing.KeepsWindowsOnScreen = false;
            Platform.SetScreens(Desktop);
        }
    }

    private static HeadlessWindow Show(List<Window> opened, Window window)
    {
        opened.Add(window);
        window.Show();
        DoEvents();
        return Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
    }

    private static Window Dialog(double width = 560, double height = 300) => new()
    {
        Title = "dialog",
        Width = width,
        Height = height,
        WindowStyle = WindowStyle.None,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Content = new Border(),
    };

    [Test]
    public void WiderThanTheScreen_OpensNoWiderThanIt_Centered_ContentLaidOutAtThatWidth()
    {
        OnScreen(Phone(), opened =>
        {
            Window window = Dialog();
            HeadlessWindow headless = Show(opened, window);
            Equal(new PixelSize(390, 300), headless.ClientSize);
            Equal(new PixelPoint(0, (844 - 300) / 2), headless.ScreenPosition);
            Equal(390.0, window.ActualWidth);
            Equal(390.0, ((Border)window.Content).ActualWidth);
        });
    }

    [Test]
    public void SizedToItsContent_TakesTheNarrowerWidth_AndIsNoTallerThanTheScreen()
    {
        OnScreen(Phone(), opened =>
        {
            var text = new TextBlock { Text = string.Join(" ", Enumerable.Repeat("word", 400)), TextWrapping = TextWrapping.Wrap };
            Window window = Dialog();
            window.Height = double.NaN;
            window.SizeToContent = SizeToContent.Height;
            window.Content = text;
            HeadlessWindow headless = Show(opened, window);
            Equal(390, headless.ClientSize.Width);
            True(headless.ClientSize.Height <= 844, $"no taller than the screen ({headless.ClientSize.Height})");
            True(text.ActualWidth <= 390, $"the text wraps at the narrower width ({text.ActualWidth})");
            True(headless.ScreenPosition.X == 0 && headless.ScreenPosition.Y >= 0, $"inside the screen ({headless.ScreenPosition})");
        });
    }

    [Test]
    public void ScreenGrows_TheWindowGrowsBackToItsSize_CenteredAgain()
    {
        OnScreen(Phone(), opened =>
        {
            Window window = Dialog();
            HeadlessWindow headless = Show(opened, window);
            Equal(390, headless.ClientSize.Width);

            Platform.SetScreens(Phone(844, 390)); // rotated to landscape
            DoEvents();
            Equal(new PixelSize(560, 300), headless.ClientSize);
            Equal(new PixelPoint((844 - 560) / 2, (390 - 300) / 2), headless.ScreenPosition);
            Equal(560.0, window.ActualWidth);

            Platform.SetScreens(Phone()); // and back
            DoEvents();
            Equal(new PixelSize(390, 300), headless.ClientSize);
            Equal(new PixelPoint(0, (844 - 300) / 2), headless.ScreenPosition);
        });
    }

    [Test]
    public void SizeSetByCode_IsKept_NoLargerThanTheScreen()
    {
        OnScreen(Phone(), opened =>
        {
            Window window = Dialog(300, 200);
            HeadlessWindow headless = Show(opened, window);
            window.Width = 700;
            DoEvents();
            Equal(390, headless.ClientSize.Width);

            Platform.SetScreens(Phone(1000, 700));
            DoEvents();
            Equal(700, headless.ClientSize.Width);
        });
    }

    [Test]
    public void MinimumSize_WinsOverTheScreen_CaptionOnScreen()
    {
        OnScreen(Phone(), opened =>
        {
            Window window = Dialog();
            window.MinWidth = 450;
            HeadlessWindow headless = Show(opened, window);
            Equal(450, headless.ClientSize.Width);
            Equal(0, headless.ScreenPosition.X);
        });
    }

    [Test]
    public void PlacedByTheApplication_StaysWhereItIs_WhenItFits()
    {
        OnScreen(Phone(1280, 800), opened =>
        {
            Window window = Dialog(300, 200);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = 40;
            window.Top = 50;
            HeadlessWindow headless = Show(opened, window);
            Equal(new PixelPoint(40, 50), headless.ScreenPosition);

            window.Left = 1200; // moved by code: kept inside
            DoEvents();
            Equal(1280 - 300, headless.ScreenPosition.X);
        });
    }

    [Test]
    public void WithoutTheCapability_NothingChanges()
    {
        OnScreen(Phone(), opened =>
        {
            Window window = Dialog();
            HeadlessWindow headless = Show(opened, window);
            Equal(new PixelSize(560, 300), headless.ClientSize);
            Equal(560.0, window.ActualWidth);
        }, keeps: false);
    }
}
