[![WPF-NT: the WPF you know, on New Technology. Run the live demo in your browser, no install.](https://raw.githubusercontent.com/iceteagroup/WPF-NT/main/docs/images/banner/banner-dark.svg)](https://wpf-nt.org)

[Live demo](https://wpf-nt.org) · [Gallery](https://wpf-nt.org/gallery) · [Docs](https://wpf-nt.org/docs/) · [Designer](https://wpf-nt.org/gallery#designer)

# IceTeaGroup.WPF-NT.Reactor

NT Reactor for [WPF NT](https://wpf-nt.org): user interfaces written as C# components with state, no XAML. A
component's `Render` returns a tree of nodes; changing the state renders it again, and a reconciler changes only the
WPF NT elements that differ.

```csharp
using System.Windows.Controls;
using System.Windows.Controls.Reactor;
using NT.Reactor;

ReactorApp.Run<Counter>("Counter", 360, 200);

public sealed class CounterState { public int Count { get; set; } }

public sealed class Counter : ReactorComponent<CounterState>
{
    public override VisualNode Render() =>
        StackPanel().Margin(new Thickness(24)).Children(
            TextBlock().Text($"Count: {State.Count}").FontSize(24),
            Button().Content("+1").OnClick(_ => SetState(s => s.Count++)));
}
```

Every public element of WPF NT and its modern controls has a factory (`Button()`, `DataGrid()`, `Gauge()`), a method per
property (`.Content(...)`, `.IsEnabled(false)`), two per event (`.OnClick(b => ...)`, `.OnClick((b, e) => ...)`) and
one per attached property (`.GridRow(1)`, `.DockPanelDock(Dock.Top)`). The same model is available for WinForms NT
(`IceTeaGroup.WinForms-NT.Reactor`) and MAUI NT (`IceTeaGroup.MAUI-NT.Reactor`).

Your own and third-party controls get the same methods from `[assembly: ReactorWrapper(typeof(MyControl))]`: the
package includes a source generator that writes them at compile time.
