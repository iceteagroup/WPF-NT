// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;

namespace System.Windows.Controls.Suite;

// What automation (an agent through MCP, scripts, UI tests) can do with a workspace and read from it.
public partial class DockWorkspace : IAutomationActions, IAutomationData
{
    private sealed record Entry(AutomationActionInfo Info, Func<DockWorkspace, IReadOnlyDictionary<string, object?>, object?> Run);

    private static readonly AutomationActionParameter s_paneParameter = new("pane", typeof(string), "The pane: its name, or its title.");
    private static readonly AutomationActionParameter s_targetParameter = new("target", typeof(string), "The other pane: its name, or its title.");
    private static readonly AutomationActionParameter s_edgeParameter = new("edge", typeof(DockEdge), "Left, Top, Right or Bottom.");

    private static readonly Entry[] s_actions =
    [
        PaneAction("activate", "Shows a pane, where it was last, and gives it the focus.", (w, p) => w.Activate(p)),
        PaneAction("close", "Closes a pane as its button does (PaneClosing can cancel it).", (w, p) =>
        {
            if (!p.CanClose)
            {
                throw new InvalidOperationException("the user cannot close this pane (CanClose)");
            }

            if (!w.Close(p))
            {
                throw new InvalidOperationException("the application cancelled the closing");
            }
        }),
        PaneAction("float", "Moves a pane to a window of its own.", (w, p) => w.Float(p)),
        PaneAction("auto_hide", "Moves a pane behind a button at its edge.", (w, p) => w.AutoHide(p)),
        PaneAction("dock_back", "Docks a pane where it was docked last.", (w, p) => w.DockBack(p)),
        PaneAction("dock_as_document", "Makes a pane a tab of the document area.", (w, p) => w.DockAsDocument(p)),
        Action("dock_to_edge", "Docks a pane at an edge of the workspace.", [s_paneParameter, s_edgeParameter], (w, a) =>
        {
            DockPane pane = w.FindPane(a, "pane");
            w.DockToEdge(pane, Edge(a));
            return w.Describe(pane);
        }),
        Action("dock_beside", "Docks a pane beside another one.", [s_paneParameter, s_targetParameter, s_edgeParameter], (w, a) =>
        {
            DockPane pane = w.FindPane(a, "pane");
            w.DockBeside(pane, w.FindPane(a, "target"), Edge(a));
            return w.Describe(pane);
        }),
        Action("tab_with", "Makes a pane a tab beside another one.", [s_paneParameter, s_targetParameter], (w, a) =>
        {
            DockPane pane = w.FindPane(a, "pane");
            w.TabWith(pane, w.FindPane(a, "target"));
            return w.Describe(pane);
        }),
        Action("save_layout", "The arrangement of all panes as a text (JSON).", [], (w, _) => w.SaveLayout()),
        Action("load_layout", "Arranges the panes as a text of save_layout says.",
            [new AutomationActionParameter("layout", typeof(string), "The text.")], (w, a) =>
        {
            w.LoadLayout(RequiredText(a, "layout"));
            return null;
        }),
    ];

    private static Entry Action(string name, string description, AutomationActionParameter[] parameters, Func<DockWorkspace, IReadOnlyDictionary<string, object?>, object?> run)
        => new(new AutomationActionInfo(name, description, parameters), run);

    private static object Required(IReadOnlyDictionary<string, object?> arguments, string parameter)
        => arguments.TryGetValue(parameter, out object? value) && value is not null ? value : throw new InvalidOperationException($"the parameter '{parameter}' is missing");

    private static string RequiredText(IReadOnlyDictionary<string, object?> arguments, string parameter) => Required(arguments, parameter).ToString()!;

    private static Entry PaneAction(string name, string description, Action<DockWorkspace, DockPane> run)
        => Action(name, description, [s_paneParameter], (w, a) =>
        {
            DockPane pane = w.FindPane(a, "pane");
            run(w, pane);
            return pane.Workspace == w ? w.Describe(pane) : new Dictionary<string, object?> { ["closed"] = true };
        });

    private static DockEdge Edge(IReadOnlyDictionary<string, object?> arguments) => Required(arguments, "edge") switch
    {
        DockEdge edge => edge,
        object other when Enum.TryParse(other.ToString(), ignoreCase: true, out DockEdge edge) && Enum.IsDefined(edge) => edge,
        object other => throw new InvalidOperationException($"no edge '{other}': Left, Top, Right or Bottom"),
    };

    private DockPane FindPane(IReadOnlyDictionary<string, object?> arguments, string parameter)
    {
        string name = RequiredText(arguments, parameter);
        return Panes[name]
            ?? Panes.FirstOrDefault(p => p.Text.Equals(name, StringComparison.CurrentCultureIgnoreCase))
            ?? throw new InvalidOperationException($"no pane '{name}' ({string.Join(", ", Panes.Take(30).Select(p => p.LayoutName.Length > 0 ? p.LayoutName : p.Text))})");
    }

    private Dictionary<string, object?> Describe(DockPane pane) => new()
    {
        ["name"] = pane.LayoutName,
        ["state"] = pane.State.ToString(),
        ["place"] = PlaceOf(pane),
        ["shown"] = pane.IsShown,
    };

    /// <summary>Where a pane is, in a word.</summary>
    private string PlaceOf(DockPane pane) => pane.State switch
    {
        DockPaneState.Docked when pane.Group is { } group => group.IsDocuments ? "Documents" : (EdgeOf(group) ?? pane.Edge).ToString(),
        DockPaneState.AutoHidden => pane.Edge.ToString(),
        DockPaneState.Floating when pane.Group is { } group && WindowOf(group) is { } window => "Window " + (_windows.IndexOf(window) + 1),
        _ => string.Empty,
    };

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_actions.Select(a => a.Info);

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) 
    {
        Entry entry = Array.Find(s_actions, a => a.Info.Name == action) ?? throw new InvalidOperationException($"no action '{action}' ({string.Join(", ", s_actions.Select(a => a.Info.Name))})");
        return entry.Run(this, arguments);
    }

    AutomationDataPage IAutomationData.GetData(int offset, int limit)
    {
        List<IReadOnlyList<object?>> rows = [];
        foreach (DockPane pane in Panes.Skip(Math.Max(0, offset)).Take(Math.Max(0, limit)))
        {
            rows.Add([pane.LayoutName, pane.Text, pane.Kind.ToString(), pane.State.ToString(), PlaceOf(pane), pane.IsShown, pane.IsActive]);
        }

        return new AutomationDataPage(["Name", "Text", "Kind", "State", "Place", "Shown", "Active"], rows, Panes.Count)
        {
            Details = new Dictionary<string, object?> { ["kind"] = "DockWorkspace", ["active"] = ActivePane?.LayoutName, ["windows"] = _windows.Count },
        };
    }
}
