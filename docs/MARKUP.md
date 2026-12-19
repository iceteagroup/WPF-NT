# Fluent markup

WPF user interfaces written as C# expressions instead of XAML, in the style of C# Markup
(CommunityToolkit.Maui.Markup): the layout, the bindings, the styles and the event handlers in one expression that
reads like the tree it builds. Namespace `System.Windows.Controls.Markup`, in WpfNt.Modern
(`src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/Markup`), which every WPF NT application references: nothing to install,
one using to opt in. XAML and markup mix freely: a XAML window can hold elements built in code and the other way round.

WinForms-NT (`System.Windows.Forms.Markup`, iceteagroup/WinForms-NT docs/MARKUP.md) and MAUI NT (`MauiNt.Markup`,
iceteagroup/MAUI-NT docs/MARKUP.md) have their own layers with the same method names where the frameworks share a
concept (cells, alignment, bindings, styles, themes): markup reads alike on the three stacks. Each layer is written
for its framework and its controls; no code is shared.

```csharp
using System.Windows.Controls.Markup;
using static System.Windows.Controls.Markup.GridSize;

new Grid()
    .Columns(Auto, Star)
    .Rows(Auto, Auto, Star)
    .Children(
        new TextBlock().Text("Name").Cell(0, 0).CenterVertical(),
        new TextBox().Bind(nameof(Customer.Name)).Cell(0, 1),
        new CheckBox().Text("VIP").Bind(nameof(Customer.Vip)).Cell(1, 1),
        new Button().Text("Save").BindCommand(nameof(CustomerViewModel.Save)).Cell(2, 1).End().Top())
    .DataContext(viewModel);
```

![samples/FluentMarkup](images/markup/fluent-markup-light.png)

samples/FluentMarkup: a customer editor and a small dashboard (modern controls included), the whole window in markup
(`MainWindow.cs`, no XAML), light and [dark](images/markup/fluent-markup-dark.png).

## How it works

Every method is an extension method on `T`, constrained to the type that has the property, and returns the element
it was called on, as `T`: `new Button().Content("OK")` is still a `Button`, so the chain keeps going and the result
goes where a `Button` is expected. A method can have the name of a property (`Text`, `Margin`, `Value`): C# looks for
an extension method when a property is called like a method.

Two parts:

- **Generated** (`Markup/Generated/*.g.cs`, by `eng/WPF-NT/markup-gen.sh`): for every public element of
  `System.Windows`, `System.Windows.Controls`, `.Primitives`, `.Documents`, `.Shapes` and the modern controls
  (`System.Windows.Controls` and `System.Windows.Controls.Modern` in WpfNt.Modern, with their item models: `Segment`,
  `ChartSeries`, `ChartPoint`, `MeterThreshold`...),
  - a setter per settable property: `.Content("OK")`, `.Value(42)`, `.Orientation(Orientation.Horizontal)`,
    `.ItemsSource(rows)`; a `bool` setter defaults to `true` (`.IsReadOnly()`, `.ShowGridLines()`, `.Smooth()`);
  - an adder per get-only collection property (a collection the element owns): `.Children(a, b)`,
    `.Items("Red", "Green")`, `.Series(...)`, `.Thresholds(...)`, `.RowDefinitions(...)`, `.Inlines(...)`; a settable
    collection has its setter only;
  - two helpers per event: `.OnClick(b => ...)` (the element, typed) and, when the event has its own arguments,
    `.OnValueChanged((slider, e) => ...)`. A lambda or a method (`.OnClick(SaveClicked)` with
    `void SaveClicked(Button b)`).

  Obsolete, experimental and editor-hidden members are left out, and so are brushes, styles, triggers and animations
  (they have their own builders). Run `eng/WPF-NT/markup-gen.sh` after adding or changing public properties or events.
- **Hand-written** (`Markup/*.cs`): what needs more than a property, below.

## The methods

| Group | Methods | Notes |
|---|---|---|
| Any object | `Assign(out var x)`, `Invoke(x => ...)` | keep a reference; run any code in the chain |
| Size | `Size(w, h)`, `Size(s)`, `MinimumSize(w, h)`, `MaximumSize(w, h)`, `Location(x, y)` | plus the generated `Width`, `Height`...; `Location` is the position in a `Canvas` |
| Spacing | `Margin(all)`, `Margin(horizontal, vertical)`, `Margin(left, top, right, bottom)`, the same for `Padding` | `Padding` sets the element's own padding property (`Control`, `Border`, `TextBlock`...) |
| Colors and fonts | `Background(Color)`, `Foreground(Color or Brush)`, `Font(family, size, bold, italic)`, `Bold()`, `Italic()` | the generated `Background(Brush)` too; `Foreground` and the font set the inherited `TextElement` properties |
| Content | `Text("OK")` on content controls (`Content`), `Children(IEnumerable<UIElement>)` | the generated `Content(...)`, `Children(...)`, `Items(...)` |
| Grid | `Rows(...)`, `Columns(...)` on a `Grid`; `Row(r)`, `Row(r, span)`, `Column(c)`, `Column(c, span)`, `RowSpan(n)`, `ColumnSpan(n)`, `Cell(row, column)` | sizes: `GridSize` |
| Alignment | `Center()`, `CenterHorizontal()`, `CenterVertical()`, `Fill()`, `FillHorizontal()`, `FillVertical()`, `Start()`, `End()`, `Top()`, `Bottom()`, `CenterContent()` | `HorizontalAlignment` and `VerticalAlignment`; they combine: `.End().Bottom()` |
| Docking | `DockTop()`, `DockBottom()`, `DockLeft()`, `DockRight()`, `DockFill()` | `DockPanel.Dock`; the last child fills |
| Bindings | `Bind(path)`, `Bind(property, path)`, `BindCommand(path)` | and the generated `DataContext(...)`; below |
| Styles | `Style<T>` | the generated `.Style(style)` takes it; below |
| Themes | `Themed((e, dark) => ...)` | below |

### Grid sizes

`GridSize` is `Auto`, `Star` or `Stars(n)` or a number of device-independent pixels (an `int` or a `double`
converts, and so does a `GridLength`). With `using static System.Windows.Controls.Markup.GridSize;`,
`.Columns(Auto, Star, Stars(2), 120)`. `Cell` takes the row first, as grid coordinates do. The cells are attached
properties (`Grid.Row`...), set before the element is in the grid.

### Bindings

WPF bindings (`BindingOperations.SetBinding`) to the data context (`FrameworkElement.DataContext`, inherited; set
with the generated `.DataContext(x)`) or to a source.

- `.Bind(path)` binds the element's default property: `Text` (`TextBox`, `TextBlock`), `IsChecked` (toggle buttons),
  `Value` (range controls, `NumericUpDown`, the meters and gauges, `KpiPanel`), `SelectedItem` (selectors),
  `SelectedDate` (`DatePicker`, `Calendar`), `Source` (`Image`), else the first of `Value`, `Text`, `IsChecked`,
  `SelectedItem`, `ItemsSource`, `Content`, `DataSource` the type has (`MarkupExtensions.DefaultBindingProperty`).
- `.Bind(property, path)` binds another property: `.Bind(TextBlock.TextProperty, nameof(Customer.Name))`.
- Options, by name: `source:` binds to an object instead of the data context; `convert:` and `convertBack:` convert the
  values (`Func<object?, object?>`), or `converter:` (an `IValueConverter`) and `converterParameter:`; `format:` is the
  `StringFormat` (`"N0"`, `"{0:N0} €"`); `mode:` and `updateSourceTrigger:` as in WPF.
- `.BindCommand(path, parameter)` binds the command of a button, menu item or hyperlink (`ICommandSource`).

### Typed bindings

The path can be a lambda instead of a string: the compiler checks it, and renaming the property renames the binding.

```csharp
new TextBox().Bind((Customer c) => c.Name)                     // = .Bind("Name")
new Label().Bind((Order o) => o.Customer.City)                  // = .Bind("Customer.City")
new CheckBox().Bind(CheckBox.IsCheckedProperty, (Customer c) => c.Vip)
new Button().BindCommand((CustomerViewModel vm) => vm.Save)    // any ICommand, e.g. CommunityToolkit.Mvvm's IRelayCommand
```

The lambda is never called. The compiler passes its text (`[CallerArgumentExpression]`) and the path is read from it
(`BindingPath.FromLambda`), so there is no expression tree and no reflection: nothing for the trimmer or Native AOT to
keep. Write the lambda in the call, as a chain of properties from its parameter (`?.` and `!` are allowed; calls, casts
and indexers are not: use a string path for those). The other parameters are those of the string overloads. The three
NT stacks have the same methods.


### Hot reload

A window or user control that writes its content in `Build()` and implements `IMarkupView` is rebuilt when hot reload
(`dotnet watch`, Visual Studio's or Rider's Hot Reload) applies a code change: its content is cleared and `Build()`
runs again on the UI thread, so a change to the layout, a style or a handler shows without restarting. The view model
stays, and the bindings connect to it again.

```csharp
sealed class MainWindow : Window, IMarkupView
{
    readonly CustomerViewModel _customer = new();

    public MainWindow()
    {
        this.Title("Customers").Width(980).Height(600);
        Build();
    }

    public void Build() => this.DataContext(_customer).Content(new StackPanel().Children(
        new TextBox().Bind((CustomerViewModel c) => c.Name),
        new Button().Text("Save").BindCommand((CustomerViewModel vm) => vm.SaveCommand)));
}
```

`MarkupHotReload.Updated` is raised after each rebuild; `MarkupHotReload.Rebuild(view)` rebuilds a view by hand.

### MVVM with CommunityToolkit.Mvvm

The recommended view model is [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/)'s:
its source generators write the properties with change notification and the commands, with no reflection, so the view
model trims and compiles ahead of time like the typed bindings do. `samples/FluentMarkup` uses it.

```csharp
// <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.2" />
public sealed partial class CustomerViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditUse))]
    public partial decimal CreditUsed { get; set; }

    public double CreditUse => ...;

    [RelayCommand]                      // generates SaveCommand
    private void Save() => ...;
}

new TextBox().Bind((CustomerViewModel c) => c.Name),
new Button().Text("Save").BindCommand((CustomerViewModel vm) => vm.SaveCommand),
```

### Styles

`Style<T>` builds a WPF `Style` with target type `T` from setters (`(property, value)` pairs), `Set`, `SetResource`
(a dynamic resource: follows the theme), `Trigger` and `BasedOn`; it converts to `Style`.

```csharp
static readonly Style<TextBlock> FieldLabel = new(
    (FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center),
    (FrameworkElement.MarginProperty, new Thickness(0, 6, 12, 6)));

new TextBlock().Text("Name").Style(FieldLabel);
```

As with any WPF style, an element's `Style` replaces its implicit style: under the Fluent theme a button with its own
style loses the Fluent button look unless the style is based on it (`.BasedOn((Style)FindResource(typeof(Button)))`).
For a few values on one element, setters (`.Background(...)`, `.Bold()`) keep the theme's style.

### Themes

- `.Themed((element, dark) => ...)` runs when the element is created and loaded and again when the theme changes
  (the theme's resources: Fluent light and dark, the Android dark dictionary, `ModernTheme.IsDark`), with whether
  the element uses the dark palette (`ModernTheme.UsesDark`): a color, an image or a text that follows the theme.
- The theme itself is WPF's: `Application.ThemeMode` or `Window.ThemeMode` (docs/themes). The modern controls follow
  it by their palette names (docs/MODERN.md).

## The same markup on WinForms-NT and MAUI NT

| WPF NT | WinForms-NT | MAUI NT |
|---|---|---|
| `Grid` + `Rows`/`Columns`/`Cell` | `TableLayoutPanel` + the same methods | `Grid` + the same methods |
| `Children(...)`, `Content(...)`, `Text(...)` | `Children(...)` (`Controls`), `Text(...)` | `Children(...)`, `Content(...)`, `Text(...)` |
| `Background`, `Foreground` (`Color` or `Brush`) | `Background`, `Foreground` (`System.Drawing.Color`) | `Background`, `Foreground` (`Color`) |
| `HorizontalAlignment`/`VerticalAlignment` | anchors | `HorizontalOptions`/`VerticalOptions` |
| `DockTop()`... (`DockPanel`) | `DockTop()`... (`DockStyle`) | none (no dock panel) |
| `Bind(path)` with `DataContext(...)` | `Bind(path)` with `DataContext(...)` (Windows Forms bindings) | `Bind(path)` with `DataContext(...)` or `BindingContext(...)` |
| `Style<T>` (a WPF `Style`) | `Style<T>` (setters as code) | `Style<T>` (a MAUI `Style`) |
| `Themed((e, dark) => ...)` | `Themed((c, dark) => ...)` | `Themed((v, dark) => ...)` |
| `OnClick(...)`, every event | `OnClick(...)`, every event | `OnClicked(...)` (and `OnClick`), every event |
