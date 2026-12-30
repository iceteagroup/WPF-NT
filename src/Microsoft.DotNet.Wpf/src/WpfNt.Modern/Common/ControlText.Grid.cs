// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Modern;

// Default texts of the Grid group (the modern DataGrid columns).
internal static partial class ControlText
{
    private static readonly bool s_grid = Register(
        ("DataGridFilter.ButtonText", "Filter {0}"),
        ("DataGridFilter.BoxPlaceholder", "Filter"),
        ("DataGridFilter.SelectedText", "{0} selected"),
        ("DataGridFilter.SearchPlaceholder", "Search values"),
        ("DataGridFilter.AllText", "Select all"),
        ("DataGridFilter.BlanksText", "(Blanks)"),
        ("DataGridFilter.ConditionText", "Condition"),
        ("DataGridFilter.ValueText", "Value"),
        ("DataGridFilter.ToText", "To"),
        ("DataGridFilter.ValuesText", "Values"),
        ("DataGridFilter.OkText", "OK"),
        ("DataGridFilter.CancelText", "Cancel"),
        ("DataGridFilter.ClearText", "Clear filter"),
        ("DataGridFilter.Contains", "contains"),
        ("DataGridFilter.NotContains", "does not contain"),
        ("DataGridFilter.StartsWith", "starts with"),
        ("DataGridFilter.EndsWith", "ends with"),
        ("DataGridFilter.Like", "matches"),
        ("DataGridFilter.Equal", "is"),
        ("DataGridFilter.NotEqual", "is not"),
        ("DataGridFilter.Greater", "is greater than"),
        ("DataGridFilter.GreaterOrEqual", "is at least"),
        ("DataGridFilter.Less", "is less than"),
        ("DataGridFilter.LessOrEqual", "is at most"),
        ("DataGridFilter.Between", "is between"),
        ("DataGridFilter.Blank", "is blank"),
        ("DataGridFilter.NotBlank", "is not blank"),
        ("DataGridTotals.RowText", "Totals"),
        ("DataGridTotals.CellText", "Total of {0}"),
        ("DataGridTotals.None", "None"),
        ("DataGridTotals.Sum", "Sum"),
        ("DataGridTotals.Average", "Average"),
        ("DataGridTotals.Min", "Smallest"),
        ("DataGridTotals.Max", "Largest"),
        ("DataGridTotals.Count", "Rows"),
        ("DataGridTotals.CountFilled", "Filled"),
        ("DataGridTotals.CountChecked", "Checked"),
        ("DataGridTotals.CountDistinct", "Different"),
        ("DataGridTotals.Custom", "Calculated"),
        ("DataGridViewChipColumn.CloseText", "Remove {0}"),
        ("DataGridViewSparklineColumn.TrendAccessibleText", "Trend"),
        ("DataGridViewActionsColumn.MoreActionsText", "More actions"));
}
