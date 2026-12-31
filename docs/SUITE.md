# The Suite package

`IceTeaGroup.WPF-NT.Suite` (`src/Microsoft.DotNet.Wpf/src/WpfNt.Suite`, assembly `WpfNt.Suite`, namespace
`System.Windows.Controls.Suite`, XAML namespace `urn:wpf-nt:suite`) holds the larger controls of business applications. It
uses only the public API of WPF NT, never the other way round, so the package works with the WPF-NT version it was built
with and later ones.

- [DockWorkspace](#dockworkspace): panes that the user arranges
- [The package](#the-package)

## DockWorkspace

![A workspace with tool panes around documents](images/suite/docking.png)

A `DockWorkspace` holds `DockPane`s. A **tool** pane is docked at an edge, a **document** is a tab in the middle. A pane is
a `ContentControl`. The sample is `samples/Docking`.

```xml
<suite:DockWorkspace xmlns:suite="urn:wpf-nt:suite" x:Name="Workspace">
  <suite:DockPane LayoutName="files" Text="Files"><TreeView /></suite:DockPane>
  <suite:DockPane LayoutName="properties" Text="Properties" Edge="Right" PaneSize="260,200"><local:PropertyList /></suite:DockPane>
  <suite:DockPane LayoutName="readme" Text="Readme" Kind="Document"><TextBox AcceptsReturn="True" /></suite:DockPane>
</suite:DockWorkspace>
```

```csharp
Workspace.Panes.AddTool("log", "Log", new ListBox(), DockEdge.Bottom);
Workspace.Panes.AddDocument("notes", "Notes", new TextBox());
```

Wherever a pane is, also in a window of its own, it inherits the data context, the resources and the fonts of the
workspace, and the commands and shortcuts of the application's window work in it. A pane that was shown once stays loaded
behind other tabs: it keeps its scroll position and its selection.

### Where a pane is

`DockPane.State` says it, and setting it (or binding it, both ways) moves the pane:

| State | The pane is |
|---|---|
| `Docked` | in the workspace, alone or as a tab beside others |
| `AutoHidden` | behind a button at its edge; it slides out over the workspace when the mouse rests on the button or the button is clicked |
| `Floating` | in a window of its own, which can hold several panes side by side and as tabs |
| `Hidden` | not shown |

A pane that leaves its docked place keeps it: `DockBack`, the pin and showing it again bring it back to exactly that place
and tab position, even when all its neighbors have left too.

| To | Call |
|---|---|
| dock at an edge of the workspace | `DockToEdge(pane, edge, size)` |
| dock beside another pane | `DockBeside(pane, target, edge, size)` |
| make it a tab beside another pane | `TabWith(pane, target, index)` |
| make it a document tab | `DockAsDocument(pane)` |
| give it a window | `Float(pane, bounds)` |
| put it behind the edge, and back | `AutoHide(pane)`, `DockBack(pane)` |
| show it and give it the focus | `Activate(pane)` |
| close it as the user does | `Close(pane)`, `CloseDocuments(except)` |

`BeginUpdate` and `EndUpdate` around many changes lay out once.

### Documents from a collection

`DocumentsSource` takes the open documents of a view model. Each item gets a pane with the item as its data context.
Adding an item opens a document, and closing a tab removes its item from the collection.

```xml
<suite:DockWorkspace DocumentsSource="{Binding Open}" ActiveDocumentItem="{Binding Current}" DocumentTextPath="Title">
  <suite:DockWorkspace.DocumentStyle>
    <Style TargetType="suite:DockPane">
      <Setter Property="LayoutName" Value="{Binding Path}" />
    </Style>
  </suite:DockWorkspace.DocumentStyle>
  <suite:DockWorkspace.DocumentTemplate>
    <DataTemplate><TextBox Text="{Binding Text}" /></DataTemplate>
  </suite:DockWorkspace.DocumentTemplate>
</suite:DockWorkspace>
```

`ActiveDocumentItem` works both ways, `DocumentTemplateSelector` chooses among templates, and `PaneOfItem(item)` finds the
pane. The order of the tabs is the user's: moving an item in the collection does not move its tab.

### Dragging

![The guides while a pane is dragged](images/suite/docking-guides.png)

The user drags a tab, a caption (the whole group) or the bar of a window. Guides show the places, and the blue area the one
the pane would take. **Nothing moves until the button is released**: Escape leaves everything as it was. Control while
dragging gives the pane a window wherever the mouse is. A double click on a caption gives the pane a window, and docks it
back.

`DockPane.AllowedPlaces` limits where the user can put a pane, `AllowDragging = false` turns dragging off. Code can still
move panes anywhere.

### Closing

`CanClose = false` takes the button away. `CloseAction` says whether closing hides the pane or removes it from `Panes`; by
default a tool pane is hidden and a document is removed. `DockPane.Closing` and `DockWorkspace.PaneClosing` can cancel it
(unsaved changes), `PaneClosed` follows.

### Saving the arrangement

`SaveLayout` gives a JSON text and `LoadLayout` takes it (`SaveLayoutFile`, `LoadLayoutFile` for files). Panes are found by
`DockPane.LayoutName`, any text that is unique; when it is empty, by their `x:Name`. The format is the one of the WinForms-NT
Suite.

```csharp
workspace.PaneRequested += (s, e) =>
{
    // The layout names a pane that is not there (a document of the last session): make it, or add its item to the
    // collection of DocumentsSource.
    if (e.Name.StartsWith("file:"))
    {
        e.Pane = OpenFile(e.Name[5..]);
    }
};
workspace.LoadLayoutFile(path);
```

A text that is no layout throws a `FormatException` before anything changes. A pane the text does not name (a new version of
the application) is placed at its own edge, and a window that was on a screen that is gone opens on one that is there.

### Keyboard

| Keys | |
|---|---|
| Ctrl+Tab, Ctrl+Shift+Tab | the list of all panes, the last used first; it stays while Ctrl is down |
| Ctrl+F4 | closes the document |
| Shift+Escape | closes the tool pane |
| Alt+- | the menu of the pane, with every place it can go to |
| Alt+Shift+arrows | moves the nearest splitter |
| Escape | leaves a pane that slid out; cancels a drag |

`ShortcutsEnabled = false` turns them off. `PaneMenuOpening` adds commands to the menu.

### Look

![Dark, with documents side by side and a pane that slid out](images/suite/docking-dark.png)

The control takes its colors from the text, the background and the accent of the window, so it follows every theme, light and
dark, and high contrast. A theme or an application can set `Dock.Back`, `Dock.Content`, `Dock.Text`, `Dock.DimText`,
`Dock.Border`, `Dock.Caption`, `Dock.ActiveCaption`, `Dock.Hot`, `Dock.Accent` and `Dock.Preview` (a `Color` or a
`SolidColorBrush` resource). With `FlowDirection="RightToLeft"` tabs, captions and lists are mirrored; the edges are
physical and stay. The texts are translated into 13 languages.

### Screen readers and agents

Each group is a list of tabs with its tabs and buttons, each pane a pane with its title. Through the MCP server
([MCP.md](MCP.md)) an agent reads the panes with their places as rows, and has the actions `activate`, `close`, `float`,
`auto_hide`, `dock_back`, `dock_as_document`, `dock_to_edge`, `dock_beside`, `tab_with`, `save_layout` and `load_layout`.

### Large workspaces

Only the tabs that fit and the documents that were shown are created. Measured with 1,000 documents (a text box in each) and
40 tool panes in a window of 1200 x 800, headless Release build on a 4-core Linux container, the slowest of three rounds:

| | |
|---|--:|
| Adding the 1,000 documents one by one, without `BeginUpdate` | 541 ms |
| 1,000 documents from `DocumentsSource` | 11 ms |
| Showing another document for the first time, laid out | 13 ms |
| `SaveLayout` | 7 ms |
| `LoadLayout`, laid out | 88 ms |
| Resizing the window, per step | 14 ms |

## The package

`eng/WPF-NT/pack-suite.sh --prebuilt <dir> [--version <version>]` builds it into `artifacts/packages`, with the satellite
assemblies. The publishing workflows do not build it yet.
