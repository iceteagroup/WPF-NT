// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MS.Internal.WpfNt.Mcp;
using global::WpfNt.Mcp;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The application's options and hooks (Application.EnableMcp(McpOptions), docs/MCP.md, "Hooks"): refusing, handling,
/// changed arguments, a redacted result, failing hooks (closed), the audit trail, read-only and published-only actions.
/// In process, headless.
/// </summary>
public sealed class McpHooksTests : ModernTest
{
    private static JsonObject Call(string tool, JsonObject args) => McpTests.Call(tool, args);

    private static string Fails(string tool, JsonObject args)
    {
        try
        {
            Call(tool, args);
        }
        catch (McpToolException ex)
        {
            return ex.Message;
        }

        throw new InvalidOperationException(tool + " did not fail");
    }

    private static void With(McpOptions options, Action test)
    {
        McpOptions saved = McpAgent.Options;
        McpAgent.Options = options;
        try
        {
            test();
        }
        finally
        {
            McpAgent.Options = saved;
        }
    }

    private TextBox Form()
    {
        var box = new TextBox { Name = "secretBox", Width = 150, Text = "1234" };
        var view = new HookView { Name = "hookView", Children = { box, new TextBox { Name = "publicBox", Width = 150, Text = "hello" } } };
        Host(view, 300, 120);
        return box;
    }

    /// <summary>A panel with a published action and a public method that is not one.</summary>
    public sealed class HookView : StackPanel
    {
        [System.Windows.Automation.AutomationAction("Says hello.")]
        public string Hello() => "hello";

        public string Other() => "other";
    }

    [Test]
    public void BeforeCall_RefusesOnTheUIThread_AndAfterCallSeesIt()
    {
        TextBox box = Form();
        var audit = new List<string>();
        bool onUIThread = false;
        With(new McpOptions
        {
            BeforeCall = call =>
            {
                onUIThread = Dispatcher.CurrentDispatcher == box.Dispatcher;
                if (call.Tool == "props_set" && McpWire.Text(call.Arguments["target"]) == "secretBox")
                {
                    call.Refuse("the PIN is private");
                }
            },
            AfterCall = result => audit.Add($"{result.CallId}:{result.Tool}:{result.Outcome}:{result.Client}"),
        }, () =>
        {
            string error = Fails("props_set", new JsonObject { ["target"] = "secretBox", ["path"] = "Text", ["value"] = "0000" });
            True(error.Contains("refused by the application: the PIN is private", StringComparison.Ordinal), error);
            Equal("1234", box.Text);
            Call("props_set", new JsonObject { ["target"] = "publicBox", ["path"] = "Text", ["value"] = "world" });
        });

        True(onUIThread, "the hook runs on the UI thread");
        Equal(2, audit.Count);
        True(audit[0].EndsWith(":props_set:refused:script", StringComparison.Ordinal), audit[0]);
        True(audit[1].EndsWith(":props_set:ran:script", StringComparison.Ordinal), audit[1]);
    }

    [Test]
    public void BeforeCall_HandlesAndChangesArguments()
    {
        TextBox box = Form();
        With(new McpOptions
        {
            BeforeCall = call =>
            {
                if (call.Tool == "app_info")
                {
                    call.Handled = true;
                    call.Result = new JsonObject { ["answered"] = "by the application" };
                }
                else if (call.Tool == "props_set")
                {
                    call.Arguments["value"] = "changed";
                }
            },
        }, () =>
        {
            Equal("by the application", McpWire.Text(Call("app_info", [])["answered"]));
            Call("props_set", new JsonObject { ["target"] = "secretBox", ["path"] = "Text", ["value"] = "asked" });
            Equal("changed", box.Text);
        });
    }

    [Test]
    public void AfterCall_RedactsReplacesAndFails()
    {
        Form();
        With(new McpOptions
        {
            AfterCall = result =>
            {
                if (result.Tool == "props_get" && result.Result?["values"]?["Text"] is JsonObject text && McpWire.Text(text["value"]) == "1234")
                {
                    text["value"] = "****";
                    text["text"] = "****";
                }
                else if (result.Tool == "props_get" && result.Error is not null)
                {
                    result.Result = new JsonObject { ["matches"] = new JsonArray(), ["note"] = "nothing" };
                    result.Error = null;
                }
                else if (result.Tool == "windows_list")
                {
                    result.Error = "not today";
                }
            },
        }, () =>
        {
            Equal("****", McpWire.Text(Call("props_get", new JsonObject { ["target"] = "secretBox", ["path"] = "Text" })["values"]!["Text"]!["value"]));
            Equal("nothing", McpWire.Text(Call("props_get", new JsonObject { ["target"] = "noSuchElement", ["path"] = "Text" })["note"]));
            Equal("not today", Fails("windows_list", []));
        });
    }

    [Test]
    public void FailingHooks_FailClosed()
    {
        TextBox box = Form();
        With(new McpOptions { BeforeCall = _ => throw new InvalidOperationException("broken") }, () =>
        {
            string error = Fails("props_set", new JsonObject { ["target"] = "secretBox", ["path"] = "Text", ["value"] = "0000" });
            True(error.Contains("BeforeCall hook failed: InvalidOperationException: broken", StringComparison.Ordinal), error);
            Equal("1234", box.Text);
        });
        With(new McpOptions { AfterCall = _ => throw new InvalidOperationException("broken") }, () =>
        {
            string error = Fails("app_info", []);
            True(error.Contains("AfterCall hook failed", StringComparison.Ordinal), error);
        });
    }

    [Test]
    public void Run_EveryStepAndTheRunThroughTheHooks()
    {
        Form();
        var audit = new List<string>();
        With(new McpOptions
        {
            BeforeCall = call =>
            {
                if (call.Tool == "invoke")
                {
                    call.Refuse("no clicks");
                }
            },
            AfterCall = result => audit.Add(result.Tool + ":" + result.Outcome),
        }, () =>
        {
            JsonObject run = Call("run", new JsonObject
            {
                ["steps"] = new JsonArray(
                    new JsonObject { ["tool"] = "props_set", ["args"] = new JsonObject { ["target"] = "publicBox", ["path"] = "Text", ["value"] = "x" } },
                    new JsonObject { ["tool"] = "invoke", ["args"] = new JsonObject { ["target"] = "publicBox", ["action"] = "click" } }),
            });
            Equal(1, McpWire.Int(run["failed"]));

            // A script is one call.
            Call("run", new JsonObject { ["script"] = "set publicBox y\nexpect publicBox Text y" });
        });

        Equal("props_set:ran,invoke:refused,run:ran,run:ran", string.Join(",", audit));
    }

    [Test]
    public void Options_ReadOnlyAndPublishedActionsOnly()
    {
        TextBox box = Form();
        var outcomes = new List<string>();
        With(new McpOptions { ReadOnly = true, AfterCall = r => outcomes.Add(r.Outcome) }, () =>
        {
            string error = Fails("props_set", new JsonObject { ["target"] = "secretBox", ["path"] = "Text", ["value"] = "0000" });
            True(error.Contains("read-only", StringComparison.Ordinal), error);
            Equal("1234", box.Text);
            Call("tree", new JsonObject { ["target"] = "hookView" });
        });
        Equal("refused,ran", string.Join(",", outcomes));

        Equal("other", McpWire.Text(Call("invoke", new JsonObject { ["target"] = "hookView", ["action"] = "Other" })["result"]));
        With(new McpOptions { PublishedActionsOnly = true }, () =>
        {
            True(Fails("invoke", new JsonObject { ["target"] = "hookView", ["action"] = "Other" }).Contains("PublishedActionsOnly", StringComparison.Ordinal), "refused");
            Equal("hello", McpWire.Text(Call("invoke", new JsonObject { ["target"] = "hookView", ["action"] = "Hello" })["result"]));
        });
    }
}
