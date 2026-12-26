// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MS.Internal.WpfNt.Hosting;
using MS.Internal.WpfNt.Automation;
using WpfNt.Mcp;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// The application's tools (docs/MCP.md, "Tools"; the table is <see cref="McpCatalog"/>). <see cref="CallAsync"/> is
    /// the entry point of a call from the pipe, the bridge or a script; the work runs on the UI thread.
    /// </summary>
    internal static class McpTools
    {
        /// <summary>
        /// Runs a tool through the application's hooks (<see cref="McpHooks"/>) and returns its result; new exceptions of
        /// the application are added to it.
        /// </summary>
        internal static Task<JsonObject> CallAsync(string name, JsonObject args)
            => McpHooks.RunAsync(McpCatalog.Find(name)?.Name ?? name, args, a => CallCoreAsync(name, a));

        private static async Task<JsonObject> CallCoreAsync(string name, JsonObject args)
        {
            McpTool tool = McpCatalog.Find(name) ?? throw new McpToolException($"unknown tool '{name}'", McpWire.MethodNotFound);
            if (tool.Scope != McpToolScope.Application)
            {
                throw new McpToolException($"'{tool.Name}' is a tool of wpf-nt mcp, not of the application", McpWire.MethodNotFound);
            }

            if (tool.Changes && McpAgent.ReadOnly)
            {
                throw new McpToolException($"the application is read-only (WPF_NT_MCP_READONLY): '{tool.Name}' is not allowed", McpWire.ReadOnly);
            }

            int before = McpDiagnostics.Sequence;

            // What an action changes on screen is part of its answer: a dialog shown with ShowDialogAsync (no nested
            // frame, so not "modal"), a message box, a notification or an overlay on a window, a window that closed.
            Dictionary<DependencyObject, bool>? shown = tool.Name is "invoke" or "mouse" or "keyboard" or "props_set"
                ? await McpUi.RunAsync(McpEngine.Snapshot).ConfigureAwait(false)
                : null;
            // A picture shows what was presented: what earlier calls changed is rendered first (no render pass of our own).
            if (tool.Name == "screenshot")
            {
                await McpUi.WaitIdleAsync(TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(30)).ConfigureAwait(false);
            }

            JsonObject result = tool.Name switch
            {
                "wait" => await WaitAsync(args).ConfigureAwait(false),
                "run" => await McpScript.RunToolAsync(args).ConfigureAwait(false),
                "exceptions" => new JsonObject { ["exceptions"] = McpDiagnostics.Exceptions(Int(args, "since") ?? 0, Bool(args, "clear") ?? false) },
                "logs" => new JsonObject { ["lines"] = McpDiagnostics.Lines(Int(args, "lines") ?? 200, Bool(args, "clear") ?? false) },
                // Any tool may open a modal dialog (a click, a key, a property whose setter shows a message box): the call
                // answers when it returns or when the dialog's frame runs, and the next calls address the dialog.
                _ => await McpUi.RunActionAsync(() => Run(tool.Name, args)).ConfigureAwait(false),
            };

            if (shown is not null && McpUi.Dispatcher is not null)
            {
                if (result["modal"] is null)
                {
                    // Let what the action started settle in (a dialog shown after an await, a layout, an animation's start).
                    await McpUi.WaitIdleAsync(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
                }

                await McpUi.RunAsync(() =>
                {
                    McpEngine.DescribeChanges(shown, McpEngine.Snapshot(), result);
                    return 0;
                }).ConfigureAwait(false);
            }

            if (tool.Name != "exceptions" && McpDiagnostics.Sequence > before)
            {
                result["new_exceptions"] = McpDiagnostics.Exceptions(before);
            }

            return result;
        }

        /// <summary>A tool that runs at once on the UI thread (all but wait, run, exceptions and logs).</summary>
        internal static JsonObject Run(string name, JsonObject args)
        {
            try
            {
                return name switch
                {
                    "app_info" => AppInfo(),
                    "windows_list" => WindowsList(),
                    "tree" => Tree(args),
                    "audit" => Audit(args),
                    "find" => FindTool(args),
                    "props_list" => new JsonObject { ["target"] = McpEngine.Describe(Target(args)!), ["properties"] = McpEngine.ListProperties(Target(args)!) },
                    "props_get" => PropsGet(args),
                    "props_set" => PropsSet(args),
                    "invoke" => Invoke(args),
                    "data" => McpData.Read(Target(args)!, args),
                    "actions" => McpActions.List(Target(args)!),
                    "mouse" => Mouse(args),
                    "keyboard" => Keyboard(args),
                    "screenshot" => Screenshot(args),
                    "display" => Display(args),
                    _ => throw new McpToolException($"'{name}' does not run on the UI thread directly", McpWire.MethodNotFound),
                };
            }
            catch (McpToolException)
            {
                throw;
            }
            catch (AutomationException ex)
            {
                // What a control's automation cannot do (a row out of range, an unknown item): the tool's error, not the application's.
                throw new McpToolException(ex.Message);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // An exception of the application's own code (an event handler run by the input or the action): recorded,
                // and reported as the reason the tool failed.
                Exception cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                McpDiagnostics.Record(cause, "tool:" + name);
                throw new McpToolException($"{cause.GetType().Name}: {cause.Message}");
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Arguments
        // ---------------------------------------------------------------------------------------------------------

        internal static string? Str(JsonObject args, string name) => args[name] switch
        {
            null => null,
            JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
            JsonNode node => node.ToJsonString(),
        };

        internal static int? Int(JsonObject args, string name) => args[name] switch
        {
            null => null,
            JsonValue value when value.GetValueKind() == JsonValueKind.Number => (int)McpWire.Number(value),
            JsonValue value when value.GetValueKind() == JsonValueKind.String && int.TryParse(value.GetValue<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) => parsed,
            _ => throw new McpToolException($"'{name}' must be a number"),
        };

        internal static double? Number(JsonObject args, string name) => args[name] switch
        {
            null => null,
            JsonValue value when value.GetValueKind() == JsonValueKind.Number => McpWire.Number(value),
            JsonValue value when value.GetValueKind() == JsonValueKind.String && double.TryParse(value.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
            _ => throw new McpToolException($"'{name}' must be a number"),
        };

        internal static bool? Bool(JsonObject args, string name) => args[name] switch
        {
            null => null,
            JsonValue value when value.GetValueKind() is JsonValueKind.True => true,
            JsonValue value when value.GetValueKind() is JsonValueKind.False => false,
            JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>() is "true" or "1" or "yes",
            _ => throw new McpToolException($"'{name}' must be true or false"),
        };

        private static DependencyObject? Target(JsonObject args, bool required = true)
        {
            string? spec = Str(args, "target");
            if (string.IsNullOrWhiteSpace(spec))
            {
                return required ? throw new McpToolException("a target is needed") : null;
            }

            return McpEngine.Find(spec);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Inspection
        // ---------------------------------------------------------------------------------------------------------

        private static JsonObject AppInfo()
        {
            var screens = new JsonArray();
            foreach (global::WpfNt.Platform.Screen screen in global::WpfNt.Platform.PlatformServices.Current.Screens.All)
            {
                screens.Add(new JsonObject
                {
                    ["bounds"] = McpEngine.PixelBounds(screen.Bounds),
                    ["working_area"] = McpEngine.PixelBounds(screen.WorkArea),
                    ["primary"] = screen.IsPrimary,
                    ["scale"] = screen.Scale,
                });
            }

            Application? application = Application.Current;
            return new JsonObject
            {
                ["name"] = McpAgent.Name,
                ["id"] = McpAgent.Id,
                ["pid"] = Environment.ProcessId,
                ["platform"] = McpAgent.PlatformName,
                ["readonly"] = McpAgent.ReadOnly,
                ["screens"] = screens,
                ["window_scale"] = McpEngine.Sources().FirstOrDefault(s => !s.IsPopup) is { } first ? McpEngine.ScaleOf(first) : null,
                ["theme"] = application?.ThemeMode.Value,
                ["culture"] = CultureInfo.CurrentCulture.Name,
                ["ui_culture"] = CultureInfo.CurrentUICulture.Name,
                ["windows"] = new JsonArray(McpEngine.ShownWindows().Select(w => (JsonNode)WindowSummary(w)).ToArray()),
                ["main_window"] = application?.MainWindow is { } main ? McpEngine.Describe(main) : null,
                ["focused"] = System.Windows.Input.Keyboard.FocusedElement is DependencyObject focused ? McpEngine.Describe(focused) : null,
                ["modal_depth"] = McpUi.ModalDepth,
                ["idle"] = McpUi.IsIdle(),
                ["executable"] = Environment.ProcessPath,
                ["entry_assembly"] = Assembly.GetEntryAssembly()?.Location,
                ["runtime"] = Environment.Version.ToString(),
                ["os"] = RuntimeInformation.OSDescription,
            };
        }

        private static JsonObject WindowSummary(Window window)
        {
            JsonObject node = McpEngine.Describe(window);
            node["title"] = window.Title;
            node["modal"] = window.IsShowingAsDialog;
            node["active"] = window.IsActive;
            node["bounds"] = McpEngine.Bounds(McpEngine.ScreenBounds(window));
            node["state"] = window.WindowState.ToString();
            return node;
        }

        private static JsonObject WindowsList()
        {
            var windows = new JsonArray();
            List<PlatformPresentationSource> all = McpEngine.Sources();
            for (int i = 0; i < all.Count; i++)
            {
                PlatformPresentationSource source = all[i];
                Visual root = source.RootVisual;
                JsonObject node = McpEngine.DescribeWindow(root);
                node["title"] ??= source.Window.Title;
                node["bounds"] = McpEngine.Bounds(McpEngine.ScreenBounds(root));
                node["scale"] = McpEngine.ScaleOf(source);
                node["z"] = i;
                if (root is Window window)
                {
                    node["active"] = window.IsActive;
                    node["modal"] = window.IsShowingAsDialog;
                    node["enabled"] = source.IsInputEnabled;
                    node["state"] = window.WindowState.ToString();
                    if (window.Owner is { } owner)
                    {
                        node["owner"] = McpEngine.IdOf(owner);
                    }
                }
                else if (root is FrameworkElement { Parent: Popup popup } && (popup.PlacementTarget ?? popup.TemplatedParent as UIElement) is { } placement)
                {
                    node["owner"] = McpEngine.IdOf(placement);
                }

                windows.Add(node);
            }

            return new JsonObject { ["windows"] = windows };
        }

        private static JsonObject Audit(JsonObject args)
        {
            DependencyObject? root = Target(args, required: false);
            IEnumerable<DependencyObject> roots = root is null ? McpEngine.Roots().Where(r => McpEngine.WindowKind(r) != "tooltip").Cast<DependencyObject>() : [root];
            HashSet<AccessibilityRule> rules = [.. (AccessibilityRule[])Enum.GetValues(typeof(AccessibilityRule))];
            if (args["rules"] is JsonArray list)
            {
                rules.Clear();
                foreach (JsonNode? item in list)
                {
                    string name = (McpWire.Text(item) ?? string.Empty).Replace("_", string.Empty, StringComparison.Ordinal);
                    if (!Enum.TryParse(name, ignoreCase: true, out AccessibilityRule rule))
                    {
                        throw new McpToolException($"audit: unknown rule '{McpWire.Text(item)}'");
                    }

                    rules.Add(rule);
                }
            }

            AccessibilityAuditOptions options = new() { Rules = rules, MinimumContrast = Number(args, "min_contrast") ?? 4.5 };
            JsonArray issues = [];
            int errors = 0;
            foreach (DependencyObject r in roots)
            {
                foreach (AccessibilityIssue issue in AccessibilityAudit.Run(r, options))
                {
                    errors += issue.Severity == AccessibilitySeverity.Error ? 1 : 0;
                    issues.Add(new JsonObject
                    {
                        ["rule"] = SnakeCase(issue.Rule.ToString()),
                        ["severity"] = issue.Severity == AccessibilitySeverity.Error ? "error" : "warning",
                        ["target"] = McpEngine.Describe((DependencyObject)issue.Element),
                        ["path"] = issue.Path,
                        ["message"] = issue.Message,
                    });
                }
            }

            return new JsonObject { ["errors"] = errors, ["warnings"] = issues.Count - errors, ["issues"] = issues };

            static string SnakeCase(string name) => string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
        }

        private static JsonObject Tree(JsonObject args)
        {
            int depth = Int(args, "depth") ?? 12;
            bool visibleOnly = Bool(args, "visible_only") ?? false;
            bool visual = Bool(args, "visual") ?? false;
            string[] extra = args["properties"] is JsonArray list ? [.. list.Select(p => McpWire.Text(p) ?? "").Where(p => p.Length > 0)] : [];
            DependencyObject? root = Target(args, required: false);
            IEnumerable<DependencyObject> roots = root is null ? McpEngine.Roots().Where(r => McpEngine.WindowKind(r) != "tooltip").Cast<DependencyObject>() : [root];
            return new JsonObject { ["tree"] = new JsonArray([.. roots.Select(r => (JsonNode?)Node(r, depth))]) };

            JsonObject Node(DependencyObject target, int remaining)
            {
                JsonObject node = McpEngine.Describe(target);
                if (McpEngine.Bounds(McpEngine.ScreenBounds(target)) is { } bounds)
                {
                    node["bounds"] = bounds;
                }

                if (target is UIElement element)
                {
                    node["visible"] = element.IsVisible;
                    node["enabled"] = element.IsEnabled;
                    if (element.IsKeyboardFocused)
                    {
                        node["focused"] = true;
                    }
                }
                else if (target is ContentElement content)
                {
                    node["enabled"] = content.IsEnabled;
                }

                if (target is ToggleButton { IsChecked: var isChecked })
                {
                    node["checked"] = isChecked;
                }

                if (target is DependencyObject dependency && AutomationProperties.GetName(dependency) is { Length: > 0 } accessible)
                {
                    node["accessible_name"] = accessible;
                }

                // What the application published for it: "actions" and "data" read them.
                if (McpActions.Publishes(target))
                {
                    node["actions"] = "published";
                }

                if (McpData.Publishes(target))
                {
                    node["data"] = "published";
                }

                foreach (string property in extra)
                {
                    try
                    {
                        node[property] = McpEngine.ToJson(McpEngine.GetProperty(target, property));
                    }
                    catch (McpToolException)
                    {
                        // Not a property of this node.
                    }
                }

                List<DependencyObject> children = [.. McpEngine.Children(target, visual)];
                if (remaining > 0)
                {
                    var nodes = new JsonArray();
                    foreach (DependencyObject child in children)
                    {
                        if (!visibleOnly || child is not UIElement { IsVisible: false })
                        {
                            nodes.Add(Node(child, remaining - 1));
                        }
                    }

                    if (nodes.Count > 0)
                    {
                        node["children"] = nodes;
                    }
                }
                else if (children.Count > 0)
                {
                    node["children_omitted"] = children.Count;
                }

                return node;
            }
        }

        private static JsonObject FindTool(JsonObject args)
        {
            string selector = Str(args, "selector") ?? throw new McpToolException("a selector is needed");
            List<DependencyObject> found = McpEngine.FindAll(selector, firstOnly: !(Bool(args, "all") ?? false));
            var matches = new JsonArray();
            foreach (DependencyObject target in found)
            {
                JsonObject node = McpEngine.Describe(target);
                node["bounds"] = McpEngine.Bounds(McpEngine.ScreenBounds(target));
                node["visible"] = (target as UIElement)?.IsVisible;
                if (Window.GetWindow(target) is { } window && window != target)
                {
                    node["window"] = McpEngine.IdOf(window);
                }

                matches.Add(node);
            }

            return new JsonObject { ["matches"] = matches, ["count"] = matches.Count };
        }

        private static JsonObject PropsGet(JsonObject args)
        {
            DependencyObject target = Target(args)!;
            var paths = new List<string>();
            if (Str(args, "path") is { } path)
            {
                paths.Add(path);
            }

            if (args["paths"] is JsonArray list)
            {
                paths.AddRange(list.Select(p => McpWire.Text(p) ?? "").Where(p => p.Length > 0));
            }

            if (paths.Count == 0)
            {
                paths.Add(target is TextBox or TextBlock or ComboBox ? "Text" : target is Window ? "Title" : "Content");
            }

            var values = new JsonObject();
            foreach (string p in paths)
            {
                object? value = McpEngine.GetProperty(target, p);
                values[p] = new JsonObject { ["value"] = McpEngine.ToJson(value), ["text"] = McpEngine.Text(value), ["type"] = value?.GetType().Name };
            }

            return new JsonObject { ["target"] = McpEngine.Describe(target), ["values"] = values };
        }

        private static JsonObject PropsSet(JsonObject args)
        {
            DependencyObject target = Target(args)!;
            string path = Str(args, "path") ?? throw new McpToolException("a property path is needed");
            if (!args.ContainsKey("value"))
            {
                throw new McpToolException("a value is needed");
            }

            McpEngine.SetProperty(target, path, args["value"]);
            object? now = McpEngine.GetProperty(target, path);
            return new JsonObject { ["target"] = McpEngine.Describe(target), ["path"] = path, ["value"] = McpEngine.ToJson(now) };
        }

        // ---------------------------------------------------------------------------------------------------------
        // Actions and input
        // ---------------------------------------------------------------------------------------------------------

        private static JsonObject Invoke(JsonObject args)
        {
            string action = (Str(args, "action") ?? throw new McpToolException("an action is needed")).Trim();
            string? value = Str(args, "value");
            string normalized = action.ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
            if (normalized == "menu")
            {
                McpEngine.Menu(value ?? Str(args, "target") ?? throw new McpToolException("menu needs the path of the item: File > Open"));
                return new JsonObject { ["done"] = action };
            }

            DependencyObject target = Target(args) ?? throw new McpToolException("a target is needed");

            // In the order "actions" lists them: published by the application, then the control's own, then input.
            if (McpActions.TryRun(target, action, args, out JsonObject done))
            {
                return done;
            }

            switch (normalized)
            {
                case "click":
                    Click(target, doubleClick: false);
                    break;
                case "double_click" or "doubleclick":
                    Click(target, doubleClick: true);
                    break;
                case "right_click":
                    PlatformAutomationInput.Click(PlatformAutomationInput.At(target), PointerButton.Right);
                    break;
                case "invoke":
                    McpEngine.Pattern<IInvokeProvider>(target, PatternInterface.Invoke, action).Invoke();
                    break;
                case "toggle":
                    McpEngine.Pattern<IToggleProvider>(target, PatternInterface.Toggle, action).Toggle();
                    break;
                case "select_item":
                    McpEngine.Pattern<ISelectionItemProvider>(target, PatternInterface.SelectionItem, action).Select();
                    break;
                case "set_value":
                    if (McpEngine.PeerOf(target)?.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider range
                        && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                    {
                        range.SetValue(number);
                    }
                    else
                    {
                        McpEngine.Pattern<IValueProvider>(target, PatternInterface.Value, action).SetValue(value ?? "");
                    }

                    break;
                case "default_action":
                    DefaultAction(target);
                    break;
                case "focus":
                    if (!(target is IInputElement element && element.Focus()))
                    {
                        throw new McpToolException("the target cannot take the focus (hidden, disabled, or not focusable)");
                    }

                    break;
                case "scroll_into_view":
                    if (target is FrameworkElement framework)
                    {
                        framework.BringIntoView();
                    }
                    else if (McpEngine.PeerOf(target)?.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider scrollItem)
                    {
                        scrollItem.ScrollIntoView();
                    }

                    break;
                case "close":
                    (target as Window ?? Window.GetWindow(target) ?? throw new McpToolException("the target is not in a window")).Close();
                    break;
                case "command":
                    ExecuteCommand(target, value);
                    break;
                default:
                    if (McpActions.PublishedOnly)
                    {
                        throw new McpToolException($"'{action}' is no action of {target.GetType().Name} (actions lists them), and other public methods are not allowed (PublishedActionsOnly)");
                    }

                    return CallMethod(target, action, args["args"] as JsonArray);
            }

            return new JsonObject { ["done"] = action, ["target"] = McpEngine.Describe(target) };
        }

        /// <summary>The element's default action, as an accessibility client does it: invoke, toggle, select, expand.</summary>
        private static void DefaultAction(DependencyObject target)
        {
            AutomationPeer peer = McpEngine.PeerOf(target) ?? throw new McpToolException($"{target.GetType().Name} has no automation peer");
            switch (peer.GetPattern(PatternInterface.Invoke) ?? peer.GetPattern(PatternInterface.Toggle) ?? peer.GetPattern(PatternInterface.SelectionItem) ?? peer.GetPattern(PatternInterface.ExpandCollapse))
            {
                case IInvokeProvider invoke:
                    invoke.Invoke();
                    break;
                case IToggleProvider toggle:
                    toggle.Toggle();
                    break;
                case ISelectionItemProvider item:
                    item.Select();
                    break;
                case IExpandCollapseProvider expand:
                    if (expand.ExpandCollapseState == ExpandCollapseState.Collapsed)
                    {
                        expand.Expand();
                    }
                    else
                    {
                        expand.Collapse();
                    }

                    break;
                default:
                    throw new McpToolException($"{target.GetType().Name} has no default action (no Invoke, Toggle, SelectionItem or ExpandCollapse pattern)");
            }
        }

        /// <summary>
        /// Executes the element's command (<see cref="ICommandSource"/>), or a named routed command on the element:
        /// "ApplicationCommands.Copy", "Copy", "NavigationCommands.BrowseBack"...
        /// </summary>
        private static void ExecuteCommand(DependencyObject target, string? name)
        {
            if (name is null)
            {
                if (target is not ICommandSource { Command: { } command } source)
                {
                    throw new McpToolException($"{target.GetType().Name} has no Command: name a routed command (value: ApplicationCommands.Copy)");
                }

                IInputElement? commandTarget = source.CommandTarget ?? target as IInputElement;
                if (command is RoutedCommand routed)
                {
                    if (!routed.CanExecute(source.CommandParameter, commandTarget))
                    {
                        throw new McpToolException($"the command {routed.Name} cannot execute now");
                    }

                    routed.Execute(source.CommandParameter, commandTarget);
                }
                else
                {
                    if (!command.CanExecute(source.CommandParameter))
                    {
                        throw new McpToolException("the command cannot execute now");
                    }

                    command.Execute(source.CommandParameter);
                }

                return;
            }

            RoutedCommand found = RoutedCommandByName(name) ?? throw new McpToolException($"no routed command '{name}' (ApplicationCommands, NavigationCommands, EditingCommands, ComponentCommands, MediaCommands)");
            IInputElement element = target as IInputElement ?? throw new McpToolException($"{target.GetType().Name} cannot receive a command");
            if (!found.CanExecute(null, element))
            {
                throw new McpToolException($"the command {found.Name} cannot execute on {target.GetType().Name} now");
            }

            found.Execute(null, element);
        }

        private static RoutedCommand? RoutedCommandByName(string name)
        {
            Type[] owners = [typeof(ApplicationCommands), typeof(NavigationCommands), typeof(System.Windows.Documents.EditingCommands), typeof(ComponentCommands), typeof(MediaCommands)];
            int dot = name.LastIndexOf('.');
            string ownerName = dot > 0 ? name[..dot] : "";
            string commandName = dot > 0 ? name[(dot + 1)..] : name;
            foreach (Type owner in owners.Where(o => ownerName.Length == 0 || o.Name.Equals(ownerName, StringComparison.OrdinalIgnoreCase)))
            {
                PropertyInfo? property = owner.GetProperty(commandName, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase);
                if (property?.GetValue(null) is RoutedCommand command)
                {
                    return command;
                }
            }

            return null;
        }

        /// <summary>
        /// A click, as the scripts do it: a real press and release in the middle of the element (the click goes to
        /// whatever is there); an element that is not shown: its automation Invoke (a button) or Toggle (a check box).
        /// </summary>
        internal static void Click(DependencyObject target, bool doubleClick)
        {
            if (target is UIElement { IsVisible: true } && McpEngine.SourceOf(target) is not null)
            {
                PlatformAutomationInput.WindowPoint point = PlatformAutomationInput.At(target);
                if (doubleClick)
                {
                    PlatformAutomationInput.DoubleClick(point);
                }
                else
                {
                    PlatformAutomationInput.Click(point);
                }

                return;
            }

            AutomationPeer? peer = McpEngine.PeerOf(target);
            switch (peer?.GetPattern(PatternInterface.Invoke) ?? peer?.GetPattern(PatternInterface.Toggle))
            {
                case IInvokeProvider invoke:
                    invoke.Invoke();
                    break;
                case IToggleProvider toggle:
                    toggle.Toggle();
                    break;
                default:
                    throw new McpToolException($"{target.GetType().Name} is not shown and cannot be invoked");
            }
        }

        /// <summary>A public instance method of the target, its arguments converted to the parameters' types.</summary>
        private static JsonObject CallMethod(DependencyObject target, string name, JsonArray? arguments)
        {
            int count = arguments?.Count ?? 0;
            MethodInfo[] candidates = [.. target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !m.IsGenericMethodDefinition && m.GetParameters().Length == count)];
            if (candidates.Length == 0)
            {
                throw new McpToolException($"unknown action '{name}': not click, double_click, right_click, invoke, toggle, select, select_item, set_value, expand, collapse, focus, scroll_into_view, menu, close, command, default_action, nor a public method of {target.GetType().Name} with {count} arguments");
            }

            McpToolException? last = null;
            foreach (MethodInfo method in candidates)
            {
                object?[] values;
                try
                {
                    ParameterInfo[] parameters = method.GetParameters();
                    values = new object?[count];
                    for (int i = 0; i < count; i++)
                    {
                        values[i] = McpEngine.ConvertTo(arguments![i], parameters[i].ParameterType);
                    }
                }
                catch (McpToolException ex)
                {
                    last = ex;
                    continue;
                }

                object? result = method.Invoke(target, values);
                return new JsonObject { ["done"] = method.Name, ["target"] = McpEngine.Describe(target), ["result"] = McpEngine.ToJson(result) };
            }

            throw last!;
        }

        private static JsonObject Mouse(JsonObject args)
        {
            string action = (Str(args, "action") ?? "click").ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
            PointerButton button = PlatformAutomationInput.Button(Str(args, "button"));
            ModifierKeys modifiers = Str(args, "modifiers") is { Length: > 0 } names ? PlatformAutomationInput.ParseKeys(names + "+A").Modifiers : ModifierKeys.None;
            double? x = Number(args, "x");
            double? y = Number(args, "y");
            PlatformAutomationInput.WindowPoint point = Bool(args, "screen") == true
                ? PlatformAutomationInput.AtScreen(new Point(x ?? throw new McpToolException("screen coordinates need x and y"), y ?? throw new McpToolException("screen coordinates need x and y")))
                : Target(args, required: false) is { } target
                    ? PlatformAutomationInput.At(target, x, y)
                    : PlatformAutomationInput.AtActiveWindow(x ?? throw new McpToolException("without a target, x and y are needed (client coordinates of the active window)"), y ?? throw new McpToolException("without a target, x and y are needed"));

            PlatformAutomationInput.WithModifiers(modifiers, () =>
            {
                switch (action)
                {
                    case "move":
                        PlatformAutomationInput.Move(point);
                        break;
                    case "down":
                        PlatformAutomationInput.Down(point, button);
                        break;
                    case "up":
                        PlatformAutomationInput.Up(point, button);
                        break;
                    case "click":
                        PlatformAutomationInput.Click(point, button);
                        break;
                    case "double_click":
                        PlatformAutomationInput.DoubleClick(point, button);
                        break;
                    case "wheel":
                        PlatformAutomationInput.Wheel(point, Int(args, "delta") ?? -120, Int(args, "delta_x") ?? 0);
                        break;
                    case "drag":
                    {
                        Point end;
                        if (Str(args, "to_target") is { Length: > 0 } toSpec)
                        {
                            end = PlatformAutomationInput.At(McpEngine.Find(toSpec), Number(args, "to_x"), Number(args, "to_y")).Screen;
                        }
                        else if (Number(args, "to_x") is double toX && Number(args, "to_y") is double toY)
                        {
                            // In the coordinates of the start: the target, the screen, or the window.
                            end = Bool(args, "screen") == true
                                ? new Point(toX, toY)
                                : Target(args, required: false) is { } origin ? PlatformAutomationInput.At(origin, toX, toY).Screen
                                : new PlatformAutomationInput.WindowPoint(point.Source, new Point(toX, toY)).Screen;
                        }
                        else
                        {
                            throw new McpToolException("drag needs to_target, or to_x and to_y");
                        }

                        PlatformAutomationInput.Drag(point, end, button, Int(args, "steps") ?? 8);
                        break;
                    }

                    default:
                        throw new McpToolException($"unknown mouse action '{action}'");
                }
            });

            return new JsonObject
            {
                ["done"] = action,
                ["window"] = point.Source.RootVisual is { } root ? McpEngine.IdOf(root) : null,
                ["at"] = new JsonObject { ["x"] = McpEngine.Round(point.Location.X), ["y"] = McpEngine.Round(point.Location.Y) },
                ["screen"] = new JsonObject { ["x"] = McpEngine.Round(point.Screen.X), ["y"] = McpEngine.Round(point.Screen.Y) },
            };
        }

        private static JsonObject Keyboard(JsonObject args)
        {
            if (Target(args, required: false) is { } target)
            {
                if (!(target is IInputElement element && element.Focus()))
                {
                    throw new McpToolException("the target cannot take the focus");
                }
            }

            PlatformPresentationSource source = PlatformAutomationInput.ActiveSource();
            string action = (Str(args, "action") ?? "press").ToLowerInvariant();
            var done = new JsonArray();
            if (Str(args, "keys") is { Length: > 0 } sequence)
            {
                foreach (string part in sequence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    PlatformAutomationInput.Stroke stroke = PlatformAutomationInput.ParseKeys(part);
                    switch (action)
                    {
                        case "down":
                            PlatformAutomationInput.KeyDown(source, stroke);
                            break;
                        case "up":
                            PlatformAutomationInput.KeyUp(source, stroke);
                            break;
                        default:
                            PlatformAutomationInput.Press(source, stroke);
                            break;
                    }

                    done.Add(stroke.ToString());

                    // A key that opened a dialog or moved the focus to another window: the next goes there.
                    source = PlatformAutomationInput.ActiveSource();
                }
            }

            if (Str(args, "text") is { Length: > 0 } text)
            {
                PlatformAutomationInput.Type(source, text);
                done.Add(text);
            }

            if (done.Count == 0)
            {
                throw new McpToolException("keyboard needs keys or text");
            }

            return new JsonObject { ["done"] = done, ["focused"] = System.Windows.Input.Keyboard.FocusedElement is DependencyObject focused ? McpEngine.Describe(focused) : null };
        }

        // ---------------------------------------------------------------------------------------------------------
        // Pictures and displays
        // ---------------------------------------------------------------------------------------------------------

        private static JsonObject Screenshot(JsonObject args)
        {
            string source = Str(args, "source") ?? "surface";
            DependencyObject? target = Target(args, required: false);
            McpEngine.Picture picture;
            int windows = 1;
            if (source == "screen")
            {
                picture = McpEngine.CaptureScreen() ?? throw new McpToolException($"the {McpAgent.PlatformName} backend cannot read the screen back: use source 'surface'");
            }
            else
            {
                picture = target is null ? McpEngine.CaptureWindows(out windows) : McpEngine.CaptureTarget(target);
            }

            picture = McpEngine.Fit(picture, Int(args, "max_size") ?? 0);
            byte[] png = McpEngine.Png(picture);
            var result = new JsonObject { ["width"] = picture.Width, ["height"] = picture.Height, ["source"] = source, ["windows"] = windows };
            if (Str(args, "path") is { Length: > 0 } path)
            {
                string full = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, png);
                result["path"] = full;
            }
            else
            {
                result["image"] = new JsonObject { ["mime"] = "image/png", ["data"] = Convert.ToBase64String(png) };
            }

            return result;
        }

        private static JsonObject Display(JsonObject args)
        {
            var changed = new JsonArray();
            var headless = global::WpfNt.Platform.PlatformServices.Current as global::WpfNt.Platform.Headless.HeadlessPlatform;
            bool needsHeadless = args["screens"] is not null || args["scale"] is not null || args["width"] is not null || args["height"] is not null;
            if (needsHeadless && headless is null)
            {
                throw new McpToolException($"virtual screens and run-time DPI changes need the headless platform (this is {McpAgent.PlatformName}); "
                    + "on a display, the system's screens and scale are used");
            }

            if (headless is not null && args["scale"] is not null)
            {
                double scale = Number(args, "scale")!.Value;
                if (scale is < 0.5 or > 8)
                {
                    throw new McpToolException("the scale is between 0.5 and 8");
                }

                // The screens follow (their logical size stays), then the windows change scale as on a move to another monitor.
                headless.SetScreens([.. headless.Screens.All.Select(s => Rescale(s, scale))]);
                headless.HeadlessWindows.Scale = scale;
                foreach (global::WpfNt.Platform.Headless.HeadlessWindow window in headless.HeadlessWindows.Windows.ToList())
                {
                    if (Math.Abs(window.Scale - scale) > 1e-9)
                    {
                        window.ChangeScale(scale);
                    }
                }

                changed.Add("scale");
            }

            if (headless is not null && args["screens"] is JsonArray screens)
            {
                var list = new List<global::WpfNt.Platform.Screen>();
                double fallbackScale = headless.HeadlessWindows.Scale;
                for (int i = 0; i < screens.Count; i++)
                {
                    JsonObject screen = screens[i] as JsonObject ?? throw new McpToolException("each screen is {x, y, width, height, scale, primary}");
                    // Device pixels of the virtual desktop, as app_info reports the screens.
                    double scale = Number(screen, "scale") ?? fallbackScale;
                    var bounds = new global::WpfNt.Platform.PixelRect(Int(screen, "x") ?? 0, Int(screen, "y") ?? 0,
                        Int(screen, "width") ?? throw new McpToolException("a screen needs a width"), Int(screen, "height") ?? throw new McpToolException("a screen needs a height"));
                    list.Add(new global::WpfNt.Platform.Screen(bounds, bounds, scale, Bool(screen, "primary") ?? i == 0));
                }

                if (list.Count == 0)
                {
                    throw new McpToolException("at least one screen is needed");
                }

                headless.SetScreens([.. list]);
                changed.Add("screens");
            }

            if (headless is not null && (args["width"] is not null || args["height"] is not null))
            {
                global::WpfNt.Platform.Screen primary = headless.Screens.All[0];
                int width = (int)Math.Round((Number(args, "width") ?? (primary.Bounds.Width / primary.Scale)) * primary.Scale);
                int height = (int)Math.Round((Number(args, "height") ?? (primary.Bounds.Height / primary.Scale)) * primary.Scale);
                var bounds = new global::WpfNt.Platform.PixelRect(primary.Bounds.X, primary.Bounds.Y, width, height);
                var work = new global::WpfNt.Platform.PixelRect(primary.Bounds.X, primary.Bounds.Y, width, Math.Max(1, height - (int)Math.Round(40 * primary.Scale)));
                headless.SetScreens([primary with { Bounds = bounds, WorkArea = work }, .. headless.Screens.All.Skip(1)]);
                changed.Add("size");
            }

            if (Str(args, "theme") is { Length: > 0 } theme)
            {
                SetTheme(theme);
                changed.Add("theme");
            }

            if (Str(args, "color_mode") is { Length: > 0 } mode)
            {
                SetTheme(mode.ToLowerInvariant() switch
                {
                    "light" => "Light",
                    "dark" => "Dark",
                    "system" => "System",
                    _ => throw new McpToolException("color_mode is light, dark or system"),
                });
                changed.Add("color_mode");
            }

            JsonObject info = AppInfo();
            return new JsonObject { ["changed"] = changed, ["screens"] = info["screens"]?.DeepClone(), ["window_scale"] = info["window_scale"]?.DeepClone(), ["theme"] = info["theme"]?.DeepClone() };
        }

        private static global::WpfNt.Platform.Screen Rescale(global::WpfNt.Platform.Screen screen, double scale)
        {
            double ratio = scale / (screen.Scale <= 0 ? 1 : screen.Scale);
            global::WpfNt.Platform.PixelRect Scaled(global::WpfNt.Platform.PixelRect r)
                => new((int)Math.Round(r.X * ratio), (int)Math.Round(r.Y * ratio), (int)Math.Round(r.Width * ratio), (int)Math.Round(r.Height * ratio));
            return screen with { Bounds = Scaled(screen.Bounds), WorkArea = Scaled(screen.WorkArea), Scale = scale };
        }

        /// <summary>The application's <see cref="Application.ThemeMode"/> (Light, Dark, System, Android, iOS, Bootstrap, Breeze, Neumorphic, Native, None).</summary>
        internal static void SetTheme(string theme)
        {
            Application application = Application.Current ?? throw new McpToolException("the application has no Application object: the theme is set per window (ThemeMode)");
            // Every ThemeMode value, in any case: None, System, Light, Dark, Native, a WPF NT theme family (Android, iOS,
            // Bootstrap, Breeze, Neumorphic) or a registered one, each family also with .Light or .Dark (ThemeModeConverter).
            ThemeMode mode;
            try
            {
                mode = theme.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? ThemeMode.None
                    : (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme)!;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or NotSupportedException)
            {
                throw new McpToolException($"unknown theme '{theme}': {ex.Message}");
            }

            if (!ThemeManager.IsValidThemeMode(mode))
            {
                throw new McpToolException($"unknown theme '{theme}' (None, System, Light, Dark, Native, Android, iOS, Bootstrap, Breeze, Neumorphic or a registered theme, a family also with .Light or .Dark)");
            }

            application.ThemeMode = mode;
        }

        // ---------------------------------------------------------------------------------------------------------
        // Waiting
        // ---------------------------------------------------------------------------------------------------------

        private static async Task<JsonObject> WaitAsync(JsonObject args)
        {
            string condition = (Str(args, "for") ?? "ready").ToLowerInvariant();
            TimeSpan timeout = TimeSpan.FromMilliseconds(Int(args, "timeout") ?? 15000);
            var watch = Stopwatch.StartNew();
            string? spec = Str(args, "target");
            switch (condition)
            {
                case "idle":
                    if (!await McpUi.WaitIdleAsync(timeout).ConfigureAwait(false))
                    {
                        throw new McpToolException($"the UI was not idle within {timeout.TotalMilliseconds:0} ms");
                    }

                    break;
                case "ready":
                    await McpUi.WaitForUIThreadAsync(timeout).ConfigureAwait(false);
                    await Until(() => McpEngine.FirstShownWindow() is not null, "no window was shown").ConfigureAwait(false);
                    if (!await McpUi.WaitIdleAsync(timeout - watch.Elapsed).ConfigureAwait(false))
                    {
                        throw new McpToolException($"a window is shown but the UI was not idle within {timeout.TotalMilliseconds:0} ms");
                    }

                    break;
                case "window" or "form":
                    await Until(() => McpEngine.FindWindow(spec ?? throw new McpToolException($"{condition} needs a target (its name, class or title)")) is not null,
                        $"no window '{spec}'").ConfigureAwait(false);
                    break;
                case "no_window" or "no_form":
                    await Until(() => McpEngine.FindWindow(spec ?? throw new McpToolException($"{condition} needs a target")) is null, $"the window '{spec}' is still shown").ConfigureAwait(false);
                    break;
                case "property":
                {
                    string path = Str(args, "path") ?? throw new McpToolException("property needs a path");
                    string expected = args["value"] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : args["value"]?.ToJsonString() ?? "";
                    string actual = "";
                    await Until(() =>
                    {
                        try
                        {
                            actual = McpEngine.Text(McpEngine.GetProperty(McpEngine.Find(spec ?? throw new McpToolException("property needs a target")), path));
                        }
                        catch (McpToolException ex)
                        {
                            // The target may not exist yet (a window that is still to open).
                            actual = "(" + ex.Message + ")";
                        }

                        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
                    }, $"{spec}.{path} is '{McpEngine.Shorten(actual, 120)}', expected '{expected}'").ConfigureAwait(false);
                    break;
                }

                case "exit":
                    throw new McpToolException("wait for exit is answered by wpf-nt mcp (the application cannot wait for its own end)");
                default:
                    throw new McpToolException($"unknown condition '{condition}' (ready, idle, window, no_window, property, exit)");
            }

            return new JsonObject { ["condition"] = condition, ["elapsed_ms"] = watch.ElapsedMilliseconds };

            async Task Until(Func<bool> check, string failure)
            {
                while (true)
                {
                    if (await McpUi.RunAsync(check, timeout).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (watch.Elapsed > timeout)
                    {
                        throw new McpToolException($"{failure} after {timeout.TotalMilliseconds:0} ms");
                    }

                    await Task.Delay(100).ConfigureAwait(false);
                }
            }
        }
    }
}
