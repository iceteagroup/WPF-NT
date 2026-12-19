// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

public sealed class ActionCardTests : ModernTest
{
    internal static ActionCard Create(string title, ActionCardTone tone, string badge, ActionCardTone badgeTone, bool primary)
    {
        var card = new ActionCard
        {
            Title = title,
            Description = "Review the roadmap and approve the next milestone.",
            Meta = "Product · Updated today",
            Icon = "icon-calendar",
            IconTone = tone,
            Badge = badge,
            BadgeTone = badgeTone,
            Elevation = ActionCardElevation.Raised,
        };
        card.Actions.Add(new CardAction { Text = primary ? "Review" : "Open", Primary = primary, Name = "open" });
        return card;
    }

    private sealed class CountingCommand : ICommand
    {
        public int Count;

        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter) => Count += parameter is int i ? i : 1;
    }

    [Test]
    public void Defaults()
    {
        var card = new ActionCard();
        Equal(string.Empty, card.Title);
        Equal(ActionCardTone.Primary, card.IconTone);
        Equal(ActionCardTone.Neutral, card.BadgeTone);
        Equal(ActionCardElevation.Flat, card.Elevation);
        Equal(false, card.Selectable);
        Equal(false, card.Selected);
        card.Title = null;
        Equal(string.Empty, card.Title);
        Throws<System.ComponentModel.InvalidEnumArgumentException>(() => card.BadgeTone = (ActionCardTone)42);
    }

    [Test]
    public void HeaderTogglesSelectionAndActionsRaiseEvents()
    {
        ActionCard card = Create("Quarterly planning", ActionCardTone.Primary, "In review", ActionCardTone.Warning, primary: true);
        card.Selectable = true;
        card.Actions.Add(new CardAction { Text = "Later", Enabled = false });
        var command = new CountingCommand();
        card.Command = command;
        card.CommandParameter = 10;
        var window = Host(card, 520, 140);
        int clicks = 0, selectionChanges = 0;
        var actions = new List<string>();
        card.Click += (s, e) => clicks++;
        card.SelectedChanged += (s, e) => selectionChanges++;
        card.ActionClick += (s, e) => actions.Add(e.Action.Name + e.Index);

        Rect header = card.GetHeaderBounds();
        Point p = PointIn(card, new Point(header.X + 60, header.Y + 10));
        window.Click(p.X, p.Y);
        DoEvents();
        True(card.Selected);
        Equal(1, clicks);
        Equal(1, selectionChanges);
        Equal(10, command.Count);

        p = PointIn(card, StepperTests.Center(card.GetActionBounds(0)));
        window.Click(p.X, p.Y);
        p = PointIn(card, StepperTests.Center(card.GetActionBounds(1))); // disabled
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("open0", string.Join(",", actions));
        Equal(1, clicks);

        // Keyboard: Home focuses the header, Enter toggles again, Tab moves to the action, Space invokes it.
        True(card.IsKeyboardFocused);
        window.Key(0x24);
        window.Key(0x0D);
        DoEvents();
        True(!card.Selected);
        window.Key(0x09);
        window.Key(0x20);
        DoEvents();
        Equal("open0,open0", string.Join(",", actions));
    }

    [Test]
    public void HostsContent()
    {
        ActionCard card = Create("With content", ActionCardTone.Success, "", ActionCardTone.Neutral, primary: false);
        var box = new TextBox { Text = "Notes", Height = 28 };
        card.Content = box;
        Host(new StackPanel { Children = { card } }, 520, 220);
        Point origin = box.TranslatePoint(new Point(0, 0), card);
        True(origin.Y > card.GetHeaderBounds().Bottom, origin.ToString());
        True(card.ActualHeight > 108, card.ActualHeight.ToString());
        card.Content = null;
        Equal<object>(null, System.Windows.Media.VisualTreeHelper.GetParent(box));
        DoEvents();
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "ActionCard", 640, 300, () =>
        {
            var panel = new StackPanel();
            ActionCard a = Create("Quarterly planning", ActionCardTone.Primary, "In review", ActionCardTone.Warning, primary: true);
            a.Height = 112;
            a.Margin = new Thickness(0, 0, 0, 12);
            ActionCard b = Create("Design handoff", ActionCardTone.Success, "Ready", ActionCardTone.Success, primary: false);
            b.Description = "The new customer workspace is ready for development.";
            b.Meta = "Design · 8 screens";
            b.Selectable = true;
            b.Selected = true;
            b.Height = 112;
            panel.Children.Add(a);
            panel.Children.Add(b);
            return panel;
        });
    }
}
