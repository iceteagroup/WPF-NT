// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="ListCollectionView"/> that was detached from its collection.</summary>
public sealed class DetachedCollectionViewTests : ModernTest
{
    [Test]
    public void ChangingTheSortOrder_DoesNotThrow()
    {
        var view = new ListCollectionView(new ObservableCollection<string> { "b", "a" })
        {
            SortDescriptions = { new SortDescription("Length", ListSortDirection.Ascending), new SortDescription("", ListSortDirection.Ascending) },
        };
        Equal("a", view.GetItemAt(0));
        view.DetachFromSourceCollection();
        view.SortDescriptions.RemoveAt(0);
        view.SortDescriptions.Clear();
        view.Filter = _ => true;
        Equal(0, view.Count);
    }
}
