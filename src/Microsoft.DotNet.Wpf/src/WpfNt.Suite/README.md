# WPF-NT Suite

`IceTeaGroup.WPF-NT.Suite` adds the larger controls of business applications to [WPF-NT](https://wpf-nt.org). They are in
a package of their own, so that applications that do not use them do not carry them.

| Control | What it does |
|---|---|
| `DockWorkspace` | Tool panes around tabbed documents. The user drags them to other places, into windows of their own or behind the edges; the arrangement is saved as a text and loaded again |
| `TreeDataGrid` | A grid whose rows can have children, with ordering, filtering, selection of rows or cells, editing, dragging of rows and templates; 100,000 rows are no problem |
| `LookupBox` | A field that takes one or several items of a list with columns or of a tree, which is searched while the user writes, also on a server; it shows several as tokens |

## Install

```shell
dotnet add package IceTeaGroup.WPF-NT.Suite --prerelease
```

The package works with the version of `IceTeaGroup.WPF-NT` it was built with and later ones.

## Quick start

```xml
<suite:DockWorkspace xmlns:suite="urn:wpf-nt:suite" x:Name="Workspace">
  <suite:DockPane LayoutName="files" Text="Files"><TreeView /></suite:DockPane>
  <suite:DockPane LayoutName="log" Text="Log" Edge="Bottom"><ListBox /></suite:DockPane>
  <suite:DockPane LayoutName="readme" Text="Readme" Kind="Document"><TextBox AcceptsReturn="True" /></suite:DockPane>
</suite:DockWorkspace>
```

```csharp
string layout = Workspace.SaveLayout();   // JSON
Workspace.LoadLayout(layout);
```

A tree with columns:

```xml
<suite:TreeDataGrid ItemsSource="{Binding Projects}" ChildrenMemberPath="Tasks" CanUserReorderRows="True">
  <suite:TreeDataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*" />
  <suite:TreeDataGridTextColumn Header="Cost" Binding="{Binding Cost, StringFormat=C0}" Width="110" TextAlignment="End" />
  <suite:TreeDataGridCheckBoxColumn Header="Approved" Binding="{Binding Approved}" />
</suite:TreeDataGrid>
```

A field for a person, found by name or city:

```xml
<suite:LookupBox ItemsSource="{Binding People}" DisplayMemberPath="Name" ValueMemberPath="Id" SelectedValue="{Binding ManagerId}">
  <suite:TreeDataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*" />
  <suite:TreeDataGridTextColumn Header="City" Binding="{Binding City}" Width="110" />
</suite:LookupBox>
```

The whole description: [docs/SUITE.md](https://github.com/iceteagroup/WPF-NT/blob/main/docs/SUITE.md).
