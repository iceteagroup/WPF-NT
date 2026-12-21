# NT Reactor

User interfaces for WPF NT written as C# components with state, with no XAML and no designer file. A component's
`Render` returns a tree of nodes; when its state changes it renders again, and a reconciler changes only the
controls that differ. Package `IceTeaGroup.WPF-NT.Reactor`, namespace `System.Windows.Controls.Reactor`, source in `src/Reactor`.

```csharp
using System.Windows;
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

Every public control of WPF NT, modern controls included, has a factory on `ReactorComponent`, so `Render` can
write `Button()` even where a `using` brings in the `Button` type. The same model, with the same core, is available
for the other stacks: `IceTeaGroup.WinForms-NT.Reactor`, `IceTeaGroup.WPF-NT.Reactor` and `IceTeaGroup.MAUI-NT.Reactor`.

## Hosting

- `ReactorApp.Run<TComponent>(title, width, height, configure)` starts an application with one window that renders the
  component.
- `ReactorWindow` is a `Window` whose content is a component; `ReactorHost` is a `ContentControl` that renders a
  component anywhere in an existing XAML or code UI, so a window can move to components one panel at a time.

## Children

`Children(...)` fills the element's natural child list: a `Panel`'s children, an `ItemsControl`'s items, the content of
a `ContentControl`, the child of a `Decorator`. Single slots have their own methods: `.Content(node)`, `.Child(node)`,
`.Header(node)`. Grids take `.Rows("Auto, *")`, `.Columns("200, *")` and `.Cell(row, column, rowSpan, columnSpan)` on the
children.

Lists of data go through `.ItemsSource(items, item => node)` on any `ItemsControl` (`ListBox`, `ComboBox`, `ListView`):
each item is rendered by its own root inside a `DataTemplate`, so virtualization keeps working.

## Components, state and props

A component derives from `ReactorComponent` (no state), `ReactorComponent<TState>` or
`ReactorComponent<TState, TProps>`. `State` is created with `new()` on first use; `SetState(s => s.Count++)` changes it
and schedules a render. Renders are batched: several `SetState` calls in one event handler give one render, and dirty
components render parents first.

A component's state survives its parent's renders as long as the component stays at the same place in the tree (same
type, same key). Props are what the parent passes in on every render:

```csharp
public sealed class DetailsProps { public int Count { get; set; } }

public sealed class Details : ReactorComponent<DetailsState, DetailsProps>
{
    public override VisualNode Render() => TextBlock().Text($"Count: {Props.Count}");
}

// in a parent's Render:
new Details { Props = { Count = State.Count } }
```

`OnMounted`, `OnWillUnmount` and `OnParametersChanged` can be overridden for work that goes with the component's life.

## Keys

Children are matched to the previous render by key, then by position among the unkeyed ones. Give items of a list
that can be reordered or filtered a key, so that each control keeps its own state (focus, selection, scroll):

```csharp
StackPanel().Children(State.Items.Select(item => TextBlock().Text(item.Name).WithKey(item.Id)))
```

A child whose type changes at a place is replaced; one whose type stays is updated in place, and only the properties
that differ from the previous render are set. A property that a render no longer sets goes back to its default.

## Properties, events and defaults

The generated methods follow the stack's public API:

- one method per public settable property, named like the property (`.Margin(...)`, `.IsEnabled(false)`); a `bool`
  property's method takes `true` when called without a value;
- two methods per public event, `On{Event}(c => ...)` and `On{Event}((c, e) => ...)`, given the typed control;
- obsolete and editor-hidden members are left out, and an override gets no second method.

Dependency properties are set with `SetValue` (skipped when the element already has the value) and reset with `ClearValue`, so a style, template or inherited value comes back. CLR properties are reset through a public `Reset{Name}()` method, a `[DefaultValue]`, `TypeDescriptor`, or the value of a new instance, in that order.

Attached properties have a method named after their owner: `.GridRow(1)`, `.DockPanelDock(Dock.Top)`, `.CanvasLeft(20)`.

Anything the generated methods do not cover can be set with `.Set(...)` (`.Set(Canvas.LeftProperty, 20.0)`, any dependency property).

## Your own controls

`[assembly: ReactorWrapper(typeof(...))]` asks the NT Reactor source generator, which comes with the package, for the
same methods for a control of the application or of a third-party library:

```csharp
using NT.Reactor;

[assembly: ReactorWrapper(typeof(MyApp.Badge))]

namespace MyApp;

public class Badge : TextBlock
{
    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int), typeof(Badge), new PropertyMetadata(0));

    public int Count { get => (int)GetValue(CountProperty); set => SetValue(CountProperty, value); }

    [DefaultValue("Badge")]
    public string Caption { get; set; } = "Badge";

    public event EventHandler? CountChanged;
}
```

The generator writes `Badge()`, `.Count(...)`, `.Caption(...)` and `.OnCountChanged(...)` into the assembly's root
namespace; a global `using static` brings `Badge()` into every file. Members that a stack base class already has keep
the adapter's methods (`.Margin(...)`, `.Name(...)`), and a wrapped control deriving from another wrapped control gets
only its own members. Another assembly uses the factories with `using static {RootNamespace}.ReactorWrappers;`.

Errors: NTR001 (no NT Reactor adapter referenced), NTR002 (not a WPF NT control), NTR003 (sealed with no public
parameterless constructor).

## Hot reload

The core registers a `MetadataUpdateHandler`: after a hot reload edit, every mounted root renders again, so a change
to a `Render` method shows at once, with the state kept.

## How it is built

- **The core** (components, state, the keyed reconciler, batched renders, hot reload) is framework-neutral and lives
  in [iceteagroup/Reactor-NT.Core](https://github.com/iceteagroup/Reactor-NT.Core), a submodule of this repository at
  `src/Reactor/core`. It is not a package of its own: `IceTeaGroup.WPF-NT.Reactor` carries `NT.Reactor.dll` and the source generator.
- **The adapter** (`src/Reactor/WpfNt.Reactor`) gives the core the WPF NT side: node creation, child slots, hosting and
  the property keys. It builds against the published `IceTeaGroup.WPF-NT` package, like an application, not with the
  repository's own build.
- **The generated code** (`src/Reactor/WpfNt.Reactor/Generated`) is written by `src/Reactor/generate.sh` with the core's
  `tools/reactor-gen`, from the public API of the stack package (core/docs/GENERATOR.md). Run it after moving the
  adapter to a newer `IceTeaGroup.WPF-NT` and commit the result.

Building from a clone:

```
git submodule update --init src/Reactor/core
dotnet build src/Reactor/samples/ReactorSample
```

## Sample and tests

`src/Reactor/samples/ReactorSample` is a counter, a form, a list from state, a child component with its own state and
a `[ReactorWrapper]` control. Its `smoke.mcs` script drives it headless:

```
cd src/Reactor/samples/ReactorSample
dotnet build
WPFNT_PLATFORM=Headless dotnet bin/Debug/net10.0/ReactorSample.dll --script smoke.mcs --out shots
```

The `reactor` workflow (`.github/workflows/reactor.yml`) builds the adapter, runs the script and packs `IceTeaGroup.WPF-NT.Reactor`.
The core's own tests are in the core repository.
