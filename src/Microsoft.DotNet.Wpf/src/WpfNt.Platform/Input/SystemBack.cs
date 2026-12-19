// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;

namespace WpfNt.Platform.Input;

/// <summary>
/// The system's back gesture for in-app navigation: Android's Back button (and its predictive back gesture), the
/// mouse's and keyboard's back keys are WPF's own (<c>NavigationCommands.BrowseBack</c>).
/// </summary>
/// <remarks>
/// <para>
/// An application (or a navigation control: <c>NavigationShell</c>) sets <see cref="CanGoBack"/> while it has
/// somewhere to go back to. A platform backend whose system has a back gesture asks <see cref="CanGoBack"/> when the
/// gesture arrives (on any thread) and, when it is true, calls <see cref="Request"/> instead of its default (on Android:
/// leaving the application) after closing popups and dialogs, which come first. <see cref="Requested"/> is raised on
/// the thread that set <see cref="CanGoBack"/> last (the UI thread).
/// </para>
/// <para>Without a handler, the system's back keeps its default.</para>
/// </remarks>
public static class SystemBack
{
    private static volatile bool s_canGoBack;
    private static SynchronizationContext s_context;

    /// <summary>Gets or sets whether the application has somewhere to go back to (set it on the UI thread).</summary>
    public static bool CanGoBack
    {
        get => s_canGoBack;
        set
        {
            s_context = SynchronizationContext.Current ?? s_context;
            s_canGoBack = value;
        }
    }

    /// <summary>Raised on the UI thread when the system's back gesture asks the application to go back.</summary>
    public static event EventHandler Requested;

    /// <summary>
    /// Called by a platform backend for the system's back gesture: true when the application goes back
    /// (<see cref="Requested"/> is raised on the UI thread), false when the system should do its default.
    /// </summary>
    public static bool Request()
    {
        if (!s_canGoBack || Requested is null)
        {
            return false;
        }

        SynchronizationContext context = s_context;
        if (context is null || context == SynchronizationContext.Current)
        {
            Requested?.Invoke(null, EventArgs.Empty);
        }
        else
        {
            context.Post(_ => Requested?.Invoke(null, EventArgs.Empty), null);
        }

        return true;
    }
}
