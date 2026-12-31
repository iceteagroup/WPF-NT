// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Suite;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>The lookup field: its list, the search, one and several items, values without items, mouse, keys, layout, screen readers, automation.</summary>
public sealed class LookupBoxTests : ModernTest
{
    private static class Keys
    {
        internal const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Escape = 0x1B, Space = 0x20, PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
            Delete = 0x2E, A = 0x41, V = 0x56, F4 = 0x73, F6 = 0x75, Shift = 0x10000, Control = 0x20000, Alt = 0x40000;
    }

    public sealed class Person(int id, string name, string city, params Person[] team) : INotifyPropertyChanged
    {
        private string _name = name;

        public int Id { get; } = id;

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }

        public string City { get; } = city;

        public Person[] Team { get; } = team;

        public event PropertyChangedEventHandler PropertyChanged;

        internal int Listeners => PropertyChanged?.GetInvocationList().Length ?? 0;

        public override string ToString() => Name;
    }

    private static ObservableCollection<Person> People() =>
    [
        new(1, "Anna Smith", "Berlin"),
        new(2, "Ben Jones", "Paris"),
        new(3, "Chloé Martin", "Lyon"),
        new(4, "Dan Smith", "Paris"),
        new(5, "Eve Brown", "Oslo"),
        new(6, "Joanna Gray", "Rome"),
    ];

    private sealed class Desk
    {
        internal readonly LookupBox Box = new() { Name = "person", Width = 260, DisplayMemberPath = "Name", ValueMemberPath = "Id" };
        internal readonly TextBox Next = new() { Name = "next", Width = 100 };
        internal readonly Canvas Panel = new() { Background = Brushes.Transparent };
        internal readonly ObservableCollection<Person> Items = People();
        internal int Changes;
        internal int Commits;

        internal Desk(bool multiple = false, bool columns = false)
        {
            Box.SelectionMode = multiple ? LookupSelectionMode.Multiple : LookupSelectionMode.Single;
            if (columns)
            {
                Box.Columns.AddText("Name", "Name", 140);
                Box.Columns.AddText("City", "City", 90);
            }

            Box.ItemsSource = Items;
            Box.SelectionChanged += (_, _) => Changes++;
            Box.SelectionChangeCommitted += (_, _) => Commits++;
            Place(Box, 20, 20);
            Place(Next, 20, 200);
        }

        internal void Place(FrameworkElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            Panel.Children.Add(element);
        }

        internal string Rows => string.Join(' ', Box.List.Rows.Select(r => ((Person)r.Item).Id));

        internal string Values => string.Join(' ', Box.SelectedValues.Cast<object>());

        internal string Current => Box.List.CurrentItem?.Item.ToString();

        internal string Tokens => string.Join('|', Box.ShownTokens.Select(t => t.Text));
    }

    private static bool s_quick;

    /// <summary>Most tests need the work done, not the frames drawn.</summary>
    private static void Pump()
    {
        if (!s_quick)
        {
            DoEvents();
            return;
        }

        DispatcherFrame frame = new();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private Desk Open(Desk host = null, bool dark = false)
    {
        host ??= new Desk();
        Host(host.Panel, 420, 300, dark);
        host.Box.Focus();
        DoEvents();
        return host;
    }

    private static HeadlessWindow WindowOf(Visual element)
    {
        IntPtr handle = ((HwndSource)PresentationSource.FromVisual(element)).Handle;
        return Windowing.Windows.Last(w => w.Handle == handle);
    }

    private static void Mouse(FrameworkElement element, Point p, bool? down = null)
    {
        HeadlessWindow window = WindowOf(element);
        Point at = PointIn(element, p);
        double scale = window.Scale;
        window.MouseMove(at.X * scale, at.Y * scale);
        if (down == true)
        {
            window.MouseDown(at.X * scale, at.Y * scale);
        }
        else if (down == false)
        {
            window.MouseUp(at.X * scale, at.Y * scale);
        }

        Pump();
    }

    private static void Click(FrameworkElement element, Point p)
    {
        Mouse(element, p, true);
        if (PresentationSource.FromVisual(element) is not null)
        {
            Mouse(element, p, false);
        }
    }

    private static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static void Click(FrameworkElement element) => Click(element, Middle(new Rect(element.RenderSize)));

    private static void ClickRow(Desk host, int id)
    {
        TreeDataGrid list = host.Box.List;
        Rect row = list.GetRowBounds(list.Rows.Single(r => ((Person)r.Item).Id == id));
        False(row.IsEmpty);
        Click(list, Middle(row));
    }

    private static LookupPart Part(LookupBox box, LookupPartKind kind)
        => box.ShownParts.Concat(box.DropDown?.ShownParts ?? []).Single(p => p.Kind == kind);

    private static void ClickPart(Desk host, LookupPartKind part) => Click(Part(host.Box, part));

    /// <summary>The cross of a token.</summary>
    private static void ClickCross(LookupPart token) => Click(token, new Point(token.ActualWidth - 8, token.ActualHeight / 2));

    private static Rect BoundsOf(LookupPart part) => part.TransformToAncestor(part.Owner).TransformBounds(new Rect(part.RenderSize));

    private static void Press(Desk host, params int[] keys)
    {
        foreach (int key in keys)
        {
            KeyModifiers modifiers = ((key & Keys.Shift) != 0 ? KeyModifiers.Shift : 0) | ((key & Keys.Control) != 0 ? KeyModifiers.Control : 0) | ((key & Keys.Alt) != 0 ? KeyModifiers.Alt : 0);
            WindowOf(host.Panel).Key(key & 0xFFFF, modifiers);
            Pump();
        }
    }

    private static void Type(Desk host, string text)
    {
        foreach (char c in text)
        {
            WindowOf(host.Panel).Type(c.ToString());
            Pump();
        }
    }

    private static void False(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = null) => True(!condition, "expected false", expression);

    private static void Same(object expected, object actual, [CallerArgumentExpression(nameof(actual))] string expression = null) => True(ReferenceEquals(expected, actual), $"expected <{expected}>, got <{actual}>", expression);

    private static void Null(object actual, [CallerArgumentExpression(nameof(actual))] string expression = null) => Same(null, actual, expression);

    // ---- One item ----

    [Test]
    public void TheUserTakesAnItemWithTheMouse()
    {
        Desk host = Open();
        ClickPart(host, LookupPartKind.Button);
        True(host.Box.IsDropDownOpen);
        Equal("1 2 3 4 5 6", host.Rows);
        ClickRow(host, 2);
        False(host.Box.IsDropDownOpen);
        Equal((2, "Ben Jones", "Ben Jones"), (host.Box.SelectedValue, host.Box.Text, host.Box.Editor.Text));
        Same(host.Items[1], host.Box.SelectedItem);
        Equal((1, 1), (host.Changes, host.Commits));

        // It opens where it was, the button closes it, and the focus never left.
        ClickPart(host, LookupPartKind.Button);
        Equal("Ben Jones", host.Current);
        ClickPart(host, LookupPartKind.Button);
        False(host.Box.IsDropDownOpen);
        True(host.Box.IsKeyboardFocusWithin);

        // The same one again is no change.
        ClickPart(host, LookupPartKind.Button);
        ClickRow(host, 2);
        Equal((1, 1), (host.Changes, host.Commits));
    }

    [Test]
    public void TheUserTakesAnItemWithTheKeyboard()
    {
        Desk host = Open();
        Press(host, Keys.Down);
        True(host.Box.IsDropDownOpen);
        Press(host, Keys.Down, Keys.Down, Keys.Down, Keys.Up, Keys.Enter);
        False(host.Box.IsDropDownOpen);
        Equal(2, host.Box.SelectedValue);
        Press(host, Keys.F4, Keys.Control | Keys.End, Keys.Escape);
        False(host.Box.IsDropDownOpen);
        Equal(2, host.Box.SelectedValue);
        Press(host, Keys.Alt | Keys.Down);
        True(host.Box.IsDropDownOpen);
        Press(host, Keys.Alt | Keys.Up);
        False(host.Box.IsDropDownOpen);
        Equal(1, host.Changes);
    }

    [Test]
    public void WhatTheUserWritesIsFound()
    {
        foreach ((LookupSearchMode mode, string text, string found) in ((LookupSearchMode, string, string)[])
        [
            (LookupSearchMode.Words, "smi par", "4"), (LookupSearchMode.Words, "PARIS", "2 4"), (LookupSearchMode.Words, "chloe", "3"), (LookupSearchMode.Words, "anna", "1 6"), (LookupSearchMode.Words, "zz", ""),
            (LookupSearchMode.Contains, "a s", "1"), (LookupSearchMode.Contains, "smith par", ""),
            (LookupSearchMode.StartsWith, "anna", "1"), (LookupSearchMode.StartsWith, "par", "2 4"), (LookupSearchMode.StartsWith, "smith", ""),
        ])
        {
            Desk host = Open(new Desk(columns: true));
            host.Box.SearchMode = mode;
            Type(host, text);
            True(host.Box.IsDropDownOpen);
            Equal((mode, text, found), (mode, host.Box.Editor.Text, host.Rows));
            Null(host.Box.SelectedItem);
            CloseWindows();
        }
    }

    [Test]
    public void TheBestFitIsTakenWithEnterOrTab()
    {
        Desk host = Open();
        Type(host, "jo");
        // Ben Jones has it too, Joanna begins with it.
        Equal("2 6", host.Rows);
        Equal("Joanna Gray", host.Current);
        Press(host, Keys.Enter);
        Equal((6, "Joanna Gray"), (host.Box.SelectedValue, host.Box.Editor.Text));

        // The text is selected: the next letters begin again, and Tab goes on to the next field.
        Type(host, "ev");
        Press(host, Keys.Tab);
        Equal((5, "Eve Brown"), (host.Box.SelectedValue, host.Box.Editor.Text));
        True(host.Next.IsKeyboardFocused);
        False(host.Box.IsDropDownOpen);
    }

    [Test]
    public void ATextThatIsNoItemGoes()
    {
        Desk host = new();
        host.Box.SelectedValue = 1;
        Open(host);
        host.Changes = 0;
        Type(host, "xyz");
        Equal("", host.Rows);
        Press(host, Keys.Enter);
        Press(host, Keys.Tab);
        Equal((1, "Anna Smith"), (host.Box.SelectedValue, host.Box.Editor.Text));

        // Escape too, and leaving with the mouse takes nothing that was only half written.
        host.Box.Focus();
        host.Box.Editor.SelectAll();
        Type(host, "ben");
        Press(host, Keys.Escape);
        Equal("Anna Smith", host.Box.Editor.Text);
        host.Box.Editor.SelectAll();
        Type(host, "ben");
        host.Next.Focus();
        DoEvents();
        Equal((1, "Anna Smith"), (host.Box.SelectedValue, host.Box.Editor.Text));
        Equal(0, host.Changes);

        // The whole text is the item.
        host.Box.Focus();
        host.Box.Editor.SelectAll();
        Type(host, "ben jones");
        host.Next.Focus();
        DoEvents();
        Equal((2, "Ben Jones"), (host.Box.SelectedValue, host.Box.Editor.Text));
    }

    [Test]
    public void AnEmptyTextSelectsNothing()
    {
        Desk host = new();
        host.Box.SelectedValue = 1;
        Open(host);
        host.Box.Editor.SelectAll();
        Press(host, Keys.Delete);
        Equal("1 2 3 4 5 6", host.Rows);
        Equal(1, host.Box.SelectedValue);
        Press(host, Keys.Enter);
        Null(host.Box.SelectedValue);
        False(host.Box.IsDropDownOpen);

        host.Box.SelectedValue = 1;
        host.Box.AllowClear = false;
        host.Box.Editor.SelectAll();
        Press(host, Keys.Delete, Keys.Tab);
        Equal((1, "Anna Smith"), (host.Box.SelectedValue, host.Box.Editor.Text));

        host.Box.AllowClear = true;
        host.Box.ShowClearButton = true;
        DoEvents();
        ClickPart(host, LookupPartKind.Clear);
        Null(host.Box.SelectedItem);
        Equal("", host.Box.Editor.Text);
    }

    [Test]
    public void AValueWaitsForItsItem()
    {
        Desk host = new();
        host.Box.ItemsSource = null;
        host.Box.ValueMemberPath = "";
        host.Box.SelectedValue = 4L;
        host.Box.ValueMemberPath = "Id";
        Open(host);
        Equal((4L, null, ""), (host.Box.SelectedValue, host.Box.SelectedItem, host.Box.Editor.Text));
        host.Changes = 0;
        host.Box.ItemsSource = host.Items;
        DoEvents();
        Same(host.Items[3], host.Box.SelectedItem);
        Equal("Dan Smith", host.Box.Editor.Text);

        // One that the list doesn't have stays as it is, and shows.
        host.Box.SelectedValue = 77;
        Equal((77, null, "77"), (host.Box.SelectedValue, host.Box.SelectedItem, host.Box.Editor.Text));
        host.Items.Add(new Person(77, "Zoe", "Bonn"));
        DoEvents();
        Equal("Zoe", host.Box.Editor.Text);

        // And one whose item goes, for a list with others.
        host.Items.RemoveAt(6);
        DoEvents();
        Equal((77, "Zoe"), (host.Box.SelectedValue, host.Box.Text));
        ObservableCollection<Person> others = [new(77, "Zoe Miller", "Bonn")];
        host.Box.ItemsSource = others;
        DoEvents();
        Equal("Zoe Miller", host.Box.Editor.Text);
        Same(others[0], host.Box.SelectedItem);
        Equal(1, host.Changes);
    }

    [Test]
    public void ChangesOfTheItemShow()
    {
        Desk host = Open();
        Person anna = host.Items[0];
        host.Box.SelectedItem = anna;
        anna.Name = "Anna Jones";
        Equal("Anna Jones", host.Box.Editor.Text);
        Task.Run(() => anna.Name = "Anna Lee").Wait();
        DoEvents();
        Equal("Anna Lee", host.Box.Editor.Text);
        host.Box.SelectedItem = host.Items[1];
        Equal(0, anna.Listeners);
    }

    [Test]
    public void ATableAndABindingWork()
    {
        using DataTable cities = new();
        cities.Columns.Add("Code", typeof(int));
        cities.Columns.Add("City");
        cities.Rows.Add(10, "Rome");
        cities.Rows.Add(20, "Oslo");
        using DataTable orders = new();
        orders.Columns.Add("CityCode", typeof(int));
        orders.Rows.Add(20);
        orders.Rows.Add(DBNull.Value);
        Desk host = new();
        LookupBox box = host.Box;
        (box.ItemsSource, box.DisplayMemberPath, box.ValueMemberPath) = (null, "City", "Code");
        host.Panel.DataContext = orders.DefaultView[0];
        box.SetBinding(LookupBox.SelectedValueProperty, new Binding("CityCode"));
        Open(host);
        box.ItemsSource = cities;
        DoEvents();
        Equal("Oslo", box.Editor.Text);
        host.Panel.DataContext = orders.DefaultView[1];
        DoEvents();
        Equal("", box.Editor.Text);
        Type(host, "ro");
        Press(host, Keys.Enter);
        Equal(10, orders.DefaultView[1]["CityCode"]);
        host.Panel.DataContext = orders.DefaultView[0];
        DoEvents();
        Equal(("Oslo", 20), (box.Editor.Text, (int)orders.DefaultView[0]["CityCode"]));
        Press(host, Keys.Delete, Keys.Enter);
        Equal(DBNull.Value, orders.DefaultView[0]["CityCode"]);
    }

    public sealed class Model : INotifyPropertyChanged
    {
        private object _manager;
        private Person _person;

        public ObservableCollection<Person> People { get; } = LookupBoxTests.People();

        public ObservableCollection<int> Team { get; } = [2];

        public object Manager
        {
            get => _manager;
            set
            {
                _manager = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Manager)));
            }
        }

        public Person Person
        {
            get => _person;
            set
            {
                // (a view model that doesn't want this one)
                _person = value?.Id == 5 ? People[0] : value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Person)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>As it is written in XAML, with everything from a view model and the list before the mode.</summary>
    [Test]
    public void AViewModelIsBound()
    {
        Model model = new();
        StackPanel panel = (StackPanel)XamlReader.Parse("""
            <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:suite="urn:wpf-nt:suite">
              <suite:LookupBox SelectedValue="{Binding Manager}" ItemsSource="{Binding People}" DisplayMemberPath="Name" ValueMemberPath="Id">
                <suite:TreeDataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*"/>
                <suite:TreeDataGridTextColumn Header="City" Binding="{Binding City}" Width="110"/>
              </suite:LookupBox>
              <suite:LookupBox SelectedValues="{Binding Team}" SelectionMode="Multiple" ItemsSource="{Binding People}" DisplayMemberPath="Name" ValueMemberPath="Id"/>
              <suite:LookupBox SelectedItem="{Binding Person}" ItemsSource="{Binding People}" DisplayMemberPath="Name"/>
            </StackPanel>
            """);
        panel.DataContext = model;
        LookupBox[] boxes = [.. panel.Children.Cast<LookupBox>()];
        model.Manager = 3L;
        Host(panel, 420, 300);
        Equal(("Chloé Martin", "Ben Jones", ""), (boxes[0].Text, boxes[1].Text, boxes[2].Text));
        boxes[0].SelectedItem = model.People[1];
        Equal(2, model.Manager);
        model.Manager = null;
        Equal("", boxes[0].Text);
        model.Team.Add(5);
        DoEvents();
        Equal("Ben Jones, Eve Brown", boxes[1].Text);
        ((IAutomationActions)boxes[1]).Invoke("select", new Dictionary<string, object> { ["item"] = "Anna Smith" });
        Equal("2 5 1", string.Join(' ', model.Team));
        ((IAutomationActions)boxes[2]).Invoke("select", new Dictionary<string, object> { ["item"] = "Eve Brown" });
        DoEvents();
        Equal(("Anna Smith", 1), (boxes[2].Text, model.Person.Id));
        model.Person = model.People[3];
        DoEvents();
        Equal("Dan Smith", boxes[2].Text);
    }

    [Test]
    public void ItemsNeedNoProperties()
    {
        LookupBox box = new() { ItemsSource = new[] { "red", "green", "blue" } };
        Host(box, 200, 100);
        box.SelectedItem = "green";
        Equal(("green", "green"), (box.Text, (string)box.SelectedValue));
        box.Text = "BLUE";
        Equal("blue", (string)box.SelectedItem);
        box.Text = "pink";
        Equal("blue", (string)box.SelectedItem);
        box.Text = "";
        Null(box.SelectedItem);
    }

    /// <summary>Nothing is set, and nothing happens.</summary>
    [Test]
    public void AnEmptyFieldWorks()
    {
        foreach (LookupSelectionMode mode in Enum.GetValues<LookupSelectionMode>())
        {
            Desk host = new();
            host.Panel.Children.Clear();
            LookupBox box = new() { SelectionMode = mode, Width = 100 };
            host.Place(box, 10, 10);
            Host(host.Panel, 420, 300);
            box.Focus();
            Press(host, Keys.Down, Keys.Down, Keys.Enter, Keys.Control | Keys.A, Keys.F6, Keys.Left, Keys.Back, Keys.Delete);
            Type(host, "x;y");
            Press(host, Keys.Enter, Keys.Tab);
            Click(Part(box, LookupPartKind.Button));
            True(box.IsDropDownOpen);
            Click(box.List);
            Equal((0, ""), (box.SelectedValues.Count, box.Text));
            CloseWindows();
        }
    }

    [Test]
    public void ATreeIsSearchedAndOpened()
    {
        Desk host = new();
        host.Box.ItemsSource = new[] { new Person(1, "Sales", "", new Person(2, "Ann", ""), new Person(3, "Bob", "")), new Person(4, "Support", "", new Person(5, "Cid", "", new Person(6, "Bobby", ""))) };
        host.Box.ChildrenMemberPath = "Team";
        host.Box.SelectedValue = 6;
        Open(host);
        Equal("Bobby", host.Box.Editor.Text);
        Press(host, Keys.F4);
        Equal("Bobby", host.Current);
        Equal("1 4 5 6", host.Rows);
        True(host.Box.List.ActualHeight >= 6 * 20, "there is room for the rows that are closed");
        Press(host, Keys.Home | Keys.Control, Keys.Right, Keys.Right);
        Equal("Ann", host.Current);
        Press(host, Keys.Left, Keys.Left);
        Equal("1 4 5 6", host.Rows);
        Type(host, "bob");
        Equal("1 3 4 5 6", host.Rows);
        Equal("Bob", host.Current);
        Press(host, Keys.Enter);
        Equal(3, host.Box.SelectedValue);
    }

    [Test]
    public void TheFilterAndUnusableItemsHold()
    {
        Desk host = Open();
        host.Box.Filter = i => ((Person)i).City == "Paris";
        host.Box.IsEnabledSelector = i => ((Person)i).Id != 4;
        Press(host, Keys.F4);
        Equal("2 4", host.Rows);
        ClickRow(host, 4);
        True(host.Box.IsDropDownOpen);
        Null(host.Box.SelectedItem);
        host.Box.Filter = i => ((Person)i).City != "Paris";
        Equal("1 3 5 6", host.Rows);
        Type(host, "smith");
        Equal("1", host.Rows);
        Press(host, Keys.Escape, Keys.F4);
        Equal("1 3 5 6", host.Rows);
    }

    [Test]
    public void LettersSearchWhereNobodyWrites()
    {
        Desk host = new();
        host.Box.SearchMode = LookupSearchMode.None;
        Open(host);
        Type(host, "d");
        True(host.Box.IsDropDownOpen);
        Equal("Dan Smith", host.Current);
        Equal("1 2 3 4 5 6", host.Rows);
        Press(host, Keys.Space);
        Equal((4, "Dan Smith"), (host.Box.SelectedValue, host.Box.Editor.Text));
        Click(host.Box.Editor, new Point(40, 5));
        True(host.Box.IsDropDownOpen);
        Click(host.Box.Editor, new Point(40, 5));
        False(host.Box.IsDropDownOpen);
        Press(host, Keys.Delete);
        Null(host.Box.SelectedValue);
    }

    [Test]
    public void AFieldThatCantBeChangedStays()
    {
        Desk host = new(multiple: true);
        host.Box.SelectedValues = new object[] { 1, 2 };
        host.Box.IsReadOnly = true;
        Open(host);
        host.Changes = 0;
        Press(host, Keys.F4, Keys.Back, Keys.Down);
        ClickPart(host, LookupPartKind.Button);
        Type(host, "x");
        foreach (LookupPart token in host.Box.ShownTokens)
        {
            ClickCross(token);
        }

        False(host.Box.IsDropDownOpen);
        host.Box.IsReadOnly = false;
        host.Box.IsEnabled = false;
        host.Box.IsDropDownOpen = true;
        False(host.Box.IsDropDownOpen);
        Equal(("1 2", 0), (host.Values, host.Changes));
    }

    // ---- Several items ----

    [Test]
    public void SeveralAreCheckedAndTheListStaysOpen()
    {
        Desk host = Open(new Desk(multiple: true));
        Press(host, Keys.F4);
        ClickRow(host, 2);
        ClickRow(host, 5);
        ClickRow(host, 1);
        ClickRow(host, 5);
        True(host.Box.IsDropDownOpen);
        Equal("2 1", host.Values);
        Equal("Ben Jones|Anna Smith", host.Tokens);
        Equal("Ben Jones, Anna Smith", host.Box.Text);
        Equal((4, 4), (host.Changes, host.Commits));
        Type(host, "smith");
        Equal("1 4", host.Rows);
        Press(host, Keys.Down, Keys.Enter);
        Equal("2 1 4", host.Values);

        // The next letter begins a new search.
        Type(host, "e");
        Equal("e", host.Box.Editor.Text);
        Press(host, Keys.Escape);
        Equal(("", false), (host.Box.Editor.Text, host.Box.IsDropDownOpen));
        Equal("2 1 4", host.Values);
    }

    [Test]
    public void AllOfWhatWasFoundAreTaken()
    {
        Desk host = Open(new Desk(multiple: true));
        host.Box.SelectedValues = new object[] { 5 };
        Type(host, "smith");
        Equal(false, host.Box.AllState);
        ClickPart(host, LookupPartKind.All);
        Equal("5 1 4", host.Values);
        Equal(true, host.Box.AllState);
        ClickRow(host, 1);
        Equal(null, host.Box.AllState);
        ClickPart(host, LookupPartKind.All);
        ClickPart(host, LookupPartKind.All);
        Equal("5", host.Values);
        Press(host, Keys.Escape, Keys.F4, Keys.Control | Keys.A);
        Equal("5 1 2 3 4 6", host.Values);

        // Only the selected ones, and all again.
        Press(host, Keys.Control | Keys.A);
        Equal("", host.Values);
        ClickRow(host, 3);
        ClickRow(host, 6);
        ClickPart(host, LookupPartKind.Selected);
        Equal("3 6", host.Rows);
        Press(host, Keys.F6);
        Equal("1 2 3 4 5 6", host.Rows);
    }

    [Test]
    public void TokensAreRemovedWithTheMouseAndTheKeyboard()
    {
        Desk host = new(multiple: true);
        host.Box.Width = 380;
        host.Box.SelectedValues = new object[] { 1, 2, 3 };
        Open(host);
        host.Changes = 0;
        Equal("Anna Smith|Ben Jones|Chloé Martin", host.Tokens);
        ClickCross(host.Box.ShownTokens[1]);
        Equal("1 3", host.Values);
        Press(host, Keys.Left, Keys.Left, Keys.Delete);
        Equal("3", host.Values);
        Press(host, Keys.Right, Keys.Back);
        Equal("", host.Values);
        Press(host, Keys.Back, Keys.Left);
        Equal(3, host.Changes);
        False(host.Box.IsDropDownOpen);
    }

    [Test]
    public void TheFieldGrowsAndCountsTheRest()
    {
        Desk host = Open(new Desk(multiple: true));
        double height = host.Box.ActualHeight;
        True(height >= host.Next.ActualHeight && height <= host.Next.ActualHeight + 6);
        host.Box.SelectedItems = host.Items.ToList();
        DoEvents();
        Equal(height, host.Box.ActualHeight);
        int shown = host.Box.ShownTokens.Count;
        True(shown is 1 or 2);
        host.Box.MaxTokenLines = 2;
        DoEvents();
        True(host.Box.ActualHeight >= height + 14 && host.Box.ActualHeight <= height + 28);
        True(host.Box.ShownTokens.Count > shown);
        host.Box.MaxTokenLines = 9;
        DoEvents();
        Equal(6, host.Box.ShownTokens.Count);
        Verify(host.Box, "nine lines");
        host.Box.SelectedItems = Array.Empty<object>();
        DoEvents();
        Equal(height, host.Box.ActualHeight);

        // The number opens the list with the selected ones.
        host.Box.MaxTokenLines = 1;
        host.Box.SelectedItems = host.Items.Take(5).ToList();
        DoEvents();
        ClickPart(host, LookupPartKind.More);
        Equal("1 2 3 4 5", host.Rows);

        host.Box.SelectionDisplay = LookupSelectionDisplay.Count;
        DoEvents();
        Equal((0, "5 selected"), (host.Box.ShownTokens.Count, Part(host.Box, LookupPartKind.Summary).Text));
        host.Box.SelectionDisplay = LookupSelectionDisplay.Text;
        DoEvents();
        Equal(host.Box.Text, Part(host.Box, LookupPartKind.Summary).Text);
        Verify(host.Box, "text");
    }

    /// <summary>What must hold for the field, whatever was done.</summary>
    private static void Verify(LookupBox box, string where)
    {
        Rect all = Rect.Inflate(new Rect(box.RenderSize), 0.01, 0.01);
        Rect before = Rect.Empty;
        foreach (LookupPart token in box.ShownTokens)
        {
            Rect bounds = BoundsOf(token);
            True(all.Contains(bounds), $"{where}: {bounds} in {all}");
            True(before.IsEmpty || !Rect.Inflate(before, -0.5, -0.5).IntersectsWith(bounds), $"{where}: {bounds} after {before}");
            before = bounds;
        }

        foreach (LookupPart part in box.ShownParts.Where(p => p.Kind != LookupPartKind.Token))
        {
            True(all.Contains(BoundsOf(part)), $"{where}: {part.Kind}");
        }
    }

    [Test]
    public void ItIsAsHighAsATextBoxInEveryTheme()
    {
        foreach (string theme in (string[])["None", "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark", "Bootstrap.Light", "Bootstrap.Dark", "Breeze.Light", "Breeze.Dark", "Neumorphic.Light", "Neumorphic.Dark"])
        {
            LookupBox one = new() { ItemsSource = People(), DisplayMemberPath = "Name", ValueMemberPath = "Id", SelectedValue = 3, ShowClearButton = true, Margin = new Thickness(0, 8, 0, 8) };
            LookupBox several = new() { ItemsSource = People(), DisplayMemberPath = "Name", ValueMemberPath = "Id", SelectionMode = LookupSelectionMode.Multiple, SelectedValues = new[] { 1, 2, 3, 4 }, MaxTokenLines = 2, AllowNewItems = true };
            several.Columns.AddText("Name", "Name", 160);
            several.Columns.AddText("City", "City", 90);
            TextBox usual = new() { Text = "Chloé Martin" };
            ComboBox combo = new() { ItemsSource = new[] { "Chloé Martin" }, SelectedIndex = 0, Margin = new Thickness(0, 8, 0, 0) };
            LookupBox empty = new() { PlaceholderText = "Choose a person", Margin = new Thickness(0, 8, 0, 8) };
            StackPanel panel = new() { Margin = new Thickness(16), Children = { usual, combo, one, empty, several } };
            Window window = new() { Width = 300, Height = 330, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = panel, ThemeMode = new ThemeMode(theme) };
            window.Show();
            DoEvents();
            // (without a theme a text box has less room than a combo box)
            True(one.ActualHeight >= usual.ActualHeight && one.ActualHeight <= Math.Max(usual.ActualHeight, combo.ActualHeight) + 1, $"{theme}: {usual.ActualHeight}, {combo.ActualHeight}, {one.ActualHeight}");
            Equal(one.ActualHeight, empty.ActualHeight);
            Verify(several, theme);
            one.Focus();
            DoEvents();
            Equal(0, Buttons(one.Editor));
            Snapshot(WindowOf(panel), "Suite", "lookup-theme-" + theme);
            several.Focus();
            several.IsDropDownOpen = true;
            DoEvents();
            True(several.IsDropDownOpen);
            Equal(theme.EndsWith("Dark", StringComparison.Ordinal), TreeDataGridPalette.IsLight(several.List.Palette.TextColor));
            True(TreeDataGridPalette.IsLight(several.List.Palette.TextColor) != TreeDataGridPalette.IsLight(several.List.Palette.BackColor), theme + ": the text is readable");
            Snapshot(WindowOf(several.DropDown), "Suite", "lookup-list-" + theme);
            window.Close();
            DoEvents();
        }
    }

    /// <summary>How many buttons of the theme there are: the field has its own.</summary>
    private static int Buttons(DependencyObject element) => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(element)).Select(i => VisualTreeHelper.GetChild(element, i))
        .Sum(c => (c is Button { IsVisible: true } ? 1 : 0) + Buttons(c));

    [Test]
    public void LightAndDark()
    {
        foreach ((bool dark, bool rtl) in new[] { (false, false), (true, true) })
        {
            Desk host = new(multiple: true, columns: true);
            host.Panel.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            (host.Box.Width, host.Box.MaxTokenLines, host.Box.DropDownResizable, host.Box.AllowNewItems) = (330, 2, true, true);
            host.Box.SelectedValues = new object[] { 1, 3, 5, 2 };
            Open(host, dark);
            Type(host, "smi");
            Snapshot(WindowOf(host.Box), "Suite", dark ? "LookupBox.dark" : "LookupBox.light");
            Snapshot(WindowOf(host.Box.DropDown), "Suite", dark ? "LookupBox.list.dark" : "LookupBox.list.light");
            CloseWindows();
        }
    }

    [Test]
    public void OnAScaledScreen()
    {
        double before = Windowing.Scale;
        Windowing.Scale = 1.5;
        try
        {
            Desk host = Open(new Desk(multiple: true, columns: true));
            ClickPart(host, LookupPartKind.Button);
            ClickRow(host, 2);
            ClickRow(host, 3);
            Equal("2 3", host.Values);
            Point below = host.Box.PointToScreen(new Point(0, host.Box.ActualHeight)), list = host.Box.List.PointToScreen(new Point(0, 0));
            Near(below.X, list.X, 8);
            True(list.Y >= below.Y && list.Y < below.Y + 12, $"{list} below {below}");
            Snapshot(WindowOf(host.Box), "Suite", "lookup-150");
            Snapshot(WindowOf(host.Box.DropDown), "Suite", "lookup-list-150");
            ClickPart(host, LookupPartKind.All);
            Equal(6, host.Box.SelectedValues.Count);
        }
        finally
        {
            CloseWindows();
            Windowing.Scale = before;
        }
    }

    /// <summary>In places that ask how wide it wants to be, and in one that is drawn larger.</summary>
    [Test]
    public void ItFitsIntoAnyPanel()
    {
        LookupBox New(HorizontalAlignment alignment) => new()
        {
            ItemsSource = People(), DisplayMemberPath = "Name", ValueMemberPath = "Id", SelectionMode = LookupSelectionMode.Multiple, SelectedValues = new[] { 1, 2, 3, 4, 5 },
            MaxTokenLines = 4, HorizontalAlignment = alignment, VerticalAlignment = VerticalAlignment.Top,
        };
        LookupBox left = New(HorizontalAlignment.Left), row = New(HorizontalAlignment.Stretch), larger = New(HorizontalAlignment.Stretch), narrow = New(HorizontalAlignment.Stretch);
        larger.LayoutTransform = new ScaleTransform(1.5, 1.5);
        narrow.Width = 30;
        StackPanel panel = new() { Children = { left, new StackPanel { Orientation = Orientation.Horizontal, Children = { row, narrow } }, larger } };
        long from = Stopwatch.GetTimestamp();
        Host(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 420, 300);
        True(Stopwatch.GetElapsedTime(from).TotalSeconds < Budget(5), "the layout ends");
        foreach (LookupBox box in new[] { left, row, larger, narrow })
        {
            Verify(box, box.ActualWidth.ToString());
            True(box.ActualWidth <= 420);
        }

        Equal(5, larger.ShownTokens.Count);
        larger.Focus();
        larger.IsDropDownOpen = true;
        DoEvents();
        Rect list = new(larger.List.PointToScreen(new Point(0, 0)), larger.List.PointToScreen(new Point(larger.List.ActualWidth, 0)));
        Rect field = new(larger.PointToScreen(new Point(0, 0)), larger.PointToScreen(new Point(larger.ActualWidth, 0)));
        True(Math.Abs(list.X - field.X) < 9 && Math.Abs(list.Right - field.Right) < 9, $"{list} below {field}");
    }

    /// <summary>Near the end of the screen the list is above the field.</summary>
    [Test]
    public void TheListGoesWhereThereIsRoom()
    {
        Desk host = new();
        host.Panel.Children.Clear();
        host.Place(host.Box, 20, 260);
        Open(host);
        Window window = Window.GetWindow(host.Box);
        window.Top = SystemParameters.WorkArea.Bottom - 300;
        DoEvents();
        Press(host, Keys.F4);
        True(host.Box.DropDown.IsAbove);
        double bottom = host.Box.List.PointToScreen(new Point(0, host.Box.List.ActualHeight)).Y, top = host.Box.PointToScreen(new Point(0, 0)).Y;
        True(bottom <= top && bottom > top - 12, $"{bottom} above {top}");

        // The window moves: the list doesn't stay behind.
        window.Top -= 50;
        DoEvents();
        False(host.Box.IsDropDownOpen);
    }

    [Test]
    public void SeveralLinesArePasted()
    {
        Desk host = Open(new Desk(multiple: true));
        Clipboard.SetText("Anna Smith\r\nEve Brown\r\nnobody");
        Press(host, Keys.Control | Keys.V);
        Equal(("1 5", "nobody"), (host.Values, host.Box.Editor.Text));
    }

    [Test]
    public void AListIsPasted()
    {
        Desk host = Open(new Desk(multiple: true));
        host.Box.Editor.Text = "anna smith; 5;nobody;CHLOE MARTIN";
        Equal("1 5 3", host.Values);
        Equal("nobody", host.Box.Editor.Text);
        Equal(1, host.Changes);
        Press(host, Keys.Tab);
        Equal("", host.Box.Editor.Text);
        Equal("1 5 3", host.Values);
    }

    [Test]
    public void NewItemsAreMade()
    {
        Desk host = Open(new Desk(multiple: true));
        host.Box.AllowNewItems = true;
        host.Box.NewItemRequested += (_, e) =>
        {
            if (e.Text != "bad")
            {
                Person made = new(100 + host.Items.Count, e.Text, "");
                host.Items.Add(made);
                e.Item = made;
            }
        };
        Type(host, "Anna");
        // It isn't one of the two with this name in theirs.
        Null(host.Current);
        ClickPart(host, LookupPartKind.New);
        Equal("106", host.Values);
        Type(host, "Max;");
        Equal("106 107", host.Values);
        Type(host, "bad");
        Press(host, Keys.Tab);
        Equal("106 107", host.Values);
        Equal("Anna|Max", host.Tokens);

        host.Box.SelectionMode = LookupSelectionMode.Single;
        host.Box.Focus();
        host.Box.Editor.SelectAll();
        Type(host, "Kim");
        Press(host, Keys.Enter);
        Equal((108, "Kim", false), (host.Box.SelectedValue, host.Box.Editor.Text, host.Box.IsDropDownOpen));
    }

    [Test]
    public void ThereCanBeAMost()
    {
        Desk host = Open(new Desk(multiple: true));
        host.Box.MaxSelectionCount = 2;
        Press(host, Keys.F4);
        ClickRow(host, 1);
        ClickRow(host, 2);
        ClickRow(host, 3);
        Equal("1 2", host.Values);
        ClickPart(host, LookupPartKind.All);
        Equal("1 2", host.Values);
        ClickRow(host, 1);
        ClickRow(host, 3);
        Equal("2 3", host.Values);
    }

    // ---- Items from a server ----

    [Test]
    public void AProviderFindsTheItems()
    {
        Desk host = new();
        List<(string Text, TaskCompletionSource<IEnumerable> Answer, CancellationToken Token)> asked = [];
        host.Box.SearchDelay = 0;
        host.Box.SearchProvider = (text, token) =>
        {
            asked.Add((text, new TaskCompletionSource<IEnumerable>(), token));
            return asked[^1].Answer.Task;
        };
        host.Box.SelectedItem = new Person(50, "From before", "");
        Open(host);
        host.Box.Editor.SelectAll();
        Type(host, "sm");
        True(asked.Select(a => a.Text).SequenceEqual(["s", "sm"]));
        True(asked[0].Token.IsCancellationRequested);
        True(host.Box.List.EmptyText.Contains("...", StringComparison.Ordinal));

        // The first answer comes last and is of no interest.
        asked[1].Answer.SetResult(new[] { new Person(60, "Smart", ""), new Person(61, "Smith", "") });
        DoEvents();
        asked[0].Answer.SetResult(new[] { new Person(62, "Sam", "") });
        DoEvents();
        Equal("60 61", host.Rows);
        Press(host, Keys.Down, Keys.Enter);
        Equal((61, "Smith"), (host.Box.SelectedValue, host.Box.Editor.Text));

        // The list goes, the value stays; a failure is told.
        Press(host, Keys.F4);
        asked[^1].Answer.SetException(new InvalidOperationException("no server"));
        DoEvents();
        Equal("", host.Rows);
        True(host.Box.List.EmptyText.Contains("no server", StringComparison.Ordinal));
        Press(host, Keys.Escape);
        Equal((61, "Smith"), (host.Box.SelectedValue, host.Box.Editor.Text));
    }

    // ---- The rest ----

    [Test]
    public void AClickElsewhereClosesTheList()
    {
        Desk host = Open();
        Type(host, "ben");
        Click(host.Panel, new Point(400, 280));
        Equal((false, ""), (host.Box.IsDropDownOpen, host.Box.Editor.Text));
        Press(host, Keys.F4);
        host.Box.Visibility = Visibility.Collapsed;
        DoEvents();
        False(host.Box.IsDropDownOpen);
        host.Box.Visibility = Visibility.Visible;
        DoEvents();
        host.Box.Focus();
        Press(host, Keys.F4);
        True(host.Box.IsDropDownOpen);
        host.Panel.Children.Remove(host.Box);
        DoEvents();
        False(host.Box.IsDropDownOpen);
    }

    [Test]
    public void EnterAndEscapeAreForTheWindowWhenTheListIsClosed()
    {
        Desk host = new();
        int accepted = 0, cancelled = 0;
        Button ok = new() { IsDefault = true }, cancel = new() { IsCancel = true };
        ok.Click += (_, _) => accepted++;
        cancel.Click += (_, _) => cancelled++;
        host.Place(ok, 200, 100);
        host.Place(cancel, 200, 130);
        Open(host);
        Press(host, Keys.F4, Keys.Down, Keys.Enter, Keys.F4, Keys.Escape);
        Equal((0, 0), (accepted, cancelled));
        Press(host, Keys.Enter, Keys.Escape);
        Equal((1, 1), (accepted, cancelled));
    }

    [Test]
    public void ItIsMirrored()
    {
        Desk host = new(multiple: true);
        host.Box.FlowDirection = FlowDirection.RightToLeft;
        host.Box.SelectedValues = new object[] { 1, 2 };
        host.Box.Width = 380;
        Open(host);
        True(host.Box.ShownTokens[0].PointToScreen(default).X > host.Box.ShownTokens[1].PointToScreen(default).X);
        Press(host, Keys.Right, Keys.Right, Keys.Delete);
        Equal("2", host.Values);
        ClickCross(host.Box.ShownTokens[0]);
        Equal("", host.Values);
        ClickPart(host, LookupPartKind.Button);
        True(host.Box.IsDropDownOpen);
        Near(host.Box.PointToScreen(default).X, host.Box.List.PointToScreen(default).X, 6);
        ClickRow(host, 4);
        Equal("4", host.Values);
    }

    [Test]
    public void TheListGetsAnotherSize()
    {
        Desk host = new();
        host.Box.DropDownResizable = true;
        Open(host);
        Press(host, Keys.F4);
        LookupDropDown list = host.Box.DropDown;
        Size size = new(list.ActualWidth, list.ActualHeight);
        LookupPart part = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(list)).Select(i => VisualTreeHelper.GetChild(list, i)).OfType<LookupPart>().Single(p => p.Kind == LookupPartKind.Grip);
        Point grip = part.TranslatePoint(new Point(9, 9), list);
        Mouse(list, grip, true);
        Mouse(list, grip + new Vector(60, 40));
        Mouse(list, grip + new Vector(60, 40), false);
        Equal((size.Width + 60, size.Height + 40), (list.ActualWidth, list.ActualHeight));
        Mouse(list, grip);
        Equal((size.Width + 60, size.Height + 40), (list.ActualWidth, list.ActualHeight));
        Press(host, Keys.Escape, Keys.F4);
        Equal((size.Width + 60, size.Height + 40), (list.ActualWidth, list.ActualHeight));
    }

    [Test]
    public void ScreenReadersGetNamesRolesAndValues()
    {
        Desk host = new(multiple: true);
        AutomationProperties.SetName(host.Box, "Team");
        host.Box.Width = 380;
        host.Box.SelectedValues = new object[] { 1, 2 };
        Open(host);
        AutomationPeer box = UIElementAutomationPeer.CreatePeerForElement(host.Box);
        IExpandCollapseProvider list = (IExpandCollapseProvider)box.GetPattern(PatternInterface.ExpandCollapse);
        Equal((AutomationControlType.ComboBox, "Team", "Anna Smith, Ben Jones"), (box.GetAutomationControlType(), box.GetName(), ((IValueProvider)box.GetPattern(PatternInterface.Value)).Value));
        Equal(ExpandCollapseState.Collapsed, list.ExpandCollapseState);
        List<AutomationPeer> parts = box.GetChildren();
        Equal("Team|Anna Smith|Ben Jones|Open", string.Join('|', parts.Select(p => p.GetName())));
        Equal("Edit|ListItem|ListItem|Button", string.Join('|', parts.Select(p => p.GetAutomationControlType())));
        True(parts.All(p => !p.GetBoundingRectangle().IsEmpty));
        ((IInvokeProvider)parts[1].GetPattern(PatternInterface.Invoke)).Invoke();
        DoEvents();
        Equal("2", host.Values);
        list.Expand();
        DoEvents();
        Equal(ExpandCollapseState.Expanded, list.ExpandCollapseState);
        box.ResetChildrenCache();
        parts = box.GetChildren();
        Equal("Team|Ben Jones|Close||Select all|Selected: 1", string.Join('|', parts.Select(p => p.GetName())));
        AutomationPeer row = parts[3].GetChildren().First(p => p.GetName() == "Chloé Martin");
        ISelectionItemProvider item = (ISelectionItemProvider)row.GetPattern(PatternInterface.SelectionItem);
        False(item.IsSelected);
        item.AddToSelection();
        item.AddToSelection();
        Equal((true, "2 3"), (item.IsSelected, host.Values));
        item.RemoveFromSelection();
        Equal("2", host.Values);
        DoEvents();
        IToggleProvider all = (IToggleProvider)parts[4].GetPattern(PatternInterface.Toggle);
        Equal(ToggleState.Indeterminate, all.ToggleState);
        all.Toggle();
        Equal(6, host.Box.SelectedValues.Count);
        list.Collapse();
        False(host.Box.IsDropDownOpen);
        ((IValueProvider)box.GetPattern(PatternInterface.Value)).SetValue("eve brown");
        Equal("5", host.Values);
    }

    [Test]
    public void AnAgentUsesIt()
    {
        Desk host = Open(new Desk(multiple: true, columns: true));
        IAutomationActions actions = host.Box;
        object Run(string name, string argument = null, string parameter = "item")
            => actions.Invoke(name, argument is null ? new Dictionary<string, object>() : new Dictionary<string, object> { [parameter] = argument });
        Run("select", "Ben Jones");
        Run("select", "5");
        Equal("2 5", host.Values);
        Run("unselect", "ben jones");
        Equal("5", host.Values);
        Throws<InvalidOperationException>(() => Run("select", "nobody"));
        Run("search", "smith", "text");
        AutomationDataPage page = ((IAutomationData)host.Box).GetData(1, 5);
        Equal(2, page.Count);
        Equal("Dan Smith", page.Rows.Single()[0]);
        True(page.Columns.SequenceEqual(["Text", "Value", "Selected", "Name", "City"]));
        Run("collapse");
        Run("clear");
        Equal("", host.Values);
        host.Box.IsReadOnly = true;
        Throws<InvalidOperationException>(() => Run("select", "Ben Jones"));
    }

    [Test]
    public void AnotherThreadChangesTheList()
    {
        Desk host = Open();
        host.Box.SelectedValue = 9;
        Task.Run(() => host.Items.Add(new Person(9, "Late", ""))).Wait();
        DoEvents();
        Equal("Late", host.Box.Editor.Text);
        Press(host, Keys.F4);
        Task.Run(() => host.Items.RemoveAt(0)).Wait();
        DoEvents();
        Equal("2 3 4 5 6 9", host.Rows);
    }

    [Test]
    public void AClosedWindowIsForgotten()
    {
        ObservableCollection<Person> items = People();
        WeakReference box = Use();
        for (int i = 0; i < 10 && box.IsAlive; i++)
        {
            DoEvents();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        False(box.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Use()
        {
            Desk host = new(multiple: true);
            host.Box.ItemsSource = items;
            Open(host);
            Type(host, "smith");
            Press(host, Keys.Control | Keys.A, Keys.Enter, Keys.Escape);
            host.Box.ClearSelection();
            host.Panel.Children.Clear();
            CloseWindows();
            return new WeakReference(host.Box);
        }
    }

    [Test]
    public void ManyItemsAreFast()
    {
        Desk host = Open(new Desk(multiple: true, columns: true));
        List<Person> many = [.. Enumerable.Range(0, 100_000).Select(i => new Person(i, $"Person {i % 977} {i}", $"City {i % 313}"))];
        host.Box.ItemsSource = many;
        long Time(Action action)
        {
            long from = Stopwatch.GetTimestamp();
            action();
            DoEvents();
            return (long)Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        }

        long[] times =
        [
            Time(() => Press(host, Keys.F4)), Time(() => Type(host, "9")), Time(() => Type(host, "9")), Time(() => Type(host, " city 12")),
            Time(() => host.Box.Editor.Text = ""), Time(() => Press(host, Keys.Control | Keys.A)), Time(() => ClickRow(host, 1)), Time(() => host.Box.SelectedValue = 99_999),
        ];
        Equal(1, host.Box.SelectedCount);
        True(times.Max() < 4000, "ms: " + string.Join(", ", times));
        Console.WriteLine("LookupBox, 100,000 items, ms (open, first letter, second, 8 letters, no search, all, one of them, value): " + string.Join(", ", times));
    }

    /// <summary>An item that comes while the list is open isn't offered as a new one.</summary>
    [Test]
    public void ItemsThatComeWhileOpenAreFound()
    {
        Desk host = new(multiple: true);
        host.Box.AllowNewItems = true;
        int asked = 0;
        host.Box.NewItemRequested += (_, _) => asked++;
        Open(host);
        Type(host, "Zoe");
        Equal("Zoe", host.Box.NewText);
        host.Items.Add(new Person(77, "Zoe", "Oslo"));
        DoEvents();
        Null(host.Box.NewText);
        Press(host, Keys.Control | Keys.Enter);
        Equal((0, "77"), (asked, host.Values));

        // So is one that has this name now.
        Type(host, "Zo");
        Equal("Zo", host.Box.NewText);
        host.Items[^1].Name = "Zo";
        DoEvents();
        Null(host.Box.NewText);
    }

    /// <summary>Random moves of a user, compared after each with what the field must be.</summary>
    [Test]
    public void RandomMovesKeepItWhole()
    {
        s_quick = true;
        try
        {
            for (int seed = 1; seed <= 6; seed++)
            {
                RandomMoves(seed, 300);
                CloseWindows();
            }
        }
        finally
        {
            s_quick = false;
        }
    }

    private void RandomMoves(int seed, int steps)
    {
        Random random = new(seed);
        bool multiple = seed % 2 == 0;
        Desk host = new(multiple, columns: seed % 3 == 0);
        LookupBox box = host.Box;
        box.FlowDirection = seed % 4 == 0 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        box.MaxTokenLines = 1 + (seed % 3);
        box.AllowNewItems = seed % 5 == 0;
        box.DropDownResizable = seed % 3 == 1;
        box.ShowClearButton = seed % 2 == 1;
        box.NewItemRequested += (_, e) =>
        {
            Person made = new(1000 + host.Items.Count + random.Next(100000), e.Text, "");
            host.Items.Add(made);
            e.Item = made;
        };
        Open(host);
        int[] keys = [Keys.Down, Keys.Up, Keys.Enter, Keys.Escape, Keys.F4, Keys.Back, Keys.Delete, Keys.Left, Keys.Right, Keys.Home, Keys.End, Keys.PageDown, Keys.Tab, Keys.F6, Keys.Control | Keys.A, Keys.Control | Keys.Enter, Keys.Shift | Keys.Left];
        string[] texts = ["a", "s", "smith", "jo", " ", "é", ";", "xx", "1", "Eve Brown"];
        for (int step = 0; step < steps; step++)
        {
            string before = host.Values;
            int changes = host.Changes;
            switch (random.Next(12))
            {
                case < 5:
                    Press(host, keys[random.Next(keys.Length)]);
                    break;
                case < 8:
                    Type(host, texts[random.Next(texts.Length)]);
                    break;
                case 8:
                    Click(box, new Point(random.Next((int)box.ActualWidth), random.Next((int)box.ActualHeight)));
                    break;
                case 9 when box.IsDropDownOpen:
                    Click(box.DropDown, new Point(random.Next(12, (int)box.DropDown.ActualWidth - 12), random.Next(12, (int)box.DropDown.ActualHeight - 12)));
                    break;
                case 10 when random.Next(4) == 0:
                    if (host.Items.Count > 3 && random.Next(2) == 0)
                    {
                        host.Items.RemoveAt(random.Next(host.Items.Count));
                    }
                    else
                    {
                        host.Items.Insert(0, new Person(200 + step, "New " + step, "Paris"));
                    }

                    break;
                case 11 when random.Next(4) == 0:
                    box.SelectedValue = random.Next(8);
                    break;
                default:
                    box.Focus();
                    break;
            }

            Pump();
            string where = $"seed {seed}, step {step}";
            True(multiple || box.SelectedValues.Count <= 1, where);
            True(box.SelectedValues.Cast<object>().Distinct().Count() == box.SelectedValues.Count, where);
            True((before != host.Values) == (changes != host.Changes), $"{where}: {before} to {host.Values}, {host.Changes - changes} events");
            True(box.IsDropDownOpen == (box.DropDown?.Popup.IsOpen == true), where);
            True(!box.IsDropDownOpen || box.IsKeyboardFocusWithin, where);
            Verify(box, where);
            True(host.Items.All(i => box.IsSelected(i) == box.SelectedValues.Contains(i.Id)), where);
            if (!box.IsKeyboardFocusWithin)
            {
                True(box.Editor.Text == (multiple ? "" : box.Text), $"{where}: '{box.Editor.Text}', '{box.Text}'");
            }
        }
    }
}
