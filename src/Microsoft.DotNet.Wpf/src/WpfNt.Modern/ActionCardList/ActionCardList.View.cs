// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

// The view of the ActionCardList (wisej.web.ActionCardList.js): a virtual vertical list. Only a window of
// WindowSize records has ActionCard elements (visual children); scrolling asks for the window that covers the
// visible rows. The scroll range covers every record, so the list scrolls smoothly through thousands of records.
public partial class ActionCardList
{
    private bool _rangePending;

    private double Stride => ItemHeight + ItemSpacing;

    private double TotalHeight => Math.Max(0, (ItemCount * Stride) - (ItemCount > 0 ? ItemSpacing : 0));

    internal override double LayoutContent(double width) => TotalHeight;

    internal override Size HostedMeasureSize(UIElement element, double contentWidth) => new(contentWidth, ItemHeight);

    internal override void RenderContent(DrawingContext dc)
    {
    }

    internal override void ArrangeHostedElements()
    {
        double width = LayoutWidth;
        foreach (KeyValuePair<int, ActionCard> pair in cards)
        {
            // Cards are measured for the list's content width (HostedMeasureSize); when the scroll bar appeared
            // during this arrange, measure again for the narrower width.
            if (pair.Value.DesiredSize.Width > width + 0.5)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateMeasure));
            }

            ArrangeHosted(pair.Value, new Rect(0, pair.Key * Stride, Math.Max(0, width), ItemHeight));
        }

        if (!_rangePending && RequiredStart() >= 0)
        {
            // The viewport changed size: materialize the window after this layout pass.
            _rangePending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                _rangePending = false;
                RequestRange();
            }));
        }
    }

    internal override void OnScrollChanged() => RequestRange();

    /// <summary>The window start the visible rows need (_requiredStart of the web widget), or -1.</summary>
    private int RequiredStart()
    {
        int total = ItemCount;
        double stride = Stride;
        if (total == 0 || stride <= 0)
        {
            return -1;
        }

        double scrollY = ScrollValue;
        double height = RenderSize.Height;
        int first = Math.Max(0, (int)(scrollY / stride));
        int last = Math.Min(total - 1, (int)((scrollY + Math.Max(0, height - 1)) / stride));
        int buffer = Math.Min(4, WindowSize / 4);
        int start = Math.Max(0, Math.Min(Math.Max(0, total - WindowSize), first - buffer));
        int end = Math.Min(total, windowStart + WindowSize);
        if (start == windowStart)
        {
            return -1;
        }

        return first < windowStart || last >= end - buffer ? start : -1;
    }

    private void RequestRange()
    {
        if (building || !IsEnabled)
        {
            return;
        }

        int start = RequiredStart();
        if (start >= 0)
        {
            ProcessRange(start);
        }
    }

    /// <summary>Scrolls so that the card of a record is visible (keyboard focus moving through the cards).</summary>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        foreach (KeyValuePair<int, ActionCard> pair in cards)
        {
            if (ReferenceEquals(pair.Value, e.NewFocus))
            {
                EnsureVisible(new Rect(0, pair.Key * Stride, 1, ItemHeight));
                break;
            }
        }
    }

    /// <summary>The scroll offset (tests).</summary>
    internal double ScrollOffset
    {
        get => ScrollValue;
        set => SetScroll(value);
    }

    /// <summary>The materialized card of a record, or null (tests).</summary>
    internal ActionCard GetCard(int index) => cards.TryGetValue(index, out ActionCard card) ? card : null;
}
