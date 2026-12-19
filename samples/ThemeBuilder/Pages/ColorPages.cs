// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using ThemeBuilder.Controls;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;

namespace ThemeBuilder.Pages;

/// <summary>An editor page: shows the model, and changes it.</summary>
public abstract class EditorPage : ContentControl
{
    protected EditorPage(BuilderModel model)
    {
        Model = model;
        model.Changed += (s, e) => Refresh(e);
    }

    protected BuilderModel Model { get; }

    /// <summary>The page's tab header.</summary>
    public abstract string Title { get; }

    /// <summary>Shows the model after a change (or a new definition).</summary>
    public abstract void Refresh(ModelChangedEventArgs e);

    /// <summary>A filter box and an "overridden only" check box over a list.</summary>
    protected static (TextBox Filter, CheckBox Overridden, UIElement Bar) FilterBar()
    {
        var filter = new TextBox { Width = 220 };
        ColorRow.AutomationName(filter, "Filter");
        var overridden = new CheckBox { Content = "Overridden only", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        var bar = Ui.Row(new TextBlock { Text = "Filter", VerticalAlignment = VerticalAlignment.Center }, filter, overridden);
        bar.Margin = new Thickness(0, 8, 0, 8);
        return (filter, overridden, bar);
    }
}

/// <summary>The palette: every named color of the theme (the base's and its own), and new colors.</summary>
public sealed class PalettePage : EditorPage
{
    private readonly StackPanel _list = new();
    private readonly Dictionary<string, ColorRow> _rows = new();
    private readonly TextBox _filter;
    private readonly CheckBox _overridden;
    private readonly TextBlock _usedBy;
    private List<string> _keys = new();

    public PalettePage(BuilderModel model)
        : base(model)
    {
        (ScrollViewer page, StackPanel stack) = Ui.Page();
        stack.Children.Add(Ui.Note("Named colors: \"#RRGGBB\" or \"#AARRGGBB\", for light and dark. Tokens use them by name (\"Primary\", \"Brand@0.25\" at 25 % opacity). A color set here overrides the base theme's of that name; a new name adds a color."));
        (_filter, _overridden, UIElement bar) = FilterBar();
        _filter.TextChanged += (s, e) => ApplyFilter();
        _overridden.Click += (s, e) => ApplyFilter();
        stack.Children.Add(bar);

        var name = new CommitBox { Width = 170 };
        ColorRow.AutomationName(name, "New color name");
        var add = new Button { Content = "Add color", Padding = new Thickness(10, 2, 10, 2) };
        void Add()
        {
            string n = name.Text.Trim();
            if (ThemeGenerator.PaletteNameRegex.IsMatch(n))
            {
                Model.Edit(d => d.Palette[n] = new ColorValue("#808080"), this);
                name.Text = "";
                Refresh(new ModelChangedEventArgs(null, false));
                if (_rows.TryGetValue(n, out ColorRow row))
                {
                    row.LightBox.Focus();
                    row.Element.BringIntoView();
                }
            }
        }

        add.Click += (s, e) => Add();
        name.Committed += (s, t) => Add();
        stack.Children.Add(Ui.Row(new TextBlock { Text = "New color", VerticalAlignment = VerticalAlignment.Center, Width = 80 }, name, add));
        stack.Children.Add(new Border { Height = 8 });
        stack.Children.Add(ColorRow.Header("Name"));
        stack.Children.Add(_list);
        _usedBy = Ui.Note("");
        Content = new DockPanel { Children = { Docked(_usedBy), page } };
        Refresh(new ModelChangedEventArgs(null, true));
    }

    private static UIElement Docked(TextBlock note)
    {
        var border = new Border { Padding = new Thickness(16, 4, 16, 6), Child = note };
        DockPanel.SetDock(border, Dock.Bottom);
        return border;
    }

    public override string Title => "Palette";

    public override void Refresh(ModelChangedEventArgs e)
    {
        ThemeDocument doc = Model.Document;
        var keys = (Model.BaseTheme?.Palette.Keys ?? Enumerable.Empty<string>()).Concat(doc.Palette.Keys).Distinct().ToList();
        if (!keys.SequenceEqual(_keys))
        {
            _keys = keys;
            _list.Children.Clear();
            _rows.Clear();
            foreach (string key in keys)
            {
                string k = key;
                var row = new ColorRow(
                    k,
                    (dark, text) => Model.Edit(d => d.Palette[k] = Current(d, k).With(dark, text), this),
                    () => Model.Edit(d => d.Palette.Remove(k), this),
                    () => ShowUsers(k));
                _rows[k] = row;
                _list.Children.Add(row.Element);
            }
        }

        foreach ((string key, ColorRow row) in _rows)
        {
            ColorValue own = doc.Palette.TryGetValue(key, out ColorValue o) ? o : null;
            ColorValue value = own ?? Model.BasePalette(key);
            row.Show(value, Valid(value?.Light), Valid(value?.Dark), Model.BasePalette(key), own is not null);
        }

        ApplyFilter();
    }

    private ColorValue Current(ThemeDocument d, string key) =>
        d.Palette.TryGetValue(key, out ColorValue v) ? v : Model.BasePalette(key) ?? new ColorValue("#808080");

    private static string Valid(string color) => color is not null && ThemeGenerator.ColorRegex.IsMatch(color) ? color : null;

    private void ShowUsers(string name)
    {
        var users = ThemeTables.Tokens.Where(t =>
            Model.Theme.Tokens.TryGetValue(t, out ColorValue v)
            && (v.Light.Split('@')[0] == name || v.Dark.Split('@')[0] == name)).ToList();
        _usedBy.Text = users.Count == 0 ? $"{name}: used by no token." : $"{name} is used by {string.Join(", ", users)}.";
    }

    private void ApplyFilter()
    {
        foreach (ColorRow row in _rows.Values)
        {
            row.Element.Visibility = row.Matches(_filter.Text.Trim()) && (_overridden.IsChecked != true || row.IsOverridden) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>The row of a palette color (the self-test types into it).</summary>
    internal ColorRow Row(string name) => _rows.TryGetValue(name, out ColorRow row) ? row : null;
}

/// <summary>The tokens: the colors the control styles use, in groups.</summary>
public sealed class TokensPage : EditorPage
{
    private readonly Dictionary<string, ColorRow> _rows = new();
    private readonly List<(TextBlock Header, string[] Tokens)> _groups = new();
    private readonly TextBox _filter;
    private readonly CheckBox _overridden;
    private readonly ComboBox _group;

    public TokensPage(BuilderModel model)
        : base(model)
    {
        (ScrollViewer page, StackPanel stack) = Ui.Page();
        stack.Children.Add(Ui.Note("The colors of the control styles. A value is a color (\"#RRGGBB\", \"#AARRGGBB\") or a palette name, either with \"@opacity\" (\"Primary@0.25\"). A swatch picks a color for that variant."));
        (_filter, _overridden, UIElement bar) = FilterBar();
        _group = new ComboBox { Width = 200, Margin = new Thickness(12, 0, 0, 0) };
        _group.Items.Add("All groups");
        foreach ((string name, _) in ThemeTables.TokenGroups)
        {
            _group.Items.Add(name);
        }

        _group.SelectedIndex = 0;
        ((Panel)bar).Children.Add(_group);
        _filter.TextChanged += (s, e) => ApplyFilter();
        _overridden.Click += (s, e) => ApplyFilter();
        _group.SelectionChanged += (s, e) => ApplyFilter();
        stack.Children.Add(bar);
        stack.Children.Add(ColorRow.Header("Token"));
        foreach ((string name, string[] tokens) in ThemeTables.TokenGroups)
        {
            var header = Ui.Heading(name, 12);
            header.FontSize = 14;
            stack.Children.Add(header);
            _groups.Add((header, tokens));
            foreach (string token in tokens)
            {
                string t = token;
                var row = new ColorRow(
                    t,
                    (dark, text) => Model.Edit(d => d.Tokens[t] = Current(d, t).With(dark, text), this),
                    () => Model.Edit(d => d.Tokens.Remove(t), this),
                    null);
                _rows[t] = row;
                stack.Children.Add(row.Element);
            }
        }

        Content = page;
        Refresh(new ModelChangedEventArgs(null, true));
    }

    public override string Title => "Tokens";

    private ColorValue Current(ThemeDocument d, string token) =>
        d.Tokens.TryGetValue(token, out ColorValue v) ? v : Model.BaseToken(token) ?? new ColorValue("#808080");

    public override void Refresh(ModelChangedEventArgs e)
    {
        ThemeDocument doc = Model.Document;
        foreach ((string token, ColorRow row) in _rows)
        {
            ColorValue own = doc.Tokens.TryGetValue(token, out ColorValue o) ? o : null;
            ColorValue value = own ?? Model.BaseToken(token);
            row.Show(value, value is null ? null : Model.TryResolve(value.Light, false), value is null ? null : Model.TryResolve(value.Dark, true), Model.BaseToken(token), own is not null);
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string group = _group.SelectedIndex > 0 ? (string)_group.SelectedItem : null;
        foreach ((TextBlock header, string[] tokens) in _groups)
        {
            bool groupShown = group is null || header.Text == group;
            int shown = 0;
            foreach (string token in tokens)
            {
                ColorRow row = _rows[token];
                bool visible = groupShown && row.Matches(_filter.Text.Trim()) && (_overridden.IsChecked != true || row.IsOverridden);
                row.Element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                shown += visible ? 1 : 0;
            }

            header.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal ColorRow Row(string token) => _rows[token];
}
