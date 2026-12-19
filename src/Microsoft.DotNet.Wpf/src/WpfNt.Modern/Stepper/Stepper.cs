// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls
{
    /// <summary>
    /// Displays a wizard header or process tracker with observable steps and validated navigation.
    /// </summary>
    /// <remarks>
    /// ActiveIndex overlays the active visual state without erasing stored Step.State values.
    /// Navigation through Next, Previous, or a step click raises Validating. Direct ActiveIndex assignment
    /// bypasses navigation validation and Linear restrictions, for application-controlled state restoration.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var stepper = new Stepper { Appearance = StepperAppearance.Numbers, AllowStepClick = true };
    ///    stepper.Steps.Add(new Step { Text = "Account", Description = "Company and contacts" });
    ///    stepper.Steps.Add(new Step { Text = "Review", Description = "Sign and submit" });
    ///    stepper.ActiveIndex = 0;
    ///    stepper.Validating += (sender, e) => e.Cancel = e.Step?.State == StepState.Error;
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Steps)), DefaultEvent(nameof(ActiveIndexChanged))]
    [Description("Displays a wizard header or process tracker with validated navigation.")]
    [System.Windows.Markup.ContentProperty(nameof(Steps))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class Stepper : WorkflowControl
    {
        #region Dependency properties

        /// <summary>Identifies the <see cref="ActiveIndex"/> dependency property.</summary>
        public static readonly DependencyProperty ActiveIndexProperty = ViewProperty<Stepper>(nameof(ActiveIndex), typeof(int), -1,
            (d, e) => ((Stepper)d).OnActiveIndexPropertyChanged((int)e.NewValue), coerce: (d, v) => Math.Clamp((int)v, -1, ((Stepper)d).Steps.Count - 1), twoWay: true);

        /// <summary>Identifies the <see cref="Orientation"/> dependency property.</summary>
        public static readonly DependencyProperty OrientationProperty = ViewProperty<Stepper>(nameof(Orientation), typeof(Orientation), Orientation.Horizontal,
            (d, e) => ((Stepper)d).ViewChanged(), IsDefined<Orientation>);

        /// <summary>Identifies the <see cref="Appearance"/> dependency property.</summary>
        public static readonly DependencyProperty AppearanceProperty = ViewProperty<Stepper>(nameof(Appearance), typeof(StepperAppearance), StepperAppearance.Numbers,
            (d, e) => ((Stepper)d).ViewChanged(), IsDefined<StepperAppearance>);

        /// <summary>Identifies the <see cref="AllowStepClick"/> dependency property.</summary>
        public static readonly DependencyProperty AllowStepClickProperty = ViewProperty<Stepper>(nameof(AllowStepClick), typeof(bool), false, (d, e) => ((Stepper)d).ViewChanged());

        /// <summary>Identifies the <see cref="Linear"/> dependency property.</summary>
        public static readonly DependencyProperty LinearProperty = ViewProperty<Stepper>(nameof(Linear), typeof(bool), true, (d, e) => ((Stepper)d).ViewChanged());

        /// <summary>Identifies the <see cref="OptionalText"/> dependency property.</summary>
        public static readonly DependencyProperty OptionalTextProperty = ViewProperty<Stepper>(nameof(OptionalText), typeof(string), null);

        /// <summary>Identifies the <see cref="PendingText"/> dependency property.</summary>
        public static readonly DependencyProperty PendingTextProperty = ViewProperty<Stepper>(nameof(PendingText), typeof(string), null);

        /// <summary>Identifies the <see cref="ActiveText"/> dependency property.</summary>
        public static readonly DependencyProperty ActiveTextProperty = ViewProperty<Stepper>(nameof(ActiveText), typeof(string), null);

        /// <summary>Identifies the <see cref="CompletedText"/> dependency property.</summary>
        public static readonly DependencyProperty CompletedTextProperty = ViewProperty<Stepper>(nameof(CompletedText), typeof(string), null);

        /// <summary>Identifies the <see cref="ErrorText"/> dependency property.</summary>
        public static readonly DependencyProperty ErrorTextProperty = ViewProperty<Stepper>(nameof(ErrorText), typeof(string), null);

        /// <summary>Identifies the <see cref="SkippedText"/> dependency property.</summary>
        public static readonly DependencyProperty SkippedTextProperty = ViewProperty<Stepper>(nameof(SkippedText), typeof(string), null);

        #endregion

        #region Constructors

        static Stepper()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(Stepper), new FrameworkPropertyMetadata(typeof(Stepper)));
        }

        /// <summary>
        /// Initializes an empty horizontal stepper with linear navigation.
        /// </summary>
        public Stepper()
        {
            Steps = new StepCollection();
            Steps.Changed += StepsChanged;
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs after the active index changes, including changes caused by collection edits.
        /// </summary>
        [Category("Property Changed"), Description("Occurs after the selected step index changes.")]
        public event EventHandler ActiveIndexChanged;

        /// <summary>
        /// Occurs before a clicked eligible step is selected.
        /// </summary>
        /// <remarks>
        /// Linear-blocked clicks do not raise this event. Changing the collection or ActiveIndex in a handler
        /// cancels the pending automatic navigation. Clicking the selected step raises StepClick only.
        /// </remarks>
        [Category("Action"), Description("Occurs when an eligible step header is activated.")]
        public event EventHandler<StepEventArgs> StepClick;

        /// <summary>
        /// Occurs before navigation and allows the proposed move to be canceled.
        /// </summary>
        /// <remarks>
        /// Both forward and backward navigation validate; ActiveIndex assignment does not.
        /// </remarks>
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
        [Category("Action"), Description("Occurs before navigation and allows the move to be canceled.")]
        public event EventHandler<StepCancelEventArgs> Validating;

        /// <summary>
        /// Raises ActiveIndexChanged.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnActiveIndexChanged(EventArgs e) => ActiveIndexChanged?.Invoke(this, e);

        /// <summary>
        /// Raises StepClick.
        /// </summary>
        /// <param name="e">Clicked step information.</param>
        protected virtual void OnStepClick(StepEventArgs e) => StepClick?.Invoke(this, e);

        /// <summary>
        /// Raises navigation Validating.
        /// </summary>
        /// <param name="e">The proposed move and cancellation flag.</param>
        protected virtual void OnValidating(StepCancelEventArgs e) => Validating?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets the ordered steps. Item edits update the control automatically.
        /// </summary>
        [Category("Data"), Description("The ordered collection of steps."), MergableProperty(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public StepCollection Steps { get; }

        /// <summary>
        /// Gets or sets the selected step index, or -1 for no selection.
        /// </summary>
        /// <remarks>
        /// Direct assignment bypasses Validating and Linear. The selected step is preserved by identity
        /// when steps are inserted or removed before it; removing the selection resets the index to -1.
        /// </remarks>
        [DefaultValue(-1), Category("Behavior"), Description("The selected step index, or -1 for no selection.")]
        public int ActiveIndex
        {
            get => (int)GetValue(ActiveIndexProperty);
            set
            {
                if (value < -1 || value >= Steps.Count) throw new ArgumentOutOfRangeException(nameof(value));
                SetValue(ActiveIndexProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the arrangement of steps.
        /// </summary>
        [DefaultValue(Orientation.Horizontal), Category("Appearance"), Description("The horizontal or vertical arrangement of steps.")]
        public Orientation Orientation
        {
            get => (Orientation)GetValue(OrientationProperty);
            set
            {
                CheckEnum(value);
                SetValue(OrientationProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the marker presentation.
        /// </summary>
        [DefaultValue(StepperAppearance.Numbers), Category("Appearance"), Description("The marker presentation: dots, numbers, or bars.")]
        public StepperAppearance Appearance
        {
            get => (StepperAppearance)GetValue(AppearanceProperty);
            set
            {
                CheckEnum(value);
                SetValue(AppearanceProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets whether step headers can be activated with pointer or keyboard.
        /// </summary>
        [DefaultValue(false), Category("Behavior"), Description("Whether step headers support pointer and keyboard activation.")]
        public bool AllowStepClick
        {
            get => (bool)GetValue(AllowStepClickProperty);
            set => SetValue(AllowStepClickProperty, value);
        }

        /// <summary>
        /// Gets or sets whether forward navigation must visit incomplete required steps in order.
        /// </summary>
        [DefaultValue(true), Category("Behavior"), Description("Whether forward navigation must visit incomplete required steps in order.")]
        public bool Linear
        {
            get => (bool)GetValue(LinearProperty);
            set => SetValue(LinearProperty, value);
        }

        /// <summary>
        /// Gets or sets the localized override for the "optional" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “optional”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string OptionalText
        {
            get => (string)GetValue(OptionalTextProperty);
            set => SetValue(OptionalTextProperty, value);
        }

        /// <summary>
        /// Gets or sets the localized override for the "pending" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “pending”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string PendingText
        {
            get => (string)GetValue(PendingTextProperty);
            set => SetValue(PendingTextProperty, value);
        }

        /// <summary>
        /// Gets or sets the localized override for the "active" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “active”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string ActiveText
        {
            get => (string)GetValue(ActiveTextProperty);
            set => SetValue(ActiveTextProperty, value);
        }

        /// <summary>
        /// Gets or sets the localized override for the "Completed" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Completed”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string CompletedText
        {
            get => (string)GetValue(CompletedTextProperty);
            set => SetValue(CompletedTextProperty, value);
        }

        /// <summary>
        /// Gets or sets the localized override for the "error" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “error”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string ErrorText
        {
            get => (string)GetValue(ErrorTextProperty);
            set => SetValue(ErrorTextProperty, value);
        }

        /// <summary>
        /// Gets or sets the localized override for the "skipped" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “skipped”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string SkippedText
        {
            get => (string)GetValue(SkippedTextProperty);
            set => SetValue(SkippedTextProperty, value);
        }

        #endregion

        #region Methods

        /// <summary>
        /// Validates and selects the next step, starting at zero when nothing is selected.
        /// </summary>
        /// <returns>True when selection changed; false at the end, when disabled, or when validation canceled.</returns>
        /// <remarks>
        /// A successfully departed Pending or Active step becomes Completed. Error and Skipped states
        /// are retained. The last step is not completed automatically because there is no next step.
        /// </remarks>
        public bool Next() => Navigate(ActiveIndex + 1, true);

        /// <summary>
        /// Validates and selects the previous step without changing completion states.
        /// </summary>
        /// <returns>True when selection changed; false at the beginning or when validation canceled.</returns>
        public bool Previous() => Navigate(ActiveIndex - 1, false);

        #endregion

        #region Implementation

        private Step activeStep;
        private int revision;
        private bool navigating;

        private void OnActiveIndexPropertyChanged(int value)
        {
            activeStep = value < 0 || value >= Steps.Count ? null : Steps[value];
            ViewChanged();
            OnActiveIndexChanged(EventArgs.Empty);
        }

        private void ViewChanged() { unchecked { revision++; } UpdateView(); }

        private void StepsChanged(object sender, EventArgs e)
        {
            int next = activeStep == null ? -1 : Steps.IndexOf(activeStep);
            if (next < 0) activeStep = null;
            if (next != ActiveIndex)
            {
                SetCurrentValue(ActiveIndexProperty, next);
            }
            else
            {
                ViewChanged();
            }
        }

        private bool CanNavigate(int target)
        {
            if (target < 0 || target >= Steps.Count) return false;
            if (!Linear || target <= ActiveIndex + 1) return true;
            for (int i = Math.Max(0, ActiveIndex + 1); i < target; i++)
                if (!Steps[i].Optional && Steps[i].State != StepState.Completed && Steps[i].State != StepState.Skipped) return false;
            return true;
        }

        private bool Navigate(int target, bool complete)
        {
            if (!IsEnabled || navigating || target == ActiveIndex || !CanNavigate(target)) return false;
            int version = revision;
            var departing = activeStep;
            var destination = Steps[target];
            var args = new StepCancelEventArgs(departing, ActiveIndex, target);
            navigating = true;
            try
            {
                OnValidating(args);
                // A handler may intentionally change selection or collection; never overwrite that change.
                if (args.Cancel || revision != version || !IsEnabled || Steps.IndexOf(destination) != target) return false;
                if (complete && departing != null && (departing.State == StepState.Pending || departing.State == StepState.Active))
                {
                    int expectedRevision = unchecked(revision + 1);
                    departing.State = StepState.Completed;
                    // The state setter raises external PropertyChanged handlers as well as our observer.
                    if (revision != expectedRevision || !IsEnabled || !ReferenceEquals(activeStep, departing) ||
                        Steps.IndexOf(destination) != target) return false;
                }
                SetCurrentValue(ActiveIndexProperty, target);
                return true;
            }
            finally { navigating = false; }
        }

        // The web widget sends "stepClick" with the step key; here the painted header calls this directly.
        private void ProcessStepClick(int index)
        {
            int version = revision;
            if (!IsEnabled || !AllowStepClick || !CanNavigate(index)) return;
            OnStepClick(new StepEventArgs(Steps[index], index));
            if (revision == version) Navigate(index, index > ActiveIndex);
        }

        #endregion
    }
}
