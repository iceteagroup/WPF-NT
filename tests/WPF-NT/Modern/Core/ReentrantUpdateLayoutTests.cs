// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using MS.Internal.Automation;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="UIElement.UpdateLayout"/> called while layout raises its automation events.</summary>
public sealed class ReentrantUpdateLayoutTests : ModernTest
{
    private sealed class Probe : Border
    {
        public Action WhenNamed;

        protected override AutomationPeer OnCreateAutomationPeer() => new ProbePeer(this);

        private sealed class ProbePeer(Probe owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override string GetNameCore()
            {
                Action action = owner.WhenNamed;
                owner.WhenNamed = null;
                action?.Invoke();
                return "probe";
            }
        }
    }

    [Test]
    public void FromAnAutomationEvent_LaysOutOnce()
    {
        var other = new Border { Width = 10, Height = 10 };
        var probe = new Probe { Width = 50, Height = 20, Background = Brushes.Red };
        var panel = new StackPanel { Children = { probe, other } };
        Host(panel, 200, 100);
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(probe);
        ContextLayoutManager manager = ContextLayoutManager.From(panel.Dispatcher);
        LayoutEventList.ListItem item = manager.AutomationEvents.Add(peer);
        int nameChanges = AutomationElementIdentifiers.AutomationPropertyChangedEvent.Id;
        EventMap.AddEvent(nameChanges);
        try
        {
            int updates = 0, updatesInside = -1;
            panel.LayoutUpdated += (_, _) => updates++;
            probe.WhenNamed = () =>
            {
                int before = updates;
                other.Width = 30;
                panel.UpdateLayout();
                updatesInside = updates - before;
                Near(30, other.ActualWidth);
            };
            probe.Width = 60;
            panel.UpdateLayout();
            True(updatesInside >= 0, "the peer was not asked for its name");
            True(updatesInside <= 2 && updates <= 5, $"{updatesInside} layout passes in the nested call, {updates} in all");
        }
        finally
        {
            EventMap.RemoveEvent(nameChanges);
            manager.AutomationEvents.Remove(item);
        }
    }
}
