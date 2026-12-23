// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using WpfNt.Platform;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="DataGrid"/> whose SelectedItem binding does not take the selected item, with a screen reader running.</summary>
public sealed class DataGridRejectedSelectionTests : ModernTest
{
    [Test]
    public void SelectingARow_DoesNotThrow_WhenTheBindingRejectsIt()
    {
        IPlatformAutomationEvents previous = PlatformServices.AutomationEvents;
        PlatformServices.AutomationEvents = new Listener();
        try
        {
            var grid = new DataGrid { IsReadOnly = true, ItemsSource = new[] { new Row("a"), new Row("b") } };
            grid.SetBinding(DataGrid.SelectedItemProperty, new Binding(nameof(Source.Selected)) { Source = new Source(), Mode = BindingMode.TwoWay });
            var window = Host(grid, 200, 150);
            _ = UIElementAutomationPeer.CreatePeerForElement(grid);
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(1);
            var p = CenterOf(row);
            window.MouseMove(p.X - 80, p.Y);
            window.MouseDown(p.X - 80, p.Y);
            window.MouseUp(p.X - 80, p.Y);
            DoEvents();
        }
        finally
        {
            PlatformServices.AutomationEvents = previous;
        }
    }

    public sealed record Row(string Name);

    public sealed class Source
    {
        public object Selected
        {
            get => null;
            set { }
        }
    }

    private sealed class Listener : IPlatformAutomationEvents
    {
        public bool IsListening(int automationEvent) => true;

        public void OnAutomationEvent(object peer, int automationEvent, string text)
        {
        }

        public void OnPropertyChanged(object peer, int propertyId, object oldValue, object newValue)
        {
        }
    }
}
