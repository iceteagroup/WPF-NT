// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfNt.Accessibility.AtSpi;
using WpfNt.Platform.DBus;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The AT-SPI2 bridge driven in-process over D-Bus (an in-process bus daemon and a fake registry acting as the
/// assistive technology): the tree, roles, names, states, actions, text, selection, table and events of a window with
/// standard controls, a data grid and a modern control.
/// </summary>
[OnlyOn("Linux")] // AT-SPI2 is the Linux accessibility bus; on macOS the in-process bus waits forever
public sealed class AtSpiBridgeTests : ModernTest
{
    private const string Accessible = "org.a11y.atspi.Accessible";

    /// <summary>The registry and assistive technology: answers Embed and records the events it receives.</summary>
    private sealed class FakeRegistry : IDisposable
    {
        public readonly ConcurrentQueue<string> Events = new();
        public DBusConnection Connection;
        public string App;

        public static async Task<FakeRegistry> StartAsync(string address)
        {
            var registry = new FakeRegistry { Connection = await DBusConnection.ConnectAsync(address) };
            registry.Connection.MethodCallHandler = call => call.Member switch
            {
                "Embed" => DBusMessage.Return(call, "(so)", new object[] { new object[] { call.Sender, new ObjectPath("/org/a11y/atspi/accessible/root") } }),
                "GetRegisteredEvents" => DBusMessage.Return(call, "a(ss)", new List<object> { new object[] { call.Sender, "object:" } }),
                _ => null,
            };
            registry.Connection.SignalReceived += signal =>
            {
                if (signal.Interface?.StartsWith("org.a11y.atspi.Event.", StringComparison.Ordinal) == true)
                {
                    registry.Events.Enqueue($"{signal.Member}:{signal.Values[0]}:{signal.Values[1]}:{signal.Path}");
                }
            };
            await registry.Connection.CallBusAsync("RequestName", "su", "org.a11y.atspi.Registry", 0u);
            return registry;
        }

        public object[] Call(string path, string iface, string member, string signature = "", params object[] args) =>
            Pump(Connection.CallAsync(DBusMessage.MethodCall(App, path, iface, member, signature, args))).Values;

        public object Property(string path, string iface, string name) => ((Variant)Call(path, "org.freedesktop.DBus.Properties", "Get", "ss", iface, name)[0]).Value;

        public void Dispose() => Connection.Dispose();
    }

    /// <summary>Waits for a task while the UI thread keeps running (the bridge asks it for snapshots).</summary>
    private static T Pump<T>(Task<T> task)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(1);
            if (watch.ElapsedMilliseconds > 15000)
            {
                throw new TimeoutException("D-Bus call timed out.");
            }
        }

        return task.GetAwaiter().GetResult();
    }

    private static void Pump(Task task) => Pump(task.ContinueWith(t => { t.GetAwaiter().GetResult(); return 0; }, TaskScheduler.Default));

    private static string PathOf(object reference) => ((ObjectPath)((object[])reference)[1]).Value;

    private sealed record Item(string Name, int Age);

    private sealed class Fixture : IDisposable
    {
        public FakeDBusDaemon Daemon;
        public FakeRegistry Registry;
        public AtSpiBridge Bridge;

        public void Dispose()
        {
            Bridge?.Dispose();
            Registry?.Dispose();
            Daemon?.Dispose();
        }

        /// <summary>The subtree as "role:name" lines (depth-first), with each node's path.</summary>
        public List<(string Line, string Path)> Dump(string path)
        {
            var result = new List<(string, string)>();
            void Walk(string p, int depth)
            {
                string role = (string)Registry.Call(p, Accessible, "GetRoleName")[0];
                string name = (string)Registry.Property(p, Accessible, "Name");
                result.Add(($"{new string(' ', depth * 2)}{role}:{name}", p));
                foreach (object child in (List<object>)Registry.Call(p, Accessible, "GetChildren")[0])
                {
                    Walk(PathOf(child), depth + 1);
                }
            }

            Walk(path, 0);
            return result;
        }

        public string Find(List<(string Line, string Path)> dump, string line) =>
            dump.FirstOrDefault(d => d.Line.TrimStart() == line).Path ?? throw new Exception($"'{line}' not in the tree:\n{string.Join("\n", dump.Select(d => d.Line))}");

        public HashSet<uint> States(string path)
        {
            var words = (List<object>)Registry.Call(path, Accessible, "GetState")[0];
            var states = new HashSet<uint>();
            for (int w = 0; w < words.Count; w++)
            {
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((((uint)words[w]) & (1u << bit)) != 0)
                    {
                        states.Add((uint)((w * 32) + bit));
                    }
                }
            }

            return states;
        }

        public void WaitForEvent(string prefix) => WaitForEvent(prefix, e => e.StartsWith(prefix, StringComparison.Ordinal));

        /// <summary>Waits for a children-added event of an object, at any index (snapshots may add children in any order).</summary>
        public void WaitForChildAdded(string path) =>
            WaitForEvent("ChildrenChanged:add:*:" + path, e => e.StartsWith("ChildrenChanged:add:", StringComparison.Ordinal) && e.EndsWith(":" + path, StringComparison.Ordinal));

        private void WaitForEvent(string description, Func<string, bool> match)
        {
            string prefix = description;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!Registry.Events.Any(match))
            {
                Wait(20);
                if (watch.ElapsedMilliseconds > 5000)
                {
                    throw new Exception($"No event '{prefix}'; got: {string.Join(", ", Registry.Events)}");
                }
            }
        }
    }

    private static Fixture Connect()
    {
        var fixture = new Fixture { Daemon = new FakeDBusDaemon() };
        fixture.Registry = Pump(FakeRegistry.StartAsync(fixture.Daemon.Address));
        fixture.Bridge = new AtSpiBridge { ApplicationName = "AtSpiTests" };
        Pump(fixture.Bridge.ConnectAsync(fixture.Daemon.Address));
        fixture.Registry.App = fixture.Bridge.Bus.UniqueName;
        return fixture;
    }

    private static uint State(AtSpiState state) => (uint)state;

    [Test]
    public void Marshalling_RoundTripsNestedSignatures()
    {
        var writer = new DBusWriter();
        var value = new object[]
        {
            (byte)7, true, (short)-3, 65000, "héllo", new ObjectPath("/a/b"), new Signature("a{sv}"),
            new List<object> { new object[] { "x", new Variant("i", 42) }, new object[] { "y", new Variant("as", new[] { "p", "q" }) } },
            new Dictionary<string, object> { ["k"] = new Variant("d", 2.5) }, 1234567890123L, 3.25,
        };
        const string signature = "ybnisoga(sv)a{sv}xd";
        writer.WriteAll(signature, value);
        var reader = new DBusReader(writer.ToArray(), bigEndian: false);
        object[] read = reader.ReadAll(signature);
        Equal((byte)7, (byte)read[0]);
        Equal(true, (bool)read[1]);
        Equal((short)-3, (short)read[2]);
        Equal(65000, (int)read[3]);
        Equal("héllo", (string)read[4]);
        Equal("/a/b", ((ObjectPath)read[5]).Value);
        Equal("a{sv}", ((Signature)read[6]).Value);
        var structs = (List<object>)read[7];
        Equal(2, structs.Count);
        Equal(42, (int)((Variant)((object[])structs[0])[1]).Value);
        Equal("p,q", string.Join(",", (List<object>)((Variant)((object[])structs[1])[1]).Value));
        Equal(2.5, (double)((Variant)((Dictionary<object, object>)read[8])["k"]).Value);
        Equal(1234567890123L, (long)read[9]);
        Equal(3.25, (double)read[10]);

        var message = DBusMessage.Signal("/org/a11y/atspi/accessible/1", "org.a11y.atspi.Event.Object", "StateChanged", "siiva{sv}", "checked", 1, 0, new Variant("i", 0), new Dictionary<string, object>());
        message.Serial = 9;
        DBusMessage parsed = DBusMessage.Parse(message.Serialize());
        Equal("StateChanged", parsed.Member);
        Equal("/org/a11y/atspi/accessible/1", parsed.Path);
        Equal("checked", (string)parsed.Values[0]);
        Equal(1, (int)parsed.Values[1]);
        Equal(9u, parsed.Serial);

        (string transport, Dictionary<string, string> keys) = DBusConnection.ParseAddress("unix:path=/run/user/1000/at-spi/bus%5f0,guid=abc");
        Equal("unix", transport);
        Equal("/run/user/1000/at-spi/bus_0", keys["path"]);
    }

    [Test]
    public void Tree_RolesNamesStatesAndExtents()
    {
        if (OperatingSystem.IsWindows() && !Socket_Supported())
        {
            return;
        }

        var button = new Button { Content = "OK" };
        var check = new CheckBox { Content = "Remember me" };
        var text = new TextBox { Text = "alice", Width = 160 };
        AutomationProperties.SetName(text, "User name");
        var combo = new ComboBox { ItemsSource = new[] { "Red", "Green" }, SelectedIndex = 0, Width = 120 };
        AutomationProperties.SetName(combo, "Color");
        var list = new ListBox { ItemsSource = new[] { "One", "Two", "Three" }, Height = 70 };
        AutomationProperties.SetName(list, "Numbers");
        var grid = new DataGrid { ItemsSource = new[] { new Item("Ann", 31), new Item("Bob", 42) }, AutoGenerateColumns = true, Height = 90, IsReadOnly = true };
        AutomationProperties.SetName(grid, "People");
        var chip = new ChipLabel { Text = "Urgent", Selectable = true, Closable = true, Width = 110, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
        var panel = new StackPanel { Children = { button, check, text, combo, list, grid, chip } };
        Host(panel, 320, 420);
        Application.Current.Windows.OfType<Window>().Last().Title = "AT-SPI test";

        using Fixture f = Connect();
        object[] children = f.Registry.Call(AtSpiBridge.RootPath, Accessible, "GetChildren");
        True(((List<object>)children[0]).Count >= 1, "the application has a window");
        Equal("AtSpiTests", (string)f.Registry.Property(AtSpiBridge.RootPath, Accessible, "Name"));
        Equal((uint)AtSpiRole.Application, (uint)f.Registry.Call(AtSpiBridge.RootPath, Accessible, "GetRole")[0]);
        Equal("WPF NT", (string)f.Registry.Property(AtSpiBridge.RootPath, "org.a11y.atspi.Application", "ToolkitName"));

        var dump = f.Dump(AtSpiBridge.RootPath);
        string window = f.Find(dump, "frame:AT-SPI test");
        string ok = f.Find(dump, "push button:OK");
        string remember = f.Find(dump, "check box:Remember me");
        string user = f.Find(dump, "entry:User name");
        string color = f.Find(dump, "combo box:Color");
        string numbers = f.Find(dump, "list box:Numbers");
        f.Find(dump, "list item:Two");
        string people = f.Find(dump, "table:People");
        f.Find(dump, "table column header:Name");
        string urgent = f.Find(dump, "toggle button:Urgent");
        True(dump.Any(d => d.Line.TrimStart().StartsWith("push button:Close", StringComparison.Ordinal)), "the chip's close part");

        // Parent and index.
        object[] parent = (object[])((Variant)f.Registry.Call(ok, "org.freedesktop.DBus.Properties", "Get", "ss", Accessible, "Parent")[0]).Value;
        True(PathOf(parent).StartsWith(AtSpiBridge.NodePrefix, StringComparison.Ordinal), "a button's parent is a node");
        Equal(window, PathOf(((List<object>)children[0]).Cast<object>().First(c => PathOf(c) == window)));

        // States.
        HashSet<uint> buttonStates = f.States(ok);
        True(buttonStates.Contains(State(AtSpiState.Enabled)) && buttonStates.Contains(State(AtSpiState.Focusable)) && buttonStates.Contains(State(AtSpiState.Showing)), "button states");
        True(!f.States(remember).Contains(State(AtSpiState.Checked)) && f.States(remember).Contains(State(AtSpiState.Checkable)), "unchecked check box");
        True(f.States(user).Contains(State(AtSpiState.Editable)) && f.States(user).Contains(State(AtSpiState.SingleLine)), "editable entry");
        True(f.States(color).Contains(State(AtSpiState.Collapsed)) && f.States(color).Contains(State(AtSpiState.Expandable)), "collapsed combo box");
        True(f.States(window).Contains(State(AtSpiState.Resizable)), "window states");

        // Extents: screen coordinates of the button match WPF's.
        var extents = (object[])f.Registry.Call(ok, "org.a11y.atspi.Component", "GetExtents", "u", 0u)[0];
        Point screen = button.PointToScreen(new Point(0, 0));
        Near(screen.X, (int)extents[0], 1.5);
        Near(screen.Y, (int)extents[1], 1.5);
        Near(button.ActualWidth, (int)extents[2], 1.5);
        var windowExtents = (object[])f.Registry.Call(ok, "org.a11y.atspi.Component", "GetExtents", "u", 1u)[0];
        Near(button.TranslatePoint(new Point(0, 0), (UIElement)PresentationSource.FromVisual(button).RootVisual).Y, (int)windowExtents[1], 1.5);
        object[] hit = (object[])f.Registry.Call(window, "org.a11y.atspi.Component", "GetAccessibleAtPoint", "iiu", (int)screen.X + 3, (int)screen.Y + 3, 0u)[0];
        True(PathOf(hit) == ok || dump.Any(d => d.Path == PathOf(hit)), "hit test finds a node");

        // Interfaces.
        var interfaces = (List<object>)f.Registry.Call(user, Accessible, "GetInterfaces")[0];
        True(interfaces.Contains("org.a11y.atspi.Text") && interfaces.Contains("org.a11y.atspi.EditableText"), "a text box has Text and EditableText");
        True(((List<object>)f.Registry.Call(numbers, Accessible, "GetInterfaces")[0]).Contains("org.a11y.atspi.Selection"), "a list box has Selection");
        True(((List<object>)f.Registry.Call(people, Accessible, "GetInterfaces")[0]).Contains("org.a11y.atspi.Table"), "a data grid has Table");

        // Table.
        Equal(2, (int)f.Registry.Property(people, "org.a11y.atspi.Table", "NRows"));
        Equal(2, (int)f.Registry.Property(people, "org.a11y.atspi.Table", "NColumns"));
        string cell = PathOf(f.Registry.Call(people, "org.a11y.atspi.Table", "GetAccessibleAt", "ii", 1, 0)[0]);
        Equal("table cell", (string)f.Registry.Call(cell, Accessible, "GetRoleName")[0]);
        Equal("Bob", (string)f.Registry.Property(cell, Accessible, "Name"));
        var position = (object[])f.Registry.Property(cell, "org.a11y.atspi.TableCell", "Position");
        Equal(1, (int)position[0]);

        // Text.
        Equal(5, (int)f.Registry.Property(user, "org.a11y.atspi.Text", "CharacterCount"));
        Equal("lic", (string)f.Registry.Call(user, "org.a11y.atspi.Text", "GetText", "ii", 1, 4)[0]);
        object[] word = f.Registry.Call(user, "org.a11y.atspi.Text", "GetStringAtOffset", "iu", 2, AtSpiText.GranularityWord);
        Equal("alice", (string)word[0]);
        var charExtents = f.Registry.Call(user, "org.a11y.atspi.Text", "GetCharacterExtents", "iu", 0, 0u);
        True((int)charExtents[2] > 0 && (int)charExtents[3] > 0, "character extents");

        // A closed combo box: its selection is its text.
        Equal("Red", (string)f.Registry.Call(color, "org.a11y.atspi.Text", "GetText", "ii", 0, -1)[0]);
        True(!f.States(color).Contains(State(AtSpiState.Editable)), "a combo box's selection is not editable");

        // Cache.
        var items = (List<object>)f.Registry.Call(AtSpiBridge.CachePath, "org.a11y.atspi.Cache", "GetItems")[0];
        True(items.Count > 20, $"cache items: {items.Count}");

        // A gone object is defunct.
        HashSet<uint> gone = f.States(AtSpiBridge.NodePrefix + "999999");
        True(gone.Contains(State(AtSpiState.Defunct)), "defunct");
        _ = urgent;
    }

    [Test]
    public void Actions_Selection_EditableText_AndEvents()
    {
        int clicks = 0;
        var button = new Button { Content = "Save" };
        button.Click += (_, _) => clicks++;
        var check = new CheckBox { Content = "Remember me" };
        var text = new TextBox { Text = "alice", Width = 160 };
        AutomationProperties.SetName(text, "User name");
        var combo = new ComboBox { ItemsSource = new[] { "Red", "Green" }, SelectedIndex = 0, Width = 120 };
        AutomationProperties.SetName(combo, "Color");
        var list = new ListBox { ItemsSource = new[] { "One", "Two", "Three" }, Height = 70 };
        AutomationProperties.SetName(list, "Numbers");
        var chip = new ChipLabel { Text = "Urgent", Selectable = true, Width = 110, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
        Host(new StackPanel { Children = { button, check, text, combo, list, chip } }, 320, 360);

        using Fixture f = Connect();
        var dump = f.Dump(AtSpiBridge.RootPath);
        const string action = "org.a11y.atspi.Action";

        // Invoke.
        string save = f.Find(dump, "push button:Save");
        Equal(1, (int)f.Registry.Property(save, action, "NActions"));
        Equal("click", (string)f.Registry.Call(save, action, "GetName", "i", 0)[0]);
        True((bool)f.Registry.Call(save, action, "DoAction", "i", 0)[0], "DoAction");
        Wait(50);
        Equal(1, clicks);

        // Toggle, with its state change event.
        string remember = f.Find(dump, "check box:Remember me");
        True((bool)f.Registry.Call(remember, action, "DoAction", "i", 0)[0], "toggle");
        Wait(50);
        True(check.IsChecked == true, "checked through AT-SPI");
        True(f.States(remember).Contains(State(AtSpiState.Checked)), "checked state");
        f.WaitForEvent("StateChanged:checked:1:" + remember);

        // A modern control: the selectable chip toggles.
        string urgent = f.Find(dump, "toggle button:Urgent");
        f.Registry.Call(urgent, action, "DoAction", "i", 0);
        Wait(50);
        True(chip.Selected, "chip selected through AT-SPI");
        True(f.States(urgent).Contains(State(AtSpiState.Pressed)), "pressed toggle button");

        // Expand and collapse the combo box.
        string color = f.Find(dump, "combo box:Color");
        var names = Enumerable.Range(0, (int)f.Registry.Property(color, action, "NActions")).Select(i => (string)f.Registry.Call(color, action, "GetName", "i", i)[0]).ToList();
        int expand = names.IndexOf("expand");
        True(expand >= 0, "combo box expand action: " + string.Join(",", names));
        f.Registry.Call(color, action, "DoAction", "i", expand);
        Wait(100);
        True(combo.IsDropDownOpen, "opened through AT-SPI");
        True(f.States(color).Contains(State(AtSpiState.Expanded)), "expanded state");
        f.WaitForEvent("StateChanged:expanded:1:" + color);
        f.WaitForChildAdded(color);
        var open = f.Dump(color);
        f.Find(open, "list item:Green");

        // The popup's own containers are not in the tree a second time: the focused item is the combo box's.
        Equal(1, f.Dump(AtSpiBridge.RootPath).Count(n => n.Line.Trim() == "list item:Green"));
        combo.IsDropDownOpen = false;
        Wait(50);

        // Another item: the text changes as a whole, and is selected as a whole (Orca speaks an inserted text that is selected).
        const string textInterface = "org.a11y.atspi.Text";
        combo.SelectedIndex = 1;
        f.WaitForEvent("TextChanged:insert:0:" + color);
        f.WaitForEvent("TextChanged:delete:5:" + color);
        Equal("Green", (string)f.Registry.Call(color, textInterface, "GetText", "ii", 0, -1)[0]);
        Equal(1, (int)f.Registry.Call(color, textInterface, "GetNSelections")[0]);
        var selected = f.Registry.Call(color, textInterface, "GetSelection", "i", 0);
        Equal((0, 5), ((int)selected[0], (int)selected[1]));

        // Selection.
        string numbers = f.Find(dump, "list box:Numbers");
        const string selection = "org.a11y.atspi.Selection";
        True((bool)f.Registry.Call(numbers, selection, "SelectChild", "i", 1)[0], "SelectChild");
        Wait(50);
        Equal(1, list.SelectedIndex);
        True((bool)f.Registry.Call(numbers, selection, "IsChildSelected", "i", 1)[0], "IsChildSelected");
        Equal(1, (int)f.Registry.Property(numbers, selection, "NSelectedChildren"));
        f.WaitForEvent("SelectionChanged::0:" + numbers);

        // Editable text, with text change events.
        string user = f.Find(dump, "entry:User name");
        True((bool)f.Registry.Call(user, "org.a11y.atspi.EditableText", "SetTextContents", "s", "bob")[0], "SetTextContents");
        Wait(50);
        Equal("bob", text.Text);
        Equal("bob", (string)f.Registry.Call(user, "org.a11y.atspi.Text", "GetText", "ii", 0, -1)[0]);
        f.WaitForEvent("TextChanged:delete:0:" + user);
        f.WaitForEvent("TextChanged:insert:0:" + user);
        f.Registry.Call(user, "org.a11y.atspi.EditableText", "InsertText", "isi", 3, "by", 2);
        Wait(50);
        Equal("bobby", text.Text);

        // Focus.
        f.Registry.Call(user, "org.a11y.atspi.Component", "GrabFocus");
        Wait(50);
        True(text.IsKeyboardFocused, "focused through AT-SPI");
        f.WaitForEvent("Focus::0:" + user);
        f.WaitForEvent("StateChanged:focused:1:" + user);
        True(f.States(user).Contains(State(AtSpiState.Focused)), "focused state");
        button.Focus();
        f.WaitForEvent("StateChanged:focused:1:" + save);

        // Names and announcements.
        button.Content = "Save all";
        f.WaitForEvent("PropertyChange:accessible-name:0:" + save);
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button)
            .RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, "Saved", "save");
        f.WaitForEvent("Announcement::1:" + save);

        // A new window: children changed on the application.
        var second = new Window { Title = "Second", Width = 200, Height = 100, Content = new TextBlock { Text = "Hello" } };
        second.Show();
        try
        {
            f.WaitForEvent("ChildrenChanged:add:");
            f.WaitForEvent("Create::0:");
            var tree = f.Dump(AtSpiBridge.RootPath);
            string second_ = f.Find(tree, "frame:Second");
            f.Find(tree, "label:Hello");
            True(((List<object>)f.Registry.Call(f.Find(tree, "label:Hello"), Accessible, "GetInterfaces")[0]).Contains("org.a11y.atspi.Text"), "labels have Text");
            second.Close();
            f.WaitForEvent("Destroy::0:" + second_);
            True(f.States(second_).Contains(State(AtSpiState.Defunct)), "a closed window is defunct");
        }
        finally
        {
            if (second.IsVisible)
            {
                second.Close();
            }
        }
    }

    private static bool Socket_Supported() => System.Net.Sockets.Socket.OSSupportsUnixDomainSockets;
}
