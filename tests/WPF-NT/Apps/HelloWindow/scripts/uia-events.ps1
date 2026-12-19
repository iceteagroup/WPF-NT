# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Listens to the UI Automation events a screen reader (Narrator) acts on, for windows-native-probe.ps1: focus changes
# (with the focused element's control type, name and process) and live region changes (with the element's name and
# LiveSetting) anywhere on the desktop. Appends "READY" once the handlers are registered, then
# "FOCUS <control type> '<name>' pid=<id>" and "LIVE '<name>' setting=<n> pid=<id>" lines to -Log. Windows PowerShell
# 5.1 (.NET Framework's System.Windows.Automation, as UI Automation clients see it); the handlers are C# (UI Automation
# raises events on its own threads, where PowerShell script blocks cannot run).
#
# Usage: powershell -STA -File uia-events.ps1 -Log <file> [-Seconds <lifetime>]
param(
    [Parameter(Mandatory = $true)][string]$Log,
    [int]$Seconds = 90
)

Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase -TypeDefinition @"
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Automation;

public static class UiaEvents
{
    static string s_log;
    static readonly object s_lock = new object();

    static void Write(string line) { lock (s_lock) File.AppendAllText(s_log, line + Environment.NewLine); }

    static T Field<T>(string name) where T : class
    {
        foreach (Type type in new[] { typeof(AutomationElement), typeof(AutomationElementIdentifiers) })
        {
            FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.Static);
            if (field != null) return field.GetValue(null) as T;
        }

        return null;
    }

    [DllImport("UIAutomationCore.dll")]
    static extern int UiaGetPropertyValue(IntPtr hnode, int propertyId, out object value);

    // UiaGetPropertyValue on the element's node (AutomationElement._hnode), as the managed client does for the
    // properties its schema knows.
    static object CoreProperty(AutomationElement element, int propertyId)
    {
        try
        {
            FieldInfo field = typeof(AutomationElement).GetField("_hnode", BindingFlags.NonPublic | BindingFlags.Instance);
            SafeHandle node = field != null ? field.GetValue(element) as SafeHandle : null;
            if (node == null) return null;
            object value;
            int hr = UiaGetPropertyValue(node.DangerousGetHandle(), propertyId, out value);
            return hr < 0 ? (object)("hr=0x" + hr.ToString("X8")) : value;
        }
        catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
    }

    public static string Start(string log)
    {
        s_log = log;
        Automation.AddAutomationFocusChangedEventHandler((sender, e) =>
        {
            try
            {
                var c = ((AutomationElement)sender).Current;
                Write(string.Format("FOCUS {0} '{1}' pid={2}", c.ControlType.ProgrammaticName.Replace("ControlType.", ""), c.Name, c.ProcessId));
            }
            catch (Exception ex) { Write("FOCUS (gone) " + ex.Message); }
        });

        // LiveRegionChanged (UIA_LiveRegionChangedEventId 20024; .NET Framework 4.7.1 and later declare it on
        // AutomationElementIdentifiers) and LiveSetting (UIA_LiveSettingPropertyId 30135).
        AutomationEvent liveEvent = Field<AutomationEvent>("LiveRegionChangedEvent") ?? AutomationEvent.LookupById(20024);
        AutomationProperty liveSetting = Field<AutomationProperty>("LiveSettingProperty") ?? AutomationProperty.LookupById(30135);
        if (liveEvent == null) return "no LiveRegionChangedEvent";
        Automation.AddAutomationEventHandler(liveEvent, AutomationElement.RootElement, TreeScope.Subtree, (sender, e) =>
        {
            try
            {
                var element = (AutomationElement)sender;
                object setting = liveSetting != null ? element.GetCurrentPropertyValue(liveSetting) : null;
                if (setting == null || setting is Exception)
                {
                    // .NET Framework's client schema may not know LiveSetting (GetCurrentPropertyValue then returns an
                    // ArgumentException "Unsupported Property" without asking the provider): ask UI Automation itself.
                    setting = CoreProperty(element, 30135) ?? setting ?? "?";
                }

                Write(string.Format("LIVE '{0}' setting={1} pid={2}", element.Current.Name, setting, element.Current.ProcessId));
            }
            catch (Exception ex) { Write("LIVE (gone) " + ex.Message); }
        });
        return "live";
    }
}
"@

$state = [UiaEvents]::Start($Log)
Add-Content -Path $Log -Value "READY $state"
Start-Sleep -Seconds $Seconds
[System.Windows.Automation.Automation]::RemoveAllEventHandlers()
