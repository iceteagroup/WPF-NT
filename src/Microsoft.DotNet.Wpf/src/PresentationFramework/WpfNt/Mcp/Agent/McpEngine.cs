// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MS.Internal.WpfNt.Automation;
using MS.Internal.WpfNt.Hosting;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// The shared engine (docs/MCP.md): finds elements, reads and writes properties, selects, opens menus and takes
    /// pictures, for the MCP tools and for the script language (<see cref="McpScript"/>). Everything here runs on the
    /// UI thread.
    /// </summary>
    internal static class McpEngine
    {
        // ---------------------------------------------------------------------------------------------------------
        // Ids: stable for the life of the object, per process
        // ---------------------------------------------------------------------------------------------------------

        private static readonly ConditionalWeakTable<object, string> s_ids = new();
        private static readonly Dictionary<string, WeakReference<object>> s_objects = new(StringComparer.Ordinal);
        private static int s_nextId;

        internal static string IdOf(object target)
        {
            if (s_ids.TryGetValue(target, out string? id))
            {
                return id;
            }

            id = "c" + (++s_nextId).ToString(CultureInfo.InvariantCulture);
            s_ids.Add(target, id);
            s_objects[id] = new WeakReference<object>(target);
            if (s_objects.Count > 4096 && s_nextId % 1024 == 0)
            {
                foreach (string stale in s_objects.Where(p => !p.Value.TryGetTarget(out _)).Select(p => p.Key).ToList())
                {
                    s_objects.Remove(stale);
                }
            }

            return id;
        }

        internal static object? FromId(string id)
            => s_objects.TryGetValue(id.TrimStart('#'), out WeakReference<object>? reference) && reference.TryGetTarget(out object? target) ? target : null;

        // ---------------------------------------------------------------------------------------------------------
        // Windows and popups
        // ---------------------------------------------------------------------------------------------------------

        internal static List<PlatformPresentationSource> Sources() => PlatformAutomation.Sources();

        internal static List<Visual> Roots() => PlatformAutomation.Roots();

        internal static List<Window> Windows() => PlatformAutomation.Windows();

        internal static List<Window> ShownWindows() => PlatformAutomation.ShownWindows();

        internal static Window? FirstShownWindow() => PlatformAutomation.FirstShownWindow();

        internal static string Titles() => PlatformAutomation.Titles();

        internal static Window? ModalWindow() => PlatformAutomation.ModalWindow();

        internal static Window? FindWindow(string spec) => PlatformAutomation.FindWindow(spec);

        private static bool IsWindowNamed(Window window, string spec) => PlatformAutomation.IsWindowNamed(window, spec);

        internal static string WindowKind(Visual root) => PlatformAutomation.WindowKind(root);

        internal static PlatformPresentationSource? SourceOf(DependencyObject element) => PlatformAutomation.SourceOf(element);

        /// <summary>Shuts the application down (the windows close as when the main window does; Closing may cancel them).</summary>
        internal static void Shutdown(int exitCode = 0)
        {
            if (Application.Current is { } application)
            {
                application.Shutdown(exitCode);
                return;
            }

            foreach (Window window in Windows())
            {
                window.Close();
            }

            McpUi.Dispatcher?.InvokeShutdown();
        }

        // ---------------------------------------------------------------------------------------------------------
        // Targets
        // ---------------------------------------------------------------------------------------------------------

        internal static string Plain(string? text) => PlatformAutomation.Plain(text);

        /// <summary>
        /// A target (docs/MCP.md, Targets): #id; a window by Name, class or title; a path Window/panel/element;
        /// type:ClassName; an element by Name or AutomationId, then by text. The window on top first.
        /// </summary>
        internal static DependencyObject Find(string spec)
            => FindAll(spec, firstOnly: true).FirstOrDefault() ?? throw new McpToolException(NotFound(spec));

        internal static string NotFound(string spec) => spec.StartsWith("type:", StringComparison.Ordinal)
            ? $"no element of type '{spec[5..]}' ({Titles()})"
            : spec.StartsWith('#') ? $"no object {spec} (ids come from tree, find and windows_list; it may be gone)"
            : $"nothing is named or labelled '{spec}' ({Titles()})";

        internal static List<DependencyObject> FindAll(string spec, bool firstOnly = false)
        {
            var found = new List<DependencyObject>();
            spec = spec.Trim();
            if (spec.Length == 0)
            {
                return found;
            }

            if (spec.StartsWith('#'))
            {
                if (FromId(spec) is DependencyObject byId)
                {
                    found.Add(byId);
                }

                return found;
            }

            if (ShownWindows().FirstOrDefault(w => IsWindowNamed(w, spec)) is { } namedWindow)
            {
                found.Add(namedWindow);
                if (firstOnly)
                {
                    return found;
                }
            }

            if (spec.Contains('/') && FindPath(spec, firstOnly) is { Count: > 0 } byPath)
            {
                found.AddRange(byPath.Where(c => !found.Contains(c)));
                return found;
            }

            // "type:TreeView": the elements of that type (or of a type derived from it). What is shown comes first.
            if (spec.StartsWith("type:", StringComparison.Ordinal))
            {
                string typeName = spec[5..];
                List<DependencyObject> typed = [.. Roots().SelectMany(DescendantsAndSelf).Distinct().Where(c => IsOfType(c, typeName))];
                found.AddRange(ShownFirst(typed).Where(c => !found.Contains(c)));
                return firstOnly ? [.. found.Take(1)] : found;
            }

            // By name, then by text; within each, what is shown before what is hidden (an element of the same name on a
            // page that is not selected must not win over the one on screen).
            List<DependencyObject> all = [.. Roots().SelectMany(DescendantsAndSelf).Distinct()];
            foreach (bool byName in new[] { true, false })
            {
                foreach (DependencyObject candidate in ShownFirst([.. all.Where(c => Matches(c, spec, byName))]))
                {
                    if (!found.Contains(candidate))
                    {
                        found.Add(candidate);
                        if (firstOnly)
                        {
                            return found;
                        }
                    }
                }
            }

            // A window by its title.
            if (FindWindow(spec) is { } titled && !found.Contains(titled))
            {
                found.Add(titled);
            }

            return found;
        }

        private static bool IsOfType(DependencyObject candidate, string typeName)
        {
            for (Type? type = candidate.GetType(); type is not null; type = type.BaseType)
            {
                if (type.Name == typeName || type.FullName == typeName)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The elements that are shown (visible, in visible parents, in a shown window) first, in their order.</summary>
        private static IEnumerable<DependencyObject> ShownFirst(List<DependencyObject> candidates)
            => candidates.Where(IsShown).Concat(candidates.Where(c => !IsShown(c)));

        internal static bool IsShown(DependencyObject target) => PlatformAutomation.IsShown(target);

        private static bool Matches(DependencyObject candidate, string spec, bool byName)
        {
            if (byName)
            {
                return (candidate is FrameworkElement element && string.Equals(element.Name, spec, StringComparison.OrdinalIgnoreCase))
                    || (candidate is FrameworkContentElement content && string.Equals(content.Name, spec, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(AutomationProperties.GetAutomationId(candidate), spec, StringComparison.OrdinalIgnoreCase);
            }

            string plain = Plain(spec);
            return plain.Length > 0 && candidate is not Window && Plain(TextOf(candidate)) == plain;
        }

        /// <summary>"MainWindow/settings/nameBox": a window (or element), then a descendant by name or text at each step.</summary>
        /// <summary>
        /// "MainWindow/settings/nameBox", "settingsPage/type:CheckBox": a window (or element), then at each step a
        /// descendant by name, text or type (what is shown first). The matches of the last step (all, or the first).
        /// </summary>
        private static List<DependencyObject> FindPath(string spec, bool firstOnly)
        {
            string[] parts = spec.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return [];
            }

            DependencyObject? current = ShownWindows().FirstOrDefault(w => IsWindowNamed(w, parts[0])) ?? FindAll(parts[0], firstOnly: true).FirstOrDefault();
            for (int i = 1; i < parts.Length && current is not null; i++)
            {
                List<DependencyObject> matches = Step([.. Descendants(current)], parts[i]);
                if (i == parts.Length - 1)
                {
                    return firstOnly ? [.. matches.Take(1)] : matches;
                }

                current = matches.FirstOrDefault();
            }

            return current is null ? [] : [current];

            static List<DependencyObject> Step(List<DependencyObject> candidates, string part)
            {
                if (part.StartsWith("type:", StringComparison.Ordinal))
                {
                    return [.. ShownFirst([.. candidates.Where(c => IsOfType(c, part[5..]))])];
                }

                List<DependencyObject> named = [.. ShownFirst([.. candidates.Where(c => Matches(c, part, byName: true))])];
                return named.Count > 0 ? named : [.. ShownFirst([.. candidates.Where(c => Matches(c, part, byName: false))])];
            }
        }

        internal static IEnumerable<DependencyObject> DescendantsAndSelf(DependencyObject root) => PlatformAutomation.DescendantsAndSelf(root);

        internal static IEnumerable<DependencyObject> Descendants(DependencyObject root) => PlatformAutomation.Descendants(root);

        internal static IEnumerable<DependencyObject> Children(DependencyObject node, bool visual) => PlatformAutomation.Children(node, visual);

        internal static string? TextOf(object? target) => PlatformAutomation.TextOf(target);


        internal static string Displayed(string text) => PlatformAutomation.Displayed(text);

        /// <summary>A short description of an object: its id, type, name and text.</summary>
        internal static JsonObject Describe(object target)
        {
            var node = new JsonObject { ["id"] = IdOf(target), ["type"] = target.GetType().Name };
            string? name = (target as FrameworkElement)?.Name ?? (target as FrameworkContentElement)?.Name;
            if (!string.IsNullOrEmpty(name))
            {
                node["name"] = name;
            }

            if (target is DependencyObject element && AutomationProperties.GetAutomationId(element) is { Length: > 0 } automationId && automationId != name)
            {
                node["automation_id"] = automationId;
            }

            if (TextOf(target) is { Length: > 0 } text)
            {
                node["text"] = Shorten(text);
            }

            return node;
        }

        internal static string Shorten(string? text, int length = 200) => text is null ? "" : text.Length > length ? text[..length] + "..." : text;

        // ---------------------------------------------------------------------------------------------------------
        // What an action changed on screen, and dialogs as an agent needs them
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>
        /// What is on screen, to tell what an action changed: the shown windows and popups (true), and what is directly on
        /// a window (false): the overlays and notifications on its adorner layer, and the children of its root panel. On the
        /// UI thread.
        /// </summary>
        internal static Dictionary<DependencyObject, bool> Snapshot()
        {
            var shown = new Dictionary<DependencyObject, bool>(ReferenceEqualityComparer.Instance);
            foreach (Visual root in Roots())
            {
                if (WindowKind(root) == "tooltip")
                {
                    continue;
                }

                shown[root] = true;
                if (root is not Window window)
                {
                    continue;
                }

                if (window.Content is Panel panel)
                {
                    foreach (UIElement child in panel.Children)
                    {
                        if (child.IsVisible)
                        {
                            shown.TryAdd(child, false);
                        }
                    }
                }

                if (window.Content is Visual content && System.Windows.Documents.AdornerLayer.GetAdornerLayer(content) is { } layer)
                {
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(layer); i++)
                    {
                        if (VisualTreeHelper.GetChild(layer, i) is UIElement { IsVisible: true } adorner)
                        {
                            shown.TryAdd(adorner, false);
                        }
                    }
                }
            }

            return shown;
        }

        /// <summary>What appeared and disappeared between two snapshots: "opened"/"closed" windows, "added"/"removed" elements on a window.</summary>
        internal static void DescribeChanges(Dictionary<DependencyObject, bool> before, Dictionary<DependencyObject, bool> after, JsonObject result)
        {
            foreach ((string key, IEnumerable<KeyValuePair<DependencyObject, bool>> items, bool windows) in new (string, IEnumerable<KeyValuePair<DependencyObject, bool>>, bool)[]
            {
                ("opened", after.Where(p => !before.ContainsKey(p.Key)), true),
                ("closed", before.Where(p => !after.ContainsKey(p.Key)), true),
                ("added", after.Where(p => !before.ContainsKey(p.Key)), false),
                ("removed", before.Where(p => !after.ContainsKey(p.Key)), false),
            })
            {
                var list = new JsonArray();
                foreach (DependencyObject item in items.Where(p => p.Value == windows).Select(p => p.Key))
                {
                    // What a window that opened or closed holds belongs to it, not to the changes.
                    if (!windows && Window.GetWindow(item) is { } holder && !(before.ContainsKey(holder) && after.ContainsKey(holder)))
                    {
                        continue;
                    }

                    if (windows)
                    {
                        list.Add(key == "opened" && item is Visual root ? DescribeWindow(root) : Describe(item));
                        continue;
                    }

                    // An adorner stands for the content it shows (an overlay, a notification).
                    DependencyObject shownItem = item is System.Windows.Documents.Adorner adorner && VisualTreeHelper.GetChildrenCount(adorner) == 1
                        ? VisualTreeHelper.GetChild(adorner, 0) : item;
                    JsonObject node = Describe(shownItem);
                    if (TextIn(shownItem) is { Length: > 0 } text && node["text"] is null)
                    {
                        node["text"] = Shorten(text);
                    }

                    if (Window.GetWindow(item) is { } owner)
                    {
                        node["parent"] = IdOf(owner);
                    }

                    list.Add(node);
                }

                if (list.Count > 0)
                {
                    result[key] = list;
                }
            }
        }

        /// <summary>The texts an element shows (its text blocks, a few), for a notification or an overlay.</summary>
        private static string? TextIn(DependencyObject element)
        {
            var texts = DescendantsAndSelf(element).OfType<TextBlock>().Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text)).Select(t => t.Text).Take(4).ToList();
            return texts.Count == 0 ? null : string.Join(" · ", texts);
        }

        /// <summary>
        /// A window or popup as an agent needs it to act on it: its description, kind, title and whether it is modal; for a
        /// dialog its visible buttons (which is the default, which cancels); for a message box also its caption, text, icon
        /// and buttons with the result each gives. On the UI thread.
        /// </summary>
        internal static JsonObject DescribeWindow(Visual root)
        {
            JsonObject node = Describe(root is PopupRoot { Child: { } child } ? child : root);
            node["kind"] = WindowKind(root);
            if (root is not Window window)
            {
                return node;
            }

            node["title"] = window.Title;
            if (window.IsShowingAsDialog)
            {
                node["modal"] = true;
            }

            static JsonObject ButtonNode(ButtonBase button, string? result)
            {
                JsonObject b = Describe(button);
                if (result is not null)
                {
                    b["result"] = result;
                }

                if (button is Button { IsDefault: true })
                {
                    b["default"] = true;
                }

                if (button is Button { IsCancel: true })
                {
                    b["cancel"] = true;
                }

                return b;
            }

            if (window is MS.Internal.WpfNt.Dialogs.MessageBoxWindow box)
            {
                global::WpfNt.Platform.Dialogs.PlatformMessageBoxRequest request = box.Request;
                List<Button> shownButtons = [.. Descendants(box).OfType<Button>()];
                var buttons = new JsonArray();
                foreach (global::WpfNt.Platform.Dialogs.PlatformMessageBoxButton choice in request.GetButtons())
                {
                    if (shownButtons.FirstOrDefault(b => b.Name == "Button" + choice) is { } button)
                    {
                        buttons.Add(ButtonNode(button, choice.ToString()));
                    }
                }

                node["message_box"] = new JsonObject
                {
                    ["caption"] = request.Title,
                    ["text"] = request.Text,
                    ["icon"] = request.Icon switch
                    {
                        global::WpfNt.Platform.Dialogs.PlatformMessageBoxIcon.Error => "Error",
                        global::WpfNt.Platform.Dialogs.PlatformMessageBoxIcon.Question => "Question",
                        global::WpfNt.Platform.Dialogs.PlatformMessageBoxIcon.Warning => "Warning",
                        global::WpfNt.Platform.Dialogs.PlatformMessageBoxIcon.Information => "Information",
                        _ => "None",
                    },
                    ["buttons"] = buttons,
                };
                return node;
            }

            // Another dialog: its visible buttons (a few), the default and cancel ones marked.
            List<ButtonBase> visible = [.. Descendants(window).OfType<ButtonBase>().Where(b => b is Button && IsShown(b)).Take(12)];
            if (visible.Count > 0 && (window.IsShowingAsDialog || visible.Any(b => b is Button { IsDefault: true } or Button { IsCancel: true })))
            {
                node["buttons"] = new JsonArray([.. visible.Select(b => (JsonNode)ButtonNode(b, null))]);
            }

            return node;
        }

        // ---------------------------------------------------------------------------------------------------------
        // Geometry: logical units (1/96 inch)
        // ---------------------------------------------------------------------------------------------------------

        internal static double ScaleOf(PlatformPresentationSource source) => PlatformAutomation.ScaleOf(source);

        internal static Rect? ClientBounds(DependencyObject target, out PlatformPresentationSource? source) => PlatformAutomation.ClientBounds(target, out source);

        /// <summary>The bounds of an element on the screen (logical units of its window's scale), or null.</summary>
        internal static Rect? ScreenBounds(DependencyObject target)
        {
            if (ClientBounds(target, out PlatformPresentationSource? source) is not Rect client || source is null)
            {
                return null;
            }

            double scale = ScaleOf(source);
            Point origin = source.ScreenOrigin;
            return new Rect((origin.X / scale) + client.X, (origin.Y / scale) + client.Y, client.Width, client.Height);
        }

        internal static JsonObject? Bounds(Rect? rect) => rect is Rect r && !r.IsEmpty
            ? new JsonObject { ["x"] = Round(r.X), ["y"] = Round(r.Y), ["width"] = Round(r.Width), ["height"] = Round(r.Height) }
            : null;

        internal static JsonObject PixelBounds(global::WpfNt.Platform.PixelRect r)
            => new() { ["x"] = r.X, ["y"] = r.Y, ["width"] = r.Width, ["height"] = r.Height };

        internal static JsonNode Round(double value)
            => Math.Abs(value - Math.Round(value)) < 0.005 ? JsonValue.Create((long)Math.Round(value)) : JsonValue.Create(Math.Round(value, 2));

        // ---------------------------------------------------------------------------------------------------------
        // Properties
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>Splits a path at '.', keeping "(Grid.Row)" whole.</summary>
        internal static List<string> PathParts(string path)
        {
            var parts = new List<string>();
            int depth = 0, start = 0;
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] == '(')
                {
                    depth++;
                }
                else if (path[i] == ')')
                {
                    depth--;
                }
                else if (path[i] == '.' && depth == 0)
                {
                    parts.Add(path[start..i]);
                    start = i + 1;
                }
            }

            parts.Add(path[start..]);
            return [.. parts.Select(p => p.Trim()).Where(p => p.Length > 0)];
        }

        /// <summary>"Items.0.Content", "SelectedItem.Name", "(Grid.Row)": properties, and numbers that index a list.</summary>
        internal static object? GetProperty(object target, string path)
        {
            object? value = target;
            foreach (string part in PathParts(path))
            {
                if (value is null)
                {
                    return null;
                }

                value = Step(value, part);
            }

            return value;
        }

        private static object? Step(object value, string part)
        {
            if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                IList? list = value as IList ?? (value as ItemsControl)?.Items;
                if (list is not null)
                {
                    return index < list.Count ? list[index] : throw new McpToolException($"index {index} is out of range ({list.Count} items)");
                }
            }

            if (part.StartsWith('(') && part.EndsWith(')'))
            {
                DependencyProperty attached = AttachedProperty(part[1..^1]);
                return value is DependencyObject owner ? owner.GetValue(attached) : throw new McpToolException($"{value.GetType().Name} has no dependency properties");
            }

            if (FindProperty(value.GetType(), part) is { } property)
            {
                try
                {
                    return property.GetValue(value);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
                {
                    throw new McpToolException($"{value.GetType().Name}.{part}: {inner.GetType().Name}: {inner.Message}");
                }
            }

            if (value is DependencyObject element && DependencyPropertyOf(element.GetType(), part) is { } dp)
            {
                return element.GetValue(dp);
            }

            throw new McpToolException($"{value.GetType().Name} has no property '{part}'");
        }

        private static PropertyInfo? FindProperty(Type type, string name)
        {
            // The most derived property of that name (a "new" property hides the base one), any case.
            for (Type? current = type; current is not null; current = current.BaseType)
            {
                PropertyInfo[] properties = current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
                PropertyInfo? property = properties.FirstOrDefault(p => p.GetIndexParameters().Length == 0 && p.Name == name)
                    ?? properties.FirstOrDefault(p => p.GetIndexParameters().Length == 0 && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (property is not null)
                {
                    return property;
                }
            }

            return null;
        }

        /// <summary>A dependency property registered for <paramref name="type"/> (or a base) by name, any case.</summary>
        private static DependencyProperty? DependencyPropertyOf(Type type, string name)
        {
            if (DependencyProperty.FromName(name, type) is { } exact)
            {
                return exact;
            }

            for (Type? current = type; current is not null; current = current.BaseType)
            {
                FieldInfo? field = current.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(f => f.FieldType == typeof(DependencyProperty) && f.Name.Equals(name + "Property", StringComparison.OrdinalIgnoreCase));
                if (field?.GetValue(null) is DependencyProperty dp)
                {
                    return dp;
                }
            }

            return null;
        }

        private static readonly Dictionary<string, Type?> s_ownerTypes = new(StringComparer.Ordinal);

        /// <summary>"Grid.Row", "AutomationProperties.Name", "local:Docking.Side": an attached dependency property.</summary>
        private static DependencyProperty AttachedProperty(string name)
        {
            int dot = name.LastIndexOf('.');
            if (dot <= 0)
            {
                throw new McpToolException($"'({name})' is not an attached property: (Owner.Property), such as (Grid.Row)");
            }

            string ownerName = name[..dot];
            int colon = ownerName.IndexOf(':');
            if (colon >= 0)
            {
                ownerName = ownerName[(colon + 1)..];
            }

            string propertyName = name[(dot + 1)..];
            if (!s_ownerTypes.TryGetValue(ownerName, out Type? owner))
            {
                owner = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a =>
                    {
                        try
                        {
                            return a.GetExportedTypes();
                        }
                        catch (Exception ex) when (ex is NotSupportedException or ReflectionTypeLoadException or FileNotFoundException)
                        {
                            return Type.EmptyTypes;
                        }
                    })
                    .FirstOrDefault(t => (t.Name == ownerName || t.FullName == ownerName) && t.GetField(propertyName + "Property", BindingFlags.Public | BindingFlags.Static) is not null);
                s_ownerTypes[ownerName] = owner;
            }

            return owner?.GetField(propertyName + "Property", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as DependencyProperty
                ?? throw new McpToolException($"no attached property {ownerName}.{propertyName}");
        }

        /// <summary>Sets a property by path; a structure on the way (Margin.Left) is written back to its owner.</summary>
        internal static void SetProperty(object target, string path, JsonNode? value)
        {
            List<string> parts = PathParts(path);
            if (parts.Count == 0)
            {
                throw new McpToolException("no property was named");
            }

            SetPath(target, parts, 0, value);
        }

        private static object SetPath(object owner, List<string> parts, int index, JsonNode? value)
        {
            string part = parts[index];
            bool last = index == parts.Count - 1;
            if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int position) && (owner as IList ?? (owner as ItemsControl)?.Items) is { } list)
            {
                if (position >= list.Count)
                {
                    throw new McpToolException($"index {position} is out of range ({list.Count} items)");
                }

                if (last)
                {
                    Type itemType = list.GetType().GetProperty("Item", [typeof(int)])?.PropertyType ?? typeof(object);
                    list[position] = ConvertTo(value, itemType);
                }
                else if (list[position] is { } item)
                {
                    object updated = SetPath(item, parts, index + 1, value);
                    if (item.GetType().IsValueType)
                    {
                        list[position] = updated;
                    }
                }

                return owner;
            }

            if (part.StartsWith('(') && part.EndsWith(')'))
            {
                DependencyProperty attached = AttachedProperty(part[1..^1]);
                if (owner is not DependencyObject element)
                {
                    throw new McpToolException($"{owner.GetType().Name} has no dependency properties");
                }

                if (!last)
                {
                    throw new McpToolException("an attached property is the last part of a path");
                }

                SetDependencyProperty(element, attached, value);
                return owner;
            }

            PropertyInfo? property = FindProperty(owner.GetType(), part);
            if (property is null && owner is DependencyObject dependencyObject && DependencyPropertyOf(dependencyObject.GetType(), part) is { } dp)
            {
                if (!last)
                {
                    throw new McpToolException($"{part} is a dependency property without a CLR property: it is the last part of a path");
                }

                SetDependencyProperty(dependencyObject, dp, value);
                return owner;
            }

            if (property is null)
            {
                throw new McpToolException($"{owner.GetType().Name} has no property '{part}'");
            }

            try
            {
                if (last)
                {
                    if (!property.CanWrite || property.SetMethod?.IsPublic != true)
                    {
                        throw new McpToolException($"{owner.GetType().Name}.{property.Name} cannot be set");
                    }

                    property.SetValue(owner, ConvertTo(value, property.PropertyType));
                    return owner;
                }

                object child = property.GetValue(owner) ?? throw new McpToolException($"{owner.GetType().Name}.{property.Name} is null");
                object changed = SetPath(child, parts, index + 1, value);
                if (child.GetType().IsValueType)
                {
                    if (!property.CanWrite)
                    {
                        throw new McpToolException($"{owner.GetType().Name}.{property.Name} cannot be set");
                    }

                    property.SetValue(owner, changed);
                }

                return owner;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                throw new McpToolException($"{owner.GetType().Name}.{property.Name}: {inner.GetType().Name}: {inner.Message}");
            }
        }

        private static void SetDependencyProperty(DependencyObject owner, DependencyProperty property, JsonNode? value)
        {
            if (property.ReadOnly)
            {
                throw new McpToolException($"{property.OwnerType.Name}.{property.Name} is read-only");
            }

            owner.SetValue(property, ConvertTo(value, property.PropertyType));
        }

        /// <summary>
        /// Converts a JSON value to <paramref name="type"/>: text through the type's TypeConverter with the invariant
        /// culture ("Red", "10,20", "Bold"), numbers and booleans directly, an object to a structure by its properties
        /// ({"Left": 1, "Top": 2}).
        /// </summary>
        internal static object? ConvertTo(JsonNode? value, Type type)
        {
            Type target = Nullable.GetUnderlyingType(type) ?? type;
            if (value is null)
            {
                return type.IsValueType && Nullable.GetUnderlyingType(type) is null ? throw new McpToolException($"{type.Name} cannot be null") : null;
            }

            try
            {
                switch (value)
                {
                    case JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String:
                        return ConvertText(scalar.GetValue<string>(), target);
                    case JsonValue scalar when scalar.GetValueKind() is JsonValueKind.True or JsonValueKind.False:
                    {
                        bool flag = scalar.GetValueKind() == JsonValueKind.True;
                        return target == typeof(string) ? flag.ToString(CultureInfo.InvariantCulture)
                            : target == typeof(object) ? flag
                            : Convert.ChangeType(flag, target, CultureInfo.InvariantCulture);
                    }

                    case JsonValue scalar when scalar.GetValueKind() == JsonValueKind.Number:
                    {
                        double number = McpWire.Number(scalar);
                        if (target.IsEnum)
                        {
                            return Enum.ToObject(target, (long)number);
                        }

                        if (target == typeof(object))
                        {
                            return number == Math.Floor(number) && Math.Abs(number) < int.MaxValue ? (object)(int)number : number;
                        }

                        return target == typeof(string)
                            ? scalar.ToJsonString()
                            : Convert.ChangeType(number, target, CultureInfo.InvariantCulture);
                    }

                    case JsonObject structure when !target.IsPrimitive && target != typeof(string):
                    {
                        object instance = Activator.CreateInstance(target) ?? throw new McpToolException($"{target.Name} cannot be created");
                        foreach ((string key, JsonNode? member) in structure)
                        {
                            PropertyInfo property = FindProperty(target, key) ?? throw new McpToolException($"{target.Name} has no property '{key}'");
                            property.SetValue(instance, ConvertTo(member, property.PropertyType));
                        }

                        return instance;
                    }

                    case JsonArray array when target.IsArray:
                    {
                        Type element = target.GetElementType()!;
                        var result = Array.CreateInstance(element, array.Count);
                        for (int i = 0; i < array.Count; i++)
                        {
                            result.SetValue(ConvertTo(array[i], element), i);
                        }

                        return result;
                    }

                    default:
                        return ConvertText(value.ToJsonString(), target);
                }
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException or NotSupportedException or MissingMethodException)
            {
                throw new McpToolException($"'{Shorten(value.ToJsonString(), 80)}' is not a {target.Name}: {ex.Message}");
            }
        }

        private static object? ConvertText(string text, Type type)
        {
            if (type == typeof(string) || type == typeof(object))
            {
                return text;
            }

            if (type.IsEnum)
            {
                // "Bold, Italic" or "Bold|Italic".
                return Enum.Parse(type, text.Replace('|', ','), ignoreCase: true);
            }

            if (type == typeof(bool))
            {
                return text.Trim().ToLowerInvariant() is "true" or "1" or "yes";
            }

            TypeConverter converter = TypeDescriptor.GetConverter(type);
            if (converter.CanConvertFrom(typeof(string)))
            {
                return converter.ConvertFromInvariantString(text);
            }

            return Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
        }

        /// <summary>A value as text, as scripts compare it: Convert.ToString with the invariant culture (a brush: #AARRGGBB).</summary>
        internal static string Text(object? value) => value switch
        {
            null => "",
            string text => text,
            bool flag => flag ? "True" : "False",
            IFormattable formattable when value is not Enum => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };

        /// <summary>
        /// A value as JSON: null, booleans, numbers and strings as they are, an enum by name, a list by its count (and
        /// its first items), an element by its description, anything else as its text (TypeConverter, invariant culture).
        /// </summary>
        internal static JsonNode? ToJson(object? value, int depth = 0)
        {
            switch (value)
            {
                case null:
                    return null;
                case string text:
                    return Shorten(text, 4000);
                case bool flag:
                    return flag;
                case Enum:
                    return value.ToString();
                case byte or sbyte or short or ushort or int or uint or long or ulong:
                    return JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                case float or double or decimal:
                {
                    double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    return double.IsFinite(number) ? JsonValue.Create(number) : number.ToString(CultureInfo.InvariantCulture);
                }

                case DependencyObject and (Visual or FrameworkContentElement or System.Windows.Media.Media3D.Visual3D):
                    return Describe(value);
                case Point point:
                    return new JsonObject { ["x"] = Round(point.X), ["y"] = Round(point.Y) };
                case Size size when !size.IsEmpty:
                    return new JsonObject { ["width"] = Round(size.Width), ["height"] = Round(size.Height) };
                case Rect rect when !rect.IsEmpty:
                    return Bounds(rect);
                case IList list when depth == 0:
                {
                    var items = new JsonArray();
                    for (int i = 0; i < Math.Min(list.Count, 20); i++)
                    {
                        items.Add(ToJson(list[i], depth + 1));
                    }

                    return new JsonObject { ["count"] = list.Count, ["items"] = items };
                }
            }

            try
            {
                TypeConverter converter = TypeDescriptor.GetConverter(value.GetType());
                if (converter.CanConvertTo(typeof(string)) && converter.GetType() != typeof(TypeConverter))
                {
                    return converter.ConvertToInvariantString(value);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }

            return Text(value);
        }

        /// <summary>The public properties of an object, with their values (getters that fail are reported, not thrown).</summary>
        internal static JsonArray ListProperties(object target)
        {
            var properties = new JsonArray();
            foreach (PropertyInfo property in target.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod?.IsPublic == true)
                .GroupBy(p => p.Name).Select(g => g.First())
                .OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var entry = new JsonObject
                {
                    ["name"] = property.Name,
                    ["type"] = property.PropertyType.Name,
                    ["writable"] = property.CanWrite && property.SetMethod?.IsPublic == true,
                };
                if (target is DependencyObject element && DependencyProperty.FromName(property.Name, element.GetType()) is { } dp)
                {
                    entry["dependency"] = true;
                    if (DependencyPropertyHelper.GetValueSource(element, dp).BaseValueSource is var source and not BaseValueSource.Default)
                    {
                        entry["source"] = source.ToString();
                    }
                }

                if (property.GetCustomAttribute<ObsoleteAttribute>() is not null)
                {
                    entry["obsolete"] = true;
                }

                try
                {
                    entry["value"] = ToJson(property.GetValue(target));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    entry["error"] = (ex is TargetInvocationException { InnerException: { } inner } ? inner : ex).GetType().Name;
                }

                properties.Add(entry);
            }

            return properties;
        }

        // ---------------------------------------------------------------------------------------------------------
        // Actions
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>The automation peer of an element (null for elements without one).</summary>
        internal static AutomationPeer? PeerOf(DependencyObject target) => target switch
        {
            UIElement element => UIElementAutomationPeer.CreatePeerForElement(element),
            ContentElement content => ContentElementAutomationPeer.CreatePeerForElement(content),
            _ => null,
        };

        internal static T Pattern<T>(DependencyObject target, PatternInterface pattern, string action)
            where T : class
            => PeerOf(target)?.GetPattern(pattern) as T
                ?? throw new McpToolException($"{target.GetType().Name} has no {pattern} pattern: '{action}' cannot be done on it");

        internal static string? ItemText(ItemsControl items, int index) => PlatformAutomation.ItemText(items, index);

        /// <summary>"File > Export > PDF": opens the menu items of a window's Menu (or an open context menu) by their headers and clicks the last.</summary>
        internal static void Menu(string path)
        {
            string[] parts = [.. path.Split('>').Select(p => p.Trim()).Where(p => p.Length > 0)];
            if (parts.Length == 0)
            {
                throw new McpToolException("no menu was named");
            }

            ItemsControl? items = null;
            foreach (Visual root in Roots())
            {
                foreach (DependencyObject candidate in DescendantsAndSelf(root))
                {
                    if (candidate is MenuBase menu && menu.IsVisible && MenuItems(menu).Any(i => Plain(TextOf(i)) == Plain(parts[0])))
                    {
                        items = menu;
                        break;
                    }
                }

                if (items is not null)
                {
                    break;
                }
            }

            if (items is null)
            {
                throw new McpToolException($"no menu '{parts[0]}' ({Titles()})");
            }

            for (int i = 0; i < parts.Length; i++)
            {
                MenuItem item = MenuItems(items).FirstOrDefault(c => Plain(TextOf(c)) == Plain(parts[i]))
                    ?? throw new McpToolException($"no menu item '{parts[i]}' (there are: {string.Join(", ", MenuItems(items).Select(c => Plain(TextOf(c))))})");
                bool submenu = item.HasItems;
                if (i == parts.Length - 1 && !submenu)
                {
                    if (!item.IsEnabled)
                    {
                        throw new McpToolException($"the menu item '{parts[i]}' is disabled");
                    }

                    Pattern<IInvokeProvider>(item, PatternInterface.Invoke, "menu").Invoke();
                    return;
                }

                if (!submenu)
                {
                    throw new McpToolException($"the menu item '{parts[i]}' has no submenu");
                }

                item.IsSubmenuOpen = true;
                item.UpdateLayout();
                items = item;
            }
        }

        private static IEnumerable<MenuItem> MenuItems(ItemsControl items)
        {
            for (int i = 0; i < items.Items.Count; i++)
            {
                if ((items.Items[i] as MenuItem ?? items.ItemContainerGenerator.ContainerFromIndex(i) as MenuItem) is { } item && item.Visibility == Visibility.Visible)
                {
                    yield return item;
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Pictures
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>A picture: premultiplied BGRA, 4 bytes per pixel, rows without padding.</summary>
        internal sealed record Picture(byte[] Pixels, int Width, int Height);

        private const uint Desktop = 0xFF3A6EA5;

        /// <summary>
        /// A picture of every shown window and popup (not tooltips) composed from the frames WPF NT rendered, where they
        /// are on the screen, on a plain background: on every backend, with or without a display. Device pixels.
        /// </summary>
        internal static Picture CaptureWindows(out int count)
        {
            var frames = new List<(Picture Frame, global::WpfNt.Platform.Windowing.PixelPoint At)>();
            foreach (PlatformPresentationSource source in Sources())
            {
                if (source.RootVisual is Visual root && WindowKind(root) != "tooltip"
                    && PlatformFrameCapture.TryCapture(source, out byte[] pixels, out int width, out int height))
                {
                    frames.Add((new Picture(pixels, width, height), source.Window.ScreenPosition));
                }
            }

            count = frames.Count;
            if (frames.Count == 0)
            {
                throw new McpToolException("no window has presented anything yet");
            }

            int left = frames.Min(f => f.At.X) - 12, top = frames.Min(f => f.At.Y) - 12;
            int right = frames.Max(f => f.At.X + f.Frame.Width) + 12, bottom = frames.Max(f => f.At.Y + f.Frame.Height) + 12;
            int canvasWidth = right - left, canvasHeight = bottom - top;
            byte[] canvas = new byte[canvasWidth * canvasHeight * 4];
            Span<uint> fill = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(canvas.AsSpan());
            fill.Fill(Desktop);
            foreach ((Picture frame, global::WpfNt.Platform.Windowing.PixelPoint at) in frames)
            {
                // A thin outline stands for the window's frame (a window manager's, absent headless): a white dialog
                // over a white window stays visible.
                Outline(fill, canvasWidth, canvasHeight, at.X - left - 1, at.Y - top - 1, frame.Width + 2, frame.Height + 2);
                Blend(frame, canvas, canvasWidth, canvasHeight, at.X - left, at.Y - top);
            }

            return new Picture(canvas, canvasWidth, canvasHeight);
        }

        private const uint Frame = 0xFF6E7681;

        private static void Outline(Span<uint> canvas, int canvasWidth, int canvasHeight, int x, int y, int width, int height)
        {
            for (int i = 0; i < width; i++)
            {
                Put(canvas, canvasWidth, canvasHeight, x + i, y);
                Put(canvas, canvasWidth, canvasHeight, x + i, y + height - 1);
            }

            for (int i = 0; i < height; i++)
            {
                Put(canvas, canvasWidth, canvasHeight, x, y + i);
                Put(canvas, canvasWidth, canvasHeight, x + width - 1, y + i);
            }

            static void Put(Span<uint> canvas, int w, int h, int px, int py)
            {
                if (px >= 0 && py >= 0 && px < w && py < h)
                {
                    canvas[(py * w) + px] = Frame;
                }
            }
        }

        /// <summary>Draws a premultiplied frame over the canvas at (x, y).</summary>
        private static void Blend(Picture frame, byte[] canvas, int canvasWidth, int canvasHeight, int x, int y)
        {
            for (int row = 0; row < frame.Height; row++)
            {
                int cy = y + row;
                if (cy < 0 || cy >= canvasHeight)
                {
                    continue;
                }

                for (int column = 0; column < frame.Width; column++)
                {
                    int cx = x + column;
                    if (cx < 0 || cx >= canvasWidth)
                    {
                        continue;
                    }

                    int s = ((row * frame.Width) + column) * 4, d = ((cy * canvasWidth) + cx) * 4;
                    int alpha = frame.Pixels[s + 3];
                    if (alpha == 255)
                    {
                        Buffer.BlockCopy(frame.Pixels, s, canvas, d, 4);
                        continue;
                    }

                    for (int c = 0; c < 4; c++)
                    {
                        canvas[d + c] = (byte)Math.Min(255, frame.Pixels[s + c] + (canvas[d + c] * (255 - alpha) / 255));
                    }
                }
            }
        }

        /// <summary>The frame of one window, or the part of it an element covers. Device pixels.</summary>
        internal static Picture CaptureTarget(DependencyObject target)
        {
            if (ClientBounds(target, out PlatformPresentationSource? source) is not Rect bounds || source is null)
            {
                throw new McpToolException($"{target.GetType().Name} is not in a window that is shown");
            }

            if (!PlatformFrameCapture.TryCapture(source, out byte[] pixels, out int width, out int height))
            {
                throw new McpToolException("the window has not presented anything yet");
            }

            if (target == source.RootVisual)
            {
                return new Picture(pixels, width, height);
            }

            double scale = ScaleOf(source);
            int x0 = Math.Clamp((int)Math.Floor(bounds.X * scale), 0, width), y0 = Math.Clamp((int)Math.Floor(bounds.Y * scale), 0, height);
            int x1 = Math.Clamp((int)Math.Ceiling(bounds.Right * scale), 0, width), y1 = Math.Clamp((int)Math.Ceiling(bounds.Bottom * scale), 0, height);
            if (x1 <= x0 || y1 <= y0)
            {
                throw new McpToolException("the element is outside its window (or has no size)");
            }

            int w = x1 - x0, h = y1 - y0;
            byte[] crop = new byte[w * h * 4];
            for (int row = 0; row < h; row++)
            {
                Buffer.BlockCopy(pixels, (((y0 + row) * width) + x0) * 4, crop, row * w * 4, w * 4);
            }

            return new Picture(crop, w, h);
        }

        /// <summary>What the display shows over the shown windows (where the backend reads the screen back), or null.</summary>
        internal static Picture? CaptureScreen()
        {
            if (global::WpfNt.Platform.PlatformServices.Current is not global::WpfNt.Platform.IPlatformScreenCapture capture)
            {
                return null;
            }

            List<PlatformPresentationSource> sources = [.. Sources().Where(s => !s.IsPopup)];
            if (sources.Count == 0)
            {
                return null;
            }

            int left = sources.Min(s => s.Window.ScreenPosition.X), top = sources.Min(s => s.Window.ScreenPosition.Y);
            int right = sources.Max(s => s.Window.ScreenPosition.X + s.Window.ClientSize.Width), bottom = sources.Max(s => s.Window.ScreenPosition.Y + s.Window.ClientSize.Height);
            var area = new global::WpfNt.Platform.PixelRect(Math.Max(0, left), Math.Max(0, top), right - Math.Max(0, left), bottom - Math.Max(0, top));
            try
            {
                return capture.TryCaptureScreen(area, out byte[]? pixels) && pixels is not null ? new Picture(pixels, area.Width, area.Height) : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        }

        /// <summary>Scales a picture down (an average of the pixels each covers) to at most <paramref name="maxSize"/> pixels wide or high.</summary>
        internal static Picture Fit(Picture picture, int maxSize)
        {
            if (maxSize <= 0 || (picture.Width <= maxSize && picture.Height <= maxSize))
            {
                return picture;
            }

            double ratio = Math.Min((double)maxSize / picture.Width, (double)maxSize / picture.Height);
            int width = Math.Max(1, (int)(picture.Width * ratio)), height = Math.Max(1, (int)(picture.Height * ratio));
            byte[] result = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                int sy0 = y * picture.Height / height, sy1 = Math.Max(sy0 + 1, (y + 1) * picture.Height / height);
                for (int x = 0; x < width; x++)
                {
                    int sx0 = x * picture.Width / width, sx1 = Math.Max(sx0 + 1, (x + 1) * picture.Width / width);
                    int b = 0, g = 0, r = 0, a = 0, n = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            int s = ((sy * picture.Width) + sx) * 4;
                            b += picture.Pixels[s];
                            g += picture.Pixels[s + 1];
                            r += picture.Pixels[s + 2];
                            a += picture.Pixels[s + 3];
                            n++;
                        }
                    }

                    int d = ((y * width) + x) * 4;
                    result[d] = (byte)(b / n);
                    result[d + 1] = (byte)(g / n);
                    result[d + 2] = (byte)(r / n);
                    result[d + 3] = (byte)(a / n);
                }
            }

            return new Picture(result, width, height);
        }

        /// <summary>The PNG file of a picture (WPF NT's encoder).</summary>
        internal static byte[] Png(Picture picture)
        {
            BitmapSource bitmap = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Pbgra32, null, picture.Pixels, picture.Width * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
    }
}
