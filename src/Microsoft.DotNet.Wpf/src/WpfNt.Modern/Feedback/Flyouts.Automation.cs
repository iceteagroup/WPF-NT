// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Globalization;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with flyouts and read from them (docs/MCP.md): explicit implementations, no new public
// members. A flyout opens at the element it was last shown at (or the button whose Flyouts.Flyout it is: click that
// button); a menu flyout's items take real clicks in the menu it shows (Click, the command, the check marks), submenus
// opened by real clicks on their headers.
public partial class Flyout : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_flyoutActions = new(
        AutomationActionTable.Action<Flyout>("open", "Shows the flyout at the element it was last shown at (Opening, Opened).", [], (f, _) =>
        {
            FlyoutAutomation.Open(f);
            return ModernInputsAutomation.Result(("open", f.IsOpen));
        }),
        AutomationActionTable.Action<Flyout>("close", "Closes the flyout (Closing, Closed), as Escape in it does.", [], (f, _) =>
        {
            f.Hide();
            return ModernInputsAutomation.Result(("open", f.IsOpen));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_flyoutActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_flyoutActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Open", "Content", "Target"],
            [IsOpen, ModernInputsAutomation.ShownText(Content), Target is { } target ? (string.IsNullOrEmpty(target.Name) ? target.GetType().Name : target.Name) : null],
            details: new Dictionary<string, object?> { ["kind"] = "flyout", ["placement"] = Placement.ToString() });
}

public partial class MenuFlyout : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_menuFlyoutActions = new(
        AutomationActionTable.Action<MenuFlyout>("open", "Shows the menu at the element it was last shown at (Opening, Opened).", [], (m, _) =>
        {
            FlyoutAutomation.Open(m);
            return ModernInputsAutomation.Result(("open", m.IsOpen));
        }),
        AutomationActionTable.Action<MenuFlyout>("close", "Closes the menu.", [], (m, _) =>
        {
            m.Hide();
            return ModernInputsAutomation.Result(("open", m.IsOpen));
        }),
        AutomationActionTable.Action<MenuFlyout>("click_item", "Real clicks on an item of the open menu (opened first at its last target), through its submenus: Click, the command, the check marks.",
            [PlatformAutomation.Parameter("item", typeof(object), "The item: its index or text, or a path through submenus (\"Sort > By name\", \"2/0\").")], (m, a) =>
        {
            if (!m.IsOpen)
            {
                FlyoutAutomation.Open(m);
            }

            string path = PlatformAutomation.RequiredText(a, "item");
            string[] parts = path.Split(path.Contains('>', StringComparison.Ordinal) ? '>' : '/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            IList<MenuFlyoutItemBase> level = m.Items;
            ItemsControl menu = m._menu!;
            Dictionary<string, object?> clicked = [];
            for (int p = 0; p < parts.Length; p++)
            {
                int index = PlatformAutomation.IndexIn(level.ToList(), parts[p], FlyoutAutomation.TextOf, "menu item");
                if (index >= menu.Items.Count || menu.Items[index] is not MenuItem item)
                {
                    throw new AutomationException($"'{parts[p]}' is not a menu item (a separator?)");
                }

                if (!item.IsEnabled || !item.IsVisible)
                {
                    throw new AutomationException($"the menu item '{FlyoutAutomation.TextOf(level[index])}' is not shown or not enabled");
                }

                bool last = p == parts.Length - 1;
                if (!last && level[index] is not MenuFlyoutSubItem)
                {
                    throw new AutomationException($"'{parts[p]}' has no submenu");
                }

                if (!last && item.IsSubmenuOpen)
                {
                    // Open already: a click would close it.
                }
                else
                {
                    clicked = PlatformAutomation.Click(item, twice: false);
                }

                if (!last)
                {
                    ModernInputsAutomation.Flush();
                    item.IsSubmenuOpen = true;
                    item.UpdateLayout();
                    ModernInputsAutomation.Flush();
                    level = ((MenuFlyoutSubItem)level[index]).Items;
                    menu = item;
                }
            }

            clicked["open"] = m.IsOpen;
            return clicked;
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_menuFlyoutActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_menuFlyoutActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
    {
        var rows = new List<(string Path, MenuFlyoutItemBase Item)>();
        void Walk(IList<MenuFlyoutItemBase> items, string prefix)
        {
            for (int i = 0; i < items.Count; i++)
            {
                string path = prefix + i.ToString(CultureInfo.InvariantCulture);
                rows.Add((path, items[i]));
                if (items[i] is MenuFlyoutSubItem sub)
                {
                    Walk(sub.Items, path + "/");
                }
            }
        }

        Walk(Items, "");
        return PlatformAutomation.RowsPage(rows, offset, limit, options, ["Path", "Text", "Kind", "Checked", "Enabled", "Shortcut"],
            r => [r.Path, FlyoutAutomation.TextOf(r.Item), FlyoutAutomation.KindOf(r.Item), r.Item is ToggleMenuFlyoutItem toggle ? toggle.IsChecked : null, r.Item.IsEnabled,
                (r.Item as MenuFlyoutItem)?.KeyboardAcceleratorTextOverride],
            details: new Dictionary<string, object?> { ["kind"] = "menu", ["open"] = IsOpen });
    }
}

/// <summary>What the flyouts' automation shares.</summary>
internal static class FlyoutAutomation
{
    internal static void Open(FlyoutBase flyout)
    {
        if (flyout.IsOpen)
        {
            return;
        }

        if (flyout.Target is not { } target || !target.IsVisible)
        {
            throw new AutomationException("the flyout has no shown target (click the button that opens it)");
        }

        flyout.ShowAt(target);
        target.UpdateLayout();
        if (!flyout.IsOpen)
        {
            throw new AutomationException("the flyout did not open");
        }
    }

    internal static string? TextOf(MenuFlyoutItemBase item) => item switch
    {
        MenuFlyoutItem command => command.Text,
        MenuFlyoutSubItem sub => sub.Text,
        MenuFlyoutSeparator => "-",
        _ => null,
    };

    internal static string KindOf(MenuFlyoutItemBase item) => item switch
    {
        RadioMenuFlyoutItem => "radio",
        ToggleMenuFlyoutItem => "toggle",
        MenuFlyoutItem => "item",
        MenuFlyoutSubItem => "submenu",
        MenuFlyoutSeparator => "separator",
        _ => item.GetType().Name,
    };
}
