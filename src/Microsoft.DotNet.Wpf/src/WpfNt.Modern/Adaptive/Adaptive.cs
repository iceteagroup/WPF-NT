// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Adaptive visual states: triggers that select a <see cref="VisualState"/> by the window's size (or a bound
/// condition), and setters the state applies, as attached collections on WPF's <see cref="VisualState"/> (which is
/// unchanged). Also a short form without visual state groups: <see cref="MinWidthsProperty"/> with
/// <see cref="StatesProperty"/>.
/// </summary>
/// <remarks>
/// <code language="xml"><![CDATA[
/// <Grid>
///   <VisualStateManager.VisualStateGroups>
///     <VisualStateGroup>
///       <VisualState x:Name="Narrow">
///         <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="0" /></m:Adaptive.StateTriggers>
///       </VisualState>
///       <VisualState x:Name="Wide">
///         <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="720" /></m:Adaptive.StateTriggers>
///         <m:Adaptive.Setters>
///           <m:StateSetter Target="Rail.Visibility" Value="Visible" />
///           <m:StateSetter Target="Content.(Grid.Column)" Value="1" />
///         </m:Adaptive.Setters>
///       </VisualState>
///     </VisualStateGroup>
///   </VisualStateManager.VisualStateGroups>
///   ...
/// ]]></code>
/// <para>
/// The element that holds the groups (a view's root, a control template's root) evaluates them when it is loaded and
/// whenever the window's size changes (resizes, rotation, the browser's viewport, DPI changes) or a trigger changes.
/// In each group, of the states with an active trigger, the one with the highest precedence applies: a
/// <see cref="StateTrigger"/> (or another custom trigger) before <see cref="AdaptiveTrigger"/>s, a larger
/// <see cref="AdaptiveTrigger.MinWindowWidth"/> (then height) before a smaller one, the first in the group on a tie. The
/// state is entered with <see cref="VisualStateManager.GoToElementState"/> (its storyboard runs as usual) and its
/// setters are applied; leaving it restores the previous values. When no state of a group qualifies, the setters of the
/// current one are restored (WPF has no "no state": its storyboard stays).
/// </para>
/// </remarks>
public static class Adaptive
{
    // The triggers and setters of visual states (attached collections created on first use: XAML adds to them).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualState, StateTriggerCollection> s_triggers = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualState, StateSetterCollection> s_setters = new();

    /// <summary>The short form: minimum window widths (<c>"0,600,1024"</c>), one per name of <see cref="StatesProperty"/>.</summary>
    public static readonly DependencyProperty MinWidthsProperty = DependencyProperty.RegisterAttached(
        "MinWidths", typeof(string), typeof(Adaptive), new PropertyMetadata(null, OnShortFormChanged));

    /// <summary>The short form: the state names (<c>"Narrow,Medium,Wide"</c>) entered with <see cref="VisualStateManager.GoToElementState"/>.</summary>
    public static readonly DependencyProperty StatesProperty = DependencyProperty.RegisterAttached(
        "States", typeof(string), typeof(Adaptive), new PropertyMetadata(null, OnShortFormChanged));

    private static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached(
        "Controller", typeof(AdaptiveController), typeof(Adaptive), new PropertyMetadata(null));

    // An owner whose Loaded re-attaches its controller (hooked once per owner).
    private static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached(
        "Hooked", typeof(bool), typeof(Adaptive), new PropertyMetadata(false));

    // Visual states that have adaptive collections and whose owner (the element holding their group) is not found yet.
    // WPF raises Loaded only on elements with Loaded handlers, so the owners are found by a scan of the visual trees
    // after the next layout pass (per dispatcher thread; none once nothing is pending).
    [ThreadStatic]
    private static List<WeakReference<VisualState>> t_pending;

    [ThreadStatic]
    private static FrameworkElement t_layoutHook;

    /// <summary>Gets the triggers of a visual state (<c>m:Adaptive.StateTriggers</c>; created on first use).</summary>
    public static StateTriggerCollection GetStateTriggers(VisualState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!s_triggers.TryGetValue(state, out StateTriggerCollection triggers))
        {
            triggers = s_triggers.GetValue(state, _ => new StateTriggerCollection());
            AddPending(state);
        }

        return triggers;
    }

    /// <summary>Gets the setters of a visual state (<c>m:Adaptive.Setters</c>; created on first use).</summary>
    public static StateSetterCollection GetSetters(VisualState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!s_setters.TryGetValue(state, out StateSetterCollection setters))
        {
            setters = s_setters.GetValue(state, _ => new StateSetterCollection());
            AddPending(state);
        }

        return setters;
    }

    private static void AddPending(VisualState state)
    {
        (t_pending ??= new List<WeakReference<VisualState>>()).Add(new WeakReference<VisualState>(state));
        if (t_layoutHook is null)
        {
            t_layoutHook = new FrameworkElement();
            t_layoutHook.LayoutUpdated += OnLayoutUpdated; // the dispatcher's layout passes, not this element's
        }
    }

    private static void OnLayoutUpdated(object sender, EventArgs e)
    {
        List<WeakReference<VisualState>> pending = t_pending;
        if (pending is null || pending.Count == 0)
        {
            return;
        }

        var wanted = new HashSet<VisualState>();
        foreach (WeakReference<VisualState> weak in pending)
        {
            if (weak.TryGetTarget(out VisualState state))
            {
                wanted.Add(state);
            }
        }

        if (wanted.Count > 0)
        {
            foreach (PresentationSource source in PresentationSource.CurrentSources)
            {
                if (source.RootVisual is DependencyObject root)
                {
                    FindOwners(root, wanted);
                }
            }
        }

        pending.RemoveAll(w => !w.TryGetTarget(out VisualState s) || !wanted.Contains(s));
        if (pending.Count == 0 && t_layoutHook is not null)
        {
            t_layoutHook.LayoutUpdated -= OnLayoutUpdated;
            t_layoutHook = null;
        }
    }

    // Attaches a controller to each element of the tree whose groups hold wanted states (removed from wanted).
    private static void FindOwners(DependencyObject node, HashSet<VisualState> wanted)
    {
        if (node is FrameworkElement element
            && DependencyPropertyHelper.GetValueSource(element, VisualStateManager.VisualStateGroupsProperty).BaseValueSource != BaseValueSource.Default)
        {
            bool owns = false;
            foreach (VisualStateGroup group in VisualStateManager.GetVisualStateGroups(element) ?? Array.Empty<VisualStateGroup>())
            {
                foreach (VisualState state in group.States)
                {
                    owns |= wanted.Remove(state);
                }
            }

            if (owns)
            {
                Hook(element);
                if (element.IsLoaded)
                {
                    Attach(element);
                }
            }
        }

        if (wanted.Count == 0 || node is not Visual)
        {
            return;
        }

        for (int i = 0, count = VisualTreeHelper.GetChildrenCount(node); i < count && wanted.Count > 0; i++)
        {
            FindOwners(VisualTreeHelper.GetChild(node, i), wanted);
        }
    }

    // An owner re-attaches when it loads again (after being removed from the tree and added back).
    private static void Hook(FrameworkElement element)
    {
        if (!(bool)element.GetValue(HookedProperty))
        {
            element.SetValue(HookedProperty, true);
            element.Loaded += (s, e) => Attach((FrameworkElement)s);
        }
    }

    /// <summary>Gets <see cref="MinWidthsProperty"/>.</summary>
    public static string GetMinWidths(FrameworkElement element) => (string)Checked(element).GetValue(MinWidthsProperty);

    /// <summary>Sets <see cref="MinWidthsProperty"/>.</summary>
    public static void SetMinWidths(FrameworkElement element, string value) => Checked(element).SetValue(MinWidthsProperty, value);

    /// <summary>Gets <see cref="StatesProperty"/>.</summary>
    public static string GetStates(FrameworkElement element) => (string)Checked(element).GetValue(StatesProperty);

    /// <summary>Sets <see cref="StatesProperty"/>.</summary>
    public static void SetStates(FrameworkElement element, string value) => Checked(element).SetValue(StatesProperty, value);

    /// <summary>
    /// Evaluates the adaptive states of an element that holds visual state groups now (they are evaluated on load and on
    /// window size changes; call it after changing the groups in code).
    /// </summary>
    public static void Refresh(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Attach(element)?.Evaluate();
    }

    private static FrameworkElement Checked(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element;
    }

    private static void OnShortFormChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            Hook(element);
            if (element.IsLoaded)
            {
                Refresh(element);
            }
        }
    }

    private static bool HasAdaptiveStates(FrameworkElement element)
    {
        if (element.GetValue(MinWidthsProperty) is not null)
        {
            return true;
        }

        // The groups' value source, not the value: reading an unset collection would create an empty one.
        if (DependencyPropertyHelper.GetValueSource(element, VisualStateManager.VisualStateGroupsProperty).BaseValueSource == BaseValueSource.Default)
        {
            return false;
        }

        foreach (VisualStateGroup group in VisualStateManager.GetVisualStateGroups(element) ?? Array.Empty<VisualStateGroup>())
        {
            foreach (VisualState state in group.States)
            {
                if (TriggersOf(state) is { Count: > 0 } || SettersOf(state) is { Count: > 0 })
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static AdaptiveController Attach(FrameworkElement element)
    {
        if (element.GetValue(ControllerProperty) is AdaptiveController existing)
        {
            return existing;
        }

        if (!HasAdaptiveStates(element))
        {
            return null;
        }

        var controller = new AdaptiveController(element);
        element.SetValue(ControllerProperty, controller);
        controller.Start();
        return controller;
    }

    internal static void Detach(FrameworkElement element) => element.ClearValue(ControllerProperty);

    internal static StateTriggerCollection TriggersOf(VisualState state) => s_triggers.TryGetValue(state, out StateTriggerCollection t) ? t : null;

    internal static StateSetterCollection SettersOf(VisualState state) => s_setters.TryGetValue(state, out StateSetterCollection s) ? s : null;

    /// <summary>The states selected by the short form for a width: the last state whose minimum width it reaches.</summary>
    internal static string ShortFormState(FrameworkElement element, double width)
    {
        string minWidths = GetMinWidths(element), states = GetStates(element);
        if (string.IsNullOrWhiteSpace(minWidths) || string.IsNullOrWhiteSpace(states))
        {
            return null;
        }

        string[] widths = minWidths.Split(','), names = states.Split(',');
        string chosen = null;
        for (int i = 0; i < Math.Min(widths.Length, names.Length); i++)
        {
            if (width >= double.Parse(widths[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture))
            {
                chosen = names[i].Trim();
            }
        }

        return chosen;
    }
}

/// <summary>Evaluates the adaptive states of one element that holds visual state groups.</summary>
internal sealed class AdaptiveController
{
    private readonly FrameworkElement _owner;
    private readonly Dictionary<VisualStateGroup, (VisualState State, List<AppliedSetter> Applied)> _current = new();
    private readonly List<StateTriggerBase> _triggers = new();
    private FrameworkElement _root;
    private string _shortFormState;
    private bool _evaluating;

    public AdaptiveController(FrameworkElement owner) => _owner = owner;

    public void Start()
    {
        _owner.Unloaded += OnUnloaded;
        foreach (VisualStateGroup group in Groups())
        {
            foreach (VisualState state in group.States)
            {
                if (Adaptive.TriggersOf(state) is not { } triggers)
                {
                    continue;
                }

                foreach (StateTriggerBase trigger in triggers)
                {
                    _triggers.Add(trigger);
                    trigger.ActiveChanged += OnTriggerChanged;
                    if (trigger.ReadLocalValue(FrameworkElement.DataContextProperty) == DependencyProperty.UnsetValue)
                    {
                        trigger.SetBinding(FrameworkElement.DataContextProperty, new Binding(nameof(FrameworkElement.DataContext)) { Source = _owner });
                    }
                }
            }
        }

        HookRoot();
        Evaluate();
    }

    private IEnumerable<VisualStateGroup> Groups()
    {
        if (DependencyPropertyHelper.GetValueSource(_owner, VisualStateManager.VisualStateGroupsProperty).BaseValueSource == BaseValueSource.Default)
        {
            return Array.Empty<VisualStateGroup>();
        }

        return (VisualStateManager.GetVisualStateGroups(_owner) ?? Array.Empty<VisualStateGroup>()).OfType<VisualStateGroup>();
    }

    // The window: the root of the element's presentation source (a window's content, the page's viewport, the screen).
    private void HookRoot()
    {
        FrameworkElement root = WindowRoot(_owner);
        if (root == _root)
        {
            return;
        }

        if (_root is not null)
        {
            _root.SizeChanged -= OnRootSizeChanged;
        }

        _root = root;
        if (_root is not null)
        {
            _root.SizeChanged += OnRootSizeChanged;
        }
    }

    internal static FrameworkElement WindowRoot(FrameworkElement element)
    {
        if (PresentationSource.FromVisual(element)?.RootVisual is not FrameworkElement root)
        {
            return null;
        }

        // A window's client area: its template's root (the window itself includes the frame on some platforms).
        if (root is Window && VisualTreeHelper.GetChildrenCount(root) > 0 && VisualTreeHelper.GetChild(root, 0) is FrameworkElement client)
        {
            return client;
        }

        return root;
    }

    private Size WindowSize() => _root is null ? Size.Empty : new Size(_root.ActualWidth, _root.ActualHeight);

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e) => Evaluate();

    private void OnTriggerChanged(object sender, EventArgs e)
    {
        if (!_evaluating)
        {
            Evaluate();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _owner.Unloaded -= OnUnloaded;
        if (_root is not null)
        {
            _root.SizeChanged -= OnRootSizeChanged;
            _root = null;
        }

        foreach (StateTriggerBase trigger in _triggers)
        {
            trigger.ActiveChanged -= OnTriggerChanged;
        }

        // Restore the setters: a new load evaluates again from the original values.
        foreach (VisualStateGroup group in _current.Keys.ToList())
        {
            Enter(group, null);
        }

        _triggers.Clear();
        Adaptive.Detach(_owner);
    }

    public void Evaluate()
    {
        HookRoot();
        Size size = WindowSize();
        _evaluating = true;
        try
        {
            foreach (StateTriggerBase trigger in _triggers)
            {
                trigger.OnWindowSize(size);
            }
        }
        finally
        {
            _evaluating = false;
        }

        foreach (VisualStateGroup group in Groups())
        {
            VisualState best = null;
            (int Kind, double Width, double Height) bestRank = default;
            foreach (VisualState state in group.States)
            {
                if (Adaptive.TriggersOf(state) is not { } triggers)
                {
                    continue;
                }

                foreach (StateTriggerBase trigger in triggers)
                {
                    if (!trigger.IsTriggerActive)
                    {
                        continue;
                    }

                    (int Kind, double Width, double Height) rank = trigger.Precedence;
                    if (best is null || rank.CompareTo(bestRank) > 0)
                    {
                        best = state;
                        bestRank = rank;
                    }
                }
            }

            Enter(group, best);
        }

        if (!size.IsEmpty && Adaptive.ShortFormState(_owner, size.Width) is { } shortForm && shortForm != _shortFormState)
        {
            _shortFormState = shortForm;
            VisualStateManager.GoToElementState(_owner, shortForm, true);
        }
    }

    private void Enter(VisualStateGroup group, VisualState state)
    {
        _current.TryGetValue(group, out var current);
        if (current.State == state)
        {
            return;
        }

        // Leave: restore in reverse order, so two setters of one property end at the original value.
        if (current.Applied is not null)
        {
            for (int i = current.Applied.Count - 1; i >= 0; i--)
            {
                current.Applied[i].Restore();
            }
        }

        if (state is null)
        {
            _current.Remove(group);
            return;
        }

        if (!string.IsNullOrEmpty(state.Name))
        {
            VisualStateManager.GoToElementState(_owner, state.Name, true);
        }

        var applied = new List<AppliedSetter>();
        if (Adaptive.SettersOf(state) is { } setters)
        {
            foreach (StateSetter setter in setters)
            {
                if (AppliedSetter.Apply(_owner, setter) is { } done)
                {
                    applied.Add(done);
                }
            }
        }

        _current[group] = (state, applied);
    }
}
