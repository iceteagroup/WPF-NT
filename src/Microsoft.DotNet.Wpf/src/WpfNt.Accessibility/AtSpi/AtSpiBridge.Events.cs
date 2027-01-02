// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation.Peers;
using WpfNt.Platform.DBus;

namespace WpfNt.Accessibility.AtSpi;

/// <summary>AT-SPI2 events: the differences between two snapshots (UI thread).</summary>
internal sealed partial class AtSpiBridge
{
    private const string ObjectEvents = "org.a11y.atspi.Event.Object";
    private const string WindowEvents = "org.a11y.atspi.Event.Window";
    private const string FocusEvents = "org.a11y.atspi.Event.Focus";

    private static readonly AtSpiState[] s_eventStates =
    {
        AtSpiState.Active, AtSpiState.Checked, AtSpiState.Indeterminate, AtSpiState.Pressed, AtSpiState.Selected,
        AtSpiState.Expanded, AtSpiState.Collapsed, AtSpiState.Enabled, AtSpiState.Sensitive, AtSpiState.Showing,
        AtSpiState.Visible, AtSpiState.Editable, AtSpiState.ReadOnly, AtSpiState.Focused,
    };

    private static readonly Dictionary<string, object> s_noProperties = new();

    /// <summary>Sends an event of <c>org.a11y.atspi.Event.Object</c> (signature <c>siiva{sv}</c>).</summary>
    private void EmitObject(string path, string member, string detail, int detail1, int detail2, Variant data) =>
        Emit(path, ObjectEvents, member, detail, detail1, detail2, data);

    private int _emitted;

    private void Emit(string path, string iface, string member, string detail, int detail1, int detail2, Variant data)
    {
        _emitted++;
        if (_bus is { IsConnected: true } bus)
        {
            bus.TrySend(DBusMessage.Signal(path, iface, member, "siiva{sv}", detail, detail1, detail2, data, s_noProperties));
        }
    }

    private static Variant NoData => new("i", 0);

    /// <summary>Sends the differences as events; returns how many.</summary>
    private int EmitDifferences(AccessibilitySnapshot before, AccessibilitySnapshot after)
    {
        int start = _emitted;
        // Windows created and destroyed (the application's children).
        for (int i = 0; i < before.Windows.Length; i++)
        {
            int id = before.Windows[i];
            if (Array.IndexOf(after.Windows, id) < 0)
            {
                EmitObject(RootPath, "ChildrenChanged", "remove", i, 0, new Variant("(so)", Ref(id)));
                Emit(PathOf(id), WindowEvents, "Destroy", string.Empty, 0, 0, NoData);
            }
        }

        for (int i = 0; i < after.Windows.Length; i++)
        {
            int id = after.Windows[i];
            if (Array.IndexOf(before.Windows, id) < 0)
            {
                EmitObject(RootPath, "ChildrenChanged", "add", i, 0, new Variant("(so)", Ref(id)));
                Emit(PathOf(id), WindowEvents, "Create", string.Empty, 0, 0, NoData);
            }
        }

        foreach (AccessibleNode node in after.Nodes.Values)
        {
            if (!before.Nodes.TryGetValue(node.Id, out AccessibleNode? old))
            {
                continue;
            }

            string path = PathOf(node.Id);

            // Children removed and added.
            if (!old.Children.SequenceEqual(node.Children))
            {
                for (int i = old.Children.Count - 1; i >= 0; i--)
                {
                    if (!node.Children.Contains(old.Children[i]))
                    {
                        EmitObject(path, "ChildrenChanged", "remove", i, 0, new Variant("(so)", Ref(old.Children[i])));
                    }
                }

                for (int i = 0; i < node.Children.Count; i++)
                {
                    if (!old.Children.Contains(node.Children[i]))
                    {
                        EmitObject(path, "ChildrenChanged", "add", i, 0, new Variant("(so)", Ref(node.Children[i])));
                    }
                }
            }

            if (old.Name != node.Name)
            {
                EmitObject(path, "PropertyChange", "accessible-name", 0, 0, new Variant("s", node.Name));
            }

            if (old.HelpText != node.HelpText)
            {
                EmitObject(path, "PropertyChange", "accessible-description", 0, 0, new Variant("s", node.HelpText));
            }

            if (node.Range is { } range && old.Range is { } oldRange && range.Value != oldRange.Value)
            {
                EmitObject(path, "PropertyChange", "accessible-value", 0, 0, new Variant("d", range.Value));
            }

            if (node.Text is not null && old.Text is not null && node.Text != old.Text)
            {
                EmitTextChange(path, old.Text, node.Text, whole: node.ControlType == AutomationControlType.ComboBox || SelectionOf(node) == (0, node.Text.Length));
            }

            if (node.Text is not null && node.Caret != old.Caret && node.Caret >= 0)
            {
                EmitObject(path, "TextCaretMoved", string.Empty, node.Caret, 0, NoData);
            }

            if (node.TextSelection != old.TextSelection && node.Text is not null)
            {
                EmitObject(path, "TextSelectionChanged", string.Empty, 0, 0, NoData);
            }

            // States (focus last).
            ulong states = AtSpiMapping.StatesOf(node, after);
            ulong oldStates = AtSpiMapping.StatesOf(old, before);
            foreach (AtSpiState state in s_eventStates)
            {
                ulong bit = 1UL << (int)state;
                if ((states & bit) != (oldStates & bit) && state != AtSpiState.Focused)
                {
                    EmitObject(path, "StateChanged", AtSpiMapping.StateName(state), (states & bit) != 0 ? 1 : 0, 0, NoData);
                }
            }

            if (node.ParentId == 0 && node.Active != old.Active)
            {
                Emit(path, WindowEvents, node.Active ? "Activate" : "Deactivate", string.Empty, 0, 0, NoData);
            }

            // A selection container whose selected children changed.
            if ((node.Features & NodeFeatures.Selection) != 0)
            {
                var selected = SelectedChildren(after, node).Select(n => n.Id);
                var oldSelected = SelectedChildren(before, old).Select(n => n.Id);
                if (!selected.SequenceEqual(oldSelected))
                {
                    EmitObject(path, "SelectionChanged", string.Empty, 0, 0, NoData);
                }
            }
        }

        // Focus.
        if (after.Focused != before.Focused)
        {
            if (before.Focused != 0 && after.Nodes.ContainsKey(before.Focused))
            {
                EmitObject(PathOf(before.Focused), "StateChanged", "focused", 0, 0, NoData);
            }

            if (after.Focused != 0)
            {
                EmitObject(PathOf(after.Focused), "StateChanged", "focused", 1, 0, NoData);
                Emit(PathOf(after.Focused), FocusEvents, "Focus", string.Empty, 0, 0, NoData);
            }
        }

        return _emitted - start;
    }

    /// <summary>
    /// A text change as a deletion and an insertion between the common prefix and suffix, or of the
    /// <paramref name="whole"/> text: another item of a combo box (its text, or that of its edit field, which is
    /// selected as a whole), which Orca is to read whole. That one is inserted before the old item is deleted, as Orca
    /// would say "Selection deleted" first the other way around.
    /// </summary>
    private void EmitTextChange(string path, string before, string after, bool whole)
    {
        if (whole)
        {
            if (after.Length > 0)
            {
                EmitObject(path, "TextChanged", "insert", 0, after.Length, new Variant("s", after));
            }

            if (before.Length > 0)
            {
                EmitObject(path, "TextChanged", "delete", after.Length, before.Length, new Variant("s", before));
            }

            return;
        }

        int prefix = 0;
        int max = Math.Min(before.Length, after.Length);
        while (prefix < max && before[prefix] == after[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < max - prefix && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix])
        {
            suffix++;
        }

        int removed = before.Length - prefix - suffix;
        int inserted = after.Length - prefix - suffix;
        if (removed > 0)
        {
            EmitObject(path, "TextChanged", "delete", prefix, removed, new Variant("s", before.Substring(prefix, removed)));
        }

        if (inserted > 0)
        {
            EmitObject(path, "TextChanged", "insert", prefix, inserted, new Variant("s", after.Substring(prefix, inserted)));
        }
    }
}
