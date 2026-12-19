// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern
{
    // WPF NT: what automation can do with a navigation shell and read from it (docs/MCP.md, "Actions", "Reading data"): an
    // explicit implementation, no new public members. The rows are its items: the menu, the footer, the settings item.
    // navigate is a real click on an item (the pane opened first when it is hidden: ItemInvoked, SelectionChanged, the
    // section shown); select only selects; back is a real click on the back button (BackRequested, then back in the
    // section or to the previous one); expand and collapse open and close the pane, as its toggle button does.
    public partial class NavigationShell : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_shellItem = PlatformAutomation.Parameter("item", typeof(object), "The item: its index among the rows, or its text.");

        private static readonly AutomationActionTable s_shellActions = new(
            AutomationActionTable.Action<NavigationShell>("navigate", "Goes to a section: a real click on its item, the pane opened first if needed (ItemInvoked, SelectionChanged).", [s_shellItem],
                (s, a) => s.AutomationNavigate(PlatformAutomation.Required(a, "item"))),
            AutomationActionTable.Action<NavigationShell>("select", "Selects an item without the click (SelectionChanged, the section shown; no ItemInvoked).", [s_shellItem], (s, a) =>
            {
                (NavigationShellItem container, _, _) = s.AutomationEntry(PlatformAutomation.Required(a, "item"));
                s.Select(container);
                return s.AutomationState();
            }),
            AutomationActionTable.Action<NavigationShell>("back", "A real click on the back button (BackRequested, then back in the section, then to the previous section).", [], (s, _) =>
            {
                s.UpdateLayout();
                if (!s.CanGoBack)
                {
                    throw new AutomationException("there is nowhere to go back to (CanGoBack is false)");
                }

                NavigationIconButton? button = s._back.IsVisible ? s._back : s._backInHeader.IsVisible ? s._backInHeader : null;
                if (button is null)
                {
                    // The back button is hidden (IsBackButtonVisible Collapsed): BrowseBack and the system's Back still go back.
                    s.GoBack();
                }
                else
                {
                    CardsAutomation.Click(button, "the back button");
                }

                return s.AutomationState();
            }),
            AutomationActionTable.Action<NavigationShell>("expand", "Opens the pane, as its toggle button does.", [], (s, _) =>
            {
                s.IsPaneOpen = true;
                return s.AutomationState();
            }),
            AutomationActionTable.Action<NavigationShell>("collapse", "Closes the pane, as its toggle button does.", [], (s, _) =>
            {
                s.IsPaneOpen = false;
                return s.AutomationState();
            }));

        private static readonly string[] s_shellColumns = ["Text", "Area", "Selected", "Enabled", "Badge", "Page"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_shellActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_shellActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            List<(NavigationShellItem Container, string Area, string Text)> entries = AutomationEntries();
            Dictionary<string, object?> details = AutomationState();
            details["kind"] = "navigation";
            details["columns"] = CardsAutomation.Columns(
                ("Text", "the item's label"), ("Area", "menu, footer or settings"), ("Selected", "the current section"),
                ("Enabled", "whether it can be clicked"), ("Badge", "its badge (a count)"), ("Page", "the page type or source of its section"));
            return PlatformAutomation.RowsPage(entries, offset, limit, options, s_shellColumns,
                e => [e.Text, e.Area, e.Container.IsSelected, e.Container.IsEnabled, PlatformAutomation.Text(e.Container.Badge), e.Container.PageType?.Name ?? e.Container.Source?.ToString()],
                details: details);
        }

        /// <summary>The items as rows: the menu's, the footer's, then the settings item (when shown).</summary>
        private List<(NavigationShellItem Container, string Area, string Text)> AutomationEntries()
        {
            UpdateLayout();
            var entries = new List<(NavigationShellItem, string, string)>();
            foreach ((NavigationItemsHost host, string area) in new[] { (_menu, "menu"), (_footer, "footer") })
            {
                for (int i = 0; i < host.Items.Count; i++)
                {
                    if (host.ItemContainerGenerator.ContainerFromIndex(i) is NavigationShellItem container)
                    {
                        entries.Add((container, area, LabelOf(container, host.Items[i])));
                    }
                }
            }

            if (IsSettingsVisible)
            {
                entries.Add((_settings, "settings", LabelOf(_settings, _settings)));
            }

            return entries;
        }

        private static string LabelOf(NavigationShellItem container, object? item) => container.Content switch
        {
            string text => text,
            TextBlock block => block.Text,
            AccessText access => PlatformAutomation.Displayed(access.Text),
            DependencyObject => AutomationProperties.GetName(container) is { Length: > 0 } name ? name : PlatformAutomation.Text(item is DependencyObject ? null : item),
            null => AutomationProperties.GetName(container),
            var other => PlatformAutomation.Text(other),
        };

        private (NavigationShellItem Container, string Area, string Text) AutomationEntry(object what)
        {
            List<(NavigationShellItem Container, string Area, string Text)> entries = AutomationEntries();
            return entries[PlatformAutomation.IndexIn(entries, what, e => e.Text, "item")];
        }

        private Dictionary<string, object?> AutomationNavigate(object what)
        {
            (NavigationShellItem container, _, string text) = AutomationEntry(what);
            if (!container.IsEnabled)
            {
                throw new AutomationException($"the item '{text}' is disabled");
            }

            if (!container.IsVisible && !IsPaneOpen)
            {
                // A closed minimal pane hides its items: open it, as the user does before choosing.
                IsPaneOpen = true;
                UpdateLayout();
            }

            CardsAutomation.Click(container, $"the item '{text}'");
            return AutomationState();
        }

        private Dictionary<string, object?> AutomationState() => new()
        {
            ["selected"] = _selected is null ? null : LabelOf(_selected, ItemOf(_selected)),
            ["display_mode"] = ActualDisplayMode.ToString(),
            ["pane_open"] = IsPaneOpen,
            ["can_go_back"] = CanGoBack,
        };
    }
}
