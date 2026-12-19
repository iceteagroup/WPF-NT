// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Net;

namespace WpfNt.Mcp;

/// <summary>
/// The loopback bridge for applications that cannot serve a pipe (the browser, Android, iOS): they dial back to
/// <c>wpf-nt mcp bridge</c> at ws://127.0.0.1:&lt;port&gt;/&lt;token&gt; (docs/MCP.md). Shared source.
/// </summary>
internal static class McpBridge
{
    /// <summary>The address an application dials back to (environment variable, or AppContext data of that name).</summary>
    public const string Variable = "WPF_NT_MCP_BRIDGE";

    public static bool IsLoopback(string host)
        => host is "localhost" or "127.0.0.1" or "[::1]" or "::1"
            || (IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? address) && IPAddress.IsLoopback(address));
}
