// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Modern;

internal static partial class ControlText
{
    // Default texts of the Planning group (KanbanBoard, GanttView, SchedulerView, OrgChart, MapView).
    private static readonly bool s_planningTexts = Register(
        ("GanttViewDefaultMilestoneText", "milestone"),
        ("GanttViewDefaultNoTasksText", "No project tasks"),
        ("GanttViewDefaultTaskHeaderText", "TASK"),
        ("GanttViewDefaultTodayText", "TODAY"),
        ("GanttViewDefaultWeekNumberText", "W{0}"),
        ("KanbanBoardDefaultMoreItemsText", "+ {0} more"),
        ("KanbanBoardDefaultMoreItemText", "+ {0} more"),
        ("MapViewDefaultClusterText", "{0} markers; activate to zoom in"),
        ("MapViewDefaultKeyboardHelpText", "Arrow keys pan; plus and minus zoom. Tab selects markers. Page Up and Page Down select regions; Enter activates. Escape cancels panning."),
        ("MapViewDefaultLegendText", "Density"),
        ("MapViewDefaultMapAccessibleText", "Interactive map"),
        ("MapViewDefaultZoomInText", "Zoom in"),
        ("MapViewDefaultZoomOutText", "Zoom out"),
        ("OrgChartDefaultCollapseBranchText", "Collapse branch"),
        ("OrgChartDefaultExpandBranchText", "Expand branch"),
        ("OrgChartDefaultReportsText", "{0} reports"),
        ("OrgChartDefaultReportText", "{0} report"),
        ("SchedulerViewDefaultAccessibleText", "Scheduler"),
        ("SchedulerViewDefaultAgendaText", "Agenda"),
        ("SchedulerViewDefaultAllDayText", "All day"),
        ("SchedulerViewDefaultCurrentTimeText", "Current time"),
        ("SchedulerViewDefaultDayText", "Day"),
        ("SchedulerViewDefaultMonthText", "Month"),
        ("SchedulerViewDefaultNewAppointmentText", "New appointment"),
        ("SchedulerViewDefaultNextPeriodText", "Next period"),
        ("SchedulerViewDefaultNoAppointmentsText", "No appointments"),
        ("SchedulerViewDefaultPreviousPeriodText", "Previous period"),
        ("SchedulerViewDefaultResourceText", "Resource"),
        ("SchedulerViewDefaultTimelineText", "Timeline"),
        ("SchedulerViewDefaultTodayText", "Today"),
        ("SchedulerViewDefaultUnassignedText", "Unassigned"),
        ("SchedulerViewDefaultWeekText", "Week"),
        ("SchedulerViewDefaultWorkWeekText", "Work week")
    );
}
