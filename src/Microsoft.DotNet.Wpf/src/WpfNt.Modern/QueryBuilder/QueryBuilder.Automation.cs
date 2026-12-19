// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can do with a query builder and read from it (docs/MCP.md, "Actions", "Reading data"):
// explicit implementations, no new public members. Every edit is the user's: real clicks on the drawn buttons (+ Rule,
// + Group, ALL/ANY, ×), real clicks on the items of the field, comparison and value drop-downs, real typing into the value
// box (Enter commits). So RuleAdded, RuleRemoved and QueryChanged are raised as for the user.
public partial class QueryBuilder : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_group = PlatformAutomation.Parameter("group", typeof(string), "The group: its path of indexes (\"0\", \"0/1\"); none or \"root\": the top group.", required: false);
    private static readonly AutomationActionParameter s_rule = PlatformAutomation.Parameter("rule", typeof(int), "The rule's index in its group.");
    private static readonly AutomationActionParameter s_field = PlatformAutomation.Parameter("field", typeof(string), "The field: its name or its text.", required: false);
    private static readonly AutomationActionParameter s_operator = PlatformAutomation.Parameter("operator", typeof(string), "The comparison: Equal, NotEqual, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual, Contains, StartsWith, IsNull, IsNotNull, its text, or = != > >= < <=.", required: false);
    private static readonly AutomationActionParameter s_value = PlatformAutomation.Parameter("value", typeof(string), "The value (a number, true/false, yyyy-MM-dd, a choice).", required: false);

    private static readonly Dictionary<string, QueryOperator> s_operatorSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["="] = QueryOperator.Equal,
        ["=="] = QueryOperator.Equal,
        ["!="] = QueryOperator.NotEqual,
        ["<>"] = QueryOperator.NotEqual,
        [">"] = QueryOperator.GreaterThan,
        [">="] = QueryOperator.GreaterThanOrEqual,
        ["≥"] = QueryOperator.GreaterThanOrEqual,
        ["<"] = QueryOperator.LessThan,
        ["<="] = QueryOperator.LessThanOrEqual,
        ["≤"] = QueryOperator.LessThanOrEqual,
        ["starts with"] = QueryOperator.StartsWith,
        ["is null"] = QueryOperator.IsNull,
        ["is not null"] = QueryOperator.IsNotNull,
    };

    private static readonly AutomationActionTable s_queryActions = new(
        AutomationActionTable.Action<QueryBuilder>("add_rule", "Clicks + Rule in a group (RuleAdded), then sets the new rule's field, comparison and value when given.",
            [s_group, s_field, s_operator, s_value], (q, a) =>
        {
            string path = q.GroupPath(a);
            QueryGroup group = q.GroupAt(path);
            int before = group.Rules.Count;
            q.ClickEditor($"addRule:{path}", "+ Rule");
            if (group.Rules.Count != before + 1)
            {
                throw new AutomationException("no rule was added (the builder has no fields?)");
            }

            q.EditRule(path, group.Rules.Count - 1, a);
            return q.RuleResult(path, group.Rules.Count - 1);
        }),
        AutomationActionTable.Action<QueryBuilder>("set_rule", "Changes a rule as the user does: picks the field and the comparison in their drop-downs, types the value (Enter) or picks it.",
            [s_group, s_rule, s_field, s_operator, s_value], (q, a) =>
        {
            string path = q.GroupPath(a);
            int index = q.RuleIndex(path, a);
            q.EditRule(path, index, a);
            return q.RuleResult(path, index);
        }),
        AutomationActionTable.Action<QueryBuilder>("remove_rule", "Clicks a rule's × (RuleRemoved).", [s_group, s_rule], (q, a) =>
        {
            string path = q.GroupPath(a);
            int index = q.RuleIndex(path, a);
            q.ClickEditor($"rule:{path}:{index}:remove", "the rule's ×");
            return ModernInputsAutomation.Result(("expression", q.ToExpression()));
        }),
        AutomationActionTable.Action<QueryBuilder>("add_group", "Clicks + Group in a group: adds a nested group (up to MaxDepth).", [s_group], (q, a) =>
        {
            string path = q.GroupPath(a);
            QueryGroup group = q.GroupAt(path);
            q.ClickEditor($"addGroup:{path}", "+ Group");
            string added = (path.Length > 0 ? path + "/" : "") + (group.Groups.Count - 1).ToString(CultureInfo.InvariantCulture);
            return ModernInputsAutomation.Result(("group", added), ("expression", q.ToExpression()));
        }),
        AutomationActionTable.Action<QueryBuilder>("remove_group", "Clicks a nested group's ×.",
            [PlatformAutomation.Parameter("group", typeof(string), "The nested group's path (\"0\", \"0/1\").")], (q, a) =>
        {
            string path = q.GroupPath(a);
            if (path.Length == 0)
            {
                throw new AutomationException("the top group cannot be removed");
            }

            q.ClickEditor($"removeGroup:{path}", "the group's ×");
            return ModernInputsAutomation.Result(("expression", q.ToExpression()));
        }),
        AutomationActionTable.Action<QueryBuilder>("set_combinator", "Clicks ALL (AND) or ANY (OR) of a group.",
            [s_group, PlatformAutomation.Parameter("combinator", typeof(string), "all (and) or any (or).")], (q, a) =>
        {
            string path = q.GroupPath(a);
            QueryLogic logic = PlatformAutomation.RequiredText(a, "combinator").Trim().ToLowerInvariant() switch
            {
                "all" or "and" => QueryLogic.And,
                "any" or "or" => QueryLogic.Or,
                var other => throw new AutomationException($"'{other}' is not a combinator (all or any)"),
            };
            q.ClickEditor($"logic:{path}:{logic}", logic == QueryLogic.And ? "ALL" : "ANY");
            return ModernInputsAutomation.Result(("combinator", q.GroupAt(path).Logic.ToString()), ("expression", q.ToExpression()));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_queryActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_queryActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
    {
        var rules = new List<(string Group, int Index, QueryRule Rule, QueryLogic Logic)>();
        var groups = new List<object?>();
        void Walk(QueryGroup group, string path)
        {
            groups.Add(new Dictionary<string, object?>
            {
                ["group"] = path.Length == 0 ? "root" : path,
                ["combinator"] = CombinatorText(group.Logic),
                ["rules"] = group.Rules.Count,
                ["groups"] = group.Groups.Count,
            });
            for (int i = 0; i < group.Rules.Count; i++)
            {
                rules.Add((path, i, group.Rules[i], group.Logic));
            }

            for (int i = 0; i < group.Groups.Count; i++)
            {
                Walk(group.Groups[i], (path.Length > 0 ? path + "/" : "") + i.ToString(CultureInfo.InvariantCulture));
            }
        }

        Walk(root, "");
        return PlatformAutomation.RowsPage(rules, offset, limit, options, ["Group", "Rule", "Field", "Operator", "Value", "Combinator"],
            r =>
            {
                FilterField? field = Fields.FirstOrDefault(f => f.Name == r.Rule.Field);
                return [r.Group.Length == 0 ? "root" : r.Group, r.Index, field?.Text ?? r.Rule.Field, OperatorText(field, r.Rule.Operator), ValueText(field, r.Rule), CombinatorText(r.Logic)];
            },
            r => [r.Group, r.Index, r.Rule.Field, r.Rule.Operator.ToString(), r.Rule.Value, r.Logic.ToString()],
            new Dictionary<string, object?>
            {
                ["kind"] = "query",
                ["expression"] = ToExpression(),
                ["json"] = ToJson(),
                ["groups"] = groups.ToArray(),
                ["fields"] = Fields.Select(f => (object?)new Dictionary<string, object?> { ["name"] = f.Name, ["text"] = f.Text, ["type"] = f.Type.ToString() }).ToArray(),
            });
    }

    private string CombinatorText(QueryLogic logic) => logic == QueryLogic.And ? ControlText.Get("QueryBuilderDefaultAllText", AllText) : ControlText.Get("QueryBuilderDefaultAnyText", AnyText);

    private string OperatorText(FilterField? field, QueryOperator op)
        => field is null ? op.ToString() : Operators(field.Type).FirstOrDefault(o => o.Key == op.ToString()).Text ?? op.ToString();

    private string? ValueText(FilterField? field, QueryRule rule) => rule.Operator is QueryOperator.IsNull or QueryOperator.IsNotNull ? null
        : field?.Type == FilterFieldType.Boolean
            ? rule.Value == "true" ? ControlText.Get("QueryBuilderDefaultTrueText", TrueText) : ControlText.Get("QueryBuilderDefaultFalseText", FalseText)
            : rule.Value;

    private string GroupPath(IReadOnlyDictionary<string, object?> arguments)
    {
        string path = (PlatformAutomation.TextArgument(arguments, "group") ?? "").Trim().Trim('/');
        if (path.Equals("root", StringComparison.OrdinalIgnoreCase))
        {
            path = "";
        }

        GroupAt(path);
        return path;
    }

    private QueryGroup GroupAt(string path)
    {
        try
        {
            return ResolveGroup(path);
        }
        catch (ArgumentException)
        {
            throw new AutomationException($"the query has no group '{path}' (paths of indexes from the top group: \"0\", \"0/1\")");
        }
    }

    private int RuleIndex(string path, IReadOnlyDictionary<string, object?> arguments)
    {
        int index = PlatformAutomation.Int(arguments, "rule");
        int count = GroupAt(path).Rules.Count;
        return index >= 0 && index < count ? index : throw new AutomationException($"the rule {index} is out of range ({count} rules in the group)");
    }

    /// <summary>The editor of a focus key, rebuilt and laid out (the view rebuilds after each edit).</summary>
    private FrameworkElement Editor(string key, string what)
    {
        UpdateLayout();
        FrameworkElement? editor = GetEditor(key);
        if (editor is null)
        {
            throw new AutomationException($"{what} is not shown");
        }

        UpdateLayout();
        return editor;
    }

    private void ClickEditor(string key, string what)
    {
        if (!IsEnabled)
        {
            throw new AutomationException("the query builder is not enabled");
        }

        FrameworkElement editor = Editor(key, what);
        if (!editor.IsEnabled)
        {
            throw new AutomationException($"{what} is not enabled");
        }

        PlatformAutomation.Click(editor, twice: false);
        GetEditor(key); // the rebuild the click asked for
    }

    // An item of an editor's drop-down, chosen with real keys (the focused drop-down's Down and Up select, as the user's).
    private void ClickChoice(string key, string what, int index)
    {
        if (Editor(key, what) is not ComboBox select)
        {
            throw new AutomationException($"{what} is not a drop-down");
        }

        if (!select.IsEnabled || !select.IsVisible)
        {
            throw new AutomationException($"{what} is not shown or not enabled");
        }

        for (int i = 0; i <= select.Items.Count && select.SelectedIndex != index; i++)
        {
            System.Windows.Input.Key step = select.SelectedIndex < index ? System.Windows.Input.Key.Down : System.Windows.Input.Key.Up;
            ModernInputsAutomation.Press(select, step);
            if (GetEditor(key) is ComboBox rebuilt)
            {
                // The view rebuilt its editors after the edit: the new drop-down shows the choice.
                select = rebuilt;
            }
        }

        if (select.SelectedIndex != index)
        {
            throw new AutomationException($"{what} did not take the choice {index}");
        }
    }

    private void EditRule(string path, int index, IReadOnlyDictionary<string, object?> arguments)
    {
        string key = $"rule:{path}:{index}";
        if (PlatformAutomation.TextArgument(arguments, "field") is { Length: > 0 } fieldText)
        {
            int at = PlatformAutomation.IndexIn(Fields.ToList(), fieldText, f => f.Name.Equals(fieldText, StringComparison.OrdinalIgnoreCase) ? fieldText : f.Text, "field");
            ClickChoice(key + ":field", "the field drop-down", at);
        }

        QueryRule rule = GroupAt(path).Rules[index];
        FilterField field = Fields.FirstOrDefault(f => f.Name == rule.Field) ?? throw new AutomationException($"the rule's field '{rule.Field}' is not among the fields");
        if (PlatformAutomation.TextArgument(arguments, "operator") is { Length: > 0 } operatorText)
        {
            List<(string Key, string Text)> options = Operators(field.Type);
            string wanted = s_operatorSymbols.TryGetValue(operatorText.Trim(), out QueryOperator symbol) ? symbol.ToString() : operatorText.Trim();
            int at = options.FindIndex(o => o.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase) || o.Text.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                throw new AutomationException($"the {field.Type} field '{field.Text}' has no comparison '{operatorText}' ({string.Join(", ", options.Select(o => o.Key))})");
            }

            ClickChoice(key + ":operator", "the comparison drop-down", at);
        }

        if (PlatformAutomation.TextArgument(arguments, "value") is { } value)
        {
            rule = GroupAt(path).Rules[index];
            if (rule.Operator is QueryOperator.IsNull or QueryOperator.IsNotNull)
            {
                throw new AutomationException($"the comparison {rule.Operator} takes no value");
            }

            switch (field.Type)
            {
                case FilterFieldType.Boolean:
                {
                    string literal = PlatformAutomation.Bool(arguments, "value", false) ? "true" : "false";
                    ClickChoice(key + ":value", "the value drop-down", literal == "true" ? 0 : 1);
                    break;
                }

                case FilterFieldType.Choice:
                    ClickChoice(key + ":value", "the value drop-down", PlatformAutomation.IndexIn(field.Choices.ToList(), value, c => c, "choice"));
                    break;
                default:
                    if (!ValidValue(field, value))
                    {
                        throw new AutomationException($"'{value}' is not a valid value of the {field.Type} field '{field.Text}'");
                    }

                    if (Editor(key + ":value", "the value box") is not TextBox box)
                    {
                        throw new AutomationException("the value box is not shown");
                    }

                    ModernInputsAutomation.TypeReplacing(box, value, enter: true);
                    GetEditor(key);
                    break;
            }
        }
    }

    private Dictionary<string, object?> RuleResult(string path, int index)
    {
        QueryRule rule = GroupAt(path).Rules[index];
        return ModernInputsAutomation.Result(("group", path.Length == 0 ? "root" : path), ("rule", index), ("field", rule.Field), ("operator", rule.Operator.ToString()),
            ("value", rule.Value), ("expression", ToExpression()));
    }
}
