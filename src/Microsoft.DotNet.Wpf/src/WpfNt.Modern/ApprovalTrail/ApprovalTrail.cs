// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Globalization;
using System.IO;
using System.Linq;

namespace System.Windows.Controls
{
    /// <summary>
    /// Displays an approval workflow with participant portraits, decisions, comments, and action requests.
    /// </summary>
    /// <remarks>
    /// Approved and Rejected notify the application of a requested action. The control never changes
    /// workflow states automatically and does not authenticate or authorize the current user.
    /// Actions target the first Pending step in collection order. Applications must validate permissions,
    /// persist the decision, and update the relevant steps. Stale browser interactions are ignored.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var trail = new ApprovalTrail { ShowActions = true };
    ///    trail.Steps.Add(new ApprovalStep { Text = "Leila Costa", State = ApprovalState.Pending });
    ///    trail.Approved += (sender, e) =>
    ///    {
    ///        // Check permissions and persist the decision before changing the display.
    ///        e.Step.State = ApprovalState.Approved;
    ///        e.Step.Date = DateTime.Now;
    ///    };
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Steps)), DefaultEvent(nameof(Approved))]
    [Description("Displays participants, decisions and comments in an approval workflow.")]
    [System.Windows.Markup.ContentProperty(nameof(Steps))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class ApprovalTrail : WorkflowControl
    {

        #region Dependency properties

        /// <summary>Identifies the <see cref="Orientation"/> dependency property.</summary>
        public static readonly DependencyProperty OrientationProperty = ViewProperty<ApprovalTrail>(nameof(Orientation), typeof(Orientation), Orientation.Horizontal, (d, e) => ((ApprovalTrail)d).ViewChanged(), IsDefined<Orientation>);

        /// <summary>Identifies the <see cref="ShowActions"/> dependency property.</summary>
        public static readonly DependencyProperty ShowActionsProperty = ViewProperty<ApprovalTrail>(nameof(ShowActions), typeof(bool), true, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="ShowComments"/> dependency property.</summary>
        public static readonly DependencyProperty ShowCommentsProperty = ViewProperty<ApprovalTrail>(nameof(ShowComments), typeof(bool), true, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="ApproveText"/> dependency property.</summary>
        public static readonly DependencyProperty ApproveTextProperty = ViewProperty<ApprovalTrail>(nameof(ApproveText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="RejectText"/> dependency property.</summary>
        public static readonly DependencyProperty RejectTextProperty = ViewProperty<ApprovalTrail>(nameof(RejectText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="ApprovedText"/> dependency property.</summary>
        public static readonly DependencyProperty ApprovedTextProperty = ViewProperty<ApprovalTrail>(nameof(ApprovedText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="PendingText"/> dependency property.</summary>
        public static readonly DependencyProperty PendingTextProperty = ViewProperty<ApprovalTrail>(nameof(PendingText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="WaitingText"/> dependency property.</summary>
        public static readonly DependencyProperty WaitingTextProperty = ViewProperty<ApprovalTrail>(nameof(WaitingText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="RejectedText"/> dependency property.</summary>
        public static readonly DependencyProperty RejectedTextProperty = ViewProperty<ApprovalTrail>(nameof(RejectedText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        /// <summary>Identifies the <see cref="SkippedText"/> dependency property.</summary>
        public static readonly DependencyProperty SkippedTextProperty = ViewProperty<ApprovalTrail>(nameof(SkippedText), typeof(string), null, (d, e) => ((ApprovalTrail)d).ViewChanged());

        #endregion

        #region Constructors

        static ApprovalTrail()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ApprovalTrail), new FrameworkPropertyMetadata(typeof(ApprovalTrail)));
        }

        /// <summary>
        /// Initializes an empty horizontal trail with comments and actions visible.
        /// </summary>
        public ApprovalTrail()
        {
            Steps = new ApprovalStepCollection();
            Steps.Changed += StepsChanged;
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs when approval is requested for the first Pending step. No state is changed automatically.
        /// </summary>
        [Category("Action"), Description("Raised when approval is requested; the application owns the decision.")]
        public event EventHandler<ApprovalEventArgs> Approved;

        /// <summary>
        /// Raises the Approved event.
        /// </summary>
        /// <param name="e">The interaction data.</param>
        protected virtual void OnApproved(ApprovalEventArgs e) => Approved?.Invoke(this, e);

        /// <summary>
        /// Occurs when rejection is requested for the first Pending step. No state is changed automatically.
        /// </summary>
        [Category("Action"), Description("Raised when rejection is requested; the application owns the decision.")]
        public event EventHandler<ApprovalEventArgs> Rejected;

        /// <summary>
        /// Raises the Rejected event.
        /// </summary>
        /// <param name="e">The interaction data.</param>
        protected virtual void OnRejected(ApprovalEventArgs e) => Rejected?.Invoke(this, e);

        /// <summary>
        /// Occurs when a participant is activated by mouse or keyboard.
        /// </summary>
        [Category("Action"), Description("Raised when a participant is activated.")]
        public event EventHandler<ApprovalEventArgs> StepClick;

        /// <summary>
        /// Raises the StepClick event.
        /// </summary>
        /// <param name="e">The interaction data.</param>
        protected virtual void OnStepClick(ApprovalEventArgs e) => StepClick?.Invoke(this, e);

        /// <summary>
        /// Occurs when a visible nonempty comment is activated by mouse or keyboard.
        /// </summary>
        [Category("Action"), Description("Raised when a visible comment is activated.")]
        public event EventHandler<ApprovalEventArgs> CommentClick;

        /// <summary>
        /// Raises the CommentClick event.
        /// </summary>
        /// <param name="e">The interaction data.</param>
        protected virtual void OnCommentClick(ApprovalEventArgs e) => CommentClick?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets the ordered steps. Collection and item changes update the client automatically.
        /// </summary>
        [Category("Data"), Description("The ordered approval steps."), MergableProperty(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public ApprovalStepCollection Steps { get; }

        /// <summary>
        /// Gets or sets the direction of the participant chain.
        /// </summary>
        [DefaultValue(Orientation.Horizontal), Category("Appearance"), Description("The direction of the participant chain.")]
        public Orientation Orientation
        {
            get => (Orientation)GetValue(OrientationProperty);
            set
            {
                if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(Orientation));
                SetValue(OrientationProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets whether actions for the first Pending step are visible.
        /// </summary>
        /// <remarks>
        /// When several steps are Pending, actions target only the first one. Hiding actions also rejects
        /// queued action requests. Visibility is not an authorization check; validate permissions in handlers.
        /// </remarks>
        [DefaultValue(true), Category("Appearance"), Description("Shows actions for the first Pending step.")]
        public bool ShowActions
        {
            get => (bool)GetValue(ShowActionsProperty);
            set
            {
                SetValue(ShowActionsProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets whether nonempty participant comments are displayed.
        /// </summary>
        [DefaultValue(true), Category("Appearance"), Description("Shows nonempty participant comments.")]
        public bool ShowComments
        {
            get => (bool)GetValue(ShowCommentsProperty);
            set
            {
                SetValue(ShowCommentsProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the approve button caption.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    var control = new ApprovalTrail();
        ///    control.ApproveText = "Accept";
        ///    control.ApproveText = null; // Restore the built-in localized text.
        /// ]]>
        /// </code>
        /// </example>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides ApproveText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string ApproveText
        {
            get => (string)GetValue(ApproveTextProperty);
            set
            {
                SetValue(ApproveTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the reject button caption.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides RejectText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string RejectText
        {
            get => (string)GetValue(RejectTextProperty);
            set
            {
                SetValue(RejectTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the caption for the approved approval state.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides ApprovedText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string ApprovedText
        {
            get => (string)GetValue(ApprovedTextProperty);
            set
            {
                SetValue(ApprovedTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the caption for the pending approval state.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides PendingText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string PendingText
        {
            get => (string)GetValue(PendingTextProperty);
            set
            {
                SetValue(PendingTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the caption for the waiting approval state.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides WaitingText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string WaitingText
        {
            get => (string)GetValue(WaitingTextProperty);
            set
            {
                SetValue(WaitingTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the caption for the rejected approval state.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides RejectedText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string RejectedText
        {
            get => (string)GetValue(RejectedTextProperty);
            set
            {
                SetValue(RejectedTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the caption for the skipped approval state.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides SkippedText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string SkippedText
        {
            get => (string)GetValue(SkippedTextProperty);
            set
            {
                SetValue(SkippedTextProperty, value);
            }
        }

        #endregion

        #region Methods


        #endregion

        #region Implementation

        private int revision;

        internal override double DefaultWidth => 600;

        private bool ShouldSerializeSteps() => Steps.Count > 0;

        private void ViewChanged() { unchecked { revision++; } UpdateView(); }

        private void StepsChanged(object sender, EventArgs e) => ViewChanged();

        private string Localize(string key) => ControlText.Get("ApprovalTrailDefault" + key,
            key switch
            {
                "ApproveText" => ApproveText,
                "RejectText" => RejectText,
                "StateApproved" => ApprovedText,
                "StatePending" => PendingText,
                "StateWaiting" => WaitingText,
                "StateRejected" => RejectedText,
                "StateSkipped" => SkippedText,
                _ => null
            });

        // The web widget sends the step key with its events; the painted parts pass the step itself.
        private ApprovalEventArgs ReadStep(ApprovalStep step)
        {
            if (!IsEnabled || step == null) return null;
            int index = Steps.IndexOf(step);
            return index < 0 ? null : new ApprovalEventArgs(step, index);
        }

        private bool CanAct(ApprovalEventArgs args) => args != null && ShowActions &&
            ReferenceEquals(Steps.FirstOrDefault(s => s.State == ApprovalState.Pending), args.Step);

        private void ProcessApproved(ApprovalStep step)
        {
            var args = ReadStep(step);
            if (CanAct(args)) OnApproved(args);
        }

        private void ProcessRejected(ApprovalStep step)
        {
            var args = ReadStep(step);
            if (CanAct(args)) OnRejected(args);
        }

        private void ProcessStepClick(ApprovalStep step)
        {
            var args = ReadStep(step);
            if (args != null) OnStepClick(args);
        }

        private void ProcessCommentClick(ApprovalStep step)
        {
            var args = ReadStep(step);
            if (args != null && ShowComments && !string.IsNullOrWhiteSpace(args.Step.Comment)) OnCommentClick(args);
        }

        #endregion


    }
}
