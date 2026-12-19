// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

// UI Automation of the painted workflow controls: how each control describes its parts (WorkflowControlAutomationPeer).

public partial class ActivityTimeline
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.List;

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is TimelineItem item)
        {
            RowView row = _rows.Find(r => ReferenceEquals(r.Item, item));
            return DefaultPart(part, bounds, AutomationControlType.ListItem, item.Title) with
            {
                HelpText = item.Description,
                ItemStatus = row?.Time ?? string.Empty,
            };
        }

        return ReferenceEquals(part.Key, s_loadMoreKey)
            ? DefaultPart(part, bounds, AutomationControlType.Button, ControlText.Get("TimelineDefaultLoadMoreText", LoadMoreText))
            : null;
    }
}

public partial class ApprovalTrail
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.List;

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is not PartKey key)
        {
            return null;
        }

        return key.Kind switch
        {
            "step" => DefaultPart(part, bounds, AutomationControlType.ListItem, key.Step.Text) with
            {
                HelpText = key.Step.SubText,
                ItemStatus = StatusText(key.Step),
            },
            "comment" => DefaultPart(part, bounds, AutomationControlType.Button, key.Step.Comment) with { HelpText = key.Step.Text },
            "approve" => DefaultPart(part, bounds, AutomationControlType.Button, Localize("ApproveText")) with { HelpText = key.Step.Text },
            "reject" => DefaultPart(part, bounds, AutomationControlType.Button, Localize("RejectText")) with { HelpText = key.Step.Text },
            _ => null,
        };
    }
}

public partial class ActionCard
{
    // A card in an ActionCardList is one of its items.
    internal override AutomationControlType AutomationControlType
        => ParentOf(this) is ActionCardList ? AutomationControlType.ListItem : AutomationControlType.Group;

    internal override string AutomationName => Title;

    internal override string AutomationHelpText => Description;

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (ReferenceEquals(part.Key, s_headerKey))
        {
            // The header executes the card (Click / Command); a selectable card toggles its selection.
            AutomationPart header = DefaultPart(part, bounds, AutomationControlType.Button, Title) with { HelpText = Description, ItemStatus = Badge };
            return Selectable
                ? header with
                {
                    ToggleState = () => Selected ? ToggleState.On : ToggleState.Off,
                    Toggle = () => Selected = !Selected,
                }
                : header;
        }

        return part.Key is CardAction action
            ? DefaultPart(part, bounds, AutomationControlType.Button, action.Text) with { AutomationId = action.Name }
            : null;
    }
}

public partial class ActionCardList
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.List;
}

public partial class DropZone
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.Group;

    internal override string AutomationName => ControlText.Get("DropZoneDefaultHintText", HintText);

    internal override string AutomationHelpText => SubHintText;

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is not PartKey key)
        {
            return null;
        }

        if (key.Entry is null)
        {
            return DefaultPart(part, bounds, AutomationControlType.Button, ControlText.Get("DropZoneDefaultHintText", HintText)) with { HelpText = SubHintText };
        }

        return key.Kind == "file"
            ? DefaultPart(part, bounds, AutomationControlType.ListItem, key.Entry.File.Name) with
            {
                ItemStatus = key.Entry.Error ?? StatusText(key.Entry.Status),
            }
            : DefaultPart(part, bounds, AutomationControlType.Button, part.ToolTip);
    }
}

public partial class DiffViewer
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.List;

    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is not PartKey key)
        {
            return null;
        }

        if (key.Kind == "toggle")
        {
            return DefaultPart(part, bounds, AutomationControlType.Button, _toggleText) with
            {
                ToggleState = () => ShowUnchanged ? ToggleState.On : ToggleState.Off,
                Toggle = () => ShowUnchanged = !ShowUnchanged,
            };
        }

        RowView row = _rows.Find(r => r.Index == key.Index);
        if (row is null)
        {
            return null;
        }

        return key.Kind == "field"
            ? DefaultPart(part, bounds, AutomationControlType.ListItem, row.Label) with
            {
                Value = row.Field.IsChanged ? row.OldText + " → " + row.NewText : row.OldText,
                ItemStatus = row.Field.IsChanged ? string.Empty : Localize("UnchangedText"),
            }
            : DefaultPart(part, bounds, AutomationControlType.Button, part.ToolTip);
    }
}

public partial class QueryBuilder
{
    internal override AutomationControlType AutomationControlType => AutomationControlType.Group;
}
