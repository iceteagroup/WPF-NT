// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class DiffViewerTests : ModernTest
{
    public sealed class Customer
    {
        public string Company { get; set; } = string.Empty;

        public string Status { get; set; } = string.Empty;

        public string Owner { get; set; } = string.Empty;

        public string Region { get; set; } = string.Empty;
    }

    internal static DiffViewer Create()
    {
        var viewer = new DiffViewer
        {
            Text = "Customer changes",
            Caption = "Edited today by Maya Chen",
            AllowRevert = true,
            OldValue = new Customer { Company = "Northwind", Status = "Prospect", Owner = "Maya Chen", Region = "East" },
            NewValue = new Customer { Company = "Northwind Labs", Status = "Customer", Owner = "Maya Chen", Region = "West" },
        };
        viewer.Fields.Add(new DiffField { Name = "Company" });
        viewer.Fields.Add(new DiffField { Name = "Status" });
        viewer.Fields.Add(new DiffField { Name = "Owner" });
        viewer.Fields.Add(new DiffField { Name = "Region", AllowRevert = false });
        return viewer;
    }

    [Test]
    public void Defaults()
    {
        var viewer = new DiffViewer();
        Equal(true, viewer.ShowUnchanged);
        Equal(false, viewer.AllowRevert);
        Equal(string.Empty, viewer.Caption);
        Equal(DiffViewerMode.SideBySide, viewer.Mode);
        Equal(0, viewer.IgnoreFields.Length);
        Equal<object>(null, viewer.OldValue);
        Throws<System.ComponentModel.InvalidEnumArgumentException>(() => viewer.Mode = (DiffViewerMode)7);
    }

    [Test]
    public void ComparesFieldsClickRevertAndToggle()
    {
        DiffViewer viewer = Create();
        var window = Host(viewer, 620, 320);
        var events = new List<string>();
        viewer.FieldClick += (s, e) => events.Add("field:" + e.Field.Name + ":" + e.IsChanged);
        viewer.RevertClick += (s, e) => events.Add("revert:" + e.Field.Name + ":" + e.OldValue);
        Equal(4, viewer.DisplayedRowCount);
        True(viewer.GetRevertBounds(2).IsEmpty); // unchanged
        True(viewer.GetRevertBounds(3).IsEmpty); // AllowRevert = false

        void Click(Rect r)
        {
            Point p = PointIn(viewer, StepperTests.Center(r));
            window.Click(p.X, p.Y);
            DoEvents();
        }

        Click(viewer.GetFieldBounds(2));
        Click(viewer.GetRevertBounds(0));
        Equal("field:Owner:False,revert:Company:Northwind", string.Join(",", events));

        Click(viewer.GetToggleBounds());
        True(!viewer.ShowUnchanged);
        Equal(3, viewer.DisplayedRowCount);

        // Without Fields: every readable property, sorted; IgnoreFields filters.
        viewer.Fields.Clear();
        viewer.IgnoreFields = new[] { "Owner" };
        viewer.ShowUnchanged = true;
        Equal(3, viewer.DisplayedRowCount);

        // Dictionaries compare too.
        viewer.OldValue = new Dictionary<string, object> { ["A"] = 1, ["B"] = "x" };
        viewer.NewValue = new Dictionary<string, object> { ["A"] = 2, ["C"] = null };
        Equal(3, viewer.DisplayedRowCount);
        DoEvents();
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "DiffViewer", 660, 480, () =>
        {
            var panel = new StackPanel();
            DiffViewer side = Create();
            side.Margin = new Thickness(0, 0, 0, 12);
            DiffViewer inline = Create();
            inline.Mode = DiffViewerMode.Inline;
            inline.ShowUnchanged = false;
            inline.Width = 380;
            inline.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(side);
            panel.Children.Add(inline);
            return panel;
        });
    }
}
