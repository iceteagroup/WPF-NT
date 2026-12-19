// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a KPI card and do with it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. One row: the title, the value, the trend and the caption as drawn; click and
// click_icon are real clicks on the card's body and on its icon button, so Click and IconClick run as for the user.
public partial class KpiPanel : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_kpiActions = new(
        AutomationActionTable.Action<KpiPanel>("click", "A real click on the card (Clickable cards): raises Click.", [], (k, _) =>
        {
            if (!k.Clickable)
            {
                throw new AutomationException("the card is not clickable (Clickable is false)");
            }

            k.UpdateLayout();
            Rect card = new(k.RenderSize);
            Rect icon = k.IconBounds;
            // The middle of the card, or of its part left of the icon when the icon is there.
            Rect area = !icon.IsEmpty && card.Contains(new Point(card.Width / 2, card.Height / 2)) && icon.Contains(new Point(card.Width / 2, card.Height / 2))
                ? new Rect(0, 0, Math.Max(1, icon.Left), card.Height)
                : card;
            return PlatformAutomation.ClickAt(k, area, what: k.Title);
        }),
        AutomationActionTable.Action<KpiPanel>("click_icon", "A real click on the card's icon button: raises IconClick.", [], (k, _) =>
        {
            k.UpdateLayout();
            Rect icon = k.IconBounds;
            if (k.Icon.Length == 0 || icon.IsEmpty)
            {
                throw new AutomationException("the card has no icon");
            }

            return PlatformAutomation.ClickAt(k, icon, what: k.Title + " icon");
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_kpiActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_kpiActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        double[] samples = VisualSamples ?? [];
        var details = new Dictionary<string, object>
        {
            ["kind"] = "kpi",
            ["visual"] = Visual.ToString(),
            ["clickable"] = Clickable,
            ["icon"] = Icon.Length > 0 ? Icon : null,
            ["trend_format"] = TrendFormat,
            ["progress"] = Visual is KpiVisual.ProgressBar or KpiVisual.Gauge ? ProgressValue : null,
            ["maximum"] = Visual is KpiVisual.ProgressBar or KpiVisual.Gauge ? Maximum : null,
            ["samples"] = samples.Length > 0 ? samples : null,
        };

        KpiPanel[] one = [this];
        return DrawnControlAutomation.Page(one, offset, limit, options, ["Title", "Value", "Trend", "Caption", "Tone"],
            k => [k.Title, k.Value, k.TrendText, k.Caption, k.Tone.ToString()],
            k => [k.Title, k.Value, k.Trend, k.Caption, k.Tone.ToString()], details);
    }
}
