// The headless platform is one per process: run the UI tests one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Company.ClassLibrary1;

public class UITests
{
    [Fact]
    public void ClickUpdatesTheText()
    {
        using var app = HeadlessApp.Start();          // before the first WPF object of the process

        // A window of the app under test goes here (new MainWindow()); this one is built in place.
        var status = new TextBlock { Name = "Status", Text = "Waiting" };
        var button = new Button { Name = "OkButton", Content = "OK" };
        button.Click += (_, _) => status.Text = "Clicked";
        var window = new Window { Title = "Under test", Width = 320, Height = 160, Content = new StackPanel { Children = { button, status } } };

        app.Show(window);
        app.Click("OkButton");                        // by x:Name or AutomationId

        Assert.Equal("Clicked", app.Find<TextBlock>("Status").Text);
        File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "ui-test.png"), app.Screenshot(window));
    }
}
