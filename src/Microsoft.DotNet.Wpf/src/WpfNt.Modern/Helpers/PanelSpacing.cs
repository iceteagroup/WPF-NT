// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Windows.Controls;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The spacing of panels as properties in code, as other XAML frameworks have them, over WPF NT's attached
/// <see cref="Layout"/> properties: <c>new StackPanel { Spacing = 10 }</c>, <c>grid.RowSpacing = 8</c>.
/// </summary>
public static class PanelSpacing
{
    extension(StackPanel panel)
    {
        /// <summary>Gets or sets the space between the children (<see cref="Layout.SpacingProperty"/>).</summary>
        public double Spacing
        {
            get => Layout.GetSpacing(panel);
            set => Layout.SetSpacing(panel, value);
        }
    }

    extension(Grid grid)
    {
        /// <summary>Gets or sets the space between the rows (<see cref="Layout.RowSpacingProperty"/>).</summary>
        public double RowSpacing
        {
            get => Layout.GetRowSpacing(grid);
            set => Layout.SetRowSpacing(grid, value);
        }

        /// <summary>Gets or sets the space between the columns (<see cref="Layout.ColumnSpacingProperty"/>).</summary>
        public double ColumnSpacing
        {
            get => Layout.GetColumnSpacing(grid);
            set => Layout.SetColumnSpacing(grid, value);
        }
    }
}
