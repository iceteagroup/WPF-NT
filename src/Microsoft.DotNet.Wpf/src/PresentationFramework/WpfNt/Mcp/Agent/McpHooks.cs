// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// Runs every MCP call through the application's hooks (<see cref="McpOptions.BeforeCall"/>,
    /// <see cref="McpOptions.AfterCall"/>; docs/MCP.md, "Hooks"): before, they may change the arguments, refuse the call
    /// or answer it; after, they see the answer and may replace it. Both on the UI thread. A call waits while the
    /// "before" hook of another runs, so that no call gets past a hook that asks the user (it cannot click the question
    /// away). Fails closed: a hook that throws refuses (before) or fails (after) the call.
    /// </summary>
    internal static class McpHooks
    {
        /// <summary>How long a "before" hook may take (it may ask the user).</summary>
        private static readonly TimeSpan s_hookTimeout = TimeSpan.FromMinutes(10);

        /// <summary>A refused call (BeforeCall, or a policy of the application).</summary>
        internal const int Refused = -32004;

        private static readonly SemaphoreSlim s_before = new(1, 1);
        private static readonly AsyncLocal<string?> s_client = new();
        private static long s_lastId;

        /// <summary>Who makes the calls of the current flow (a connection's client; the steps of a run inherit it).</summary>
        internal static string Client => s_client.Value ?? "script";

        internal static void SetClient(string client) => s_client.Value = client;

        internal static async Task<JsonObject> RunAsync(string tool, JsonObject arguments, Func<JsonObject, Task<JsonObject>> call)
        {
            McpOptions options = McpAgent.Options;
            if (options.BeforeCall is null && options.AfterCall is null)
            {
                return await call(arguments).ConfigureAwait(false);
            }

            string client = Client;
            long id = Interlocked.Increment(ref s_lastId);
            DateTime time = DateTime.UtcNow;
            var watch = Stopwatch.StartNew();
            var calling = new McpCall(id, tool, arguments, client, time);

            string outcome = "ran";
            JsonObject? result = null;
            string? error = null;
            int code = McpWire.ToolFailed;

            if (options.BeforeCall is { } before)
            {
                await s_before.WaitAsync().ConfigureAwait(false);
                try
                {
                    await McpUi.RunAsync(() =>
                    {
                        before(calling);
                        return 0;
                    }, s_hookTimeout).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not McpToolException)
                {
                    calling.Refuse($"the application's BeforeCall hook failed: {ex.GetType().Name}: {ex.Message}");
                }
                catch (McpToolException ex)
                {
                    calling.Refuse("the application's BeforeCall hook did not finish: " + ex.Message);
                }
                finally
                {
                    s_before.Release();
                }
            }

            if (calling.RefusalReason is { } reason)
            {
                outcome = "refused";
                error = "refused by the application: " + reason;
                code = Refused;
            }
            else if (calling.Handled)
            {
                outcome = "handled";
                result = calling.Result ?? [];
            }
            else
            {
                try
                {
                    result = await call(calling.Arguments).ConfigureAwait(false);
                }
                catch (McpToolException ex)
                {
                    error = ex.Message;
                    code = ex.Code;
                    if (ex.Code == McpWire.ReadOnly)
                    {
                        outcome = "refused";
                    }
                }
            }

            var called = new McpCallResult(id, tool, calling.Arguments, client, time, watch.Elapsed, result, error, outcome);
            if (options.AfterCall is { } after)
            {
                try
                {
                    await McpUi.RunAsync(() =>
                    {
                        after(called);
                        return 0;
                    }, s_hookTimeout).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not McpToolException)
                {
                    throw new McpToolException($"the application's AfterCall hook failed: {ex.GetType().Name}: {ex.Message}");
                }
            }

            if (called.Error is { } failure)
            {
                throw new McpToolException(failure, called.Error == error ? code : McpWire.ToolFailed);
            }

            return called.Result ?? [];
        }
    }
}
