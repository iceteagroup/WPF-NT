// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using WpfNt.Platform.DBus;

namespace WpfNt.Accessibility.AtSpi;

/// <summary>The bridge's D-Bus objects: the application, the nodes and the cache (D-Bus thread).</summary>
internal sealed partial class AtSpiBridge
{
    private const string AccessibleInterface = "org.a11y.atspi.Accessible";
    private const string ComponentInterface = "org.a11y.atspi.Component";
    private const string ActionInterface = "org.a11y.atspi.Action";
    private const string TextInterface = "org.a11y.atspi.Text";
    private const string EditableTextInterface = "org.a11y.atspi.EditableText";
    private const string ValueInterface = "org.a11y.atspi.Value";
    private const string SelectionInterface = "org.a11y.atspi.Selection";
    private const string TableInterface = "org.a11y.atspi.Table";
    private const string TableCellInterface = "org.a11y.atspi.TableCell";
    private const string ApplicationInterface = "org.a11y.atspi.Application";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    // AtspiCoordType.
        private const uint CoordWindow = 1;
    private const uint CoordParent = 2;

    internal static string PathOf(int id) => NodePrefix + id.ToString(CultureInfo.InvariantCulture);

    private object?[] Ref(int id) => id == 0 ? RootRef : new object?[] { _bus!.UniqueName, new ObjectPath(PathOf(id)) };

    private object?[] RootRef => new object?[] { _bus!.UniqueName, new ObjectPath(RootPath) };

    private static object?[] NullRef => new object?[] { string.Empty, new ObjectPath(NullPath) };

    private static DBusException UnknownMethod(DBusMessage call) =>
        new("org.freedesktop.DBus.Error.UnknownMethod", $"Unknown method {call.Interface}.{call.Member}({call.Signature}) on {call.Path}.");

    private static T Arg<T>(DBusMessage call, int index) => (T)call.Values[index]!;

    private DBusMessage? HandleCall(DBusMessage call)
    {
        if (call.Interface == "org.freedesktop.DBus.Peer")
        {
            return call.Member == "Ping" ? DBusMessage.Return(call) : DBusMessage.Return(call, "s", string.Empty);
        }

        string path = call.Path ?? string.Empty;
        if (path == CachePath)
        {
            return call.Member == "GetItems" ? DBusMessage.Return(call, "a((so)(so)(so)iiassusau)", CacheItems()) : throw UnknownMethod(call);
        }

        if (call.Interface == "org.freedesktop.DBus.Introspectable")
        {
            return DBusMessage.Return(call, "s", Introspect(path));
        }

        if (path == RootPath)
        {
            return HandleApplication(call);
        }

        if (!path.StartsWith(NodePrefix, StringComparison.Ordinal) || !int.TryParse(path.AsSpan(NodePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
        {
            throw new DBusException("org.freedesktop.DBus.Error.UnknownObject", $"No object {path}.");
        }

        AccessibilitySnapshot snapshot = Current();
        AccessibleNode? node = snapshot.Get(id);
        if (node is null)
        {
            // A node that is gone: defunct, as GTK's.
            if (call.Interface == AccessibleInterface && call.Member == "GetState")
            {
                return DBusMessage.Return(call, "au", new uint[] { 1u << (int)AtSpiState.Defunct, 0 });
            }

            throw new DBusException("org.freedesktop.DBus.Error.UnknownObject", $"The object {path} is gone.");
        }

        if (call.Interface == PropertiesInterface)
        {
            return HandleProperties(call, snapshot, node);
        }

        return call.Interface switch
        {
            AccessibleInterface => HandleAccessible(call, snapshot, node),
            ComponentInterface => HandleComponent(call, snapshot, node),
            ActionInterface => HandleAction(call, node),
            TextInterface when node.Text is not null => HandleText(call, snapshot, node),
            EditableTextInterface when (node.Features & NodeFeatures.EditableText) != 0 => HandleEditableText(call, node),
            SelectionInterface when (node.Features & NodeFeatures.Selection) != 0 => HandleSelection(call, snapshot, node),
            TableInterface when node.Grid is not null => HandleTable(call, snapshot, node),
            TableCellInterface when node.GridItem is not null => HandleTableCell(call, snapshot, node),
            ValueInterface => throw UnknownMethod(call),
            _ => throw UnknownMethod(call),
        };
    }

    // The application object.

    private DBusMessage HandleApplication(DBusMessage call)
    {
        AccessibilitySnapshot snapshot = Current();
        switch (call.Interface, call.Member)
        {
            case (PropertiesInterface, "Get"):
                return DBusMessage.Return(call, "v", ApplicationProperty(Arg<string>(call, 0), Arg<string>(call, 1), snapshot) ?? throw UnknownProperty(call));
            case (PropertiesInterface, "GetAll"):
                return DBusMessage.Return(call, "a{sv}", AllProperties(Arg<string>(call, 0), name => ApplicationProperty(Arg<string>(call, 0), name, snapshot)));
            case (PropertiesInterface, "Set"):
                if (Arg<string>(call, 1) == "Id" && Arg<Variant>(call, 2).Value is int appId)
                {
                    ApplicationId = appId;
                }

                return DBusMessage.Return(call);
            case (ApplicationInterface, "GetLocale"):
                return DBusMessage.Return(call, "s", Locale);
            case (ApplicationInterface, "GetApplicationBusAddress"):
                return DBusMessage.Return(call, "s", string.Empty);
            case (AccessibleInterface, "GetChildAtIndex"):
            {
                int index = Arg<int>(call, 0);
                return DBusMessage.Return(call, "(so)", index >= 0 && index < snapshot.Windows.Length ? Ref(snapshot.Windows[index]) : NullRef);
            }

            case (AccessibleInterface, "GetChildren"):
                return DBusMessage.Return(call, "a(so)", snapshot.Windows.Select(Ref).ToList());
            case (AccessibleInterface, "GetIndexInParent"):
                return DBusMessage.Return(call, "i", -1);
            case (AccessibleInterface, "GetRelationSet"):
                return DBusMessage.Return(call, "a(ua(so))", Array.Empty<object>());
            case (AccessibleInterface, "GetRole"):
                return DBusMessage.Return(call, "u", (uint)AtSpiRole.Application);
            case (AccessibleInterface, "GetRoleName"):
            case (AccessibleInterface, "GetLocalizedRoleName"):
                return DBusMessage.Return(call, "s", "application");
            case (AccessibleInterface, "GetState"):
                return DBusMessage.Return(call, "au", new uint[] { 0, 0 });
            case (AccessibleInterface, "GetAttributes"):
                return DBusMessage.Return(call, "a{ss}", new Dictionary<string, string> { ["toolkit"] = "WPF NT" });
            case (AccessibleInterface, "GetApplication"):
                return DBusMessage.Return(call, "(so)", RootRef);
            case (AccessibleInterface, "GetInterfaces"):
                return DBusMessage.Return(call, "as", new[] { AccessibleInterface, ApplicationInterface });
            default:
                throw UnknownMethod(call);
        }
    }

    private static string Locale => CultureInfo.CurrentUICulture.Name.Length == 0 ? "C" : CultureInfo.CurrentUICulture.Name.Replace('-', '_') + ".UTF-8";

    private object? ApplicationProperty(string iface, string name, AccessibilitySnapshot snapshot) => (iface, name) switch
    {
        (AccessibleInterface, "Name") => ApplicationName,
        (AccessibleInterface, "Description") => string.Empty,
        (AccessibleInterface, "Parent") => new Variant("(so)", _desktop),
        (AccessibleInterface, "ChildCount") => snapshot.Windows.Length,
        (AccessibleInterface, "Locale") => Locale,
        (AccessibleInterface, "AccessibleId") => string.Empty,
        (AccessibleInterface, "HelpText") => string.Empty,
        (ApplicationInterface, "ToolkitName") => "WPF NT",
        (ApplicationInterface, "Version") => typeof(Window).Assembly.GetName().Version?.ToString() ?? "10.0",
        (ApplicationInterface, "AtspiVersion") => "2.1",
        (ApplicationInterface, "Id") => ApplicationId,
        _ => null,
    };

    private static Dictionary<string, object> AllProperties(string iface, Func<string, object?> get)
    {
        string[] names = iface switch
        {
            AccessibleInterface => new[] { "Name", "Description", "Parent", "ChildCount", "Locale", "AccessibleId", "HelpText" },
            ApplicationInterface => new[] { "ToolkitName", "Version", "AtspiVersion", "Id" },
            ActionInterface => new[] { "NActions" },
            TextInterface => new[] { "CharacterCount", "CaretOffset" },
            ValueInterface => new[] { "MinimumValue", "MaximumValue", "MinimumIncrement", "CurrentValue", "Text" },
            SelectionInterface => new[] { "NSelectedChildren" },
            TableInterface => new[] { "NRows", "NColumns", "Caption", "Summary", "NSelectedRows", "NSelectedColumns" },
            TableCellInterface => new[] { "ColumnSpan", "Position", "RowSpan", "Table" },
            _ => Array.Empty<string>(),
        };
        var result = new Dictionary<string, object>();
        foreach (string name in names)
        {
            if (get(name) is { } value)
            {
                result[name] = value;
            }
        }

        return result;
    }

    private static DBusException UnknownProperty(DBusMessage call) =>
        new("org.freedesktop.DBus.Error.UnknownProperty", $"Unknown property {call.Values[0]}.{call.Values[1]}.");

    // Properties of nodes.

    private DBusMessage HandleProperties(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        string iface = Arg<string>(call, 0);
        switch (call.Member)
        {
            case "Get":
                return DBusMessage.Return(call, "v", NodeProperty(iface, Arg<string>(call, 1), snapshot, node) ?? throw UnknownProperty(call));
            case "GetAll":
                return DBusMessage.Return(call, "a{sv}", AllProperties(iface, name => NodeProperty(iface, name, snapshot, node)));
            case "Set":
                if (iface == ValueInterface && Arg<string>(call, 1) == "CurrentValue" && node.Range is not null)
                {
                    double value = Convert.ToDouble(Arg<Variant>(call, 2).Value, CultureInfo.InvariantCulture);
                    Post(() => (node.Peer.GetPattern(PatternInterface.RangeValue) as IRangeValueProvider)?.SetValue(value));
                    return DBusMessage.Return(call);
                }

                throw new DBusException("org.freedesktop.DBus.Error.PropertyReadOnly", "Read-only property.");
            default:
                throw UnknownMethod(call);
        }
    }

    private object? NodeProperty(string iface, string name, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        switch (iface)
        {
            case AccessibleInterface:
                return name switch
                {
                    "Name" => node.Name,
                    "Description" => node.HelpText,
                    "Parent" => new Variant("(so)", Ref(node.ParentId)),
                    "ChildCount" => node.Children.Count,
                    "Locale" => Locale,
                    "AccessibleId" => node.AutomationId,
                    "HelpText" => node.HelpText,
                    _ => null,
                };
            case ActionInterface:
                return name == "NActions" ? ActionsOf(node).Count : null;
            case TextInterface when node.Text is not null:
                return name switch
                {
                    "CharacterCount" => node.Text.Length,
                    "CaretOffset" => node.Caret,
                    _ => null,
                };
            case ValueInterface when node.Range is { } range:
                return name switch
                {
                    "MinimumValue" => range.Minimum,
                    "MaximumValue" => range.Maximum,
                    "MinimumIncrement" => range.SmallChange,
                    "CurrentValue" => range.Value,
                    "Text" => node.Value ?? range.Value.ToString(CultureInfo.CurrentCulture),
                    _ => null,
                };
            case SelectionInterface when (node.Features & NodeFeatures.Selection) != 0:
                return name == "NSelectedChildren" ? SelectedChildren(snapshot, node).Count : null;
            case TableInterface when node.Grid is { } grid:
                return name switch
                {
                    "NRows" => grid.Rows,
                    "NColumns" => grid.Columns,
                    "Caption" or "Summary" => new Variant("(so)", NullRef),
                    "NSelectedRows" => SelectedChildren(snapshot, node).Count,
                    "NSelectedColumns" => 0,
                    _ => null,
                };
            case TableCellInterface when node.GridItem is { } item:
                return name switch
                {
                    "ColumnSpan" => item.ColumnSpan,
                    "RowSpan" => item.RowSpan,
                    "Position" => new Variant("(ii)", new object[] { item.Row, item.Column }),
                    "Table" => new Variant("(so)", Ref(TableOf(snapshot, node))),
                    _ => null,
                };
            default:
                return null;
        }
    }

    // Accessible.

    private DBusMessage HandleAccessible(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        switch (call.Member)
        {
            case "GetChildAtIndex":
            {
                int index = Arg<int>(call, 0);
                return DBusMessage.Return(call, "(so)", index >= 0 && index < node.Children.Count ? Ref(node.Children[index]) : NullRef);
            }

            case "GetChildren":
                return DBusMessage.Return(call, "a(so)", node.Children.Select(Ref).ToList());
            case "GetIndexInParent":
                return DBusMessage.Return(call, "i", IndexInParent(snapshot, node));
            case "GetRelationSet":
                return DBusMessage.Return(call, "a(ua(so))", Relations(snapshot, node));
            case "GetRole":
                return DBusMessage.Return(call, "u", (uint)RoleOf(snapshot, node));
            case "GetRoleName":
            case "GetLocalizedRoleName":
                return DBusMessage.Return(call, "s", AtSpiMapping.RoleName(RoleOf(snapshot, node)));
            case "GetState":
                return DBusMessage.Return(call, "au", StateWords(AtSpiMapping.StatesOf(node, snapshot)));
            case "GetAttributes":
                return DBusMessage.Return(call, "a{ss}", Attributes(node));
            case "GetApplication":
                return DBusMessage.Return(call, "(so)", RootRef);
            case "GetInterfaces":
                return DBusMessage.Return(call, "as", InterfacesOf(node));
            default:
                throw UnknownMethod(call);
        }
    }

    internal static AtSpiRole RoleOf(AccessibilitySnapshot snapshot, AccessibleNode node) => AtSpiMapping.RoleOf(node, snapshot.Get(node.ParentId));

    private static uint[] StateWords(ulong states) => new[] { (uint)states, (uint)(states >> 32) };

    private static int IndexInParent(AccessibilitySnapshot snapshot, AccessibleNode node) =>
        node.ParentId == 0 ? Array.IndexOf(snapshot.Windows, node.Id) : snapshot.Get(node.ParentId)?.Children.IndexOf(node.Id) ?? -1;

    private List<object> Relations(AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        var relations = new List<object>();
        if (node.LabeledBy != 0 && snapshot.Get(node.LabeledBy) is not null)
        {
            // ATSPI_RELATION_LABELLED_BY.
            relations.Add(new object[] { 2u, new List<object> { Ref(node.LabeledBy) } });
        }

        var labelFor = snapshot.Nodes.Values.Where(n => n.LabeledBy == node.Id).Select(n => (object)Ref(n.Id)).ToList();
        if (labelFor.Count > 0)
        {
            // ATSPI_RELATION_LABEL_FOR.
            relations.Add(new object[] { 1u, labelFor });
        }

        return relations;
    }

    private static Dictionary<string, string> Attributes(AccessibleNode node)
    {
        var attributes = new Dictionary<string, string> { ["toolkit"] = "WPF NT" };
        if (node.ClassName.Length > 0)
        {
            attributes["class"] = node.ClassName;
        }

        if (node.AutomationId.Length > 0)
        {
            attributes["id"] = node.AutomationId;
        }

        if (node.ItemStatus.Length > 0)
        {
            attributes["item-status"] = node.ItemStatus;
        }

        if (node.LiveSetting != AutomationLiveSetting.Off)
        {
            attributes["live"] = node.LiveSetting == AutomationLiveSetting.Assertive ? "assertive" : "polite";
        }

        if (node.GridItem is { } item)
        {
            attributes["rowindex"] = (item.Row + 1).ToString(CultureInfo.InvariantCulture);
            attributes["colindex"] = (item.Column + 1).ToString(CultureInfo.InvariantCulture);
        }

        return attributes;
    }

    internal static List<string> InterfacesOf(AccessibleNode node)
    {
        var interfaces = new List<string> { AccessibleInterface, ComponentInterface };
        if (ActionsOf(node).Count > 0)
        {
            interfaces.Add(ActionInterface);
        }

        if (node.Text is not null)
        {
            interfaces.Add(TextInterface);
        }

        if ((node.Features & NodeFeatures.EditableText) != 0)
        {
            interfaces.Add(EditableTextInterface);
        }

        if (node.Range is not null)
        {
            interfaces.Add(ValueInterface);
        }

        if ((node.Features & NodeFeatures.Selection) != 0)
        {
            interfaces.Add(SelectionInterface);
        }

        if (node.Grid is not null)
        {
            interfaces.Add(TableInterface);
        }

        if (node.GridItem is not null)
        {
            interfaces.Add(TableCellInterface);
        }

        return interfaces;
    }

    // Component.

    private (int X, int Y) Origin(AccessibilitySnapshot snapshot, AccessibleNode node, uint coordType) => coordType switch
    {
        CoordWindow => ((int)Math.Round(node.WindowOrigin.X), (int)Math.Round(node.WindowOrigin.Y)),
        CoordParent when snapshot.Get(node.ParentId) is { } parent => ((int)Math.Round(parent.Bounds.X), (int)Math.Round(parent.Bounds.Y)),
        _ => (0, 0),
    };

    private object[] Extents(AccessibilitySnapshot snapshot, AccessibleNode node, uint coordType)
    {
        (int ox, int oy) = Origin(snapshot, node, coordType);
        Rect b = node.Bounds;
        return new object[] { (int)Math.Round(b.X) - ox, (int)Math.Round(b.Y) - oy, (int)Math.Round(b.Width), (int)Math.Round(b.Height) };
    }

    private DBusMessage HandleComponent(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        switch (call.Member)
        {
            case "Contains":
            {
                (int ox, int oy) = Origin(snapshot, node, Arg<uint>(call, 2));
                return DBusMessage.Return(call, "b", node.Bounds.Contains(Arg<int>(call, 0) + ox, Arg<int>(call, 1) + oy));
            }

            case "GetAccessibleAtPoint":
            {
                (int ox, int oy) = Origin(snapshot, node, Arg<uint>(call, 2));
                int hit = HitTest(snapshot, node, new Point(Arg<int>(call, 0) + ox, Arg<int>(call, 1) + oy));
                return DBusMessage.Return(call, "(so)", hit == 0 ? NullRef : Ref(hit));
            }

            case "GetExtents":
                return DBusMessage.Return(call, "(iiii)", Extents(snapshot, node, Arg<uint>(call, 0)));
            case "GetPosition":
            {
                object[] e = Extents(snapshot, node, Arg<uint>(call, 0));
                return DBusMessage.Return(call, "ii", e[0], e[1]);
            }

            case "GetSize":
                return DBusMessage.Return(call, "ii", (int)Math.Round(node.Bounds.Width), (int)Math.Round(node.Bounds.Height));
            case "GetLayer":
                // ATSPI_LAYER_WINDOW for windows, ATSPI_LAYER_POPUP for popups, ATSPI_LAYER_WIDGET for the rest.
                return DBusMessage.Return(call, "u", node.ParentId == 0 ? (node.Popup ? 5u : 7u) : 3u);
            case "GetMDIZOrder":
                return DBusMessage.Return(call, "n", (short)0);
            case "GetAlpha":
                return DBusMessage.Return(call, "d", 1.0);
            case "GrabFocus":
                Post(() =>
                {
                    if (node.Peer.IsKeyboardFocusable())
                    {
                        node.Peer.SetFocus();
                    }
                });
                return DBusMessage.Return(call, "b", node.Focusable);
            case "ScrollTo":
            case "ScrollToPoint":
                Post(() => (node.Peer.GetPattern(PatternInterface.ScrollItem) as IScrollItemProvider)?.ScrollIntoView());
                return DBusMessage.Return(call, "b", true);
            case "SetExtents":
            case "SetPosition":
            case "SetSize":
                return DBusMessage.Return(call, "b", false);
            default:
                throw UnknownMethod(call);
        }
    }

    private static int HitTest(AccessibilitySnapshot snapshot, AccessibleNode node, Point point)
    {
        // The last (topmost) child containing the point, recursively.
        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            if (snapshot.Get(node.Children[i]) is { } child && child.Bounds.Contains(point))
            {
                int deeper = HitTest(snapshot, child, point);
                return deeper != 0 ? deeper : child.Id;
            }
        }

        return node.Bounds.Contains(point) && node.ParentId == 0 ? node.Id : 0;
    }

    // Action.

    internal static List<string> ActionsOf(AccessibleNode node)
    {
        var actions = new List<string>();
        NodeFeatures f = node.Features;
        if ((f & NodeFeatures.Invoke) != 0)
        {
            actions.Add("click");
        }

        if ((f & NodeFeatures.Toggle) != 0)
        {
            actions.Add("toggle");
        }

        if ((f & NodeFeatures.SelectionItem) != 0)
        {
            actions.Add("select");
        }

        if ((f & NodeFeatures.ExpandCollapse) != 0 && node.Expansion is { } state && state != ExpandCollapseState.LeafNode)
        {
            actions.Add(state == ExpandCollapseState.Collapsed ? "expand" : "collapse");
        }

        return actions;
    }

    private static string ActionDescription(string action) => action switch
    {
        "click" => "Activates the control",
        "toggle" => "Toggles the state",
        "select" => "Selects the item",
        "expand" => "Expands the control",
        "collapse" => "Collapses the control",
        _ => string.Empty,
    };

    private DBusMessage HandleAction(DBusMessage call, AccessibleNode node)
    {
        List<string> actions = ActionsOf(node);
        string? At(int i) => i >= 0 && i < actions.Count ? actions[i] : null;
        switch (call.Member)
        {
            case "GetName":
            case "GetLocalizedName":
                return DBusMessage.Return(call, "s", At(Arg<int>(call, 0)) ?? string.Empty);
            case "GetDescription":
                return DBusMessage.Return(call, "s", ActionDescription(At(Arg<int>(call, 0)) ?? string.Empty));
            case "GetKeyBinding":
                return DBusMessage.Return(call, "s", Arg<int>(call, 0) == 0 ? node.AccessKey : string.Empty);
            case "GetActions":
                return DBusMessage.Return(call, "a(sss)", actions.Select((a, i) => new object[] { a, ActionDescription(a), i == 0 ? node.AccessKey : string.Empty }).ToList());
            case "DoAction":
            {
                string? action = At(Arg<int>(call, 0));
                if (action is null || !node.Enabled)
                {
                    return DBusMessage.Return(call, "b", false);
                }

                Post(() => Perform(node.Peer, action));
                return DBusMessage.Return(call, "b", true);
            }

            default:
                throw UnknownMethod(call);
        }
    }

    /// <summary>Performs an action on a peer (UI thread).</summary>
    internal static void Perform(AutomationPeer peer, string action)
    {
        switch (action)
        {
            case "click":
                (peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider)?.Invoke();
                break;
            case "toggle":
                (peer.GetPattern(PatternInterface.Toggle) as IToggleProvider)?.Toggle();
                break;
            case "select":
                (peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider)?.Select();
                break;
            case "expand":
                (peer.GetPattern(PatternInterface.ExpandCollapse) as IExpandCollapseProvider)?.Expand();
                break;
            case "collapse":
                (peer.GetPattern(PatternInterface.ExpandCollapse) as IExpandCollapseProvider)?.Collapse();
                break;
        }
    }

    // Text.

    /// <summary>
    /// The selected text. The text of a combo box is its selection, selected as a whole: Orca speaks an inserted text that
    /// is selected, which is how it says the new item when the arrow keys change a combo box. Not that of an open one, whose
    /// focused item it reads.
    /// </summary>
    private static (int Start, int End)? SelectionOf(AccessibleNode node)
        => node.TextSelection ?? (node.ControlType == AutomationControlType.ComboBox && node.Expansion != ExpandCollapseState.Expanded && node.Text is { Length: > 0 } text
            ? (0, text.Length)
            : null);

    private DBusMessage HandleText(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        string text = node.Text!;
        switch (call.Member)
        {
            case "GetText":
                return DBusMessage.Return(call, "s", AtSpiText.Substring(text, Arg<int>(call, 0), Arg<int>(call, 1)));
            case "GetCharacterAtOffset":
            {
                int offset = Arg<int>(call, 0);
                return DBusMessage.Return(call, "i", offset >= 0 && offset < text.Length ? char.ConvertToUtf32(text, char.IsLowSurrogate(text[offset]) && offset > 0 ? offset - 1 : offset) : 0);
            }

            case "GetTextAtOffset":
            case "GetTextBeforeOffset":
            case "GetTextAfterOffset":
            {
                int shift = call.Member == "GetTextAtOffset" ? 0 : call.Member == "GetTextBeforeOffset" ? -1 : 1;
                (string value, int start, int end) = AtSpiText.TextAt(text, Arg<int>(call, 0), Arg<uint>(call, 1), shift);
                return DBusMessage.Return(call, "sii", value, start, end);
            }

            case "GetStringAtOffset":
            {
                (int start, int end) = AtSpiText.UnitAt(text, Arg<int>(call, 0), Arg<uint>(call, 1));
                return DBusMessage.Return(call, "sii", AtSpiText.Substring(text, start, end), start, end);
            }

            case "SetCaretOffset":
            {
                int offset = Math.Clamp(Arg<int>(call, 0), 0, text.Length);
                Post(() => SetSelection(node.Element, offset, offset));
                return DBusMessage.Return(call, "b", node.Element is TextBox);
            }

            case "GetNSelections":
                return DBusMessage.Return(call, "i", SelectionOf(node) is null ? 0 : 1);
            case "GetSelection":
            {
                (int start, int end) = SelectionOf(node) ?? (0, 0);
                return DBusMessage.Return(call, "ii", start, end);
            }

            case "AddSelection":
                Post(() => SetSelection(node.Element, Arg<int>(call, 0), Arg<int>(call, 1)));
                return DBusMessage.Return(call, "b", node.Element is TextBox);
            case "SetSelection":
                Post(() => SetSelection(node.Element, Arg<int>(call, 1), Arg<int>(call, 2)));
                return DBusMessage.Return(call, "b", node.Element is TextBox);
            case "RemoveSelection":
                Post(() => SetSelection(node.Element, node.Caret, node.Caret));
                return DBusMessage.Return(call, "b", node.Element is TextBox);
            case "GetAttributes":
            case "GetAttributeRun":
                return DBusMessage.Return(call, "a{ss}ii", new Dictionary<string, string>(), 0, text.Length);
            case "GetAttributeValue":
                return DBusMessage.Return(call, "s", string.Empty);
            case "GetDefaultAttributes":
            case "GetDefaultAttributeSet":
                return DBusMessage.Return(call, "a{ss}", new Dictionary<string, string>());
            case "GetCharacterExtents":
            {
                int offset = Arg<int>(call, 0);
                Rect r = OnUiThread(() => CharacterBounds(node, offset, offset + 1), Rect.Empty);
                return DBusMessage.Return(call, "iiii", TextExtents(snapshot, node, r, Arg<uint>(call, 1)));
            }

            case "GetRangeExtents":
            {
                int start = Arg<int>(call, 0);
                int end = Arg<int>(call, 1);
                Rect r = OnUiThread(() => CharacterBounds(node, start, end), Rect.Empty);
                return DBusMessage.Return(call, "iiii", TextExtents(snapshot, node, r, Arg<uint>(call, 2)));
            }

            case "GetOffsetAtPoint":
            {
                (int ox, int oy) = Origin(snapshot, node, Arg<uint>(call, 2));
                var point = new Point(Arg<int>(call, 0) + ox, Arg<int>(call, 1) + oy);
                return DBusMessage.Return(call, "i", OnUiThread(() => OffsetAtPoint(node, point), -1));
            }

            case "GetBoundedRanges":
                return DBusMessage.Return(call, "a(iisv)", Array.Empty<object>());
            case "ScrollSubstringTo":
            case "ScrollSubstringToPoint":
                return DBusMessage.Return(call, "b", false);
            default:
                throw UnknownMethod(call);
        }
    }

    private object[] TextExtents(AccessibilitySnapshot snapshot, AccessibleNode node, Rect r, uint coordType)
    {
        if (r.IsEmpty)
        {
            return new object[] { 0, 0, 0, 0 };
        }

        (int ox, int oy) = Origin(snapshot, node, coordType);
        return new object[] { (int)Math.Round(r.X) - ox, (int)Math.Round(r.Y) - oy, (int)Math.Round(r.Width), (int)Math.Round(r.Height) };
    }

    private static void SetSelection(UIElement element, int start, int end)
    {
        if (element is TextBox textBox)
        {
            start = Math.Clamp(start, 0, textBox.Text.Length);
            end = Math.Clamp(end, start, textBox.Text.Length);
            textBox.Select(start, end - start);
        }
    }

    /// <summary>Screen bounds (device pixels) of a text range (UI thread); text boxes, else the node's bounds.</summary>
    private static Rect CharacterBounds(AccessibleNode node, int start, int end)
    {
        if (node.Element is not TextBox textBox || !textBox.IsVisible)
        {
            return node.Bounds;
        }

        int length = textBox.Text.Length;
        start = Math.Clamp(start, 0, length);
        end = Math.Clamp(end, start, length);
        Rect lead = textBox.GetRectFromCharacterIndex(start);
        Rect trail = end > start ? textBox.GetRectFromCharacterIndex(end - 1, trailingEdge: true) : lead;
        if (lead.IsEmpty || trail.IsEmpty)
        {
            return Rect.Empty;
        }

        var local = Rect.Union(lead, trail);
        Point topLeft = textBox.PointToScreen(local.TopLeft);
        Point bottomRight = textBox.PointToScreen(local.BottomRight);
        return new Rect(topLeft, bottomRight);
    }

    private static int OffsetAtPoint(AccessibleNode node, Point screen)
    {
        if (node.Element is not TextBox textBox || !textBox.IsVisible)
        {
            return -1;
        }

        Point local = textBox.PointFromScreen(screen);
        return textBox.GetCharacterIndexFromPoint(local, snapToText: false);
    }

    // EditableText.

    private DBusMessage HandleEditableText(DBusMessage call, AccessibleNode node)
    {
        UIElement element = node.Element;
        switch (call.Member)
        {
            case "SetTextContents":
            {
                string value = Arg<string>(call, 0);
                Post(() => SetText(node, value));
                return DBusMessage.Return(call, "b", true);
            }

            case "InsertText":
            {
                int position = Arg<int>(call, 0);
                string value = Arg<string>(call, 1);
                int length = Arg<int>(call, 2);
                if (length >= 0 && length < value.Length)
                {
                    value = value[..length];
                }

                Post(() => ReplaceText(element, position, position, value));
                return DBusMessage.Return(call, "b", element is TextBox);
            }

            case "DeleteText":
            {
                int start = Arg<int>(call, 0);
                int end = Arg<int>(call, 1);
                Post(() => ReplaceText(element, start, end, string.Empty));
                return DBusMessage.Return(call, "b", element is TextBox);
            }

            case "CopyText":
            case "CutText":
            {
                int start = Arg<int>(call, 0);
                int end = Arg<int>(call, 1);
                bool cut = call.Member == "CutText";
                Post(() =>
                {
                    if (element is TextBox textBox)
                    {
                        SetSelection(textBox, start, end);
                        if (cut)
                        {
                            textBox.Cut();
                        }
                        else
                        {
                            textBox.Copy();
                        }
                    }
                });
                return cut ? DBusMessage.Return(call, "b", element is TextBox) : DBusMessage.Return(call);
            }

            case "PasteText":
            {
                int position = Arg<int>(call, 0);
                Post(() =>
                {
                    if (element is TextBox textBox)
                    {
                        SetSelection(textBox, position, position);
                        textBox.Paste();
                    }
                });
                return DBusMessage.Return(call, "b", element is TextBox);
            }

            default:
                throw UnknownMethod(call);
        }
    }

    private static void SetText(AccessibleNode node, string value)
    {
        switch (node.Element)
        {
            case TextBox textBox:
                textBox.Text = value;
                textBox.CaretIndex = value.Length;
                break;
            case PasswordBox passwordBox:
                passwordBox.Password = value;
                break;
            default:
                (node.Peer.GetPattern(PatternInterface.Value) as IValueProvider)?.SetValue(value);
                break;
        }
    }

    private static void ReplaceText(UIElement element, int start, int end, string value)
    {
        if (element is TextBox textBox)
        {
            SetSelection(textBox, start, end);
            textBox.SelectedText = value;
            textBox.Select(textBox.SelectionStart + value.Length, 0);
        }
    }

    // Selection.

    private static List<AccessibleNode> SelectedChildren(AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        var selected = new List<AccessibleNode>();
        foreach (int id in node.Children)
        {
            if (snapshot.Get(id) is { Selected: true } child)
            {
                selected.Add(child);
            }
        }

        return selected;
    }

    private DBusMessage HandleSelection(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        AccessibleNode? Child(int index) => index >= 0 && index < node.Children.Count ? snapshot.Get(node.Children[index]) : null;
        List<AccessibleNode> selected = SelectedChildren(snapshot, node);
        switch (call.Member)
        {
            case "GetSelectedChild":
            {
                int index = Arg<int>(call, 0);
                return DBusMessage.Return(call, "(so)", index >= 0 && index < selected.Count ? Ref(selected[index].Id) : NullRef);
            }

            case "SelectChild":
            {
                AccessibleNode? child = Child(Arg<int>(call, 0));
                if (child is null || (child.Features & NodeFeatures.SelectionItem) == 0)
                {
                    return DBusMessage.Return(call, "b", false);
                }

                bool multiple = node.MultipleSelection;
                Post(() =>
                {
                    if (child.Peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider item)
                    {
                        if (multiple)
                        {
                            item.AddToSelection();
                        }
                        else
                        {
                            item.Select();
                        }
                    }
                });
                return DBusMessage.Return(call, "b", true);
            }

            case "DeselectSelectedChild":
            case "DeselectChild":
            {
                int index = Arg<int>(call, 0);
                AccessibleNode? child = call.Member == "DeselectChild" ? Child(index) : index >= 0 && index < selected.Count ? selected[index] : null;
                if (child is null)
                {
                    return DBusMessage.Return(call, "b", false);
                }

                Post(() => (child.Peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider)?.RemoveFromSelection());
                return DBusMessage.Return(call, "b", true);
            }

            case "IsChildSelected":
                return DBusMessage.Return(call, "b", Child(Arg<int>(call, 0))?.Selected == true);
            case "SelectAll":
            {
                if (!node.MultipleSelection)
                {
                    return DBusMessage.Return(call, "b", false);
                }

                var children = node.Children.Select(snapshot.Get).Where(c => c is not null).ToList();
                Post(() =>
                {
                    foreach (AccessibleNode? child in children)
                    {
                        (child!.Peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider)?.AddToSelection();
                    }
                });
                return DBusMessage.Return(call, "b", true);
            }

            case "ClearSelection":
                Post(() =>
                {
                    foreach (AccessibleNode child in selected)
                    {
                        (child.Peer.GetPattern(PatternInterface.SelectionItem) as ISelectionItemProvider)?.RemoveFromSelection();
                    }
                });
                return DBusMessage.Return(call, "b", true);
            default:
                throw UnknownMethod(call);
        }
    }

    // Table and TableCell.

    private static IEnumerable<AccessibleNode> Descendants(AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        foreach (int id in node.Children)
        {
            if (snapshot.Get(id) is { } child)
            {
                yield return child;
                foreach (AccessibleNode d in Descendants(snapshot, child))
                {
                    yield return d;
                }
            }
        }
    }

    private static AccessibleNode? CellAt(AccessibilitySnapshot snapshot, AccessibleNode table, int row, int column) =>
        Descendants(snapshot, table).FirstOrDefault(n => n.GridItem is { } item && item.Row == row && item.Column == column);

    private static int TableOf(AccessibilitySnapshot snapshot, AccessibleNode cell)
    {
        for (AccessibleNode? n = snapshot.Get(cell.ParentId); n is not null; n = snapshot.Get(n.ParentId))
        {
            if (n.Grid is not null)
            {
                return n.Id;
            }
        }

        return cell.ParentId;
    }

    private DBusMessage HandleTable(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        int columns = Math.Max(1, node.Grid!.Value.Columns);
        List<AccessibleNode> headers() => Descendants(snapshot, node).Where(n => n.ControlType == AutomationControlType.HeaderItem).ToList();
        switch (call.Member)
        {
            case "GetAccessibleAt":
                return DBusMessage.Return(call, "(so)", CellAt(snapshot, node, Arg<int>(call, 0), Arg<int>(call, 1)) is { } cell ? Ref(cell.Id) : NullRef);
            case "GetIndexAt":
                return DBusMessage.Return(call, "i", (Arg<int>(call, 0) * columns) + Arg<int>(call, 1));
            case "GetRowAtIndex":
                return DBusMessage.Return(call, "i", Arg<int>(call, 0) / columns);
            case "GetColumnAtIndex":
                return DBusMessage.Return(call, "i", Arg<int>(call, 0) % columns);
            case "GetRowExtentAt":
            case "GetColumnExtentAt":
                return DBusMessage.Return(call, "i", 1);
            case "GetColumnHeader":
            {
                int column = Arg<int>(call, 0);
                List<AccessibleNode> list = headers();
                return DBusMessage.Return(call, "(so)", column >= 0 && column < list.Count ? Ref(list[column].Id) : NullRef);
            }

            case "GetColumnDescription":
            {
                int column = Arg<int>(call, 0);
                List<AccessibleNode> list = headers();
                return DBusMessage.Return(call, "s", column >= 0 && column < list.Count ? list[column].Name : string.Empty);
            }

            case "GetRowDescription":
                return DBusMessage.Return(call, "s", string.Empty);
            case "GetRowHeader":
                return DBusMessage.Return(call, "(so)", NullRef);
            case "GetSelectedRows":
            {
                var rows = new List<int>();
                foreach (AccessibleNode row in SelectedChildren(snapshot, node))
                {
                    if (Descendants(snapshot, row).FirstOrDefault(n => n.GridItem is not null)?.GridItem is { } item)
                    {
                        rows.Add(item.Row);
                    }
                }

                return DBusMessage.Return(call, "ai", rows);
            }

            case "GetSelectedColumns":
                return DBusMessage.Return(call, "ai", Array.Empty<int>());
            case "IsRowSelected":
            {
                int row = Arg<int>(call, 0);
                bool selected = SelectedChildren(snapshot, node).Any(r => Descendants(snapshot, r).Any(n => n.GridItem?.Row == row));
                return DBusMessage.Return(call, "b", selected);
            }

            case "IsColumnSelected":
                return DBusMessage.Return(call, "b", false);
            case "IsSelected":
                return DBusMessage.Return(call, "b", CellAt(snapshot, node, Arg<int>(call, 0), Arg<int>(call, 1)) is { Selected: true });
            default:
                throw UnknownMethod(call);
        }
    }

    private DBusMessage HandleTableCell(DBusMessage call, AccessibilitySnapshot snapshot, AccessibleNode node)
    {
        (int row, int column, int rowSpan, int columnSpan) = node.GridItem!.Value;
        return call.Member switch
        {
            "GetRowColumnSpan" => DBusMessage.Return(call, "iiii", row, column, rowSpan, columnSpan),
            "GetColumnHeaderCells" => DBusMessage.Return(call, "a(so)", Array.Empty<object>()),
            "GetRowHeaderCells" => DBusMessage.Return(call, "a(so)", Array.Empty<object>()),
            _ => throw UnknownMethod(call),
        };
    }

    // Cache.

    private List<object> CacheItems()
    {
        AccessibilitySnapshot snapshot = Current();
        var items = new List<object>
        {
            new object[]
            {
                RootRef, RootRef, new object?[] { _desktop[0], _desktop[1] }, -1, snapshot.Windows.Length,
                new[] { AccessibleInterface, ApplicationInterface }, ApplicationName, (uint)AtSpiRole.Application, string.Empty, new uint[] { 0, 0 },
            },
        };
        foreach (AccessibleNode node in snapshot.Nodes.Values)
        {
            items.Add(new object[]
            {
                Ref(node.Id), RootRef, Ref(node.ParentId), IndexInParent(snapshot, node), node.Children.Count,
                InterfacesOf(node), node.Name, (uint)RoleOf(snapshot, node), node.HelpText, StateWords(AtSpiMapping.StatesOf(node, snapshot)),
            });
        }

        return items;
    }

    private static string Introspect(string path)
    {
        string[] interfaces = path == RootPath
            ? new[] { AccessibleInterface, ApplicationInterface }
            : path == CachePath ? new[] { "org.a11y.atspi.Cache" } : new[] { AccessibleInterface, ComponentInterface };
        var xml = new System.Text.StringBuilder("<!DOCTYPE node PUBLIC \"-//freedesktop//DTD D-BUS Object Introspection 1.0//EN\" \"http://www.freedesktop.org/standards/dbus/1.0/introspect.dtd\">\n<node>\n");
        foreach (string name in interfaces)
        {
            xml.Append("  <interface name=\"").Append(name).Append("\"/>\n");
        }

        return xml.Append("</node>\n").ToString();
    }
}
