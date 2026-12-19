// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with a rating and read from it (docs/MCP.md): explicit implementations, no new public
// members. A rating is a real click on its star (ValueChanged); clicking the rated star again clears it when
// IsClearEnabled.
public partial class RatingControl : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_ratingActions = new(
        AutomationActionTable.Action<RatingControl>("rate", "A real click on a star: rates 1 to MaxRating (the rated star again clears the rating when IsClearEnabled).",
            [PlatformAutomation.Parameter("value", typeof(int), "The star, from 1.")], (r, a) =>
        {
            int star = PlatformAutomation.Int(a, "value");
            if (star < 1 || star > r.MaxRating)
            {
                throw new AutomationException($"the rating {star} is out of range (1..{r.MaxRating})");
            }

            if (!r.Editable || !r.IsVisible)
            {
                throw new AutomationException("the rating is read-only, not shown or not enabled");
            }

            PlatformAutomation.ClickAt(r, r.StarBounds(star), what: $"star {star}");
            return ModernInputsAutomation.Result(("value", r.Value < 0 ? null : r.Value));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_ratingActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_ratingActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Value", "MaxRating", "Caption"], [Value < 0 ? null : Value, MaxRating, Caption],
            details: new Dictionary<string, object?> { ["kind"] = "rating", ["read_only"] = IsReadOnly, ["placeholder"] = PlaceholderValue < 0 ? null : PlaceholderValue });
}
