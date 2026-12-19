// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using RelayCrm.Controls;
using RelayCrm.ViewModels;
using AppField = RelayCrm.Services.FilterField;
using AppFieldType = RelayCrm.Services.FilterFieldType;
using AppOperator = RelayCrm.Services.FilterOperator;
using AppQuery = RelayCrm.Services.FilterQuery;
using AppRule = RelayCrm.Services.FilterRule;

namespace RelayCrm.Dialogs;

/// <summary>
/// The advanced filter's window. The QueryBuilder edits its own query model; the code-behind maps it to and from the
/// view model's <see cref="AppQuery"/> (the filter the lists apply), as the Wisej dialog does.
/// </summary>
public partial class FilterDialog : DialogWindow
{
    private FilterViewModel _model;
    private bool _syncing;

    public FilterDialog()
    {
        InitializeComponent();
        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= Model_PropertyChanged;
            }

            _model = e.NewValue as FilterViewModel;
            if (_model is null)
            {
                return;
            }

            // Changing the fields changes the builder's query: not a change of the view model's.
            _syncing = true;
            try
            {
                builder.Fields.Clear();
                foreach (AppField field in _model.Fields)
                {
                    builder.Fields.Add(new System.Windows.Controls.FilterField(field.Name, field.Caption, ToBuilder(field.Type), field.Choices));
                }
            }
            finally
            {
                _syncing = false;
            }

            _model.PropertyChanged += Model_PropertyChanged;
            Load(_model.Query);
        };
    }

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FilterViewModel.Query) && !_syncing)
        {
            Load(_model.Query);
        }
    }

    private void Load(AppQuery query)
    {
        _syncing = true;
        try
        {
            var root = new System.Windows.Controls.QueryGroup { Logic = query.MatchAll ? System.Windows.Controls.QueryLogic.And : System.Windows.Controls.QueryLogic.Or };
            foreach (AppRule rule in query.Rules)
            {
                root.Rules.Add(new System.Windows.Controls.QueryRule(rule.Field.Name, ToBuilder(rule.Operator), rule.Value ?? ""));
            }

            builder.Root = root;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void builder_QueryChanged(object sender, EventArgs e)
    {
        if (_syncing || _model is null)
        {
            return;
        }

        System.Windows.Controls.QueryGroup root = builder.Root;
        var query = new AppQuery { MatchAll = root.Logic == System.Windows.Controls.QueryLogic.And };
        foreach (System.Windows.Controls.QueryRule rule in root.Rules)
        {
            if (_model.Fields.FirstOrDefault(f => f.Name == rule.Field) is { } field)
            {
                query.Rules.Add(new AppRule { Field = field, Operator = FromBuilder(rule.Operator), Value = rule.Value });
            }
        }

        _syncing = true;
        try
        {
            _model.Query = query;
        }
        finally
        {
            _syncing = false;
        }
    }

    private static System.Windows.Controls.FilterFieldType ToBuilder(AppFieldType type) => type switch
    {
        AppFieldType.Number => System.Windows.Controls.FilterFieldType.Number,
        AppFieldType.Date => System.Windows.Controls.FilterFieldType.Date,
        AppFieldType.Choice => System.Windows.Controls.FilterFieldType.Choice,
        _ => System.Windows.Controls.FilterFieldType.Text,
    };

    private static System.Windows.Controls.QueryOperator ToBuilder(AppOperator op) => op switch
    {
        AppOperator.IsEmpty => System.Windows.Controls.QueryOperator.IsNull,
        AppOperator.IsNotEmpty => System.Windows.Controls.QueryOperator.IsNotNull,
        _ => Enum.Parse<System.Windows.Controls.QueryOperator>(op.ToString()),
    };

    private static AppOperator FromBuilder(System.Windows.Controls.QueryOperator op) => op switch
    {
        System.Windows.Controls.QueryOperator.IsNull => AppOperator.IsEmpty,
        System.Windows.Controls.QueryOperator.IsNotNull => AppOperator.IsNotEmpty,
        _ => Enum.Parse<AppOperator>(op.ToString()),
    };
}
