// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Suite;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>The tree data grid: rows, columns, bindings, mouse, keys, editing, dragging, templates, screen readers, automation.</summary>
public sealed class TreeDataGridTests : ModernTest
{
    private const int Tab = 0x09, Enter = 0x0D, Escape = 0x1B, Space = 0x20, PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
        A = 0x41, C = 0x43, Multiply = 0x6A, Add = 0x6B, Subtract = 0x6D, F2 = 0x71, F3 = 0x72, Plus = 0xBB, Minus = 0xBD;

    public sealed class Node(string name, int size = 0, params Node[] children) : INotifyPropertyChanged
    {
        private string _name = name;
        private int _size = size;
        private bool? _done = false;
        private bool _open;

        public string Name { get => _name; set => Set(ref _name, value); }

        public int Size { get => _size; set => Set(ref _size, value); }

        public bool? Done { get => _done; set => Set(ref _done, value); }

        public bool IsOpen { get => _open; set => Set(ref _open, value); }

        public ObservableCollection<Node> Children { get; } = [.. children];

        public event PropertyChangedEventHandler PropertyChanged;

        internal int Listeners => PropertyChanged?.GetInvocationList().Length ?? 0;

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public override string ToString() => Name;
    }

    private static ObservableCollection<Node> Tree() =>
    [
        new("Berries", 30, new Node("Raspberry", 3), new Node("Blueberry", 1, new Node("Wild", 7), new Node("Garden", 5)), new Node("Currant", 2)),
        new("Apples", 10, new Node("Cox", 4), new Node("Gala", 9)),
        new("Citrus", 20),
    ];

    private sealed class Desk
    {
        internal readonly TreeDataGrid Grid = new() { CanUserReorderRows = true, ChildrenMemberPath = "Children" };
        internal readonly ObservableCollection<Node> Items;
        internal HeadlessWindow Window;

        internal Desk(ObservableCollection<Node> items = null)
        {
            Items = items ?? Tree();
            Grid.Columns.AddText("Name", "Name", 200);
            Grid.Columns.AddText("Size", "Size", 80).TextAlignment = TreeDataGridTextAlignment.End;
            Grid.Columns.AddCheckBox("Done", "Done", 60);
            Grid.ItemsSource = Items;
        }

        internal string Names => string.Join(' ', Grid.Rows.Select(r => r.Item));

        internal string Selected => string.Join(' ', Grid.SelectedRows.Select(r => r.Item));

        internal TreeDataGridRow Row(string name) => Grid.Rows.Single(r => ((Node)r.Item).Name == name);

        internal Point At(string name, int column = 0)
        {
            Rect cell = Grid.GetCellBounds(Row(name), Grid.Columns[column]);
            return new Point(cell.Right - 12, cell.Y + cell.Height / 2);
        }

        internal Point Expander(string name)
        {
            TreeDataGridRow row = Row(name);
            Rect cell = Grid.GetCellBounds(row, Grid.Columns[0]);
            return new Point(cell.X + row.Level * Grid.Indent + 10, cell.Y + cell.Height / 2);
        }

        internal Point Header(int column)
        {
            Rect header = Grid.GetHeaderBounds(Grid.Columns[column]);
            return new Point(header.X + header.Width / 2, header.Y + header.Height / 2);
        }

        internal void Mouse(Point p, bool? down = null, PointerButton button = PointerButton.Left)
        {
            Point at = PointIn(Grid, p);
            Window.MouseMove(at.X, at.Y);
            if (down == true)
            {
                Window.MouseDown(at.X, at.Y, button);
            }
            else if (down == false)
            {
                Window.MouseUp(at.X, at.Y, button);
            }

            Pump();
        }

        internal void Click(Point p, KeyModifiers keys = KeyModifiers.None, PointerButton button = PointerButton.Left)
        {
            Hold(keys, true);
            Mouse(p, true, button);
            Mouse(p, false, button);
            Hold(keys, false);
        }

        /// <summary>A click that isn't the second one of a double click.</summary>
        internal void Tap(Point p, KeyModifiers keys = KeyModifiers.None, PointerButton button = PointerButton.Left)
        {
            Click(new Point(Grid.ActualWidth - 3, 3), button: PointerButton.Middle);
            Click(p, keys, button);
        }

        internal void DoubleClick(Point p)
        {
            Tap(p);
            Click(p);
        }

        private void Hold(KeyModifiers keys, bool down)
        {
            foreach ((KeyModifiers modifier, int key) in new[] { (KeyModifiers.Shift, 0xA0), (KeyModifiers.Control, 0xA2), (KeyModifiers.Alt, 0xA4) })
            {
                if (keys.HasFlag(modifier))
                {
                    if (down)
                    {
                        Window.KeyDown(key);
                    }
                    else
                    {
                        Window.KeyUp(key);
                    }
                }
            }
        }

        internal void Key(params int[] keys)
        {
            foreach (int key in keys)
            {
                Press(key);
            }
        }

        internal void Press(int key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.Key(key, modifiers);
            Pump();
        }

        internal void Type(string text)
        {
            Window.Type(text);
            Pump();
        }

        internal TextBox Editor => Keyboard.FocusedElement as TextBox;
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

        System.Windows.Threading.DispatcherFrame frame = new();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private Desk Open(Desk desk = null, double width = 500, double height = 300, bool dark = false)
    {
        desk ??= new Desk();
        desk.Window = Host(desk.Grid, width, height, dark);
        desk.Grid.Focus();
        DoEvents();
        return desk;
    }

    private static void Same(string expected, IEnumerable<object> actual) => Equal(expected, string.Join(", ", actual));

    // ---- Rows ----

    [Test]
    public void RowsOpenWithTheArrowAndTheKeyboard()
    {
        Desk desk = Open();
        Equal("Berries Apples Citrus", desk.Names);
        desk.Click(desk.Expander("Berries"));
        Equal("Berries Raspberry Blueberry Currant Apples Citrus", desk.Names);
        desk.Click(desk.At("Blueberry"));
        desk.Key(Right);
        Equal("Berries Raspberry Blueberry Wild Garden Currant Apples Citrus", desk.Names);
        desk.Key(Right);
        Equal("Wild", desk.Selected);
        desk.Key(Left);
        Equal("Blueberry", desk.Selected);
        desk.Key(Left);
        Equal("Berries Raspberry Blueberry Currant Apples Citrus", desk.Names);
        desk.Key(Left, Left);
        Equal("Berries Apples Citrus", desk.Names);

        // A leaf has no arrow: the click selects it.
        desk.Click(desk.Expander("Citrus"));
        Equal("Citrus", desk.Selected);
    }

    [Test]
    public void ChangesOfTheListsShow()
    {
        Desk desk = Open();
        desk.Items[2].Children.Add(new Node("Lemon"));
        DoEvents();
        desk.Click(desk.Expander("Citrus"));
        Equal("Berries Apples Citrus Lemon", desk.Names);
        desk.Items[2].Children.Clear();
        desk.Items.Insert(0, new Node("Nuts"));
        desk.Items.RemoveAt(1);
        Equal("Nuts Apples Citrus", desk.Names);
        desk.Items.Clear();
        DoEvents();
        Equal(0, desk.Grid.Rows.Count);
        desk.Key(Down, Enter, F2, Space, End);
        desk.Click(new Point(50, 60));
        desk.Items.Add(new Node("Again"));
        desk.Key(Down);
        Equal("Again", desk.Selected);
    }

    [Test]
    public void ExpansionIsBoundToTheItemsAndCanBeCancelled()
    {
        Desk desk = new();
        desk.Items[1].IsOpen = true;
        desk.Grid.IsExpandedMemberPath = "IsOpen";
        Open(desk);
        Equal("Berries Apples Cox Gala Citrus", desk.Names);
        desk.Click(desk.Expander("Apples"));
        True(!desk.Items[1].IsOpen);
        desk.Grid.RowExpanding += (_, e) => e.Cancel = ((Node)e.Item).Name == "Berries";
        desk.Click(desk.Expander("Berries"));
        Equal("Berries Apples Citrus", desk.Names);
        desk.Items[0].IsOpen = true;
        Equal("Berries Raspberry Blueberry Currant Apples Citrus", desk.Names);
    }

    [Test]
    public void ATableIsShownAndSorted()
    {
        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Text");
        table.Rows.Add(2, "b");
        table.Rows.Add(1, "a");
        TreeDataGrid grid = new() { ItemsSource = table };
        grid.Columns.AddText("Id", "Id");
        grid.Columns.AddText("Text", "[Text]");
        Host(grid, 300, 200);
        grid.ActualSource.SortBy(new TreeDataGridSortDescription("Id"));
        Same("a, b", grid.Rows.Select(r => grid.Columns[1].Definition.GetText(r)));
        table.Rows.Add(0, "c");
        True(grid.BeginEdit(grid.Rows[0], grid.Columns[1]));
        ((TextBox)Keyboard.FocusedElement).Text = "z";
        True(grid.CommitEdit());
        Equal("z", table.Rows[2]["Text"]);
    }

    [Test]
    public void AnotherThreadChangesTheLists()
    {
        Desk desk = Open();
        Thread thread = new(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                desk.Items.Insert(0, new Node("t" + i));
            }

            desk.Items[^1].Name = "Lemons";
        });
        thread.Start();
        thread.Join();
        DoEvents();
        Equal(103, desk.Grid.Rows.Count);
        Equal("t99", desk.Grid.Rows[0].Item.ToString());
    }

    // ---- Order and filter ----

    [Test]
    public void HeadersOrderTheRows()
    {
        Desk desk = Open();
        List<string> events = [];
        desk.Grid.ColumnSorting += (_, e) => events.Add(e.Column?.Header + " " + e.SortDescriptions.Count);
        desk.Click(desk.Header(1));
        Equal("Apples Citrus Berries", desk.Names);
        desk.Click(desk.Header(1));
        Equal("Berries Citrus Apples", desk.Names);
        desk.Grid.AllowTriStateSorting = true;
        desk.Click(desk.Header(1));
        Equal("Berries Apples Citrus", desk.Names);

        desk.Click(desk.Header(2));
        desk.Click(desk.Header(0), KeyModifiers.Shift);
        Equal("Apples Berries Citrus", desk.Names);
        Same("Done, Name", desk.Grid.ActualSource.SortDescriptions.Select(d => d.SortMemberPath));
        desk.Click(desk.Header(0), KeyModifiers.Control);
        True(!desk.Grid.ActualSource.IsSorted);
        Same("Size 1, Size 1, Size 0, Done 1, Name 2,  0", events);

        desk.Grid.ColumnSorting += (_, e) => e.Cancel = true;
        desk.Click(desk.Header(0));
        True(!desk.Grid.ActualSource.IsSorted);
    }

    [Test]
    public void TheKeyboardOrdersAndResizesColumns()
    {
        Desk desk = Open();
        desk.Tap(desk.At("Berries"));
        desk.Press(Right, KeyModifiers.Control);
        desk.Key(F3);
        Equal("Apples Citrus Berries", desk.Names);
        double width = desk.Grid.Columns[1].ActualWidth;
        desk.Press(Plus, KeyModifiers.Control);
        desk.Press(Add, KeyModifiers.Control);
        desk.Press(Minus, KeyModifiers.Control);
        Equal(width + 10, desk.Grid.Columns[1].ActualWidth);
    }

    [Test]
    public void AFilterKeepsWhatIsAbove()
    {
        Desk desk = Open();
        desk.Grid.Filter = item => ((Node)item).Name.Contains('W');
        Equal("Berries Blueberry Wild", desk.Names);
        DoEvents();
        desk.Click(desk.Expander("Blueberry"));
        Equal("Berries Blueberry", desk.Names);
        desk.Grid.Filter = null;
        Equal("Berries Apples Citrus", desk.Names);
    }

    // ---- Selection ----

    [Test]
    public void RowsAreSelectedWithMouseAndKeys()
    {
        Desk desk = new();
        desk.Grid.SelectionMode = TreeDataGridSelectionMode.Multiple;
        Open(desk);
        desk.Grid.ActualSource.ExpandAll();
        DoEvents();
        desk.Tap(desk.At("Raspberry"));
        desk.Tap(desk.At("Garden"), KeyModifiers.Shift);
        Equal("Raspberry Blueberry Wild Garden", desk.Selected);
        desk.Tap(desk.At("Wild"), KeyModifiers.Control);
        desk.Tap(desk.At("Citrus"), KeyModifiers.Control);
        Equal("Raspberry Blueberry Garden Citrus", desk.Selected);
        desk.Tap(desk.At("Garden"));
        Equal("Garden", desk.Selected);
        desk.Press(Down, KeyModifiers.Shift);
        desk.Press(Down, KeyModifiers.Shift);
        Equal("Garden Currant Apples", desk.Selected);
        desk.Press(A, KeyModifiers.Control);
        Equal(desk.Grid.Rows.Count, desk.Grid.SelectedRows.Count);
        desk.Tap(desk.At("Cox"), button: PointerButton.Right);
        Equal(desk.Grid.Rows.Count, desk.Grid.SelectedRows.Count);
        desk.Key(Home);
        Equal("Berries", desk.Selected);
        desk.Tap(desk.At("Cox"), button: PointerButton.Right);
        Equal("Cox", desk.Selected);
    }

    [Test]
    public void CellsAreSelectedAndCopied()
    {
        Desk desk = new();
        desk.Grid.SelectionMode = TreeDataGridSelectionMode.Multiple;
        desk.Grid.SelectionUnit = TreeDataGridSelectionUnit.Cell;
        desk.Grid.CanUserReorderRows = false;
        Open(desk);
        desk.Mouse(desk.At("Berries"), true);
        desk.Mouse(desk.At("Apples", 1));
        desk.Mouse(desk.At("Apples", 1), false);
        Equal(4, desk.Grid.SelectedCells.Count);
        desk.Press(C, KeyModifiers.Control);
        Equal($"Berries\t30{Environment.NewLine}Apples\t10{Environment.NewLine}", Clipboard.GetText());
        desk.Key(Right);
        Equal("Done", desk.Grid.SelectedCells.Single().Column.Header);
        desk.Key(Home);
        desk.Press(End, KeyModifiers.Shift);
        Equal(3, desk.Grid.SelectedCells.Count);
        True(desk.Grid.GetCell(desk.Row("Apples"), desk.Grid.Columns[1]).IsSelected);
    }

    [Test]
    public void TypedLettersSearch()
    {
        Desk desk = Open();
        desk.Grid.ActualSource.ExpandAll();
        DoEvents();
        desk.Type("cu");
        Equal("Currant", desk.Selected);
        desk.Grid.IsTextSearchEnabled = false;
        desk.Type("g");
        Equal("Currant", desk.Selected);
    }

    public sealed class Model : INotifyPropertyChanged
    {
        private Node _selected;
        private ObservableCollection<Node> _items;

        public ObservableCollection<Node> Items { get => _items; set => Set(ref _items, value); }

        public Node Selected { get => _selected; set => Set(ref _selected, value); }

        public ObservableCollection<Node> Chosen { get; } = [];

        public bool ShowsSize { get; set; } = true;

        public event PropertyChangedEventHandler PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    [Test]
    public void AViewModelIsBoundInXaml()
    {
        TreeDataGrid grid = (TreeDataGrid)XamlReader.Parse("""
            <suite:TreeDataGrid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:suite="urn:wpf-nt:suite"
                ItemsSource="{Binding Items}" ChildrenMemberPath="Children" SelectionMode="Multiple" SelectedItem="{Binding Selected}" SelectedItems="{Binding Chosen}">
              <suite:TreeDataGrid.CellStyle>
                <Style TargetType="suite:TreeDataGridCell">
                  <Style.Triggers><DataTrigger Binding="{Binding Size}" Value="20"><Setter Property="Background" Value="#FF00C000"/></DataTrigger></Style.Triggers>
                </Style>
              </suite:TreeDataGrid.CellStyle>
              <suite:TreeDataGridTextColumn Header="Name" Binding="{Binding Name}" Width="*"/>
              <suite:TreeDataGridTextColumn Header="Size" Binding="{Binding Size, StringFormat=N1}" Width="80" IsVisible="{Binding ShowsSize}"/>
              <suite:TreeDataGridTemplateColumn Header="Bar" Width="90" SortMemberPath="Size">
                <suite:TreeDataGridTemplateColumn.CellTemplate><DataTemplate><Button Content="{Binding Size}" Padding="2,0"/></DataTemplate></suite:TreeDataGridTemplateColumn.CellTemplate>
              </suite:TreeDataGridTemplateColumn>
            </suite:TreeDataGrid>
            """);
        ObservableCollection<Node> items = Tree();

        // The selection is there before the items.
        Model model = new() { Selected = items[1] };
        grid.DataContext = model;
        HeadlessWindow window = Host(grid, 500, 300);
        Same("", grid.SelectedRows);
        Equal("Apples", model.Selected.Name);
        model.Items = items;
        DoEvents();
        Same("Apples", grid.SelectedRows.Select(r => r.Item));
        Same("Apples", model.Chosen);
        model.Chosen.Add(items[2]);
        Same("Apples, Citrus", grid.SelectedRows.Select(r => r.Item));
        grid.ActualSource.SelectRows([grid.Rows[0]]);
        Same("Berries", model.Chosen);
        Equal("Berries", model.Selected.Name);
        Equal("30.0", grid.GetCell(grid.Rows[0], grid.Columns[1]).Text.Replace(',', '.'));
        DoEvents();
        Rect citrus = grid.GetCellBounds(grid.Rows[2], grid.Columns[0]);
        Color color = PixelAt(window, (int)citrus.Right - 10, (int)citrus.Y + 5);
        Equal(Color.FromRgb(0, 0xC0, 0), color);
        model.ShowsSize = false;
        Button button = (Button)VisualTreeHelper.GetChild(grid.GetCell(grid.Rows[1], grid.Columns[2]).CellContent, 0);
        Equal(10, button.Content);

        // With the focus in a cell its row is selected.
        button.Focus();
        Same("Apples", model.Chosen);
    }

    [Test]
    public void BindingsConvertBothWays()
    {
        Desk desk = new();
        desk.Grid.Columns[1] = new TreeDataGridTextColumn { Header = "Twice", Width = 80, Binding = new Binding("Size") { Converter = new Twice() } };
        desk.Grid.Columns[0].IsEnabledBinding = new Binding("Done") { Converter = new Not() };
        desk.Grid.Columns.Add(new TreeDataGridTextColumn { Header = "Both", Binding = new MultiBinding { StringFormat = "{0}/{1}", Bindings = { new Binding("Name"), new Binding("Size") } } });
        Open(desk, 700);
        Equal("20", desk.Grid.GetCell(desk.Row("Apples"), desk.Grid.Columns[1]).Text);
        True(desk.Grid.BeginEdit(desk.Row("Apples"), desk.Grid.Columns[1]));
        desk.Editor.Text = "50";
        True(desk.Grid.CommitEdit());
        Equal(25, desk.Items[1].Size);
        True(desk.Grid.BeginEdit(desk.Row("Apples"), desk.Grid.Columns[0]));
        desk.Items[1].Done = true;
        True(!desk.Grid.IsEditing);
        True(!desk.Grid.BeginEdit(desk.Row("Apples"), desk.Grid.Columns[0]));
        Equal("Apples/25", desk.Grid.GetCell(desk.Row("Apples"), desk.Grid.Columns[3]).Text);
    }

    private sealed class Twice : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (int)value * 2;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => int.Parse((string)value, culture) / 2;
    }

    private sealed class Not : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    }

    // ---- Editing ----

    [Test]
    public void ACellIsEdited()
    {
        Desk desk = Open();
        desk.Click(desk.At("Apples", 1));
        desk.Key(F2);
        TextBox box = desk.Editor;
        Equal("10", box.Text);
        box.Text = "ten";
        desk.Key(Enter);
        True(desk.Grid.IsEditing);
        True(AutomationProperties.GetHelpText(box).Contains("ten"));
        box.Text = "11";
        desk.Key(Tab);
        Equal(11, desk.Items[1].Size);

        // Tab goes on in the next cell that can be edited: not the check box.
        Equal("Citrus", desk.Editor.Text);
        desk.Editor.Text = "x";
        desk.Key(Escape);
        True(!desk.Grid.IsEditing);
        Equal("Citrus", desk.Items[2].Name);
        True(desk.Grid.IsKeyboardFocused);

        desk.DoubleClick(desk.At("Apples"));
        desk.Editor.Text = "Pears";
        desk.Tap(desk.At("Berries"));
        Equal("Pears", desk.Items[1].Name);
        desk.Grid.IsReadOnly = true;
        desk.Key(F2);
        True(!desk.Grid.IsEditing);
    }

    [Test]
    public void GesturesStartTheEditing()
    {
        Desk desk = Open();
        ((TreeDataGridTextColumn)desk.Grid.Columns[0]).BeginEditGestures = TreeDataGridEditGestures.Tap | TreeDataGridEditGestures.WhenSelected | TreeDataGridEditGestures.Typing;
        desk.Tap(desk.At("Apples"));
        True(!desk.Grid.IsEditing);
        desk.Tap(desk.At("Apples"));
        True(desk.Grid.IsEditing);
        desk.Key(Escape);
        desk.Type("q");
        Equal("q", desk.Editor.Text);
        desk.Key(Enter);
        Equal("q", desk.Items[1].Name);
    }

    [Test]
    public void CheckBoxesAreClicked()
    {
        Desk desk = Open();
        Rect cell = desk.Grid.GetCellBounds(desk.Row("Apples"), desk.Grid.Columns[2]);
        Point box = new(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
        desk.Tap(box);
        Equal(true, desk.Items[1].Done);
        desk.Key(Space);
        Equal(false, desk.Items[1].Done);
        ((TreeDataGridCheckBoxColumn)desk.Grid.Columns[2]).IsThreeState = true;
        desk.Tap(box);
        desk.Tap(box);
        Equal(null, desk.Items[1].Done);
    }

    [Test]
    public void RowsAreActivated()
    {
        Desk desk = Open();
        List<string> activated = [];
        desk.Grid.RowActivated += (_, e) => activated.Add(e.Item.ToString()!);
        ((TreeDataGridTextColumn)desk.Grid.Columns[0]).BeginEditGestures = TreeDataGridEditGestures.F2;
        desk.DoubleClick(desk.At("Apples"));
        desk.Key(Down, Enter);
        desk.Grid.RowActivationGestures = TreeDataGridActivationGestures.Tap;
        desk.Tap(desk.At("Berries"));
        desk.Key(Enter);
        Same("Apples, Citrus, Berries", activated);
    }

    [Test]
    public void AnElementInACellCanKeepADoubleClick()
    {
        Desk desk = new();
        FrameworkElementFactory text = new(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        text.SetValue(TreeDataGrid.IgnoreRowActivationProperty, true);
        desk.Grid.Columns.AddTemplate("Quiet", new DataTemplate { VisualTree = text }, 100);
        Open(desk);
        int activated = 0;
        desk.Grid.RowActivated += (_, _) => activated++;
        desk.DoubleClick(desk.Grid.GetCellBounds(desk.Row("Apples"), desk.Grid.Columns[3]).TopLeft + new Vector(6, 8));
        Equal((0, "Apples"), (activated, desk.Selected));
        desk.DoubleClick(desk.At("Apples", 2) + new Vector(8, 0));
        Equal(1, activated);
    }

    // ---- Dragging ----

    [Test]
    public void RowsAreDragged()
    {
        Desk desk = Open();
        desk.Grid.ActualSource.ExpandAll();
        DoEvents();
        Rect blueberry = desk.Grid.GetRowBounds(desk.Row("Blueberry"));
        desk.Mouse(desk.At("Cox"), true);
        desk.Mouse(new Point(60, blueberry.Y + 2));
        Equal("Berries Raspberry Blueberry Wild Garden Currant Apples Cox Gala Citrus", desk.Names);
        desk.Mouse(new Point(60, blueberry.Y + 2), false);
        Equal("Berries Raspberry Cox Blueberry Wild Garden Currant Apples Gala Citrus", desk.Names);
        Equal("Cox", desk.Selected);

        // Into a row, with everything below it.
        desk.Mouse(desk.At("Blueberry"), true);
        Rect citrus = desk.Grid.GetRowBounds(desk.Row("Citrus"));
        desk.Mouse(new Point(60, citrus.Y + citrus.Height / 2));
        desk.Mouse(new Point(60, citrus.Y + citrus.Height / 2), false);
        Equal("Berries Raspberry Cox Currant Apples Gala Citrus Blueberry Wild Garden", desk.Names);

        // Not into itself, and Escape leaves everything.
        desk.Mouse(desk.At("Citrus"), true);
        Rect wild = desk.Grid.GetRowBounds(desk.Row("Wild"));
        desk.Mouse(new Point(60, wild.Y + 9));
        desk.Mouse(new Point(60, wild.Y + 9), false);
        desk.Mouse(desk.At("Gala"), true);
        desk.Mouse(new Point(60, citrus.Y + 9));
        desk.Key(Escape);
        desk.Mouse(new Point(60, citrus.Y + 9), false);
        Equal("Berries Raspberry Cox Currant Apples Gala Citrus Blueberry Wild Garden", desk.Names);
    }

    [Test]
    public void ARowOpensWhileOneRestsOnItAndTheGridScrolls()
    {
        Desk desk = Open(height: 120);
        desk.Mouse(desk.At("Citrus"), true);
        Rect berries = desk.Grid.GetRowBounds(desk.Row("Berries"));
        Point middle = new(60, berries.Y + berries.Height / 2);
        desk.Mouse(middle);
        Wait(1000);
        Equal(6, desk.Grid.Rows.Count);
        for (int i = 0; i < 10; i++)
        {
            desk.Grid.DragTick(new Point(60, desk.Grid.ActualHeight - 4));
        }

        True(!desk.Grid.GetRowBounds(desk.Row("Citrus")).IsEmpty);
        desk.Mouse(middle, false);
    }

    [Test]
    public void AltAndArrowsMoveRows()
    {
        Desk desk = Open();
        desk.Click(desk.At("Citrus"));
        desk.Press(Up, KeyModifiers.Alt);
        desk.Press(Right, KeyModifiers.Alt);
        Equal("Berries Raspberry Blueberry Currant Citrus Apples", desk.Names);
        desk.Press(Left, KeyModifiers.Alt);
        Same("Berries, Citrus, Apples", desk.Items);
        Equal("Citrus", desk.Selected);
    }

    // ---- Columns ----

    [Test]
    public void ColumnsShareTheWidth()
    {
        Desk desk = new();
        desk.Grid.Columns[0].Width = TreeDataGridLength.Star(2);
        desk.Grid.Columns[1].Width = TreeDataGridLength.Parse("*");
        Open(desk);
        Equal((292.0, 146.0, 60.0), (desk.Grid.Columns[0].ActualWidth, desk.Grid.Columns[1].ActualWidth, desk.Grid.Columns[2].ActualWidth));
        desk.Grid.Columns[1].IsVisible = false;
        Equal(438.0, desk.Grid.Columns[0].ActualWidth);

        // Dragging the edge gives it a width of its own.
        Rect header = desk.Grid.GetHeaderBounds(desk.Grid.Columns[0]);
        desk.Mouse(new Point(header.Right - 1, 10), true);
        desk.Mouse(new Point(header.Right - 101, 10));
        desk.Mouse(new Point(header.Right - 101, 10), false);
        Equal(338.0, desk.Grid.Columns[0].ActualWidth);
        True(!desk.Grid.ActualSource.IsSorted);
        Equal(338.0, desk.Grid.Columns[0].Width.Value);

        desk.Grid.ColumnFitting = TreeDataGridColumnFitting.FitToViewport;
        Near(498, desk.Grid.Columns[0].ActualWidth + desk.Grid.Columns[2].ActualWidth);
    }

    [Test]
    public void AutoColumnsGrowWithTheirCells()
    {
        Desk desk = new();
        desk.Grid.Columns[0].Width = TreeDataGridLength.Auto;
        Open(desk);
        double width = desk.Grid.Columns[0].ActualWidth;
        desk.Items[0].Name = new string('m', 40);
        True(desk.Grid.Columns[0].ActualWidth > width + 100);
        desk.Items[0].Name = "b";
        Rect header = desk.Grid.GetHeaderBounds(desk.Grid.Columns[0]);
        desk.DoubleClick(new Point(header.Right - 1, 10));
        True(desk.Grid.Columns[0].ActualWidth < width + 10);
    }

    [Test]
    public void FrozenColumnsStay()
    {
        foreach (bool rtl in new[] { false, true })
        {
            Desk desk = new();
            desk.Grid.FrozenColumnCount = 1;
            desk.Grid.Columns[0].Width = 100;
            desk.Grid.Columns[1].Width = 200;
            desk.Grid.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Open(desk, 260);
            Rect frozen = desk.Grid.GetCellBounds(desk.Row("Apples"), desk.Grid.Columns[0]);
            desk.Click(desk.At("Apples"));
            Equal("Apples", desk.Selected);
            True(desk.Grid.GetCellBounds(desk.Row("Apples"), desk.Grid.Columns[2]).IsEmpty);
            True(desk.Grid.GetCell(desk.Row("Apples"), desk.Grid.Columns[2]) is null);
            desk.Press(rtl ? Left : Right, KeyModifiers.Control);
            desk.Press(rtl ? Left : Right, KeyModifiers.Control);
            Equal(60.0, desk.Grid.GetCellBounds(desk.Row("Apples"), desk.Grid.Columns[2]).Width);
            Equal(frozen, desk.Grid.GetCellBounds(desk.Row("Apples"), desk.Grid.Columns[0]));
            desk.Click(desk.Expander("Berries"));
            Equal(6, desk.Grid.Rows.Count);
            CloseWindows();
        }
    }

    [Test]
    public void WrappedTextsGiveRowsTheirHeight()
    {
        Desk desk = new(new(Enumerable.Range(0, 200).Select(i => new Node(string.Join(' ', Enumerable.Repeat("word", i % 7 == 0 ? 40 : 1)) + i))));
        ((TreeDataGridTextColumn)desk.Grid.Columns[0]).WrapsText = true;
        Open(desk);
        True(desk.Grid.GetRowBounds(desk.Grid.Rows[0]).Height > 60);
        True(desk.Grid.GetRowBounds(desk.Grid.Rows[1]).Height is > 20 and < 32);
        foreach (int index in (int[])[150, 199, 100, 0, 77])
        {
            desk.Grid.ScrollIntoView(desk.Items[index]);
            True(desk.Grid.GetRowBounds(desk.Grid.Rows[index]).Height > (index % 7 == 0 ? 60 : 19), "row " + index);
        }

        // Going up by wheel moves what is in view by the wheel, also when rows above turn out to be higher.
        desk.Grid.ScrollIntoView(desk.Items[199]);
        desk.Grid.ScrollIntoView(desk.Items[120]);
        TreeDataGridRow seen = desk.Grid.HitTest(new Point(50, 60)).Row!;
        double y = desk.Grid.GetRowBounds(seen).Bottom;
        desk.Window.Wheel(50, 150, 1);
        DoEvents();
        double moved = desk.Grid.GetRowBounds(seen).Bottom - y;
        True(moved is > 0 and < 120, "moved " + moved);
    }

    [Test]
    public void ElementsAreUsedAgain()
    {
        Desk desk = new(new(Enumerable.Range(0, 1000).Select(i => new Node("n" + i, i % 100))));
        int made = 0, prepared = 0, cleared = 0;
        desk.Grid.CellFactory = _ =>
        {
            made++;
            return null;
        };
        desk.Grid.CellPrepared += (_, _) => prepared++;
        desk.Grid.CellClearing += (_, _) => cleared++;
        Open(desk);
        for (int i = 0; i < 1000; i += 50)
        {
            desk.Grid.ScrollIntoView(desk.Items[i]);
            Pump();
        }

        True(made is > 5 and < 80, "made " + made);
        True(prepared > 100);
        Equal(prepared - cleared, desk.Grid.Rows.Count(r => desk.Grid.GetCell(r, desk.Grid.Columns[0]) is not null) * 3);
        desk.Items[950].Size = 77;
        Equal("77", desk.Grid.GetCell(desk.Grid.Rows[950], desk.Grid.Columns[1]).Text);
    }

    [Test]
    public void ATemplateEditsItsCell()
    {
        Desk desk = new();
        TreeDataGridTemplateColumn column = desk.Grid.Columns.AddTemplate("Level", (DataTemplate)XamlReader.Parse("""<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Size}"/></DataTemplate>"""), 80);
        column.CellEditingTemplate = (DataTemplate)XamlReader.Parse("""<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Size, UpdateSourceTrigger=PropertyChanged}"/></DataTemplate>""");
        Open(desk);
        desk.DoubleClick(desk.At("Apples", 3));
        True(desk.Grid.IsEditing);
        desk.Editor.Text = "12";
        desk.Key(Enter);
        True(!desk.Grid.IsEditing);
        Equal(12, desk.Items[1].Size);
    }

    [Test]
    public void ASourceBringsColumnsAndIsShared()
    {
        TreeDataGridSource<Node> source = new TreeDataGridSource<Node>(Tree(), n => n.Children)
            .WithRowNumberColumn()
            .WithTextColumn("Name", n => n.Name, (n, v) => n.Name = v, c => c.Width = TreeDataGridLength.Star())
            .WithCheckBoxColumn("Done", n => n.Done, (n, v) => n.Done = v)
            .WithTemplateColumn("Size", "size");
        TreeDataGrid a = new() { Source = source }, b = new() { Source = source };
        StackPanel both = new() { Children = { a, b } };
        both.Resources["size"] = XamlReader.Parse("""<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Size}"/></DataTemplate>""");
        Host(both, 600, 400);
        source.Expand(source.Rows[1]);
        source.SelectedItem = source.Items!.Cast<Node>().First();
        source.SortCommand.Execute("Name");
        DoEvents();
        Same("Apples, Cox, Gala, Berries, Citrus", b.Rows.Select(r => r.Item));
        Equal("Berries", a.SelectedItem!.ToString());
        Equal(4, a.VisibleColumns.Count);
        TextBlock text = (TextBlock)VisualTreeHelper.GetChild(a.GetCell(a.Rows[0], a.VisibleColumns[3]).CellContent, 0);
        Equal("10", text.Text);
        source.Columns.RemoveAt(3);
        DoEvents();
        Equal(3, a.VisibleColumns.Count);
        source.ResetSortCommand.Execute(null);
        Equal("Berries", b.Rows[0].Item.ToString());

        // The view model can hide a column, and a grid that is gone isn't held by it.
        source.Columns[2].IsVisible = false;
        Equal(2, b.VisibleColumns.Count);
        b.Source = null;
        Equal(0, b.Rows.Count);
    }

    // ---- Around it ----

    [Test]
    public void OnlyItemsInViewAreFollowed()
    {
        ObservableCollection<Node> items = new(Enumerable.Range(0, 5000).Select(i => new Node("n" + i)));
        Desk desk = Open(new Desk(items));
        True(items.Sum(i => i.Listeners) is > 5 and < 40, "listeners " + items.Sum(i => i.Listeners));
        desk.Grid.ScrollIntoView(items[4000]);
        DoEvents();
        Equal(0, items[0].Listeners);
        desk.Grid.ItemsSource = null;
        DoEvents();
        Equal(0, items.Sum(i => i.Listeners));
    }

    [Test]
    public void AGridIsNotHeldByItsSource()
    {
        TreeDataGridSource<Node> source = new(Tree(), n => n.Children);
        source.WithTextColumn("Size", n => n.Size);
        StackPanel panel = new();
        Host(panel, 300, 200);
        WeakReference grid = Show();
        DoEvents();
        panel.Children.Clear();
        for (int i = 0; i < 10 && grid.IsAlive; i++)
        {
            DoEvents();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        True(!grid.IsAlive, "the grid is still there");
        source.Expand(source.Rows[0]);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Show()
        {
            TreeDataGrid made = new() { Source = source };
            made.Columns.AddText("Name", "Name");
            panel.Children.Add(made);
            return new WeakReference(made);
        }
    }

    [Test]
    public void ScreenReadersSeeATableThatOpens()
    {
        Desk desk = Open();
        AutomationPeer table = UIElementAutomationPeer.CreatePeerForElement(desk.Grid);
        List<AutomationPeer> children = table.GetChildren();
        Equal((AutomationControlType.DataGrid, 6), (table.GetAutomationControlType(), children.Count));
        AutomationPeer row = children[3];
        Equal(("Berries", "Level 1"), (row.GetName(), row.GetItemStatus()));
        IExpandCollapseProvider expand = (IExpandCollapseProvider)row.GetPattern(PatternInterface.ExpandCollapse);
        Equal(ExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        expand.Expand();
        Equal(ExpandCollapseState.Expanded, expand.ExpandCollapseState);
        AutomationPeer cell = row.GetChildren()[1];
        Equal(("Size", "30"), (cell.GetName(), ((IValueProvider)cell.GetPattern(PatternInterface.Value)).Value));
        IToggleProvider check = (IToggleProvider)row.GetChildren()[2].GetPattern(PatternInterface.Toggle);
        check.Toggle();
        Equal(ToggleState.On, check.ToggleState);
        ((IInvokeProvider)children[1].GetPattern(PatternInterface.Invoke)).Invoke();
        Equal("Sorted ascending", children[1].GetItemStatus());
        desk.Click(desk.At("Apples"));
        True(((TreeDataGridAutomationPeer)table).PeerOf(desk.Row("Apples")).HasKeyboardFocus());
        IGridProvider grid = (IGridProvider)table.GetPattern(PatternInterface.Grid);
        Equal((6, 3), (grid.RowCount, grid.ColumnCount));
        Rect bounds = row.GetBoundingRectangle();
        Equal("Name", table.GetPeerFromPoint(new Point(bounds.X + 50, bounds.Y + 5)).GetName());
        True(!row.IsOffscreen());
    }

    [Test]
    public void AnAgentReadsAndChangesIt()
    {
        Desk desk = Open();
        IAutomationActions grid = desk.Grid;
        grid.Invoke("expand", new Dictionary<string, object> { ["row"] = "Berries" });
        AutomationDataPage page = ((IAutomationData)desk.Grid).GetData(0, 3);
        Same("Path, Level, Expanded, Selected, Name, Size, Done", page.Columns);
        Equal((6, "0.0"), (page.Count, page.Rows[1][0]));
        grid.Invoke("set_value", new Dictionary<string, object> { ["row"] = "0.1", ["column"] = "Size", ["value"] = "42" });
        Equal(42, desk.Items[0].Children[1].Size);
        grid.Invoke("move", new Dictionary<string, object> { ["row"] = "Citrus", ["target"] = "0", ["position"] = "before" });
        Equal("Citrus", desk.Items[0].Name);
        grid.Invoke("sort", new Dictionary<string, object> { ["column"] = "Size", ["descending"] = true });
        Equal("Berries", desk.Grid.Rows[0].Item.ToString());
        Throws<InvalidOperationException>(() => grid.Invoke("expand", new Dictionary<string, object> { ["row"] = "Citrus" }));
    }

    [Test]
    public void ItIsDrawn()
    {
        foreach ((bool dark, bool rtl) in new[] { (false, false), (true, true) })
        {
            Desk desk = new();
            desk.Grid.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            desk.Grid.AlternatingRows = true;
            desk.Grid.GridLines = TreeDataGridLines.All;
            desk.Grid.SelectionMode = TreeDataGridSelectionMode.Multiple;
            Open(desk, dark: dark);
            desk.Grid.ActualSource.ExpandAll();
            desk.Grid.ActualSource.SortBy(new("Size"), new("Name", ListSortDirection.Descending));
            desk.Items[0].Done = null;
            desk.Items[1].Done = true;
            DoEvents();
            desk.Click(desk.At("Apples"));
            desk.Click(desk.At("Wild"), KeyModifiers.Control);
            desk.Grid.BeginEdit(desk.Row("Citrus"), desk.Grid.Columns[1]);
            desk.Editor.Text = "ten";
            True(!desk.Grid.CommitEdit());
            Snapshot(desk.Window, "Suite", dark ? "TreeDataGrid.dark" : "TreeDataGrid.light");
            CloseWindows();
        }
    }

    [Test]
    public void RandomInputKeepsItWhole()
    {
        s_quick = true;
        try
        {
            for (int seed = 1; seed <= 4; seed++)
            {
                RandomInput(seed);
                CloseWindows();
            }
        }
        finally
        {
            s_quick = false;
        }
    }

    private void RandomInput(int seed)
    {
        Random random = new(seed);
        Desk desk = new();
        TreeDataGrid grid = desk.Grid;
        grid.SelectionMode = TreeDataGridSelectionMode.Multiple;
        grid.Columns.AddTemplate("Bar", (DataTemplate)XamlReader.Parse("""<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Button Content="{Binding Size}"/></DataTemplate>"""), 90);
        ((TreeDataGridTextColumn)grid.Columns[0]).WrapsText = seed % 2 == 0;
        grid.FlowDirection = seed == 3 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Open(desk, 380, 220);
        int[] keys = [Up, Down, Left, Right, Home, End, PageUp, PageDown, F2, F3, Enter, Escape, Tab, Space, A, Add, Subtract, Multiply];
        KeyModifiers[] held = [KeyModifiers.None, KeyModifiers.None, KeyModifiers.Shift, KeyModifiers.Control, KeyModifiers.Alt];
        for (int i = 0; i < 400; i++)
        {
            Point p = Anywhere();
            string step = $"seed {seed}, step {i}";
            switch (random.Next(14))
            {
                case 0 or 1 or 2:
                    desk.Click(p, held[random.Next(held.Length)]);
                    break;
                case 3:
                    desk.DoubleClick(p);
                    break;
                case 4 or 5 or 6:
                    desk.Press(keys[random.Next(keys.Length)], held[random.Next(held.Length)]);
                    if (random.Next(3) == 0)
                    {
                        grid.Focus();
                    }

                    break;
                case 7:
                    desk.Mouse(p, true);
                    desk.Mouse(Anywhere());
                    grid.DragTick(p);
                    if (random.Next(4) == 0)
                    {
                        desk.Key(Escape);
                    }

                    desk.Mouse(Anywhere(), false);
                    break;
                case 8:
                    desk.Type("b5");
                    break;
                case 9:
                    TreeDataGridColumn column = grid.Columns[random.Next(grid.Columns.Count)];
                    column.IsVisible = !column.IsVisible;
                    grid.Columns[random.Next(grid.Columns.Count)].Width = random.Next(3) switch { 0 => TreeDataGridLength.Auto, 1 => TreeDataGridLength.Star(), _ => random.Next(150) };
                    break;
                case 10:
                    grid.Filter = random.Next(2) == 0 ? null : n => ((Node)n).Size % 2 == 0;
                    grid.SelectionUnit = (TreeDataGridSelectionUnit)random.Next(2);
                    grid.FrozenColumnCount = random.Next(3);
                    break;
                case 11:
                    grid.Columns.Move(random.Next(grid.Columns.Count), random.Next(grid.Columns.Count));
                    break;
                case 12:
                    desk.Items.Insert(random.Next(desk.Items.Count + 1), new Node("b" + i, i, new Node("child " + i, i)));
                    break;
                case 13 when desk.Items.Count > 0:
                    desk.Items.RemoveAt(random.Next(desk.Items.Count));
                    break;
            }

            grid.UpdateLayout();
            Pump();
            True(grid.SelectedRows.All(r => grid.ActualSource.FindRow(r.Item) == r), step);
            Equal(grid.SelectedRows.Count, grid.SelectedItems.Count, step);
            foreach (TreeDataGridRow row in grid.Rows)
            {
                Rect bounds = grid.GetRowBounds(row);
                foreach (TreeDataGridColumn column in grid.Columns)
                {
                    Rect cell = grid.GetCellBounds(row, column);
                    TreeDataGridCell element = grid.GetCell(row, column);
                    True(cell.IsEmpty || (element is { IsVisible: true } && element.Row == row && element.Column == column && element.DataContext == row.Item), $"{step}: {row} {column}");
                    if (!cell.IsEmpty && element is not null)
                    {
                        Near(bounds.Y, element.TranslatePoint(default, grid).Y, bounds.Y <= grid.GetHeaderBounds(column).Bottom ? 500 : 0.6);
                        Near(cell.Right, element.TranslatePoint(new Point(element.ActualWidth, 0), grid).X, cell.Right > grid.ActualWidth - 25 ? 500 : 0.6);
                    }
                }
            }
        }

        Point Anywhere() => new(random.Next((int)grid.ActualWidth), random.Next((int)grid.ActualHeight));
    }

    [Test]
    public void AHundredThousandRowsStayFast()
    {
        ObservableCollection<Node> items = new(Enumerable.Range(0, 1000).Select(i => new Node("Group " + i, i, [.. Enumerable.Range(0, 99).Select(k => new Node($"Item {i}.{k}", (i * 7919 + k * 104729) % 100000))])));
        Desk desk = Open(new Desk(items), 800, 600);
        Report("expand all", () => desk.Grid.ActualSource.ExpandAll(), 1500);
        Equal(100000, desk.Grid.Rows.Count);
        Report("sort", () => desk.Grid.ActualSource.SortBy(new TreeDataGridSortDescription("Size")), 3000);
        Report("filter", () => desk.Grid.Filter = i => ((Node)i).Size % 10 == 3, 1500);
        desk.Grid.Filter = null;
        int row = 0;
        Report("scroll, a page each of 50 times", () =>
        {
            for (int i = 0; i < 50; i++)
            {
                desk.Grid.ScrollIntoView(desk.Grid.Rows[row = (row + 1997) % 100000]);
                desk.Grid.UpdateLayout();
            }
        }, 5000);

        void Report(string what, Action action, int limit)
        {
            Stopwatch watch = Stopwatch.StartNew();
            action();
            desk.Grid.UpdateLayout();
            Console.WriteLine($"TreeDataGrid 100,000 rows, {what}: {watch.Elapsed.TotalMilliseconds:F0} ms");
            True(watch.ElapsedMilliseconds < Budget(limit), $"{what}: {watch.ElapsedMilliseconds} ms");
        }
    }
}
