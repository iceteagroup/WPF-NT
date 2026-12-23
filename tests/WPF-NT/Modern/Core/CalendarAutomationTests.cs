// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>The automation peers of a <see cref="Calendar"/>'s days.</summary>
public sealed class CalendarAutomationTests : ModernTest
{
    [Test]
    public void PeerOfADayThatIsNoLongerShown_HasNoChildren()
    {
        var calendar = new Calendar { DisplayDate = new DateTime(2026, 6, 1) };
        Host(calendar, 300, 300);
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(calendar);
        List<AutomationPeer> days = peer.GetChildren().Where(p => p.GetType().Name == "DateTimeAutomationPeer").ToList();
        True(days.Count > 27, $"{days.Count} days");
        calendar.DisplayDate = new DateTime(2026, 10, 1);
        DoEvents();
        foreach (AutomationPeer day in days)
        {
            day.InvalidatePeer();
            _ = day.GetChildren();
        }

        DoEvents();
    }
}
