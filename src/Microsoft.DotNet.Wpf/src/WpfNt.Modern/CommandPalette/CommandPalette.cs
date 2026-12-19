// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Globalization;
using System.Linq;

namespace System.Windows.Controls
{

    /// <summary>
    /// Provides a searchable command popup without occupying space on a page.
    /// </summary>
    /// <remarks>
    /// The component registers its shortcut while alive; dispose it with the owning page or container.
    /// QueryChanged supplies synchronous server results. Selection closes the popup before CommandExecuted.
    /// Registered commands and recent history are scoped to this component and this session.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var palette = new CommandPalette(components);
    ///    palette.Commands.Add(new PaletteCommand { Text = "Open orders", Category = "Navigation", Tag = "orders" });
    ///    palette.CommandExecuted += (s, e) => NavigateTo((string)e.Command.Tag);
    ///    palette.Show();
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Commands)), DefaultEvent(nameof(CommandExecuted))]
    [Description("Searchable command popup with keyboard navigation.")]
    [System.Windows.Markup.ContentProperty(nameof(Commands))]
    [Category("Modern")]
    public partial class CommandPalette : Component
    {

        #region Constructors

        /// <summary>
        /// Creates a palette with Ctrl+K and local filtering.
        /// </summary>
        public CommandPalette() { commands.Changed += CommandsChanged; InitializeView(); }

        /// <summary>
        /// Creates a palette owned by a component container.
        /// </summary>
        /// <param name="container">The lifetime owner.</param>
        public CommandPalette(IContainer container) : this()
        {
            ArgumentNullException.ThrowIfNull(container, nameof(container));
            container.Add(this);
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs once when a closed palette is shown.
        /// </summary>
        [Category("Action"), Description("Raised when the palette opens.")]
        public event EventHandler Opened;

        /// <summary>
        /// Occurs once when the palette closes, before any execution event.
        /// </summary>
        [Category("Action"), Description("Raised when the palette closes, before execution.")]
        public event EventHandler Closed;

        /// <summary>
        /// Occurs on Show and accepted query changes. Set Results for server filtering.
        /// </summary>
        /// <remarks>
        /// Populate Results synchronously. Queries below MinQueryLength do not raise this event.
        /// Null Results uses the registered commands; an empty sequence displays no matches.
        /// </remarks>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    palette.FilterMode = CommandFilterMode.Server;
        ///    palette.QueryChanged += (s, e) => e.Results = SearchRecords(e.Query);
        /// ]]>
        /// </code>
        /// </example>
        [Category("Property Changed"), Description("Supplies the query; assign Results synchronously for server filtering.")]
        public event EventHandler<CommandQueryEventArgs> QueryChanged;

        /// <summary>
        /// Occurs after an enabled result is activated and the popup is closed.
        /// </summary>
        [Category("Action"), Description("Raised with the original command after the popup closes.")]
        public event EventHandler<CommandEventArgs> CommandExecuted;

        /// <summary>
        /// Raises Opened, including derived overrides without subscribers.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnOpened(EventArgs e) => Opened?.Invoke(this, e);

        /// <summary>
        /// Raises Closed.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnClosed(EventArgs e) => Closed?.Invoke(this, e);

        /// <summary>
        /// Raises QueryChanged.
        /// </summary>
        /// <param name="e">Query and optional results.</param>
        protected virtual void OnQueryChanged(CommandQueryEventArgs e) => QueryChanged?.Invoke(this, e);

        /// <summary>
        /// Raises CommandExecuted.
        /// </summary>
        /// <param name="e">Executed command.</param>
        protected virtual void OnCommandExecuted(CommandEventArgs e) => CommandExecuted?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets the observable commands available to local filtering and the default server filter.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), MergableProperty(false)]
        [Category("Data"), Description("Registered searchable commands.")]
        public CommandCollection Commands => commands;

        /// <summary>
        /// Gets or sets the global opening shortcut. None unregisters it; Show remains available.
        /// </summary>
        [Category("Behavior"), Description("Global shortcut that opens the palette (Ctrl+K by default); null disables it.")]
        [TypeConverter(typeof(KeyGestureConverter))]
        public KeyGesture Shortcut
        {
            get => shortcut;
            set { if (shortcut == value) return; shortcut = value; UpdateView(); }
        }

        /// <summary>
        /// Gets or sets the prompt displayed in the empty search field.
        /// </summary>
        /// <remarks>
        /// Null uses the built-in text for the current UI culture. An empty string suppresses the text.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides PlaceholderText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string PlaceholderText { get => placeholder; set { if (placeholder == value) return; placeholder = value; UpdateView(); } }

        /// <summary>
        /// Gets or sets whether recent executions appear first for an empty query.
        /// </summary>
        [DefaultValue(true), Category("Behavior"), Description("Shows recent commands first for an empty query.")]
        public bool ShowRecent { get => showRecent; set { if (showRecent == value) return; showRecent = value; Changed(); } }

        /// <summary>
        /// Gets or sets the maximum retained recent executions, from zero to one hundred.
        /// </summary>
        [DefaultValue(5), Category("Behavior"), Description("Maximum retained recent commands, from 0 to 100.")]
        public int MaxRecent
        {
            get => maxRecent;
            set { if (value < 0 || value > 100) throw new ArgumentOutOfRangeException(nameof(value)); if (maxRecent == value) return; maxRecent = value; TrimRecent(); Changed(); }
        }

        /// <summary>
        /// Gets or sets whether filtering uses the browser or QueryChanged results on the server.
        /// </summary>
        [DefaultValue(CommandFilterMode.Client), Category("Behavior"), Description("Filters locally or uses server QueryChanged results.")]
        public CommandFilterMode FilterMode
        {
            get => filterMode;
            set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(CommandFilterMode)); if (filterMode == value) return; filterMode = value; RefreshQuery(); }
        }

        /// <summary>
        /// Gets or sets the minimum trimmed query length, from zero to 1024. Shorter queries display a prompt.
        /// </summary>
        [DefaultValue(0), Category("Behavior"), Description("Minimum query length before searching.")]
        public int MinQueryLength
        {
            get => minQueryLength;
            set { if (value < 0 || value > 1024) throw new ArgumentOutOfRangeException(nameof(value)); if (minQueryLength == value) return; minQueryLength = value; RefreshQuery(); }
        }

        /// <summary>
        /// Gets or sets the desired popup width in pixels, from 240 to 1600. The browser viewport caps the actual width.
        /// </summary>
        [DefaultValue(560), Category("Appearance"), Description("Desired popup width in pixels, limited by the viewport.")]
        public int Width
        {
            get => width;
            set { if (value < 240 || value > 1600) throw new ArgumentOutOfRangeException(nameof(value)); if (width == value) return; width = value; UpdateView(); }
        }

        /// <summary>
        /// Gets or sets whether opening and execution are enabled. Disabling closes an open palette.
        /// </summary>
        [DefaultValue(true), Category("Behavior"), Description("Enables opening and execution; disabling closes the popup.")]
        public bool Enabled { get => enabled; set { if (enabled == value) return; enabled = value; if (!value) Hide(); UpdateView(); } }

        /// <summary>
        /// Gets whether the palette is currently open.
        /// </summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsOpen => isOpen;

        /// <summary>
        /// Gets or sets the localized override for the "Recent" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Recent”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string RecentText
        {
            get => recentText;
            set
            {
                if (recentText == value) return;
                recentText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Commands" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Commands”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string CommandsText
        {
            get => commandsText;
            set
            {
                if (commandsText == value) return;
                commandsText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Searching…" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Searching…”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string SearchingText
        {
            get => searchingText;
            set
            {
                if (searchingText == value) return;
                searchingText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Type at least {0} character" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// {0} is the minimum character count. Used for the CLDR one category of the current UI culture. Literal braces can be written as <c>{{</c> and <c>}}</c>.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Type at least {0} character”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string MinimumCharacterText
        {
            get => minimumCharacterText;
            set
            {
                if (minimumCharacterText == value) return;
                minimumCharacterText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Type at least {0} characters" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// {0} is the minimum character count. Used for the CLDR other category of the current UI culture. Literal braces can be written as <c>{{</c> and <c>}}</c>.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Type at least {0} characters”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string MinimumCharactersText
        {
            get => minimumCharactersText;
            set
            {
                if (minimumCharactersText == value) return;
                minimumCharactersText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "No matching commands" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “No matching commands”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string NoMatchingCommandsText
        {
            get => noMatchingCommandsText;
            set
            {
                if (noMatchingCommandsText == value) return;
                noMatchingCommandsText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "↑↓ navigate     Enter run     Tab category     Esc close" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “↑↓ navigate     Enter run     Tab category     Esc close”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string KeyboardHelpText
        {
            get => keyboardHelpText;
            set
            {
                if (keyboardHelpText == value) return;
                keyboardHelpText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Command palette" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Command palette”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string PaletteAccessibleText
        {
            get => paletteAccessibleText;
            set
            {
                if (paletteAccessibleText == value) return;
                paletteAccessibleText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Search commands" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Search commands”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string SearchAccessibleText
        {
            get => searchAccessibleText;
            set
            {
                if (searchAccessibleText == value) return;
                searchAccessibleText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Close command palette" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Close command palette”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string CloseAccessibleText
        {
            get => closeAccessibleText;
            set
            {
                if (closeAccessibleText == value) return;
                closeAccessibleText = value;
                UpdateView();
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "ESC" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “ESC”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string EscapeText
        {
            get => escapeText;
            set
            {
                if (escapeText == value) return;
                escapeText = value;
                UpdateView();
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Opens the palette with an empty query.
        /// </summary>
        public void Show() => Show("");

        /// <summary>
        /// Opens or refreshes the palette with a query. Null becomes empty; queries are limited to 1024 characters.
        /// </summary>
        /// <param name="query">Initial search text.</param>
        /// <remarks>
        /// Calling Show while open replaces the query without raising Opened again.
        /// A fresh search epoch invalidates responses and execution requests from earlier openings.
        /// </remarks>
        public void Show(string query)
        {
            if (IsDisposed || !Enabled) return;
            query = Normalize(query);
            bool opening = !isOpen;
            isOpen = true;
            this.query = query;
            epoch++;
            request = 0;
            int current = epoch;
            Changed();
            if (opening) OnOpened(EventArgs.Empty);
            if (isOpen && !IsDisposed && current == epoch) RefreshQuery();
        }

        /// <summary>
        /// Closes the popup and raises Closed once; hiding an already closed palette has no effect.
        /// </summary>
        public void Hide()
        {
            if (!isOpen || IsDisposed) return;
            isOpen = false;
            UpdateView();
            OnClosed(EventArgs.Empty);
        }

        /// <summary>
        /// Releases commands, recent records, and the client popup and shortcut.
        /// </summary>
        /// <param name="disposing">Whether managed resources are being released.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing) { ReleaseView(); commands.Changed -= CommandsChanged; commands.Clear(); results.Clear(); recent.Clear(); registeredRecent.Clear(); isOpen = false; }
            base.Dispose(disposing);
        }

        #endregion

        #region Implementation

        private string recentText;
        private string commandsText;
        private string searchingText;
        private string minimumCharacterText;
        private string minimumCharactersText;
        private string noMatchingCommandsText;
        private string keyboardHelpText;
        private string paletteAccessibleText;
        private string searchAccessibleText;
        private string closeAccessibleText;
        private string escapeText;

        private readonly CommandCollection commands = new CommandCollection();
        private readonly List<PaletteCommand> recent = new List<PaletteCommand>();
        private readonly HashSet<PaletteCommand> registeredRecent = new HashSet<PaletteCommand>();
        private List<PaletteCommand> results = new List<PaletteCommand>();
        private KeyGesture shortcut = new KeyGesture(Key.K, ModifierKeys.Control);
        private string placeholder = null, query = "";
        private bool enabled = true, showRecent = true, isOpen, refreshing;
        private int maxRecent = 5, minQueryLength, width = 560, epoch, revision, request;
        private CommandFilterMode filterMode;

        private static string Normalize(string text)
        {
            text ??= "";
            if (text.Length > 1024) throw new ArgumentOutOfRangeException(nameof(text), "Queries may contain at most 1024 characters.");
            return text;
        }
        private static bool Matches(PaletteCommand command, string text)
        {
            string haystack = string.Join(" ", command.Text, command.Description, command.Category, command.Keywords).ToLowerInvariant();
            return text.ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).All(haystack.Contains);
        }
        private void Changed() { revision++; UpdateView(); }
        private void TrimRecent()
        {
            if (recent.Count > maxRecent) recent.RemoveRange(maxRecent, recent.Count - maxRecent);
            registeredRecent.RemoveWhere(item => !recent.Contains(item));
        }
        private void CommandsChanged(object sender, EventArgs e)
        {
            recent.RemoveAll(item => registeredRecent.Contains(item) && !commands.Contains(item));
            TrimRecent();
            // A query handler may populate Commands; the outer refresh will snapshot the final collection.
            if (!refreshing) RefreshQuery(); else Changed();
        }
        private void RefreshQuery()
        {
            if (refreshing || IsDisposed) return;
            int currentEpoch = epoch;
            string currentQuery = query;
            refreshing = true;
            try
            {
                var args = new CommandQueryEventArgs(currentQuery);
                if (isOpen && currentQuery.Trim().Length >= minQueryLength) OnQueryChanged(args);
                if (IsDisposed || currentEpoch != epoch) return;
                results = currentQuery.Trim().Length < minQueryLength ? new List<PaletteCommand>() :
                    (filterMode == CommandFilterMode.Server && args.Results != null ? args.Results : commands.Where(item => Matches(item, currentQuery)))
                    .Where(item => item != null).Distinct().ToList();
                Changed();
            }
            finally
            {
                refreshing = false;
                // A handler may replace this opening with Show(newQuery). Finish the newer search.
                if (!IsDisposed && isOpen && currentEpoch != epoch) RefreshQuery();
            }
        }
        // The web widget's "open" event (the Shortcut was pressed).
        private void ProcessOpen() { if (!isOpen) Show(); }
        // The web widget's "close" event (Escape, the close button or a click outside).
        private void ProcessClose() { if (!IsDisposed && Enabled && isOpen) Hide(); }
        // The web widget's "query" event: the search text changed.
        private void ProcessQuery(string text)
        {
            if (IsDisposed || !Enabled || !isOpen || text == null || text.Length > 1024) return;
            request++;
            query = text;
            if (FilterMode == CommandFilterMode.Server) RefreshQuery();
            else
            {
                if (text.Trim().Length >= minQueryLength) OnQueryChanged(new CommandQueryEventArgs(text));
                UpdateView();
            }
        }
        // The web widget's "execute" event: a result row was chosen.
        private void ProcessExecute(PaletteCommand item, string text)
        {
            if (IsDisposed || !Enabled || !isOpen || item == null || text == null || text.Length > 1024 || text.Trim().Length < minQueryLength) return;
            if (FilterMode == CommandFilterMode.Server && text != query) return;
            var available = FilterMode == CommandFilterMode.Client ? commands.AsEnumerable() : results.AsEnumerable();
            if (ShowRecent && text.Length == 0) available = available.Concat(recent.Where(item => FilterMode == CommandFilterMode.Server || commands.Contains(item)));
            var command = available.FirstOrDefault(candidate => ReferenceEquals(candidate, item) && candidate.Enabled && (FilterMode == CommandFilterMode.Server || Matches(candidate, text)));
            if (command == null) return;
            recent.Remove(command);
            recent.Insert(0, command);
            if (commands.Contains(command)) registeredRecent.Add(command);
            TrimRecent();
            Hide();
            if (!IsDisposed)
            {
                OnCommandExecuted(new CommandEventArgs(command, text));
                if (command.Command is { } action && action.CanExecute(command.CommandParameter)) action.Execute(command.CommandParameter);
            }
        }

        #endregion


    }
}
