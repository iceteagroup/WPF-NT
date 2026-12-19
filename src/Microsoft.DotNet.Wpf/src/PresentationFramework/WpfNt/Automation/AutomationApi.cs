// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;

namespace System.Windows.Automation
{
    /// <summary>
    /// WPF NT: publishes a public method of an element or window as an action that automation can list and run: an AI
    /// agent through MCP (<c>actions</c>, <c>invoke</c>; docs/MCP.md), scripts and UI tests. The method's parameters are
    /// the action's arguments; its return value is the action's result.
    /// </summary>
    /// <example>
    /// <code>
    /// [AutomationAction("Marks the order as shipped and notifies the customer.")]
    /// public void ShipOrder(int orderNumber, string shipper) { ... }
    /// </code>
    /// </example>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class AutomationActionAttribute : Attribute
    {
        /// <summary>Publishes the method, with a description of what it does.</summary>
        public AutomationActionAttribute(string description) => Description = description ?? string.Empty;

        /// <summary>What the action does, for whoever chooses it (a person or an agent).</summary>
        public string Description { get; }

        /// <summary>The name of the action (default: the method's name).</summary>
        public string? Name { get; set; }
    }

    /// <summary>
    /// WPF NT: publishes a public property of an element or window that returns a list (an
    /// <see cref="System.Collections.IEnumerable"/>) as data that automation can read: an AI agent through MCP
    /// (<c>data</c>; docs/MCP.md), scripts and UI tests. The rows are the items, the columns their public properties. For
    /// data an element draws itself (cards, a chart) that is in no standard control.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public sealed class AutomationDataAttribute : Attribute
    {
        /// <summary>Publishes the property, with a description of what its rows are.</summary>
        public AutomationDataAttribute(string description) => Description = description ?? string.Empty;

        /// <summary>What the rows are.</summary>
        public string Description { get; }

        /// <summary>The name the data is asked for by (default: the property's name).</summary>
        public string? Name { get; set; }
    }

    /// <summary>
    /// WPF NT: an element whose automation actions are known only at run time (commands from a configuration, plugins,
    /// actions that depend on the state); fixed actions are simpler to publish with <see cref="AutomationActionAttribute"/>.
    /// WPF NT's data controls implement it (DataGrid, ListBox, ListView, ComboBox, TreeView, TabControl, any ItemsControl,
    /// TextBox, PasswordBox). Used by MCP (<c>actions</c>, <c>invoke</c>; docs/MCP.md), scripts and UI tests.
    /// </summary>
    public interface IAutomationActions
    {
        /// <summary>The actions the element offers now.</summary>
        IEnumerable<AutomationActionInfo> GetActions();

        /// <summary>
        /// Runs an action. <paramref name="arguments"/> holds the arguments by name, already converted to the types the
        /// action declared; the value returned is the action's result (or <see langword="null"/>).
        /// </summary>
        object? Invoke(string action, IReadOnlyDictionary<string, object?> arguments);
    }

    /// <summary>WPF NT: an action of <see cref="IAutomationActions"/>.</summary>
    /// <param name="Name">The name the action is invoked by.</param>
    /// <param name="Description">What it does.</param>
    /// <param name="Parameters">Its arguments.</param>
    public sealed record AutomationActionInfo(string Name, string Description, IReadOnlyList<AutomationActionParameter> Parameters)
    {
        /// <summary>An action without arguments.</summary>
        public AutomationActionInfo(string name, string description)
            : this(name, description, Array.Empty<AutomationActionParameter>())
        {
        }
    }

    /// <summary>WPF NT: an argument of an <see cref="AutomationActionInfo"/>.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Type">Its type: the value given is converted to it (numbers, booleans, enums, text through the type's TypeConverter).</param>
    /// <param name="Description">What it is.</param>
    /// <param name="Required">Whether it must be given.</param>
    public sealed record AutomationActionParameter(string Name, Type Type, string? Description = null, bool Required = true);

    /// <summary>
    /// WPF NT: an element that gives automation what it shows as rows and columns, a page at a time: an AI agent through
    /// MCP (<c>data</c>; docs/MCP.md), scripts and UI tests. WPF NT's data controls implement it; an application implements
    /// it for what it draws itself, or publishes a list property with <see cref="AutomationDataAttribute"/>.
    /// </summary>
    public interface IAutomationData
    {
        /// <summary>The rows from <paramref name="offset"/>, at most <paramref name="limit"/> of them.</summary>
        AutomationDataPage GetData(int offset, int limit);

        /// <summary>
        /// The rows from <paramref name="offset"/>, at most <paramref name="limit"/> of them, with <paramref name="options"/>
        /// (the columns asked for, the underlying values). By default the options are ignored.
        /// </summary>
        AutomationDataPage GetData(int offset, int limit, AutomationDataOptions options) => GetData(offset, limit);
    }

    /// <summary>WPF NT: what <see cref="IAutomationData.GetData(int, int, AutomationDataOptions)"/> is asked for.</summary>
    /// <param name="Columns">Only these columns (by name, header text or index); <see langword="null"/>: those shown.</param>
    /// <param name="UnderlyingValues">Also the values behind the displayed texts (<see cref="AutomationDataPage.Values"/>).</param>
    public sealed record AutomationDataOptions(IReadOnlyList<string>? Columns = null, bool UnderlyingValues = false);

    /// <summary>WPF NT: a page of <see cref="IAutomationData"/>.</summary>
    /// <param name="Columns">The names of the columns.</param>
    /// <param name="Rows">The rows of the page: one value per column, as the user sees it (text) or as it is (numbers, booleans).</param>
    /// <param name="Count">How many rows there are in all.</param>
    public sealed record AutomationDataPage(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, int Count)
    {
        /// <summary>The values behind <see cref="Rows"/>, when asked for (<see cref="AutomationDataOptions.UnderlyingValues"/>).</summary>
        public IReadOnlyList<IReadOnlyList<object?>>? Values { get; init; }

        /// <summary>
        /// More about the data, by name: the kind of control ("kind"), a description of each column ("columns"), the
        /// current item or cell, the selection...
        /// </summary>
        public IReadOnlyDictionary<string, object?>? Details { get; init; }
    }
}
