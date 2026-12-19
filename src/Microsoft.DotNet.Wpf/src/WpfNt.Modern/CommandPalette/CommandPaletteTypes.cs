// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Selects where command filtering takes place.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="CommandFilterMode.Client" />, <see cref="CommandFilterMode.Server" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum CommandFilterMode
    {

        /// <summary>
        /// Filters registered commands locally using all query words.
        /// </summary>
        Client,

        /// <summary>
        /// Uses results supplied synchronously by QueryChanged on the server.
        /// </summary>
        Server
    }

    /// <summary>
    /// Supplies a query and the results to display for server filtering.
    /// </summary>
    /// <remarks>
    /// Set Results during QueryChanged; asynchronous event handlers are not supported.
    /// In Client mode Results is ignored. In Server mode null uses built-in filtering of Commands;
    /// an empty sequence deliberately displays no matches. Returned objects are snapshotted after the handler.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    palette.QueryChanged += (s, e) => e.Results = FindCommands(e.Query);
    /// ]]>
    /// </code>
    /// </example>
    public class CommandQueryEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Creates query event data.
        /// </summary>
        /// <param name="query">The normalized query.</param>
        public CommandQueryEventArgs(string query) { Query = query ?? ""; }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the query entered by the user or passed to Show.
        /// </summary>
        public string Query { get; }

        /// <summary>
        /// Gets or sets results for this query, preserving application ordering within each category.
        /// </summary>
        public IEnumerable<PaletteCommand> Results { get; set; }

        #endregion

    }

    /// <summary>
    /// Identifies the executed command and the query that selected it.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    palette.CommandExecuted += (s, e) => OpenRecord(e.Command.Tag);
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="EventArgs" />.
    /// </para>
    /// <para>
    /// Use <see cref="Command" />, <see cref="Query" /> to access the event data.
    /// </para>
    /// </remarks>
    public class CommandEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Creates command execution data.
        /// </summary>
        /// <param name="command">The executed command.</param>
        /// <param name="query">The active query.</param>
        public CommandEventArgs(PaletteCommand command, string query)
        {
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Query = query ?? "";
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the original server-side command, including its Tag.
        /// </summary>
        public PaletteCommand Command { get; }

        /// <summary>
        /// Gets the query used for execution.
        /// </summary>
        public string Query { get; }

        #endregion

    }
}
