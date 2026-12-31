// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace System.Windows.Controls.Suite;

// What a screen reader and an agent see: a combo box with its tokens and buttons, and the items of its list.
public partial class LookupBox : IAutomationActions, IAutomationData
{
    /// <inheritdoc/>
    protected override AutomationPeer? OnCreateAutomationPeer() => new LookupBoxAutomationPeer(this);

    private void Announce(string text)
        => (UIElementAutomationPeer.FromElement(this) ?? (AutomationPeer.ListenerExists(AutomationEvents.Notification) ? UIElementAutomationPeer.CreatePeerForElement(this) : null))
            ?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, text, "LookupBox");

    private void NotifyValue(string before, string text)
    {
        if (UIElementAutomationPeer.FromElement(this) is { } peer && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged))
        {
            peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, before, text);
        }
    }

    private void NotifyExpanded(bool open)
    {
        if (UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.InvalidatePeer();
            if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged))
            {
                peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                    open ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded, open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
            }
        }
    }

    // ---- Automation (an agent through MCP, scripts, UI tests) ----

    private sealed record AgentAction(AutomationActionInfo Info, Func<LookupBox, IReadOnlyDictionary<string, object?>, object?> Run);

    private static readonly AutomationActionParameter s_item = new("item", typeof(string), "The item: its text, or its value.");

    private static readonly AgentAction[] s_actions =
    [
        Action("select", "Selects an item, and with several those that are selected stay.", [s_item], (b, a) =>
        {
            object item = b.FindForAgent(a);
            if (!b.IsSelected(item))
            {
                if (b.SelectionMode == LookupSelectionMode.Multiple && b.MaxSelectionCount > 0 && b._entries.Count >= b.MaxSelectionCount)
                {
                    throw new InvalidOperationException($"no more than {b.MaxSelectionCount} items can be selected");
                }

                b.Take(item);
            }

            return b.Describe();
        }),
        Action("unselect", "Takes an item away.", [s_item], (b, a) =>
        {
            object key = b.KeyOfItem(b.FindForAgent(a));
            b.RemoveAt(b._entries.FindIndex(e => b.KeyOf(e).Equals(key)));
            return b.Describe();
        }),
        Action("clear", "Selects nothing.", [], (b, _) =>
        {
            b.CheckWritable();
            b.ClearByUser();
            return b.Describe();
        }),
        Action("search", "Writes a text and opens the list with what was found; read the data for the items.", [new AutomationActionParameter("text", typeof(string), "The text.")], (b, a) =>
        {
            b.CheckWritable();
            if (!b.CanWrite)
            {
                throw new InvalidOperationException("nobody can write in this field (SearchMode): use select");
            }

            b._box.Focus();
            b._box.Text = TextFor(a, "text");
            return new Dictionary<string, object?> { ["found"] = b._grid.ActualSource.Rows.Count };
        }),
        Action("expand", "Opens the list.", [], (b, _) =>
        {
            b.CheckWritable();
            b.SetOpen(true);
            return null;
        }),
        Action("collapse", "Closes the list.", [], (b, _) =>
        {
            b.SetOpen(false);
            return null;
        }),
    ];

    private static AgentAction Action(string name, string description, AutomationActionParameter[] parameters, Func<LookupBox, IReadOnlyDictionary<string, object?>, object?> run)
        => new(new AutomationActionInfo(name, description, parameters), run);

    private static string TextFor(IReadOnlyDictionary<string, object?> arguments, string parameter)
        => arguments.TryGetValue(parameter, out object? value) && value is not null ? value.ToString()! : throw new InvalidOperationException($"the parameter '{parameter}' is missing");

    private void CheckWritable()
    {
        if (IsReadOnly || !IsEnabled)
        {
            throw new InvalidOperationException("the field can't be changed (IsReadOnly, IsEnabled)");
        }
    }

    private object FindForAgent(IReadOnlyDictionary<string, object?> arguments)
    {
        CheckWritable();
        string text = TextFor(arguments, "item");
        return FindByText(text) ?? throw new InvalidOperationException($"no item '{text}' that can be taken");
    }

    private Dictionary<string, object?> Describe() => new() { ["text"] = Text, ["selected"] = _entries.Count };

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_actions.Select(a => a.Info);

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments)
    {
        AgentAction found = Array.Find(s_actions, a => a.Info.Name == action) ?? throw new InvalidOperationException($"no action '{action}' ({string.Join(", ", s_actions.Select(a => a.Info.Name))})");
        return found.Run(this, arguments);
    }

    AutomationDataPage IAutomationData.GetData(int offset, int limit)
    {
        List<TreeDataGridColumn> columns = Columns.Count == 0 ? [] : _grid.VisibleColumns.FindAll(c => c.Definition.Kind is TreeDataGridColumnKind.Text or TreeDataGridColumnKind.CheckBox);
        List<IReadOnlyList<object?>> rows = [];
        IReadOnlyList<TreeDataGridRow> shown = _grid.ActualSource.Rows;
        for (int i = Math.Max(0, offset); i < shown.Count && rows.Count < limit; i++)
        {
            object item = shown[i].Item;
            object? value = _value?.GetValue(item);
            rows.Add([TextOf(item), value is null or string or IConvertible ? value : value.ToString(), IsSelected(item), .. columns.Select(c => (object?)c.Definition.GetItemText(item))]);
        }

        return new AutomationDataPage(["Text", "Value", "Selected", .. columns.Select(c => c.Definition.HeaderText)], rows, shown.Count)
        {
            Details = new Dictionary<string, object?>
            {
                ["kind"] = "LookupBox",
                ["mode"] = SelectionMode.ToString(),
                ["text"] = Text,
                ["selected"] = _entries.Count,
                ["open"] = _open,
            },
        };
    }
}

/// <summary>Exposes a <see cref="LookupBox"/> to UI automation: as a combo box, with its tokens and, while it is open, its list.</summary>
public class LookupBoxAutomationPeer(LookupBox owner) : FrameworkElementAutomationPeer(owner), IValueProvider, IExpandCollapseProvider
{
    private LookupBox Box => (LookupBox)Owner;

    /// <inheritdoc/>
    protected override string GetClassNameCore() => nameof(LookupBox);

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface)
        => patternInterface is PatternInterface.Value or PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);

    /// <inheritdoc/>
    protected override List<AutomationPeer> GetChildrenCore()
    {
        List<AutomationPeer> children = [];
        Add(Box.Editor);
        foreach (LookupPart part in Box.ShownParts.OrderBy(p => p.Kind == LookupPartKind.Token ? p.Index : int.MaxValue))
        {
            Add(part);
        }

        if (Box is { IsDropDownOpen: true, DropDown: { } list })
        {
            Add(Box.List);
            foreach (LookupPart part in list.ShownParts)
            {
                Add(part);
            }
        }

        return children;

        void Add(UIElement element)
        {
            if (CreatePeerForElement(element) is { } peer)
            {
                children.Add(peer);
            }
        }
    }

    /// <inheritdoc/>
    protected override void SetFocusCore() => Box.Focus();

    bool IValueProvider.IsReadOnly => Box.IsReadOnly || !Box.IsEnabled;

    string IValueProvider.Value => Box.Text;

    void IValueProvider.SetValue(string value)
    {
        if (Box.IsReadOnly || !Box.IsEnabled)
        {
            throw new ElementNotEnabledException();
        }

        Box.Text = value;
    }

    ExpandCollapseState IExpandCollapseProvider.ExpandCollapseState => Box.IsDropDownOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    void IExpandCollapseProvider.Expand() => Box.SetCurrentValue(LookupBox.IsDropDownOpenProperty, true);

    void IExpandCollapseProvider.Collapse() => Box.SetCurrentValue(LookupBox.IsDropDownOpenProperty, false);
}
