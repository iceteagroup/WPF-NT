// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The main window as the application's surface (docs/WASM.md, "The main window is the page"): what a web page does
/// with <c>Application.MainWindow</c>, on the headless platform's <see cref="HeadlessWindowing.ApplicationSurface"/>.
/// The window fills the surface whatever its properties say, cannot be hidden, minimized, restored, moved or resized,
/// the system commands do nothing to it, only code closes it, and a reassigned <c>Application.MainWindow</c> moves the
/// role to the new window.
/// </summary>
public sealed class PageModeTests : ModernTest
{
    private static readonly PixelSize Surface = new(900, 600);

    private static void OnSurface(Action<Func<Window, HeadlessWindow>> test)
    {
        Application application = Application.Current;
        Window previous = application.MainWindow;
        var opened = new List<Window>();
        Windowing.ApplicationSurface = Surface;
        try
        {
            test(window =>
            {
                opened.Add(window);
                window.Show();
                HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
                DoEvents();
                return headless;
            });
        }
        finally
        {
            foreach (Window window in opened)
            {
                window.Close();
            }

            DoEvents();
            Windowing.ApplicationSurface = null;
            application.MainWindow = previous;
        }
    }

    private static Window NewWindow(string title) => new()
    {
        Title = title,
        Width = 320,
        Height = 200,
        Left = 50,
        Top = 60,
        WindowStyle = WindowStyle.SingleBorderWindow,
        WindowState = WindowState.Normal,
        ResizeMode = ResizeMode.CanResize,
        Content = new Border(),
    };

    [Test]
    public void MainWindow_FillsTheSurface_WhateverItsPropertiesSay()
    {
        OnSurface(show =>
        {
            Window window = NewWindow("main");
            Application.Current.MainWindow = window;
            HeadlessWindow headless = show(window);
            True(headless.IsApplicationSurface, "the main window is the surface");
            Equal(Surface, headless.ClientSize);
            Equal(new PixelPoint(0, 0), headless.ScreenPosition);
            Equal(WindowState.Maximized, window.WindowState);
            Equal(900.0, window.ActualWidth);
            Equal(600.0, window.ActualHeight);
            Equal(WindowStyle.SingleBorderWindow, window.WindowStyle); // the properties keep what the application set
            Equal(ResizeMode.CanResize, window.ResizeMode);
        });
    }

    [Test]
    public void MainWindow_CannotBeHiddenMinimizedRestoredMovedOrResized()
    {
        OnSurface(show =>
        {
            Window window = NewWindow("main");
            Application.Current.MainWindow = window;
            HeadlessWindow headless = show(window);

            window.WindowState = WindowState.Minimized;
            DoEvents();
            Equal(WindowState.Maximized, window.WindowState);
            window.WindowState = WindowState.Normal;
            DoEvents();
            Equal(WindowState.Maximized, window.WindowState);

            window.Hide();
            DoEvents();
            True(window.IsVisible, "Hide() leaves the window visible");
            Equal(Visibility.Visible, window.Visibility);
            True(headless.IsVisible, "the platform window stays shown");

            window.Visibility = Visibility.Collapsed;
            DoEvents();
            True(window.IsVisible && headless.IsVisible, "Visibility.Collapsed leaves it visible");

            window.Left = 200;
            window.Top = 100;
            window.Width = 400;
            window.Height = 300;
            DoEvents();
            Equal(Surface, headless.ClientSize);
            Equal(new PixelPoint(0, 0), headless.ScreenPosition);
            Equal(900.0, window.ActualWidth);
        });
    }

    [Test]
    public void SystemCommands_DoNothingToTheMainWindow()
    {
        OnSurface(show =>
        {
            Window window = NewWindow("main");
            Application.Current.MainWindow = window;
            HeadlessWindow headless = show(window);
            bool closing = false;
            window.Closing += (_, _) => closing = true;

            SystemCommands.MinimizeWindow(window);
            SystemCommands.RestoreWindow(window);
            SystemCommands.CloseWindow(window);
            DoEvents();
            True(!closing, "SystemCommands.CloseWindow does not close the surface");
            True(window.IsVisible && headless.IsVisible, "the window is still shown");
            Equal(WindowState.Maximized, window.WindowState);
        });
    }

    [Test]
    public void OnlyCodeClosesTheMainWindow_AndClosingCanCancel()
    {
        OnSurface(show =>
        {
            Window window = NewWindow("main");
            Application.Current.MainWindow = window;
            HeadlessWindow headless = show(window);
            bool cancel = true;
            int closingCount = 0;
            void OnClosing(object sender, CancelEventArgs e)
            {
                closingCount++;
                e.Cancel = cancel;
            }

            window.Closing += OnClosing;

            // What a page asks when the user closes the tab (beforeunload): Closing is raised, the window stays.
            True(!headless.QueryClose(), "a canceled Closing is reported");
            Equal(1, closingCount);
            True(window.IsVisible, "the query closes nothing");

            window.Close();
            DoEvents();
            True(window.IsVisible, "a canceled Close() leaves the window");

            cancel = false;
            True(headless.QueryClose(), "not canceled");
            True(window.IsVisible, "the query still closes nothing");
            window.Close();
            DoEvents();
            True(!window.IsVisible, "Close() closes the surface");
            True(!Windowing.Windows.Contains(headless), "the platform window is gone");
        });
    }

    [Test]
    public void ReassignedMainWindow_BecomesTheSurface_AndTheOldOneAWindowAgain()
    {
        OnSurface(show =>
        {
            Window login = NewWindow("login");
            Application.Current.MainWindow = login;
            HeadlessWindow loginWindow = show(login);
            True(loginWindow.IsApplicationSurface, "the first main window is the surface");

            Window main = NewWindow("main");
            HeadlessWindow mainWindow = show(main);
            True(!mainWindow.IsApplicationSurface, "another window is a window");
            Equal(new PixelSize(320, 200), mainWindow.ClientSize);

            Application.Current.MainWindow = main;
            DoEvents();
            True(mainWindow.IsApplicationSurface, "the new main window is the surface");
            True(!loginWindow.IsApplicationSurface, "the old one is not");
            Equal(Surface, mainWindow.ClientSize);
            Equal(WindowState.Maximized, main.WindowState);
            Equal(new PixelSize(320, 200), loginWindow.ClientSize);
            Equal(WindowState.Normal, login.WindowState);

            // The old main window can be hidden and closed like any window.
            login.Hide();
            DoEvents();
            True(!login.IsVisible && !loginWindow.IsVisible, "the old main window hides");
            login.Close();
            DoEvents();
            True(main.IsVisible && mainWindow.IsVisible, "the surface is still shown");
        });
    }

    [Test]
    public void WithoutASurface_TheMainWindowIsAWindowLikeTheOthers()
    {
        Window previous = Application.Current.MainWindow;
        Window window = NewWindow("main");
        try
        {
            Application.Current.MainWindow = window;
            window.Show();
            HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
            DoEvents();
            True(!headless.IsApplicationSurface, "no surface: a window");
            Equal(new PixelSize(320, 200), headless.ClientSize);
            Equal(WindowState.Normal, window.WindowState);
            window.Hide();
            DoEvents();
            True(!window.IsVisible, "it hides");
        }
        finally
        {
            window.Close();
            Application.Current.MainWindow = previous;
        }
    }
}
