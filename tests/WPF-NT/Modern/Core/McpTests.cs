// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MS.Internal.WpfNt.Automation;
using MS.Internal.WpfNt.Mcp;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The MCP agent's engine, input, tools, modal detection and script language (docs/MCP.md), in process on the headless
/// platform. tests/mcp/run.sh drives the same through the pipe, the CLI and the stdio server.
/// </summary>
public sealed class McpTests : ModernTest
{
    /// <summary>A form: names, texts, a list, a tree, a grid with an attached property.</summary>
    private (HeadlessWindow Window, Button Ok, TextBox Name, ListBox List, TreeView Tree, TextBlock Status) Form()
    {
        var status = new TextBlock { Name = "status", Text = "Ready" };
        var name = new TextBox { Name = "nameBox", Width = 160 };
        var ok = new Button { Name = "okButton", Content = "_OK", Width = 80, Height = 26 };
        ok.Click += (_, _) => status.Text = "Hello, " + name.Text;
        var list = new ListBox { Name = "fruitList", Height = 80, ItemsSource = new[] { "Apple", "Banana", "Cherry" } };
        var tree = new TreeView { Name = "tree", Height = 80 };
        var parent = new TreeViewItem { Header = "Documents" };
        parent.Items.Add(new TreeViewItem { Header = "Letters" });
        parent.Items.Add(new TreeViewItem { Header = "Reports" });
        tree.Items.Add(parent);
        var grid = new Grid { Name = "grid" };
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        var cell = new Border { Name = "cell" };
        grid.Children.Add(cell);
        var panel = new StackPanel { Children = { status, name, ok, list, tree, grid } };
        HeadlessWindow window = Host(panel, 400, 360);
        return (window, ok, name, list, tree, status);
    }

    /// <summary>
    /// Runs <paramref name="work"/> off the UI thread (as the pipe does) while the UI thread runs a frame; a modal
    /// dialog the work opens runs its frame inside this one.
    /// </summary>
    internal static T Drive<T>(Func<Task<T>> work, int timeoutMs = 30000)
    {
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        Task<T> task = Task.Run(work);
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(Budget(timeoutMs)), DispatcherPriority.Normal, (s, _) =>
        {
            ((DispatcherTimer)s).Stop();
            frame.Continue = false;
        }, dispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
        True(task.IsCompleted, "the work ended within its time");
        return task.GetAwaiter().GetResult();
    }

    internal static JsonObject Call(string tool, JsonObject args) => Drive(() => McpTools.CallAsync(tool, args));

    [Test]
    public void Script_Split_QuotesAndSteps()
    {
        List<string> parts = McpScript.Split("expect-text \"Customer name\" Alfreds  Futterkiste");
        Equal(4, parts.Count);
        Equal("Customer name", parts[1]);
        Equal("Futterkiste", parts[3]);
        List<string> steps = McpScript.Steps(["# a comment", "", "  click OK  ", "key Enter"]);
        Equal(2, steps.Count);
        Equal("click OK", steps[0]);
    }

    [Test]
    public void Engine_Find_ByNameTextTypePathAndId()
    {
        (_, Button ok, TextBox name, ListBox list, _, _) = Form();
        Window window = Window.GetWindow(ok);
        window.Name = "mainWindow";
        True(McpEngine.Find("okButton") == ok, "by name");
        True(McpEngine.Find("OK") == ok, "by text, without the access key's underscore");
        True(McpEngine.Find("type:TextBox") == name, "by type");
        True(McpEngine.Find("type:Selector") == list, "by a base type");
        True(McpEngine.Find("mainWindow/nameBox") == name, "by path");
        string id = McpEngine.IdOf(ok);
        True(McpEngine.Find("#" + id) == ok, "by id");
        Equal(id, McpEngine.IdOf(ok));
        True(McpEngine.Find("mainWindow") == window, "a window by name");
        True(McpEngine.Find("Banana") is ListBoxItem, "an item container by its text (before the text in its template)");
        try
        {
            McpEngine.Find("nothing here");
            True(false, "throws for nothing");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("nothing is named or labelled", StringComparison.Ordinal), ex.Message);
        }
    }

    [Test]
    public void Engine_Properties_PathsDependencyAndAttached()
    {
        (_, Button ok, TextBox name, ListBox list, _, _) = Form();
        Equal("Banana", McpEngine.Text(McpEngine.GetProperty(list, "Items.1")));
        Equal("3", McpEngine.Text(McpEngine.GetProperty(list, "Items.Count")));
        Equal("80", McpEngine.Text(McpEngine.GetProperty(ok, "Width")));

        McpEngine.SetProperty(name, "Text", JsonValue.Create("Ada"));
        Equal("Ada", name.Text);
        McpEngine.SetProperty(name, "Foreground", JsonValue.Create("Red"));
        Equal(Colors.Red, ((SolidColorBrush)name.Foreground).Color);
        McpEngine.SetProperty(name, "Margin", JsonValue.Create("1,2,3,4"));
        Equal(new Thickness(1, 2, 3, 4), name.Margin);
        McpEngine.SetProperty(name, "Margin.Left", JsonValue.Create(9));
        Equal(9.0, name.Margin.Left);
        McpEngine.SetProperty(ok, "IsEnabled", JsonValue.Create(false));
        True(!ok.IsEnabled, "a boolean");

        var cell = (Border)McpEngine.Find("cell");
        McpEngine.SetProperty(cell, "(Grid.Row)", JsonValue.Create(1));
        Equal(1, Grid.GetRow(cell));
        Equal("1", McpEngine.Text(McpEngine.GetProperty(cell, "(Grid.Row)")));
        Equal("#FFFF0000", McpEngine.ToJson(name.Foreground)?.ToString());
    }

    [Test]
    public void Select_ListAndTree_ByTheirOwnActions()
    {
        (_, _, _, ListBox list, TreeView tree, _) = Form();
        Call("invoke", new JsonObject { ["target"] = "fruitList", ["action"] = "select", ["value"] = "Cherry" });
        Equal(2, list.SelectedIndex);
        Call("invoke", new JsonObject { ["target"] = "fruitList", ["action"] = "select", ["value"] = 0 });
        Equal(0, list.SelectedIndex);
        Call("invoke", new JsonObject { ["target"] = "tree", ["action"] = "select", ["value"] = "Documents/Reports" });
        DoEvents();
        Equal("Reports", ((TreeViewItem)tree.SelectedItem).Header);
        Call("run", new JsonObject { ["script"] = "select tree 0/0" });
        Equal("Letters", ((TreeViewItem)tree.SelectedItem).Header);
    }

    [Test]
    public void Input_Click_Typing_AndTheSimulatedState()
    {
        (_, Button ok, TextBox name, _, _, TextBlock status) = Form();
        McpTools.Click(name, doubleClick: false);
        DoEvents();
        True(name.IsKeyboardFocused, "a click focuses the text box");
        PlatformAutomationInput.Type(PlatformAutomationInput.ActiveSource(), "Grace Hopper");
        DoEvents();
        Equal("Grace Hopper", name.Text);
        McpTools.Click(ok, doubleClick: false);
        DoEvents();
        Equal("Hello, Grace Hopper", status.Text);

        // Keys held by simulated input: Keyboard.Modifiers reports them until they are released.
        PlatformAutomationInput.KeyDown(PlatformAutomationInput.ActiveSource(), PlatformAutomationInput.ParseKeys("Shift"));
        True((Keyboard.Modifiers & ModifierKeys.Shift) != 0, "Shift held");
        PlatformAutomationInput.KeyUp(PlatformAutomationInput.ActiveSource(), PlatformAutomationInput.ParseKeys("Shift"));
        True((Keyboard.Modifiers & ModifierKeys.Shift) == 0, "Shift released");
        PlatformAutomationInput.WithModifiers(ModifierKeys.Control, () => True((Keyboard.Modifiers & ModifierKeys.Control) != 0, "Control held during the action"));
        True((Keyboard.Modifiers & ModifierKeys.Control) == 0, "Control released after it");

        // A button held: Mouse reports it; the pointer position is the simulated one.
        PlatformAutomationInput.WindowPoint point = PlatformAutomationInput.At(ok);
        PlatformAutomationInput.Down(point, global::WpfNt.Platform.Windowing.PointerButton.Left);
        Equal(MouseButtonState.Pressed, Mouse.LeftButton);
        (int x, int y) = global::WpfNt.Platform.Input.InputState.CursorPosition;
        Equal(point.ScreenDevice.X, x);
        Equal(point.ScreenDevice.Y, y);
        PlatformAutomationInput.Up(point, global::WpfNt.Platform.Windowing.PointerButton.Left);
        Equal(MouseButtonState.Released, Mouse.LeftButton);
        global::WpfNt.Platform.Input.InputState.ResetSimulated();
        True(!global::WpfNt.Platform.Input.InputState.HasSimulatedInput, "nothing held after a reset");

        Equal("Control+Shift+Tab", PlatformAutomationInput.ParseKeys("ctrl+shift+tab").ToString());
        Equal(Key.Escape, PlatformAutomationInput.ParseKeys("Esc").Key);
    }

    [Test]
    public void Tools_TreeFindPropsAndScreenshot()
    {
        (_, Button ok, _, _, _, _) = Form();
        DoEvents();
        JsonObject tree = Call("tree", new JsonObject { ["depth"] = 30 });
        True(tree.ToJsonString().Contains("\"name\":\"okButton\"", StringComparison.Ordinal), "the logical tree has the button");
        JsonObject visual = Call("tree", new JsonObject { ["target"] = "okButton", ["visual"] = true });
        True(visual.ToJsonString().Contains("ContentPresenter", StringComparison.Ordinal), "the visual tree has the template");
        JsonObject found = Call("find", new JsonObject { ["selector"] = "type:ListBoxItem", ["all"] = true });
        Equal(3, global::WpfNt.Mcp.McpWire.Int(found["count"]));
        JsonObject props = Call("props_get", new JsonObject { ["target"] = "okButton", ["paths"] = new JsonArray("Content", "Width") });
        Equal("_OK", props["values"]?["Content"]?["text"]?.ToString());
        JsonObject set = Call("props_set", new JsonObject { ["target"] = "nameBox", ["path"] = "Text", ["value"] = "Linus" });
        Equal("Linus", set["value"]?.ToString());
        JsonObject click = Call("invoke", new JsonObject { ["target"] = "okButton", ["action"] = "click" });
        Equal("click", click["done"]?.ToString());
        Equal("Hello, Linus", ((TextBlock)McpEngine.Find("status")).Text);

        JsonObject audit = Call("audit", new JsonObject { ["rules"] = new JsonArray("missing_name", "low_contrast") });
        True(audit["issues"] is JsonArray, "the audit lists its issues");
        True(((JsonArray)audit["issues"]!).All(i => i!["rule"]!.ToString() is "missing_name" or "low_contrast"), "only the rules asked for");
        True(!audit.ToJsonString().Contains("okButton", StringComparison.Ordinal), "the named OK button passes");

        JsonObject shot = Call("screenshot", []);
        byte[] png = Convert.FromBase64String(shot["image"]!["data"]!.ToString());
        True(png.Length > 100 && png[1] == (byte)'P' && png[2] == (byte)'N' && png[3] == (byte)'G', "a PNG");
        True(global::WpfNt.Mcp.McpWire.Int(shot["width"]) >= 400, "the window's width and a margin");
        JsonObject element = Call("screenshot", new JsonObject { ["target"] = "okButton" });
        Equal(80, global::WpfNt.Mcp.McpWire.Int(element["width"]));
        True(global::WpfNt.Mcp.McpWire.Int(element["height"]) is 26 or 27, "the pixel rows the element covers (it may start between two)");
        _ = ok;
    }

    [Test]
    public void Modal_ShowDialog_AnswersAndTheNextCallsAddressTheDialog()
    {
        bool? result = null;
        var open = new Button { Name = "openButton", Content = "Open", Width = 80, Height = 26 };
        Window owner = null;
        open.Click += (_, _) =>
        {
            var ok = new Button { Name = "dialogOk", Content = "Fine", IsDefault = true, Width = 80, Height = 26 };
            var more = new Button { Name = "moreButton", Content = "More", Width = 80, Height = 26 };
            var dialog = new Window { Name = "dialogWindow", Title = "A dialog", Owner = owner, Width = 200, Height = 120, Content = new StackPanel { Children = { ok, more } } };
            ok.Click += (_, _) => dialog.DialogResult = true;
            more.Click += (_, _) => new Window { Name = "innerWindow", Title = "Inner", Owner = dialog, Width = 120, Height = 80, Content = new Button { Name = "innerOk", Content = "Close", IsCancel = true } }.ShowDialog();
            result = dialog.ShowDialog();
        };
        Host(new StackPanel { Children = { open } }, 300, 200);
        owner = Window.GetWindow(open);

        JsonObject[] answers = Drive(async () =>
        {
            JsonObject opened = await McpTools.CallAsync("invoke", new JsonObject { ["target"] = "openButton", ["action"] = "click" });
            JsonObject windows = await McpTools.CallAsync("windows_list", []);
            JsonObject inner = await McpTools.CallAsync("invoke", new JsonObject { ["target"] = "moreButton", ["action"] = "click" });
            JsonObject escape = await McpTools.CallAsync("keyboard", new JsonObject { ["keys"] = "Escape" });
            JsonObject waited = await McpTools.CallAsync("wait", new JsonObject { ["for"] = "no_window", ["target"] = "innerWindow", ["timeout"] = 5000 });
            JsonObject closed = await McpTools.CallAsync("invoke", new JsonObject { ["target"] = "dialogOk", ["action"] = "click" });
            return new[] { opened, windows, inner, escape, waited, closed };
        });

        Equal("dialogWindow", answers[0]["modal"]?["name"]?.ToString());
        True(answers[1].ToJsonString().Contains("\"kind\":\"dialog\"", StringComparison.Ordinal), "windows_list shows the dialog");
        Equal("innerWindow", answers[2]["modal"]?["name"]?.ToString());
        Equal("no_window", answers[4]["condition"]?.ToString());
        Equal("click", answers[5]["done"]?.ToString());
        DoEvents();
        Equal<bool?>(true, result);
    }

    [Test]
    public void Modal_NestedFrameWithoutAWindow_IsAModalLoop()
    {
        bool ended = false;
        var start = new Button { Name = "frameButton", Content = "Frame", Width = 80, Height = 26 };
        start.Click += (_, _) =>
        {
            var frame = new DispatcherFrame();
            new DispatcherTimer(TimeSpan.FromMilliseconds(800), DispatcherPriority.Normal, (s, _) =>
            {
                ((DispatcherTimer)s).Stop();
                frame.Continue = false;
            }, Dispatcher.CurrentDispatcher);
            Dispatcher.PushFrame(frame);
            ended = true;
        };
        Host(new StackPanel { Children = { start } }, 200, 100);
        JsonObject answer = Call("invoke", new JsonObject { ["target"] = "frameButton", ["action"] = "click" });
        Equal("modal-loop", answer["modal"]?["type"]?.ToString());
        DoEvents(1200);
        True(ended, "the frame ended by itself");
    }

    [Test]
    public void Script_RunTool_CommandsFailuresAndModal()
    {
        (_, _, _, _, _, TextBlock status) = Form();
        var dialogButton = new Button { Name = "dialogButton", Content = "Dialog" };
        dialogButton.Click += (_, _) =>
        {
            var ok = new Button { Name = "closeButton", Content = "Close", IsDefault = true };
            var dialog = new Window { Name = "scriptDialog", Title = "Script dialog", Width = 160, Height = 100, Content = ok };
            ok.Click += (_, _) => dialog.DialogResult = true;
            status.Text = "Dialog: " + dialog.ShowDialog();
        };
        ((StackPanel)status.Parent).Children.Add(dialogButton);
        DoEvents();

        const string script = """
            # A form, a dialog, a failure.
            set nameBox Ada
            click okButton
            expect status Text Hello, Ada
            select fruitList Banana
            expect fruitList SelectedIndex 1
            click dialogButton
            expect-window scriptDialog
            click closeButton
            expect-no-window scriptDialog
            expect status Text Dialog: True
            expect status Text nope
            print fruitList Items.Count
            """;
        JsonObject result = Drive(() => McpScript.RunToolAsync(new JsonObject { ["script"] = script }), 60000);
        Equal(12, global::WpfNt.Mcp.McpWire.Int(result["steps"]));
        Equal(1, global::WpfNt.Mcp.McpWire.Int(result["failed"]));
        JsonArray steps = (JsonArray)result["results"]!;
        Equal("false", steps[10]!["ok"]!.ToJsonString());
        True(steps[10]!["error"]!.ToString().Contains("expected 'nope'", StringComparison.Ordinal), steps[10]!["error"]!.ToString());
        Equal("fruitList.Items.Count = 3", steps[11]!["message"]?.ToString());

        JsonObject stopped = Drive(() => McpScript.RunToolAsync(new JsonObject { ["script"] = "expect status Text nope\nclick okButton", ["stop_on_error"] = true }));
        Equal(1, ((JsonArray)stopped["results"]!).Count);
    }

    [Test]
    public void ScriptOptions_ParsedAndLeftOutOfTheArguments()
    {
        string file = Path.Combine(Path.GetTempPath(), $"wpfnt-mcp-{Environment.ProcessId}.script");
        File.WriteAllText(file, "# steps\nclick OK\n\nkey Enter\n");
        try
        {
            string[] args = ["first", "--script", file, "--do", "expect-title A", "--out=/tmp/x", "--stay", "--timeout", "30", "last"];
            McpStartup.ScriptOptions options = McpStartup.ScriptOptions.Parse(args, out List<int> used);
            True(options is not null, "parsed");
            Equal(3, options.Steps.Count);
            Equal("expect-title A", options.Steps[2]);
            True(options.Stay, "--stay");
            Equal(30, options.TimeoutSeconds);
            Equal("/tmp/x", options.OutDirectory);
            Equal(8, used.Count);
            Equal("first last", string.Join(" ", McpStartup.WithoutScriptOptions(args)));

            // Without --script, --do or --shot, --out and --timeout are the application's own.
            string[] own = ["--out", "folder", "--timeout", "3"];
            True(McpStartup.ScriptOptions.Parse(own, out _) is null, "not a script run");
            Equal(4, McpStartup.WithoutScriptOptions(own).Length);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    public void Display_HeadlessScreensAndScaleAtRunTime()
    {
        (HeadlessWindow window, _, _, _, _, _) = Form();
        double before = window.Scale;
        try
        {
            JsonObject changed = Call("display", new JsonObject { ["scale"] = 2 });
            Equal(2.0, window.Scale);
            Equal(2, global::WpfNt.Mcp.McpWire.Int(changed["window_scale"]));
            Equal(2.0, Platform.Screens.All[0].Scale);
            Call("display", new JsonObject { ["screens"] = new JsonArray(
                new JsonObject { ["x"] = 0, ["y"] = 0, ["width"] = 1280, ["height"] = 800, ["scale"] = 1 },
                new JsonObject { ["x"] = 1280, ["y"] = 0, ["width"] = 1920, ["height"] = 1080, ["scale"] = 1.5 }) });
            Equal(2, Platform.Screens.All.Count);
            Equal(1280, Platform.Screens.All[1].Bounds.X);
        }
        finally
        {
            Call("display", new JsonObject { ["scale"] = before });
            Platform.SetScreens(new global::WpfNt.Platform.Screen(new global::WpfNt.Platform.PixelRect(0, 0, 1920, 1080), new global::WpfNt.Platform.PixelRect(0, 0, 1920, 1040), before, true));
        }
    }

    [Test]
    public void MessageBox_Async_DescribedInOpened_AndAnsweredByButtonId()
    {
        var status = new TextBlock { Name = "status", Text = "Ready" };
        var ask = new Button { Name = "askButton", Content = "Ask", Width = 80, Height = 26 };
        ask.Click += async (_, _) =>
        {
            MessageBoxResult answer = await MessageBox.ShowAsync("Delete 3 files?", "Confirm", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            status.Text = "Asked: " + answer;
        };
        Host(new StackPanel { Children = { status, ask } }, 300, 120);

        JsonObject clicked = Call("invoke", new JsonObject { ["target"] = "askButton", ["action"] = "click" });
        True(clicked["modal"] is null, "no nested frame: not \"modal\"");
        JsonObject opened = (JsonObject)((JsonArray)clicked["opened"]!)[0]!;
        Equal("true", opened["modal"]?.ToJsonString());
        JsonObject box = (JsonObject)opened["message_box"]!;
        Equal("Confirm", box["caption"]?.ToString());
        Equal("Delete 3 files?", box["text"]?.ToString());
        Equal("Question", box["icon"]?.ToString());
        JsonArray buttons = (JsonArray)box["buttons"]!;
        Equal("Yes,No,Cancel", string.Join(",", buttons.Select(b => b!["result"]!.ToString())));
        Equal("true", buttons[1]!["default"]?.ToJsonString());
        Equal("true", buttons[2]!["cancel"]?.ToJsonString());
        True(buttons[0]!["default"] is null && buttons[0]!["cancel"] is null, "Yes is neither");

        // windows_list describes it the same way.
        True(Call("windows_list", []).ToJsonString().Contains("\"message_box\"", StringComparison.Ordinal), "windows_list has the message box");

        JsonObject answered = Call("invoke", new JsonObject { ["target"] = "#" + buttons[1]!["id"], ["action"] = "click" });
        True(answered["closed"] is JsonArray { Count: 1 }, "the message box closed");
        DoEvents();
        Equal("Asked: No", status.Text);
    }

    [Test]
    public void MessageBox_Blocking_AnswersModalWithItsDetails()
    {
        MessageBoxResult result = MessageBoxResult.None;
        var show = new Button { Name = "showButton", Content = "Show", Width = 80, Height = 26 };
        show.Click += (_, _) => result = MessageBox.Show(Window.GetWindow(show), "Saved", "Info", MessageBoxButton.OKCancel, MessageBoxImage.Information);
        Host(new StackPanel { Children = { show } }, 300, 120);

        JsonObject[] answers = Drive(async () =>
        {
            JsonObject modal = await McpTools.CallAsync("invoke", new JsonObject { ["target"] = "showButton", ["action"] = "click" });
            string ok = modal["modal"]!["message_box"]!["buttons"]![0]!["id"]!.ToString();
            JsonObject closed = await McpTools.CallAsync("invoke", new JsonObject { ["target"] = "#" + ok, ["action"] = "click" });
            return new[] { modal, closed };
        });

        JsonObject box = (JsonObject)answers[0]["modal"]!["message_box"]!;
        Equal("Info", box["caption"]?.ToString());
        Equal("Saved", box["text"]?.ToString());
        Equal("Information", box["icon"]?.ToString());
        Equal("OK,Cancel", string.Join(",", ((JsonArray)box["buttons"]!).Select(b => b!["result"]!.ToString())));
        Equal("true", box["buttons"]![0]!["default"]?.ToJsonString());
        DoEvents();
        Equal(MessageBoxResult.OK, result);
    }

    [Test]
    public void Changes_OpenedAddedClosedRemoved()
    {
        Window palette = null;
        var note = new Border { Name = "toast", Child = new TextBlock { Text = "Saved" } };
        var panel = new StackPanel();
        var open = new Button { Name = "openButton", Content = "Open", Width = 80, Height = 26 };
        open.Click += (_, _) =>
        {
            palette = new Window { Name = "palette", Title = "Palette", Width = 160, Height = 100, Content = new Button { Name = "paletteOk", Content = "OK", IsDefault = true } };
            palette.Show();
            panel.Children.Add(note);
        };
        var hide = new Button { Name = "hideButton", Content = "Hide", Width = 80, Height = 26 };
        hide.Click += (_, _) => panel.Children.Remove(note);
        panel.Children.Add(open);
        panel.Children.Add(hide);
        Host(panel, 300, 160);

        // The panel as the window's content: what is added to it is "directly on the window".
        Window host = Window.GetWindow(panel);
        ((Border)host.Content).Child = null;
        host.Content = panel;
        DoEvents();

        JsonObject opened = Call("invoke", new JsonObject { ["target"] = "openButton", ["action"] = "click" });
        JsonObject window = (JsonObject)((JsonArray)opened["opened"]!)[0]!;
        Equal("palette", window["name"]?.ToString());
        True(window["modal"] is null, "a window shown with Show is not modal");
        Equal("true", window["buttons"]![0]!["default"]?.ToJsonString());
        JsonObject added = (JsonObject)((JsonArray)opened["added"]!)[0]!;
        Equal("toast", added["name"]?.ToString());
        Equal("Saved", added["text"]?.ToString());

        JsonObject removed = Call("invoke", new JsonObject { ["target"] = "hideButton", ["action"] = "click" });
        Equal("toast", removed["removed"]![0]!["name"]?.ToString());
        JsonObject closed = Call("invoke", new JsonObject { ["target"] = "palette", ["action"] = "close" });
        Equal("palette", closed["closed"]![0]!["name"]?.ToString());
    }

    [Test]
    public void Lookup_ShownElementsWinOverHiddenOnes()
    {
        var hidden = new TextBox { Name = "dup", Text = "hidden" };
        var shown = new TextBox { Name = "dup", Text = "shown" };
        var page = new StackPanel { Visibility = Visibility.Collapsed, Children = { hidden } };
        Host(new StackPanel { Children = { page, shown } }, 300, 120);
        True(McpEngine.Find("dup") == shown, "the text box on screen, not the hidden page's");
        Equal(2, McpEngine.FindAll("dup").Count);
        True(McpEngine.FindAll("dup")[1] == hidden, "the hidden one after it");
    }
}
