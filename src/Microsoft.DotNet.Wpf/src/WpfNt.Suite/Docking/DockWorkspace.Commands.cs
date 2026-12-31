// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace System.Windows.Controls.Suite;

// The menu of a pane, the list of the tabs and the keys.
public partial class DockWorkspace
{
    /// <summary>Opens the menu of a pane at its caption or tab.</summary>
    public void ShowPaneMenu(DockPane pane)
    {
        Check(pane);
        if (pane.Group?.View is { } view)
        {
            FrameworkElement at = !view.Node.IsDocuments ? view.MenuButton : view.MadeTabs.TryGetValue(pane, out DockTab? tab) ? tab : view;
            ShowPaneMenu(pane, at);
        }
    }

    /// <summary>Opens the menu of a pane below an element, or at the mouse.</summary>
    internal void ShowPaneMenu(DockPane pane, FrameworkElement? below)
    {
        ContextMenu menu = NewMenu(below);
        BuildPaneMenu(menu, pane);
        DockPaneMenuEventArgs args = new(pane, menu);
        OnPaneMenuOpening(args);
        if (!args.Cancel && menu.Items.Count > 0)
        {
            menu.IsOpen = true;
        }
    }

    private ContextMenu NewMenu(FrameworkElement? below)
    {
        if (_menu is { IsOpen: true } open)
        {
            open.IsOpen = false;
        }

        // Its target gives it the theme and the reading direction.
        return _menu = new ContextMenu { PlacementTarget = below ?? this, Placement = below is null ? PlacementMode.MousePoint : PlacementMode.Bottom };
    }

    private void BuildPaneMenu(ContextMenu menu, DockPane pane)
    {
        void Add(string name, bool enabled, Action run, bool isChecked = false, MenuItem? parent = null, string? keys = null)
        {
            MenuItem item = new() { Header = SuiteText.Get("Dock_" + name), Name = name, IsEnabled = enabled, IsChecked = isChecked, InputGestureText = ShortcutsEnabled ? keys ?? string.Empty : string.Empty };
            item.Click += (_, _) =>
            {
                if (pane.Workspace == this)
                {
                    run();
                }
            };
            (parent?.Items ?? menu.Items).Add(item);
        }

        void Then(Action change)
        {
            change();
            if (pane.Workspace == this && pane.State is not (DockPaneState.Hidden or DockPaneState.AutoHidden))
            {
                Activate(pane);
            }
        }

        bool tool = pane.Kind == DockPaneKind.Tool;
        bool movable = AllowDragging && pane.AllowedPlaces != DockPlaces.None;
        DockGroupNode? group = pane.Group;
        Add("Float", movable && pane.State != DockPaneState.Floating && pane.Allows(DockPlaces.Floating), () => Then(() => Float(pane)));
        Add("Dock", movable && pane.State != DockPaneState.Docked, () => Then(() => DockBack(pane)));
        if (tool)
        {
            MenuItem to = new() { Header = SuiteText.Get("Dock_MoveTo"), Name = "MoveTo", IsEnabled = movable };
            Add("Left", pane.Allows(DockPlaces.Left), () => Then(() => DockToEdge(pane, DockEdge.Left)), parent: to);
            Add("Top", pane.Allows(DockPlaces.Top), () => Then(() => DockToEdge(pane, DockEdge.Top)), parent: to);
            Add("Right", pane.Allows(DockPlaces.Right), () => Then(() => DockToEdge(pane, DockEdge.Right)), parent: to);
            Add("Bottom", pane.Allows(DockPlaces.Bottom), () => Then(() => DockToEdge(pane, DockEdge.Bottom)), parent: to);
            Add("Documents", pane.Allows(DockPlaces.Documents), () => Then(() => DockAsDocument(pane)), parent: to);
            menu.Items.Add(to);
            Add("AutoHide", movable && pane.State is DockPaneState.Docked or DockPaneState.AutoHidden && group is not { IsDocuments: true } && pane.Allows(DockPlaces.AutoHide),
                () => Then(() =>
                {
                    if (pane.State == DockPaneState.AutoHidden)
                    {
                        PinGroup(pane);
                    }
                    else if (pane.Group is { } now)
                    {
                        AutoHideGroup(now);
                    }
                }), pane.State == DockPaneState.AutoHidden);
        }

        if (group is { IsDocuments: true } && group.Panes.Count > 1)
        {
            menu.Items.Add(new Separator());
            Add("SplitRight", movable, () => Split(DockEdge.Right));
            Add("SplitDown", movable, () => Split(DockEdge.Bottom));
        }

        void Split(DockEdge edge) => Then(() =>
        {
            if (pane.Group is { Panes.Count: > 1 } now)
            {
                MoveBeside([pane], null, now, edge, 0);
            }
        });

        if (WindowOf(pane) is { } window)
        {
            Add("Maximize", true, () => window.Maximized = !window.Maximized, window.Maximized);
        }

        menu.Items.Add(new Separator());
        Add("Close", pane.CanClose, () => Close(pane), keys: tool ? "Shift+Esc" : "Ctrl+F4");
        if (group is { IsDocuments: true })
        {
            Add("CloseOthers", Panes.Any(p => p != pane && p.CanClose && p.Group is { IsDocuments: true }), () => CloseDocuments(pane));
            Add("CloseAll", Panes.Any(p => p.CanClose && p.Group is { IsDocuments: true }), () => CloseDocuments());
        }
    }

    /// <summary>All tabs of a group, in the order of their titles.</summary>
    internal void ShowTabList(DockGroupView view, FrameworkElement below)
    {
        ContextMenu menu = NewMenu(below);
        foreach (DockPane pane in view.Node.Panes.OrderBy(p => p.Text, StringComparer.CurrentCultureIgnoreCase))
        {
            MenuItem item = new() { Header = pane.Text.Replace("_", "__", StringComparison.Ordinal), IsChecked = pane == view.Node.Selected };
            if (pane.Image is { } image)
            {
                item.Icon = new Image { Source = image, Width = 16, Height = 16 };
            }

            item.Click += (_, _) =>
            {
                if (pane.Workspace == this)
                {
                    Activate(pane);
                }
            };
            menu.Items.Add(item);
        }

        menu.MaxHeight = Math.Max(200, SystemParameters.PrimaryScreenHeight / 2);
        menu.IsOpen = true;
    }

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && ProcessKey(e))
        {
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // Here and not above: a control in the pane has Escape first, to close its list for example.
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && _flyout.IsKeyboardFocusWithin)
        {
            LeaveFlyout();
            e.Handled = true;
        }
    }

    /// <summary>The keys of the workspace, from it and from its floating windows.</summary>
    internal bool ProcessKey(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = e.KeyboardDevice.Modifiers;
        if (key == Key.Escape && (modifiers & ~ModifierKeys.Control) == 0)
        {
            if (Drag is { } drag)
            {
                drag.Cancel();
                return true;
            }

            if (_surface.CancelDrag() || _windows.Exists(w => w.Surface.CancelDrag()))
            {
                return true;
            }
        }

        if (!ShortcutsEnabled)
        {
            return false;
        }

        switch (key, modifiers)
        {
            case (Key.Tab, ModifierKeys.Control):
                return Navigate(forward: true);
            case (Key.Tab, ModifierKeys.Control | ModifierKeys.Shift):
                return Navigate(forward: false);
            case (Key.F4, ModifierKeys.Control) when ActiveDocument is { CanClose: true } document:
                Close(document);
                return true;
            case (Key.Escape, ModifierKeys.Shift) when ActivePane is { Kind: DockPaneKind.Tool, CanClose: true } tool:
                Close(tool);
                return true;
            case (Key.OemMinus or Key.Subtract, ModifierKeys.Alt) when ActivePane is { IsShown: true } pane:
                ShowPaneMenu(pane);
                return true;
            case (Key.Left, ModifierKeys.Alt | ModifierKeys.Shift):
                return Resize(DockEdge.Left);
            case (Key.Right, ModifierKeys.Alt | ModifierKeys.Shift):
                return Resize(DockEdge.Right);
            case (Key.Up, ModifierKeys.Alt | ModifierKeys.Shift):
                return Resize(DockEdge.Top);
            case (Key.Down, ModifierKeys.Alt | ModifierKeys.Shift):
                return Resize(DockEdge.Bottom);
            default:
                return false;
        }
    }

    /// <summary>Whether a group is still shown: a click can have changed the arrangement.</summary>
    internal bool IsAncestorOrFloating(DockGroupView view) => view.Node.View == view;

    private bool Resize(DockEdge direction) => ActivePane?.Group is { View.Surface: { } surface } group && surface.ResizeGroup(group, direction);

    private bool Navigate(bool forward)
    {
        if (_navigator is null)
        {
            if (RecentPanes.Count < 2 || !IsVisible)
            {
                return false;
            }

            _navigator = new DockNavigator(this);
            _frame.Children.Add(_navigator);
            _navigator.UpdateLayout();
            _navigator.Focus();
        }

        _navigator?.Step(forward);
        return true;
    }

    internal void CloseNavigator()
    {
        if (_navigator is { } navigator)
        {
            _navigator = null;
            _frame.Children.Remove(navigator);
        }
    }
}
