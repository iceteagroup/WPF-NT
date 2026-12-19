// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MS.Internal.WpfNt.Automation;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp;

/// <summary>
///  The actions of a control (docs/MCP.md, "Actions"), for the tools <c>actions</c> and <c>invoke</c>:
///  <list type="bullet">
///   <item>those the application published with [AutomationAction] on public methods, or its own <see cref="IAutomationActions"/>;</item>
///   <item>those of the control itself: WPF NT's data controls implement <see cref="IAutomationActions"/>
///   (WpfNt/Automation/*.Automation.cs: select_cell, click_item, click_node...);</item>
///   <item>the input every element takes (click, double_click, right_click, focus...), run by McpTools.Invoke;</item>
///   <item>unless the switch System.Windows.Mcp.PublishedActionsOnly is set, its other public methods.</item>
///  </list>
///  On the UI thread.
/// </summary>
internal static class McpActions
{
    private const string PublishedOnlySwitch = "System.Windows.Mcp.PublishedActionsOnly";

    /// <summary>Whether invoke may only run the actions of the control and those published, not any public method.</summary>
    internal static bool PublishedOnly
        => McpAgent.Options.PublishedActionsOnly || AppContext.TryGetSwitch(PublishedOnlySwitch, out bool on) && on
            || Environment.GetEnvironmentVariable("WPF_NT_MCP_ACTIONS") is "published";

    /// <summary>The input every control takes, and what it applies to (run by McpTools.Invoke).</summary>
    private static readonly (string Name, Func<object, bool> AppliesTo, string Description, McpParameter[] Parameters)[] s_input =
    [
        ("click", t => t is UIElement, "A real click in the middle (an element that is not shown: its automation Invoke).", []),
        ("double_click", t => t is UIElement, "A real double click in the middle.", []),
        ("right_click", t => t is UIElement, "A real right click in the middle (a context menu opens).", []),
        ("focus", t => t is IInputElement, "Gives it the keyboard focus.", []),
        ("scroll_into_view", t => t is FrameworkElement, "Scrolls its container so that it is visible (BringIntoView).", []),
        ("default_action", t => t is UIElement, "Its accessibility default action: Invoke, Toggle, SelectionItem or ExpandCollapse.", []),
        ("invoke", t => McpEngine.PeerOf((DependencyObject)t)?.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke) is not null, "The automation Invoke pattern (a button's click, without input).", []),
        ("toggle", t => McpEngine.PeerOf((DependencyObject)t)?.GetPattern(System.Windows.Automation.Peers.PatternInterface.Toggle) is not null, "The automation Toggle pattern.", []),
        ("select_item", t => McpEngine.PeerOf((DependencyObject)t)?.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem) is not null, "The automation SelectionItem pattern (selects this item).", []),
        ("set_value", t => McpEngine.PeerOf((DependencyObject)t)?.GetPattern(System.Windows.Automation.Peers.PatternInterface.Value) is not null
            || McpEngine.PeerOf((DependencyObject)t)?.GetPattern(System.Windows.Automation.Peers.PatternInterface.RangeValue) is not null,
            "The automation Value (or RangeValue) pattern.", [new("value", "any", "The value.", Required: true)]),
        ("command", t => t is IInputElement, "Executes its Command (ICommandSource), or a routed command named by value (ApplicationCommands.Copy).", [new("value", "string", "A routed command (none: its own Command).")]),
        ("close", t => t is Window, "Closes the window, as the user would (Closing runs).", []),
        ("menu", t => t is Window, "Opens a menu path of the window's Menu and clicks its last item.", [new("value", "string", "The path: File > Export > PDF.", Required: true)]),
    ];

    // ---------------------------------------------------------------------------------------------------------
    // Listing
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The actions of a target, for the tool "actions": each with where it comes from and its arguments' schema.</summary>
    internal static JsonObject List(object target)
    {
        var actions = new JsonArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, string description, JsonObject schema, string from)
        {
            if (names.Add(name))
            {
                actions.Add(new JsonObject { ["name"] = name, ["description"] = description, ["arguments"] = schema, ["from"] = from });
            }
        }

        // In the order invoke tries them.
        foreach (MethodInfo method in PublishedMethods(target.GetType()))
        {
            AutomationActionAttribute attribute = method.GetCustomAttribute<AutomationActionAttribute>()!;
            Add(attribute.Name ?? method.Name, attribute.Description, Schema(method.GetParameters()), "application");
        }

        if (target is IAutomationActions control)
        {
            string from = FromApplication(target, typeof(IAutomationActions)) ? "application" : "control";
            foreach (AutomationActionInfo action in control.GetActions())
            {
                Add(action.Name, action.Description, Schema(action.Parameters), from);
            }
        }

        foreach ((string name, Func<object, bool> appliesTo, string description, McpParameter[] parameters) in s_input)
        {
            if (appliesTo(target))
            {
                Add(name, description, new McpTool("action", McpToolScope.Server, false, "", parameters).Schema(), "input");
            }
        }

        return new JsonObject
        {
            ["target"] = McpEngine.Describe(target),
            ["actions"] = actions,
            ["public_methods"] = PublishedOnly
                ? "not allowed: only the actions above (PublishedActionsOnly)"
                : "allowed: invoke with the method's name and args (an array)",
        };
    }

    /// <summary>
    ///  Whether the application published actions for a control: [AutomationAction] methods, or an
    ///  <see cref="IAutomationActions"/> of its own (not the one of a WPF NT control). tree marks it.
    /// </summary>
    internal static bool Publishes(object target)
        => PublishedMethods(target.GetType()).Length > 0 || target is IAutomationActions && FromApplication(target, typeof(IAutomationActions));

    /// <summary>Whether an interface of a target is implemented by the application's code rather than WPF NT's.</summary>
    internal static bool FromApplication(object target, Type interfaceType)
    {
        try
        {
            InterfaceMapping map = target.GetType().GetInterfaceMap(interfaceType);
            return map.TargetMethods.Any(IsApplication);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Whether a method is the application's code rather than WPF NT's.</summary>
    internal static bool IsApplication(MethodInfo method) => method.DeclaringType?.Assembly is { } assembly && !IsFramework(assembly);

    /// <summary>WPF NT's own assemblies (PresentationFramework, WpfNt.Modern): their implementations are the control's, not the application's.</summary>
    private static bool IsFramework(Assembly assembly)
        => assembly == typeof(FrameworkElement).Assembly || assembly.GetName().Name is "WpfNt.Modern" or "PresentationFramework";

    private static readonly Dictionary<Type, MethodInfo[]> s_published = [];

    private static MethodInfo[] PublishedMethods(Type type)
    {
        lock (s_published)
        {
            if (!s_published.TryGetValue(type, out MethodInfo[]? methods))
            {
                methods = [.. type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Where(m => !m.IsGenericMethodDefinition && m.GetCustomAttribute<AutomationActionAttribute>() is not null)];
                s_published[type] = methods;
            }

            return methods;
        }
    }

    private static JsonObject Schema(IEnumerable<ParameterInfo> parameters)
        => Schema([.. parameters.Select(p => (p.Name ?? "arg", p.ParameterType, (string?)null, !p.HasDefaultValue))]);

    private static JsonObject Schema(IEnumerable<AutomationActionParameter> parameters)
        => Schema([.. parameters.Select(p => (p.Name, p.Type, p.Description, p.Required))]);

    /// <summary>The JSON schema of typed arguments: integers, numbers, booleans, enums by name, arrays, any (object), text otherwise.</summary>
    private static JsonObject Schema((string Name, Type Type, string? Description, bool Required)[] parameters)
    {
        var properties = new JsonObject();
        foreach ((string name, Type type, string? description, _) in parameters)
        {
            JsonObject property = TypeSchema(Nullable.GetUnderlyingType(type) ?? type);
            if (description is not null)
            {
                property["description"] = description;
            }

            properties[name] = property;
        }

        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        string[] required = [.. parameters.Where(p => p.Required).Select(p => p.Name)];
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray([.. required.Select(r => (JsonNode)r)]);
        }

        return schema;

        static JsonObject TypeSchema(Type type)
        {
            if (type == typeof(object))
            {
                return [];
            }

            if (type == typeof(bool))
            {
                return new JsonObject { ["type"] = "boolean" };
            }

            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort))
            {
                return new JsonObject { ["type"] = "integer" };
            }

            if (type == typeof(double) || type == typeof(float) || type == typeof(decimal))
            {
                return new JsonObject { ["type"] = "number" };
            }

            if (type.IsEnum)
            {
                return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Enum.GetNames(type).Select(n => (JsonNode)n)]) };
            }

            if (type.IsArray)
            {
                return new JsonObject { ["type"] = "array", ["items"] = TypeSchema(type.GetElementType()!) };
            }

            return type == typeof(string)
                ? new JsonObject { ["type"] = "string" }
                : new JsonObject { ["type"] = "string", ["format"] = type.Name + " (as text, converted with its TypeConverter)" };
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Running
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///  An action published for the target ([AutomationAction]) or of the control (<see cref="IAutomationActions"/>), if
    ///  it has one by that name. Its arguments: "arguments" {...} (else the call's own fields), "value" for the first,
    ///  "args" [...] in order for a method.
    /// </summary>
    internal static bool TryRun(object target, string action, JsonObject call, out JsonObject result)
    {
        JsonObject named = call["arguments"] as JsonObject ?? call;
        string name = action.Replace('-', '_');
        foreach (MethodInfo method in PublishedMethods(target.GetType()))
        {
            AutomationActionAttribute attribute = method.GetCustomAttribute<AutomationActionAttribute>()!;
            if (!(attribute.Name ?? method.Name).Equals(action, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ParameterInfo[] parameters = method.GetParameters();
            JsonArray? positional = call["args"] as JsonArray;
            object?[] values = new object?[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                JsonNode? given = named[parameters[i].Name!] ?? (positional is not null && i < positional.Count ? positional[i] : null)
                    ?? (i == 0 ? call["value"] : null);
                values[i] = given is null
                    ? parameters[i].HasDefaultValue ? parameters[i].DefaultValue : throw new McpToolException($"the argument '{parameters[i].Name}' is needed")
                    : McpEngine.ConvertTo(given, parameters[i].ParameterType);
            }

            result = Result(target, attribute.Name ?? method.Name, method.Invoke(target, values));
            return true;
        }

        if (target is IAutomationActions control
            && control.GetActions().FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } info)
        {
            var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (int i = 0; i < info.Parameters.Count; i++)
            {
                AutomationActionParameter parameter = info.Parameters[i];
                JsonNode? given = named[parameter.Name] ?? (i == 0 ? call["value"] : null);
                if (given is null)
                {
                    if (parameter.Required)
                    {
                        throw new McpToolException($"the argument '{parameter.Name}' is needed ({parameter.Description})");
                    }

                    continue;
                }

                arguments[parameter.Name] = McpEngine.ConvertTo(given, parameter.Type);
            }

            try
            {
                result = Result(target, info.Name, control.Invoke(info.Name, arguments));
            }
            catch (AutomationException ex)
            {
                throw new McpToolException(ex.Message);
            }

            return true;
        }

        result = [];
        return false;
    }

    /// <summary>The answer of an action: what it returned, its fields at the top when it returned a dictionary.</summary>
    /// <summary>A nested value of an action's report: dictionaries as objects, lists as arrays.</summary>
    private static JsonNode? Detail(object? value, int depth) => value switch
    {
        IDictionary nested when depth < 4 => new JsonObject([.. nested.Keys.Cast<object?>()
            .Select(k => new KeyValuePair<string, JsonNode?>(Convert.ToString(k, System.Globalization.CultureInfo.InvariantCulture) ?? "", Detail(k is null ? null : nested[k], depth + 1)))]),
        IEnumerable list and not string when depth < 4 => new JsonArray([.. list.Cast<object?>().Take(200).Select(v => Detail(v, depth + 1))]),
        _ => McpEngine.ToJson(value, 1),
    };

    private static JsonObject Result(object target, string action, object? returned)
    {
        var result = new JsonObject { ["done"] = action, ["target"] = McpEngine.Describe(target) };
        if (returned is IDictionary dictionary)
        {
            // What the action reports (checked, selected, moved...): its fields beside done and target.
            foreach (object? name in dictionary.Keys)
            {
                if (name is string key && key is not ("done" or "target"))
                {
                    object? value = dictionary[key];
                    result[key] = value is IDictionary or (IEnumerable and not string) ? Detail(value, 1) : McpEngine.ToJson(value, 1);
                }
            }
        }
        else if (returned is not null)
        {
            result["result"] = McpEngine.ToJson(returned);
        }

        return result;
    }
}
