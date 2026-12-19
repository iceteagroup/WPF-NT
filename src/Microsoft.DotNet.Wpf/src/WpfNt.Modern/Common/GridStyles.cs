// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Modern;

/// <summary>
/// Resource keys of the Grid group's optional styles (Themes/Grid.xaml), for DataGrids that host the modern columns.
/// </summary>
/// <example>
/// <code>
/// &lt;DataGrid Style="{StaticResource {x:Static m:GridStyles.DataGridStyleKey}}" AutoGenerateColumns="False"&gt;
/// </code>
/// </example>
public static class GridStyles
{
    /// <summary>
    /// The key of a DataGrid style with the look of the Wisej grid of the modern columns: column headers on a tinted
    /// band, horizontal lines only, no row headers, a light hover and selection; light or dark following
    /// <see cref="ModernTheme.IsDarkProperty"/>.
    /// </summary>
    public static ComponentResourceKey DataGridStyleKey { get; } = new(typeof(GridStyles), "DataGrid");
}
