// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// Loads the remote backend into an application that neither references it nor has it next to it (docs/REMOTE.md,
/// "Applications without the backend"): <c>wpf-nt serve</c> starts the application with <c>DOTNET_STARTUP_HOOKS</c>
/// naming this assembly (the runner's copy) and <c>WPFNT_PLATFORM=remote</c>. The runtime runs <see cref="Initialize"/>
/// before the application's Main; it only makes this assembly the answer when WPF NT asks for
/// <c>WpfNt.Platform.Remote</c> by name, which the application's own files would not have. Nothing of WPF NT is
/// touched here: the application has not started yet.
/// </summary>
internal static class StartupHook
{
    /// <summary>Called by the runtime before Main.</summary>
    public static void Initialize()
    {
        Assembly self = typeof(StartupHook).Assembly;
        string? name = self.GetName().Name;
        AssemblyLoadContext.Default.Resolving += (context, requested) =>
            string.Equals(requested.Name, name, StringComparison.OrdinalIgnoreCase) ? self : null;
    }
}
