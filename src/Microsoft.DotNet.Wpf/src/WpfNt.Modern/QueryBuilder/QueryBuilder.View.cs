// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

// The view of the QueryBuilder: wisej.web.QueryBuilder.js / QueryBuilder.mixin.theme. Like the web widget, every model
// change rebuilds the editors: the group panels and the preview are drawn, the editors are child elements (WPF ComboBox
// and TextBox, and drawn QueryBuilderButton buttons). Editors send "edits" (ProcessEdit). A layout pass only moves the
// existing editors.
public partial class QueryBuilder
{
    private const double RowHeight = 28;
    private const double ButtonHeight = 26;

    private readonly record struct GroupPanel(Rect Bounds, bool Nested);

    private readonly record struct Caption(string Text, Rect Bounds);

    private readonly List<GroupPanel> _panels = new();
    private readonly List<Caption> _captions = new();
    private readonly List<(FrameworkElement Element, Rect Bounds)> _placed = new();
    private readonly List<FrameworkElement> _editors = new();
    private readonly Dictionary<FrameworkElement, string> _focusKeys = new();
    private Rect _preview = Rect.Empty;
    private string _previewText = string.Empty;
    private bool _rebuildPending;
    private bool _building;
    private bool _creating;
    private bool _built;
    private int _cursor;
    private int _builtRevision = -1;

    /// <summary>The Wisej "Update()" (send the tree to the browser): rebuild the editors (deferred while an editor raises an event).</summary>
    private void RebuildView()
    {
        if (_building)
        {
            return;
        }

        if (IsLoaded)
        {
            if (!_rebuildPending)
            {
                _rebuildPending = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Rebuild));
            }
        }
        else
        {
            Rebuild();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Colors (QueryBuilder.mixin.theme)
    // ---------------------------------------------------------------------------------------------------------

    internal static Color PrimaryColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Primary", "#4F46E5", "#7C7FF2");

    internal static Color SoftColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Soft", "#F8F9FF", "#30333B");

    internal static Color BorderColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Border", "#DCE1F5", "#3D4459");

    internal static Color MutedColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Muted", "#8592AC", "#8D99B3");

    internal static Color TextColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Text", "#17213A", "#E5E9F2");

    internal static Color BackgroundColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Background", "#FFFFFF", "#2B2D33");

    internal static Color InvalidColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.Invalid", "#D91D34", "#F87171");

    internal static Color InputBackColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.InputBackground", "#FFFFFF", "#24262C");

    internal static Color InputBorderColor(DependencyObject d) => ModernTheme.Get(d, "QueryBuilder.InputBorder", "#C9CFDC", "#4A5163");

    // ---------------------------------------------------------------------------------------------------------
    // Building
    // ---------------------------------------------------------------------------------------------------------

    private void Rebuild()
    {
        _rebuildPending = false;
        _building = true;
        string focusKey = null;
        foreach ((FrameworkElement element, string key) in _focusKeys)
        {
            if (element.IsKeyboardFocusWithin)
            {
                focusKey = key;
            }
        }

        try
        {
            foreach (FrameworkElement element in _editors)
            {
                Unhost(element);
            }

            _editors.Clear();
            _focusKeys.Clear();
            _creating = true;
            Build(LayoutWidth > 0 ? LayoutWidth : DefaultWidth);
            _creating = false;
            _built = true;
            _builtRevision = revision;
        }
        finally
        {
            _creating = false;
            _building = false;
        }

        UpdateView();
        if (focusKey is not null && _focusKeys.FirstOrDefault(p => p.Value == focusKey).Key is { } next)
        {
            next.Focus();
        }
    }

    internal override double LayoutContent(double width)
    {
        if (!_built || _rebuildPending || _builtRevision != revision)
        {
            Rebuild();
        }

        return Build(width);
    }

    internal override void ArrangeHostedElements()
    {
        // The editors follow the palette (light/dark, resources).
        Brush back = WorkflowDraw.B(InputBackColor(this));
        Brush border = WorkflowDraw.B(InputBorderColor(this));
        Brush fore = WorkflowDraw.B(TextColor(this));
        Brush invalid = WorkflowDraw.B(InvalidColor(this));
        foreach ((FrameworkElement element, Rect bounds) in _placed)
        {
            if (element is Control control and not QueryBuilderButton)
            {
                bool bad = control is TextBox { Tag: FilterField field } box && !ValidValue(field, box.Text);
                Set(control, BackgroundProperty, back);
                Set(control, BorderBrushProperty, bad ? invalid : border);
                Set(control, ForegroundProperty, fore);
                if (control is TextBox text)
                {
                    Set(text, TextBox.CaretBrushProperty, fore);
                }
            }

            ArrangeHosted(element, bounds);
        }

        static void Set(DependencyObject d, DependencyProperty property, object value)
        {
            if (!Equals(d.GetValue(property), value))
            {
                d.SetValue(property, value);
            }
        }
    }

    /// <summary>Lays out the tree; while creating, makes the editors, otherwise reuses them in the same order.</summary>
    private double Build(double width)
    {
        _panels.Clear();
        _captions.Clear();
        _placed.Clear();
        _cursor = 0;
        double y = 8;
        double bodyWidth = Math.Max(120, width - 16);
        y += LayoutGroup(root, string.Empty, 0, 8, y, bodyWidth) + 10;
        _preview = Rect.Empty;
        if (ShowPreview)
        {
            string expression = ToExpression();
            _previewText = expression.Length > 0 ? expression : ControlText.Get("QueryBuilderDefaultNoRulesText", NoRulesText);
            Typeface font = WorkflowDraw.Font(this);
            Size text = WorkflowDraw.Measure(this, _previewText, font, FontSize, bodyWidth - 24);
            _preview = new Rect(8, y, Math.Min(bodyWidth, text.Width + 26), text.Height + 24);
            y = _preview.Bottom + 10;
        }

        return y - 10 + 8;
    }

    private double TextWidth(string text) => WorkflowDraw.Measure(this, text, WorkflowDraw.Font(this), FontSize).Width;

    private double LayoutGroup(QueryGroup group, string path, int depth, double x, double y, double width)
    {
        int panelIndex = _panels.Count;
        _panels.Add(default);
        double left = x + 14 + (depth > 0 ? 3 : 0);
        double inner = Math.Max(60, x + width - 14 - left);
        double top = y + 14;

        // Heading: ALL / ANY, the caption and the remove button of nested groups.
        double hx = left;
        foreach (QueryLogic logic in new[] { QueryLogic.And, QueryLogic.Or })
        {
            string text = logic == QueryLogic.And ? ControlText.Get("QueryBuilderDefaultAllText", AllText) : ControlText.Get("QueryBuilderDefaultAnyText", AnyText);
            QueryLogic target = logic;
            QueryBuilderButton button = AddButton(text, QueryBuilderButton.ButtonKind.Logic, () => Send("logic", path, logic: target.ToString()), $"logic:{path}:{logic}");
            button.Selected = group.Logic == logic;
            double w = TextWidth(text) + 20;
            Place(button, new Rect(hx, top, w, ButtonHeight));
            hx += w + 4;
        }

        double captionRight = left + inner;
        if (depth > 0)
        {
            string[] segments = path.Split('/');
            int index = int.Parse(segments[^1], CultureInfo.InvariantCulture);
            string parent = string.Join("/", segments[..^1]);
            QueryBuilderButton remove = AddButton("×", QueryBuilderButton.ButtonKind.Remove, () => Send("removeGroup", parent, index: index), $"removeGroup:{path}",
                ControlText.Get("QueryBuilderDefaultRemoveGroupText", RemoveGroupText));
            Place(remove, new Rect(left + inner - ButtonHeight, top, ButtonHeight, ButtonHeight));
            captionRight -= ButtonHeight + 4;
        }

        string caption = depth > 0 ? ControlText.Get("QueryBuilderDefaultNestedGroupText", NestedGroupText) : ControlText.Get("QueryBuilderDefaultGroupConditionText", GroupConditionText);
        _captions.Add(new Caption(caption, new Rect(hx + 5, top, Math.Max(0, captionRight - hx - 5), ButtonHeight)));
        double cy = top + ButtonHeight + 8;
        for (int i = 0; i < group.Rules.Count; i++)
        {
            LayoutRule(group.Rules[i], path, i, left, cy, inner);
            cy += RowHeight + 8;
        }

        for (int i = 0; i < group.Groups.Count; i++)
        {
            string child = path.Length > 0 ? path + "/" + i.ToString(CultureInfo.InvariantCulture) : i.ToString(CultureInfo.InvariantCulture);
            cy += LayoutGroup(group.Groups[i], child, depth + 1, left, cy, inner) + 8;
        }

        // Actions: + Rule, + Group.
        double ax = left;
        string addRule = ControlText.Get("QueryBuilderDefaultAddRuleText", AddRuleText);
        QueryBuilderButton rule = AddButton(addRule, QueryBuilderButton.ButtonKind.Action, () => Send("addRule", path), $"addRule:{path}");
        rule.IsEnabled = Fields.Count > 0;
        double rw = TextWidth(addRule) + 16;
        Place(rule, new Rect(ax, cy, rw, ButtonHeight));
        ax += rw + 8;
        string addGroup = ControlText.Get("QueryBuilderDefaultAddGroupText", AddGroupText);
        QueryBuilderButton nested = AddButton(addGroup, QueryBuilderButton.ButtonKind.Action, () => Send("addGroup", path), $"addGroup:{path}");
        nested.IsEnabled = depth < MaxDepth;
        Place(nested, new Rect(ax, cy, TextWidth(addGroup) + 16, ButtonHeight));
        cy += ButtonHeight;
        double height = cy + 14 - y;
        _panels[panelIndex] = new GroupPanel(new Rect(x, y, width, height), depth > 0);
        return height;
    }

    private static readonly string[] s_ordered = { "GreaterThan", "GreaterThanOrEqual", "LessThan", "LessThanOrEqual" };

    /// <summary>The comparisons of a field type (wisej.web.QueryBuilder.operators).</summary>
    private List<(string Key, string Text)> Operators(FilterFieldType type)
    {
        var options = new List<(string, string)>
        {
            ("Equal", ControlText.Get("QueryBuilderDefaultEqualText", EqualText)),
            ("NotEqual", ControlText.Get("QueryBuilderDefaultNotEqualText", NotEqualText)),
        };
        if (type is FilterFieldType.Number or FilterFieldType.Date)
        {
            options.AddRange(new[] { (s_ordered[0], ">"), (s_ordered[1], "≥"), (s_ordered[2], "<"), (s_ordered[3], "≤") });
        }

        if (type == FilterFieldType.Text)
        {
            options.Add(("Contains", ControlText.Get("QueryBuilderDefaultContainsText", ContainsText)));
            options.Add(("StartsWith", ControlText.Get("QueryBuilderDefaultStartsWithText", StartsWithText)));
        }

        options.Add(("IsNull", ControlText.Get("QueryBuilderDefaultIsEmptyText", IsEmptyText)));
        options.Add(("IsNotNull", ControlText.Get("QueryBuilderDefaultIsNotEmptyText", IsNotEmptyText)));
        return options;
    }

    private static string DefaultValue(FilterField field) => field.Type switch
    {
        FilterFieldType.Number => "0",
        FilterFieldType.Boolean => "false",
        FilterFieldType.Choice => field.Choices[0],
        FilterFieldType.Date => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => string.Empty,
    };

    /// <summary>Whether a literal is valid for a field (wisej.web.QueryBuilder.validValue).</summary>
    internal static bool ValidValue(FilterField field, string value)
    {
        if (value is null || value.Length > 4096)
        {
            return false;
        }

        return field.Type switch
        {
            FilterFieldType.Number => Regex.IsMatch(value, @"^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?$")
                && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number),
            FilterFieldType.Boolean => value is "true" or "false",
            FilterFieldType.Choice => field.Choices.Contains(value),
            FilterFieldType.Date => Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}$") && !value.StartsWith("0000", StringComparison.Ordinal)
                && DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            _ => true,
        };
    }

    private void LayoutRule(QueryRule rule, string path, int index, double x, double y, double width)
    {
        FilterField field = Fields.FirstOrDefault(f => f.Name == rule.Field);
        if (field is null)
        {
            return;
        }

        string key = $"rule:{path}:{index}";
        void SendRule(string fieldName, string comparison, string literal) => Send("rule", path, index: index, fieldName: fieldName, comparison: comparison, literal: literal);
        var fields = Fields.Select(f => (f.Name, f.Text)).ToList();
        ComboBox fieldSelect = AddSelect(fields, rule.Field, name =>
        {
            FilterField selected = Fields.First(f => f.Name == name);
            SendRule(name, "Equal", DefaultValue(selected));
        }, key + ":field", ControlText.Get("QueryBuilderDefaultFieldAccessibleText", FieldAccessibleText));
        double fieldWidth = Math.Min(112, Math.Max(60, width / 4));
        Place(fieldSelect, new Rect(x, y, fieldWidth, RowHeight));
        ComboBox comparison = AddSelect(Operators(field.Type), rule.Operator.ToString(), op =>
            SendRule(rule.Field, op, rule.Value ?? DefaultValue(field)), key + ":operator", ControlText.Get("QueryBuilderDefaultComparisonAccessibleText", ComparisonAccessibleText));
        double operatorWidth = Math.Min(105, Math.Max(55, width / 4));
        Place(comparison, new Rect(x + fieldWidth + 8, y, operatorWidth, RowHeight));
        double editorX = x + fieldWidth + 8 + operatorWidth + 8;
        double editorWidth = Math.Max(50, x + width - ButtonHeight - 8 - editorX);
        string valueLabel = string.Format(CultureInfo.CurrentCulture, ControlText.Get("QueryBuilderDefaultValueAccessibleText", ValueAccessibleText), field.Text);
        if (rule.Operator is not (QueryOperator.IsNull or QueryOperator.IsNotNull))
        {
            FrameworkElement editor;
            if (field.Type is FilterFieldType.Choice or FilterFieldType.Boolean)
            {
                List<(string, string)> choices = field.Type == FilterFieldType.Boolean
                    ? new List<(string, string)> { ("true", ControlText.Get("QueryBuilderDefaultTrueText", TrueText)), ("false", ControlText.Get("QueryBuilderDefaultFalseText", FalseText)) }
                    : field.Choices.Select(c => (c, c)).ToList();
                editor = AddSelect(choices, rule.Value, value => SendRule(rule.Field, rule.Operator.ToString(), value), key + ":value", valueLabel);
            }
            else
            {
                editor = AddTextBox(field, rule, key + ":value", valueLabel, value => SendRule(rule.Field, rule.Operator.ToString(), value));
            }

            Place(editor, new Rect(editorX, y, editorWidth, RowHeight));
        }

        QueryBuilderButton remove = AddButton("×", QueryBuilderButton.ButtonKind.Remove, () => Send("removeRule", path, index: index), key + ":remove",
            ControlText.Get("QueryBuilderDefaultRemoveRuleText", RemoveRuleText));
        Place(remove, new Rect(x + width - ButtonHeight, y + 1, ButtonHeight, ButtonHeight));
    }

    private T Next<T>() where T : FrameworkElement => _cursor < _editors.Count ? _editors[_cursor++] as T : null;

    private void Register(FrameworkElement element, string focusKey, string label)
    {
        System.Windows.Automation.AutomationProperties.SetName(element, label);
        KeyboardNavigation.SetTabIndex(element, _editors.Count + 1);
        element.GotKeyboardFocus += OnEditorGotFocus;
        _editors.Add(element);
        _focusKeys[element] = focusKey;
        _cursor = _editors.Count;
        Host(element);
    }

    private TextBox AddTextBox(FilterField field, QueryRule rule, string focusKey, string label, Action<string> commit)
    {
        if (!_creating)
        {
            return Next<TextBox>();
        }

        var box = new TextBox
        {
            Text = rule.Value ?? string.Empty,
            MaxLength = 4096,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(4, 0, 4, 0),
            BorderThickness = new Thickness(1),
            Tag = field,
            ToolTip = field.Type == FilterFieldType.Date ? "yyyy-MM-dd" : null,
        };
        void Commit()
        {
            if (_building)
            {
                return;
            }

            string value = box.Text;
            if (ValidValue(field, value) && value != rule.Value)
            {
                commit(value);
            }
        }

        box.TextChanged += (s, e) =>
        {
            bool valid = ValidValue(field, box.Text);
            box.BorderBrush = WorkflowDraw.B(valid ? InputBorderColor(this) : InvalidColor(this));
        };
        box.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Commit();
            }
        };
        box.LostKeyboardFocus += (s, e) => Commit();
        Register(box, focusKey, label);
        return box;
    }

    private QueryBuilderButton AddButton(string text, QueryBuilderButton.ButtonKind kind, Action action, string focusKey, string label = null)
    {
        if (!_creating)
        {
            return Next<QueryBuilderButton>();
        }

        var button = new QueryBuilderButton(kind) { Text = text };
        button.Activated += () =>
        {
            if (!_building)
            {
                action();
            }
        };
        Register(button, focusKey, label ?? text);
        return button;
    }

    private ComboBox AddSelect(List<(string Key, string Text)> options, string selected, Action<string> changed, string focusKey, string label)
    {
        if (!_creating)
        {
            return Next<ComboBox>();
        }

        var select = new ComboBox
        {
            IsEditable = false,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        foreach ((string _, string text) in options)
        {
            select.Items.Add(text);
        }

        select.SelectedIndex = options.FindIndex(o => o.Key == selected);
        select.SelectionChanged += (s, e) =>
        {
            if (_building || select.SelectedIndex < 0)
            {
                return;
            }

            string key = options[select.SelectedIndex].Key;
            if (key != selected)
            {
                changed(key);
            }
        };
        Register(select, focusKey, label);
        return select;
    }

    private void Place(FrameworkElement element, Rect content)
    {
        if (element is not null)
        {
            _placed.Add((element, content));
        }
    }

    private void Send(string action, string path, int index = 0, string logic = null, string fieldName = null, string comparison = null, string literal = null)
    {
        if (!IsEnabled)
        {
            return;
        }

        ProcessEdit(revision, action, path, index, logic, fieldName, comparison, literal);
    }

    /// <summary>Keeps the focused editor visible.</summary>
    private void OnEditorGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        foreach ((FrameworkElement element, Rect bounds) in _placed)
        {
            if (ReferenceEquals(element, sender))
            {
                EnsureVisible(bounds);
                break;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        foreach (GroupPanel panel in _panels)
        {
            if (panel.Nested)
            {
                dc.DrawRectangle(WorkflowDraw.B(WorkflowDraw.Fade(SoftColor(this), enabled)), null, panel.Bounds);
                dc.DrawRectangle(WorkflowDraw.B(WorkflowDraw.Fade(BorderColor(this), enabled)), null, new Rect(panel.Bounds.X, panel.Bounds.Y, 3, panel.Bounds.Height));
            }
            else
            {
                WorkflowDraw.Fill(dc, WorkflowDraw.Fade(BackgroundColor(this), enabled), panel.Bounds, 9);
                WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(BorderColor(this), enabled), panel.Bounds, 9, 1);
            }
        }

        foreach (Caption caption in _captions)
        {
            WorkflowDraw.Text(dc, this, caption.Text, font, size, caption.Bounds, WorkflowDraw.Fade(MutedColor(this), enabled));
        }

        if (!_preview.IsEmpty)
        {
            WorkflowDraw.Fill(dc, WorkflowDraw.Fade(BackgroundColor(this), enabled), _preview, 6);
            WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(BorderColor(this), enabled), _preview, 6, 1, dashed: true);
            Rect text = _preview;
            text.Inflate(-12, -12);
            WorkflowDraw.Text(dc, this, _previewText, font, size, new Rect(text.X, text.Y, Math.Max(0, text.Width + 2), Math.Max(0, text.Height)), WorkflowDraw.Fade(MutedColor(this), enabled), WorkflowText.Wrap);
        }
    }

    /// <summary>The editor with a focus key such as "addRule:" or "rule:0:1:value" (tests).</summary>
    internal FrameworkElement GetEditor(string key)
    {
        if (_rebuildPending)
        {
            Rebuild();
        }

        return _focusKeys.FirstOrDefault(p => p.Value == key).Key;
    }
}

/// <summary>The drawn buttons of the QueryBuilder: ALL/ANY toggles, "+ Rule"/"+ Group" actions and × removes.</summary>
internal sealed class QueryBuilderButton : Control
{
    internal enum ButtonKind
    {
        Action,
        Logic,
        Remove,
    }

    private readonly ButtonKind _kind;
    private bool _pressed;
    private bool _selected;
    private string _text = string.Empty;

    internal QueryBuilderButton(ButtonKind kind)
    {
        _kind = kind;
        Focusable = true;
        IsTabStop = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
    }

    internal event Action Activated;

    internal string Text
    {
        get => _text;
        set
        {
            _text = value ?? string.Empty;
            InvalidateVisual();
        }
    }

    internal bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size constraint) => new(0, 0);

    protected override void OnRender(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Color primary = QueryBuilder.PrimaryColor(this);
        Rect r = new(RenderSize);
        bool focus = IsKeyboardFocused;
        bool hot = IsMouseOver;
        Typeface font = WorkflowDraw.Font(this);
        dc.DrawRectangle(Brushes.Transparent, null, r);
        switch (_kind)
        {
            case ButtonKind.Logic:
                Color back = _selected ? primary : QueryBuilder.BackgroundColor(this);
                if (hot && !_selected)
                {
                    back = QueryBuilder.SoftColor(this);
                }

                if (_pressed)
                {
                    back = WorkflowDraw.Mix(back, Colors.Black, 0.1);
                }

                WorkflowDraw.Fill(dc, WorkflowDraw.Fade(back, enabled), r, 5);
                WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(primary, enabled), r, 5, focus ? 2 : 1);
                WorkflowDraw.Text(dc, this, _text, font, FontSize, r, WorkflowDraw.Fade(_selected ? Colors.White : primary, enabled), WorkflowText.Center);
                break;
            default:
                if (hot || _pressed)
                {
                    Color soft = QueryBuilder.SoftColor(this);
                    WorkflowDraw.Fill(dc, _pressed ? WorkflowDraw.Mix(soft, primary, 0.12) : WorkflowDraw.Mix(soft, primary, 0.05), r, 4);
                }

                if (focus)
                {
                    WorkflowDraw.Stroke(dc, primary, r, 4, 1);
                }

                Color fore = WorkflowDraw.Fade(_kind == ButtonKind.Remove ? primary : primary, enabled);
                if (_kind == ButtonKind.Remove)
                {
                    Rect glyph = r;
                    glyph.Inflate(-7, -7);
                    WorkflowDraw.Cross(dc, fore, glyph, 1.4);
                }
                else
                {
                    WorkflowDraw.Text(dc, this, _text, font, FontSize, r, fore, WorkflowText.Center);
                }

                break;
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = true;
        Focus();
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressed)
        {
            _pressed = false;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (new Rect(RenderSize).Contains(e.GetPosition(this)))
            {
                Activate();
            }

            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Enter or Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            Activate();
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    private void Activate()
    {
        if (IsEnabled)
        {
            Activated?.Invoke();
        }
    }
}
