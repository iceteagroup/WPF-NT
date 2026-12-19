// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform;

/// <summary>
/// Receives WPF's automation events outside Win32 (where UI Automation's provider side is not available): a platform
/// accessibility bridge (Android's) maps them to the platform's accessibility events. Set
/// <see cref="PlatformServices.AutomationEvents"/>. Called on the peer's dispatcher thread.
/// </summary>
public interface IPlatformAutomationEvents
{
    /// <summary>
    /// Whether the bridge wants an event (<c>System.Windows.Automation.Peers.AutomationEvents</c> as an integer):
    /// <c>AutomationPeer.ListenerExists</c> answers it, so controls and applications raise it.
    /// </summary>
    bool IsListening(int automationEvent);

    /// <summary>
    /// <c>AutomationPeer.RaiseAutomationEvent</c> (<paramref name="peer"/> is the <c>AutomationPeer</c>,
    /// <paramref name="automationEvent"/> an <c>AutomationEvents</c> value), or <c>RaiseNotificationEvent</c> with
    /// its display string as <paramref name="text"/>.
    /// </summary>
    void OnAutomationEvent(object peer, int automationEvent, string? text);

    /// <summary><c>AutomationPeer.RaisePropertyChangedEvent</c>: <paramref name="propertyId"/> is the property's UI Automation id.</summary>
    void OnPropertyChanged(object peer, int propertyId, object? oldValue, object? newValue);
}
