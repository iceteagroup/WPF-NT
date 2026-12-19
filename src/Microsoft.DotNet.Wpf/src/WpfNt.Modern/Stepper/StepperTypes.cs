// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Specifies a step's process status.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="StepState.Pending" />, <see cref="StepState.Active" />, <see cref="StepState.Completed" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum StepState
    {

        /// <summary>
        /// Not started.
        /// </summary>
        Pending,

        /// <summary>
        /// In progress.
        /// </summary>
        Active,

        /// <summary>
        /// Finished successfully.
        /// </summary>
        Completed,

        /// <summary>
        /// Requires correction.
        /// </summary>
        Error,

        /// <summary>
        /// Explicitly skipped.
        /// </summary>
        Skipped
    }

    /// <summary>
    /// Specifies the visual representation of markers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="StepperAppearance.Dots" />, <see cref="StepperAppearance.Numbers" />, <see cref="StepperAppearance.Bars" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum StepperAppearance
    {

        /// <summary>
        /// Compact circles.
        /// </summary>
        Dots,

        /// <summary>
        /// Numbered circles.
        /// </summary>
        Numbers,

        /// <summary>
        /// Accent bars above the text.
        /// </summary>
        Bars
    }

    /// <summary>
    /// Provides the clicked server-side step.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    stepper.StepClick += (sender, e) => MessageBox.Show(e.Step.Text);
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
    public class StepEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Initializes step event data.
        /// </summary>
        /// <param name="step">The step.</param>
        /// <param name="index">Its zero-based index.</param>
        public StepEventArgs(Step step, int index) { Step = step; Index = index; }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the server-side step.
        /// </summary>
        public Step Step { get; }

        /// <summary>
        /// Gets its zero-based index.
        /// </summary>
        public int Index { get; }

        #endregion

    }

    /// <summary>
    /// Allows navigation away from the current step to be canceled.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    stepper.Validating += (sender, e) =>
    ///    {
    ///        if (e.TargetIndex > e.Index && e.Step?.State == StepState.Error)
    ///            e.Cancel = true;
    ///    };
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="CancelEventArgs" />.
    /// </para>
    /// <para>
    /// Use <see cref="Step" />, <see cref="Index" />, <see cref="TargetIndex" /> to access the event data.
    /// </para>
    /// </remarks>
    public class StepCancelEventArgs : CancelEventArgs
    {

        #region Constructors

        /// <summary>
        /// Initializes a proposed navigation.
        /// </summary>
        /// <param name="step">Departing step, or null before initial selection.</param>
        /// <param name="index">Departing index, or -1.</param>
        /// <param name="targetIndex">Proposed destination index.</param>
        public StepCancelEventArgs(Step step, int index, int targetIndex) { Step = step; Index = index; TargetIndex = targetIndex; }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the departing step, or null.
        /// </summary>
        public Step Step { get; }

        /// <summary>
        /// Gets the departing index, or -1.
        /// </summary>
        public int Index { get; }

        /// <summary>
        /// Gets the proposed destination index.
        /// </summary>
        public int TargetIndex { get; }

        #endregion

    }
}
