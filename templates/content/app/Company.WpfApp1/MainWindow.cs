namespace Company.WpfApp1;

/// <summary>
/// The main window, written in fluent markup: the layout, the bindings and the event handlers in one expression.
/// Build() runs again after a code change under hot reload (dotnet watch).
/// </summary>
public sealed class MainWindow : Window, IMarkupView
{
    private int _clicks;

    public MainWindow()
    {
        this.Title("Company.WpfApp1")
            .Width(640).Height(400)
            .WindowStartupLocation(WindowStartupLocation.CenterScreen);
        Build();
    }

    public void Build()
    {
        TextBlock status = new TextBlock().Text("Not clicked yet").Margin(new Thickness(12, 0, 0, 0)).VerticalAlignment(VerticalAlignment.Center);
        this.Content(
            new Grid()
                .Margin(16)
                .Rows(Auto, Auto, Star)
                .Children(
                    new TextBlock().Text("Hello, WPF NT").FontSize(24).FontWeight(FontWeights.SemiBold),
                    new StackPanel().Orientation(Orientation.Horizontal).Margin(new Thickness(0, 16, 0, 0)).Cell(1, 0)
                        .Children(
                            new Button().Content("Click me").Padding(new Thickness(12, 4, 12, 4))
                                .OnClick(_ => status.Text = $"Clicked {++_clicks} time{(_clicks == 1 ? "" : "s")}"),
                            status)));
    }
}
