// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls.Suite;

#nullable enable annotations

namespace WpfNt.Modern.Tests;

/// <summary>The rows of a tree data grid without a control: random changes against a simple model, and what needs a closer look.</summary>
public sealed class TreeDataGridSourceTests : ModernTest
{
    private static class Assert
    {
        internal static void True(bool condition, string message = "expected true") => ModernTest.True(condition, message);

        internal static void False(bool condition) => ModernTest.True(!condition, "expected false");

        internal static void Null(object? value) => ModernTest.True(value is null, "expected null");

        internal static void Equal<T>(T expected, T actual) => ModernTest.Equal(expected, actual);

        internal static void Equal<T>(T[] expected, IEnumerable<T> actual) => ModernTest.Equal(string.Join(", ", expected), string.Join(", ", actual));

        internal static void All<T>(IEnumerable<T> items, Action<T> check) => items.ToList().ForEach(check);

        internal static void Single<T>(IEnumerable<T> items) => ModernTest.Equal(1, items.Count());

        internal static void Throws<T>(Action action) where T : Exception => ModernTest.Throws<T>(action);

        internal static void ThrowsAny<T>(Action action) where T : Exception => ModernTest.Throws<T>(action);
    }

    private sealed class Node(int id, string name, int value) : INotifyPropertyChanged
    {
        private bool _open;

        public int Id { get; } = id;

        public string Name { get; } = name;

        public int Value { get; } = value;

        public bool IsOpen
        {
            get => _open;
            set
            {
                _open = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOpen)));
            }
        }

        public ObservableCollection<Node> Children { get; } = [];

        public event PropertyChangedEventHandler? PropertyChanged;

        public override string ToString() => Id.ToString();
    }

    [Test]
    public void RandomChangesMatchAModel()
    {
        for (int seed = 0; seed < 60; seed++)
        {
            Run(seed);
        }
    }

    private static void Run(int seed)
    {
        Random random = new(seed);
        ObservableCollection<Node> top = [];
        int next = 0;
        bool bound = seed % 2 == 0;
        TreeDataGridSource<Node> source = new TreeDataGridSource<Node>(top, n => n.Children, isExpanded: bound ? n => n.IsOpen : null) { SelectionMode = TreeDataGridSelectionMode.Multiple }
            .WithTextColumn("Name", n => n.Name).WithTextColumn("Value", n => n.Value);
        source.SelectionUnit = seed % 3 == 0 ? TreeDataGridSelectionUnit.Cell : TreeDataGridSelectionUnit.Row;
        HashSet<TreeDataGridRow> selected = [];
        source.SelectionChanged += (_, e) =>
        {
            Assert.All(e.RemovedRows, r => Assert.True(selected.Remove(r)));
            Assert.All(e.AddedRows, r => Assert.True(selected.Add(r)));
        };
        int sort = 0;
        Func<object, bool>? filter = null;
        for (int step = 0; step < 120; step++)
        {
            string at = $"seed {seed}, step {step}";
            IReadOnlyList<TreeDataGridRow> rows = source.Rows;
            TreeDataGridRow? row = rows.Count > 0 ? rows[random.Next(rows.Count)] : null;
            ObservableCollection<Node> list = AnyList();
            switch (random.Next(15))
            {
                case 0 or 1 or 2:
                    list.Insert(random.Next(list.Count + 1), new Node(next++, "n" + random.Next(50), random.Next(10)));
                    break;
                case 3 when list.Count > 0:
                    list.RemoveAt(random.Next(list.Count));
                    break;
                case 4 or 5 when row is not null:
                    row.IsExpanded = !row.IsExpanded;
                    break;
                case 6:
                    source.ExpandAll();
                    break;
                case 7:
                    source.CollapseAll();
                    break;
                case 8:
                    sort = random.Next(3);
                    source.SortBy(sort switch { 0 => [], 1 => [new("Value")], _ => [new("Value", ListSortDirection.Descending), new("Name")] });
                    break;
                case 9:
                    source.Filter = filter = random.Next(3) == 0 ? o => ((Node)o).Value < 3 : null;
                    break;
                case 10 when row is not null:
                    row.IsSelected = !row.IsSelected;
                    break;
                case 11 when list.Count > 1:
                    list.Move(random.Next(list.Count), random.Next(list.Count));
                    break;
                case 12 or 13 when row is not null:
                    int count = source.SelectedRows.Count;
                    if (source.MoveRows(row.IsSelected ? [.. source.SelectedRows] : [row], rows[random.Next(rows.Count)], (TreeDataGridDropPosition)random.Next(1, 4)))
                    {
                        Assert.True(source.SelectedRows.Count == count && source.FindRow(row.Item) == row, at + ": the move lost something");
                    }

                    break;
                case 14 when random.Next(4) == 0:
                    List<Node> same = [.. list];
                    list.Clear();
                    same.ForEach(list.Add);
                    break;
            }

            List<Node> expected = [.. Expected(top)];
            Assert.True(expected.SequenceEqual(source.Rows.Select(r => (Node)r.Item)), $"{at}: {string.Join(' ', expected)} / {string.Join(' ', source.Rows.Select(r => r.Item))}");
            for (int i = 0; i < source.Rows.Count; i++)
            {
                TreeDataGridRow shown = source.Rows[i];
                Assert.True(shown.Index == i && source.RowAt(shown.Path) == shown, at + ": place of " + shown);
                Assert.True(filter is not null || shown.HasChildren == ((Node)shown.Item).Children.Count > 0, at + ": children of " + shown);
                Assert.True(!bound || ((Node)shown.Item).Children.Count == 0 || ((Node)shown.Item).IsOpen == shown.IsExpanded, at + ": expansion of " + shown);
            }

            Assert.True(selected.SetEquals(source.SelectedRows), at + ": selection");
            Assert.True(source.SelectedRows.All(r => source.FindRow(r.Item) == r), at + ": selected rows that are gone");
        }

        ObservableCollection<Node> AnyList()
        {
            List<ObservableCollection<Node>> lists = [];
            void Add(ObservableCollection<Node> list)
            {
                lists.Add(list);
                foreach (Node node in list)
                {
                    Add(node.Children);
                }
            }

            Add(top);
            return lists[random.Next(lists.Count)];
        }

        bool Passes(Node node) => filter is null || filter(node) || node.Children.Any(Passes);

        IEnumerable<Node> Expected(IEnumerable<Node> items)
        {
            IEnumerable<Node> ordered = sort switch
            {
                0 => items,
                1 => items.OrderBy(n => n.Value),
                _ => items.OrderByDescending(n => n.Value).ThenBy(n => n.Name, StringComparer.CurrentCulture),
            };
            foreach (Node node in ordered.Where(Passes))
            {
                yield return node;

                // Whether it is open is only known to the rows; a filter opens those above what it finds, until the user closes them.
                TreeDataGridRow row = source.FindRow(node)!;
                if (filter is null ? row.IsExpanded : source.Rows.Any(r => r.Parent == row))
                {
                    foreach (Node below in Expected(node.Children))
                    {
                        yield return below;
                    }
                }
            }
        }
    }

    private sealed class Lazy(string name)
    {
        internal static int Reads;

        public string Name { get; } = name;

        public bool IsFolder => !Name.EndsWith(".txt", StringComparison.Ordinal);

        public IEnumerable<Lazy> Children
        {
            get
            {
                Reads++;
                return [new(Name + "/a"), new(Name + "/b.txt")];
            }
        }
    }

    [Test]
    public void ChildrenAreReadWhenTheyAreOpened()
    {
        Lazy.Reads = 0;
        TreeDataGridSource<Lazy> source = new([new("x"), new("y.txt")], l => l.Children, l => l.IsFolder);
        Assert.Equal([true, false], source.Rows.Select(r => r.HasChildren));
        Assert.Equal(0, Lazy.Reads);
        source.Expand(source.Rows[0]);
        Assert.Equal(1, Lazy.Reads);

        // The hierarchy has no end.
        source.ExpandAll(levels: 4);
        Assert.Equal("x/a/a/a/a", ((Lazy)source.Rows[4].Item).Name);
    }

    [Test]
    public void TextsBecomeValues()
    {
        System.Globalization.CultureInfo german = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        Settable item = new();
        TreeDataGridColumnDefinition price = new(accessor: TreeDataGridAccessor.FromPath("Price")) { Culture = german, StringFormat = "N2" };
        price.Accessor!.SetValue(item, "1.234,5", german);
        Assert.Equal(1234.5m, item.Price);
        Assert.ThrowsAny<FormatException>(() => price.Accessor.SetValue(item, "1.5", german));
        price.Accessor.SetValue(item, "2.500 €", german);
        Assert.Equal(2500m, item.Price);
        price.Accessor.SetValue(item, "", german);
        Assert.Null(item.Price);
        TreeDataGridAccessor.FromPath("Weekday").SetValue(item, "friday");
        Assert.Equal(DayOfWeek.Friday, item.Weekday);
        TreeDataGridAccessor.FromPath("Inner.Name").SetValue(item, "deep");
        Assert.Equal("deep", item.Inner!.Name);
        Assert.ThrowsAny<FormatException>(() => TreeDataGridAccessor.FromPath("Count").SetValue(item, "many"));
        Assert.ThrowsAny<FormatException>(() => TreeDataGridAccessor.FromPath("Count").SetValue(item, null));
        item.Inner = null;
        Assert.False(TreeDataGridAccessor.FromPath("Inner.Name").CanWrite(item));
        Assert.Null(TreeDataGridAccessor.FromPath("Inner.Name").GetValue(item));
        Assert.Null(TreeDataGridAccessor.FromPath("Missing").GetValue(item));
        Assert.Equal("Berlin", TreeDataGridAccessor.FromPath("[City]").GetValue(new Dictionary<string, object?> { ["City"] = "Berlin" }));
    }

    private sealed class Settable
    {
        public string? Name { get; set; }

        public decimal? Price { get; set; }

        public int Count { get; set; }

        public DayOfWeek Weekday { get; set; }

        public Settable? Inner { get; set; }

        public Settable(bool inner = true) => Inner = inner ? new Settable(false) : null;

        public Settable() : this(true)
        {
        }
    }

    [Test]
    public void ASourceDoesNotKeepItselfAlive()
    {
        ObservableCollection<Node> items = [new(1, "a", 1)];
        WeakReference weak = Make();
        for (int i = 0; i < 3 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        items.Add(new(2, "b", 2));
        Assert.False(weak.IsAlive);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        WeakReference Make()
        {
            TreeDataGridSource<Node> source = new(items, n => n.Children);
            Assert.Single(source.Rows);
            return new WeakReference(source);
        }
    }

    [Test]
    public void WidthsAreRead()
    {
        Assert.Equal(TreeDataGridLength.Star(2), TreeDataGridLength.Parse("2*"));
        Assert.Equal("*", TreeDataGridLength.Star().ToString());
        Assert.Equal(TreeDataGridLength.Auto, TreeDataGridLength.Parse("auto"));
        Assert.Equal<TreeDataGridLength>(12.5, TreeDataGridLength.Parse("12.5"));
        Assert.Throws<FormatException>(() => TreeDataGridLength.Parse("wide"));
    }
}
