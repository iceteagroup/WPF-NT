// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Reactor;
using NT.Reactor;

namespace ReactorSample;

public sealed class MainState
{
    public int Count { get; set; }
    public string Name { get; set; } = "";
    public bool Agree { get; set; }
    public double Volume { get; set; } = 30;
    public List<string> Items { get; set; } = ["Apple", "Banana", "Cherry"];
}

/// <summary>A counter, a form, a list rendered from state and a child component with its own state.</summary>
public sealed class MainPage : ReactorComponent<MainState>
{
    public override VisualNode Render() =>
        ScrollViewer().Content(
            StackPanel().Margin(new Thickness(20)).Children(
                TextBlock().Text("NT Reactor on WPF NT").FontSize(24).Name("Title"),
                TextBlock().Text($"Counter: {State.Count}").Name("CounterLabel"),
                Badge().Caption("Stars").Count(State.Count).Name("Stars"),
                StackPanel().Orientation(Orientation.Horizontal).Children(
                    Button().Content("Increment").Name("Inc").Margin(new Thickness(0, 4, 8, 4)).OnClick(_ => SetState(s => s.Count++)),
                    Button().Content("Reset").Name("Reset").Margin(new Thickness(0, 4, 0, 4)).OnClick(_ => SetState(s => s.Count = 0))),
                TextBox().Text(State.Name).Name("NameBox").OnTextChanged(t => SetState(s => s.Name = t.Text)),
                TextBlock().Text(State.Name.Length == 0 ? "Hello, stranger" : $"Hello, {State.Name}").Name("Greeting"),
                CheckBox().Content("I agree").IsChecked(State.Agree).Name("Agree")
                    .OnClick(c => SetState(s => s.Agree = c.IsChecked == true)),
                TextBlock().Text(State.Agree ? "Agreed" : "Not agreed").Name("AgreeLabel"),
                Slider().Minimum(0).Maximum(100).Value(State.Volume).Name("Volume")
                    .OnValueChanged((_, e) => SetState(s => s.Volume = e.NewValue)),
                TextBlock().Text($"Volume: {State.Volume:0}").Name("VolumeLabel"),
                Button().Content("Add item").Name("Add").OnClick(_ => SetState(s => s.Items = [.. s.Items, $"Item {s.Items.Count + 1}"])),
                ListBox().Height(140).Name("List").ItemsSource(State.Items, item => TextBlock().Text(item).Padding(new Thickness(2))),
                Grid().Rows("Auto, Auto").Columns("*, *").Margin(new Thickness(0, 8, 0, 0)).Children(
                    TextBlock().Text("Grid cell 0,0").Cell(0, 0),
                    TextBlock().Text("Grid cell 0,1").Cell(0, 1),
                    TextBlock().Text($"Items: {State.Items.Count}").Name("ItemCount").Cell(1, 0, columnSpan: 2)),
                new ChildCounter { Title = "Child component" }));
}

public sealed class ChildState
{
    public int Clicks { get; set; }
}

/// <summary>A component with its own state, kept across the parent's renders.</summary>
public sealed class ChildCounter : ReactorComponent<ChildState>
{
    public string Title { get; init; } = "";

    public override VisualNode Render() =>
        Border().BorderBrush(System.Windows.Media.Brushes.Gray).BorderThickness(new Thickness(1)).Padding(new Thickness(10))
            .Margin(new Thickness(0, 8, 0, 0)).Child(
                StackPanel().Children(
                    TextBlock().Text($"{Title}: {State.Clicks}").Name("ChildLabel"),
                    Button().Content("Child +1").Name("ChildInc").OnClick(_ => SetState(s => s.Clicks++))));
}
