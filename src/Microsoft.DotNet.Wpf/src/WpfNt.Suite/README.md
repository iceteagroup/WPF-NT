# WPF-NT Suite

`IceTeaGroup.WPF-NT.Suite` adds the larger controls of business applications to [WPF-NT](https://wpf-nt.org). They are in
a package of their own, so that applications that do not use them do not carry them.

| Control | What it does |
|---|---|
| `DockWorkspace` | Tool panes around tabbed documents. The user drags them to other places, into windows of their own or behind the edges; the arrangement is saved as a text and loaded again |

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

The whole description: [docs/SUITE.md](https://github.com/iceteagroup/WPF-NT/blob/main/docs/SUITE.md).
