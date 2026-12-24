// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Baml2006;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xaml;
using System.Xaml.Schema;
using SR = System.Windows.SR;
using XamlNodeType = System.Xaml.XamlNodeType;
using XamlParseException = System.Windows.Markup.XamlParseException;
using XamlReader = System.Xaml.XamlReader;
using XamlWriter = System.Xaml.XamlWriter;

namespace WpfNt.Windows.Markup
{
    /// <summary>
    /// Visual inheritance: loads the markup of one class into an object whose class hierarchy has more than one class
    /// defined in XAML (docs/VISUAL-INHERITANCE.md).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each class loads its own markup from its constructor, the base class first. The names and event handlers of a
    /// piece of markup belong to the class that it defines, but the derived class implements <see cref="IComponentConnector"/>
    /// again, so the loader connects through this object instead of through the interface.
    /// </para>
    /// <para>
    /// The markup of the derived class then finds the base content in place. An element that has the name of a base
    /// element stands for that element: its properties, content and handlers are applied to the existing object. The
    /// loader gets this from a rewritten node stream (<see cref="Rewrite"/>); the object writer knows nothing about it.
    /// </para>
    /// </remarks>
    internal sealed class InheritedMarkup
    {
        private const string ContentLoadedField = "_contentLoaded";

        private static readonly ConcurrentDictionary<Type, Type[]> s_markupClasses = new();

        [ThreadStatic]
        private static InheritedMarkup t_current;

        private readonly object _root;
        private readonly Type[] _baseClasses;
        private readonly Action<int, object> _connect;
        private readonly Action<int, object> _connectStyle;

        private InheritedMarkup(object root, Type[] classes, int index)
        {
            _root = root;
            _baseClasses = classes[(index + 1)..];
            _connect = GetConnector(root, classes[index], nameof(IComponentConnector));
            _connectStyle = GetConnector(root, classes[index], nameof(IStyleConnector));
            StyleConnector = new ClassStyleConnector(_connectStyle);
        }

        /// <summary>Connects the event setters of the class whose markup this is.</summary>
        internal IStyleConnector StyleConnector { get; }

        /// <summary>True for a class that is defined in XAML and derives from another class that is, too.</summary>
        internal static bool IsDerived(Type type) => type is not null && GetMarkupClasses(type).Length > 1;

        /// <summary>True when the most derived class has loaded its markup.</summary>
        internal static bool IsLoaded(object root) =>
            GetContentLoaded(GetMarkupClasses(root.GetType())[0]).GetValue(root) is true;

        /// <summary>
        /// The markup that <paramref name="root"/> is loading now, or null when only one class of its hierarchy is
        /// defined in XAML (nothing is inherited then, and the markup loads as it is).
        /// </summary>
        /// <param name="root">The object that loads its markup.</param>
        /// <param name="mostDerived">
        /// True for the markup of the most derived class, when its constructor doesn't load it.
        /// </param>
        internal static InheritedMarkup Create(object root, bool mostDerived)
        {
            Type[] classes = GetMarkupClasses(root.GetType());
            if (classes.Length < 2)
            {
                return null;
            }

            int index = 0;
            if (!mostDerived)
            {
                // InitializeComponent sets the flag of its class before it loads the markup, and the constructors run
                // from the base class to the derived one.
                index = Array.FindIndex(classes, type => GetContentLoaded(type).GetValue(root) is true);
                if (index < 0)
                {
                    index = 0;
                }
            }

            return new InheritedMarkup(root, classes, index);
        }

        internal static bool IsLoading => t_current is not null;

        /// <summary>The markup that is loading now, when it is the one of <paramref name="root"/>.</summary>
        internal static InheritedMarkup GetCurrent(object root)
        {
            InheritedMarkup current = t_current;
            return current is not null && ReferenceEquals(current._root, root) ? current : null;
        }

        /// <summary>Makes this the current markup; the caller restores the returned one.</summary>
        internal static InheritedMarkup SetCurrent(InheritedMarkup markup)
        {
            InheritedMarkup previous = t_current;
            t_current = markup;
            return previous;
        }

        /// <summary>
        /// The nodes of the object that <paramref name="reader"/> has just started, followed by the rest of its nodes.
        /// </summary>
        internal static XamlReader Restart(XamlReader reader, XamlType type, XmlnsDictionary namespaces)
        {
            XamlNodeList nodes = new(reader.SchemaContext);
            using (XamlWriter writer = nodes.Writer)
            {
                if (namespaces is not null)
                {
                    foreach (string prefix in namespaces.Keys)
                    {
                        writer.WriteNamespace(new NamespaceDeclaration(namespaces[prefix], prefix));
                    }
                }

                writer.WriteStartObject(type);
                Copy(reader, writer, null);
            }

            return nodes.GetReader();
        }

        /// <summary>
        /// Deferred content of this markup (a resource): the same nodes, connected to the class of this markup.
        /// </summary>
        internal XamlReader RewriteDeferred(XamlReader reader)
        {
            XamlNodeList nodes = new(reader.SchemaContext);
            using (XamlWriter writer = nodes.Writer)
            {
                Copy(reader, writer, new ConnectMember(this, reader.SchemaContext));
            }

            return nodes.GetReader();
        }

        /// <summary>
        /// The nodes of the root object, with the elements that stand for inherited ones turned into changes of the
        /// existing objects.
        /// </summary>
        internal XamlReader Rewrite(XamlReader reader)
        {
            ObjectNode root = ReadRoot(reader);
            XamlNodeList nodes = new(reader.SchemaContext);
            using (XamlWriter writer = nodes.Writer)
            {
                if (root is not null)
                {
                    root.Instance = _root;
                    INameScope names = _baseClasses.Length > 0 ? NameScope.NameScopeFromObject(_root) : null;
                    new Rewriter(this, names, reader.SchemaContext).Rewrite(root);
                    root.Write(writer);
                }
            }

            return nodes.GetReader();
        }

        private static Type[] GetMarkupClasses(Type type) => s_markupClasses.GetOrAdd(type, static type =>
        {
            List<Type> classes = new();
            for (; type is not null && typeof(IComponentConnector).IsAssignableFrom(type); type = type.BaseType)
            {
                if (GetContentLoaded(type) is not null)
                {
                    classes.Add(type);
                }
            }

            return classes.ToArray();
        });

        private static FieldInfo GetContentLoaded(Type type)
        {
            FieldInfo field = type.GetField(ContentLoadedField,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            return field?.FieldType == typeof(bool) ? field : null;
        }

        // The class's own implementation of the connector, not the one of the most derived class. C# names the method
        // System.Windows.Markup.IComponentConnector.Connect, Visual Basic System_Windows_Markup_IComponentConnector_Connect.
        private static Action<int, object> GetConnector(object root, Type type, string connector)
        {
            foreach (MethodInfo method in type.GetMethods(
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (method.Name.EndsWith(connector + ".Connect", StringComparison.Ordinal) ||
                    method.Name.EndsWith(connector + "_Connect", StringComparison.Ordinal))
                {
                    return method.CreateDelegate<Action<int, object>>(root);
                }
            }

            return null;
        }

        private static void Copy(XamlReader reader, XamlWriter writer, XamlMember connect)
        {
            IXamlLineInfo lineInfo = reader as IXamlLineInfo;
            while (reader.Read())
            {
                SetLineInfo(writer, lineInfo?.LineNumber ?? 0, lineInfo?.LinePosition ?? 0);
                if (connect is not null && reader.NodeType == XamlNodeType.StartMember &&
                    reader.Member == XamlLanguage.ConnectionId)
                {
                    writer.WriteStartMember(connect);
                }
                else
                {
                    ForwardFreeze(reader);
                    writer.WriteNode(reader);
                }
            }
        }

        private static void SetLineInfo(XamlWriter writer, int line, int position)
        {
            if (line != 0 && writer is IXamlLineInfoConsumer { ShouldProvideLineInfo: true } consumer)
            {
                consumer.SetLineInfo(line, position);
            }
        }

        // PresentationOptions:Freeze changes how the BAML reader reads the values that follow (WpfXamlLoader does the
        // same for the reader that it loads from).
        private static void ForwardFreeze(XamlReader reader)
        {
            if (reader.NodeType == XamlNodeType.StartObject && reader is Baml2006Reader)
            {
                t_freeze = false;
            }
            else if (reader.NodeType == XamlNodeType.StartMember)
            {
                t_freeze = reader.Member.IsDirective && reader.Member == XamlReaderHelper.Freeze;
            }
            else if (reader.NodeType == XamlNodeType.Value && t_freeze && reader is Baml2006Reader bamlReader)
            {
                t_freeze = false;
                bamlReader.FreezeFreezables =
                    Convert.ToBoolean(reader.Value, TypeConverterHelper.InvariantEnglishUS);
            }
        }

        [ThreadStatic]
        private static bool t_freeze;

        private static ObjectNode ReadRoot(XamlReader reader)
        {
            IXamlLineInfo lineInfo = reader as IXamlLineInfo;
            Stack<ObjectNode> objects = new();
            List<NamespaceDeclaration> namespaces = null;
            ObjectNode root = null;

            while (reader.Read())
            {
                int line = lineInfo?.LineNumber ?? 0;
                int position = lineInfo?.LinePosition ?? 0;
                ForwardFreeze(reader);

                switch (reader.NodeType)
                {
                    case XamlNodeType.NamespaceDeclaration:
                        (namespaces ??= new()).Add(reader.Namespace);
                        break;

                    case XamlNodeType.StartObject:
                    case XamlNodeType.GetObject:
                        ObjectNode node = new()
                        {
                            Type = reader.NodeType == XamlNodeType.StartObject ? reader.Type : null,
                            Namespaces = namespaces,
                            Line = line,
                            Position = position,
                        };
                        namespaces = null;
                        if (objects.Count > 0)
                        {
                            objects.Peek().Members[^1].Items.Add(node);
                        }

                        root ??= node;
                        objects.Push(node);
                        break;

                    case XamlNodeType.EndObject:
                        objects.Pop();
                        break;

                    case XamlNodeType.StartMember:
                        objects.Peek().Members.Add(new MemberNode(reader.Member) { Line = line, Position = position });
                        break;

                    case XamlNodeType.Value:
                        objects.Peek().Members[^1].Items.Add(reader.Value);
                        break;
                }
            }

            return root;
        }

        /// <summary>An object of the markup: a new one, or the value of the member that it is in (no type).</summary>
        private sealed class ObjectNode
        {
            internal XamlType Type;
            internal List<NamespaceDeclaration> Namespaces;
            internal readonly List<MemberNode> Members = new();
            internal int Line;
            internal int Position;

            /// <summary>The object, for the root and for an inherited element.</summary>
            internal object Instance;

            internal string GetName()
            {
                XamlMember alias = Type.GetAliasedProperty(XamlLanguage.Name);
                foreach (MemberNode member in Members)
                {
                    if (member.Member == XamlLanguage.Name || (alias is not null && member.Member == alias))
                    {
                        return member.Items.Count == 1 ? member.Items[0] as string : null;
                    }
                }

                return null;
            }

            internal void RemoveName()
            {
                XamlMember alias = Type.GetAliasedProperty(XamlLanguage.Name);
                Members.RemoveAll(member =>
                    member.Member == XamlLanguage.Name || (alias is not null && member.Member == alias));
            }

            internal void Write(XamlWriter writer)
            {
                SetLineInfo(writer, Line, Position);
                if (Namespaces is not null)
                {
                    foreach (NamespaceDeclaration declaration in Namespaces)
                    {
                        writer.WriteNamespace(declaration);
                    }
                }

                if (Type is null)
                {
                    writer.WriteGetObject();
                }
                else
                {
                    writer.WriteStartObject(Type);
                }

                foreach (MemberNode member in Members)
                {
                    SetLineInfo(writer, member.Line, member.Position);
                    writer.WriteStartMember(member.Member);
                    foreach (object item in member.Items)
                    {
                        if (item is ObjectNode node)
                        {
                            node.Write(writer);
                        }
                        else
                        {
                            writer.WriteValue(item);
                        }
                    }

                    writer.WriteEndMember();
                }

                writer.WriteEndObject();
            }
        }

        private sealed class MemberNode
        {
            internal MemberNode(XamlMember member, params object[] items)
            {
                Member = member;
                Items = new List<object>(items);
            }

            internal XamlMember Member;
            internal readonly List<object> Items;
            internal int Line;
            internal int Position;
        }

        private sealed class Rewriter
        {
            private readonly InheritedMarkup _markup;
            private readonly INameScope _names;
            private readonly XamlSchemaContext _context;
            private readonly XamlMember _connect;

            internal Rewriter(InheritedMarkup markup, INameScope names, XamlSchemaContext context)
            {
                _markup = markup;
                _names = names;
                _context = context;
                _connect = new ConnectMember(markup, context);
            }

            internal void Rewrite(ObjectNode node)
            {
                // Changes of inherited elements that stay where they are, applied after the members of this object.
                List<MemberNode> changes = new();
                ChildOrder order = new();

                for (int i = 0; i < node.Members.Count; i++)
                {
                    MemberNode member = node.Members[i];
                    if (member.Member == XamlLanguage.ConnectionId)
                    {
                        member.Member = _connect;
                        continue;
                    }

                    if (node.Instance is not null)
                    {
                        KeepInheritedResources(node.Instance, member);
                    }

                    bool hadItems = member.Items.Count > 0;
                    RewriteItems(node, member, member, changes, order);
                    if (hadItems && member.Items.Count == 0)
                    {
                        node.Members.RemoveAt(i--);
                    }
                }

                node.Members.AddRange(changes);
                if (order.Used)
                {
                    node.Members.Add(new MemberNode(new ArrangeMember(order, _context), 0));
                }
            }

            // owner: the object that has the member (not a collection that is one of its values).
            // slot: the member of the owner that all of this is in.
            private void RewriteItems(ObjectNode owner, MemberNode slot, MemberNode member, List<MemberNode> changes,
                ChildOrder order)
            {
                for (int i = 0; i < member.Items.Count; i++)
                {
                    if (member.Items[i] is not ObjectNode item)
                    {
                        continue;
                    }

                    if (item.Type is null)
                    {
                        // The collection that the member already has.
                        bool hadMembers = item.Members.Count > 0;
                        for (int j = 0; j < item.Members.Count; j++)
                        {
                            MemberNode inner = item.Members[j];
                            bool hadItems = inner.Items.Count > 0;
                            RewriteItems(owner, slot, inner, changes, order);
                            if (hadItems && inner.Items.Count == 0)
                            {
                                item.Members.RemoveAt(j--);
                            }
                        }

                        if (hadMembers && item.Members.Count == 0)
                        {
                            member.Items.RemoveAt(i--);
                        }

                        continue;
                    }

                    // Names in there are not names of this markup.
                    if (item.Type.IsNameScope)
                    {
                        ConnectOnly(item);
                        continue;
                    }

                    string name = _names is null ? null : item.GetName();
                    object instance = string.IsNullOrEmpty(name) ? null : _names.FindName(name);
                    if (instance is not null)
                    {
                        Verify(item, name, instance);
                        item.Instance = instance;
                        item.RemoveName();
                    }

                    MemberNode index = item.Members.Find(m => m.Member == XamlReaderHelper.ChildIndex);
                    if (index is not null)
                    {
                        item.Members.Remove(index);
                    }

                    Rewrite(item);

                    if (index is not null)
                    {
                        order.Used = true;
                        item.Members.Add(new MemberNode(
                            new ChildIndexMember(order, slot.Member, _context),
                            Convert.ToInt32(index.Items[0], TypeConverterHelper.InvariantEnglishUS)));
                    }

                    if (instance is null)
                    {
                        continue;
                    }

                    if (owner.Instance is null)
                    {
                        // Placed in a new element: it moves there.
                        InheritedSiblings.Detach(instance, name);
                        member.Items[i] = instance;
                    }
                    else
                    {
                        // Under an element that exists: it stays where the base class has it.
                        member.Items.RemoveAt(i--);
                    }

                    if (item.Members.Count > 0)
                    {
                        XamlMember self = new InheritedElementMember(name, instance, item.Type, _context);
                        ObjectNode change = new()
                        {
                            Namespaces = item.Namespaces,
                            Line = item.Line,
                            Position = item.Position,
                        };
                        change.Members.AddRange(item.Members);
                        changes.Add(new MemberNode(self, change) { Line = item.Line, Position = item.Position });
                    }
                }
            }

            private void ConnectOnly(ObjectNode node)
            {
                foreach (MemberNode member in node.Members)
                {
                    if (member.Member == XamlLanguage.ConnectionId)
                    {
                        member.Member = _connect;
                    }

                    foreach (object item in member.Items)
                    {
                        if (item is ObjectNode child)
                        {
                            ConnectOnly(child);
                        }
                    }
                }
            }

            // Resources added to an element that has some: they go into a dictionary of their own, on top of the
            // inherited one, so that they can use keys that the base class uses, too.
            private static void KeepInheritedResources(object instance, MemberNode member)
            {
                if (member.Items.Count == 1 && member.Items[0] is ObjectNode { Type: null } &&
                    member.Member.Type.UnderlyingType == typeof(ResourceDictionary) && !member.Member.IsReadOnly &&
                    member.Member.Invoker.GetValue(instance) is ResourceDictionary inherited &&
                    (inherited.Count > 0 || inherited.MergedDictionaries.Count > 0))
                {
                    ResourceDictionary resources = new();
                    resources.MergedDictionaries.Add(inherited);
                    member.Member.Invoker.SetValue(instance, resources);
                }
            }

            private void Verify(ObjectNode node, string name, object instance)
            {
                if (!node.Type.UnderlyingType.IsInstanceOfType(instance))
                {
                    throw new XamlParseException(SR.Format(SR.InheritedElementTypeChanged, name, instance.GetType(),
                        node.Type.UnderlyingType), node.Line, node.Position);
                }

                foreach (Type type in _markup._baseClasses)
                {
                    FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public |
                        BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (field is not null)
                    {
                        if (field.IsPrivate)
                        {
                            throw new XamlParseException(SR.Format(SR.InheritedElementNotAccessible, name, type),
                                node.Line, node.Position);
                        }

                        break;
                    }
                }
            }
        }

        private sealed class ClassStyleConnector : IStyleConnector
        {
            private readonly Action<int, object> _connect;

            internal ClassStyleConnector(Action<int, object> connect) => _connect = connect;

            void IStyleConnector.Connect(int connectionId, object target) => _connect?.Invoke(connectionId, target);
        }

        /// <summary>A member of the node stream that isn't one of the object that it is set on.</summary>
        private abstract class NodeMember : XamlMember
        {
            private readonly XamlType _type;

            protected NodeMember(string name, XamlType type, XamlSchemaContext context)
                : base(name, context.GetXamlType(typeof(object)), isAttachable: false)
            {
                _type = type;
            }

            protected virtual object GetValue(object target) => null;

            protected virtual void SetValue(object target, int value)
            {
            }

            protected override XamlType LookupType() => _type;

            protected override XamlMemberInvoker LookupInvoker() => new NodeMemberInvoker(this);

            protected override ICustomAttributeProvider LookupCustomAttributeProvider() => null;

            protected override XamlValueConverter<XamlDeferringLoader> LookupDeferringLoader() => null;

            protected override XamlValueConverter<System.ComponentModel.TypeConverter> LookupTypeConverter() => null;

            protected override XamlValueConverter<ValueSerializer> LookupValueSerializer() => null;

            protected override IList<XamlMember> LookupDependsOn() => null;

            protected override MemberInfo LookupUnderlyingMember() => null;

            protected override MethodInfo LookupUnderlyingGetter() => null;

            protected override MethodInfo LookupUnderlyingSetter() => null;

            protected override bool LookupIsUnknown() => false;

            protected override bool LookupIsAmbient() => false;

            protected override bool LookupIsEvent() => false;

            protected override bool LookupIsReadOnly() => false;

            protected override bool LookupIsWriteOnly() => false;

            protected override bool LookupIsReadPublic() => true;

            protected override bool LookupIsWritePublic() => true;

            private sealed class NodeMemberInvoker : XamlMemberInvoker
            {
                private readonly NodeMember _member;

                internal NodeMemberInvoker(NodeMember member) => _member = member;

                public override object GetValue(object instance) => _member.GetValue(instance);

                public override void SetValue(object instance, object value) => _member.SetValue(instance, (int)value);
            }
        }

        /// <summary>Has an inherited element as its value, so that the markup in it changes that element.</summary>
        private sealed class InheritedElementMember : NodeMember
        {
            private readonly object _instance;

            internal InheritedElementMember(string name, object instance, XamlType type, XamlSchemaContext context)
                : base(name, type, context)
            {
                _instance = instance;
            }

            protected override object GetValue(object target) => _instance;
        }

        /// <summary>x:ConnectionId for the class that the markup belongs to.</summary>
        private sealed class ConnectMember : NodeMember
        {
            private readonly InheritedMarkup _markup;

            internal ConnectMember(InheritedMarkup markup, XamlSchemaContext context)
                : base("ConnectionId", XamlLanguage.Int32, context)
            {
                _markup = markup;
            }

            protected override void SetValue(object target, int value)
            {
                if (target is Style)
                {
                    _markup._connectStyle?.Invoke(value, target);
                }
                else
                {
                    _markup._connect?.Invoke(value, target);
                }
            }
        }

        /// <summary>x:ChildIndex: notes the position, which is set once the parent has all its children.</summary>
        private sealed class ChildIndexMember : NodeMember
        {
            private readonly ChildOrder _order;
            private readonly XamlMember _slot;

            internal ChildIndexMember(ChildOrder order, XamlMember slot, XamlSchemaContext context)
                : base("ChildIndex", XamlLanguage.Int32, context)
            {
                _order = order;
                _slot = slot;
            }

            protected override void SetValue(object target, int value) => _order.Items.Add((target, value, _slot));
        }

        private sealed class ArrangeMember : NodeMember
        {
            private readonly ChildOrder _order;

            internal ArrangeMember(ChildOrder order, XamlSchemaContext context)
                : base("ChildOrder", XamlLanguage.Int32, context)
            {
                _order = order;
            }

            protected override void SetValue(object target, int value)
            {
                foreach ((object child, int index, XamlMember slot) in _order.Items)
                {
                    IList siblings = slot.IsDirective ? target as IList : slot.Invoker.GetValue(target) as IList;
                    if (siblings is null || !siblings.Contains(child))
                    {
                        siblings = InheritedSiblings.Find(child);
                    }

                    InheritedSiblings.Move(siblings, child, index);
                }
            }
        }

        private sealed class ChildOrder
        {
            internal bool Used;
            internal readonly List<(object Child, int Index, XamlMember Slot)> Items = new();
        }
    }

    /// <summary>The place of an inherited element among the children of its parent.</summary>
    internal static class InheritedSiblings
    {
        /// <summary>The collection of the logical parent that has the child, or null.</summary>
        internal static IList Find(object child)
        {
            object parent = GetParent(child);
            return parent is null ? null : GetContentProperty(parent)?.GetValue(parent) is IList siblings &&
                siblings.Contains(child) ? siblings : null;
        }

        /// <summary>Moves the child to a position; past the end it becomes the last one.</summary>
        internal static void Move(IList siblings, object child, int index)
        {
            if (siblings is null || siblings.IsReadOnly || siblings.IsFixedSize)
            {
                return;
            }

            int current = siblings.IndexOf(child);
            index = Math.Min(index, siblings.Count - 1);
            if (current >= 0 && current != index)
            {
                siblings.RemoveAt(current);
                siblings.Insert(index, child);
            }
        }

        /// <summary>Takes the element out of its parent, so that another one can have it.</summary>
        internal static void Detach(object child, string name)
        {
            object parent = GetParent(child);
            if (parent is null)
            {
                return;
            }

            if (parent is HeaderedContentControl content && ReferenceEquals(content.Header, child))
            {
                content.ClearValue(HeaderedContentControl.HeaderProperty);
                return;
            }

            if (parent is HeaderedItemsControl items && ReferenceEquals(items.Header, child))
            {
                items.ClearValue(HeaderedItemsControl.HeaderProperty);
                return;
            }

            PropertyInfo property = GetContentProperty(parent);
            object value = property?.GetValue(parent);
            if (value is IList siblings && siblings.Contains(child))
            {
                siblings.Remove(child);
            }
            else if (ReferenceEquals(value, child) && property.CanWrite)
            {
                property.SetValue(parent, null);
            }
            else
            {
                throw new XamlParseException(SR.Format(SR.InheritedElementCannotMove, name, parent.GetType()));
            }
        }

        private static object GetParent(object child) =>
            child is DependencyObject element ? LogicalTreeHelper.GetParent(element) : null;

        private static PropertyInfo GetContentProperty(object parent)
        {
            string name = parent.GetType().GetCustomAttribute<ContentPropertyAttribute>(inherit: true)?.Name;
            return string.IsNullOrEmpty(name) ? null : parent.GetType().GetProperty(name);
        }
    }
}
