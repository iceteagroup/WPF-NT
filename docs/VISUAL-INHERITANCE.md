# Visual inheritance

A class that is defined in XAML can derive from another class that is defined in XAML. The derived window, page or user
control shows the content of the base class, changes it and adds to it. Microsoft's WPF refuses this (error MC6017).
MAUI NT does the same for pages and views (iceteagroup/MAUI-NT, docs/VISUAL-INHERITANCE.md).

```xml
<!-- BaseWindow.xaml -->
<Window x:Class="App.BaseWindow" ...>
    <DockPanel x:Name="root">
        <StackPanel x:Name="buttons" DockPanel.Dock="Bottom" Orientation="Horizontal">
            <Button x:Name="ok" Content="OK" Click="OnOk" />
            <Button x:Name="cancel" Content="Cancel" Click="OnCancel" />
        </StackPanel>
        <Grid x:Name="content" />
    </DockPanel>
</Window>

<!-- CustomerWindow.xaml: the base class is the root element -->
<local:BaseWindow x:Class="App.CustomerWindow" xmlns:local="clr-namespace:App" ... Title="Customer">
    <Button x:Name="ok" Content="Save" Click="OnSave" />
    <StackPanel x:Name="buttons">
        <Button x:Name="help" Content="Help" x:ChildIndex="0" />
    </StackPanel>
    <Grid x:Name="content">
        <TextBox x:Name="name" />
    </Grid>
</local:BaseWindow>
```

## Rules

- **An element with the name of an inherited element is that element.** What the markup sets on it is applied to the
  existing object; nothing is created. It may be written directly in the root element or where it is in the base class.
- **It keeps its place** when it is written under the root or another inherited element. Written in a **new** element, it
  moves there.
- **New children are added** after the inherited ones. `x:ChildIndex` gives a position among the siblings, counted from
  0, for new and for inherited elements; past the end it means last.
- **Handlers are added**: the handler of the base class runs first, then the one of the derived class.
- **Resources are added**: a key of the derived class hides the same key of the base class for look-ups from then on.
  A `StaticResource` in the markup of the base class keeps the value it found.
- **Other content replaces**: content without the name of an inherited element, in a window or another element that has
  one child, takes the place of the inherited content, as setting `Content` does.
- **The type stays**: a different element type is an error (MC6033). The base type is allowed.
- **Access** follows the field: elements are `internal` by default, so a base class in another assembly needs
  `x:FieldModifier="protected"` (or `public`) on what derived classes change. A private element is an error (MC6032).
- There can be several levels, classes written in code between them, and a base class in a library.
- Each class calls its own `InitializeComponent`, in its constructor, as usual.

Not supported: a derived class can't remove inherited elements or empty an inherited collection; names in templates and
in resource dictionaries aren't inherited; a `ResourceDictionary` with a class can't add resources to one it derives
from. Loose XAML (`XamlReader.Load`) doesn't change inherited elements.

## How it works

The markup compiler (`PresentationBuildTasks/MS/Internal/MarkupCompiler/MarkupInheritance.cs`) knows the names of the
base classes: from their XAML in the first pass, from the compiled class in the second pass and for libraries. It
generates no field for an inherited name.

Each class loads its own BAML from its constructor. `PresentationFramework/WpfNt/Markup/InheritedMarkup.cs` steps in when
more than one class in the hierarchy of the root has markup. It connects names and handlers through the class that the
BAML belongs to, not through the `IComponentConnector` of the most derived class. And it rewrites the node stream so
that an inherited element is read as a member whose value exists already. The markup of all other classes loads as
before.

Tests: `tests/WPF-NT/Modern/Core/VisualInheritanceTests.cs`, with the classes in `tests/WPF-NT/VisualInheritance`.
