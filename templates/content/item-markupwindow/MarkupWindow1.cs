using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Markup;
using static System.Windows.Controls.Markup.GridSize;

namespace Company.Namespace;

/// <summary>
/// A window written in fluent markup. Build() runs again after a code change under hot reload (dotnet watch).
/// </summary>
public sealed class MarkupWindow1 : Window, IMarkupView
{
    public MarkupWindow1()
    {
        this.Title("MarkupWindow1")
            .Width(640).Height(400)
            .WindowStartupLocation(WindowStartupLocation.CenterOwner);
        Build();
    }

    public void Build()
    {
        this.Content(
            new Grid()
                .Margin(16)
                .Columns(Auto, Star)
                .Rows(Auto, Auto, Star)
                .Children(
                    new TextBlock().Text("Name").VerticalAlignment(VerticalAlignment.Center).Margin(new Thickness(0, 0, 12, 0)),
                    new TextBox().Name("NameBox").Cell(0, 1),
                    new Button().Content("OK").Padding(new Thickness(12, 4, 12, 4)).Margin(new Thickness(0, 12, 0, 0)).HorizontalAlignment(HorizontalAlignment.Left).Cell(1, 1)
                        .OnClick(_ => Close())));
    }
}
