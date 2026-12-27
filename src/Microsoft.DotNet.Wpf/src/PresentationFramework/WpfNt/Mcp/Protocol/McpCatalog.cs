// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace WpfNt.Mcp;

/// <summary>Where a tool runs: in wpf-nt mcp itself (discovery, processes) or in the application.</summary>
internal enum McpToolScope
{
    Server,
    Application,
}

/// <summary>An argument of a tool: its JSON type, and whether the CLI takes it by position.</summary>
internal sealed record McpParameter(string Name, string Type, string Description, bool Required = false, bool Positional = false, string[]? Values = null);

/// <summary>A tool: what the MCP server lists, what the CLI accepts, what the application implements.</summary>
internal sealed record McpTool(string Name, McpToolScope Scope, bool Changes, string Description, McpParameter[] Parameters, string[]? Aliases = null)
{
    /// <summary>The name on the command line: apps_list is "apps-list" (and its aliases: "list").</summary>
    public string CliName => Name.Replace('_', '-');

    /// <summary>Whether the tool addresses one application (its arguments then start with app).</summary>
    public bool TakesApp => Scope == McpToolScope.Application || Name is "apps_restart" or "apps_terminate";

    /// <summary>The arguments, app first when the tool addresses an application.</summary>
    public IEnumerable<McpParameter> AllParameters => TakesApp ? Parameters.Prepend(McpCatalog.App) : Parameters;

    /// <summary>The JSON schema of the arguments (MCP inputSchema).</summary>
    /// <param name="includeApp">Without the app argument: the tools of a server attached to one application.</param>
    public JsonObject Schema(bool includeApp = true)
    {
        var properties = new JsonObject();
        foreach (McpParameter parameter in includeApp ? AllParameters : Parameters)
        {
            var property = new JsonObject { ["description"] = parameter.Description };
            switch (parameter.Type)
            {
                case "any":
                    break;
                case "string[]":
                    property["type"] = "array";
                    property["items"] = new JsonObject { ["type"] = "string" };
                    break;
                case "object[]":
                    property["type"] = "array";
                    property["items"] = new JsonObject { ["type"] = "object" };
                    break;
                default:
                    property["type"] = parameter.Type;
                    break;
            }

            if (parameter.Values is { } values)
            {
                property["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray());
            }

            properties[parameter.Name] = property;
        }

        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        string[] required = [.. Parameters.Where(p => p.Required).Select(p => p.Name)];
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray());
        }

        return schema;
    }
}

/// <summary>
/// The tools of the wpf-nt MCP server (docs/MCP.md, "Tools"): one table for the MCP tools/list, the CLI and the
/// application. The names and arguments are WinForms-NT's, so one agent drives both frameworks alike. Shared source.
/// </summary>
internal static class McpCatalog
{
    /// <summary>The application a tool addresses (added to every application tool).</summary>
    public static McpParameter App { get; } = new("app", "string",
        "The application: its name, name#2 for the second instance, its pid or its id (apps_list). Default: the only application running, else the one used last.");

    private static McpParameter Target(string description = "The element or window: its x:Name or AutomationId, type:ClassName, its text (Content, Header, Text, Title), a path Window/panel/element, or an id (#c12) from tree or find.", bool required = false)
        => new("target", "string", description, required, Positional: true);

    private static readonly McpParameter s_timeout = new("timeout", "integer", "How long to wait, in milliseconds.");

    public static McpTool[] Tools { get; } =
    [
        // ---- wpf-nt mcp itself ----
        new("apps_list", McpToolScope.Server, false,
            "Lists the running WPF NT applications with MCP enabled (any backend, headless included): name, id, pid, backend, windows, state; and those that ended recently. Applications register themselves; start order does not matter.",
            [], ["list", "ls"]),
        new("apps_wait", McpToolScope.Server, false,
            "Waits until an application with this name registers itself (it may be started by someone else), and returns it.",
            [new("name", "string", "The application's name.", Positional: true), s_timeout], ["wait-app"]),
        new("apps_launch", McpToolScope.Server, false,
            "Starts an application with MCP enabled and returns it once its UI is ready: a WPF NT application (App.dll, its executable, or a folder) or an unmodified net*-windows build (run through wpf-nt, Linux and macOS). Use platform 'headless' for no display.",
            [
                new("path", "string", "The application: App.dll, App.exe / App, or its folder.", Required: true, Positional: true),
                new("args", "string[]", "Arguments for the application."),
                new("name", "string", "The name it registers under (default: the assembly name)."),
                new("platform", "string", "The backend (default: the system's; headless when there is no display).", Values: ["headless", "x11", "wayland", "sdl", "windows", "macos"]),
                new("scale", "number", "Headless: the device scale of the windows (1.5, 2...), WPFNT_HEADLESS_SCALE."),
                new("screen", "string", "Headless: the size of the virtual screen in logical units, WIDTHxHEIGHT (default 1920x1080)."),
                new("theme", "string", "A ThemeMode: Light, Dark, System (Fluent), Android, iOS, Bootstrap, Breeze, Neumorphic, Native."),
                new("culture", "string", "The culture (de-DE...): LANG and the UI culture."),
                new("env", "object", "More environment variables."),
                new("cwd", "string", "The working directory (default: the application's folder)."),
                new("wait", "boolean", "Wait until the UI is ready (default true)."),
                s_timeout,
            ], ["launch", "start"]),
        new("apps_restart", McpToolScope.Server, false,
            "Ends an application and starts it again with the same command line, directory and WPF_NT_*/WPFNT_* variables; also one wpf-nt did not start.",
            [new("wait", "boolean", "Wait until the UI is ready (default true)."), s_timeout], ["restart"]),
        new("apps_terminate", McpToolScope.Server, false,
            "Ends an application: asks it to shut down (Application.Shutdown), then ends the process if it does not within the timeout.",
            [new("force", "boolean", "End the process at once."), s_timeout], ["terminate", "kill", "stop"]),

        // ---- the application ----
        new("app_info", McpToolScope.Application, false,
            "The application: backend, screens, scale, theme, culture, open windows, the focused element, whether the UI is idle, readonly.",
            [], ["info"]),
        new("windows_list", McpToolScope.Application, false,
            "The top-level windows and popups (windows, dialogs, message boxes, open menus, drop-downs, tooltips): id, kind, title, bounds, scale, owner, modal, active, z-order.",
            [], ["windows"]),
        new("tree", McpToolScope.Application, false,
            "The element tree of a window or element: the logical tree, or the visual tree with visual=true. Each node: id, type, name, text, bounds, visible, enabled, focused, children.",
            [
                Target("The root: a window or element (default: every shown window)."),
                new("depth", "integer", "How deep (default 12)."),
                new("properties", "string[]", "More properties to include for each node (IsChecked, SelectedIndex...)."),
                new("visible_only", "boolean", "Leave out elements that are not visible (default false)."),
                new("visual", "boolean", "The visual tree (templates included) instead of the logical tree."),
            ]),
        new("audit", McpToolScope.Application, false,
            "An accessibility audit (WCAG 2.2 AA): interactive elements without an accessible name, text with too little contrast, pointer targets under 24 px too close to others, elements the keyboard cannot reach, images without a text alternative. Each issue: rule, severity, target, path, message.",
            [
                Target("The root: a window or element (default: every shown window)."),
                new("rules", "string[]", "Only these rules: missing_name, low_contrast, small_target, not_keyboard_reachable, image_without_text."),
                new("min_contrast", "number", "The contrast normal text needs (default 4.5; 7 for AAA)."),
            ], ["a11y", "accessibility"]),
        new("find", McpToolScope.Application, false,
            "Finds elements by selector: x:Name or AutomationId, type:ClassName, text, a path Window/panel/element, or #id. Returns their ids and summaries.",
            [new("selector", "string", "What to find.", Required: true, Positional: true), new("all", "boolean", "Every match, not only the first.")]),
        new("props_list", McpToolScope.Application, false,
            "The public properties of an element (or window, item): name, type, value, writable; dependency properties marked.",
            [Target(required: true)], ["props"]),
        new("props_get", McpToolScope.Application, false,
            "Reads properties by path: Text, IsEnabled, Items.Count, Items.0.Content, SelectedItem.Name, (Grid.Row)...",
            [Target(required: true), new("path", "string", "A property path.", Positional: true), new("paths", "string[]", "Several property paths.")], ["get"]),
        new("data", McpToolScope.Application, false,
            "The content of a data control in one call, as the user sees it, a page at a time: data the application published ([AutomationData] properties, its IAutomationData), DataGrid (visible columns, displayed texts, current cell, selected rows), ListView with a GridView (columns, texts, selected), ListBox/ComboBox/any ItemsControl (items as displayed, selected), TabControl (tabs), TreeView (items as flat rows: Path, Text, Level, Children, Expanded, Checked, Selected), and the list behind a bound ItemsSource.",
            [
                Target(required: true),
                new("offset", "integer", "The first row (default 0)."),
                new("limit", "integer", "How many rows (default 100, at most 1000)."),
                new("columns", "string[]", "Only these columns: names, header texts or indexes (default: the visible ones)."),
                new("values", "boolean", "Also the underlying values (in \"values\"), not only the displayed text."),
                new("source", "string", "Which data when there are several (the answer lists them as \"sources\"): a published property, \"data\" (IAutomationData) or \"items_source\"."),
            ], ["read", "rows"]),
        new("actions", McpToolScope.Application, false,
            "What an element can do, in the order invoke tries them: the actions the application published ([AutomationAction] methods, its IAutomationActions), the control's own (select, select_items, select_cell, select_rows, sort, edit_cell, click_item, click_cell, click_node, click_tab, expand, collapse, scroll_to, ensure_visible, type, select_text...), the input every element takes (click, double_click, right_click, focus, scroll_into_view, default_action, close, menu...), each with the JSON schema of its arguments and where it comes from; and whether other public methods may be called.",
            [Target(required: true)]),
        new("props_set", McpToolScope.Application, true,
            "Sets a property by path, dependency properties included. The value is converted to the property's type (TypeConverter, invariant culture): \"Red\", \"10,20\", true, 42, an enum name.",
            [Target(required: true), new("path", "string", "A property path.", Required: true, Positional: true), new("value", "any", "The value.", Required: true, Positional: true)], ["set"]),
        new("invoke", McpToolScope.Application, true,
            "Runs an action of an element (actions lists them): a published action, the control's own (select, select_cell, edit_cell, click_item, click_node, sort, type...), input (click, double_click, right_click, focus, scroll_into_view, default_action, close, menu: File > Open), the automation patterns (invoke, toggle, select_item, set_value), command, or a public method (args). Arguments by name in arguments, or the first one as value.",
            [
                Target(),
                new("action", "string", "The action, or the name of a public method.", Required: true, Positional: true),
                new("value", "any", "The first argument of the action (select's item, menu's path, set_value's value...).", Positional: true),
                new("arguments", "object", "The named arguments of the action: {\"row\": 3, \"column\": \"Customer\"}."),
                new("args", "object[]", "Arguments of a public method, in order."),
            ]),
        new("mouse", McpToolScope.Application, true,
            "Mouse input, delivered like real input on every backend: move, down, up, click, double_click, wheel, drag. x/y are coordinates of the target in logical units (negative: from the right or bottom edge; default: its middle), or screen coordinates with screen=true.",
            [
                new("action", "string", "What to do.", Required: true, Positional: true, Values: ["move", "down", "up", "click", "double_click", "wheel", "drag"]),
                Target(),
                new("x", "integer", "X (logical units)."),
                new("y", "integer", "Y (logical units)."),
                new("screen", "boolean", "x and y are screen coordinates (logical units)."),
                new("button", "string", "The button (default left).", Values: ["left", "right", "middle", "x1", "x2"]),
                new("modifiers", "string", "Keys held meanwhile: Control, Shift, Alt (Control+Shift)."),
                new("delta", "integer", "wheel: vertical amount (120 = one notch up, -120 down; default -120)."),
                new("delta_x", "integer", "wheel: horizontal amount."),
                new("to_target", "string", "drag: where to (an element: its middle, or to_x/to_y in it)."),
                new("to_x", "integer", "drag: end X."),
                new("to_y", "integer", "drag: end Y."),
                new("steps", "integer", "drag: moves on the way (default 8)."),
            ]),
        new("keyboard", McpToolScope.Application, true,
            "Keyboard input to the focused element, delivered like real input: keys (\"Control+S\", \"Enter\", a sequence \"Control+A Delete\"), text to type, or a key down/up held across calls.",
            [
                new("keys", "string", "Keys by System.Windows.Input.Key names, with modifiers joined by +; several separated by spaces.", Positional: true),
                new("text", "string", "Text to type (key and text input per character)."),
                new("action", "string", "press (default), down, up.", Values: ["press", "down", "up"]),
                Target("Focus this element first."),
            ], ["keys", "key"]),
        new("screenshot", McpToolScope.Application, false,
            "A PNG picture: all shown windows, one window, or one element (cropped). Source 'surface' (what WPF NT rendered, every backend, no display needed) or 'screen' (read back from the display: X11; Wayland lets no client read the screen).",
            [
                Target("A window or element (default: all shown windows)."),
                new("source", "string", "surface (default) or screen.", Values: ["surface", "screen"]),
                new("max_size", "integer", "Scale the picture down to at most this many pixels wide or high."),
                new("path", "string", "Also save it to this file (the picture is then not returned, only its size)."),
            ], ["shot"]),
        new("display", McpToolScope.Application, true,
            "Virtual displays and DPI. Headless: screens (bounds, scale, primary), the scale of the windows (a DPI change) and the size of the screen, at run time. Every backend: theme and color mode (Application.ThemeMode).",
            [
                new("screens", "object[]", "Headless: the screens, each {x, y, width, height, scale, primary}: device pixels of the virtual desktop, as app_info reports them."),
                new("scale", "number", "Headless: the device scale of every window (a DPI change, as when moved to another monitor)."),
                new("width", "integer", "Headless: the width of the primary screen (logical units)."),
                new("height", "integer", "Headless: the height of the primary screen (logical units)."),
                new("theme", "string", "A ThemeMode: Light, Dark, System, Android, iOS, Bootstrap, Breeze, Neumorphic, Native, None."),
                new("color_mode", "string", "light, dark or system (Fluent's ThemeMode).", Values: ["light", "dark", "system"]),
            ]),
        new("exceptions", McpToolScope.Application, false,
            "Exceptions of the application: of dispatcher operations (before the application's DispatcherUnhandledException handlers), unhandled, unobserved tasks; with their stacks. Also after the process died (its exit record).",
            [new("since", "integer", "Only those after this sequence number."), new("clear", "boolean", "Forget them after reading.")], ["errors"]),
        new("logs", McpToolScope.Application, false,
            "The recent console and trace output of the application.",
            [new("lines", "integer", "How many lines (default 200)."), new("clear", "boolean", "Forget them after reading.")]),
        new("wait", McpToolScope.Application, false,
            "Waits for a condition: ready (a window shown and idle), idle (nothing queued, laid out and rendered), window / no_window (by name, class or title; form / no_form are the same), property (target.path == value), exit.",
            [
                new("for", "string", "The condition.", Required: true, Positional: true, Values: ["ready", "idle", "window", "no_window", "form", "no_form", "property", "exit"]),
                Target(),
                new("path", "string", "property: the path."),
                new("value", "any", "property: the value (compared as text, invariant culture)."),
                s_timeout,
            ]),
        new("run", McpToolScope.Application, true,
            "Runs a sequence on the UI thread, waiting for idle between steps: steps (each {tool, args}) or a script in the script language (click OK, set nameBox Around the Corner, expect list Items.Count 12, shot $OUT/a.png...). Returns a result per step.",
            [
                new("steps", "object[]", "The steps: {\"tool\": \"invoke\", \"args\": {...}}."),
                new("script", "string", "A script, one command per line (docs/MCP.md, Scripts)."),
                new("stop_on_error", "boolean", "Stop at the first failed step (default false)."),
            ]),
    ];

    public static McpTool? Find(string name)
    {
        string normalized = name.Replace('-', '_');
        return Tools.FirstOrDefault(t => t.Name == normalized)
            ?? Tools.FirstOrDefault(t => t.Aliases?.Contains(name, StringComparer.OrdinalIgnoreCase) == true);
    }
}
