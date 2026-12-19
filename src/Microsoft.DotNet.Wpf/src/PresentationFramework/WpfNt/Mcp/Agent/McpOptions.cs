// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Text.Json.Nodes;

namespace System.Windows
{
    /// <summary>
    /// WPF NT: how an application takes part in MCP (<see cref="Application.EnableMcp(McpOptions)"/>, docs/MCP.md): its
    /// name, what an agent may do, and the hooks that see every call. The restrictions add to those of the switches and
    /// environment variables (WPF_NT_MCP_READONLY...): whichever asks for one, it holds; neither side lifts the other's.
    /// </summary>
    public sealed class McpOptions
    {
        /// <summary>The name the application registers under (default: the name of the entry assembly).</summary>
        public string? Name { get; init; }

        /// <summary>The agent may only read: no props_set, invoke, mouse, keyboard, display or run.</summary>
        public bool ReadOnly { get; init; }

        /// <summary>
        /// invoke runs only the actions (those the application published with [AutomationAction] or IAutomationActions,
        /// the controls' and input), not any other public method of an element.
        /// </summary>
        public bool PublishedActionsOnly { get; init; }

        /// <summary>
        /// Called before every MCP call, on the UI thread (docs/MCP.md, "Hooks"): it may change the arguments, refuse the
        /// call (<see cref="McpCall.Refuse"/>) or answer it itself (<see cref="McpCall.Handled"/>). While it runs no
        /// other call starts, so it may ask the user. If it throws, the call is refused.
        /// </summary>
        public Action<McpCall>? BeforeCall { get; init; }

        /// <summary>
        /// Called after every MCP call, also one that was refused or handled, on the UI thread (docs/MCP.md, "Hooks"): to
        /// audit it, and to replace its answer (<see cref="McpCallResult.Result"/>, <see cref="McpCallResult.Error"/>).
        /// If it throws, the call fails.
        /// </summary>
        public Action<McpCallResult>? AfterCall { get; init; }
    }

    /// <summary>
    /// WPF NT: an MCP call before it runs (<see cref="McpOptions.BeforeCall"/>, docs/MCP.md, "Hooks"): the tool and its
    /// arguments, which the hook may change; it may also refuse the call (<see cref="Refuse"/>) or answer it itself
    /// (<see cref="Handled"/> and <see cref="Result"/>).
    /// </summary>
    public sealed class McpCall
    {
        internal McpCall(long callId, string tool, JsonObject arguments, string client, DateTime time)
        {
            CallId = callId;
            Tool = tool;
            Arguments = arguments;
            Client = client;
            Time = time;
        }

        /// <summary>The number of the call in this process (the same in <see cref="McpCallResult.CallId"/>).</summary>
        public long CallId { get; }

        /// <summary>The tool: app_info, tree, props_set, invoke, screenshot... (docs/MCP.md, "Tools"); "exit" when asked to end.</summary>
        public string Tool { get; }

        /// <summary>The arguments of the call. A handler may change them: the call runs with what it leaves.</summary>
        public JsonObject Arguments { get; }

        /// <summary>Who called: the client named when it connected ("wpf-nt 1.0.0"), or "bridge".</summary>
        public string Client { get; }

        /// <summary>When the call arrived (UTC).</summary>
        public DateTime Time { get; }

        /// <summary>Set it, with <see cref="Result"/>, to answer the call here: the tool does not run.</summary>
        public bool Handled { get; set; }

        /// <summary>The answer of a handled call (an empty object when it is not set).</summary>
        public JsonObject? Result { get; set; }

        /// <summary>Why the call was refused, or <see langword="null"/>.</summary>
        public string? RefusalReason { get; private set; }

        /// <summary>Refuses the call: the caller receives an error with <paramref name="reason"/>; the tool does not run.</summary>
        public void Refuse(string reason) => RefusalReason = string.IsNullOrWhiteSpace(reason) ? "refused" : reason;
    }

    /// <summary>
    /// WPF NT: an MCP call after it ran, was refused or was handled (<see cref="McpOptions.AfterCall"/>, docs/MCP.md,
    /// "Hooks"): what it answered, which a handler may replace.
    /// </summary>
    public sealed class McpCallResult
    {
        internal McpCallResult(long callId, string tool, JsonObject arguments, string client, DateTime time, TimeSpan duration, JsonObject? result, string? error, string outcome)
        {
            CallId = callId;
            Tool = tool;
            Arguments = arguments;
            Client = client;
            Time = time;
            Duration = duration;
            Result = result;
            Error = error;
            Outcome = outcome;
        }

        /// <summary>The number of the call in this process (the same as in <see cref="McpCall.CallId"/>).</summary>
        public long CallId { get; }

        /// <summary>The tool.</summary>
        public string Tool { get; }

        /// <summary>The arguments the call ran with (after <see cref="McpOptions.BeforeCall"/>).</summary>
        public JsonObject Arguments { get; }

        /// <summary>Who called.</summary>
        public string Client { get; }

        /// <summary>When the call arrived (UTC).</summary>
        public DateTime Time { get; }

        /// <summary>How long it took, the hook before it included.</summary>
        public TimeSpan Duration { get; }

        /// <summary>"ran", "handled" (answered by BeforeCall) or "refused" (by BeforeCall, or the read-only mode).</summary>
        public string Outcome { get; }

        /// <summary>
        /// The answer (<see langword="null"/> when the call failed). A handler may replace or change it (remove a picture,
        /// data the agent must not see); set it to answer a failed call after all.
        /// </summary>
        public JsonObject? Result { get; set; }

        /// <summary>Why the call failed, or <see langword="null"/>. A handler may set it: the caller then receives this error.</summary>
        public string? Error { get; set; }
    }
}
