// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>Inventory health, stock status filters, the catalog with stock coverage and reorder suggestions.</summary>
public partial class ProductsView : DashboardView
{
    public ProductsView()
    {
        ViewModel = new ProductsViewModel();
        InitializeComponent();
        Model.PropertyChanged += Model_PropertyChanged;
        colActions.Actions.Add(new CardAction { Name = "reorder", Text = "Create purchase order", Icon = DashboardStyle.IconSvg("reorder") });
        colActions.Actions.Add(new CardAction { Name = "orders", Text = "Show orders", Icon = DashboardStyle.IconSvg("orders") });
        reorderList.DisplayMembers.Title = "Title";
        reorderList.DisplayMembers.Description = "Description";
        reorderList.DisplayMembers.Meta = "Meta";
        reorderList.DisplayMembers.Badge = "Badge";
        reorderList.DisplayMembers.BadgeTone = "BadgeTone";
    }

    private bool _selecting;

    /// <summary>The reorder cards, for an agent (the MCP tool <c>data</c>): what each suggests and why.</summary>
    [AutomationData("The reorder suggestions, most urgent first: product, quantity to order, status, stock.")]
    public IReadOnlyList<ReorderCard> ReorderCards => Model.Suggestions
        .Select(s => new ReorderCard(s.Product.Name, s.Quantity, s.Badge, s.Description))
        .ToList();

    /// <summary>What a reorder card shows.</summary>
    public sealed record ReorderCard(string Product, int Quantity, string Status, string Stock);

    /// <summary>The card's command, for an agent (the MCP tool <c>invoke</c>): places the purchase order of a suggestion.</summary>
    [AutomationAction("Creates the purchase order a reorder card suggests (as its button does).")]
    public string Reorder(string product)
    {
        Suggestion suggestion = Model.Suggestions.FirstOrDefault(s => string.Equals(s.Product.Name, product, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("no reorder suggestion for '" + product + "' (see the data of this view)", nameof(product));
        Model.ReorderCommand.Execute(suggestion);
        return "purchase order placed for " + suggestion.Quantity + " × " + suggestion.Product.Name;
    }

    private ProductsViewModel Model => (ProductsViewModel)ViewModel;

    protected override void OnRefreshed()
    {
        if (categoryFilter.Items.Count == 0)
        {
            foreach (FilterChip chip in Model.Categories)
            {
                categoryFilter.Items.Add(new Segment { Text = chip.Text, Value = chip.Value, ToolTipText = chip.ToolTip });
            }
        }

        inventoryMeter.Maximum = Math.Max(1, Model.ProductCount);
        inventoryMeter.Value = Model.ProductCount;
        inventoryMeter.Segments.Clear();
        foreach (MeterSegment segment in Model.Segments)
        {
            inventoryMeter.Segments.Add(segment);
        }

        inventoryMeter.ValueText = Model.InventoryText;
        SyncCategories();
        productsGrid.UnselectAll();
    }

    // The counts and selection of the category chips follow the view model.
    private void SyncCategories()
    {
        for (int i = 0; i < Model.Categories.Count && i < categoryFilter.Items.Count; i++)
        {
            categoryFilter.Items[i].Count = Model.Categories[i].Count;
            bool selected = categoryFilter.SelectedIndices.Contains(i);
            if (!_selecting && selected != Model.Categories[i].IsSelected)
            {
                categoryFilter.SetSelected(i, Model.Categories[i].IsSelected);
            }
        }
    }

    private void categoryFilter_SelectionChanged(object sender, EventArgs e)
    {
        int[] selected = categoryFilter.SelectedIndices;
        _selecting = true;
        try
        {
            for (int i = 0; i < Model.Categories.Count; i++)
            {
                Model.Categories[i].IsSelected = selected.Contains(i);
            }
        }
        finally
        {
            _selecting = false;
        }

        SyncCategories();
    }

    private void colActions_ActionClick(object sender, DataGridViewVisualCellEventArgs e)
    {
        if (e.Action?.Name == "reorder")
        {
            Model.ReorderCommand.Execute(e.DataBoundItem);
        }
        else
        {
            Model.ShowOrdersCommand.Execute(e.DataBoundItem);
        }
    }

    // One command keeps room for the text in a narrow card; the card itself opens the product's orders.
    private void reorderList_CardCreated(object sender, ActionCardListItemEventArgs e)
    {
        var suggestion = (Suggestion)e.DataItem;
        if (e.Card.Actions.Count == 0)
        {
            e.Card.Actions.Add(new CardAction { Name = "order", Text = suggestion.ActionText, Primary = true });
            e.Card.ActionClick += (s, args) => Model.ReorderCommand.Execute((s as ActionCard)?.Tag ?? suggestion);
            e.Card.Click += (s, args) => Model.ShowOrdersCommand.Execute((s as ActionCard)?.Tag ?? suggestion);
        }

        e.Card.Tag = suggestion;    }

    // A product navigated to is selected and scrolled into view.
    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProductsViewModel.Rows))
        {
            SyncCategories();
        }

        if (e.PropertyName == nameof(ProductsViewModel.Focus) && Model.Focus is Product product)
        {
            ProductRow row = Model.Rows.FirstOrDefault(r => r.Product == product);
            if (row is not null)
            {
                productsGrid.SelectedItem = row;
                productsGrid.ScrollIntoView(row);
            }
        }
    }
}
