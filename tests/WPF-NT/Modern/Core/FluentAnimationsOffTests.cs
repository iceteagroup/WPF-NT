// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The Fluent theme when animations are turned off in the system: the controls have the look at once that they have
/// after the animation otherwise.
/// </summary>
public sealed class FluentAnimationsOffTests : ModernTest
{
    [Test]
    public void ComboBox_ArrowAndList() => Same(
        () => new ComboBox { Width = 100, Items = { "a", "b" } },
        (_, c, on) => ((ComboBox)c).IsDropDownOpen = on);

    [Test]
    public void Expander_ArrowAndContent_InEveryDirection()
    {
        foreach (ExpandDirection direction in Enum.GetValues<ExpandDirection>())
        {
            Same(
                () => new Expander { Header = "h", ExpandDirection = direction, Content = new Border { Width = 50, Height = 40 } },
                (_, c, on) => ((Expander)c).IsExpanded = on);
        }
    }

    [Test]
    public void TreeViewItem_Arrow() => Same(
        () => new TreeView { Items = { new TreeViewItem { Header = "a", Items = { new TreeViewItem { Header = "b" } } } } },
        (_, c, on) => ((TreeViewItem)((TreeView)c).Items[0]).IsExpanded = on);

    [Test]
    public void Menu_Submenu() => Same(
        () => new Menu { Items = { new MenuItem { Header = "a", Items = { new MenuItem { Header = "b" } } } } },
        (_, c, on) => ((MenuItem)((Menu)c).Items[0]).IsSubmenuOpen = on);

    [Test]
    public void ContextMenu_Opens()
    {
        Same(
            () => new Button { Content = "a", ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "b" } } } },
            (_, c, on) =>
            {
                ContextMenu menu = ((Button)c).ContextMenu;
                menu.PlacementTarget = c;
                menu.IsOpen = on;
            });
    }

    [Test]
    public void MouseOver_ScrollBar_Vertical() => MouseOver(() => new ScrollBar { Height = 100, Maximum = 10, ViewportSize = 2 });

    [Test]
    public void MouseOver_ScrollBar_Horizontal() => MouseOver(() => new ScrollBar { Width = 100, Maximum = 10, ViewportSize = 2, Orientation = Orientation.Horizontal });

    [Test]
    public void MouseOver_RadioButton() => MouseOver(() => new RadioButton { IsChecked = true });

    [Test]
    public void MouseOver_Slider() => MouseOver(() => new Slider { Width = 100, Maximum = 10, Value = 5 });

    [Test]
    public void MouseOver_Calendar() => MouseOver(() => new System.Windows.Controls.Calendar { DisplayDate = new DateTime(2026, 5, 1), SelectedDate = new DateTime(2026, 5, 13) });

    [Test]
    public void MouseOver_DataGrid() => MouseOver(() => new DataGrid { Width = 150, ItemsSource = new[] { new { A = 1 } } }, new Point(20, 12));

    [Test]
    public void ProgressBar_StillMoves()
    {
        WithFluent(false, () =>
        {
            var bar = new ProgressBar { Width = 200, Height = 10, IsIndeterminate = true };
            Host(bar, 300, 100);
            var moving = (UIElement)bar.Template.FindName("Animation", bar);
            DoEvents(100);
            Point first = moving.RenderTransformOrigin;
            DoEvents(300);
            True(first != moving.RenderTransformOrigin, "the bar moves");
        });
    }

    [Test]
    public void StoryboardOfTheApplication_IsAnimated()
    {
        WithFluent(false, () =>
        {
            var style = (Style)XamlReader.Parse("""
                <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Border">
                  <Style.Triggers>
                    <Trigger Property="Tag" Value="on">
                      <Trigger.EnterActions>
                        <BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetProperty="Width" From="10" To="100" Duration="0:1:0" /></Storyboard></BeginStoryboard>
                      </Trigger.EnterActions>
                    </Trigger>
                  </Style.Triggers>
                </Style>
                """);
            var border = new Border { Style = style, Height = 10 };
            Host(border, 300, 100);
            border.Tag = "on";
            DoEvents(100);
            True(border.Width < 50, $"still moving: {border.Width}");
        });
    }

    private void MouseOver(Func<FrameworkElement> create, Point? at = null) => Same(create, (window, c, on) =>
    {
        Point p = on ? c.TranslatePoint(at ?? new Point(c.ActualWidth / 2, c.ActualHeight / 2), (UIElement)PresentationSource.FromVisual(c).RootVisual) : new Point(395, 395);
        window.MouseMove(p.X, p.Y);
    });

    private void Same(Func<FrameworkElement> create, Action<HeadlessWindow, FrameworkElement, bool> change)
    {
        string[] animated = null;
        WithFluent(true, () => animated = Run(create, change, 700));
        WithFluent(false, () =>
        {
            string[] off = Run(create, change, 0);
            for (int i = 0; i < off.Length; i++)
            {
                if (animated[i] != off[i])
                {
                    string[] a = animated[i].Split('\n'), b = off[i].Split('\n');
                    int line = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(n => a[n] != b[n], -1);
                    True(false, $"step {i}: {(line < 0 ? $"{a.Length} and {b.Length} elements" : $"after the animation {a[line]}, without {b[line]}")}");
                }
            }
        });
        True(animated.Distinct().Count() > 1, $"the change is visible: {animated[0]}");
    }

    private string[] Run(Func<FrameworkElement> create, Action<HeadlessWindow, FrameworkElement, bool> change, int wait)
    {
        FrameworkElement control = create();
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Top;
        HeadlessWindow window = Host(control, 400, 400);
        window.MouseMove(395, 395);
        DoEvents(700);
        var looks = new List<string>();
        foreach (bool on in new[] { true, false, true, false })
        {
            change(window, control, on);
            DoEvents(wait);
            DoEvents();
            DoEvents();
            looks.Add(Look(control));
        }

        return [.. looks];
    }

    private static void WithFluent(bool animations, Action action)
    {
        ThemeMode before = Application.Current.ThemeMode;
        SetAnimations(animations);
        Application.Current.ThemeMode = ThemeMode.Light;
        try
        {
            Equal(animations, SystemParameters.ClientAreaAnimation);
            action();
        }
        finally
        {
            Application.Current.ThemeMode = before;
            SetAnimations(true);
        }
    }

    // The system parameters are kept until the system tells of a change.
    private static void SetAnimations(bool on)
    {
        Platform.HeadlessSettings.SetReduceMotion(!on);
        typeof(SystemParameters).GetMethod("InvalidateCache", BindingFlags.Static | BindingFlags.NonPublic, []).Invoke(null, null);
    }

    // What the storyboards of the theme change, for every element of the control and its popups.
    private static string Look(FrameworkElement control)
    {
        var lines = new List<string>();
        Add(control, 0);
        if (control.ContextMenu is { IsOpen: true } menu)
        {
            Add(menu, 0);
        }

        return string.Join("\n", lines);

        void Add(DependencyObject o, int depth)
        {
            if (o is UIElement { Visibility: not Visibility.Visible } and not Popup)
            {
                lines.Add($"{depth} {o.GetType().Name} hidden");
                return;
            }

            if (o is UIElement e)
            {
                Matrix m = e.RenderTransform.Value;
                Brush background = (o as Border)?.Background ?? (o as Panel)?.Background ?? (o as Control)?.Background ?? (o as Shape)?.Fill;
                Brush foreground = (o as TextBlock)?.Foreground;
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{depth} {o.GetType().Name} {(o as FrameworkElement)?.Name} {e.RenderSize.Width:0.#}x{e.RenderSize.Height:0.#} {e.Opacity:0.##} [{m.M11:0.##} {m.M12:0.##} {m.OffsetX:0.#} {m.OffsetY:0.#}] {background}/{background?.Opacity:0.##} {foreground}"));
                if (e is Popup { IsOpen: true, Child: { } child })
                {
                    Add(child, depth + 1);
                }
            }

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                Add(VisualTreeHelper.GetChild(o, i), depth + 1);
            }
        }
    }
}
