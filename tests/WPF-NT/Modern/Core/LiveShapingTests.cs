// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfNt.Modern.Tests;

/// <summary>Live sorting and grouping together in a <see cref="ListCollectionView"/>.</summary>
public sealed class LiveShapingTests : ModernTest
{
    private sealed class Item : INotifyPropertyChanged
    {
        private int _sort, _group;
        public event PropertyChangedEventHandler PropertyChanged;
        public int Sort { get => _sort; set { _sort = value; PropertyChanged?.Invoke(this, new(nameof(Sort))); } }
        public int Group { get => _group; set { _group = value; PropertyChanged?.Invoke(this, new(nameof(Group))); } }
        public override string ToString() => $"{Group}:{Sort}";
    }

    [Test]
    public void ItemsThatChangeBothProperties_StaySortedInTheirGroups()
    {
        var random = new Random(1);
        for (int run = 0; run < 40; run++)
        {
            var items = new ObservableCollection<Item>(Enumerable.Range(0, 12).Select(i => new Item { Sort = random.Next(100), Group = random.Next(3) }));
            var view = new ListCollectionView(items);
            view.SortDescriptions.Add(new SortDescription("Sort", ListSortDirection.Ascending));
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            view.LiveSortingProperties.Add("Sort");
            view.LiveGroupingProperties.Add("Group");
            view.IsLiveSorting = true;
            view.IsLiveGrouping = true;
            var list = new ListBox { ItemsSource = view };
            Host(list, 200, 300);
            for (int step = 0; step < 6; step++)
            {
                bool sortFirst = random.Next(2) == 0;
                for (int n = random.Next(1, 8); n > 0; n--)
                {
                    Item item = items[random.Next(items.Count)];
                    int sort = random.Next(100), group = random.Next(3);
                    if (sortFirst) { item.Sort = sort; item.Group = group; } else { item.Group = group; item.Sort = sort; }
                }

                DoEvents();
                string state = $"run {run}, step {step}: " + string.Join(" | ", view.Groups.Cast<CollectionViewGroup>().Select(g => string.Join(", ", g.Items)));
                Equal(items.Count, view.Groups.Cast<CollectionViewGroup>().Sum(g => g.ItemCount));
                foreach (CollectionViewGroup group in view.Groups)
                {
                    var shown = group.Items.Cast<Item>().ToList();
                    True(shown.All(i => i.Group == (int)group.Name), "wrong group, " + state);
                    True(shown.Select(i => i.Sort).SequenceEqual(shown.Select(i => i.Sort).Order()), "not sorted, " + state);
                }
            }
        }
    }
}
