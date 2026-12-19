// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;

namespace WpfNt.Platform.Remote;

/// <summary>
///  What <c>wpf-nt serve</c> adds to the environment of each session's process besides the backend's own variables
///  (docs/REMOTE.md, "Memory per session"). Compiled into the runner too (WpfNt.Runner.csproj links this file), so the
///  tests of the backend test what serve does.
/// </summary>
internal static class RemoteSessionEnvironment
{
    /// <summary>The first-generation GC budget of a session: 4 MB.</summary>
    internal const string Gen0Size = "0x400000";

    /// <summary>
    ///  A session is one of many processes on the host: a small first-generation budget, so garbage is collected after
    ///  a few MB of allocations instead of the tens of MB the GC allows by default (sized from the CPU's cache, not from
    ///  the number of processes). Kept when serve's own environment chooses a budget (<c>DOTNET_GCgen0size</c>, or the
    ///  older <c>COMPlus_GCgen0size</c>).
    /// </summary>
    internal static void Apply(IDictionary<string, string?> environment)
    {
        if (!environment.ContainsKey("DOTNET_GCgen0size") && !environment.ContainsKey("COMPlus_GCgen0size"))
        {
            environment["DOTNET_GCgen0size"] = Gen0Size;
        }
    }
}
