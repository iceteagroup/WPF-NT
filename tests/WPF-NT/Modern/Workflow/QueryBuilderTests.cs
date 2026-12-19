// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

public sealed class QueryBuilderTests : ModernTest
{
    internal static QueryBuilder Create()
    {
        var builder = new QueryBuilder();
        builder.Fields.Add(new FilterField("Name", "Name"));
        builder.Fields.Add(new FilterField("Amount", "Amount", FilterFieldType.Number));
        builder.Fields.Add(new FilterField("Status", "Status", FilterFieldType.Choice, new[] { "Open", "Won", "Lost" }));
        builder.Fields.Add(new FilterField("Closed", "Closed", FilterFieldType.Date));
        var root = new QueryGroup { Logic = QueryLogic.And };
        root.Rules.Add(new QueryRule("Status", QueryOperator.Equal, "Open"));
        root.Rules.Add(new QueryRule("Amount", QueryOperator.GreaterThan, "1000"));
        var nested = new QueryGroup { Logic = QueryLogic.Or };
        nested.Rules.Add(new QueryRule("Name", QueryOperator.Contains, "Corp"));
        nested.Rules.Add(new QueryRule("Closed", QueryOperator.IsNull));
        root.Groups.Add(nested);
        builder.Root = root;
        return builder;
    }

    [Test]
    public void ModelExpressionAndJson()
    {
        QueryBuilder builder = Create();
        Equal("([Status] = 'Open' AND [Amount] > 1000 AND ([Name] CONTAINS 'Corp' OR [Closed] IS NULL))", builder.ToExpression());
        string json = builder.ToJson();
        QueryBuilder copy = Create();
        copy.Root = new QueryGroup();
        copy.FromJson(json);
        Equal(builder.ToExpression(), copy.ToExpression());
        Throws<ArgumentException>(() => builder.Root.Rules.Add(new QueryRule("Amount", QueryOperator.Contains, "x")));
        Throws<ArgumentException>(() => builder.Root.Rules[1].Value = "abc");
        Equal("1000", builder.Root.Rules[1].Value);
        Equal(3, builder.MaxDepth);
        Equal(true, builder.ShowPreview);
        Throws<ArgumentOutOfRangeException>(() => builder.MaxDepth = 17);
    }

    private static void ClickEditor(HeadlessWindow window, FrameworkElement editor)
    {
        Point p = PointIn(editor, new Point(5, 5));
        window.Click(p.X, p.Y);
        DoEvents();
    }

    [Test]
    public void EditorsEditTheModel()
    {
        QueryBuilder builder = Create();
        HeadlessWindow window = Host(builder, 620, 520);
        int changes = 0;
        var added = new List<string>();
        var removed = new List<string>();
        builder.QueryChanged += (s, e) => changes++;
        builder.RuleAdded += (s, e) => added.Add(e.Rule.Field);
        builder.RuleRemoved += (s, e) => removed.Add(e.Rule.Field);

        // ANY on the root group.
        ClickEditor(window, builder.GetEditor("logic::Or"));
        Equal(QueryLogic.Or, builder.Root.Logic);

        // + Rule adds a rule on the first field; × removes it.
        ClickEditor(window, builder.GetEditor("addRule:"));
        Equal("Name", string.Join(",", added));
        Equal(3, builder.Root.Rules.Count);
        ClickEditor(window, builder.GetEditor("rule::2:remove"));
        Equal("Name", string.Join(",", removed));

        // The amount literal: invalid text is not committed; a valid number is committed on Enter.
        var amount = (TextBox)builder.GetEditor("rule::1:value");
        amount.Focus();
        amount.Text = "12x";
        window.Key(0x0D);
        DoEvents();
        Equal("1000", builder.Root.Rules[1].Value);
        amount = (TextBox)builder.GetEditor("rule::1:value");
        amount.Text = "2500";
        amount.Focus();
        window.Key(0x0D);
        DoEvents();
        Equal("2500", builder.Root.Rules[1].Value);
        True(builder.GetEditor("rule::1:value").IsKeyboardFocusWithin, "focus survives the rebuild");

        // The status choice through its ComboBox.
        var status = (ComboBox)builder.GetEditor("rule::0:value");
        status.SelectedIndex = 1;
        DoEvents();
        Equal("Won", builder.Root.Rules[0].Value);

        // The drop-down opens with a click; an item click selects it.
        status = (ComboBox)builder.GetEditor("rule::0:value");
        ClickEditor(window, status);
        True(status.IsDropDownOpen, "drop-down open");
        var lost = (ComboBoxItem)status.ItemContainerGenerator.ContainerFromIndex(2);
        HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind != WpfNt.Platform.Windowing.PlatformWindowKind.TopLevel && w.IsVisible);
        Point item = PointIn(lost, new Point(10, 8));
        popup.Click(item.X, item.Y);
        DoEvents();
        Equal("Lost", builder.Root.Rules[0].Value);

        // Changing the comparison of the nested text rule.
        var comparison = (ComboBox)builder.GetEditor("rule:0:0:operator");
        comparison.SelectedIndex = comparison.Items.IndexOf("starts with");
        DoEvents();
        Equal(QueryOperator.StartsWith, builder.Root.Groups[0].Rules[0].Operator);

        // + Group is disabled at MaxDepth.
        builder.MaxDepth = 1;
        DoEvents();
        True(!builder.GetEditor("addGroup:0").IsEnabled);
        True(builder.GetEditor("addGroup:").IsEnabled);
        True(changes >= 6, changes.ToString());
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "QueryBuilder", 660, 480, Create, interact: (window, control) =>
        {
            DoEvents();
            ((TextBox)((QueryBuilder)control).GetEditor("rule::1:value")).Text = "12x";
            DoEvents();
        });
    }
}
