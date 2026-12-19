# UI tests of your application

`System.Windows.Testing.HeadlessApp` (in `WpfNt.Modern`) runs your windows on the headless platform: no display, no
window manager, the same pixels on every machine, in any test framework. Input goes through the platform window as a
desktop delivers it, so hit testing, routed events, commands, focus, bindings and rendering run as they do for a user.

```csharp
using System.Windows.Testing;

[Fact]
public void GreetsTheUser()
{
    using var app = HeadlessApp.Start();          // before the first WPF object of the process
    var window = app.Show(new MainWindow());
    app.Type("NameBox", "Linus");                 // focuses the element, types a key at a time
    app.Click("OkButton");                        // by x:Name or AutomationId, or app.Click(element)
    Assert.Equal("Hello, Linus", app.Find<TextBlock>("Status").Text);
    app.Press("Ctrl+S");                          // keys on the focused element of the active window
    app.WaitUntil(() => viewModel.IsSaved);       // runs the dispatcher until true
    File.WriteAllBytes("main.png", app.Screenshot(window));
}
```

| Member | What it does |
| --- | --- |
| `Start()` | Starts the headless platform (or joins the one in use) and an `Application`. |
| `Show(window)` | Shows a window, lays it out and renders it. |
| `Find(name)`, `Find<T>(name)` | An element of a shown window by x:Name or AutomationId (the newest window first). |
| `Click`, `DoubleClick` | Mouse input at the middle of an element (or at a point of it). |
| `Type(element, text)`, `Press(keys)` | Keyboard input: text a key at a time; keys such as `Enter`, `Alt+F4`, `Shift+Tab`. |
| `DoEvents()`, `WaitUntil(condition, timeout)` | Runs pending work until every change is rendered and presented. |
| `Screenshot(window)` | The window's last presented frame as PNG bytes. |
| `Platform` | The `HeadlessPlatform`: windows and their frames, screens, system settings. |

An exception a handler throws on the UI thread is thrown again by the call that ran it, so the test fails with it. Run
the UI tests of an assembly one after the other (xUnit: `[assembly: CollectionBehavior(DisableTestParallelization = true)]`).

The accessibility audit fits the same tests:

```csharp
Assert.DoesNotContain(System.Windows.Automation.AccessibilityAudit.Run(window),
    i => i.Severity == System.Windows.Automation.AccessibilitySeverity.Error);
```
