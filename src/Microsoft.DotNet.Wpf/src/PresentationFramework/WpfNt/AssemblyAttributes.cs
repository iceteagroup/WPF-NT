// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;

// The MCP agent's and the script engine's tests (McpTests) call the engine and the tools directly (docs/MCP.md).
[assembly: InternalsVisibleTo("WpfNt.Modern, PublicKey=" + MS.Internal.PresentationFramework.BuildInfo.WCP_PUBLIC_KEY_STRING)]
[assembly: InternalsVisibleTo("WpfNt.Modern.Tests, PublicKey=" + MS.Internal.PresentationFramework.BuildInfo.WCP_PUBLIC_KEY_STRING)]
