// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Ported from the Wisej Northwind Dashboard (Views/CardLayout.cs) and its WinForms-NT port.

using System.Windows;
using System.Windows.Controls;

namespace NorthwindDashboard.Views;

/// <summary>
/// Reflows the cards of a view's 12-column <see cref="Grid"/> for the Tablet and Phone client profiles.
/// </summary>
/// <remarks>
/// <para>
/// A card's cell and column span are attached properties of the grid, which the responsive properties do not hold, so
/// the XAML keeps one layout, the Default profile, and this class derives the narrower ones from it when the view's
/// profile handler runs:
/// </para>
/// <list type="bullet">
/// <item><description>Tablet: a row of KPI tiles (spans of 3) becomes two rows of two; every other card spans the width.</description></item>
/// <item><description>Phone: one card per row, KPI tiles included; their values need the width.</description></item>
/// </list>
/// <para>
/// A card keeps the height of its designed row, or its <see cref="FrameworkElement.MinHeight"/> (a responsive
/// <c>MinimumSize</c>) plus margins when that is larger. A row sized in stars, which fills a view that does not scroll,
/// gets <see cref="FillRowHeight"/>, and the view scrolls instead.
/// </para>
/// </remarks>
public sealed class CardLayout
{
    private const int Columns = 12;

    private sealed record Card(FrameworkElement Element, int Row, int Column, int ColumnSpan, int RowSpan);

    private readonly Grid _grid;
    private readonly ScrollViewer _scroller;
    private readonly Card[] _cards;
    private readonly GridLength[] _designRows;
    private readonly Thickness _designMargin;
    private readonly ScrollBarVisibility _designScroll;
    private bool _reflowed;
    private string _applied;

    /// <summary>Records the designed layout of <paramref name="grid"/> (hosted in <paramref name="scroller"/>).</summary>
    public CardLayout(Grid grid, ScrollViewer scroller)
    {
        _grid = grid;
        _scroller = scroller;
        _designMargin = grid.Margin;
        _designScroll = scroller?.VerticalScrollBarVisibility ?? ScrollBarVisibility.Auto;
        _designRows = grid.RowDefinitions.Select(r => r.Height).ToArray();
        _cards = grid.Children.OfType<FrameworkElement>()
            .Select(c => new Card(c, Grid.GetRow(c), Grid.GetColumn(c), Grid.GetColumnSpan(c), Grid.GetRowSpan(c)))
            .OrderBy(c => c.Row)
            .ThenBy(c => c.Column)
            .ToArray();
    }

    /// <summary>The height of a card whose designed row is sized in stars, on Tablet and Phone.</summary>
    public double FillRowHeight { get; set; } = 620;

    /// <summary>Arranges the cards for a client profile: the designed layout for Default.</summary>
    public void Apply(string profile)
    {
        bool narrow = profile is Controls.Responsive.Phone or Controls.Responsive.Tablet;
        if (narrow == _reflowed && profile == _applied)
        {
            return;
        }

        if (narrow)
        {
            Reflow(profile == Controls.Responsive.Phone);
        }
        else
        {
            Restore();
        }

        _reflowed = narrow;
        _applied = profile;
    }

    private void Reflow(bool phone)
    {
        var rows = new List<double>();
        foreach (var designRow in _cards.Where(c => c.Element.Visibility != Visibility.Collapsed || true).GroupBy(c => c.Row))
        {
            // A card can ask for more height on a profile through its responsive MinimumSize.
            double height = designRow.Aggregate(RowHeight(designRow.Key),
                (h, c) => Math.Max(h, c.Element.MinHeight + c.Element.Margin.Top + c.Element.Margin.Bottom));

            // KPI tiles, two to a row on a tablet; anything wider takes a row of its own.
            bool tiles = !phone && designRow.All(c => c.ColumnSpan <= 3);
            int perRow = tiles ? 2 : 1;
            int span = Columns / perRow;
            int index = 0;
            foreach (var card in designRow)
            {
                if (index % perRow == 0)
                {
                    rows.Add(height);
                }

                Place(card.Element, rows.Count - 1, (index % perRow) * span, span, 1);
                index++;
            }
        }

        SetRows(rows.Select(h => new GridLength(h)));
        _grid.Margin = new Thickness(phone ? 8 : 12);
        if (_scroller is not null)
        {
            _scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
    }

    private void Restore()
    {
        foreach (var card in _cards)
        {
            Place(card.Element, card.Row, card.Column, card.ColumnSpan, card.RowSpan);
        }

        SetRows(_designRows);
        _grid.Margin = _designMargin;
        if (_scroller is not null)
        {
            _scroller.VerticalScrollBarVisibility = _designScroll;
        }
    }

    private double RowHeight(int row)
    {
        GridLength length = row < _designRows.Length ? _designRows[row] : GridLength.Auto;
        return length.IsAbsolute ? length.Value : FillRowHeight;
    }

    private static void Place(FrameworkElement element, int row, int column, int columnSpan, int rowSpan)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
        Grid.SetRowSpan(element, rowSpan);
    }

    private void SetRows(IEnumerable<GridLength> heights)
    {
        _grid.RowDefinitions.Clear();
        foreach (GridLength height in heights)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = height });
        }
    }
}
