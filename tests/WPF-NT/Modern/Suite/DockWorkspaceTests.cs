// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Suite;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>The docking workspace: moving panes from code and with the mouse, keys, layouts, windows, documents from a collection, automation.</summary>
public sealed class DockWorkspaceTests : ModernTest
{
    private const int Tab = 0x09, Enter = 0x0D, Control = 0xA2, Escape = 0x1B, Right = 0x27, F4 = 0x73, Minus = 0xBD;

    /// <summary>A workspace in a window, with the panes of an editor.</summary>
    private sealed class Desk
    {
        internal readonly DockWorkspace Workspace = new();
        internal HeadlessWindow Window;

        internal Window Main => System.Windows.Window.GetWindow(Workspace);

        internal DockPane Tool(string name, DockEdge edge = DockEdge.Left, DockPaneState state = DockPaneState.Docked)
        {
            DockPane pane = new(name, new TextBox { AcceptsReturn = true, BorderThickness = default }) { LayoutName = name, Edge = edge, State = state };
            Workspace.Panes.Add(pane);
            return pane;
        }

        internal DockPane Doc(string name) => Workspace.Panes.AddDocument(name, name, new TextBox { AcceptsReturn = true, BorderThickness = default });

        internal DockPane this[string name] => Workspace.Panes[name];

        internal void Resize(double width, double height)
        {
            Main.Width = width;
            Main.Height = height;
            DoEvents();
        }
    }

    private Desk Create(bool show = true, bool dark = false, bool fill = true, double width = 900, double height = 600)
    {
        Desk host = new();
        if (fill)
        {
            host.Tool("files");
            host.Tool("search");
            host.Tool("log", DockEdge.Bottom);
            host.Tool("properties", DockEdge.Right);
            host.Doc("a");
            host.Doc("b");
            host.Doc("c");
        }

        if (show)
        {
            host.Window = Host(host.Workspace, width, height, dark);
        }

        return host;
    }

    private static HeadlessWindow WindowOf(Visual element)
    {
        IntPtr handle = ((HwndSource)PresentationSource.FromVisual(element)).Handle;
        return Windowing.Windows.Last(w => w.Handle == handle);
    }

    private static Point ToScreen(FrameworkElement element, Point p) => element.PointToScreen(p);

    private static void Down(FrameworkElement element, Point p, PointerButton button = PointerButton.Left)
    {
        HeadlessWindow window = WindowOf(element);
        Point at = PointIn(element, p);
        window.MouseMove(at.X, at.Y);
        window.MouseDown(at.X, at.Y, button);
        DoEvents();
    }

    private static void Click(FrameworkElement element, Point p, PointerButton button = PointerButton.Left)
    {
        Down(element, p, button);
        if (PresentationSource.FromVisual(element) is not null)
        {
            Point at = PointIn(element, p);
            WindowOf(element).MouseUp(at.X, at.Y, button);
            DoEvents();
        }
    }

    private static void Click(FrameworkElement element) => Click(element, Middle(new Rect(element.RenderSize)));

    /// <summary>Moves the mouse to a point of the screen, as the window that has the capture gets it.</summary>
    private static void MoveTo(FrameworkElement source, Point screen, bool up = false)
    {
        if (PresentationSource.FromVisual(source) is null)
        {
            return;
        }

        HeadlessWindow window = WindowOf(source);
        window.MouseMove(screen.X - window.ScreenPosition.X, screen.Y - window.ScreenPosition.Y);
        if (up)
        {
            // The window may have moved with the mouse.
            window.MouseUp(screen.X - window.ScreenPosition.X, screen.Y - window.ScreenPosition.Y);
        }

        DoEvents();
    }

    private static void Press(HeadlessWindow window, int key, KeyModifiers modifiers = KeyModifiers.None)
    {
        window.Key(key, modifiers);
        DoEvents();
    }

    private static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static DockGroupView View(DockPane pane) => pane.Group.View;

    private static Rect TabOf(DockPane pane) => View(pane).Tabs[pane.Group.Panes.IndexOf(pane)];

    private static Point TabPoint(DockPane pane) => new(TabOf(pane).X + 12, TabOf(pane).Y + TabOf(pane).Height / 2);

    private static Point MiddleOnScreen(DockPane pane) => ToScreen(View(pane), Middle(new Rect(View(pane).RenderSize)));

    private static int s_presses;
    private static bool s_quick;

    /// <summary>Hides ModernTest.DoEvents: the random moves need the work done, not the frames drawn.</summary>
    private static new void DoEvents()
    {
        if (!s_quick)
        {
            ModernTest.DoEvents();
            return;
        }

        System.Windows.Threading.DispatcherFrame frame = new();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    /// <summary>Drags a tab (or the caption) out and over a point; the drag is left open.</summary>
    private static DockGroupView DragTo(DockPane pane, Point screen, bool caption = false)
    {
        DockGroupView view = View(pane);
        // Not where the last press was: that would be a double click.
        Point start = (caption ? new Point(20, 8) : TabPoint(pane)) + new Vector(s_presses++ % 2 * 6, 0);
        Down(view, start);
        MoveTo(view, ToScreen(view, new Point(start.X + 30, start.Y + 60)));
        MoveTo(view, screen);
        return view;
    }

    private static Point GuidePoint(DockWorkspace workspace, DockDrag.Action action, DockEdge edge = default)
    {
        DockDrag.Guide guide = workspace.Drag.Guides.Single(g => g.Target.Action == action && (action == DockDrag.Action.Tab || g.Target.Edge == edge));
        return ToScreen(workspace.Drag.OverSurface, Middle(guide.Bounds));
    }

    private static void Sequence<T>(IEnumerable<T> actual, params T[] expected) => Equal(string.Join(", ", expected), string.Join(", ", actual));

    private static T Single<T>(IEnumerable<T> items)
    {
        T[] all = [.. items];
        Equal(1, all.Length);
        return all[0];
    }

    private static bool Contains(Rect outer, Rect inner) => inner.Left >= outer.Left - 0.01 && inner.Top >= outer.Top - 0.01 && inner.Right <= outer.Right + 0.01 && inner.Bottom <= outer.Bottom + 0.01;

    /// <summary>The tree, the elements and the states of the panes say the same.</summary>
    private static void Verify(DockWorkspace workspace)
    {
        workspace.UpdateLayout();
        HashSet<DockPane> seen = [];
        foreach (DockSurface surface in workspace.FloatingWindows.Select(w => w.Surface).Prepend(workspace.Surface))
        {
            foreach (DockGroupNode group in surface.Groups)
            {
                Equal(group.IsShown, group.View is not null);
                foreach (DockPane pane in group.Panes)
                {
                    string name = pane.LayoutName;
                    True(seen.Add(pane), name + " is in two groups");
                    True(group == pane.Group, name);
                    True(workspace == pane.Parent, name + " inherits from the workspace");
                    Equal(surface.FloatingWindow is null ? DockPaneState.Docked : DockPaneState.Floating, pane.State);
                    True(group.IsDocuments || pane.Kind == DockPaneKind.Tool, name);
                    True(pane.HomeGroup is null || surface.FloatingWindow is not null, name);
                    if (pane == group.Selected)
                    {
                        True(pane.Host is not null && pane.Host.Parent == group.View && pane.Host.Visibility == Visibility.Visible, name + " is shown");
                    }
                    else
                    {
                        True(pane.Host is null || (pane.Host.Parent == group.View && pane.Host.Visibility != Visibility.Visible), name + " is behind");
                    }
                }

                foreach (DockPane pane in group.Absent)
                {
                    True(group == pane.HomeGroup && pane.State != DockPaneState.Docked, pane.LayoutName);
                }

                True(group.Panes.Count == 0 || group.Panes.Contains(group.Selected), "the selected tab");
                if (group.IsShown)
                {
                    True(surface == group.View.Parent);
                    True(group.Bounds.IsEmpty || Contains(new Rect(surface.SurfaceSize), group.Bounds), $"{group.Bounds} in {surface.SurfaceSize}");
                    if (surface.IsVisible && surface.IsArrangeValid)
                    {
                        Point at = group.View.TranslatePoint(default, surface);
                        Point corner = group.View.FlowDirection == FlowDirection.RightToLeft ? new Point(at.X - group.View.ActualWidth, at.Y) : at;
                        True(Math.Abs(corner.X - group.Bounds.X) < 0.6 && Math.Abs(corner.Y - group.Bounds.Y) < 0.6, $"the element at {corner} for {group.Bounds}");
                    }
                }
            }

            DockGroupNode[] shown = [.. surface.Groups.Where(g => g.IsShown)];
            for (int i = 0; i < shown.Length; i++)
            {
                for (int j = i + 1; j < shown.Length; j++)
                {
                    Rect both = Rect.Intersect(shown[i].Bounds, shown[j].Bounds);
                    True(both.IsEmpty || both.Width < 0.01 || both.Height < 0.01, "two groups overlap");
                }
            }
        }

        foreach (DockPane pane in workspace.Panes)
        {
            True(workspace == pane.Workspace);
            bool isShown = pane.State is DockPaneState.Docked or DockPaneState.Floating;
            Equal(isShown, seen.Contains(pane));
            Equal(pane.State == DockPaneState.AutoHidden, workspace.AutoHiddenPanes.Contains(pane));
        }

        Equal(workspace.Panes.Count(p => p.State is DockPaneState.Docked or DockPaneState.Floating), seen.Count);
        True(workspace.Surface.Groups.Any(g => g.IsDocuments && g.IsShown), "the document area");
        True(workspace.FloatingWindows.All(w => w.Panes.Any()), "an empty window");
    }

    [Test]
    public void PanesStartAtTheirEdgesAndDocumentsFillTheRest()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        Verify(w);
        True(host["files"].Group == host["search"].Group);
        Equal(240, View(host["files"]).ActualWidth);
        Equal(200, View(host["log"]).ActualHeight);
        Equal(240, View(host["properties"]).ActualWidth);
        Equal(900, host["properties"].Group.Bounds.Right);
        True(host["c"].IsShown && !host["a"].IsShown && !host["a"].IsVisible);

        // The tool panes keep their size when the window changes, the documents take the rest.
        host.Resize(1100, 700);
        Equal(240, View(host["files"]).ActualWidth);
        Equal(200, View(host["log"]).ActualHeight);
        Verify(w);

        // In a window that is too small everything shrinks, and comes back.
        host.Resize(260, 200);
        Verify(w);
        host.Resize(1100, 700);
        Equal(240, View(host["files"]).ActualWidth);
    }

    [Test]
    public void EveryStateComesBackToTheSamePlace()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.DockBeside(host["search"], host["files"], DockEdge.Bottom);
        DoEvents();
        Rect place = host["search"].Group.Bounds;
        foreach (DockPaneState state in (DockPaneState[])[DockPaneState.Hidden, DockPaneState.AutoHidden, DockPaneState.Floating])
        {
            host["search"].State = state;
            DoEvents();
            Verify(w);
            Equal(state, host["search"].State);
            True(View(host["files"]).ActualHeight > place.Height * 3 / 2);
            host["search"].State = DockPaneState.Docked;
            DoEvents();
            Verify(w);
            Equal(place, host["search"].Group.Bounds);
        }

        // A tab goes back between its neighbors.
        host["b"].State = DockPaneState.Floating;
        host["b"].State = DockPaneState.Docked;
        Sequence(host["b"].Group.Panes.Select(p => p.LayoutName), "a", "b", "c");
    }

    [Test]
    public void CloseHidesToolsAndRemovesDocumentsUnlessCancelled()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        List<string> events = [];
        w.PaneClosing += (_, e) => events.Add("closing " + e.Pane.LayoutName);
        w.PaneClosed += (_, e) => events.Add("closed " + e.Pane.LayoutName);
        DockPane files = host["files"], b = host["b"];
        True(files.Close());
        Equal(DockPaneState.Hidden, files.State);
        w.Activate(host["a"]);
        w.Activate(b);
        True(b.Close());
        True(b.Workspace is null && b.Parent is null && w.Panes["b"] is null);
        True(host["a"] == w.ActivePane);
        True(host["a"].IsKeyboardFocusWithin);
        Sequence(events, "closing files", "closed files", "closing b", "closed b");
        host["a"].Closing += (_, e) => e.Cancel = true;
        False(w.CloseDocuments());
        True(w.Panes["a"] is not null);
        files.Open();
        True(files.IsShown && files.IsKeyboardFocusWithin);
        Verify(w);
    }

    private static void False(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = null) => True(!condition, "expected false", expression);

    [Test]
    public void LastDocumentLeavesTheEmptyArea()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.DockBeside(host["c"], host["a"], DockEdge.Right);
        DoEvents();
        Verify(w);
        True(host["a"].Group != host["c"].Group);
        host["a"].Close();
        host["b"].Close();
        Verify(w);
        Single(w.Surface.Groups.Where(g => g.IsDocuments));
        host["c"].Close();
        DoEvents();
        Verify(w);
        host.Doc("d");
        True(host["d"].IsShown);
        Verify(w);
    }

    [Test]
    public void DragShowsGuidesChangesNothingUntilTheDropAndEscapeCancels()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        int changes = 0;
        w.Activate(host["search"]);
        string before = w.SaveLayout();
        w.LayoutChanged += (_, _) => changes++;
        FrameworkElement source = DragTo(host["search"], MiddleOnScreen(host["a"]));
        True(w.Drag is not null, "a drag");
        Equal(9, w.Drag.Guides.Count);
        MoveTo(source, GuidePoint(w, DockDrag.Action.Edge, DockEdge.Top));
        Equal(DockDrag.Action.Edge, w.Drag.Current.Action);
        Snapshot(host.Window, "Suite", "dock-drag");
        Equal(0, changes);
        Press(host.Window, Escape);
        True(w.Drag is null);
        Equal(before, w.SaveLayout());
        True(host["files"].Group == host["search"].Group);

        // And the same drag, dropped.
        MoveTo(source, ToScreen(w, new Point(5, 5)), up: true);
        source = DragTo(host["search"], MiddleOnScreen(host["a"]));
        MoveTo(source, GuidePoint(w, DockDrag.Action.Edge, DockEdge.Top), up: true);
        Verify(w);
        True(w.Drag is null);
        Equal(DockEdge.Top, host["search"].Edge);
        Equal(new Rect(0, 0, w.Surface.ActualWidth, 200), host["search"].Group.Bounds);
        True(host["search"].IsKeyboardFocusWithin);
        Equal(1, changes);
        Equal(1, Windowing.Windows.Count(x => x.IsVisible));
    }

    [Test]
    public void DragTheTabInTheMiddleAndBesideAGroup()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        FrameworkElement source = DragTo(host["log"], MiddleOnScreen(host["files"]), caption: true);
        MoveTo(source, GuidePoint(w, DockDrag.Action.Tab), up: true);
        Verify(w);
        True(host["files"].Group == host["log"].Group);

        source = DragTo(host["b"], MiddleOnScreen(host["a"]));
        False(w.Drag.Guides.Any(g => g.Target.Action == DockDrag.Action.Edge));
        MoveTo(source, GuidePoint(w, DockDrag.Action.Beside, DockEdge.Right), up: true);
        Verify(w);
        True(host["a"].Group != host["b"].Group && host["b"].Group.IsDocuments);
        True(host["b"].Group.Bounds.X > host["a"].Group.Bounds.X);

        // A document over a tool pane has nowhere to go there.
        source = DragTo(host["b"], MiddleOnScreen(host["files"]));
        Equal(0, w.Drag.Guides.Count);
        w.Drag.Cancel();
        True(w.Drag is null);
        MoveTo(source, ToScreen(w, default), up: true);
        Verify(w);
    }

    [Test]
    public void DragOutsideFloatsAndTheWindowDocksAgain()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        List<DockPaneState> states = [];
        w.PaneStateChanged += (_, e) => states.Add(e.Pane.State);
        FrameworkElement source = DragTo(host["properties"], new Point(1150, 700), caption: true);
        True(w.Drag.Current is null);
        MoveTo(source, new Point(1150, 700), up: true);
        Verify(w);
        DockFloatingWindow window = Single(w.FloatingWindows);
        True(window.Window.IsVisible);
        True(host.Main == window.Window.Owner);
        True(host["properties"].IsKeyboardFocusWithin);
        Equal("properties", window.Window.Title);

        // Its caption moves the window; over the workspace it docks.
        window.Bounds = new Rect(new Point(1050, 500), window.Bounds.Size);
        DoEvents();
        DockGroupView view = View(host["properties"]);
        Down(view, new Point(20, 8));
        MoveTo(view, new Point(900, 400));
        Point at = MiddleOnScreen(host["files"]);
        MoveTo(view, at);
        True(Math.Abs(window.Bounds.X - at.X) < 100, "the window follows the mouse");
        Near(window.Bounds.X, WindowOf(window.Frame).ScreenPosition.X, 1);

        // The guides are over the window that is dragged.
        string windows = string.Join(", ", Windowing.Windows.Where(x => x.IsVisible).Select(x => x.Kind + " " + x.ScreenPosition + " " + x.ClientSize));
        Equal("5 " + windows, Windowing.Windows.Count(x => x.IsVisible && x.Kind == PlatformWindowKind.Popup) + " " + windows);
        MoveTo(view, GuidePoint(w, DockDrag.Action.Beside, DockEdge.Bottom), up: true);
        Verify(w);
        Equal(0, w.FloatingWindows.Count);
        Sequence(states, DockPaneState.Floating, DockPaneState.Docked);
        Equal(host["files"].Group.Bounds.X, host["properties"].Group.Bounds.X);
        True(host["properties"].Group.Bounds.Y > host["files"].Group.Bounds.Y);
        Equal(1, Windowing.Windows.Count(x => x.IsVisible));
    }

    [Test]
    public void WindowWithSeveralGroupsDocksAsAWhole()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.Float(host["files"], new Rect(200, 150, 300, 300));
        w.DockBeside(host["log"], host["files"], DockEdge.Bottom);
        DoEvents();
        Verify(w);
        DockFloatingWindow window = Single(w.FloatingWindows);
        DockWindowBar bar = window.Frame.Bar;
        True(bar.IsVisible);
        Snapshot(WindowOf(window.Frame), "Suite", "dock-window");
        Down(bar, new Point(30, 10));
        MoveTo(bar, new Point(700, 300));
        MoveTo(bar, MiddleOnScreen(host["a"]));
        MoveTo(bar, GuidePoint(w, DockDrag.Action.Edge, DockEdge.Left), up: true);
        Verify(w);
        Equal(0, w.FloatingWindows.Count);
        Equal(DockPaneState.Docked, host["log"].State);
        True(host["log"].Group.Bounds.Y > host["files"].Group.Bounds.Y);
        Equal(0, host["log"].Group.Bounds.X);
    }

    [Test]
    public void AllowedPlacesLimitTheGuides()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        host["properties"].AllowedPlaces = DockPlaces.Right | DockPlaces.Left;
        FrameworkElement source = DragTo(host["properties"], MiddleOnScreen(host["a"]), caption: true);
        True(w.Drag.Guides.Count > 0 && w.Drag.Guides.All(g => g.Target.Edge is DockEdge.Left or DockEdge.Right && g.Target.Action != DockDrag.Action.Tab));
        string before = w.SaveLayout();
        MoveTo(source, new Point(5, 5), up: true);
        Equal(before, w.SaveLayout());

        host["properties"].AllowedPlaces = DockPlaces.None;
        DragTo(host["properties"], MiddleOnScreen(host["a"]), caption: true);
        True(w.Drag is null);
    }

    [Test]
    public void TabsChangePlacesUnderTheMouseCloseWithTheMiddleButtonAndOverflow()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        DockGroupView view = View(host["a"]);
        Point from = TabPoint(host["a"]);
        Down(view, from);
        MoveTo(view, ToScreen(view, new Point(TabOf(host["b"]).Right - 3, from.Y)), up: true);
        Sequence(host["a"].Group.Panes.Select(p => p.LayoutName), "b", "a", "c");
        Click(view, TabPoint(host["b"]), PointerButton.Middle);
        True(w.Panes["b"] is null);
        for (int i = 0; i < 30; i++)
        {
            host.Doc("document " + i);
        }

        DoEvents();
        view = View(host["a"]);
        True(view.Overflows);
        False(TabOf(host["document 29"]).IsEmpty);
        w.Activate(host["a"]);
        DoEvents();
        False(TabOf(host["a"]).IsEmpty);
        True(view.MadeTabs.Count < 32, "only the tabs that fit are made");
        Click(view.OverflowButton);
        Equal(32, w.PaneMenu.Items.Count);
        w.PaneMenu.IsOpen = false;
        Verify(w);
    }

    [Test]
    public void AutoHideSlidesOutAndGoesWhenTheFocusLeaves()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        Click(View(host["files"]).PinButton);
        Verify(w);
        Equal(DockPaneState.AutoHidden, host["files"].State);
        Equal(DockPaneState.AutoHidden, host["search"].State);
        DockEdgeStrip strip = w.Strip(DockEdge.Left);
        True(strip.IsVisible);
        Click(strip.ButtonOf(host["search"]));
        True(w.Flyout.IsVisible);
        True(host["search"] == w.Flyout.Pane);
        True(host["search"].IsKeyboardFocusWithin);
        Equal(240 + DockSurface.SplitterSize, w.Flyout.ActualWidth);
        Wait(250);
        Snapshot(host.Window, "Suite", "dock-flyout");
        w.Activate(host["a"]);
        DoEvents();
        False(w.Flyout.IsVisible);
        Verify(w);

        host["files"].Open();
        DoEvents();
        Press(host.Window, Escape);
        False(w.Flyout.IsVisible);
        True(host["a"].IsKeyboardFocusWithin);

        // The pin brings both back.
        host["files"].Open();
        Wait(250);
        Click(View(host["files"]).PinButton);
        Verify(w);
        Sequence(host["files"].Group.Panes.Select(p => p.LayoutName), "files", "search");
        False(strip.IsVisible);
    }

    [Test]
    public void SplittersMoveWithTheMouseAndTheKeyboard()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        DockSurface.Splitter splitter = w.Surface.Splitters.First(s => s.Split.SideBySide && s.Bounds.X == 240);
        Point p = Middle(splitter.Bounds);
        Down(w.Surface, p);
        MoveTo(w.Surface, ToScreen(w.Surface, new Point(p.X + 60, p.Y)), up: true);
        Equal(300, View(host["files"]).ActualWidth);
        Equal(240, View(host["properties"]).ActualWidth);
        w.Activate(host["files"]);
        Press(host.Window, Right, KeyModifiers.Alt | KeyModifiers.Shift);
        Equal(300 + DockSurface.KeyboardStep, View(host["files"]).ActualWidth);
        Down(w.Surface, Middle(w.Surface.Splitters.First(s => s.Before == host["files"].Group).Bounds));
        MoveTo(w.Surface, ToScreen(w.Surface, new Point(5000, p.Y)), up: true);
        Verify(w);
    }

    [Test]
    public void ControlTabGoesThroughThePanesByTheirLastUse()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.Activate(host["a"]);
        w.Activate(host["b"]);
        host.Window.KeyDown(Control);
        host.Window.KeyDown(Tab);
        DoEvents();
        True(w.Navigator is not null, "the list");
        True(host["a"] == w.Navigator.Selected);
        Snapshot(host.Window, "Suite", "dock-navigator");
        host.Window.KeyUp(Tab);
        host.Window.KeyUp(Control);
        DoEvents();
        True(w.Navigator is null);
        True(host["a"] == w.ActivePane && host["a"].IsKeyboardFocusWithin);
        host.Window.KeyDown(Control);
        host.Window.KeyDown(Tab);
        DoEvents();
        host.Window.KeyDown(Escape);
        host.Window.KeyUp(Escape);
        host.Window.KeyUp(Control);
        DoEvents();
        True(w.Navigator is null);
        True(host["a"] == w.ActivePane && host["a"].IsKeyboardFocusWithin);
        Press(host.Window, F4, KeyModifiers.Control);
        True(w.Panes["a"] is null);
        w.Activate(host["log"]);
        Press(host.Window, Escape, KeyModifiers.Shift);
        Equal(DockPaneState.Hidden, host["log"].State);
        Verify(w);
    }

    [Test]
    public void MenuMovesAPane()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.PaneMenuOpening += (_, e) => e.Menu.Items.Add(new MenuItem { Header = "Mine" });
        w.Activate(host["log"]);
        Press(host.Window, Minus, KeyModifiers.Alt);
        ContextMenu menu = w.PaneMenu;
        True(menu.IsOpen);
        Equal("Mine", (string)((MenuItem)menu.Items[^1]).Header);
        MenuItem to = menu.Items.OfType<MenuItem>().Single(i => i.Name == "MoveTo");
        MenuItem right = to.Items.OfType<MenuItem>().Single(i => i.Name == "Right");
        right.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        DoEvents();
        Equal(DockEdge.Right, host["log"].Edge);
        Equal(w.Surface.ActualWidth, host["log"].Group.Bounds.Right);
        Verify(w);
    }

    [Test]
    public void LayoutRoundTripsWithWindowsHiddenAndRequestedPanes()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.DockBeside(host["c"], host["a"], DockEdge.Bottom);
        w.Float(host["properties"], new Rect(500, 200, 320, 280));
        host["log"].State = DockPaneState.AutoHidden;
        host["search"].State = DockPaneState.Hidden;
        w.Activate(host["b"]);
        DoEvents();
        string saved = w.SaveLayout();
        Rect files = host["files"].Group.Bounds;
        CloseWindows();

        host = Create(show: false, fill: false);
        w = host.Workspace;
        host.Tool("files", DockEdge.Right);
        host.Tool("search", DockEdge.Top);
        host.Tool("log", DockEdge.Top);
        host.Tool("properties");
        host.Tool("new", DockEdge.Bottom);
        host.Doc("a");
        List<string> requested = [];
        w.PaneRequested += (_, e) =>
        {
            requested.Add(e.Name);
            e.Pane = e.Name == "b" ? new DockPane("B", new TextBox()) { Kind = DockPaneKind.Document } : null;
        };
        host.Window = Host(w, 900, 600);
        w.LoadLayout(saved);
        DoEvents();
        Verify(w);
        Sequence(requested.Order(), "b", "c");
        Equal(new Rect(500, 200, 320, 280), Single(w.FloatingWindows).Bounds);
        Equal(DockPaneState.AutoHidden, host["log"].State);
        Equal(DockPaneState.Hidden, host["search"].State);
        Equal(DockPaneState.Docked, host["new"].State);
        True(host["b"] == w.ActivePane);
        Equal(files.Width, View(host["files"]).ActualWidth);
        Equal(0, host["files"].Group.Bounds.X);

        // The hidden pane still goes back to its old tab.
        host["search"].Open();
        True(host["files"].Group == host["search"].Group);
    }

    [Test]
    public void LayoutLoadedTwiceIsTheSame()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.DockBeside(host["log"], host["properties"], DockEdge.Top);
        w.DockBeside(host["b"], host["a"], DockEdge.Left);
        w.Float(host["c"]);
        DoEvents();
        string first = w.SaveLayout();
        w.LoadLayout(first);
        DoEvents();
        Verify(w);
        Equal(first, w.SaveLayout());
    }

    [Test]
    public void LayoutThatCannotBeReadChangesNothing()
    {
        Desk host = Create();
        string before = host.Workspace.SaveLayout();
        foreach (string text in (string[])["", "{}", "[1]",
            "{ \"version\": 9, \"main\": {}, \"windows\": [], \"panes\": {} }",
            "{ \"version\": 1, \"main\": { \"size\": 1, \"split\": \"diagonal\", \"nodes\": [] }, \"windows\": [], \"panes\": {} }",
            "{ \"version\": 1, \"main\": { \"size\": 1, \"panes\": [3] }, \"windows\": [], \"panes\": {} }",
            "{ \"version\": 1, \"main\": { \"size\": 1, \"panes\": [] }, \"windows\": [], \"panes\": { \"a\": { \"state\": \"7\", \"edge\": \"Left\", \"size\": [1, 2] } } }"])
        {
            Throws<FormatException>(() => host.Workspace.LoadLayout(text));
            Equal(before, host.Workspace.SaveLayout());
        }

        Verify(host.Workspace);
    }

    [Test]
    public void LayoutOfAnotherMonitorComesOnTheScreen()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.Float(host["files"], new Rect(300, 200, 300, 200));
        string saved = w.SaveLayout();
        w.LoadLayout(System.Text.RegularExpressions.Regex.Replace(saved, "300,\\s+200,\\s+300,\\s+200", "-4000, 3000, 300, 200"));
        Rect bounds = Single(w.FloatingWindows).Bounds;
        True(Contains(SystemParameters.WorkArea, bounds), bounds.ToString());
    }

    [Test]
    public void FloatingWindowGoesWithTheWorkspaceAndClosesItsPanes()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        w.Float(host["files"]);
        DoEvents();
        DockFloatingWindow window = Single(w.FloatingWindows);
        w.Visibility = Visibility.Collapsed;
        DoEvents();
        True(window.Window is null);
        w.Visibility = Visibility.Visible;
        DoEvents();
        True(window.Window.IsVisible);
        Verify(w);
        window.Window.Close();
        DoEvents();
        Equal(DockPaneState.Hidden, host["files"].State);
        Equal(0, w.FloatingWindows.Count);

        // The layout can still be saved while the main window closes.
        w.Float(host["log"], new Rect(300, 200, 300, 200));
        DoEvents();
        string saved = string.Empty;
        host.Main.Closed += (_, _) => saved = w.SaveLayout();
        host.Main.Close();
        DoEvents();
        True(saved.Contains("\"bounds\"", StringComparison.Ordinal));
        Equal(0, Windowing.Windows.Count(x => x.IsVisible));
    }

    [Test]
    public void PanesAreCheckedWhenAdded()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        Throws<ArgumentException>(() => w.Panes.Add(host["a"]));
        Throws<ArgumentException>(() => w.DockToEdge(host["a"], DockEdge.Left));
        Throws<ArgumentException>(() => w.Float(new DockPane("other")));
        Throws<ArgumentException>(() => w.TabWith(host["a"], host["files"]));
        Throws<ArgumentException>(() => host["a"].State = (DockPaneState)9);
        DockPane inside = new("inside");
        _ = new Border { Child = inside };
        Throws<ArgumentException>(() => w.Panes.Add(inside));
        DockPane pane = host["a"];
        w.Panes.Remove(pane);
        True(pane.Workspace is null && pane.Parent is null);
        w.Panes.Add(pane);
        True(w == pane.Workspace);
        Verify(w);
        host["b"].LayoutName = "c";
        Throws<InvalidOperationException>(() => w.SaveLayout());
        w.Panes.Clear();
        Verify(w);
    }

    [Test]
    public void PanesInheritFromTheWorkspaceInEveryPlace()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        TextBlock text = new();
        text.SetBinding(TextBlock.TextProperty, new Binding("Length"));
        text.SetResourceReference(TextBlock.TagProperty, "OfTheWorkspace");
        host["log"].Content = text;
        w.DataContext = "1234567";
        w.Resources["OfTheWorkspace"] = "found";
        w.FontSize = 19;
        foreach (DockPaneState state in Enum.GetValues<DockPaneState>())
        {
            host["log"].State = state;
            DoEvents();
            Equal("7", text.Text);
            Equal("found", (string)text.Tag);
            Equal(19, text.FontSize);
        }
    }

    [Test]
    public void PanesInheritTheDataContextOfTheWindow()
    {
        foreach (bool late in (bool[])[false, true])
        {
            Desk host = new();
            TextBlock text = new();
            text.SetBinding(TextBlock.TextProperty, new Binding("Length"));
            host.Workspace.Panes.Add(new DockPane("one", text));
            Window window = new() { Width = 300, Height = 300, Content = host.Workspace };
            if (!late)
            {
                window.DataContext = "123";
            }

            window.Show();
            DoEvents();
            window.DataContext = "1234567";
            DoEvents();
            Equal("7", text.Text);
            window.Close();
        }
    }

    [Test]
    public void ContentStaysLoadedBehindOtherTabs()
    {
        Desk host = Create();
        int loaded = 0, unloaded = 0;
        FrameworkElement content = (FrameworkElement)host["a"].Content;
        content.Loaded += (_, _) => loaded++;
        content.Unloaded += (_, _) => unloaded++;
        host.Workspace.Activate(host["a"]);
        DoEvents();
        Equal(1, loaded);
        host.Workspace.Activate(host["b"]);
        DoEvents();
        host.Workspace.Activate(host["a"]);
        DoEvents();
        Equal(1, loaded);
        Equal(0, unloaded);
    }

    private sealed class Paper(string title) : INotifyPropertyChanged
    {
        private string _title = title;

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public string Path => "/papers/" + _title;

        public event PropertyChangedEventHandler PropertyChanged;
    }

    private sealed class Papers : INotifyPropertyChanged
    {
        private object _current;

        public ObservableCollection<object> Open { get; } = [new Paper("one"), new Paper("two")];

        public object Current
        {
            get => _current;
            set
            {
                _current = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    [Test]
    public void DocumentsComeFromACollection()
    {
        Desk host = Create(show: false, fill: false);
        DockWorkspace w = host.Workspace;
        host.Tool("files");
        Papers papers = new();
        papers.Current = papers.Open[0];
        w.DataContext = papers;
        FrameworkElementFactory box = new(typeof(TextBox));
        box.SetBinding(TextBox.TextProperty, new Binding("Title") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        w.DocumentTemplate = new DataTemplate { VisualTree = box };
        w.DocumentTextPath = "Title";
        w.DocumentStyle = new Style(typeof(DockPane)) { Setters = { new Setter(DockPane.LayoutNameProperty, new Binding("Path")), new Setter(DockPane.ToolTipTextProperty, new Binding("Path")) } };
        w.SetBinding(DockWorkspace.DocumentsSourceProperty, new Binding(nameof(Papers.Open)));
        w.SetBinding(DockWorkspace.ActiveDocumentItemProperty, new Binding(nameof(Papers.Current)));
        host.Window = Host(w, 900, 600);
        Verify(w);
        Equal(3, w.Panes.Count);
        DockPane one = w.PaneOfItem(papers.Open[0]), two = w.PaneOfItem(papers.Open[1]);
        Equal("one", one.Text);
        Equal("/papers/one", one.LayoutName);
        True(one.IsShown && papers.Current == papers.Open[0], "the item chosen before is shown");
        ((Paper)papers.Open[0]).Title = "uno";
        DoEvents();
        Equal("uno", one.Text);

        // Both ways.
        w.Activate(two);
        True(papers.Current == papers.Open[1]);
        papers.Current = papers.Open[0];
        True(one.IsShown);

        // The user closes one, the application adds others and takes one away.
        w.Activate(two);
        Press(host.Window, F4, KeyModifiers.Control);
        Equal(1, papers.Open.Count);
        True(papers.Current == papers.Open[0]);
        papers.Open.Add(new Paper("three"));
        papers.Open.Insert(0, new DockPane("own", "text") { Kind = DockPaneKind.Document });
        papers.Open.Add("a text");
        DoEvents();
        Verify(w);
        Equal(5, w.Panes.Count);
        papers.Open.RemoveAt(1);
        True(one.Workspace is null && one.Content is null);
        papers.Open.Clear();
        Equal(1, w.Panes.Count);
        True(papers.Current is null);

        // A layout asks for the documents that are not open: the application opens them in its collection.
        papers.Open.Add(new Paper("four"));
        papers.Open.Add(new Paper("five"));
        w.DockBeside(w.Panes["/papers/five"], w.Panes["/papers/four"], DockEdge.Bottom);
        string layout = w.SaveLayout();
        papers.Open.Clear();
        w.PaneRequested += (_, e) => papers.Open.Add(new Paper(e.Name[8..]));
        w.LoadLayout(layout);
        DoEvents();
        Verify(w);
        Equal(2, papers.Open.Count);
        Equal(layout, w.SaveLayout());
        w.DocumentsSource = null;
        Equal(1, w.Panes.Count);
        Verify(w);
    }

    [Test]
    public void CommandsOfTheMainWindowWorkInAFloatingOne()
    {
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        int saved = 0;
        host.Main.CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => saved++));
        host.Main.InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.F9, ModifierKeys.None));
        w.Float(host["a"]);
        w.Activate(host["a"]);
        DoEvents();
        HeadlessWindow window = WindowOf(Single(w.FloatingWindows).Frame);
        True(host["a"].IsKeyboardFocusWithin);
        True(ApplicationCommands.Save.CanExecute(null, (IInputElement)host["a"].Content));
        Press(window, 0x53, KeyModifiers.Control);
        Equal(1, saved);
        Press(window, 0x78);
        Equal(2, saved);
        Press(window, F4, KeyModifiers.Control);
        True(w.Panes["a"] is null);
        Equal(0, w.FloatingWindows.Count);
    }

    [Test]
    public void ScreenReadersGetTabsAndButtons()
    {
        Desk host = Create();
        DockGroupView view = View(host["files"]);
        AutomationPeer group = UIElementAutomationPeer.CreatePeerForElement(view);
        Equal(AutomationControlType.Tab, group.GetAutomationControlType());
        List<AutomationPeer> children = group.GetChildren();
        AutomationPeer[] tabs = [.. children.Where(c => c.GetAutomationControlType() == AutomationControlType.TabItem)];
        Sequence(tabs.Select(t => t.GetName()), "files", "search");
        Sequence(children.Where(c => c.GetAutomationControlType() == AutomationControlType.Button).Select(c => c.GetName()), "Pane Menu", "Auto Hide", "Close");
        True(((ISelectionItemProvider)tabs[0].GetPattern(PatternInterface.SelectionItem)).IsSelected);
        ((ISelectionItemProvider)tabs[1].GetPattern(PatternInterface.SelectionItem)).Select();
        True(host["search"].IsShown);
        DoEvents();
        Equal("search", UIElementAutomationPeer.CreatePeerForElement(host["search"]).GetName());
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(view.CloseButton).GetPattern(PatternInterface.Invoke)).Invoke();
        DoEvents();
        Equal(DockPaneState.Hidden, host["search"].State);
        host["files"].AutoHide();
        DoEvents();
        AutomationPeer button = UIElementAutomationPeer.CreatePeerForElement(host.Workspace.Strip(DockEdge.Left).ButtonOf(host["files"]));
        IExpandCollapseProvider expand = (IExpandCollapseProvider)button.GetPattern(PatternInterface.ExpandCollapse);
        Equal(ExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        expand.Expand();
        True(host.Workspace.Flyout.Pane == host["files"]);
    }

    [Test]
    public void AgentsReadAndMoveThePanes()
    {
        Desk host = Create();
        IAutomationActions actions = host.Workspace;
        actions.Invoke("dock_beside", new Dictionary<string, object> { ["pane"] = "log", ["target"] = "files", ["edge"] = "bottom" });
        actions.Invoke("float", new Dictionary<string, object> { ["pane"] = "properties" });
        AutomationDataPage page = ((IAutomationData)host.Workspace).GetData(0, 100);
        Equal(7, page.Count);
        Equal("Left", (string)page.Rows.Single(r => (string)r[0] == "log")[4]);
        Equal("Window 1", (string)page.Rows.Single(r => (string)r[0] == "properties")[4]);
        string layout = (string)actions.Invoke("save_layout", new Dictionary<string, object>());
        actions.Invoke("close", new Dictionary<string, object> { ["pane"] = "log" });
        actions.Invoke("load_layout", new Dictionary<string, object> { ["layout"] = layout });
        Equal(DockPaneState.Docked, host["log"].State);
        Throws<InvalidOperationException>(() => actions.Invoke("float", new Dictionary<string, object> { ["pane"] = "none" }));
        Equal(11, actions.GetActions().Count());
        Verify(host.Workspace);
    }

    [Test]
    public void ClosedWindowsAreCollected()
    {
        WeakReference[][] uses = [Use(), Use(), Use()];
        CloseWindows();

        // The last one may stay, as in ClosedWindowMemoryTests: the focus and the mouse remember the last element.
        for (int i = 0; i < 20 && uses.Count(u => u.Any(r => r.IsAlive)) > 1; i++)
        {
            Host(new Button(), 100, 100);
            CloseWindows();
            Wait(50);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        string[] alive = [.. uses.Select(u => string.Join(" ", u.Where(r => r.IsAlive).Select(r => r.Target?.GetType().Name)))];
        True(alive.Count(a => a.Length > 0) <= 1, string.Join(" | ", alive));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        WeakReference[] Use()
        {
            Desk host = Create();
            DockWorkspace w = host.Workspace;
            w.Float(host["files"]);
            host["log"].State = DockPaneState.AutoHidden;
            host["log"].Open();
            w.ShowPaneMenu(host["a"]);
            DoEvents();
            w.PaneMenu.IsOpen = false;
            Press(host.Window, Tab, KeyModifiers.Control);
            FrameworkElement source = DragTo(host["b"], MiddleOnScreen(host["a"]));
            MoveTo(source, new Point(5, 5), up: true);
            DoEvents();
            WeakReference[] all = [new(host.Main), new(w), new(w.FloatingWindows[0]), new(host["a"])];
            host.Main.Close();
            return all;
        }
    }

    [Test]
    public void PaneSizeOfADockedPaneResizesItsPlace()
    {
        Desk host = Create();
        host["files"].PaneSize = new Size(310, 100);
        host["log"].PaneSize = new Size(100, 90);
        DoEvents();
        Equal(310, View(host["files"]).ActualWidth);
        Equal(90, View(host["log"]).ActualHeight);

        // The hidden tab of the same place counts too, a document does not.
        host["search"].PaneSize = new Size(260, 100);
        host["a"].PaneSize = new Size(100, 100);
        DoEvents();
        Equal(260, View(host["files"]).ActualWidth);

        host["properties"].AutoHide();
        host.Workspace.Activate(host["properties"]);
        DoEvents();
        double before = View(host["properties"]).ActualWidth;
        host["properties"].PaneSize = new Size(host["properties"].PaneSize.Width + 40, host["properties"].PaneSize.Height);
        DoEvents();
        Equal(before + 40, View(host["properties"]).ActualWidth);
    }

    [Test]
    public void ClosingAPaneWhileItIsDraggedEndsTheDrag()
    {
        Desk host = Create();
        DockPane pane = host["a"];
        host.Workspace.Activate(pane);
        DockGroupView view = DragTo(pane, new Point(300, 300));
        True(host.Workspace.Drag is not null, "a drag");
        True(host.Workspace.Close(pane));
        True(host.Workspace.Drag is null);
        MoveTo(view, new Point(320, 320), up: true);
        True(host.Workspace.Panes["a"] is null);
        Verify(host.Workspace);
    }

    [Test]
    public void ClosingTheWindowWithAPaneSlidOutEnds()
    {
        foreach ((string name, bool small) in ((string, bool)[])[("files", true), ("a", true), ("a", false)])
        {
            Desk host = Create();
            DockPane pane = host[name];
            pane.State = DockPaneState.AutoHidden;
            if (small)
            {
                host["search"].State = DockPaneState.Hidden;
                host["properties"].State = DockPaneState.Floating;
            }

            host.Workspace.Activate(pane);
            DoEvents();
            True(pane.IsKeyboardFocusWithin, name);
            host.Main.Close();
            DoEvents();
            Equal(0, Windowing.Windows.Count(x => x.IsVisible));
        }
    }

    [Test]
    public void ManyDocumentsStayFast()
    {
        Desk host = Create(show: false, fill: false);
        DockWorkspace w = host.Workspace;
        int made = 0;
        w.DocumentTextPath = "Title";
        FrameworkElementFactory box = new(typeof(TextBox));
        box.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((_, _) => made++));
        w.DocumentTemplate = new DataTemplate { VisualTree = box };
        for (int i = 0; i < 40; i++)
        {
            host.Tool("tool " + i, (DockEdge)(i % 4));
        }

        w.DocumentsSource = Enumerable.Range(0, 1000).Select(i => new Paper("Paper " + i)).ToArray();
        host.Window = Host(w, 1200, 800);
        Verify(w);
        Equal(1040, w.Panes.Count);
        True(made <= 2, $"{made} documents were built, only the one that is shown is needed");
        True(View(w.ActiveDocument).MadeTabs.Count < 40);
        True(w.SaveLayout().Contains("tool 39"));
    }

    [Test]
    public void RightToLeftMirrorsTheTabsNotTheEdges()
    {
        Desk host = Create();
        host.Workspace.FlowDirection = FlowDirection.RightToLeft;
        DoEvents();
        Verify(host.Workspace);
        Equal(0, host["files"].Group.Bounds.X);
        Point first = PointIn(View(host["a"]), TabPoint(host["a"])), last = PointIn(View(host["c"]), TabPoint(host["c"]));
        True(first.X > last.X, "the first tab is at the right");
        Click(View(host["a"]), TabPoint(host["a"]));
        True(host["a"].IsShown);
        FrameworkElement source = DragTo(host["search"], MiddleOnScreen(host["a"]));
        MoveTo(source, GuidePoint(host.Workspace, DockDrag.Action.Edge, DockEdge.Right));
        Snapshot(host.Window, "Suite", "dock-rtl");
        MoveTo(source, GuidePoint(host.Workspace, DockDrag.Action.Edge, DockEdge.Right), up: true);
        Verify(host.Workspace);
        Equal(900, host["search"].Group.Bounds.Right);
    }

    [Test]
    public void LightAndDark()
    {
        foreach (bool dark in (bool[])[false, true])
        {
            Desk host = Create(dark: dark);
            host["properties"].AutoHide();
            host.Workspace.Activate(host["b"]);
            Snapshot(host.Window, "Suite", "dock." + (dark ? "dark" : "light"));
            CloseWindows();
        }
    }

    /// <summary>Every theme gives the workspace its colors; the pictures are looked at.</summary>
    [Test]
    public void EveryTheme()
    {
        HashSet<Color> accents = [];
        foreach (string theme in (string[])["None", "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark", "Bootstrap.Light", "Bootstrap.Dark", "Breeze.Light", "Breeze.Dark", "Neumorphic.Light", "Neumorphic.Dark"])
        {
            Desk host = Create(show: false);
            host.Tool("outline", DockEdge.Right, DockPaneState.AutoHidden);
            Window window = new() { Width = 760, Height = 460, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = host.Workspace, ThemeMode = new ThemeMode(theme) };
            window.Show();
            DoEvents();
            host.Workspace.Activate(host["b"]);
            DoEvents();
            Verify(host.Workspace);
            DockPalette palette = DockPalette.Of(host.Workspace);
            Equal(theme.EndsWith("Dark", StringComparison.Ordinal), DockPalette.IsLight(palette.Text));
            True(DockPalette.IsLight(palette.Text) != DockPalette.IsLight(palette.Content), theme + ": the text is readable");
            accents.Add(palette.Accent);
            Snapshot(WindowOf(host.Workspace), "Suite", "dock-theme-" + theme);
            window.Close();
            DoEvents();
        }

        True(accents.Count >= 5, "the accents come from the themes");
    }

    [Test]
    public void ScaledScreen()
    {
        double before = Windowing.Scale;
        Windowing.Scale = 1.5;
        try
        {
            Desk host = Create();
            host["log"].AutoHide();
            DoEvents();
            Verify(host.Workspace);
            Equal(1350, host.Window.ClientSize.Width);
            host.Workspace.Float(host["properties"], new Rect(300, 200, 280, 260));
            DoEvents();
            Equal(new Rect(300, 200, 280, 260), Single(host.Workspace.FloatingWindows).Bounds);
            Equal(450, WindowOf(View(host["properties"])).ScreenPosition.X);
            Snapshot(host.Window, "Suite", "dock-150");

            host.Workspace.DockBack(host["properties"]);
            DoEvents();

            // Dragged with the mouse, whose places are pixels: a guide is where it is seen.
            Point from = PointIn(View(host["a"]), TabPoint(host["a"])), over = PointIn(View(host["a"]), new Point(150, 200));
            host.Window.MouseMove(from.X * 1.5, from.Y * 1.5);
            host.Window.MouseDown(from.X * 1.5, from.Y * 1.5);
            host.Window.MouseMove(from.X * 1.5 + 60, from.Y * 1.5 + 90);
            DoEvents();
            host.Window.MouseMove(over.X * 1.5, over.Y * 1.5);
            DoEvents();
            Rect guide = host.Workspace.Drag.Guides.Single(g => g.Target.Action == DockDrag.Action.Beside && g.Target.Edge == DockEdge.Left).Bounds;
            Point at = PointIn(host.Workspace.Drag.OverSurface, Middle(guide));
            host.Window.MouseMove(at.X * 1.5, at.Y * 1.5);
            host.Window.MouseUp(at.X * 1.5, at.Y * 1.5);
            DoEvents();
            True(host["a"].Group != host["b"].Group && host["a"].Group.Bounds.X < host["b"].Group.Bounds.X);
        }
        finally
        {
            CloseWindows();
            Windowing.Scale = before;
        }
    }

    [Test]
    public void RandomMovesKeepTheLayoutWhole()
    {
        foreach ((int seed, int steps) in ((int, int)[])[(1, 120), (2, 120), (3, 120), (4, 120), (5, 120), (6, 120), (101, 80), (125, 80), (222, 80)])
        {
            try
            {
                s_quick = true;
                RandomMoves(seed, steps);
            }
            finally
            {
                s_quick = false;
            }

            CloseWindows();
        }
    }

    private void RandomMoves(int seed, int steps)
    {
        Random random = new(seed);
        Desk host = Create();
        DockWorkspace w = host.Workspace;
        int documents = 0;
        for (int step = 0; step < steps; step++)
        {
            DockPane[] panes = [.. w.Panes];
            DockPane pane = panes[random.Next(panes.Length)];
            DockPane other = panes[random.Next(panes.Length)];
            DockEdge edge = (DockEdge)random.Next(4);
            int kind = random.Next(13);
            bool joins = pane != other && other.State is DockPaneState.Docked or DockPaneState.Floating && other.Group is not null && (pane.Kind == DockPaneKind.Tool || other.Group.IsDocuments);
            try
            {
                switch (kind)
                {
                    case 0 when pane.Kind == DockPaneKind.Tool:
                        w.DockToEdge(pane, edge, random.Next(3) == 0 ? random.Next(1, 900) : 0);
                        break;
                    case 1 or 2 when pane != other && joins:
                        w.DockBeside(pane, other, edge);
                        break;
                    case 3 when joins:
                        w.TabWith(pane, other, random.Next(-1, 4));
                        break;
                    case 4:
                        w.DockAsDocument(pane);
                        break;
                    case 5:
                        pane.State = (DockPaneState)random.Next(4);
                        break;
                    case 6:
                        w.Activate(pane);
                        break;
                    case 7 when w.Panes.Count > 4:
                        w.Close(pane);
                        break;
                    case 8 when w.Panes.Count < 14:
                        host.Doc("new" + documents++);
                        break;
                    case 9:
                        host.Resize(random.Next(100, 1200), random.Next(60, 700));
                        break;
                    case 10:
                        string layout = w.SaveLayout();
                        w.LoadLayout(layout);
                        Equal(layout, w.SaveLayout());
                        break;
                    case 11 when pane.IsShown && View(pane).Surface is not null:
                        DockGroupView view = DragTo(pane, new Point(random.Next(20, 1200), random.Next(20, 760)), caption: !pane.Group.IsDocuments);
                        Point target = new(random.Next(20, 1200), random.Next(20, 760));
                        if (w.Drag is { Guides.Count: > 0 } drag)
                        {
                            target = ToScreen(drag.OverSurface, Middle(drag.Guides[random.Next(drag.Guides.Count)].Bounds));
                        }

                        MoveTo(view, target);
                        MoveTo(view, target, up: true);
                        True(w.Drag is null, "the drag has ended");
                        break;
                    case 12:
                        pane.Edge = edge;
                        break;
                }

                DoEvents();
                Verify(w);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"seed {seed}, step {step}, kind {kind}, {pane.LayoutName}: {e.Message}", e);
            }
        }
    }
}
