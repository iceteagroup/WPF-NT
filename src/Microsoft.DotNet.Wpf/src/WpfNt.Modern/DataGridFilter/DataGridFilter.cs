// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Filters and searches the rows of any <see cref="DataGrid"/>, as attached properties: a filter menu in the column
/// headers (<see cref="IsEnabledProperty"/>), a filter row below the header texts (<see cref="ShowFilterRowProperty"/>)
/// and a search over all columns (<see cref="SearchTextProperty"/>).
/// </summary>
/// <remarks>
/// <para>
/// The columns, their templates and the rows stay as they are. The rows are filtered through the grid's collection view (a
/// filter that the application set there keeps working), or through <see cref="System.Data.DataView.RowFilter"/> for
/// ADO.NET data. Sources whose view can't be filtered, such as a <see cref="BindingList{T}"/>, show no filter menus.
/// </para>
/// <para>
/// Texts are found without case and accents. Ctrl+Shift+L opens the filter menu of the current cell's column. The texts of
/// the menu are resources: a string with a key such as <c>DataGridFilter.ClearText</c> replaces one.
/// </para>
/// </remarks>
/// <example>
/// <code language="xml"><![CDATA[
/// <TextBox x:Name="search" />
/// <DataGrid ItemsSource="{Binding Orders}"
///           DataGridFilter.IsEnabled="True"
///           DataGridFilter.ShowFilterRow="True"
///           DataGridFilter.SearchText="{Binding Text, ElementName=search}" />
/// ]]></code>
/// </example>
public static class DataGridFilter
{
    /// <summary>Whether the column headers have a filter menu.</summary>
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DataGridFilter), new FrameworkPropertyMetadata(false, OnHeadersChanged));

    /// <summary>Whether each column header has a box to type a condition into.</summary>
    public static readonly DependencyProperty ShowFilterRowProperty = DependencyProperty.RegisterAttached(
        "ShowFilterRow", typeof(bool), typeof(DataGridFilter), new FrameworkPropertyMetadata(false, OnHeadersChanged));

    /// <summary>The words searched for: only rows that contain each of them, in any column, are shown.</summary>
    public static readonly DependencyProperty SearchTextProperty = DependencyProperty.RegisterAttached(
        "SearchText", typeof(string), typeof(DataGridFilter),
        new FrameworkPropertyMetadata("", OnSearchTextChanged));

    /// <summary>Whether a column can be filtered and is searched.</summary>
    public static readonly DependencyProperty CanUserFilterProperty = DependencyProperty.RegisterAttached(
        "CanUserFilter", typeof(bool), typeof(DataGridFilter), new FrameworkPropertyMetadata(true));

    /// <summary>The property of the row that a column filters, when it is not the one it is bound to (template columns).</summary>
    public static readonly DependencyProperty FilterMemberProperty = DependencyProperty.RegisterAttached(
        "FilterMember", typeof(string), typeof(DataGridFilter), new FrameworkPropertyMetadata(null));

    internal static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(DataGridFilterState), typeof(DataGridFilter), new FrameworkPropertyMetadata(null));

    /// <summary>Gets whether the column headers have a filter menu.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGrid))]
    [Category("Modern")]
    [Description("Whether the column headers have a filter menu.")]
    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    /// <summary>Sets whether the column headers have a filter menu.</summary>
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>Gets whether each column header has a box to type a condition into.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGrid))]
    [Category("Modern")]
    [Description("Whether each column header has a box to type a condition into.")]
    public static bool GetShowFilterRow(DependencyObject element) => (bool)element.GetValue(ShowFilterRowProperty);

    /// <summary>Sets whether each column header has a box to type a condition into.</summary>
    public static void SetShowFilterRow(DependencyObject element, bool value) => element.SetValue(ShowFilterRowProperty, value);

    /// <summary>Gets the words searched for in all columns.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGrid))]
    [Category("Modern")]
    [Description("The words searched for in all columns; rows without them are hidden.")]
    public static string GetSearchText(DependencyObject element) => (string)element.GetValue(SearchTextProperty);

    /// <summary>Sets the words searched for in all columns ("quoted words" belong together).</summary>
    public static void SetSearchText(DependencyObject element, string value) => element.SetValue(SearchTextProperty, value);

    /// <summary>Gets whether a column can be filtered and is searched.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGridColumn))]
    [Category("Modern")]
    [Description("Whether the column can be filtered and is searched.")]
    public static bool GetCanUserFilter(DependencyObject element) => (bool)element.GetValue(CanUserFilterProperty);

    /// <summary>Sets whether a column can be filtered and is searched.</summary>
    public static void SetCanUserFilter(DependencyObject element, bool value) => element.SetValue(CanUserFilterProperty, value);

    /// <summary>Gets the property of the row that a column filters.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGridColumn))]
    [Category("Modern")]
    [Description("The property of the row that the column filters, when it is not the one it is bound to.")]
    public static string GetFilterMember(DependencyObject element) => (string)element.GetValue(FilterMemberProperty);

    /// <summary>Sets the property of the row that a column filters.</summary>
    public static void SetFilterMember(DependencyObject element, string value) => element.SetValue(FilterMemberProperty, value);

    /// <summary>
    /// Gets the column filters of a grid: what the user filtered, to change, save or restore. Works without the filter
    /// menus and the filter row too.
    /// </summary>
    public static DataGridColumnFilterCollection GetFilters(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return DataGridFilterState.Of(element as DataGrid ?? throw new ArgumentException("The element is not a DataGrid.", nameof(element))).Filters;
    }

    /// <summary>Removes all column filters and the search.</summary>
    public static void Clear(DataGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        grid.SetCurrentValue(SearchTextProperty, "");
        GetFilters(grid).Clear();
    }

    /// <summary>Opens the filter menu of a column; false when the column has none.</summary>
    public static bool OpenMenu(DataGrid grid, DataGridColumn column)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(column);
        return DataGridFilterState.Of(grid).OpenMenu(column);
    }

    private static void OnSearchTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGrid grid)
        {
            DataGridFilterState.Of(grid).Apply();
        }
    }

    private static void OnHeadersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGrid grid)
        {
            DataGridFilterState.Of(grid).UpdateHeaders();
        }
    }
}
