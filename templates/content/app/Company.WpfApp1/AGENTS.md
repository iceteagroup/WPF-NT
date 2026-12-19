# Instructions for coding agents

This is a WPF NT app, from the NuGet package IceTeaGroup.WPF-NT. Docs: https://wpf-nt.org (MCP: https://wpf-nt.org/mcp).

## XAML changes through the designer's tools, never by editing the .xaml files

- The project's `.xaml` files (windows, pages, user controls, resource dictionaries) belong to the WPF NT designer. Do not change them with your file editing
  tools, not even a one-line change: the designer checks each edit against the live element tree, writes the XAML
  itself, and overwrites a hand edit on its next save.
- Change XAML with the `wpf-nt-designer` MCP server, which the WPF NT designer extension (Visual Studio, VS Code,
  Rider) registers: `wpf_get_context` (the open document and the selection), `wpf_open_document` (open another
  file), `wpf_apply` (add, move and delete elements, set properties and bindings, wire events, in one call) or
  `wpf_write_source` (markup as text: styles, templates, resources), then `wpf_check`, `wpf_render` and `wpf_save`.
- If those tools are missing or answer that no designer is running, ask the user to open the file in the WPF NT
  designer. Do not fall back to editing the `.xaml` file.
- Event handler bodies and the rest of the code go in the code-behind (`.xaml.cs`): edit it normally.
- New XAML files come from the item templates (`dotnet new wpf-nt-<item> -n Name`, run in the project folder); then
  change them in the designer.

## Running the app

The `wpf-nt` MCP server (`wpf-nt mcp`, registered in `.mcp.json`) launches the app, reads its element tree, clicks,
types and takes screenshots.
