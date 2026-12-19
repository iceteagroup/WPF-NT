// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;

namespace FluentMarkup;

/// <summary>
/// A customer editor and a small dashboard, written in fluent markup (docs/MARKUP.md): no XAML, no
/// InitializeComponent; the layout, the bindings, the styles and the event handlers are one expression. The same
/// window as WinForms-NT's and MAUI NT's samples/FluentMarkup, written for WPF.
/// </summary>
public sealed class MainWindow : Window, IMarkupView
{
    private static readonly Style<TextBlock> s_fieldLabel = new(
        (FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
        (FrameworkElement.MarginProperty, new Thickness(0, 6, 12, 6)));

    private readonly CustomerViewModel _customer = new();

    public MainWindow()
    {
        this.Title("Fluent markup")
            .Width(980).Height(600)
            .WindowStartupLocation(WindowStartupLocation.CenterScreen);
        Build();
    }

    /// <summary>The content; hot reload (dotnet watch) runs it again after a code change (IMarkupView).</summary>
    public void Build()
    {
        this.DataContext(_customer)
            .Content(
                new Grid()
                    .Margin(16)
                    .Columns(Stars(1), Stars(1))
                    .Rows(Auto, Star, Auto)
                    .Children(Header(), CustomerEditor().Cell(1, 0), Dashboard().Cell(1, 1), Buttons().Cell(2, 0).ColumnSpan(2)));
    }

    private static FrameworkElement Header() => new StackPanel()
        .Orientation(Orientation.Horizontal)
        .Cell(0, 0).ColumnSpan(2).Margin(0, 0, 0, 12)
        .Children(
            new TextBlock().Bind(nameof(CustomerViewModel.Name)).Font(size: 26, bold: true),
            new ChipLabel().Text("VIP").Tone(ChipTone.Success).Variant(ChipVariant.Soft).ShowDot().Margin(12, 0, 0, 0).CenterVertical()
                .Bind(VisibilityProperty, nameof(CustomerViewModel.Vip), convert: v => v is true ? Visibility.Visible : Visibility.Collapsed));

    private static FrameworkElement CustomerEditor() => new GroupBox()
        .Header("Customer")
        .Margin(0, 0, 8, 0).Padding(12)
        .Content(
            new Grid()
                .Columns(Auto, Star)
                .Rows(Auto, Auto, Auto, Auto, Auto, Auto, Star)
                .Children(
                    new TextBlock().Text("Name").Style(s_fieldLabel).Cell(0, 0),
                    new TextBox().Bind(nameof(CustomerViewModel.Name)).Margin(0, 4).Cell(0, 1),
                    new TextBlock().Text("Email").Style(s_fieldLabel).Cell(1, 0),
                    new TextBox().Bind(nameof(CustomerViewModel.Email)).Margin(0, 4).Cell(1, 1),
                    new TextBlock().Text("Country").Style(s_fieldLabel).Cell(2, 0),
                    new ComboBox().ItemsSource(CustomerViewModel.Countries)
                        .Bind(nameof(CustomerViewModel.Country)).Margin(0, 4).Cell(2, 1),
                    new TextBlock().Text("Credit limit").Style(s_fieldLabel).Cell(3, 0),
                    new NumericUpDown().Maximum(100_000).Minimum(0).Increment(500).FormatString("{0:N0}")
                        .Bind(nameof(CustomerViewModel.CreditLimit)).Margin(0, 4).Cell(3, 1),
                    new TextBlock().Text("Credit used").Style(s_fieldLabel).Cell(4, 0),
                    new NumericUpDown().Maximum(100_000).Minimum(0).Increment(250).FormatString("{0:N0}")
                        .Bind(nameof(CustomerViewModel.CreditUsed)).Margin(0, 4).Cell(4, 1),
                    new CheckBox().Text("VIP customer").Bind(nameof(CustomerViewModel.Vip)).Margin(0, 8, 0, 0).Cell(5, 1)));

    private static FrameworkElement Dashboard() => new Grid()
        .Margin(8, 0, 0, 0)
        .Columns(Star, Star)
        .Rows(Auto, Auto, Star)
        .Children(
            new KpiPanel().Title("Credit used").Icon("wallet").Tone(KpiTone.Primary)
                .Bind(nameof(CustomerViewModel.CreditUsed), format: "{0:N0} €")
                .Height(110).Margin(0, 0, 4, 0).Cell(0, 0),
            new KpiPanel().Title("Credit limit").Tone(KpiTone.Neutral)
                .Bind(nameof(CustomerViewModel.CreditLimit), format: "{0:N0} €")
                .Height(110).Margin(4, 0, 0, 0).Cell(0, 1),
            new MeterBar().Label("Credit use").Format("{0:0}%").Maximum(100)
                .Thresholds(new MeterThreshold().From(70).Tone(MeterTone.Warning), new MeterThreshold().From(90).Tone(MeterTone.Danger))
                .Bind(nameof(CustomerViewModel.CreditUse))
                .Margin(0, 12).Cell(1, 0).ColumnSpan(2),
            new ChartView().Title("Orders per month")
                .Series(
                    new ChartSeries().Name("2026").ChartType(ChartType.Column).Points(Months([12, 18, 15, 22, 27, 25])),
                    new ChartSeries().Name("2025").ChartType(ChartType.Line).Smooth().Points(Months([10, 12, 14, 16, 18, 21])))
                .Cell(2, 0).ColumnSpan(2));

    private static FrameworkElement Buttons() => new StackPanel()
        .Orientation(Orientation.Horizontal)
        .End().Margin(0, 12, 0, 0)
        .Children(
            new TextBlock().Bind(nameof(CustomerViewModel.Status)).CenterVertical().Margin(0, 0, 16, 0),
            new Button().Text("Dark theme").Size(110, 34).Margin(8, 0, 0, 0)
                .OnClick(b => Application.Current.ThemeMode = (string)b.Content == "Dark theme" ? ThemeMode.Dark : ThemeMode.Light)
                .Themed((b, dark) => b.Content = dark ? "Light theme" : "Dark theme"),
            new Button().Text("Clear").Size(110, 34).Margin(8, 0, 0, 0).BindCommand((CustomerViewModel vm) => vm.ResetCommand),
            new Button().Text("Save").Size(110, 34).Margin(8, 0, 0, 0)
                .Background(Color.FromRgb(37, 99, 235)).Foreground(Colors.White).Bold().BindCommand((CustomerViewModel vm) => vm.SaveCommand));

    private static ChartPoint[] Months(double[] values) =>
        values.Select((v, i) => new ChartPoint().Category(new DateTime(2026, i + 1, 1).ToString("MMM")).Value(v)).ToArray();
}
