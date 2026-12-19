// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Markup;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static System.Windows.Controls.Markup.GridSize;

namespace WpfNt.Modern.Tests;

/// <summary>The fluent markup layer (System.Windows.Controls.Markup, docs/MARKUP.md).</summary>
public sealed class MarkupTests : ModernTest
{
    private sealed class Customer : INotifyPropertyChanged
    {
        private string _name = "";
        private bool _active;
        private double _credit;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Name { get => _name; set => Set(ref _name, value); }

        public bool Active { get => _active; set => Set(ref _active, value); }

        public double Credit { get => _credit; set => Set(ref _credit, value); }

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    [Test]
    public void GeneratedSettersChainAndKeepTheType()
    {
        Button button = new Button().Content("OK").IsEnabled(false).Name("ok").Width(120).Margin(4, 8);

        Equal("OK", button.Content);
        True(!button.IsEnabled);
        Equal("ok", button.Name);
        Equal(120.0, button.Width);
        Equal(new Thickness(4, 8, 4, 8), button.Margin);
        Equal("Save", new Button().Text("Save").Content);
    }

    [Test]
    public void BoolSettersDefaultToTrue()
    {
        Grid grid = new Grid().ShowGridLines();
        True(grid.ShowGridLines);
        True(!grid.ShowGridLines(false).ShowGridLines);
    }

    [Test]
    public void CollectionAddersAddItemsInOrder()
    {
        ComboBox combo = new ComboBox().Items("Red", "Green", "Blue").SelectedIndex(1);
        Equal(3, combo.Items.Count);
        Equal("Green", combo.SelectedItem);

        StackPanel panel = new StackPanel().Children(new TextBlock(), new TextBlock());
        Equal(2, panel.Children.Count);

        Menu menu = new Menu().Items(new MenuItem().Header("File").Items(new MenuItem().Header("Open"), new MenuItem().Header("Exit")));
        Equal(2, ((MenuItem)menu.Items[0]).Items.Count);
    }

    [Test]
    public void EventHelpersPassTheElement()
    {
        Button clicked = null;
        Button button = new Button().OnClick(b => clicked = b);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Equal(button, clicked);

        double? value = null;
        Slider slider = new Slider().Maximum(100).OnValueChanged((s, e) => value = e.NewValue);
        slider.Value = 42;
        Equal(42.0, value);
    }

    [Test]
    public void AssignAndInvoke()
    {
        StackPanel panel = new StackPanel().Children(
            new TextBlock().Text("A").Assign(out TextBlock a),
            new TextBlock().Invoke(t => t.Text = "B"));

        Equal(a, panel.Children[0]);
        Equal("B", ((TextBlock)panel.Children[1]).Text);
    }

    [Test]
    public void RowsColumnsAndCells()
    {
        Grid grid = new Grid()
            .Columns(Auto, Star, Stars(2), 120)
            .Rows(Auto, 30)
            .Children(
                new TextBlock().Cell(1, 2).Assign(out TextBlock label),
                new TextBox().Row(0).Column(1, span: 3).Assign(out TextBox text));

        Equal(4, grid.ColumnDefinitions.Count);
        Equal(2, grid.RowDefinitions.Count);
        True(grid.ColumnDefinitions[0].Width.IsAuto);
        Equal(new GridLength(2, GridUnitType.Star), grid.ColumnDefinitions[2].Width);
        Equal(new GridLength(120), grid.ColumnDefinitions[3].Width);
        Equal(new GridLength(30), grid.RowDefinitions[1].Height);
        Equal((1, 2), (Grid.GetRow(label), Grid.GetColumn(label)));
        Equal((0, 1, 3), (Grid.GetRow(text), Grid.GetColumn(text), Grid.GetColumnSpan(text)));
    }

    [Test]
    public void AlignmentCombines()
    {
        Button end = new Button().End().Bottom();
        Equal((HorizontalAlignment.Right, VerticalAlignment.Bottom), (end.HorizontalAlignment, end.VerticalAlignment));
        Button center = new Button().Center();
        Equal((HorizontalAlignment.Center, VerticalAlignment.Center), (center.HorizontalAlignment, center.VerticalAlignment));
        Button fill = new Button().FillHorizontal().Top();
        Equal((HorizontalAlignment.Stretch, VerticalAlignment.Top), (fill.HorizontalAlignment, fill.VerticalAlignment));
        Equal(Dock.Bottom, DockPanel.GetDock(new Border().DockBottom()));
    }

    [Test]
    public void ColorsFontsAndPadding()
    {
        Border border = new Border().Background(Colors.Red).Padding(6);
        Equal(Colors.Red, ((SolidColorBrush)border.Background).Color);
        Equal(new Thickness(6), border.Padding);

        TextBlock text = new TextBlock().Font("Arial", 18, bold: true).Foreground(Colors.Blue);
        Equal(18.0, text.FontSize);
        Equal(FontWeights.Bold, text.FontWeight);
        Equal(Colors.Blue, ((SolidColorBrush)text.Foreground).Color);
        Equal(FontStyles.Italic, new Button().Italic().FontStyle);
    }

    [Test]
    public void BindingsUseTheDataContext()
    {
        var customer = new Customer { Name = "Ada", Active = true };
        StackPanel panel = new StackPanel()
            .DataContext(customer)
            .Children(
                new TextBox().Bind(nameof(Customer.Name), updateSourceTrigger: System.Windows.Data.UpdateSourceTrigger.PropertyChanged).Assign(out TextBox name),
                new CheckBox().Bind(nameof(Customer.Active)).Assign(out CheckBox active),
                new TextBlock().Bind(TextBlock.TextProperty, nameof(Customer.Name), convert: v => ((string)v)?.ToUpperInvariant()).Assign(out TextBlock upper),
                new TextBlock().Bind(TextBlock.TextProperty, nameof(Customer.Credit), format: "Credit: {0:0.00}").Assign(out TextBlock credit));
        Host(panel, 300, 200);
        DoEvents();

        Equal("Ada", name.Text);
        Equal(true, active.IsChecked);
        Equal("ADA", upper.Text);

        customer.Name = "Grace";
        customer.Credit = 12.5;
        DoEvents();
        Equal("Grace", name.Text);
        Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, "Credit: {0:0.00}", 12.5), credit.Text);

        name.Text = "Linus";
        Equal("Linus", customer.Name);
    }

    [Test]
    public void BindCommandAndExplicitSource()
    {
        var command = new RoutedCommand();
        var model = new { Save = (System.Windows.Input.ICommand)command };
        Button button = new Button().BindCommand("Save", parameter: 7, source: model);
        Equal(command, button.Command);
        Equal(7, button.CommandParameter);
    }

    [Test]
    public void TypedBindingsReadThePathFromTheLambda()
    {
        var customer = new Customer { Name = "Ada", Active = true };
        StackPanel panel = new StackPanel()
            .DataContext(customer)
            .Children(
                new TextBox().Bind((Customer c) => c.Name, updateSourceTrigger: System.Windows.Data.UpdateSourceTrigger.PropertyChanged).Assign(out TextBox name),
                new CheckBox().Bind((Customer c) => c.Active).Assign(out CheckBox active),
                new TextBlock().Bind(TextBlock.TextProperty, (Customer c) => c.Name, convert: v => ((string)v)?.ToUpperInvariant()).Assign(out TextBlock upper));
        Host(panel, 300, 200);
        DoEvents();

        Equal("Ada", name.Text);
        Equal(true, active.IsChecked);
        Equal("ADA", upper.Text);
        customer.Name = "Grace";
        DoEvents();
        Equal("Grace", name.Text);
    }

    private sealed class CommandHolder
    {
        public ICommand Save { get; } = new RoutedCommand();
    }

    [Test]
    public void TypedCommandBindingsAndPathParsing()
    {
        var model = new CommandHolder();
        Button button = new Button().BindCommand((CommandHolder m) => m.Save, parameter: 7, source: model);
        Equal(model.Save, button.Command);
        Equal(7, button.CommandParameter);

        Equal("Name", BindingPath.FromLambda("c => c.Name"));
        Equal("Customer.City", BindingPath.FromLambda("(Order o) => o.Customer!.City"));
        Equal(".", BindingPath.FromLambda("x => x"));
        Throws<ArgumentException>(() => BindingPath.FromLambda("selector"));
        Throws<ArgumentException>(() => BindingPath.FromLambda("c => c.Name.ToUpper()"));
        Func<Customer, object> variable = c => c.Name;
        Throws<ArgumentException>(() => new TextBlock().Bind(variable));
    }

    [Test]
    public void StylesConvertToWpfStyles()
    {
        Style<Control> baseStyle = new((Control.ForegroundProperty, Brushes.White));
        Style<Button> primary = new Style<Button>((Control.BackgroundProperty, Brushes.Blue)).BasedOn(baseStyle);

        Button button = new Button().Style(primary);
        Host(button, 100, 40);
        DoEvents();

        Equal(typeof(Button), button.Style.TargetType);
        Equal(Brushes.Blue, button.Background);
        Equal(Brushes.White, button.Foreground);
    }

    [Test]
    public void ModernControlsHaveTheirMethods()
    {
        MeterBar meter = new MeterBar().Maximum(200).Value(150).Label("Disk");
        Equal(150.0, meter.Value);

        SegmentedButton segments = new SegmentedButton().Items(
            new Segment().Text("Day"), new Segment().Text("Week"), new Segment().Text("Month")).SelectedIndex(2);
        Equal(3, segments.Items.Count);

        ChartView chart = new ChartView().Title("Sales").Series(
            new ChartSeries().Name("2026").ChartType(ChartType.Column).Points(
                new ChartPoint().Category("Q1").Value(10), new ChartPoint().Category("Q2").Value(14)));
        Equal(2, chart.Series[0].Points.Count);

        Equal(KpiPanel.ValueProperty, MarkupExtensions.DefaultBindingProperty(typeof(KpiPanel)));
    }

    [Test]
    public void ThemedRunsWhenLoadedAndForDark()
    {
        var calls = new List<bool>();
        Border border = new Border().Themed((b, dark) => calls.Add(dark));
        ModernTheme.SetIsDark(border, true);
        Host(border, 50, 50);
        DoEvents();
        True(calls.Count >= 2, "runs when created and when loaded");
        True(calls[^1], "the last run sees the dark palette");
    }
}
