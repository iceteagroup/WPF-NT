// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Modern;

// Default texts of the Visual group (ChipLabel, Avatar, ChartView, EmptyState...), from Wisej's control-text.js.
internal static partial class ControlText
{
    private static readonly bool s_visual = Register(
        ("AvatarDefaultAccessibleText", "Avatar"),
        ("AvatarDefaultAwayText", "away"),
        ("AvatarDefaultBusyText", "busy"),
        ("AvatarDefaultOfflineText", "offline"),
        ("AvatarDefaultOnlineText", "online"),
        ("AvatarGroupDefaultAccessibleText", "Avatar"),
        ("AvatarGroupDefaultAwayText", "away"),
        ("AvatarGroupDefaultBusyText", "busy"),
        ("AvatarGroupDefaultOfflineText", "offline"),
        ("AvatarGroupDefaultOnlineText", "online"),
        ("ChartViewDefaultAccessibleText", "Chart"),
        ("ChartViewDefaultEmptyState", "No data"),
        ("ChartViewDefaultKeyboardHelpText", "Use arrow keys to inspect points, Enter to activate, Escape to reset zoom."),
        ("ChartViewDefaultSeriesText", "Series {0}"),
        ("ChipGroupDefaultCloseText", "Close {0}"),
        ("ChipLabelDefaultCloseText", "Close {0}"),
        ("EmptyStateDefaultEmptyDescription", "New items will appear here."),
        ("EmptyStateDefaultEmptyTitle", "Nothing here yet"),
        ("EmptyStateDefaultErrorDescription", "The content could not be loaded."),
        ("EmptyStateDefaultErrorTitle", "Something went wrong"),
        ("EmptyStateDefaultNoResultsDescription", "Try changing your search or filters."),
        ("EmptyStateDefaultNoResultsTitle", "No results found"),
        ("EmptyStateDefaultOfflineDescription", "Check your connection and try again."),
        ("EmptyStateDefaultOfflineTitle", "You are offline"),
        ("HeatmapCalendarDefaultAccessibleText", "Daily activity calendar"),
        ("KpiPanelDefaultAccessibleText", "Icon"),
        ("KpiPanelDefaultNoSamplesText", "No samples."),
        ("KpiPanelDefaultSampleSummaryText", "{0} sample. Latest value: {1}."),
        ("KpiPanelDefaultSamplesSummaryText", "{0} samples. Latest value: {1}."),
        ("MeterBarDefaultAccessibleText", "Capacity"),
        ("RadialGaugeDefaultAccessibleText", "Gauge"),
        ("SparklineDefaultAccessibleText", "Sparkline"),
        ("SparklineDefaultNoSamplesText", "No samples."),
        ("SparklineDefaultSampleSummaryText", "{0} sample. Latest value: {1}."),
        ("SparklineDefaultSamplesSummaryText", "{0} samples. Latest value: {1}."));
}
