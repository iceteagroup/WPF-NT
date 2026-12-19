// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Globalization;
using System.Linq;

namespace System.Windows.Controls
{

    /// <summary>
    /// Displays an actionable card with plain-text details, icon, badge, commands, and optional hosted content.
    /// </summary>
    /// <remarks>
    /// Clicking the card header raises Click and toggles Selected when Selectable is true. Actions and hosted
    /// elements have independent input and never invoke the card header. All text is literal, not HTML.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var card = new ActionCard
    ///    {
    ///        Title = "Rotate TLS certificates", Description = "12 gateways in Europe and Africa",
    ///        Badge = "Due in 3 days", BadgeTone = ActionCardTone.Warning, Selectable = true
    ///    };
    ///    card.Actions.Add(new CardAction { Name = "snooze", Text = "Snooze" });
    ///    card.Actions.Add(new CardAction { Name = "run", Text = "Run now", Primary = true });
    ///    card.ActionClick += (sender, e) => Debug.WriteLine(e.Action.Name);
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Title)), DefaultEvent(nameof(Click)), DefaultBindingProperty(nameof(Title))]
    [Description("Displays a card with details, commands, and optional hosted content.")]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class ActionCard : WorkflowControl
    {

        #region Dependency properties

        /// <summary>Identifies the <see cref="IconTone"/> dependency property.</summary>
        public static readonly DependencyProperty IconToneProperty = ViewProperty<ActionCard>(nameof(IconTone), typeof(ActionCardTone), ActionCardTone.Primary, (d, e) => ((ActionCard)d).ViewChanged(), IsDefined<ActionCardTone>);

        /// <summary>Identifies the <see cref="BadgeTone"/> dependency property.</summary>
        public static readonly DependencyProperty BadgeToneProperty = ViewProperty<ActionCard>(nameof(BadgeTone), typeof(ActionCardTone), ActionCardTone.Neutral, (d, e) => ((ActionCard)d).ViewChanged(), IsDefined<ActionCardTone>);

        /// <summary>Identifies the <see cref="Elevation"/> dependency property.</summary>
        public static readonly DependencyProperty ElevationProperty = ViewProperty<ActionCard>(nameof(Elevation), typeof(ActionCardElevation), ActionCardElevation.Flat, (d, e) => ((ActionCard)d).ViewChanged(), IsDefined<ActionCardElevation>);

        /// <summary>Identifies the <see cref="Selectable"/> dependency property.</summary>
        public static readonly DependencyProperty SelectableProperty = ViewProperty<ActionCard>(nameof(Selectable), typeof(bool), false, (d, e) => ((ActionCard)d).ViewChanged());

        /// <summary>Identifies the <see cref="Selected"/> dependency property.</summary>
        public static readonly DependencyProperty SelectedProperty = ViewProperty<ActionCard>(nameof(Selected), typeof(bool), false, (d, e) => { var card = (ActionCard)d; card.ViewChanged(); card.OnSelectedChanged(EventArgs.Empty); }, twoWay: true);

        /// <summary>Identifies the <see cref="Command"/> dependency property.</summary>
        public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(System.Windows.Input.ICommand), typeof(ActionCard), new FrameworkPropertyMetadata(null));

        /// <summary>Identifies the <see cref="CommandParameter"/> dependency property.</summary>
        public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(nameof(CommandParameter), typeof(object), typeof(ActionCard), new FrameworkPropertyMetadata(null));

        /// <summary>Identifies the <see cref="Title"/> dependency property.</summary>
        public static readonly DependencyProperty TitleProperty = ViewProperty<ActionCard>(nameof(Title), typeof(string), "", (d, e) => ((ActionCard)d).ViewChanged(), coerce: (d, v) => v ?? "");

        /// <summary>Identifies the <see cref="Description"/> dependency property.</summary>
        public static readonly DependencyProperty DescriptionProperty = ViewProperty<ActionCard>(nameof(Description), typeof(string), "", (d, e) => ((ActionCard)d).ViewChanged(), coerce: (d, v) => v ?? "");

        /// <summary>Identifies the <see cref="Meta"/> dependency property.</summary>
        public static readonly DependencyProperty MetaProperty = ViewProperty<ActionCard>(nameof(Meta), typeof(string), "", (d, e) => ((ActionCard)d).ViewChanged(), coerce: (d, v) => v ?? "");

        /// <summary>Identifies the <see cref="Icon"/> dependency property.</summary>
        public static readonly DependencyProperty IconProperty = ViewProperty<ActionCard>(nameof(Icon), typeof(string), "", (d, e) => ((ActionCard)d).ViewChanged(), coerce: (d, v) => v ?? "");

        /// <summary>Identifies the <see cref="Badge"/> dependency property.</summary>
        public static readonly DependencyProperty BadgeProperty = ViewProperty<ActionCard>(nameof(Badge), typeof(string), "", (d, e) => ((ActionCard)d).ViewChanged(), coerce: (d, v) => v ?? "");

        #endregion

        #region Constructors

        static ActionCard()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ActionCard), new FrameworkPropertyMetadata(typeof(ActionCard)));
        }

        /// <summary>
        /// Initializes a flat card without commands or hosted content.
        /// </summary>
        public ActionCard()
        {
            Actions = new CardActionCollection();
            Actions.Changed += ActionsChanged;
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs when an enabled command is invoked by pointer or keyboard.
        /// </summary>
        [Category("Action"), Description("Occurs when an enabled command is invoked.")]
        public event EventHandler<CardActionEventArgs> ActionClick;

        /// <summary>
        /// Occurs when the card header is clicked or activated with Enter or Space (after the Selectable toggle).
        /// </summary>
        [Category("Action"), Description("Occurs when the card header is activated.")]
        public event EventHandler Click;

        /// <summary>
        /// Raises Click and executes <see cref="Command"/>.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnClick(EventArgs e)
        {
            Click?.Invoke(this, e);
            if (Command is { } command && command.CanExecute(CommandParameter)) command.Execute(CommandParameter);
        }

        /// <summary>
        /// Occurs after Selected changes through user interaction or code.
        /// </summary>
        [Category("Property Changed"), Description("Occurs after Selected changes.")]
        public event EventHandler SelectedChanged;

        /// <summary>
        /// Raises ActionClick.
        /// </summary>
        /// <param name="e">Invoked command.</param>
        protected virtual void OnActionClick(CardActionEventArgs e) => ActionClick?.Invoke(this, e);

        /// <summary>
        /// Raises SelectedChanged.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnSelectedChanged(EventArgs e) => SelectedChanged?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the plain-text title. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), Localizable(true)]
        [Description("The plain-text card title.")]
        public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value ?? ""); }

        /// <summary>
        /// Gets or sets the plain-text description. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), Localizable(true)]
        [Description("The plain-text card description.")]
        public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value ?? ""); }

        /// <summary>
        /// Gets or sets the plain-text metadata line. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), Localizable(true)]
        [Description("The plain-text metadata line.")]
        public string Meta { get => (string)GetValue(MetaProperty); set => SetValue(MetaProperty, value ?? ""); }

        /// <summary>
        /// Gets or sets the icon source URL or Wisej theme image name. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue("")]
        [Description("The icon source URL or theme image name.")]
        public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value ?? ""); }

        /// <summary>
        /// Gets or sets the plain-text badge label. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), Localizable(true)]
        [Description("The plain-text badge label.")]
        public string Badge { get => (string)GetValue(BadgeProperty); set => SetValue(BadgeProperty, value ?? ""); }

        /// <summary>
        /// Gets or sets the icon's semantic color. The default is Primary.
        /// </summary>
        [Category("Appearance"), DefaultValue(ActionCardTone.Primary)]
        [Description("The semantic icon color.")]
        public ActionCardTone IconTone
        {
            get => (ActionCardTone)GetValue(IconToneProperty);
            set { ValidateEnum(value); SetValue(IconToneProperty, value); }
        }

        /// <summary>
        /// Gets or sets the badge's semantic color. The default is Neutral.
        /// </summary>
        [Category("Appearance"), DefaultValue(ActionCardTone.Neutral)]
        [Description("The semantic badge color.")]
        public ActionCardTone BadgeTone
        {
            get => (ActionCardTone)GetValue(BadgeToneProperty);
            set { ValidateEnum(value); SetValue(BadgeToneProperty, value); }
        }

        /// <summary>
        /// Gets the ordered command collection. Edits update the card automatically.
        /// </summary>
        [Category("Data"), MergableProperty(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        [Description("The ordered card commands.")]
        public CardActionCollection Actions { get; }

        /// <summary>
        /// Gets or sets whether header activation toggles Selected. The default is false.
        /// </summary>
        /// <remarks>
        /// Click is raised even when Selectable is false. Changing Selectable does not reset an existing selection.
        /// This member hides Control.Selectable, which controls browser text selection rather than card selection.
        /// </remarks>
        [Category("Behavior"), DefaultValue(false)]
        [Description("Whether header activation toggles Selected.")]
        public bool Selectable
        {
            get => (bool)GetValue(SelectableProperty);
            set { SetValue(SelectableProperty, value); }
        }

        /// <summary>
        /// Gets or sets the selected state. The default is false.
        /// </summary>
        /// <remarks>
        /// Code can set Selected regardless of Selectable. Each actual change raises SelectedChanged.
        /// </remarks>
        [Category("Behavior"), DefaultValue(false), Bindable(true)]
        [Description("Whether the card is selected.")]
        public bool Selected
        {
            get => (bool)GetValue(SelectedProperty);
            set => SetValue(SelectedProperty, value);
        }

        /// <summary>
        /// Gets or sets the themed surface elevation. The default is Flat.
        /// </summary>
        [Category("Appearance"), DefaultValue(ActionCardElevation.Flat)]
        [Description("The flat or raised card surface.")]
        public ActionCardElevation Elevation
        {
            get => (ActionCardElevation)GetValue(ElevationProperty);
            set { ValidateEnum(value); SetValue(ElevationProperty, value); }
        }

        /// <summary>
        /// Gets or sets the optional Wisej control displayed below the header.
        /// </summary>
        /// <remarks>
        /// Content must be unparented and cannot contain the card. The card owns attached content and disposes it
        /// with the card. Replacing or clearing Content detaches the old control without disposing it.
        /// Content fills the card width and retains its Height; choose a card height large enough to contain it.
        /// </remarks>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    card.Content = new TextBox { Watermark = "Deployment notes", Height = 32 };
        ///    var reusable = card.Content;
        ///    card.Content = null; // The control remains alive for reuse.
        /// ]]>
        /// </code>
        /// </example>
        [Category("Behavior"), DefaultValue(null)]
        [Description("The optional element hosted below the header.")]
        public UIElement Content
        {
            get => content;
            set
            {
                if (ReferenceEquals(content, value)) return;
                var parent = ParentOf(value);
                if (value != null && (ReferenceEquals(value, this) || IsDescendantOf(value) || (parent != null && !ReferenceEquals(parent, this))))
                    throw new ArgumentException("Content must be an available element without another parent or an ownership cycle.", nameof(value));
                if (content != null) Unhost(content);
                content = value;
                if (content != null) Host(content);
                ViewChanged();
            }
        }

        internal override double DefaultWidth => 480;

        /// <summary>
        /// Gets or sets the command executed when the card header is activated (after Click).
        /// </summary>
        [Category("Action"), DefaultValue(null), Description("The command executed when the card header is activated.")]
        public System.Windows.Input.ICommand Command
        {
            get => (System.Windows.Input.ICommand)GetValue(CommandProperty);
            set => SetValue(CommandProperty, value);
        }

        /// <summary>
        /// Gets or sets the parameter of <see cref="Command"/>.
        /// </summary>
        [Category("Action"), DefaultValue(null), Description("The parameter passed to Command.")]
        public object CommandParameter
        {
            get => GetValue(CommandParameterProperty);
            set => SetValue(CommandParameterProperty, value);
        }

        #endregion

        #region Implementation

        private UIElement content;
        private int revision;

        private void ViewChanged() { unchecked { revision++; } UpdateView(); }
        private void ActionsChanged(object sender, EventArgs e) => ViewChanged();
        private bool ShouldSerializeActions() => Actions.Count != 0;
        private static void ValidateEnum<T>(T value) where T : struct, Enum
        {
            if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), Convert.ToInt32(value), typeof(T));
        }

        // The web widget's "execute" event: the header was clicked or activated with Enter/Space.
        private void ProcessExecute()
        {
            if (!IsEnabled) return;
            if (Selectable) Selected = !Selected;
            OnClick(EventArgs.Empty);
        }

        // The web widget's "actionClick" event.
        private void ProcessActionClick(CardAction action)
        {
            if (!IsEnabled) return;
            for (int i = 0; i < Actions.Count; i++)
                if (ReferenceEquals(Actions[i], action) && Actions[i].Enabled)
                {
                    OnActionClick(new CardActionEventArgs(Actions[i], i));
                    return;
                }
        }

        #endregion


    }
}
