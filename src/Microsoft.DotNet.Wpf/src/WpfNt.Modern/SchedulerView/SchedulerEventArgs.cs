// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;
/// <summary>
/// Describes an authoritative appointment occurrence.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	scheduler.AppointmentClick += (s, e) => Console.WriteLine(e.Appointment.Text);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Appointment" />, <see cref="OccurrenceStart" />, <see cref="Start" /> to access the event data.
/// </para>
/// </remarks>
public class SchedulerAppointmentEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes event data.
    /// </summary>
    /// <param name="appointment">The appointment passed to the operation.</param>
    /// <param name="occurrenceStart">The occurrence start passed to the operation.</param>
    /// <param name="start">The start passed to the operation.</param>
    /// <param name="end">The end passed to the operation.</param>
    /// <param name="resourceId">The resource id passed to the operation.</param>
    public SchedulerAppointmentEventArgs(SchedulerAppointment appointment, DateTime occurrenceStart, DateTime start, DateTime end, string resourceId)
    {
        Appointment = appointment;
        OccurrenceStart = occurrenceStart;
        Start = start;
        End = end;
        ResourceId = resourceId;
    }

    #endregion

    #region Properties

    /// <summary>
    /// The source appointment.
    /// </summary>
    public SchedulerAppointment Appointment { get; }

    /// <summary>
    /// The original occurrence start.
    /// </summary>
    public DateTime OccurrenceStart { get; }

    /// <summary>
    /// The occurrence start.
    /// </summary>
    public DateTime Start { get; }

    /// <summary>
    /// The exclusive occurrence end.
    /// </summary>
    public DateTime End { get; }

    /// <summary>
    /// The assigned resource identity.
    /// </summary>
    public string ResourceId { get; }

    #endregion

}

/// <summary>
/// Proposes an appointment creation, move or resize before the server commits it.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	scheduler.AppointmentCreating += (s, e) => e.Cancel = e.Start < DateTime.Today;
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="CancelEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Appointment" />, <see cref="OccurrenceStart" />, <see cref="Start" /> to access the event data.
/// </para>
/// </remarks>
public class SchedulerAppointmentChangingEventArgs : CancelEventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes event data.
    /// </summary>
    /// <param name="appointment">The appointment passed to the operation.</param>
    /// <param name="occurrenceStart">The occurrence start passed to the operation.</param>
    /// <param name="start">The start passed to the operation.</param>
    /// <param name="end">The end passed to the operation.</param>
    /// <param name="resourceId">The resource id passed to the operation.</param>
    public SchedulerAppointmentChangingEventArgs(SchedulerAppointment appointment, DateTime occurrenceStart, DateTime start, DateTime end, string resourceId)
    {
        Appointment = appointment;
        OccurrenceStart = occurrenceStart;
        Start = start;
        End = end;
        ResourceId = resourceId;
    }

    #endregion

    #region Properties

    /// <summary>
    /// The source appointment, or the new appointment for a creation. Set its Text in a creation handler.
    /// </summary>
    public SchedulerAppointment Appointment { get; }

    /// <summary>
    /// The original occurrence start; equal to Start for a new appointment.
    /// </summary>
    public DateTime OccurrenceStart { get; }

    /// <summary>
    /// Proposed inclusive start.
    /// </summary>
    public DateTime Start { get; }

    /// <summary>
    /// Proposed exclusive end.
    /// </summary>
    public DateTime End { get; }

    /// <summary>
    /// Proposed resource identity.
    /// </summary>
    public string ResourceId { get; }

    #endregion

}

/// <summary>
/// Identifies an activated empty calendar slot.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	scheduler.SlotDoubleClick += (s, e) => Console.WriteLine(e.Start);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Start" />, <see cref="End" />, <see cref="ResourceId" /> to access the event data.
/// </para>
/// </remarks>
public class SchedulerSlotEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes event data.
    /// </summary>
    /// <param name="start">The start passed to the operation.</param>
    /// <param name="end">The end passed to the operation.</param>
    /// <param name="resourceId">The resource id passed to the operation.</param>
    public SchedulerSlotEventArgs(DateTime start, DateTime end, string resourceId)
    {
        Start = start;
        End = end;
        ResourceId = resourceId;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Inclusive slot start.
    /// </summary>
    public DateTime Start { get; }

    /// <summary>
    /// Exclusive slot end.
    /// </summary>
    public DateTime End { get; }

    /// <summary>
    /// Resource identity, or empty.
    /// </summary>
    public string ResourceId { get; }

    #endregion

}

