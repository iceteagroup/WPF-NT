// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{
    /// <summary>
    /// Identifies the recorded state of an approval step.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="ApprovalState.Approved" />, <see cref="ApprovalState.Pending" />, <see cref="ApprovalState.Waiting" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum ApprovalState
    {
        /// <summary>
        /// The participant approved the request.
        /// </summary>
        Approved,

        /// <summary>
        /// A decision is requested from the participant.
        /// </summary>
        Pending,

        /// <summary>
        /// The participant is waiting for an earlier decision.
        /// </summary>
        Waiting,

        /// <summary>
        /// The participant rejected the request.
        /// </summary>
        Rejected,

        /// <summary>
        /// The application skipped this participant.
        /// </summary>
        Skipped,

    }

    /// <summary>
    /// Provides the server-owned step and current index for an approval interaction.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    trail.StepClick += (sender, e) => details.Text = e.Step.Text;
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="EventArgs" />.
    /// </para>
    /// <para>
    /// Use <see cref="Step" />, <see cref="Index" /> to access the event data.
    /// </para>
    /// </remarks>
    public class ApprovalEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Initializes interaction data for a step.
        /// </summary>
        /// <param name="step">The server-owned step.</param>
        /// <param name="index">Its zero-based collection index.</param>
        public ApprovalEventArgs(ApprovalStep step, int index)
        {
            Step = step ?? throw new ArgumentNullException(nameof(step));
            Index = index;
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the server-owned step. Application handlers may update its properties.
        /// </summary>
        public ApprovalStep Step { get; }

        /// <summary>
        /// Gets the zero-based step index at the time the event was raised.
        /// </summary>
        public int Index { get; }

        #endregion

    }
}
