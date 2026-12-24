// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="ListBox.ScrollIntoView"/> in a list with groups.</summary>
public sealed class ScrollIntoViewGroupedTests : ModernTest
{
    [Test]
    public void ItemOfAGroupThatWasJustExpanded_ScrollsIntoView()
    {
        foreach (bool virtualizing in new[] { false, true })
        {
            var items = Enumerable.Range(0, 300).Select(i => new Item("item " + i, "group " + i / 30)).ToList();
            var view = new ListCollectionView(items);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Item.Group)));
            var list = new ListView { DisplayMemberPath = nameof(Item.Name) };
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(list, virtualizing);
            list.GroupStyle.Add(new GroupStyle
            {
                ContainerStyle = (Style)XamlReader.Parse(
                    """
                    <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="GroupItem">
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="GroupItem">
                                    <Expander Header="{Binding Name}"><ItemsPresenter/></Expander>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    """),
            });
            list.ItemsSource = view;
            Host(list, 200, 150);
            DoEvents();
            Expanders(list).ElementAt(5).IsExpanded = true;
            Item item = items[5 * 30 + 20];
            list.ScrollIntoView(item);
            DoEvents(50);
            var container = (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(item);
            double top = container.TranslatePoint(default, list).Y;
            True(top >= 0 && top + container.ActualHeight <= list.ActualHeight, $"the item is at {top}, virtualizing: {virtualizing}");
            CloseWindows();
        }
    }

    private static IEnumerable<Expander> Expanders(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            foreach (Expander expander in child is Expander match ? new[] { match } : Expanders(child))
            {
                yield return expander;
            }
        }
    }

    public sealed record Item(string Name, string Group);
}
