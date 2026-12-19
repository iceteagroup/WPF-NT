// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern
{
    // WPF NT: what automation can do with a navigation bar and read from it (docs/MCP.md, "Actions", "Reading data"): an
    // explicit implementation, no new public members. The rows are its commands (primary, then secondary); back, a
    // primary command and the overflow button are clicked for real (BackRequested and the back navigation; the command's
    // own Click; the overflow menu, whose items the menu's actions click).
    public partial class NavigationBar : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionTable s_barActions = new(
            AutomationActionTable.Action<NavigationBar>("back", "A real click on the back button (BackRequested, then back in the frame or the shell).", [], (b, _) =>
            {
                b.UpdateLayout();
                if (!b._back.IsVisible)
                {
                    throw new AutomationException("the bar shows no back button (nowhere to go back to, or BackButtonVisibility Collapsed)");
                }

                Dictionary<string, object?> result = CardsAutomation.Click(b._back, "the back button");
                result["can_go_back"] = b.CanGoBack;
                return result;
            }),
            AutomationActionTable.Action<NavigationBar>("click_command", "A real click on a primary command (its Click, Command).",
                [PlatformAutomation.Parameter("command", typeof(object), "The command: its index among the primary commands, or its text.")], (b, a) =>
            {
                List<UIElement> commands = [.. b.PrimaryCommands];
                int index = PlatformAutomation.IndexIn(commands, PlatformAutomation.Required(a, "command"), CommandText, "command");
                return commands[index] is FrameworkElement element
                    ? CardsAutomation.Click(element, $"the command '{CommandText(element)}'")
                    : throw new AutomationException("the command cannot be clicked");
            }),
            AutomationActionTable.Action<NavigationBar>("more", "A real click on the overflow button, which opens the menu of the secondary commands.", [], (b, _) =>
            {
                if (b.SecondaryCommands.Count == 0)
                {
                    throw new AutomationException("the bar has no secondary commands (no overflow button)");
                }

                Dictionary<string, object?> result = CardsAutomation.Click(b._overflow, "the overflow button");
                result["note"] = "the secondary commands are in the menu that opened: click them with click_item on the menu";
                return result;
            }));

        private static readonly string[] s_barColumns = ["Text", "Area", "Enabled"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_barActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_barActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            List<(object Command, string Area)> commands = [.. PrimaryCommands.Select(c => ((object)c, "primary")), .. SecondaryCommands.Cast<object>().Where(c => c is not Separator).Select(c => (c, "secondary"))];
            return PlatformAutomation.RowsPage(commands, offset, limit, options, s_barColumns,
                c => [CommandText(c.Command), c.Area, c.Command is not UIElement element || element.IsEnabled],
                details: new Dictionary<string, object?>
                {
                    ["kind"] = "navigation_bar",
                    ["title"] = PlatformAutomation.Text(Title is DependencyObject ? PlatformAutomation.TextOf(Title) : Title),
                    ["can_go_back"] = CanGoBack,
                    ["back_shown"] = _back.IsVisible,
                });
        }

        private static string CommandText(object command) => command switch
        {
            DependencyObject element when PlatformAutomation.TextOf(element) is { Length: > 0 } text => PlatformAutomation.Plain(text),
            DependencyObject element when AutomationProperties.GetName(element) is { Length: > 0 } name => name,
            FrameworkElement { ToolTip: string tip } => tip,
            FrameworkElement { Name.Length: > 0 } named => named.Name,
            DependencyObject element => element.GetType().Name,
            _ => PlatformAutomation.Text(command),
        };
    }
}
