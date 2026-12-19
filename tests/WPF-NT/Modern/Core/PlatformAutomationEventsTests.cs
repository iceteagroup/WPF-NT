// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using WpfNt.Platform;

namespace WpfNt.Modern.Tests;

/// <summary>WPF's automation events reach a platform accessibility bridge (PlatformServices.AutomationEvents).</summary>
public sealed class PlatformAutomationEventsTests : ModernTest
{
    private sealed class Recorder : IPlatformAutomationEvents
    {
        public readonly List<string> Events = new();

        public bool IsListening(int automationEvent) => (AutomationEvents)automationEvent is AutomationEvents.LiveRegionChanged or AutomationEvents.Notification;

        public void OnAutomationEvent(object peer, int automationEvent, string text) =>
            Events.Add($"{(AutomationEvents)automationEvent}:{((AutomationPeer)peer).GetName()}:{((AutomationPeer)peer).GetLiveSetting()}{(text is null ? string.Empty : ":" + text)}");

        public void OnPropertyChanged(object peer, int propertyId, object oldValue, object newValue) =>
            Events.Add($"Property:{AutomationProperty.LookupById(propertyId)?.ProgrammaticName}:{oldValue}->{newValue}");
    }

    [Test]
    public void LiveRegionChanged_Notification_PropertyChanged_ReachTheBridge()
    {
        var label = new TextBlock { Text = "Last 30 days" };
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        Host(new StackPanel { Children = { label } }, 200, 60);
        var recorder = new Recorder();
        IPlatformAutomationEvents previous = PlatformServices.AutomationEvents;
        PlatformServices.AutomationEvents = recorder;
        try
        {
            True(AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged), "the bridge listens");
            True(!AutomationPeer.ListenerExists(AutomationEvents.ToolTipOpened), "only to what it asks for");
            label.Text = "Last 90 days";
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(label);
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            peer.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, "Saved", "save");
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, "Last 30 days", "Last 90 days");
            Equal(
                "LiveRegionChanged:Last 90 days:Polite,Notification:Last 90 days:Polite:Saved,Property:AutomationElementIdentifiers.NameProperty:Last 30 days->Last 90 days",
                string.Join(",", recorder.Events));
        }
        finally
        {
            PlatformServices.AutomationEvents = previous;
        }

        True(!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged), "no listener without the bridge");
    }
}
