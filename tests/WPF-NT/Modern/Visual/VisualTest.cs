// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>Base of the Visual group tests: deterministic animations and small input helpers.</summary>
public abstract class VisualTest : ModernTest
{
    protected const string Group = "Visual";

    private static bool s_warm;

    protected VisualTest()
    {
        VisualAnimation.Enabled = false;
        if (!s_warm)
        {
            s_warm = true;
            WarmUp();
        }
    }

    /// <summary>
    /// The first window that shows a standard control (a Button: theme dictionaries load) presents its first frame
    /// late, after DoEvents considers the window settled; snapshots taken then fail with "no frame". Show one such
    /// window once and wait for its frame.
    /// </summary>
    private void WarmUp()
    {
        HeadlessWindow window = Host(new StackPanel { Children = { new Button { Content = "Warm up" }, new ChipLabel { Text = "Warm up" } } }, 200, 80);
        for (int i = 0; i < 200 && window.FrameCount == 0; i++)
        {
            Wait(25);
        }

        CloseWindows();
    }

    /// <summary>
    /// Snapshots a control in light and dark (like <see cref="ModernTest.SnapshotThemes"/>), waiting for the first
    /// frame: heavy first renderings present after DoEvents considers a frameless window settled.
    /// </summary>
    protected void Snap(string name, double width, double height, Func<FrameworkElement> create)
    {
        foreach (bool dark in new[] { false, true })
        {
            HeadlessWindow window = Host(create(), width, height, dark, new Thickness(16));
            for (int i = 0; i < 100 && window.FrameCount == 0; i++)
            {
                Wait(20);
            }

            Snapshot(window, Group, $"{name}.{(dark ? "dark" : "light")}");
            CloseWindows();
        }
    }

    /// <summary>Presses a key (with optional modifiers) in the window.</summary>
    protected static void Press(HeadlessWindow window, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        window.Key(KeyInterop.VirtualKeyFromKey(key), modifiers);
        DoEvents();
    }

    /// <summary>Clicks an element at a local point.</summary>
    protected static void ClickAt(HeadlessWindow window, FrameworkElement element, Point local)
    {
        Point p = PointIn(element, local);
        window.MouseMove(p.X, p.Y);
        window.Click(p.X, p.Y);
        DoEvents();
    }

    /// <summary>Moves the mouse to a local point of an element.</summary>
    protected static void MoveTo(HeadlessWindow window, FrameworkElement element, Point local)
    {
        Point p = PointIn(element, local);
        window.MouseMove(p.X, p.Y);
        DoEvents();
    }

    /// <summary>A horizontal wrap of controls with gaps, for snapshots.</summary>
    protected static WrapPanel Row(double gap, params FrameworkElement[] items)
    {
        var panel = new WrapPanel();
        foreach (FrameworkElement item in items)
        {
            item.Margin = new Thickness(0, 0, gap, gap);
            panel.Children.Add(item);
        }

        return panel;
    }

    /// <summary>A vertical stack of controls with gaps, for snapshots.</summary>
    protected static StackPanel Column(double gap, params FrameworkElement[] items)
    {
        var panel = new StackPanel();
        foreach (FrameworkElement item in items)
        {
            item.Margin = new Thickness(0, 0, 0, gap);
            panel.Children.Add(item);
        }

        return panel;
    }

    /// <summary>Whether two colors are within a tolerance per channel.</summary>
    protected static bool Close(Color a, Color b, int tolerance = 12) =>
        Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;

    protected static void False(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = null) => True(!condition, "expected false", expression);

    /// <summary>A command that runs an action.</summary>
    protected sealed class Relay(Action<object> run) : ICommand
    {
        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter) => run(parameter);
    }
}
