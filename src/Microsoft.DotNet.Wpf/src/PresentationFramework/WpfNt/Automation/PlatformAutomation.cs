// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MS.Internal.WpfNt.Hosting;

namespace MS.Internal.WpfNt.Automation
{
    /// <summary>
    /// An action or a data request of automation that cannot be done (a row out of range, an unknown item): its message
    /// says why. The MCP agent reports it as the tool's error, not as an exception of the application.
    /// </summary>
    internal sealed class AutomationException(string message) : InvalidOperationException(message);

    /// <summary>
    /// What automation shares (docs/MCP.md): the shown windows and popups, elements' bounds and texts, and what the
    /// controls' own <see cref="IAutomationActions"/> and <see cref="IAutomationData"/> (WpfNt/Automation/*.Automation.cs)
    /// use: arguments, items by index or text, tree items by path, real clicks on an item, pages of rows. The MCP agent and
    /// the script engine use it too. On the UI thread.
    /// </summary>
    internal static class PlatformAutomation
    {
        /// <summary>The length a cell's text is shortened to in a page of data.</summary>
        internal const int CellLength = 200;

        /// <summary>The shown platform sources of the UI thread (windows and popups), bottom first: the last is on top.</summary>
        internal static List<PlatformPresentationSource> Sources()
            => [.. PlatformFrameCapture.ShownSources().Where(s => !s.IsDisposed && s.Window is not null && s.RootVisual is not null && s.CheckAccess())];

        /// <summary>The roots of the shown windows and popups, the one on top first (a dialog, an open menu).</summary>
        internal static List<Visual> Roots()
        {
            List<PlatformPresentationSource> sources = Sources();
            var roots = new List<Visual>();
            // Popups are above the windows.
            foreach (bool popups in new[] { true, false })
            {
                for (int i = sources.Count - 1; i >= 0; i--)
                {
                    if (sources[i].IsPopup == popups && sources[i].RootVisual is { } root)
                    {
                        roots.Add(root);
                    }
                }
            }

            return roots;
        }

        /// <summary>The application's windows, shown or not, the most recently shown first.</summary>
        internal static List<Window> Windows()
        {
            var windows = new List<Window>();
            foreach (Visual root in Roots())
            {
                if (root is Window window && !windows.Contains(window))
                {
                    windows.Add(window);
                }
            }

            if (Application.Current is { } application && application.CheckAccess())
            {
                foreach (Window window in application.Windows)
                {
                    if (!windows.Contains(window))
                    {
                        windows.Add(window);
                    }
                }
            }

            return windows;
        }

        internal static List<Window> ShownWindows() => [.. Windows().Where(w => w.IsVisible)];

        internal static Window? FirstShownWindow() => ShownWindows().LastOrDefault();

        internal static string Titles()
        {
            List<Window> shown = ShownWindows();
            return shown.Count == 0 ? "no window is shown" : "shown: " + string.Join(", ", shown.Select(w => $"{(string.IsNullOrEmpty(w.Name) ? w.GetType().Name : w.Name)} \"{w.Title}\""));
        }

        /// <summary>The modal window shown last (a dialog, a message box), if any.</summary>
        internal static Window? ModalWindow() => ShownWindows().FirstOrDefault(w => w.IsShowingAsDialog);

        /// <summary>A shown window by its Name, its class name, or a part of its title.</summary>
        internal static Window? FindWindow(string spec)
        {
            List<Window> shown = ShownWindows();
            return shown.FirstOrDefault(w => IsWindowNamed(w, spec)) ?? shown.FirstOrDefault(w => (w.Title ?? "").Contains(spec, StringComparison.Ordinal));
        }

        internal static bool IsWindowNamed(Window window, string spec)
            => string.Equals(window.Name, spec, StringComparison.OrdinalIgnoreCase) || window.GetType().Name == spec || window.GetType().FullName == spec;

        /// <summary>The kind of a window or popup root: window, dialog, menu, dropdown, tooltip, popup.</summary>
        internal static string WindowKind(Visual root)
        {
            if (root is Window window)
            {
                return window.IsShowingAsDialog ? "dialog" : "window";
            }

            object? content = (root as PopupRoot)?.Child;
            return content switch
            {
                ContextMenu => "menu",
                ToolTip => "tooltip",
                _ when root is FrameworkElement { Parent: Popup { TemplatedParent: MenuItem } } => "menu",
                _ when root is FrameworkElement { Parent: Popup { TemplatedParent: ComboBox } } => "dropdown",
                _ => "popup",
            };
        }

        /// <summary>The platform source an element is shown in, or null.</summary>
        internal static PlatformPresentationSource? SourceOf(DependencyObject element)
            => element is Visual visual && PresentationSource.FromVisual(visual) is PlatformPresentationSource { IsDisposed: false } source ? source : null;

        /// <summary>Whether an element is on screen: visible itself and in every parent, in a window that is shown.</summary>
        internal static bool IsShown(DependencyObject target) => target switch
        {
            UIElement element => element.IsVisible && SourceOf(element) is not null,
            ContentElement content => LogicalTreeHelper.GetParent(content) is UIElement parent && IsShown(parent),
            _ => false,
        };

        /// <summary>The scale (device pixels per logical unit) of the window an element is in.</summary>
        internal static double ScaleOf(PlatformPresentationSource source) => source.Window?.Scale is double scale && scale > 0 ? scale : 1;

        /// <summary>The bounds of an element in its window's client area (logical units), or null when it is not shown.</summary>
        internal static Rect? ClientBounds(DependencyObject target, out PlatformPresentationSource? source)
        {
            source = SourceOf(target);
            if (source?.RootVisual is not Visual root || target is not Visual visual)
            {
                return null;
            }

            try
            {
                if (visual == root)
                {
                    return new Rect(source.ClientSize);
                }

                Size size = visual is UIElement element ? element.RenderSize : default;
                return visual.TransformToAncestor(root).TransformBounds(new Rect(size));
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>A name without the access key's underscore and a trailing '.', ':' or space ("_Save as..." is "Save as").</summary>
        internal static string Plain(string? text) => (text ?? "").Replace("__", "\u0001", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace('\u0001', '_').TrimEnd('.', ' ', ':', '…');

        /// <summary>The text an element shows: a window's title, Text, a text Content or Header.</summary>
        internal static string? TextOf(object? target) => target switch
        {
            null => null,
            Window window => window.Title,
            TextBox box => box.Text,
            PasswordBox => null,
            TextBlock block => block.Text,
            AccessText access => Displayed(access.Text),
            ComboBox { IsEditable: true } combo => combo.Text,
            HeaderedItemsControl { Header: { } header } => TextOfContent(header, accessKeys: true),
            HeaderedContentControl { Header: { } header } => TextOfContent(header, accessKeys: true),
            ContentControl { Content: { } content } => TextOfContent(content, accessKeys: true),
            ContentPresenter { Content: string text } => text,
            _ => null,
        };

        private static string? TextOfContent(object content, bool accessKeys = false) => content switch
        {
            string text => accessKeys ? Displayed(text) : text,
            TextBlock block => block.Text,
            AccessText access => Displayed(access.Text),
            Panel panel => panel.Children.OfType<object>().Select(c => TextOfContent(c)).FirstOrDefault(t => !string.IsNullOrEmpty(t)),
            DependencyObject => null,
            _ => Convert.ToString(content, CultureInfo.InvariantCulture),
        };

        /// <summary>The text an access key text shows: "_Save" is "Save" (the first single underscore marks the key), "__" is "_".</summary>
        internal static string Displayed(string text)
        {
            int marker = -1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '_')
                {
                    if (i + 1 < text.Length && text[i + 1] == '_')
                    {
                        i++;
                        continue;
                    }

                    marker = i;
                    break;
                }
            }

            string shown = marker < 0 ? text : text.Remove(marker, 1);
            return shown.Replace("__", "_", StringComparison.Ordinal);
        }

        /// <summary>The index of the item whose text (its container's, its display member, or its own) is <paramref name="what"/>.</summary>
        internal static int IndexOfText(ItemsControl items, string what)
        {
            string plain = Plain(what);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < items.Items.Count; i++)
                {
                    string? text = ItemText(items, i);
                    if (pass == 0 ? text == what : Plain(text) == plain)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        internal static string? ItemText(ItemsControl items, int index)
        {
            object item = items.Items[index];
            if (items.ItemContainerGenerator.ContainerFromIndex(index) is { } container && TextOf(container) is { Length: > 0 } shown)
            {
                return shown;
            }

            if (TextOf(item) is { Length: > 0 } own)
            {
                return own;
            }

            if (!string.IsNullOrEmpty(items.DisplayMemberPath))
            {
                try
                {
                    return Text(PathValue(item, items.DisplayMemberPath));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Not a path of this item.
                }
            }

            return item is DependencyObject ? null : Text(item);
        }

        /// <summary>A tree item by the path of child indexes from the roots (2/0/1), or by its text (or a path of texts).</summary>
        internal static TreeViewItem FindTreeItem(TreeView tree, string what)
        {
            ItemsControl parent = tree;
            TreeViewItem? item = null;
            foreach (string part in what.Split('/'))
            {
                if (item is not null)
                {
                    item.IsExpanded = true;
                    item.UpdateLayout();
                }

                int at = int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : IndexOfText(parent, part);
                if (at < 0 || at >= parent.Items.Count)
                {
                    throw new AutomationException($"the tree has no item '{part}' ({parent.Items.Count} items at that level)");
                }

                if (parent.ItemContainerGenerator.ContainerFromIndex(at) is not TreeViewItem container)
                {
                    parent.UpdateLayout();
                    container = parent.ItemContainerGenerator.ContainerFromIndex(at) as TreeViewItem
                        ?? throw new AutomationException($"the tree item '{part}' has no container (is the tree shown?)");
                }

                item = container;
                parent = container;
            }

            return item ?? throw new AutomationException("no item was named");
        }


        internal static IEnumerable<DependencyObject> DescendantsAndSelf(DependencyObject root)
        {
            yield return root;
            foreach (DependencyObject descendant in Descendants(root))
            {
                yield return descendant;
            }
        }

        /// <summary>
        /// The elements below <paramref name="root"/>, depth first, each once: the logical children (content that is not
        /// shown, such as the pages of a TabControl that are not selected) and the visual children (templates, item
        /// containers).
        /// </summary>
        internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            var seen = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance) { root };
            var stack = new Stack<IEnumerator<DependencyObject>>();
            stack.Push(AllChildren(root).GetEnumerator());
            while (stack.Count > 0)
            {
                IEnumerator<DependencyObject> children = stack.Peek();
                if (!children.MoveNext())
                {
                    stack.Pop();
                    continue;
                }

                DependencyObject child = children.Current;
                if (seen.Add(child))
                {
                    yield return child;
                    stack.Push(AllChildren(child).GetEnumerator());
                }
            }
        }

        private static IEnumerable<DependencyObject> AllChildren(DependencyObject node)
        {
            foreach (DependencyObject child in Children(node, visual: false))
            {
                yield return child;
            }

            foreach (DependencyObject child in Children(node, visual: true))
            {
                yield return child;
            }
        }

        /// <summary>
        /// The direct children: in the visual tree (<paramref name="visual"/>), or in the logical tree, where an items
        /// control's data items are shown by their containers.
        /// </summary>
        internal static IEnumerable<DependencyObject> Children(DependencyObject node, bool visual)
        {
            if (visual)
            {
                if (node is Visual or System.Windows.Media.Media3D.Visual3D)
                {
                    int count;
                    try
                    {
                        count = VisualTreeHelper.GetChildrenCount(node);
                    }
                    catch (InvalidOperationException)
                    {
                        yield break;
                    }

                    for (int i = 0; i < count; i++)
                    {
                        yield return VisualTreeHelper.GetChild(node, i);
                    }
                }

                // A popup's content is in another tree (its window): the shown popup's root is a root of its own.
                yield break;
            }

            if (node is ItemsControl items)
            {
                foreach (object item in items.Items)
                {
                    if (item is DependencyObject element && (item is not UIElement || LogicalTreeHelper.GetParent(element) == items))
                    {
                        yield return element;
                    }
                    else if (items.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject container)
                    {
                        yield return container;
                    }
                }

                // Its own logical children besides the items (a header).
                foreach (object child in LogicalTreeHelper.GetChildren(items))
                {
                    if (child is DependencyObject element && !items.Items.Contains(child))
                    {
                        yield return element;
                    }
                }

                yield break;
            }

            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                if (child is DependencyObject element)
                {
                    yield return element;
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Values
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>A value as text with the invariant culture.</summary>
        internal static string Text(object? value) => value switch
        {
            null => "",
            string text => text,
            bool flag => flag ? "True" : "False",
            IFormattable formattable when value is not Enum => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };

        /// <summary>A dotted property path of an object (Customer.Name), public properties only.</summary>
        internal static object? PathValue(object? value, string path)
        {
            foreach (string part in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (value is null)
                {
                    return null;
                }

                PropertyInfo property = value.GetType().GetProperty(part, BindingFlags.Instance | BindingFlags.Public)
                    ?? throw new AutomationException($"{value.GetType().Name} has no property '{part}'");
                value = property.GetValue(value);
            }

            return value;
        }

        internal static string? Shorten(string? text, int length = CellLength) => text is null ? null : text.Length > length ? text[..length] + "..." : text;

        // ---------------------------------------------------------------------------------------------------------
        // Arguments
        // ---------------------------------------------------------------------------------------------------------

        internal static AutomationActionParameter Parameter(string name, Type type, string description, bool required = true) => new(name, type, description, required);

        internal static object Required(IReadOnlyDictionary<string, object?> arguments, string name)
            => arguments.TryGetValue(name, out object? value) && value is not null ? value : throw new AutomationException($"the argument '{name}' is needed");

        internal static string RequiredText(IReadOnlyDictionary<string, object?> arguments, string name) => Text(Required(arguments, name));

        internal static string? TextArgument(IReadOnlyDictionary<string, object?> arguments, string name)
            => arguments.TryGetValue(name, out object? value) && value is not null ? Text(value) : null;

        internal static int Int(IReadOnlyDictionary<string, object?> arguments, string name) => Required(arguments, name) switch
        {
            int i => i,
            string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) => parsed,
            IConvertible c => c.ToInt32(CultureInfo.InvariantCulture),
            var other => throw new AutomationException($"the argument '{name}' must be a number, not '{other}'"),
        };

        internal static bool Bool(IReadOnlyDictionary<string, object?> arguments, string name, bool fallback)
            => arguments.TryGetValue(name, out object? value) && value is not null
                ? value is bool b ? b : Text(value).ToLowerInvariant() is "true" or "1" or "yes" or "checked"
                : fallback;

        /// <summary>A list argument: an array, or one value.</summary>
        internal static List<object> List(IReadOnlyDictionary<string, object?> arguments, string name) => Required(arguments, name) switch
        {
            string one => [one],
            IEnumerable many => [.. many.Cast<object?>().Where(o => o is not null).Select(o => o!)],
            var one => [one],
        };

        // ---------------------------------------------------------------------------------------------------------
        // Items, clicks, typing
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>An item of an items control by index (a number) or by its text as displayed.</summary>
        internal static int ItemIndex(ItemsControl items, object item)
        {
            int count = items.Items.Count;
            if (item is int or long or short or double or float or decimal)
            {
                int index = Convert.ToInt32(item, CultureInfo.InvariantCulture);
                return index >= 0 && index < count ? index : throw new AutomationException($"index {index} is out of range ({count} items)");
            }

            string wanted = Text(item);
            int found = IndexOfText(items, wanted);
            if (found >= 0)
            {
                return found;
            }

            if (int.TryParse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= 0 && parsed < count)
            {
                return parsed;
            }

            throw new AutomationException($"no item '{wanted}' ({count} items)");
        }

        /// <summary>The container of an item, generated (scrolled into view, laid out) when it is not yet.</summary>
        internal static FrameworkElement Container(ItemsControl items, int index)
        {
            if (items.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
            {
                return container;
            }

            object item = items.Items[index];
            switch (items)
            {
                case ListBox list:
                    list.ScrollIntoView(item);
                    break;
                case DataGrid grid:
                    grid.ScrollIntoView(item);
                    break;
                case ComboBox combo when !combo.IsDropDownOpen:
                    combo.IsDropDownOpen = true;
                    break;
            }

            items.UpdateLayout();
            return items.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement
                ?? throw new AutomationException($"the item {index} has no container (is {items.GetType().Name} shown?)");
        }

        /// <summary>A real click (or double click) in the middle of an element, after scrolling it into view.</summary>
        internal static Dictionary<string, object?> Click(FrameworkElement element, bool twice)
        {
            element.BringIntoView();
            element.UpdateLayout();
            if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            {
                throw new AutomationException("the item is not on screen (scrolled away, collapsed, or its container is too small)");
            }

            PlatformAutomationInput.WindowPoint point = PlatformAutomationInput.At(element);
            if (twice)
            {
                PlatformAutomationInput.DoubleClick(point);
            }
            else
            {
                PlatformAutomationInput.Click(point);
            }

            return new Dictionary<string, object?> { ["clicked"] = Describe(element) };
        }

        /// <summary>
        /// A real click (or double click) at the centre of <paramref name="area"/>, a rectangle in <paramref name="element"/>'s
        /// own coordinates: an item a control draws itself (a card, a bar, a segment, a day), after scrolling it into view.
        /// </summary>
        internal static Dictionary<string, object?> ClickAt(FrameworkElement element, Rect area, bool twice = false, string? what = null)
        {
            element.BringIntoView(area);
            element.UpdateLayout();
            if (!element.IsVisible || area.Width <= 0 || area.Height <= 0)
            {
                throw new AutomationException($"{what ?? "the item"} is not on screen (scrolled away, collapsed, or empty)");
            }

            Point centre = new(area.X + area.Width / 2, area.Y + area.Height / 2);
            PlatformAutomationInput.WindowPoint point = PlatformAutomationInput.At(element, centre.X, centre.Y);
            if (twice)
            {
                PlatformAutomationInput.DoubleClick(point);
            }
            else
            {
                PlatformAutomationInput.Click(point);
            }

            return new Dictionary<string, object?>
            {
                ["clicked"] = what ?? Describe(element),
                ["at"] = new Dictionary<string, object?> { ["x"] = Math.Round(centre.X, 1), ["y"] = Math.Round(centre.Y, 1) },
            };
        }

        /// <summary>A real click (or double click) in the middle of any element (not scrolled: a part of a template).</summary>
        internal static Dictionary<string, object?> ClickElement(UIElement element, bool twice = false)
            => element is FrameworkElement framework ? Click(framework, twice) : throw new AutomationException($"{element.GetType().Name} cannot be clicked");

        /// <summary>The index of an item in a list by its index (a number) or its text (<paramref name="text"/> of each item).</summary>
        internal static int IndexIn<T>(IReadOnlyList<T> items, object what, Func<T, string?> text, string kind = "item")
        {
            if (what is int or long or double or decimal || what is string digits && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                int index = Convert.ToInt32(what, CultureInfo.InvariantCulture);
                return index >= 0 && index < items.Count ? index : throw new AutomationException($"the {kind} {index} is out of range (0..{items.Count - 1})");
            }

            string wanted = Plain(Text(what));
            for (int i = 0; i < items.Count; i++)
            {
                if (Plain(text(items[i])).Equals(wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (Plain(text(items[i])).Contains(wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            throw new AutomationException($"no {kind} '{Text(what)}' ({items.Count} {kind}s: {string.Join(", ", items.Take(10).Select(i => text(i)))}{(items.Count > 10 ? "..." : "")})");
        }

        /// <summary>A page of rows built by the control: <paramref name="row"/> gives the displayed texts, <paramref name="value"/> the values.</summary>
        internal static AutomationDataPage RowsPage<T>(IReadOnlyList<T> items, int offset, int limit, AutomationDataOptions options, string[] columns,
            Func<T, object?[]> row, Func<T, object?[]>? value = null, IReadOnlyDictionary<string, object?>? details = null)
        {
            int[] shown = [.. Enumerable.Range(0, columns.Length).Where(i => Wanted(options.Columns, columns[i], columns[i], i))];
            IEnumerable<T> page = items.Skip(Math.Max(0, offset)).Take(Math.Max(0, limit));
            return new AutomationDataPage([.. shown.Select(i => columns[i])],
                [.. page.Select(item => (IReadOnlyList<object?>)[.. shown.Select(i => Cell(row(item)[i]))])], items.Count)
            {
                Values = options.UnderlyingValues ? [.. page.Select(item => (IReadOnlyList<object?>)[.. shown.Select(i => (value ?? row)(item)[i])])] : null,
                Details = details,
            };
        }

        /// <summary>Focuses an element and types text into it, as keys.</summary>
        internal static void Type(UIElement element, string text)
        {
            if (!element.Focus())
            {
                throw new AutomationException($"{element.GetType().Name} cannot take the focus");
            }

            PlatformAutomationInput.Type(PlatformAutomationInput.ActiveSource(), text);
        }

        private static string Describe(FrameworkElement element) => TextOf(element) is { Length: > 0 } text ? text : element.GetType().Name;

        // ---------------------------------------------------------------------------------------------------------
        // Pages of data
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>Whether a column (by name, header text or index) is among those asked for.</summary>
        internal static bool Wanted(IReadOnlyList<string>? wanted, string? name, string? header, int index)
            => wanted is null || wanted.Any(w => w.Equals(name, StringComparison.OrdinalIgnoreCase) || Plain(w).Equals(Plain(header), StringComparison.OrdinalIgnoreCase)
                || w == index.ToString(CultureInfo.InvariantCulture));

        /// <summary>A cell as a page of data carries it: numbers and booleans as they are, other values as shortened text.</summary>
        internal static object? Cell(object? value) => value switch
        {
            null or DBNull => null,
            string text => Shorten(text),
            bool or byte or short or int or long or float or double or decimal => value,
            // A list in a cell (a sparkline's values, tags): its values, not its type's name.
            System.Collections.IEnumerable list => Shorten(string.Join(", ", list.Cast<object?>().Take(50).Select(v => Convert.ToString(v, CultureInfo.CurrentCulture)))),
            _ => Shorten(Convert.ToString(value, CultureInfo.CurrentCulture)),
        };

        /// <summary>
        /// A page of a list of objects (a published list, the list behind an items source): one column per browsable
        /// property, or one ("value") for simple values; the displayed texts (the properties' converters), and the values
        /// themselves on request.
        /// </summary>
        internal static AutomationDataPage ListPage(IList items, int offset, int limit, AutomationDataOptions options, string kind)
        {
            Type? itemType = items.Cast<object?>().FirstOrDefault(i => i is not null)?.GetType();
            bool simple = itemType is null || itemType.IsPrimitive || itemType == typeof(string) || itemType == typeof(decimal) || itemType == typeof(DateTime) || itemType.IsEnum;
            List<PropertyDescriptor> shown = simple
                ? []
                : [.. TypeDescriptor.GetProperties(itemType!).Cast<PropertyDescriptor>().Where(p => p.IsBrowsable).Select((p, i) => (p, i))
                    .Where(x => Wanted(options.Columns, x.p.Name, x.p.DisplayName, x.i)).Select(x => x.p)];
            string[] columns = simple ? ["value"] : [.. shown.Select(p => p.Name)];
            var rows = new List<IReadOnlyList<object?>>();
            var values = options.UnderlyingValues ? new List<IReadOnlyList<object?>>() : null;
            for (int i = Math.Max(0, offset); i < Math.Min(items.Count, offset + limit); i++)
            {
                object? item = items[i];
                if (simple)
                {
                    rows.Add([Cell(item)]);
                    values?.Add([Cell(item)]);
                    continue;
                }

                var row = new object?[shown.Count];
                var raw = values is null ? null : new object?[shown.Count];
                for (int c = 0; c < shown.Count; c++)
                {
                    object? value;
                    try
                    {
                        value = item is null ? null : shown[c].GetValue(item);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        value = "(" + ex.GetType().Name + ")";
                    }

                    row[c] = value is null or bool or string || value.GetType().IsPrimitive || value is decimal
                        ? Cell(value)
                        : Cell(shown[c].Converter?.ConvertToString(null, CultureInfo.CurrentCulture, value) ?? value);
                    if (raw is not null)
                    {
                        raw[c] = Cell(value);
                    }
                }

                rows.Add(row);
                values?.Add(raw!);
            }

            return new AutomationDataPage(columns, rows, items.Count)
            {
                Values = values,
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = kind,
                    ["columns"] = simple
                        ? new object[] { new Dictionary<string, object?> { ["name"] = "value", ["type"] = itemType?.Name } }
                        : shown.Select(p => (object)new Dictionary<string, object?> { ["name"] = p.Name, ["type"] = p.PropertyType.Name }).ToArray(),
                },
            };
        }
    }

    /// <summary>
    /// The actions of a kind of control, for its explicit <see cref="IAutomationActions"/> implementation: what each is
    /// called, does and takes, and how it runs. A derived kind's table adds to its base's (<see cref="With"/>).
    /// </summary>
    internal sealed class AutomationActionTable
    {
        internal sealed record Entry(AutomationActionInfo Info, Func<object, IReadOnlyDictionary<string, object?>, object?> Run);

        private readonly Entry[] _entries;

        internal AutomationActionTable(params Entry[] entries) => _entries = entries;

        /// <summary>An action of a control of type <typeparamref name="T"/>.</summary>
        internal static Entry Action<T>(string name, string description, AutomationActionParameter[] parameters, Func<T, IReadOnlyDictionary<string, object?>, object?> run)
            => new(new AutomationActionInfo(name, description, parameters), (target, arguments) => run((T)target, arguments));

        /// <summary>This table and more actions (those with the same name replace these).</summary>
        internal AutomationActionTable With(params Entry[] more)
            => new([.. _entries.Where(e => !more.Any(m => m.Info.Name == e.Info.Name)), .. more]);

        internal IEnumerable<AutomationActionInfo> Infos => _entries.Select(e => e.Info);

        internal object? Invoke(object target, string action, IReadOnlyDictionary<string, object?> arguments)
        {
            string name = action.Replace('-', '_');
            Entry entry = _entries.FirstOrDefault(e => e.Info.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new AutomationException($"{target.GetType().Name} has no action '{action}' ({string.Join(", ", _entries.Select(e => e.Info.Name))})");
            return entry.Run(target, arguments);
        }
    }
}
