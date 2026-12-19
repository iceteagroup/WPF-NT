// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Markup;

namespace WpfNt.Modern.Tests;

/// <summary>Hot reload of views written in fluent markup.</summary>
public sealed class MarkupHotReloadTests : ModernTest
{
    private sealed class Model
    {
        public string Name { get; set; } = "Ada";
    }

    private sealed class View : UserControl, IMarkupView
    {
        public static string Caption = "Save";
        public readonly Model Model = new();
        public int Builds;

        public View() => Build();

        public void Build()
        {
            Builds++;
            this.DataContext(Model).Content(new StackPanel().Children(
                new TextBox().Name("NameBox").Bind((Model m) => m.Name),
                new Button().Name("SaveButton").Text(Caption)));
        }
    }

    [Test]
    public void AppliedChangesRebuildShownViewsAndKeepTheData()
    {
        var view = new View();
        Host(view, 300, 160);
        var before = (Button)((StackPanel)view.Content).Children[1];
        view.Model.Name = "Grace";
        View.Caption = "Store";
        Type[] updated = null;
        Action<Type[]> onUpdated = t => updated = t;
        MarkupHotReload.Updated += onUpdated;
        try
        {
            MarkupHotReload.UpdateApplication(new[] { typeof(View) });
            DoEvents();
        }
        finally
        {
            MarkupHotReload.Updated -= onUpdated;
            View.Caption = "Save";
        }

        var panel = (StackPanel)view.Content;
        Equal(2, view.Builds);
        True(!ReferenceEquals(before, panel.Children[1]), "new elements");
        Equal("Store", (string)((Button)panel.Children[1]).Content);
        Equal("Grace", ((TextBox)panel.Children[0]).Text);
        Equal(typeof(View), updated?[0]);
        Throws<ArgumentException>(() => MarkupHotReload.Rebuild(new Border()));
        CloseWindows();
    }
}
