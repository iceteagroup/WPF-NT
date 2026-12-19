// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Semantic colors for card icons and badges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="ActionCardTone.Neutral" />, <see cref="ActionCardTone.Primary" />, <see cref="ActionCardTone.Success" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum ActionCardTone
    {

        /// <summary>
        /// Muted neutral color.
        /// </summary>
        Neutral,

        /// <summary>
        /// Primary accent color.
        /// </summary>
        Primary,

        /// <summary>
        /// Positive status color.
        /// </summary>
        Success,

        /// <summary>
        /// Attention status color.
        /// </summary>
        Warning,

        /// <summary>
        /// Error status color.
        /// </summary>
        Danger
    }

    /// <summary>
    /// Card surface treatments supplied by the active theme.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="ActionCardElevation.Flat" />, <see cref="ActionCardElevation.Raised" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum ActionCardElevation
    {

        /// <summary>
        /// Bordered surface without elevation.
        /// </summary>
        Flat,

        /// <summary>
        /// Bordered surface with a subtle shadow.
        /// </summary>
        Raised
    }

    /// <summary>
    /// Identifies the server-owned command that was invoked.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    card.ActionClick += (sender, e) => MessageBox.Show(e.Action.Name + " at " + e.Index);
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="EventArgs" />.
    /// </para>
    /// <para>
    /// Use <see cref="Action" />, <see cref="Index" /> to access the event data.
    /// </para>
    /// </remarks>
    public class CardActionEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Initializes command event data.
        /// </summary>
        /// <param name="action">Invoked command.</param>
        /// <param name="index">Zero-based current command index.</param>
        public CardActionEventArgs(CardAction action, int index)
        {
            Action = action ?? throw new ArgumentNullException(nameof(action));
            Index = index;
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the invoked command.
        /// </summary>
        public CardAction Action { get; }

        /// <summary>
        /// Gets its zero-based index at invocation.
        /// </summary>
        public int Index { get; }

        #endregion

    }

    /// <summary>
    /// Supplies a materialized list card and its source record.
    /// </summary>
    /// <remarks>
    /// Cards are transient and are disposed when they leave the virtual window. Store persistent state in DataItem.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    list.CardCreated += (sender, e) =>
    ///    {
    ///        e.Card.Actions.Add(new CardAction { Name = "open", Text = "Open" });
    ///        e.Card.ActionClick += (s, a) => MessageBox.Show(e.DataItem.ToString());
    ///    };
    /// ]]>
    /// </code>
    /// </example>
    public class ActionCardListItemEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Initializes a list card event.
        /// </summary>
        /// <param name="card">Materialized card.</param>
        /// <param name="index">Zero-based source index.</param>
        /// <param name="dataItem">Original source record retained on the server.</param>
        public ActionCardListItemEventArgs(ActionCard card, int index, object dataItem)
        {
            Card = card ?? throw new ArgumentNullException(nameof(card));
            Index = index;
            DataItem = dataItem;
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the transient card.
        /// </summary>
        public ActionCard Card { get; }

        /// <summary>
        /// Gets the source index.
        /// </summary>
        public int Index { get; }

        /// <summary>
        /// Gets the original source record.
        /// </summary>
        public object DataItem { get; }

        #endregion

    }
}
