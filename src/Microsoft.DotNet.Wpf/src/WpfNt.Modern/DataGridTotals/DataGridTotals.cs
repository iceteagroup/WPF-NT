// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls.Modern;

/// <summary>What a column shows in the row of totals (<see cref="DataGridTotals"/>).</summary>
public enum DataGridTotalFunction
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The sum of the numbers or durations.</summary>
    Sum,

    /// <summary>The average of the numbers or durations; blank values don't count.</summary>
    Average,

    /// <summary>The smallest value.</summary>
    Min,

    /// <summary>The largest value.</summary>
    Max,

    /// <summary>The number of rows.</summary>
    Count,

    /// <summary>The number of rows with a value (a checked one, in a column of check boxes).</summary>
    CountFilled,

    /// <summary>The number of different values, without the blank ones.</summary>
    CountDistinct,

    /// <summary>The result of the column's own <see cref="DataGridTotals.CalculationProperty"/>.</summary>
    Custom,
}

/// <summary>
/// A row of totals below the rows of any <see cref="DataGrid"/>, as attached properties. The totals are those of the rows
/// that the grid shows: a filter changes them, and so do edits, new rows and rows that raise
/// <see cref="INotifyPropertyChanged.PropertyChanged"/>.
/// </summary>
/// <remarks>
/// <para>
/// The row stays in place while the rows scroll, and its values stay below their columns when these are resized, moved,
/// hidden or frozen. Many rows are added up in short steps between the user's input, so the window stays responsive.
/// </para>
/// <para>
/// A click, the space bar or the context menu key on a total lets the user choose another function
/// (<see cref="CanUserChangeProperty"/>). The texts are resources: a string with a key such as
/// <c>DataGridTotals.Average</c> replaces one.
/// </para>
/// </remarks>
/// <example>
/// <code language="xml"><![CDATA[
/// <DataGrid ItemsSource="{Binding Orders}" DataGridTotals.IsEnabled="True">
///   <DataGrid.Columns>
///     <DataGridTextColumn Header="Customer" Binding="{Binding Customer}" DataGridTotals.Function="Count" DataGridTotals.Format="{}{0} orders" />
///     <DataGridTextColumn Header="Total" Binding="{Binding Total, StringFormat=N2}" DataGridTotals.Function="Sum" />
///   </DataGrid.Columns>
/// </DataGrid>
/// ]]></code>
/// </example>
public static class DataGridTotals
{
    /// <summary>Whether the grid has a row of totals.</summary>
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DataGridTotals), new FrameworkPropertyMetadata(false, (d, e) => State(d)?.OnIsEnabledChanged()));

    /// <summary>Whether the user can choose what a column shows in the row of totals.</summary>
    public static readonly DependencyProperty CanUserChangeProperty = DependencyProperty.RegisterAttached(
        "CanUserChange", typeof(bool), typeof(DataGridTotals), new FrameworkPropertyMetadata(true, (d, e) => State(d)?.OnCanUserChangeChanged()));

    /// <summary>What a column shows in the row of totals.</summary>
    public static readonly DependencyProperty FunctionProperty = DependencyProperty.RegisterAttached(
        "Function", typeof(DataGridTotalFunction), typeof(DataGridTotals),
        new FrameworkPropertyMetadata(DataGridTotalFunction.None, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnColumnChanged),
        value => Enum.IsDefined((DataGridTotalFunction)value));

    /// <summary>The format of a column's total, such as <c>N0</c> or <c>{0:N0} open</c>.</summary>
    public static readonly DependencyProperty FormatProperty = DependencyProperty.RegisterAttached(
        "Format", typeof(string), typeof(DataGridTotals), new FrameworkPropertyMetadata(null, OnColumnChanged));

    /// <summary>The property of the row that is totaled, when it is not the one that the column is bound to.</summary>
    public static readonly DependencyProperty MemberProperty = DependencyProperty.RegisterAttached(
        "Member", typeof(string), typeof(DataGridTotals), new FrameworkPropertyMetadata(null, OnColumnChanged));

    /// <summary>The application's own calculation: gets the rows shown and returns the total.</summary>
    public static readonly DependencyProperty CalculationProperty = DependencyProperty.RegisterAttached(
        "Calculation", typeof(Func<IReadOnlyList<object>, object>), typeof(DataGridTotals), new FrameworkPropertyMetadata(null, OnColumnChanged));

    internal static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(DataGridTotalsState), typeof(DataGridTotals), new FrameworkPropertyMetadata(null));

    /// <summary>Gets whether the grid has a row of totals.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGrid))]
    [Category("Modern")]
    [Description("Whether the grid has a row of totals below its rows.")]
    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    /// <summary>Sets whether the grid has a row of totals.</summary>
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>Gets whether the user can choose what a column shows in the row of totals.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGrid))]
    [Category("Modern")]
    [Description("Whether the user can choose what a column shows in the row of totals.")]
    public static bool GetCanUserChange(DependencyObject element) => (bool)element.GetValue(CanUserChangeProperty);

    /// <summary>Sets whether the user can choose what a column shows in the row of totals.</summary>
    public static void SetCanUserChange(DependencyObject element, bool value) => element.SetValue(CanUserChangeProperty, value);

    /// <summary>Gets what a column shows in the row of totals.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGridColumn))]
    [Category("Modern")]
    [Description("What the column shows in the row of totals.")]
    public static DataGridTotalFunction GetFunction(DependencyObject element) => (DataGridTotalFunction)element.GetValue(FunctionProperty);

    /// <summary>Sets what a column shows in the row of totals.</summary>
    public static void SetFunction(DependencyObject element, DataGridTotalFunction value) => element.SetValue(FunctionProperty, value);

    /// <summary>Gets the format of a column's total.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGridColumn))]
    [Category("Modern")]
    [Description("The format of the total, such as N0 or {0:N0} open. Without one: the name of the function, and the value in the column's format.")]
    public static string GetFormat(DependencyObject element) => (string)element.GetValue(FormatProperty);

    /// <summary>Sets the format of a column's total.</summary>
    public static void SetFormat(DependencyObject element, string value) => element.SetValue(FormatProperty, value);

    /// <summary>Gets the property of the row that is totaled.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGridColumn))]
    [Category("Modern")]
    [Description("The property of the row that is totaled, when it is not the one that the column is bound to or filters.")]
    public static string GetMember(DependencyObject element) => (string)element.GetValue(MemberProperty);

    /// <summary>Sets the property of the row that is totaled.</summary>
    public static void SetMember(DependencyObject element, string value) => element.SetValue(MemberProperty, value);

    /// <summary>Gets the application's own calculation.</summary>
    [AttachedPropertyBrowsableForType(typeof(DataGridColumn))]
    [Category("Modern")]
    [Description("The application's own calculation, for the function Custom: gets the rows shown and returns the total.")]
    public static Func<IReadOnlyList<object>, object> GetCalculation(DependencyObject element) => (Func<IReadOnlyList<object>, object>)element.GetValue(CalculationProperty);

    /// <summary>Sets the application's own calculation. It runs on the grid's thread, in one step.</summary>
    public static void SetCalculation(DependencyObject element, Func<IReadOnlyList<object>, object> value) => element.SetValue(CalculationProperty, value);

    /// <summary>
    /// The total of a column now: a number, a duration, a date, what the calculation returned, or null when there is none.
    /// Works without the row of totals too.
    /// </summary>
    public static object GetValue(DataGrid grid, DataGridColumn column) => Current(grid, column)?.Value;

    /// <summary>The total of a column now, as the row of totals shows it.</summary>
    public static string GetText(DataGrid grid, DataGridColumn column) => Current(grid, column)?.FullText ?? "";

    private static DataGridTotal Current(DataGrid grid, DataGridColumn column)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(column);
        return DataGridTotalsState.Of(grid).Current(column);
    }

    private static DataGridTotalsState State(DependencyObject d) => d is DataGrid grid ? DataGridTotalsState.Of(grid) : null;

    private static void OnColumnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGridColumn { DataGridOwner: { } grid } && grid.GetValue(StateProperty) is DataGridTotalsState state)
        {
            state.OnColumnsChanged();
        }
    }
}
