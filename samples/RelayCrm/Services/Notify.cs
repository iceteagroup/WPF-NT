// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;

namespace RelayCrm.Services;

/// <summary>
/// Toast notifications in the top right corner of the window (the Wisej <c>AlertBox</c> of Services/Notify.cs): info,
/// success, warning and error, closing after a few seconds. The shell sets <see cref="Sink"/>; without one (tests) the
/// messages go to the trace output.
/// </summary>
public static class Notify
{
    /// <summary>Shows a toast: the text, its tone and how long it stays (ms).</summary>
    public static Action<string, ChipTone, int> Sink { get; set; }

    public static void Info(string text) => Show(text, ChipTone.Primary, 4000);

    public static void Success(string text) => Show(text, ChipTone.Success, 4000);

    public static void Warning(string text) => Show(text, ChipTone.Warning, 6000);

    public static void Error(string text) => Show(text, ChipTone.Danger, 8000);

    /// <summary>Runs a data operation and shows an error toast instead of crashing when it fails.</summary>
    public static bool Try(Action action, string what = "The operation")
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Error(what + " failed: " + ex.GetBaseException().Message);
            return false;
        }
    }

    private static void Show(string text, ChipTone tone, int milliseconds)
    {
        System.Diagnostics.Trace.WriteLine("Relay notify (" + tone + "): " + text);
        Sink?.Invoke(text, tone, milliseconds);
    }
}
