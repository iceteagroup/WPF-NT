// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what assistive technology and automation see of a formatted text (docs/MCP.md): its paragraphs, links and copy
// buttons as parts, the controls of the application as themselves.
public abstract partial class MarkupControl
{
    internal override AutomationPart DescribePart(Part part, Rect bounds, AutomationPeer peer)
    {
        if (part.Key is not TextPart key)
        {
            return base.DescribePart(part, bounds, peer);
        }

        if (key.Kind == "copy")
        {
            return DefaultPart(part, bounds, AutomationControlType.Button, ControlText.Get("MarkupCopyCode", null));
        }

        // The other lines of a link belong to its first.
        MarkupText.LinkArea link = key.Text.Links[key.Index];
        return key.Line > 0 ? null! : DefaultPart(part, bounds, AutomationControlType.Hyperlink, link.Text) with { HelpText = link.Title ?? link.Url };
    }

    private protected AutomationPart PartOf(Part part, AutomationPeer peer) => DescribePart(part, ToControl(part.Bounds), peer);

    /// <summary>The link an automation client means: its index, its text or its address.</summary>
    internal static MarkupText.LinkArea FindLink(MarkupText text, object what, out int index)
    {
        int[] indexes = [.. Enumerable.Range(0, text.Links.Count)];
        string wanted = PlatformAutomation.Text(what);
        index = indexes[PlatformAutomation.IndexIn(indexes, what, i => text.Links[i].Url.Equals(wanted, StringComparison.OrdinalIgnoreCase) ? text.Links[i].Url : text.Links[i].Text, "link")];
        return text.Links[index];
    }

    /// <summary>A real click on a link, scrolled into view first.</summary>
    internal Dictionary<string, object?> ClickLink(MarkupText text, object what)
    {
        MarkupText.LinkArea link = FindLink(text, what, out int index);
        var key = new TextPart(text, "link", index, 0);
        if (FindPart(key) is { } part)
        {
            EnsureVisible(part.Bounds);
            UpdateLayout();
        }

        Dictionary<string, object?> clicked = ModernInputsAutomation.ClickPart(this, key, "the link " + link.Text);
        clicked["url"] = link.Url;
        return clicked;
    }
}

public abstract partial class MarkupView : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_markupActions = new(
        AutomationActionTable.Action<MarkupView>("click_link", "A real click on a link of the text (LinkClick; the application decides what opens).",
            [PlatformAutomation.Parameter("link", typeof(object), "The link: its index, its text or its address.")], (v, a) =>
        {
            v.EnsureLayout();
            return v.ClickLink(v._content, PlatformAutomation.Required(a, "link"));
        }),
        AutomationActionTable.Action<MarkupView>("select_text", "Selects a text (its first occurrence) and scrolls it into view; without a text, everything.",
            [PlatformAutomation.Parameter("text", typeof(string), "The text to select, as it is shown.", required: false)], (v, a) =>
        {
            if (!v.IsTextSelectionEnabled)
            {
                throw new AutomationException("text cannot be selected (IsTextSelectionEnabled is off)");
            }

            if (a.TryGetValue("text", out object? value) && PlatformAutomation.Text(value) is { Length: > 0 } text)
            {
                int start = v.PlainText.IndexOf(text, StringComparison.OrdinalIgnoreCase);
                if (start < 0)
                {
                    throw new AutomationException($"the text does not contain '{text}'");
                }

                v.Select(start, text.Length);
                foreach (Rect line in v._content.BoundsOf(start, text.Length).Take(1))
                {
                    Rect bounds = line;
                    bounds.Offset(v.Padding.Left, v.Padding.Top);
                    v.EnsureVisible(bounds);
                }
            }
            else
            {
                v.SelectAll();
            }

            return ModernInputsAutomation.Result(("selected", v.SelectedText));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_markupActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_markupActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => PlatformAutomation.RowsPage(PlainText.Split('\n'), offset, limit, options, ["Text"], line => [line], line => [line], new Dictionary<string, object?>
        {
            ["kind"] = "formatted text",
            ["links"] = _content.Links.Select(l => new Dictionary<string, object?> { ["text"] = l.Text, ["url"] = l.Url }).ToArray(),
            ["selected"] = SelectedText,
        });

    internal override AutomationControlType AutomationControlType => AutomationControlType.Document;

    private readonly record struct ParagraphKey(int Index);

    // Screen readers read the paragraphs, and the links and buttons after the paragraph they are in.
    internal override IEnumerable<AutomationPart> GetAutomationParts(AutomationPeer peer)
    {
        EnsureLayout();
        var parts = new List<AutomationPart>();
        var others = Parts.Select(p => PartOf(p, peer)).Where(p => p is not null).ToList();
        string text = _content.Text;
        int start = 0, index = 0;
        foreach (string line in text.Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                Rect bounds = Rect.Empty;
                foreach (Rect r in _content.BoundsOf(start, line.Length))
                {
                    bounds.Union(r);
                }

                if (!bounds.IsEmpty)
                {
                    bounds.Offset(Padding.Left, Padding.Top);
                    bounds = ToControl(bounds);
                }

                parts.Add(new AutomationPart(new ParagraphKey(index), AutomationControlType.Text, line.Replace('\t', ' ')) { Bounds = bounds });
                if (!bounds.IsEmpty)
                {
                    parts.AddRange(others.Where(p => p.Bounds.Y < bounds.Bottom));
                    others.RemoveAll(p => p.Bounds.Y < bounds.Bottom);
                }
            }

            start += line.Length + 1;
            index++;
        }

        parts.AddRange(others);
        return parts;
    }
}
