// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using ThemeBuilder.Generator;

namespace ThemeBuilder.Model;

/// <summary>What changed the definition: an editor (which then keeps what it shows), undo or redo, or a file.</summary>
public sealed class ModelChangedEventArgs : EventArgs
{
    public ModelChangedEventArgs(object origin, bool newDocument)
    {
        Origin = origin;
        NewDocument = newDocument;
    }

    /// <summary>The editor that made the change, or null (undo, redo, a file, the JSON page applied).</summary>
    public object Origin { get; }

    /// <summary>Whether another definition was opened (or created): editors start over.</summary>
    public bool NewDocument { get; }
}

/// <summary>
/// The definition being edited: its file, the edits with undo and redo, and the theme it resolves to (checked by the
/// generator: a definition with an error keeps the last theme that had none, for the preview).
/// </summary>
public sealed class BuilderModel
{
    private readonly List<string> _undo = new();
    private readonly List<string> _redo = new();
    private readonly Dictionary<string, ResolvedTheme> _bases = new();
    private string _saved;
    private string _lastCoalesce;
    private DateTime _lastEdit;

    public BuilderModel()
    {
        New("Bootstrap");
    }

    public event EventHandler<ModelChangedEventArgs> Changed;

    public ThemeDocument Document { get; private set; }

    /// <summary>The definition's file, or null before it is saved.</summary>
    public string FilePath { get; private set; }

    /// <summary>The theme of the definition, or of its last version without an error.</summary>
    public ResolvedTheme Theme { get; private set; }

    /// <summary>The theme the definition extends (the base values), or null.</summary>
    public ResolvedTheme BaseTheme { get; private set; }

    /// <summary>What is wrong with the definition, or null.</summary>
    public string Error { get; private set; }

    public bool IsDirty => Document.ToJson() != _saved;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>The definition's file name, as the generated files name it.</summary>
    public string DefinitionName => FilePath is not null ? Path.GetFileName(FilePath) : (string.IsNullOrEmpty(Document.Name) ? "untitled" : Document.Name) + ".theme.json";

    /// <summary>The built-in theme the definition is ultimately based on ("Bootstrap", "Breeze"), or null.</summary>
    public string RootTheme
    {
        get
        {
            for (ResolvedTheme t = Theme; t is not null; t = t.Base)
            {
                if (Array.IndexOf(ThemeTables.BuiltinThemes, t.Name) >= 0 && t.Base is null)
                {
                    return t.Name;
                }
            }

            return null;
        }
    }

    /// <summary>A new theme that extends a built-in theme and sets nothing yet.</summary>
    public void New(string baseTheme)
    {
        Load(new ThemeDocument { Name = "MyTheme", Extends = baseTheme, Schema = SchemaUrl }, null);
    }

    /// <summary>The definition's "$schema": the schema in a WPF NT checkout (relative paths are the author's to set).</summary>
    public const string SchemaUrl = "https://raw.githubusercontent.com/iceteagroup/wpf-nt/main/src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/theme.schema.json";

    public void Open(string path)
    {
        string json = File.ReadAllText(path);
        Load(ThemeDocument.Parse(json, Path.GetFileName(path)), Path.GetFullPath(path));
        Settings.AddRecent(FilePath);
    }

    private void Load(ThemeDocument document, string path)
    {
        Document = document;
        FilePath = path;
        _saved = document.ToJson();
        _undo.Clear();
        _redo.Clear();
        Revalidate();
        Changed?.Invoke(this, new ModelChangedEventArgs(null, newDocument: true));
    }

    public void Save(string path)
    {
        path = Path.GetFullPath(path);
        bool moved = path != FilePath;
        File.WriteAllText(path, Document.ToJson(), new UTF8Encoding(false));
        FilePath = path;
        _saved = Document.ToJson();
        Settings.AddRecent(path);
        if (moved)
        {
            // A definition that extends another by path finds it next to its new place.
            Revalidate();
        }

        Changed?.Invoke(this, new ModelChangedEventArgs(null, newDocument: false));
    }

    /// <summary>
    /// Writes the theme's two dictionaries into a folder (&lt;Name&gt;.Light.xaml, &lt;Name&gt;.Dark.xaml): what
    /// <c>generate-desktop-themes.py --theme</c> writes.
    /// </summary>
    public string[] ExportXaml(string folder)
    {
        if (Error is not null)
        {
            throw new InvalidOperationException(Error);
        }

        Directory.CreateDirectory(folder);
        var paths = new List<string>();
        foreach (bool dark in new[] { false, true })
        {
            string path = Path.Combine(folder, $"{Theme.Name}.{(dark ? "Dark" : "Light")}.xaml");
            File.WriteAllText(path, ThemeGenerator.ThemeXaml(Theme, dark), new UTF8Encoding(false));
            paths.Add(path);
        }

        return paths.ToArray();
    }

    /// <summary>
    /// Changes the definition (an undoable step). <paramref name="origin"/> is the editor making it, which keeps what
    /// it shows; the other editors refresh.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <param name="origin">The editor making it, or null.</param>
    /// <param name="coalesce">
    /// A name for changes of one gesture (a slider being dragged): a change with the name of the previous change, made
    /// within two seconds of it, is part of the same undo step.
    /// </param>
    public void Edit(Action<ThemeDocument> change, object origin = null, string coalesce = null)
    {
        string before = Document.ToJson();
        ThemeDocument next = Document.Clone();
        change(next);
        if (next.ToJson() == before)
        {
            return;
        }

        bool sameGesture = coalesce is not null && coalesce == _lastCoalesce && _undo.Count > 0 && DateTime.UtcNow - _lastEdit < TimeSpan.FromSeconds(2);
        _lastCoalesce = coalesce;
        _lastEdit = DateTime.UtcNow;
        if (!sameGesture)
        {
            _undo.Add(before);
        }

        _redo.Clear();
        Document = next;
        Revalidate();
        Changed?.Invoke(this, new ModelChangedEventArgs(origin, newDocument: false));
    }

    /// <summary>Replaces the definition with JSON (the JSON page): an undoable step.</summary>
    public void Replace(string json)
    {
        ThemeDocument next = ThemeDocument.Parse(json, DefinitionName);
        Edit(d =>
        {
            d.Schema = next.Schema;
            d.Name = next.Name;
            d.Description = next.Description;
            d.Extends = next.Extends;
            d.PaletteKeyPrefix = next.PaletteKeyPrefix;
            d.KdeColorScheme = next.KdeColorScheme;
            Copy(next.Palette, d.Palette);
            Copy(next.Tokens, d.Tokens);
            Copy(next.Metrics, d.Metrics);
            Copy(next.Glyphs, d.Glyphs);
        });
    }

    private static void Copy<T>(OrderedDictionary<string, T> from, OrderedDictionary<string, T> to)
    {
        to.Clear();
        foreach ((string key, T value) in from)
        {
            to[key] = value;
        }
    }

    public void Undo() => Step(_undo, _redo);

    public void Redo() => Step(_redo, _undo);

    private void Step(List<string> from, List<string> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        _lastCoalesce = null;
        to.Add(Document.ToJson());
        string json = from[^1];
        from.RemoveAt(from.Count - 1);
        Document = ThemeDocument.Parse(json, DefinitionName);
        Revalidate();
        Changed?.Invoke(this, new ModelChangedEventArgs(null, newDocument: false));
    }

    private string SourcePath => FilePath ?? Path.Combine(Environment.CurrentDirectory, DefinitionName);

    private void Revalidate()
    {
        BaseTheme = ResolveBase(Document.Extends);
        try
        {
            Theme = ThemeGenerator.Resolve(Document.Clone(), SourcePath);
            Error = null;
        }
        catch (ThemeDefinitionException e)
        {
            Error = e.Detail;
            Theme ??= BaseTheme ?? ThemeGenerator.ResolveBuiltin("Bootstrap");
        }
    }

    private ResolvedTheme ResolveBase(string extends)
    {
        if (string.IsNullOrEmpty(extends))
        {
            return null;
        }

        string key = ThemeTables.BuiltinDefinition(extends) is not null ? extends : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(SourcePath), extends));
        if (_bases.TryGetValue(key, out ResolvedTheme cached) && ThemeTables.BuiltinDefinition(extends) is not null)
        {
            return cached;
        }

        try
        {
            ResolvedTheme theme = ThemeTables.BuiltinDefinition(extends) is not null
                ? ThemeGenerator.ResolveBuiltin(extends)
                : ThemeGenerator.Resolve(ThemeDocument.Parse(File.ReadAllText(key), Path.GetFileName(key)), key);
            _bases[key] = theme;
            return theme;
        }
        catch (Exception e) when (e is ThemeDefinitionException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A palette color, token, metric or glyph of the theme's base (shown next to an override), or null.</summary>
    public ColorValue BasePalette(string name) => BaseTheme is not null && BaseTheme.Palette.TryGetValue(name, out ColorValue v) ? v : null;

    public ColorValue BaseToken(string name) => BaseTheme is not null && BaseTheme.Tokens.TryGetValue(name, out ColorValue v) ? v : null;

    public MetricValue BaseMetric(string name) => BaseTheme is not null && BaseTheme.Metrics.TryGetValue(name, out MetricValue v) ? v : null;

    public string BaseGlyph(string name) => BaseTheme is not null && BaseTheme.Glyphs.TryGetValue(name, out string v)
        ? v
        : ThemeTables.Glyphs.FirstOrDefault(g => g.Name == name).Data;

    /// <summary>A color reference resolved in the current theme ("#RRGGBB"/"#AARRGGBB"), or null if it does not resolve.</summary>
    public string TryResolve(string reference, bool dark)
    {
        try
        {
            return ThemeGenerator.Resolve(Theme, reference, dark);
        }
        catch (ThemeDefinitionException)
        {
            return null;
        }
    }
}
