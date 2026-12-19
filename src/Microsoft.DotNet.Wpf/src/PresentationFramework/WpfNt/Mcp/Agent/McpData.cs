// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MS.Internal.WpfNt.Automation;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp;

/// <summary>
///  The tool "data" (docs/MCP.md, "Reading data"): the content of a control as the user sees it, a page at a time
///  (offset, limit). From, in this order: what the application published (its own <see cref="IAutomationData"/>,
///  [AutomationData] list properties), the control's own <see cref="IAutomationData"/> (WPF NT's items controls: DataGrid,
///  ListView, ListBox, ComboBox, TreeView, TabControl, any ItemsControl; WpfNt/Automation/ItemsControl.Automation.cs), and
///  the list behind a bound ItemsSource. On the UI thread.
/// </summary>
internal static class McpData
{
    internal static JsonObject Read(object target, JsonObject args)
    {
        int offset = Math.Max(0, McpTools.Int(args, "offset") ?? 0);
        int limit = Math.Clamp(McpTools.Int(args, "limit") ?? 100, 1, 1000);
        string? source = McpTools.Str(args, "source");
        var options = new AutomationDataOptions(
            args["columns"] is JsonArray list ? [.. list.Select(c => c?.ToString() ?? "")] : null,
            McpTools.Bool(args, "values") ?? false);

        PropertyInfo[] properties = PublishedProperties(target.GetType());
        var sources = new JsonArray();
        if (target is IAutomationData)
        {
            sources.Add(new JsonObject { ["name"] = "data", ["from"] = McpActions.FromApplication(target, typeof(IAutomationData)) ? "application" : "control" });
        }

        foreach (PropertyInfo property in properties)
        {
            AutomationDataAttribute attribute = property.GetCustomAttribute<AutomationDataAttribute>()!;
            sources.Add(new JsonObject { ["name"] = attribute.Name ?? property.Name, ["description"] = attribute.Description, ["from"] = "application" });
        }

        if (ItemsSourceOf(target) is not null)
        {
            sources.Add(new JsonObject { ["name"] = "items_source", ["description"] = "the list behind the bound ItemsSource, one column per property", ["from"] = "binding" });
        }

        AutomationDataPage page;
        string? from;
        try
        {
            (page, from) = Choose(target, source, properties, offset, limit, options);
        }
        catch (AutomationException ex)
        {
            throw new McpToolException(ex.Message);
        }

        JsonObject result = Format(target, page, offset, limit);
        if (from is not null)
        {
            result["source"] = from;
        }

        if (sources.Count > 1)
        {
            result["sources"] = sources;
        }

        return result;
    }

    /// <summary>The page to answer with, and the published source it comes from (null: the control's own, or its data source).</summary>
    private static (AutomationDataPage Page, string? Source) Choose(object target, string? source, PropertyInfo[] properties, int offset, int limit, AutomationDataOptions options)
    {
        IAutomationData? data = target as IAutomationData;
        if (source is not null)
        {
            if (source.Equals("data", StringComparison.OrdinalIgnoreCase) && data is not null)
            {
                return (Read(target, data, offset, limit, options), null);
            }

            if (source.Equals("items_source", StringComparison.OrdinalIgnoreCase) && ItemsSourceOf(target) is { } items)
            {
                return (PlatformAutomation.ListPage(items, offset, limit, options, "items_source"), "items_source");
            }

            PropertyInfo property = properties.FirstOrDefault(p => (p.GetCustomAttribute<AutomationDataAttribute>()!.Name ?? p.Name).Equals(source, StringComparison.OrdinalIgnoreCase))
                ?? throw new McpToolException($"no data '{source}' (sources: {string.Join(", ", properties.Select(p => p.GetCustomAttribute<AutomationDataAttribute>()!.Name ?? p.Name).Prepend(data is null ? null : "data").Where(n => n is not null))})");
            return (PropertyPage(target, property, offset, limit, options), property.GetCustomAttribute<AutomationDataAttribute>()!.Name ?? property.Name);
        }

        // What the application published first: its own IAutomationData, then its [AutomationData] properties.
        if (data is not null && McpActions.FromApplication(target, typeof(IAutomationData)))
        {
            return (Read(target, data, offset, limit, options), "data");
        }

        if (properties.Length > 0)
        {
            return (PropertyPage(target, properties[0], offset, limit, options), properties[0].GetCustomAttribute<AutomationDataAttribute>()!.Name ?? properties[0].Name);
        }

        if (data is not null)
        {
            return (data.GetData(offset, limit, options), null);
        }

        if (ItemsSourceOf(target) is { } bound)
        {
            return (PlatformAutomation.ListPage(bound, offset, limit, options, "items_source"), "items_source");
        }

        throw new McpToolException($"'data' reads elements that give their data (DataGrid, ListView, ListBox, ComboBox, TreeView, TabControl, any ItemsControl, "
            + $"IAutomationData, [AutomationData] properties) or have an ItemsSource, not {target.GetType().Name}");
    }

    /// <summary>
    /// The page of <paramref name="data"/>. An application's control that derives from a WPF NT one and implements only
    /// <c>GetData(offset, limit)</c> re-maps that overload alone: the one with options still maps to the base control's
    /// explicit implementation, so the application's overload is called then.
    /// </summary>
    private static AutomationDataPage Read(object target, IAutomationData data, int offset, int limit, AutomationDataOptions options)
    {
        try
        {
            InterfaceMapping map = target.GetType().GetInterfaceMap(typeof(IAutomationData));
            MethodInfo? withOptions = null, plain = null;
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                if (map.InterfaceMethods[i].GetParameters().Length == 3)
                {
                    withOptions = map.TargetMethods[i];
                }
                else
                {
                    plain = map.TargetMethods[i];
                }
            }

            if (plain is not null && withOptions is not null && McpActions.IsApplication(plain) && !McpActions.IsApplication(withOptions))
            {
                return data.GetData(offset, limit);
            }
        }
        catch (ArgumentException)
        {
        }

        return data.GetData(offset, limit, options);
    }

    private static AutomationDataPage PropertyPage(object target, PropertyInfo property, int offset, int limit, AutomationDataOptions options)
    {
        object? value = property.GetValue(target);
        if (value is not IEnumerable enumerable || value is string)
        {
            throw new McpToolException($"{target.GetType().Name}.{property.Name} is not a list");
        }

        return PlatformAutomation.ListPage(value as IList ?? enumerable.Cast<object?>().ToList(), offset, limit, options, "published");
    }

    /// <summary>A page as the tool answers it: the details, the columns (described when the control says more than their names), rows, paging.</summary>
    private static JsonObject Format(object target, AutomationDataPage page, int offset, int limit)
    {
        var result = new JsonObject { ["target"] = McpEngine.Describe(target), ["kind"] = "data" };
        JsonNode? described = null;
        if (page.Details is not null)
        {
            foreach ((string key, object? value) in page.Details)
            {
                if (key == "columns")
                {
                    described = Detail(value, 0);
                }
                else
                {
                    result[key] = Detail(value, 0);
                }
            }
        }

        result["columns"] = described ?? new JsonArray([.. page.Columns.Select(c => (JsonNode)new JsonObject { ["name"] = c })]);
        result["rows"] = Rows(page.Rows, limit);
        if (page.Values is not null)
        {
            result["values"] = Rows(page.Values, limit);
        }

        int returned = Math.Min(page.Rows.Count, limit);
        result["count"] = page.Count;
        result["offset"] = offset;
        result["returned"] = returned;
        if (offset + returned < page.Count)
        {
            result["more"] = true;
        }

        return result;
    }

    /// <summary>A detail as JSON: dictionaries as objects, lists as arrays (nested a few levels), other values as the tools give values.</summary>
    private static JsonNode? Detail(object? value, int depth)
    {
        switch (value)
        {
            case IDictionary dictionary when depth < 4:
            {
                var json = new JsonObject();
                foreach (DictionaryEntry entry in dictionary)
                {
                    json[Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? ""] = Detail(entry.Value, depth + 1);
                }

                return json;
            }

            case IEnumerable list and not string when depth < 4:
                return new JsonArray([.. list.Cast<object?>().Take(500).Select(v => Detail(v, depth + 1))]);
            default:
                return McpEngine.ToJson(PlatformAutomation.Cell(value), 1);
        }
    }

    private static JsonArray Rows(IReadOnlyList<IReadOnlyList<object?>> rows, int limit)
        => new([.. rows.Take(limit).Select(r => (JsonNode)new JsonArray([.. r.Select(c => McpEngine.ToJson(PlatformAutomation.Cell(c), 1))]))]);

    // ---------------------------------------------------------------------------------------------------------
    // Published by the application
    // ---------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<Type, PropertyInfo[]> s_published = [];

    private static PropertyInfo[] PublishedProperties(Type type)
    {
        lock (s_published)
        {
            if (!s_published.TryGetValue(type, out PropertyInfo[]? properties))
            {
                properties = [.. type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(p => p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<AutomationDataAttribute>() is not null)];
                s_published[type] = properties;
            }

            return properties;
        }
    }

    /// <summary>Whether the application published data for a control ([AutomationData], or an IAutomationData of its own): tree marks it.</summary>
    internal static bool Publishes(object target)
        => PublishedProperties(target.GetType()).Length > 0 || target is IAutomationData && McpActions.FromApplication(target, typeof(IAutomationData));

    /// <summary>The list behind an element's bound ItemsSource (an items control, or any element with that property), or null.</summary>
    private static IList? ItemsSourceOf(object target)
    {
        object? source = target is ItemsControl items ? items.ItemsSource : target.GetType().GetProperty("ItemsSource")?.GetValue(target);
        return source switch
        {
            null => null,
            System.ComponentModel.ICollectionView view => view.SourceCollection as IList ?? view.SourceCollection.Cast<object?>().ToList(),
            IList list => list,
            IEnumerable enumerable and not string => enumerable.Cast<object?>().ToList(),
            _ => null,
        };
    }
}
