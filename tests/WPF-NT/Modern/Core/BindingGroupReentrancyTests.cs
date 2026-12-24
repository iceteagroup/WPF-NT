// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfNt.Modern.Tests;

/// <summary>Bindings that leave their <see cref="BindingGroup"/> while the group works.</summary>
public sealed class BindingGroupReentrancyTests : ModernTest
{
    [Test]
    public void CommitEdit_WorksWhenASourcePropertyRemovesBindings()
    {
        var group = new BindingGroup();
        var source = new Source();
        var panel = new StackPanel { BindingGroup = group, DataContext = source };
        var boxes = new TextBox[4];
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i] = new TextBox();
            boxes[i].SetBinding(TextBox.TextProperty, new Binding("P" + i));
            panel.Children.Add(boxes[i]);
        }

        Host(panel, 200, 200);
        Equal(4, group.BindingExpressions.Count);
        group.BeginEdit();
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i].Text = "new" + i;
        }

        // The group updates the sources from the last binding to the first.
        source.Changed = () =>
        {
            source.Changed = null;
            BindingOperations.ClearBinding(boxes[1], TextBox.TextProperty);
            BindingOperations.ClearBinding(boxes[2], TextBox.TextProperty);
            BindingOperations.ClearBinding(boxes[3], TextBox.TextProperty);
        };
        True(group.CommitEdit());
        Equal("new0", source.P0);
        Equal(null, source.P1);
        Equal(null, source.P2);
        Equal("new3", source.P3);
        Equal(1, group.BindingExpressions.Count);
    }

    [Test]
    public void CommitEdit_WorksWhenAValidationRuleRemovesBindings()
    {
        foreach (ValidationStep step in new[] { ValidationStep.RawProposedValue, ValidationStep.ConvertedProposedValue, ValidationStep.UpdatedValue })
        {
            var group = new BindingGroup();
            var source = new Source();
            var panel = new StackPanel { BindingGroup = group, DataContext = source };
            var boxes = new TextBox[3];
            var rule = new Rule(step);
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i] = new TextBox();
                boxes[i].SetBinding(TextBox.TextProperty, new Binding("P" + i) { ValidationRules = { rule } });
                panel.Children.Add(boxes[i]);
            }

            Host(panel, 200, 200);
            foreach (TextBox box in boxes)
            {
                box.Text = "new";
            }

            rule.Run = () =>
            {
                rule.Run = null;
                BindingOperations.ClearBinding(boxes[1], TextBox.TextProperty);
                BindingOperations.ClearBinding(boxes[2], TextBox.TextProperty);
            };
            True(group.CommitEdit());
            Equal("new", source.P0);
            CloseWindows();
        }
    }

    public sealed class Source
    {
        private string _p3;

        public Action Changed { get; set; }

        public string P0 { get; set; }

        public string P1 { get; set; }

        public string P2 { get; set; }

        public string P3
        {
            get => _p3;
            set
            {
                _p3 = value;
                Changed?.Invoke();
            }
        }
    }

    private sealed class Rule : ValidationRule
    {
        public Rule(ValidationStep step) : base(step, validatesOnTargetUpdated: false)
        {
        }

        public Action Run { get; set; }

        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
            Run?.Invoke();
            return ValidationResult.ValidResult;
        }
    }
}
