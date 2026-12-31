// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Controls.Suite;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Testing;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace Monkey;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => MonkeyDriver.Run(args, new WpfStack());
}

/// <summary>Every public control of PresentationFramework, WpfNt.Modern and WpfNt.Suite with a parameterless constructor, on the headless platform.</summary>
internal sealed class WpfStack : IMonkeyStack
{
    private static readonly string[] s_texts = ["a", "Hello world", "12", "-3.5", " ", "\u00e9\u00df", "\ud83d\ude00", "\u05e9\u05dc\u05d5\u05dd", "x\u0301", "(", "\"", "0000000000"];

    private static readonly (Key Key, KeyModifiers Modifiers)[] s_keys =
    [
        (Key.Tab, 0), (Key.Tab, KeyModifiers.Shift), (Key.Enter, 0), (Key.Escape, 0), (Key.Space, 0), (Key.Back, 0), (Key.Delete, 0), (Key.Left, 0),
        (Key.Right, 0), (Key.Up, 0), (Key.Down, 0), (Key.Home, 0), (Key.End, 0), (Key.PageUp, 0), (Key.PageDown, 0), (Key.F2, 0), (Key.F4, 0),
        (Key.A, KeyModifiers.Control), (Key.C, KeyModifiers.Control), (Key.V, KeyModifiers.Control), (Key.X, KeyModifiers.Control),
        (Key.Z, KeyModifiers.Control), (Key.Y, KeyModifiers.Control), (Key.Home, KeyModifiers.Control), (Key.End, KeyModifiers.Control),
        (Key.Left, KeyModifiers.Shift), (Key.Down, KeyModifiers.Shift), (Key.Right, KeyModifiers.Control | KeyModifiers.Shift),
        (Key.Space, KeyModifiers.Control), (Key.Add, 0), (Key.Subtract, 0), (Key.Insert, 0),
    ];

    private HeadlessApp? _app;
    private Window? _window;
    private Grid? _host;
    private FrameworkElement? _control;

    public string[] Namespaces => ["System.Windows.", "MS.", "WpfNt.", "System.Drawing."];

    public IEnumerable<string> Targets() => Assemblies().SelectMany(a => a.GetExportedTypes())
        .Where(t => typeof(Control).IsAssignableFrom(t) && !typeof(Window).IsAssignableFrom(t) && !t.IsAbstract && !t.ContainsGenericParameters && t.GetConstructor(Type.EmptyTypes) is not null)
        // Shown only by others: menus, tool tips.
        .Where(t => !typeof(ContextMenu).IsAssignableFrom(t) && !typeof(ToolTip).IsAssignableFrom(t))
        .Select(t => t.FullName!).Distinct();

    private static Assembly[] Assemblies() => [typeof(Control).Assembly, typeof(HeadlessApp).Assembly, typeof(DockWorkspace).Assembly];

    public void Start() => _app = HeadlessApp.Start();

    public object Open(string target, Random random)
    {
        var control = (FrameworkElement)Activator.CreateInstance(Assemblies().Select(a => a.GetType(target)).First(t => t is not null)!)!;
        _control = control;
        Fill(control);
        var other = new Button { Content = "Other", VerticalAlignment = VerticalAlignment.Bottom };
        _host = new Grid { Children = { other, control } };
        control.Margin = new Thickness(20, 20, 20, 60);
        _window = _app!.Show(new Window { Width = 520, Height = 400, Content = _host });
        return control;
    }

    public void Act(Random random, Action<string> describe)
    {
        HeadlessWindow[] windows = [.. _app!.Platform.HeadlessWindows.Windows.Where(w => w.IsVisible)];
        if (windows.Length == 0)
        {
            describe("nothing (the window is closed)");
            return;
        }

        // The last window is a popup when one is open.
        HeadlessWindow window = random.Next(4) == 0 ? windows[random.Next(windows.Length)] : windows[^1];
        Point point = PointIn(window, random);
        int choice = random.Next(100);
        if (choice < 34)
        {
            PointerButton button = random.Next(5) == 0 ? PointerButton.Right : PointerButton.Left;
            bool twice = random.Next(6) == 0;
            describe($"click {button} x{(twice ? 2 : 1)} at {point.X:0},{point.Y:0} of {window.Kind}");
            window.MouseMove(point.X, point.Y);
            if (twice)
            {
                window.DoubleClick(point.X, point.Y);
            }
            else
            {
                window.Click(point.X, point.Y, button);
            }
        }
        else if (choice < 42)
        {
            Point to = PointIn(window, random);
            describe($"drag {point.X:0},{point.Y:0} to {to.X:0},{to.Y:0} of {window.Kind}");
            window.Drag(point.X, point.Y, to.X, to.Y, 5);
        }
        else if (choice < 48)
        {
            int notches = random.Next(-3, 4);
            describe($"wheel {notches} at {point.X:0},{point.Y:0}");
            window.Wheel(point.X, point.Y, notches);
        }
        else if (choice < 68)
        {
            (Key key, KeyModifiers modifiers) = s_keys[random.Next(s_keys.Length)];
            describe($"key {key} {modifiers}");
            window.Key(KeyInterop.VirtualKeyFromKey(key), modifiers);
        }
        else if (choice < 78)
        {
            string text = s_texts[random.Next(s_texts.Length)];
            describe($"type {System.Text.Json.JsonSerializer.Serialize(text)}");
            window.Type(text);
        }
        else if (choice < 83)
        {
            (double width, double height) = (random.Next(0, 460), random.Next(0, 320));
            describe($"resize {width}x{height}");
            _control!.Width = width;
            _control.Height = height;
        }
        else if (choice < 96)
        {
            SetProperty(random, describe);
        }
        else if (choice < 98)
        {
            describe("reparent (remove from the window and add again)");
            _host!.Children.Remove(_control);
            _app.DoEvents();
            _host.Children.Add(_control!);
        }
        else
        {
            describe("draw to a bitmap");
            new RenderTargetBitmap(300, 200, 96, 96, PixelFormats.Pbgra32).Render(_control);
        }

        _app.DoEvents();
    }

    public void Idle()
    {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 200)
        {
            _app!.DoEvents();
            Thread.Sleep(10);
        }
    }

    public void Close()
    {
        Mouse.Capture(null);
        foreach (Window window in Application.Current.Windows.Cast<Window>().ToArray())
        {
            window.Close();
        }

        // Dispose forgets the windows the app showed; the Application stays.
        _app!.Dispose();
        _app = HeadlessApp.Start();
        _window = null;
        _host = null;
        _control = null;
    }

    private Point PointIn(HeadlessWindow window, Random random)
    {
        double scale = window.Scale;
        var area = new Rect(0, 0, Math.Max(1, window.ClientSize.Width / scale), Math.Max(1, window.ClientSize.Height / scale));
        if (random.Next(5) != 0 && _control is { IsVisible: true } && window.Owner is null && PresentationSource.FromVisual(_control)?.RootVisual is Window root)
        {
            Rect control = _control.TransformToAncestor(root).TransformBounds(new Rect(_control.RenderSize));
            control.Intersect(area);
            area = control is { IsEmpty: false, Width: > 0, Height: > 0 } ? control : area;
        }

        return new Point((area.X + random.NextDouble() * area.Width) * scale, (area.Y + random.NextDouble() * area.Height) * scale);
    }

    // What a property editor can change: a value an application may set at any time.
    private void SetProperty(Random random, Action<string> describe)
    {
        PropertyDescriptor[] properties = [.. TypeDescriptor.GetProperties(_control!).Cast<PropertyDescriptor>()
            .Where(p => !p.IsReadOnly && p.IsBrowsable && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(int) || p.PropertyType == typeof(double) || p.PropertyType.IsEnum || p.PropertyType == typeof(string) || p.PropertyType == typeof(Thickness))
                && p.Name is not ("Visibility" or "Name" or "Uid"
                    // Names of properties: one that doesn't exist throws later, as documented.
                    or "DisplayMemberPath" or "SelectedValuePath"))];
        PropertyDescriptor property = properties[random.Next(properties.Length)];
        Type type = property.PropertyType;
        object value = type == typeof(bool) ? random.Next(2) == 0
            : type == typeof(int) ? new[] { 0, 1, 2, 5, 24, 100, -1 }[random.Next(7)]
            : type == typeof(double) ? new[] { 0, 0.5, 1, 12, 100, 1000, double.NaN }[random.Next(7)]
            : type == typeof(string) ? s_texts[random.Next(s_texts.Length)]
            : type == typeof(Thickness) ? new Thickness(random.Next(0, 20))
            : Enum.GetValues(type).GetValue(random.Next(Enum.GetValues(type).Length))!;
        describe($"set {property.Name} = {value}");
        try
        {
            property.SetValue(_control, value);
        }
        catch (Exception e) when ((e is TargetInvocationException { InnerException: { } inner } ? inner : e) is ArgumentException or InvalidOperationException or NotSupportedException or FormatException)
        {
            // The setter refused the value, as documented for many. What it does later, when drawn or clicked, counts.
        }
    }

    private class Row
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
        public bool Active { get; set; }
        public override string ToString() => Name;
    }

    // A row that has rows of its own.
    private sealed class Node : Row
    {
        public List<Row> Children { get; set; }
    }

    private static List<Row> Rows() => Enumerable.Range(0, 40).Select(i => new Row { Name = $"Row {i}", Count = i, Active = i % 2 == 0 }).ToList();

    // Content by convention, so that new controls get some without a change here.
    private static void Fill(FrameworkElement control)
    {
        try
        {
            switch (control)
            {
                case DataGrid grid:
                    grid.ItemsSource = Rows();
                    break;
                case TreeView tree:
                    for (int i = 0; i < 8; i++)
                    {
                        tree.Items.Add(new TreeViewItem { Header = $"Node {i}", Items = { new TreeViewItem { Header = "Child 1" }, new TreeViewItem { Header = "Child 2" } } });
                    }

                    break;
                case DockWorkspace workspace:
                    workspace.Panes.AddTool("files", "Files", new TreeView());
                    workspace.Panes.AddTool("search", "Search", new TextBox());
                    workspace.Panes.AddTool("log", "Log", new ListBox(), DockEdge.Bottom);
                    workspace.Panes.AddDocument("one", "One", new TextBox());
                    workspace.Panes.AddDocument("two", "Two", new Button());
                    break;
                case TreeDataGrid grid:
                    grid.ItemsSource = Enumerable.Range(0, 40).Select(i => new Node { Name = $"Node {i}", Count = i, Children = i % 3 == 0 ? Rows() : null }).ToList();
                    grid.ChildrenMemberPath = "Children";
                    grid.Columns.Add(new TreeDataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("Name") });
                    grid.Columns.Add(new TreeDataGridTextColumn { Header = "Count", Binding = new System.Windows.Data.Binding("Count") });
                    break;
                case LookupBox lookup:
                    lookup.ItemsSource = Rows();
                    lookup.DisplayMemberPath = "Name";
                    lookup.SelectionMode = LookupSelectionMode.Multiple;
                    lookup.Columns.Add(new TreeDataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("Name") });
                    lookup.Columns.Add(new TreeDataGridTextColumn { Header = "Count", Binding = new System.Windows.Data.Binding("Count") });
                    break;
                case TabControl tabs:
                    for (int i = 0; i < 3; i++)
                    {
                        tabs.Items.Add(new TabItem { Header = $"Tab {i}", Content = new TextBox() });
                    }

                    break;
                case MenuBase menu:
                    menu.Items.Add(new MenuItem { Header = "_File", Items = { new MenuItem { Header = "_Open" }, new Separator(), new MenuItem { Header = "_Check", IsCheckable = true } } });
                    menu.Items.Add(new MenuItem { Header = "_Edit" });
                    break;
                case ItemsControl items:
                    for (int i = 0; i < 12; i++)
                    {
                        items.Items.Add($"Item {i}");
                    }

                    break;
                case ContentControl content when content.Content is null:
                    content.Content = new StackPanel { Children = { new TextBlock { Text = "Inside" }, new TextBox { Text = "Sample text" } } };
                    break;
                case TextBox text:
                    text.Text = "Sample text";
                    break;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Content of a type of its own: the control stays empty.
        }
    }
}
