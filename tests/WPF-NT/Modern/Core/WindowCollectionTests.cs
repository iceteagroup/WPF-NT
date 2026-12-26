// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="WindowCollection"/>, which <see cref="Application"/> empties when it shuts down.</summary>
public sealed class WindowCollectionTests : ModernTest
{
    [Test]
    public void RemoveAt_RemovesTheWindow()
    {
        // Application.DoShutdown removes the first window until none is left; its application cannot be shut down here.
        var windows = new WindowCollection();
        Window first = new(), second = new();
        Call(windows, "Add", first);
        Call(windows, "Add", second);
        Call(windows, "RemoveAt", 0);
        Equal(1, windows.Count);
        Equal(second, windows[0]);
    }

    [Test]
    public void Close_DeactivatesAnActiveWindow_BeforeClosed()
    {
        // DestroyWindow sends WM_ACTIVATE to an active window: what listens to Deactivated (menus, key tips) ends its work.
        var window = new Window { Width = 200, Height = 100 };
        var events = new List<string>();
        window.Deactivated += (_, _) => events.Add("Deactivated " + window.IsActive);
        window.Closed += (_, _) => events.Add("Closed");
        window.Show();
        DoEvents();
        True(window.IsActive, "active");
        window.Close();
        Equal("Deactivated False, Closed", string.Join(", ", events));
    }

    private static void Call(WindowCollection windows, string method, object argument) =>
        typeof(WindowCollection).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(windows, [argument]);
}
