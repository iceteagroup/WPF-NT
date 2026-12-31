// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Json;

namespace System.Windows.Controls.Suite;

// The layout as a JSON text:
//   { "version": 1, "active": "log",
//     "main": { "split": "horizontal", "size": 900, "nodes": [
//        { "size": 240, "panes": ["files"], "absent": { "log": 1 }, "selected": "files" },
//        { "size": 655, "documents": true, "permanent": true, "panes": ["a", "b"], "selected": "b" } ] },
//     "windows": [ { "bounds": [100, 100, 300, 400], "root": { "size": 200, "panes": ["search"] } } ],
//     "panes": { "log": { "state": "AutoHidden", "edge": "Bottom", "size": [240, 180] } } }
// "absent": panes that are elsewhere now and go back to this group. It is read completely before anything changes.
public partial class DockWorkspace
{
    private const int LayoutVersion = 1;
    private const int MaximumDepth = 60;

    /// <summary>
    ///  The arrangement of the panes as a text (JSON), for <see cref="LoadLayout(string)"/>. Panes are written by their
    ///  <see cref="DockPane.LayoutName"/>; those without one are left out. The contents are not saved.
    /// </summary>
    /// <exception cref="InvalidOperationException">Two panes have the same name.</exception>
    public string SaveLayout()
    {
        HashSet<string> names = [];
        foreach (DockPane pane in Panes)
        {
            if (pane.LayoutName.Length > 0 && !names.Add(pane.LayoutName))
            {
                throw new InvalidOperationException($"Two panes have the name '{pane.LayoutName}': a layout needs a different name for each.");
            }
        }

        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter json = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", LayoutVersion);
            if (LastShown is { LayoutName.Length: > 0 } active)
            {
                json.WriteString("active", active.LayoutName);
            }

            json.WritePropertyName("main");
            Write(json, _surface.Root!);
            json.WriteStartArray("windows");
            foreach (DockFloatingWindow window in _windows)
            {
                if (window.Panes.Any(p => p.LayoutName.Length > 0))
                {
                    json.WriteStartObject();
                    Rect b = window.Bounds;
                    WriteNumbers(json, "bounds", b.X, b.Y, b.Width, b.Height);
                    if (window.Maximized)
                    {
                        json.WriteBoolean("maximized", true);
                    }

                    json.WritePropertyName("root");
                    Write(json, window.Surface.Root!);
                    json.WriteEndObject();
                }
            }

            json.WriteEndArray();
            json.WriteStartObject("panes");
            foreach (DockPane pane in Panes.Where(p => p.LayoutName.Length > 0 && p.State != DockPaneState.AutoHidden).Concat(_autoHidden.Where(p => p.LayoutName.Length > 0)))
            {
                json.WriteStartObject(pane.LayoutName);
                json.WriteString("state", pane.State.ToString());
                if (pane.State == DockPaneState.Hidden && pane.StateBeforeHidden != DockPaneState.Docked)
                {
                    json.WriteString("before", pane.StateBeforeHidden.ToString());
                }

                json.WriteString("edge", pane.Edge.ToString());
                WriteNumbers(json, "size", pane.PaneSize.Width, pane.PaneSize.Height);
                if (pane.FloatingBounds is { IsEmpty: false } f)
                {
                    WriteNumbers(json, "floating", f.X, f.Y, f.Width, f.Height);
                }

                json.WriteEndObject();
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Saves the arrangement to a file.</summary>
    public void SaveLayoutFile(string path) => File.WriteAllText(path, SaveLayout());

    /// <summary>Loads the arrangement from a file.</summary>
    public void LoadLayoutFile(string path) => LoadLayout(File.ReadAllText(path));

    /// <summary>
    /// The pane a layout starts with: the one used last that it shows, else a document, else any. One that slid out is
    /// behind its button again after loading, so it cannot be the one.
    /// </summary>
    private DockPane? LastShown => _recent.Find(IsInLayout)
        ?? (ActiveDocument is { } document && IsInLayout(document) ? document : Panes.FirstOrDefault(IsInLayout));

    private static bool IsInLayout(DockPane pane) => pane is { State: DockPaneState.Docked or DockPaneState.Floating, IsShown: true };

    private static void WriteNumbers(Utf8JsonWriter json, string name, params ReadOnlySpan<double> values)
    {
        json.WriteStartArray(name);
        foreach (double value in values)
        {
            json.WriteNumberValue((int)Math.Round(Math.Clamp(value, -1_000_000, 1_000_000)));
        }

        json.WriteEndArray();
    }

    private static void Write(Utf8JsonWriter json, DockNode node)
    {
        json.WriteStartObject();
        if (node is DockSplitNode split)
        {
            json.WriteString("split", split.SideBySide ? "horizontal" : "vertical");
            json.WriteNumber("size", Math.Round(split.Length));
            json.WriteStartArray("nodes");
            foreach (DockNode child in split.Children)
            {
                Write(json, child);
            }

            json.WriteEndArray();
        }
        else
        {
            DockGroupNode group = (DockGroupNode)node;
            json.WriteNumber("size", Math.Round(group.Length));
            if (group.IsDocuments)
            {
                json.WriteBoolean("documents", true);
            }

            if (group.IsPermanent)
            {
                json.WriteBoolean("permanent", true);
            }

            json.WriteStartArray("panes");
            foreach (DockPane pane in group.Panes)
            {
                if (pane.LayoutName.Length > 0)
                {
                    json.WriteStringValue(pane.LayoutName);
                }
            }

            json.WriteEndArray();
            if (group.Absent.Exists(p => p.LayoutName.Length > 0))
            {
                json.WriteStartObject("absent");
                foreach (DockPane pane in group.Absent.Where(p => p.LayoutName.Length > 0))
                {
                    json.WriteNumber(pane.LayoutName, pane.HomeIndex);
                }

                json.WriteEndObject();
            }

            if (group.Selected is { LayoutName.Length: > 0 } selected)
            {
                json.WriteString("selected", selected.LayoutName);
            }
        }

        json.WriteEndObject();
    }

    // What was read, before it is applied.
    private sealed record SavedPane(DockPaneState State, DockPaneState Before, DockEdge Edge, Size Size, Rect Floating);

    private sealed record SavedNode(bool? SideBySide, double Size, bool Documents, bool Permanent, List<SavedNode> Nodes, List<string> Panes, Dictionary<string, int> Absent, string? Selected);

    private sealed record SavedWindow(Rect Bounds, bool Maximized, SavedNode Root);

    /// <summary>
    ///  Arranges the panes as they were when the text was saved. A pane that does not exist is asked for with
    ///  <see cref="PaneRequested"/>. Panes that the text does not name go to their first place (<see cref="DockPane.Edge"/>),
    ///  so a pane that a new version of the application adds is not lost. Windows that would be on a monitor that is not
    ///  there any more come to one that is.
    /// </summary>
    /// <exception cref="FormatException">The text is not a layout. Nothing was changed.</exception>
    public void LoadLayout(string layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        SavedNode main;
        List<SavedWindow> windows = [];
        Dictionary<string, SavedPane> saved = [];
        string? active;
        try
        {
            using JsonDocument document = JsonDocument.Parse(layout, new JsonDocumentOptions { MaxDepth = MaximumDepth * 2 + 8 });
            JsonElement root = document.RootElement;
            int version = root.GetProperty("version").GetInt32();
            if (version != LayoutVersion)
            {
                throw new FormatException($"The layout has version {version}; this version of the control reads {LayoutVersion}.");
            }

            active = root.TryGetProperty("active", out JsonElement value) ? value.GetString() : null;
            main = ReadNode(root.GetProperty("main"), 0);
            foreach (JsonElement window in root.GetProperty("windows").EnumerateArray())
            {
                windows.Add(new SavedWindow(ReadRect(window.GetProperty("bounds")), window.TryGetProperty("maximized", out value) && value.GetBoolean(), ReadNode(window.GetProperty("root"), 0)));
            }

            foreach (JsonProperty pane in root.GetProperty("panes").EnumerateObject())
            {
                int[] size = ReadNumbers(pane.Value.GetProperty("size"), 2);
                saved[pane.Name] = new SavedPane(
                    ReadEnum<DockPaneState>(pane.Value.GetProperty("state")),
                    pane.Value.TryGetProperty("before", out value) ? ReadEnum<DockPaneState>(value) : DockPaneState.Docked,
                    ReadEnum<DockEdge>(pane.Value.GetProperty("edge")),
                    new Size(size[0], size[1]),
                    pane.Value.TryGetProperty("floating", out value) ? ReadRect(value) : Rect.Empty);
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or OverflowException)
        {
            throw new FormatException("The text is not a layout of a DockWorkspace: " + e.Message, e);
        }

        // The panes the application makes when they are needed, still before anything moves.
        List<DockPane> requested = [];
        foreach (string name in saved.Keys)
        {
            if (Panes[name] is null)
            {
                DockPaneRequestedEventArgs args = new(name);
                OnPaneRequested(args);
                if (args.Pane is { } pane)
                {
                    pane.LayoutName = name;
                    if (pane.Workspace != this)
                    {
                        requested.Add(pane);
                    }
                }
            }
        }

        Drag?.Cancel();
        CloseFlyout();
        BeginUpdate();
        try
        {
            foreach (DockPane pane in requested)
            {
                Panes.Add(pane);
            }

            Apply(main, windows, saved);
            _layoutNoted = true;
        }
        finally
        {
            EndUpdate();
        }

        DockPane? front = active is null ? null : Panes[active];
        if (front is null || !IsInLayout(front))
        {
            front = LastShown;
        }

        if (front is null)
        {
            SetActive(null);
        }
        else
        {
            if (IsKeyboardFocusWithin || _windows.Exists(w => w.Frame.IsKeyboardFocusWithin))
            {
                Activate(front);
            }
            else
            {
                SetActive(front);
            }
        }
    }

    private void Apply(SavedNode main, List<SavedWindow> windows, Dictionary<string, SavedPane> saved)
    {
        Dictionary<string, DockPane> free = [];
        List<DockPane> others = [];
        foreach (DockPane pane in Panes)
        {
            Detach(pane, keepHome: false);
            if (pane.LayoutName.Length > 0 && saved.ContainsKey(pane.LayoutName) && free.TryAdd(pane.LayoutName, pane))
            {
                continue;
            }

            others.Add(pane);
        }

        // The old groups are empty now, so that the views go with them.
        List<DockGroupNode> old = [.. _surface.Groups];
        foreach (DockGroupNode group in old)
        {
            ReleaseView(group);
        }

        foreach (DockFloatingWindow window in _windows)
        {
            foreach (DockGroupNode group in window.Surface.Groups)
            {
                ReleaseView(group);
            }

            window.Surface.Root = null;
        }

        foreach ((string name, DockPane pane) in free)
        {
            SavedPane state = saved[name];
            pane.SetEdgeCore(state.Edge);
            pane.SetPaneSizeCore(state.Size);
            pane.FloatingBounds = state.Floating;
            pane.StateBeforeHidden = state.Before;
        }

        Dictionary<string, DockPane> placed = new(free);
        _surface.Root = Build(main, placed, saved, DockPaneState.Docked);
        _documents = _surface.Groups.FirstOrDefault(g => g.IsDocuments && g.IsPermanent) ?? _surface.Groups.FirstOrDefault(g => g.IsDocuments)!;
        if (_documents is null)
        {
            _documents = new DockGroupNode { IsDocuments = true };
            _surface.Root = DockTree.Insert(_surface.Root, _surface.Root, _documents, DockEdge.Right, 0);
        }

        // A text written by hand may name none, or several: exactly one group stays when it is empty.
        foreach (DockGroupNode group in _surface.Groups)
        {
            group.IsPermanent = group == _documents;
        }

        foreach (SavedWindow window in windows)
        {
            DockNode root = Build(window.Root, placed, saved, DockPaneState.Floating);
            foreach (DockGroupNode group in root.Groups)
            {
                group.IsPermanent = false;
            }

            if (root.Groups.Any(g => g.Panes.Count > 0))
            {
                AddWindow(root, DockScreen.OnScreen(window.Bounds), window.Maximized);
            }
        }

        // In the order of the text, which is that of the buttons.
        foreach ((string name, SavedPane state) in saved)
        {
            if (!free.TryGetValue(name, out DockPane? pane))
            {
                continue;
            }

            if (pane.Group is not null)
            {
                NoteState(pane, state.State);
            }
            else if (state.State == DockPaneState.AutoHidden)
            {
                _autoHidden.Add(pane);
                NoteState(pane, DockPaneState.AutoHidden);
            }
            else if (state.State == DockPaneState.Hidden)
            {
                NoteState(pane, DockPaneState.Hidden);
            }
            else
            {
                others.Add(pane);
            }
        }

        foreach (DockPane pane in others)
        {
            if (pane.State != DockPaneState.Hidden)
            {
                Place(pane);
                NoteState(pane, DockPaneState.Docked);
            }
        }
    }

    /// <summary>The tree of a saved one, with the panes that exist and belong there. Each pane is taken once.</summary>
    private static DockNode Build(SavedNode saved, Dictionary<string, DockPane> free, Dictionary<string, SavedPane> states, DockPaneState state)
    {
        if (saved.SideBySide is { } sideBySide)
        {
            DockSplitNode split = new() { SideBySide = sideBySide, Length = saved.Size };
            foreach (SavedNode child in saved.Nodes)
            {
                split.Insert(split.Children.Count, Build(child, free, states, state));
            }

            return split;
        }

        DockGroupNode group = new() { Length = saved.Size, IsDocuments = saved.Documents, IsPermanent = saved.Permanent };
        foreach (string name in saved.Panes)
        {
            if (states.TryGetValue(name, out SavedPane? own) && own.State == state && free.TryGetValue(name, out DockPane? pane)
                && (saved.Documents || pane.Kind == DockPaneKind.Tool))
            {
                free.Remove(name);
                Attach(pane, group, select: name == saved.Selected);
            }
        }

        if (state == DockPaneState.Docked)
        {
            foreach ((string name, int index) in saved.Absent)
            {
                if (states.TryGetValue(name, out SavedPane? own) && own.State != DockPaneState.Docked && free.TryGetValue(name, out DockPane? pane) && pane.HomeGroup is null)
                {
                    group.Absent.Add(pane);
                    pane.HomeGroup = group;
                    pane.HomeIndex = index;
                }
            }
        }

        return group;
    }

    private static SavedNode ReadNode(JsonElement json, int depth)
    {
        if (depth > MaximumDepth)
        {
            throw new FormatException("The layout is nested too deeply.");
        }

        double size = Math.Clamp(json.GetProperty("size").GetDouble(), 1, 100_000);
        if (json.TryGetProperty("split", out JsonElement split))
        {
            bool sideBySide = split.GetString() switch
            {
                "horizontal" => true,
                "vertical" => false,
                string other => throw new FormatException($"A split is horizontal or vertical, not '{other}'."),
                null => throw new FormatException("A split has no direction."),
            };
            List<SavedNode> nodes = [];
            foreach (JsonElement child in json.GetProperty("nodes").EnumerateArray())
            {
                nodes.Add(ReadNode(child, depth + 1));
            }

            if (nodes.Count == 0)
            {
                throw new FormatException("A split has no nodes.");
            }

            return new SavedNode(sideBySide, size, false, false, nodes, [], [], null);
        }

        List<string> panes = [.. json.GetProperty("panes").EnumerateArray().Select(p => p.GetString() ?? throw new FormatException("A pane has no name."))];
        Dictionary<string, int> absent = [];
        if (json.TryGetProperty("absent", out JsonElement elsewhere))
        {
            foreach (JsonProperty pane in elsewhere.EnumerateObject())
            {
                absent[pane.Name] = Math.Max(0, pane.Value.GetInt32());
            }
        }

        return new SavedNode(null, size, json.TryGetProperty("documents", out JsonElement documents) && documents.GetBoolean(),
            json.TryGetProperty("permanent", out JsonElement permanent) && permanent.GetBoolean(), [], panes, absent,
            json.TryGetProperty("selected", out JsonElement selected) ? selected.GetString() : null);
    }

    private static int[] ReadNumbers(JsonElement json, int count)
    {
        int[] values = [.. json.EnumerateArray().Select(v => v.GetInt32())];
        if (values.Length != count || Array.Exists(values, v => v is < -1_000_000 or > 1_000_000))
        {
            throw new FormatException($"{count} numbers were expected.");
        }

        return values;
    }

    private static Rect ReadRect(JsonElement json)
    {
        int[] values = ReadNumbers(json, 4);
        return new Rect(values[0], values[1], values[2], values[3]);
    }

    private static T ReadEnum<T>(JsonElement json) where T : struct, Enum
        => Enum.TryParse(json.GetString(), ignoreCase: false, out T value) && Enum.IsDefined(value) ? value : throw new FormatException($"'{json}' is not a {typeof(T).Name}.");
}
